using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Deltin.Deltinteger.Parse.Settings;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Debugger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Parse.Workshop;
using Deltin.Deltinteger.Parse.Vanilla;
using Deltin.Deltinteger.Model;
using Deltin.Deltinteger.Parse.Vanilla.Settings;
using Deltin.Deltinteger.Lobby2.KeyValues;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using Deltin.Deltinteger.Parse.Vanilla.Cache;
using Deltin.Deltinteger.Parse.Types;

namespace Deltin.Deltinteger.Parse
{
    public class DeltinScript : IScopeHandler
    {
        private IFileGetter FileGetter { get; }
        /// <summary>Where the compile reads files from: the compiles measuring what a package costs read from it too.</summary>
        internal IFileGetter Files => FileGetter;
        public Importer Importer { get; }
        /// <summary>The project's packages and the build's use of them (Packages.cs, PackageUse.cs).</summary>
        public PackageUse PackageUse { get; }
        public Diagnostics Diagnostics { get; }
        public ScriptTypes Types { get; }
        public Scope PlayerVariableScope { get; set; }
        public Scope GlobalScope { get; }
        public Scope RulesetScope { get; }
        /// <summary>The project's namespaces and the bundled library's (Namespaces.cs). Code is analyzed in the scopes it
        /// gives for its file and namespace, which see RulesetScope's names (the project's top level) and more.</summary>
        public NamespacesComponent Namespaces { get; }
        public VarCollection VarCollection { get; }
        public SubroutineCollection SubroutineCollection { get; }
        public VarIndexAssigner DefaultIndexAssigner { get; } = new VarIndexAssigner();
        public TranslateRule InitialGlobal { get; private set; }
        public TranslateRule InitialPlayer { get; private set; }
        public StagedInitiation StagedInitiation { get; } = new StagedInitiation();
        public Uri SettingsSource { get; }
        public DsTomlSettings Settings { get; }
        /// <summary>How the build parses files: its symbols, which #if tests (Directives.cs).</summary>
        public Compiler.Parse.ParserSettings ParserSettings { get; }
        /// <summary>The maps the build is for (MapBuilds.cs): every map when none are named.</summary>
        public MapBuild MapBuild { get; }
        /// <summary>The build the tests run in (Tests.cs): the project, with each test as a rule.</summary>
        public bool TestBuild { get; }
        /// <summary>A build that measures what a package costs (PackageUse.cs).</summary>
        public bool MeasuringPackage { get; }
        /// <summary>The dead code the build leaves out (DeadCode.cs).</summary>
        public DeadCode DeadCode { get; }
        /// <summary>While the tests are analyzed (Tests.cs).</summary>
        internal bool AnalyzingTests { get; set; }
        /// <summary>While the values of an assert this build leaves out are analyzed (Asserts.cs): more than 0 when one is
        /// inside another's.</summary>
        internal int AnalyzingLeftOut { get; set; }
        /// <summary>Whether what is analyzed now counts as used: a sequence started, a work queue added to. What tests use
        /// doesn't, except in the test build: tests are never part of the workshop code (Tests.cs). Nor does what the
        /// game's asserts use in a build that leaves them out (Asserts.cs).</summary>
        public bool CountsUses => TestBuild || (!AnalyzingTests && AnalyzingLeftOut == 0);
        private readonly OutputLanguage Language;
        private List<IComponent> Components { get; } = new List<IComponent>();
        private List<InitComponent> InitComponent { get; } = new List<InitComponent>();
        public DebugVariableLinkCollection DebugVariables { get; } = new DebugVariableLinkCollection();

        // TODO: Move workshopconverter outta here
        public ToWorkshop WorkshopConverter { get; private set; }

        // Vanilla compiling stuff
        readonly Dictionary<VanillaVariableCollection, IAnalyzedVanillaCollection> analyzedVanillaVariables = new();
        readonly DefaultVariableReport defaultVanillaVariables = new();
        public GroupSettingValue WorkshopSettings { get; } = new();

        // Project wide items
        readonly List<Var> rulesetVariables = new();

        /// <summary>The globalvars, playervars and teamvars, in the order they are declared.</summary>
        public IReadOnlyList<Var> RulesetVariables => rulesetVariables;

        public DeltinScript(TranslateSettings translateSettings)
        {
            FileGetter = translateSettings.FileGetter;
            Diagnostics = translateSettings.Diagnostics;
            SettingsSource = translateSettings.SourcedSettings.Uri;
            Settings = translateSettings.SourcedSettings.Settings ?? DsTomlSettings.Default;
            Language = translateSettings.OutputLanguage;
            TestBuild = translateSettings.TestBuild;
            MeasuringPackage = translateSettings.MeasuringPackage;
            DeadCode = new DeadCode(this);
            // The build: the symbols #if tests (Directives.cs) and the maps it is for (MapBuilds.cs).
            ParserSettings = Compiler.Parse.ParserSettings.ForSymbols(Settings.Symbols);
            var unknownMaps = new List<string>();
            MapBuild = MapBuild.For(Settings.Maps, unknownMaps);

            VarCollection = new(new(Settings.VariablePrefix), Settings.VariableTemplate);
            SubroutineCollection = new(new(Settings.SubroutinePrefix));

            Types = new ScriptTypes(this);
            Types.GetDefaults();

            GlobalScope = new Scope("global scope");
            RulesetScope = GlobalScope.Child();
            RulesetScope.PrivateCatch = true;
            Types.AddTypesToScope(GlobalScope);
            Namespaces = AddComponent<NamespacesComponent>();

            var entryPoint = translateSettings.EntryPoint;
            if (SettingsSource is not null && Settings.EntryPoint is not null)
            {
                string path = Extras.CombinePathWithDotNotation(SettingsSource.LocalPath, Settings.EntryPoint);
                if (path is not null)
                    entryPoint = new Uri(path);
            }
            // The project's packages, so that import "@name" finds them (Packages.cs).
            PackageUse = new PackageUse(this, translateSettings, entryPoint);
            Importer = new Importer(this, FileGetter);
            Importer.FromEntryPoint(this, entryPoint);
            PackageUse.ReportResolution(entryPoint);

            if (unknownMaps.Count > 0)
                Diagnostics.FromUri(entryPoint).Error((unknownMaps.Count == 1 ? "'" + unknownMaps[0] + "' isn't a map" : string.Join(", ", unknownMaps.Select(map => "'" + map + "'")) + " aren't maps") +
                    ": the build's maps are written as OSTW writes them, like Hanamura or Kings_Row", DocRange.Zero);

            Translate();
            if (!translateSettings.AnalyzeOnly && !Diagnostics.ContainsErrors())
                try
                {
                    ToWorkshop(translateSettings.AdditionalRules);
                }
                catch (Exception ex)
                {
                    WorkshopCode = "An exception was thrown while translating to workshop.\r\n" + ex.ToString();
                }

            // What importing each package adds, checked against what it states (PackageUse.cs).
            PackageUse.Finish(translateSettings, entryPoint);

            // The asserts' hovers, with what each costs in this build (Asserts.cs).
            if (IsComponent<AssertsComponent>(out var asserts))
                asserts.Finish();

            // The tests: compiled with the project in a build of their own, and run in the emulator (Tests.cs).
            if (IsComponent<TestsComponent>(out var tests))
                tests.Run(translateSettings, this);

            foreach (IComponent component in Components)
                if (component is IDisposable disposable)
                    disposable.Dispose();
        }

        private void AddDefaultComponents()
        {
            AddComponent<Pathfinder.PathfinderTypesComponent>();
        }

        private T AddComponent<T>() where T : IComponent, new()
        {
            T newT = new T();

            for (int i = InitComponent.Count - 1; i >= 0; i--)
                if (typeof(T) == InitComponent[i].ComponentType)
                {
                    InitComponent[i].Apply(newT);
                    InitComponent.RemoveAt(i);
                }

            Components.Add(newT);
            newT.Init(this);

            return newT;
        }

        public T GetComponent<T>() where T : IComponent, new()
        {
            foreach (IComponent component in Components)
                if (component is T t)
                    return t;

            return AddComponent<T>();
        }

        public bool IsComponent<T>() where T : IComponent => Components.Any(component => component is T);
        public bool IsComponent<T>(out T component) where T : IComponent
        {
            foreach (IComponent iterateComponent in Components)
                if (iterateComponent is T t)
                {
                    component = t;
                    return true;
                }
            component = default(T);
            return false;
        }

        public void ExecOnComponent<T>(Action<T> apply) where T : IComponent
        {
            // What tests use doesn't count (Tests.cs): the pathfinder's tracking, for one.
            if (!CountsUses)
                return;
            if (IsComponent<T>(out T existing))
                apply.Invoke(existing);
            else
                InitComponent.Add(new InitComponent(typeof(T), component => apply.Invoke((T)component)));
        }

        private readonly List<Variant<RuleAction, VanillaRuleAnalysis>> rules = new();

        void Translate()
        {
            AddComponent<RecursionCheckComponent>();

            Namespaces.Build(Importer.ScriptFiles);

            CollectVanillaSettings();
            CollectTypes();
            CollectVariableReservations();
            CollectVariableDeclarations();

            ElementList.AddWorkshopFunctionsToScope(GlobalScope, Types); // Add workshop methods to global scope.
            GlobalFunctions.GlobalFunctions.Add(this, GlobalScope); // Add built-in methods.

            CollectFunctionDeclarations();
            CollectListeners();
            Namespaces.CheckNames(Importer.ScriptFiles);

            StagedInitiation.Start();

            CollectHooks();
            CollectRules();
            // The tests, last: what they use doesn't count in the build that makes the workshop code (Tests.cs).
            if (Importer.ScriptFiles.Any(script => script.Context.RootItems.Any(item => item.Syntax is TestContext)))
                GetComponent<TestsComponent>().Collect(this);
            // Owned fields no create action sets, in the types or the rules (Destructors.cs).
            if (IsComponent(out OwnedFields ownedFields))
                ownedFields.WarnUnset();

            GetComponent<SymbolLinkComponent>().Collect();
        }

        void CollectTypes()
        {
            foreach (var script in Importer.ScriptFiles)
                foreach (var item in script.Context.RootItems)
                {
                    // The scope of the file's namespace it is written in (Namespaces.cs).
                    var scope = Namespaces.ScopeFor(script, item.Namespace);
                    item.Match(
                        classContext: classContext =>
                        {
                            var newType = IDefinedTypeInitializer.GetInitializer(new ParseInfo(script, this), scope, classContext);
                            scope.AddType(newType);
                            Types.AllTypes.Add(newType);
                            Types.DefinedTypes.Add(newType);
                        },
                        enumContext: enumContext =>
                        {
                            var newEnum = CreateEnum.CreateEnumFromContext(new ParseInfo(script, this), scope, enumContext);
                            scope.AddType(newEnum);
                            Types.AllTypes.Add(newEnum);
                            Types.DefinedTypes.Add(newEnum);
                        },
                        // Machine: a type whose values are its states (with Start, GoTo, Stop, Current and IsRunning), so
                        // variables can hold a state.
                        machine: machineContext => GetComponent<Machines.MachinesComponent>().Declare(new ParseInfo(script, this), scope, machineContext),
                        // Interface: a type whose values are objects of the classes that implement it.
                        interfaceContext: interfaceContext => GetComponent<Interfaces.InterfacesComponent>().Declare(new ParseInfo(script, this), scope, interfaceContext));
                }
        }

        void CollectVariableReservations()
        {
            foreach (ScriptFile script in Importer.ScriptFiles)
            {
                foreach (Token reservation in script.Context.GlobalvarReservations)
                {
                    string text = reservation.GetText().RemoveQuotes();

                    if (Int32.TryParse(text, out int id))
                        VarCollection.Reserve(id, true, script.Diagnostics, reservation.Range);
                    else
                        VarCollection.Reserve(text, true);
                }
                foreach (Token reservation in script.Context.PlayervarReservations)
                {
                    string text = reservation.GetText().RemoveQuotes();

                    if (Int32.TryParse(text, out int id))
                        VarCollection.Reserve(id, false, script.Diagnostics, reservation.Range);
                    else
                        VarCollection.Reserve(text, false);
                }
            }
        }

        void CollectVariableDeclarations()
        {
            foreach (ScriptFile script in Importer.ScriptFiles)
            {
                var scopedVanillaVariables = new VanillaScope();
                foreach (var item in script.Context.RootItems)
                    item.Match(
                    declaration: declaration =>
                    {
                        if (declaration is VariableDeclaration variable)
                        {
                            var variableParseInfo = new ParseInfo(script, this) { ScopedVanillaVariables = scopedVanillaVariables };
                            Var var = new RuleLevelVariable(Namespaces.ScopeFor(script, item.Namespace), new DefineContextHandler(variableParseInfo, variable)).GetVar();

                            // A property's set is a method of the top level (of its namespace).
                            Properties.PropertySetters.Make(variableParseInfo, Namespaces.HandlerFor(script, item.Namespace), null, variable, var);

                            if (var.StoreType != StoreType.None)
                            {
                                rulesetVariables.Add(var);

                                // Add the variable to the player variables scope if it is a player variable.
                                if (var.VariableType == VariableType.Player)
                                    PlayerVariableScope.CopyVariable(var.GetDefaultInstance(null));
                                // A team variable: team values have it (TeamVariables.cs).
                                else if (var.IsTeamVariable)
                                    GetComponent<TeamVariables>().Declared(variableParseInfo, var);

                                // A packed variable: placed with the others in declaration order (Packing.cs).
                                if (var.IsPacked)
                                    GetComponent<PackedVariables>().Declared(var);
                            }
                        }
                    },
                    // Vanilla variable collection. This is collected alongside the OSTW variables
                    // so that the ostw variables can hook into the vanilla variables.
                    variables: vanillaVariables =>
                    {
                        var analysis = VanillaAnalysis.AnalyzeCollection(script, vanillaVariables);

                        // Lets rule-level variables see the vanilla variables in scope.
                        analysis.AddToScope(scopedVanillaVariables);

                        // Link the syntax to the analysis so that the variables are properly scoped
                        // when analyzing the vanilla rules.
                        analyzedVanillaVariables.Add(vanillaVariables, analysis);
                    });
            }
        }

        void CollectFunctionDeclarations()
        {
            // Get the function declarations
            foreach (ScriptFile script in Importer.ScriptFiles)
            {
                var scopedSubroutines = new VanillaScope();
                ParseInfo parseInfo = new(script, this)
                {
                    ScopedVanillaVariables = scopedSubroutines
                };
                foreach (var item in script.Context.RootItems)
                    item.Match(
                    // OSTW function
                    declaration: declaration =>
                    {
                        if (declaration is FunctionContext function)
                            DefinedMethodProvider.GetDefinedMethod(parseInfo, Namespaces.HandlerFor(script, item.Namespace), function, null);
                    },
                    // Vanilla subroutine
                    variables: vanillaCollection =>
                    {
                        var analyzedSubroutineCollection = analyzedVanillaVariables[vanillaCollection];
                        analyzedSubroutineCollection.AddToScope(scopedSubroutines);
                    },
                    // Event: declared like a method (firing it is calling it).
                    eventDeclaration: eventContext => GetComponent<Events.EventsComponent>().Declare(parseInfo, Namespaces.ScopeFor(script, item.Namespace), eventContext),
                    // Sequence: declared as a type, with Start, Stop and IsRunning.
                    sequence: sequenceContext => GetComponent<Sequences.SequencesComponent>().Declare(parseInfo, Namespaces.ScopeFor(script, item.Namespace), sequenceContext),
                    // Machine: declared with the types. Its name can't be a variable's or a method's either.
                    machine: machineContext => GetComponent<Machines.MachinesComponent>().CheckName(parseInfo, Namespaces.ScopeFor(script, item.Namespace), machineContext),
                    // Work queue: declared as a type, with Add, Clear and Count (WorkSpread.cs).
                    workQueue: workQueueContext => GetComponent<WorkSpread.WorkQueuesComponent>().Declare(parseInfo, Namespaces.ScopeFor(script, item.Namespace), workQueueContext),
                    // Show: what its create actions make, kept while its condition holds (Shows.cs).
                    show: showContext => GetComponent<ShowsComponent>().Declare(parseInfo, Namespaces.ScopeFor(script, item.Namespace), showContext),
                    // Save code: declared as a type, with Code, Load, AskForCode and IsAsking (SaveCodes.cs).
                    saveCode: saveCodeContext => GetComponent<SaveCodes.SaveCodesComponent>().Declare(parseInfo, Namespaces.ScopeFor(script, item.Namespace), saveCodeContext)
                );
            }
        }

        /// <summary>Attaches each listener (on Name { ... }) to its event. This happens after every event is declared and
        /// before any block is analyzed, so an event knows all its listeners, in the order they are read.</summary>
        void CollectListeners()
        {
            foreach (ScriptFile script in Importer.ScriptFiles)
                foreach (var item in script.Context.RootItems)
                    item.Match(listener: listener =>
                        GetComponent<Events.EventsComponent>().Listen(new ParseInfo(script, this), Namespaces.ScopeFor(script, item.Namespace), listener));
        }

        void CollectHooks()
        {
            foreach (ScriptFile script in Importer.ScriptFiles)
                foreach (var hookContext in script.Context.Hooks)
                    HookVar.GetHook(new ParseInfo(script, this), Namespaces.ScopeFor(script, script.Context.HookNamespaces.GetValueOrDefault(hookContext)), hookContext);
        }

        void CollectRules()
        {
            VanillaCache.Instance.BeginTracking();
            foreach (ScriptFile script in Importer.ScriptFiles)
            {
                var analyzeVanillaRules = new List<VanillaRule>();
                var scopedVanillaVariables = new VanillaScope();
                foreach (var item in script.Context.RootItems)
                    item.Match(
                    // ostw
                    rule: rule =>
                    {
                        rules.Add(new RuleAction(new ParseInfo(script, this), Namespaces.ScopeFor(script, item.Namespace), rule));
                    },
                    // vanilla
                    vanillaRule: analyzeVanillaRules.Add,
                    // scope vanilla variables
                    variables: syntax =>
                    {
                        if (analyzedVanillaVariables.TryGetValue(syntax, out var analysis))
                            analysis.AddToScope(scopedVanillaVariables);
                    });

                var group = VanillaCache.Instance.GetGroup(script.Uri, new(scopedVanillaVariables));
                var result = new ConcurrentBag<(long I, VanillaRule, VanillaRuleAnalysis, CacheItems, bool)>();
                Parallel.ForEach(analyzeVanillaRules, (vanillaRule, s, i) =>
                {
                    // Search for rule in the cache.
                    if (group.TryGetCacheItem(vanillaRule, out var cache))
                    {
                        result.Add((i, vanillaRule, cache.Value.Analysis, cache.Value.IdeItems, false));
                    }
                    else // Analyze the rule.
                    {
                        var ideItems = new CacheItems();
                        var rule = VanillaAnalysis.AnalyzeRule(script, vanillaRule, scopedVanillaVariables, ideItems);
                        result.Add((i, vanillaRule, rule, ideItems, true));
                    }
                });
                foreach (var (_, syntax, analysis, ide, cache) in result.OrderBy(r => r.I))
                {
                    rules.Add(analysis);
                    ide.AddToScript(script, defaultVanillaVariables);
                    if (cache)
                        group.Cache(syntax, new(analysis, ide));
                }
            }
            VanillaCache.Instance.RemoveUnused();
        }

        void CollectVanillaSettings()
        {
            foreach (var script in Importer.ScriptFiles)
                RootElement.Iter(script.Context.RootItems, vanillaSettings: vanillaSettings =>
                {
                    WorkshopSettings.Merge(AnalyzeSettings.Analyze(script, vanillaSettings));
                });
        }

        public string WorkshopCode { get; private set; }
        public int ElementCount { get; private set; }
        public List<Rule> WorkshopRules { get; private set; }

        void ToWorkshop(Func<VarCollection, Rule[]> addRules)
        {
            // Set up the variable collection.
            VarCollection.Setup();

            // Set up initial global and player rules.
            InitialGlobal = new TranslateRule(this, "Initial Global", RuleEvent.OngoingGlobal);
            InitialPlayer = new TranslateRule(this, "Initial Player", RuleEvent.OngoingPlayer);
            WorkshopRules = new List<Rule>();

            WorkshopConverter = new ToWorkshop(this);
            WorkshopConverter.InitStatic();

            // Init called types.
            foreach (var workshopInit in _workshopInit) workshopInit.WorkshopInit(this);

            // Assign vanilla variables
            foreach (var vanillaVariables in analyzedVanillaVariables.Values)
            {
                vanillaVariables.AssignWorkshopVariables(WorkshopConverter.LinkableVanillaVariables, VarCollection, SubroutineCollection);
            }
            defaultVanillaVariables.Assign(VarCollection, WorkshopConverter.LinkableVanillaVariables);

            // Assign variables at the rule-set level.
            foreach (var variable in rulesetVariables)
            {
                // A team variable: a global variable holding each team's value (TeamVariables.cs).
                if (variable.IsTeamVariable)
                {
                    GetComponent<TeamVariables>().Assign(variable, InitialGlobal.ActionSet);
                    continue;
                }

                var addToInitialRule = GetInitialRule(variable.VariableType == VariableType.Global);

                // A packed variable: bits of a workshop variable shared with other packed variables (Packing.cs).
                if (variable.IsPacked && IsComponent<PackedVariables>(out var packed) && packed.Assign(variable, addToInitialRule.ActionSet) is IGettable packedValue)
                {
                    DefaultIndexAssigner.Add(variable, packedValue);
                    continue;
                }

                // A compressed variable: the rule that decompresses its array sets it (Compression.cs).
                bool compressedArray = variable.IsCompressed && IsComponent<CompressedVariables>(out var compressed) && compressed.Compresses(variable);

                // Assign the variable an index.
                IGettable value = variable
                    .GetDefaultInstance(null)
                    .GetAssigner(new(addToInitialRule.ActionSet))
                    .GetValue(new GettableAssignerValueInfo(addToInitialRule.ActionSet)
                    {
                        SetInitialValue = compressedArray ? SetInitialValue.DoNotSet : SetInitialValue.SetIfExists
                    });
                DefaultIndexAssigner.Add(variable, value);
                if (compressedArray)
                    GetComponent<CompressedVariables>().Assigned(variable, value);

                if (value is IndexReference indexReference)
                    DebugVariables.Add(variable, indexReference);
            }

            // @Hud texts (Tags.cs), now that the variables have their places.
            if (IsComponent<TaggedVariables>(out var taggedVariables))
                taggedVariables.CreateHuds(this);

            // The rule that decompresses @Compressed arrays (Compression.cs), made before the rules, whose
            // Decompressed() reads its flag.
            if (IsComponent<CompressedVariables>(out var compressedVariables))
                compressedVariables.ToWorkshop(this);

            // Parse the rules.
            foreach (var ruleVariant in rules)
            {
                ruleVariant.Match(
                    // OSTW rule
                    ostwRule =>
                    {
                        // A rule template makes a rule for each value of its list (RuleTemplates.cs).
                        var made = new List<Rule>();
                        foreach (var entry in ostwRule.Template is null ? [null] : ostwRule.Template.Entries)
                        {
                            var translate = new TranslateRule(this, ostwRule, entry);
                            Rule newRule = GetRule(translate.GetRule());
                            newRule.Origin = ostwRule.Origin;
                            WorkshopRules.Add(newRule);
                            made.Add(newRule);
                        }
                        ostwRule.ElementCountLens?.RulesParsed(made, ostwRule.Template is not null);
                        DeadCode.Counted(ostwRule.ElementCountLens, made, ostwRule.Template is not null);
                    },
                    // Vanilla rule
                    owRule => owRule.ToElement(new(WorkshopConverter.LinkableVanillaVariables)).Match(
                        WorkshopRules.Add,
                        err =>
                        {
                            throw new Exception(err);
                        }
                    ));
            }

            // The rules of classes, run for each of their objects (ObjectRules.cs).
            GetComponent<ObjectRules>().ToWorkshop(WorkshopConverter);

            // The rules that do the work added to work queues (WorkSpread.cs).
            if (IsComponent<WorkSpread.WorkQueuesComponent>(out var workQueues))
                workQueues.ToWorkshop(WorkshopConverter);

            // The rules of shows, and the one that cleans up after players who leave (Shows.cs).
            if (IsComponent<ShowsComponent>(out var shows))
                shows.ToWorkshop(WorkshopConverter);

            // In the test build, each test's rule (Tests.cs).
            if (TestBuild && IsComponent<TestsComponent>(out var tests))
                tests.ToWorkshop(WorkshopConverter);

            // The keypad of save codes a rule asks for (SaveCodes.cs).
            if (IsComponent<SaveCodes.SaveCodesComponent>(out var saveCodes))
                saveCodes.ToWorkshop(WorkshopConverter);

            GetComponent<AutoCompileSubroutine>().ToWorkshop(WorkshopConverter);

            WorkshopConverter.PersistentVariables.ToWorkshop();

            // Complete portable functions
            WorkshopConverter.LambdaBuilder.Complete();
            // Complete validation
            WorkshopConverter.ValidateReferences.Complete();

            // Add built-in rules.
            // The rule that decompresses @Compressed arrays: after the initial rules, before the others.
            if (compressedVariables?.Rule is Rule decompress)
                WorkshopRules.Insert(0, decompress);

            // Initial player
            if (InitialPlayer.Actions.Count > 0)
                WorkshopRules.Insert(0, GetRule(InitialPlayer.GetRule()));

            // Initial global
            if (InitialGlobal.Actions.Count > 0)
                WorkshopRules.Insert(0, GetRule(InitialGlobal.GetRule()));

            // Additional
            if (addRules != null)
                WorkshopRules.AddRange(addRules.Invoke(VarCollection).Where(rule => rule != null));

            // Order the workshop rules by priority.
            WorkshopRules = WorkshopRules.OrderBy(wr => wr.Priority).ToList();

            // A build for some maps: its tests of the current map are worked out, and rules for other maps left out.
            WorkshopRules = MapBuild.Apply(WorkshopRules);

            // Dead code: variables never used, rules and branches that never run, subroutines never called (DeadCode.cs).
            // Not when measuring what a package costs: that is what it adds at most.
            if (Settings.OptimizeOutput && Settings.RemoveDeadCode && !MeasuringPackage)
                WorkshopRules = DeadCode.Apply(WorkshopRules);

            // Get the final workshop string.
            WorkshopBuilder result = new WorkshopBuilder(Language, Settings.CStyleWorkshopOutput, Settings.CompileMiscellaneousComments, Settings.UseTabsInWorkshopOutput);

            // Get the custom game settings.
            WorkshopSettings.ToWorkshopTop(result);

            // Get the variables.
            VarCollection.ToWorkshop(result);
            result.AppendLine();

            // Get the subroutines.
            SubroutineCollection.ToWorkshop(result);

            // Get the rules.
            for (int i = 0; i < WorkshopRules.Count; i++)
            {
                WorkshopRules[i].ToWorkshop(result);
                ElementCount += WorkshopRules[i].ElementCount();
                if (i != WorkshopRules.Count - 1) result.AppendLine();
            }

            WorkshopCode = result.GetResult();

            // Out file
            if (!string.IsNullOrEmpty(Settings.OutFile) && SettingsSource != null)
            {
                // Path to out file.
                var outFile = Extras.CombinePathWithDotNotation(SettingsSource.LocalPath, Settings.OutFile);
                var fi = new FileInfo(outFile);
                fi.Directory.Create();
                File.WriteAllText(fi.FullName, WorkshopCode);
            }
        }

        public Rule GetRule(Rule rule)
        {
            if (Settings.OptimizeOutput)
                rule = rule.Optimized();
            return rule;
        }

        public ScriptFile ScriptFromUri(Uri uri) => Importer.ScriptFiles.FirstOrDefault(script => script.Uri.Compare(uri));

        private TranslateRule GetInitialRule(bool isGlobal)
        {
            return isGlobal ? InitialGlobal : InitialPlayer;
        }

        // Workshop init
        private readonly List<IWorkshopInit> _workshopInit = new List<IWorkshopInit>();
        public void AddWorkshopInit(IWorkshopInit workshopInit)
        {
            if (!_workshopInit.Contains(workshopInit))
                _workshopInit.Add(workshopInit);
        }

        Scope IScopeProvider.GetObjectBasedScope() => RulesetScope;
        Scope IScopeProvider.GetStaticBasedScope() => RulesetScope;
        void IScopeAppender.AddObjectBasedScope(IMethod function) => RulesetScope.AddNativeMethod(function);
        void IScopeAppender.AddStaticBasedScope(IMethod function) => RulesetScope.AddNativeMethod(function);
        void IScopeAppender.AddObjectBasedScope(IVariableInstance variable) => RulesetScope.AddNativeVariable(variable);
        void IScopeAppender.AddStaticBasedScope(IVariableInstance variable) => RulesetScope.AddNativeVariable(variable);
        IMethod IScopeProvider.GetOverridenFunction(DeltinScript deltinScript, FunctionOverrideInfo functionOverloadInfo) => null;
        IVariableInstance IScopeProvider.GetOverridenVariable(string variableName) => null;
        public void CheckConflict(ParseInfo parseInfo, CheckConflict identifier, DocRange range) => RulesetScope.CheckConflict(parseInfo, identifier, range);
    }

    public interface IComponent
    {
        void Init(DeltinScript deltinScript);
    }

    class InitComponent
    {
        public Type ComponentType { get; }
        public Action<IComponent> Apply { get; }

        public InitComponent(Type componentType, Action<IComponent> apply)
        {
            ComponentType = componentType;
            Apply = apply;
        }
    }
}

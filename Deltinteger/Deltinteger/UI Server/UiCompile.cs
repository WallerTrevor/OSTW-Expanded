#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse;
using Deltin.Deltinteger.LanguageServer.Settings;

namespace Deltin.Deltinteger.Ui;

/// <summary>Compiles and decompiles for the editor.</summary>
static class UiCompile
{
    /// <summary>Compiles a project from its entry file. Files the user changed but has not saved are given as
    /// buffers (full path to text); every other file the script imports is read from disk.</summary>
    public static object Compile(string entryPath, Dictionary<string, string> buffers, Parse.Settings.DsTomlSettings build, Uri? buildSource = null)
    {
        var stopwatch = Stopwatch.StartNew();

        var sources = new List<IFileGetter>();
        foreach (var buffer in buffers)
            sources.Add(new StaticFileGetter(new Uri(buffer.Key), buffer.Value));
        sources.Add(new LsFileGetter(null, new DefaultSettingsResolver()));

        var diagnostics = new Diagnostics();
        // The build: ds.toml's symbols, maps and packages (UiBuild.cs).
        var script = new DeltinScript(new TranslateSettings(new Uri(entryPath), diagnostics, new MultiSourceFileGetter(sources.ToArray())) { SourcedSettings = new(buildSource, build) });

        var diagnosticList = new List<object>();
        foreach (var file in diagnostics.GetPublishDiagnostics())
            foreach (var diagnostic in file.Diagnostics)
                diagnosticList.Add(new
                {
                    file = file.Uri.ToUri().LocalPath,
                    message = diagnostic.Message,
                    severity = (diagnostic.Severity?.ToString() ?? "Error").ToLowerInvariant(),
                    r = new[] { diagnostic.Range.Start.Line, diagnostic.Range.Start.Character, diagnostic.Range.End.Line, diagnostic.Range.End.Character }
                });

        // The compiler puts a crash report where the workshop code would go.
        string? code = script.WorkshopCode;
        string? crash = null;
        if (code is not null && code.StartsWith("An exception was thrown"))
        {
            crash = code;
            code = null;
        }

        var (globals, players, teams, enums) = ScriptNames(script);

        return new
        {
            code,
            crash,
            globals,
            players,
            // Team variables (TeamVariables.cs), read on team values by their names alone.
            teams,
            enums,
            events = ScriptEvents(script),
            sequences = ScriptSequences(script),
            // Work queues (Parse/WorkSpread.cs): their values and pace, for wording adding work and for the picker.
            workQueues = ScriptWorkQueues(script),
            // Shows (Parse/Shows.cs): whom each is for, and their names, which a new show can't take.
            shows = ScriptShows(script),
            extensions = ScriptExtensions(script),
            machines = ScriptMachines(script),
            interfaces = ScriptInterfaces(script),
            // Entity queries (EntityQueries.cs): each class's and interface's All, Count and Where, the classes they give,
            // what a use costs and where the game uses them, for the QUERIES card and the picker.
            queries = ScriptQueries(script),
            namespaces = ScriptNamespaces(script),
            owned = ScriptOwned(script),
            // Packed variables (Parse/Packing.cs): the workshop variables they share, their bits and what each use costs.
            packed = ScriptPacked(script),
            // Compressed arrays (Parse/Compression.cs): how each is kept and what it costs, and the arrays written out
            // that compressing would make smaller.
            compressed = ScriptCompressed(script),
            // Rule templates (Parse/RuleTemplates.cs): the rules each makes, and its names' types.
            templates = ScriptTemplates(script),
            // Tests (Parse/Tests.cs): how each went in the emulator when the project compiled, for the outline, its page and
            // the status, and how long running them all took.
            tests = ScriptTests(script),
            // Save codes (Parse/SaveCodes): what each keeps of its variables, how long its codes are and what it costs, for
            // its page, the outline and the picker.
            saveCodes = ScriptSaveCodes(script),
            testsMilliseconds = script.IsComponent<TestsComponent>(out var testsComponent) ? testsComponent.Milliseconds : 0,
            // Asserts (Parse/Asserts.cs): whether this build checks the game's (it has DEBUG), what they cost, and each one's
            // place and cost, for its row and the Build box.
            asserts = ScriptAsserts(script),
            // Dead code (Parse/DeadCode.cs): whether this build left it out, the elements that saved, and what was left out
            // and where, for the Build box, its page, the outline's tags and the faded parts of ifs.
            deadCode = ScriptDeadCode(script),
            // Packages (Parse/Packages.cs): the version of each the build uses, where it is, how it stands with ds.lock,
            // and what importing it adds against what it states.
            packages = UiPackages.OfCompile(script),
            // The compiled files in the order the compiler read them: the order rules and listeners run in.
            fileOrder = FileOrder(script),
            elementCount = script.ElementCount,
            // A build for some maps (MapBuilds.cs): the rules it left out, there for other maps.
            leftOutRules = script.MapBuild.ForAllMaps ? null : script.MapBuild.LeftOutRules,
            // The build compiled, as the build API gives it: the editor reads ds.toml again when it was changed elsewhere.
            build = new
            {
                symbols = build.Symbols ?? new(),
                maps = (build.Maps ?? new()).Select(name => MapBuild.FindMap(name)?.CodeName() ?? name).ToArray(),
                // Dead code (DeadCode.cs): ds.toml's remove_dead_code and optimize_output, as the build API gives them.
                deadCode = build.RemoveDeadCode,
                optimize = build.OptimizeOutput
            },
            hasErrors = diagnostics.ContainsErrors(),
            diagnostics = diagnosticList,
            milliseconds = stopwatch.ElapsedMilliseconds
        };
    }

    /// <summary>The names of every global and player variable and every enum in the compiled files, imports from
    /// outside the project folder included, so the editor can write them the way the workshop does ("Global.Score").</summary>
    static (string[] globals, string[] players, string[] teams, SortedDictionary<string, string[]> enums) ScriptNames(DeltinScript script)
    {
        var globals = new SortedSet<string>();
        var players = new SortedSet<string>();
        var teams = new SortedSet<string>();
        var enums = new SortedDictionary<string, string[]>();
        try
        {
            foreach (var file in script.Importer.ScriptFiles)
                if (file.Context?.RootItems is not null)
                    foreach (var item in file.Context.RootItems)
                    {
                        // One in a namespace goes by its whole name, Shapes.count. Player variables are read on players,
                        // by their names alone, whatever namespace they are in.
                        string? ns = item.Syntax is object syntax ? script.Namespaces?.EditorNamespace(syntax) : null;
                        string Whole(string name) => ns is null ? name : ns + "." + name;
                        item.Match(
                            declaration: declaration =>
                            {
                                if (declaration is not VariableDeclaration variable || variable.Identifier?.Text is not string name) return;
                                if (variable.Attributes?.GlobalVar is not null) globals.Add(Whole(name));
                                else if (variable.Attributes?.PlayerVar is not null) players.Add(name);
                                else if (variable.Attributes?.TeamVar is not null) teams.Add(name);
                            },
                            enumContext: enumContext =>
                            {
                                if (enumContext.Identifier?.Text is string name)
                                    enums[Whole(name)] = enumContext.Values.Select(value => value.Identifier?.Text).OfType<string>().ToArray();
                            });
                    }
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return (globals.ToArray(), players.ToArray(), teams.ToArray(), enums);
    }

    /// <summary>An item's name as the editor knows it: with its namespace before it (Shapes.Moved), unless code anywhere can
    /// write it by its name alone (at a project's top level, or the library's).</summary>
    static string EditorKey(DeltinScript script, object syntax, string name) =>
        script.Namespaces?.EditorNamespace(syntax) is string ns ? ns + "." + name : name;

    /// <summary>Every namespace of the project, and the library's when it is imported: their whole names, where each is
    /// first written, and whether it is the library's.</summary>
    static object[] ScriptNamespaces(DeltinScript script)
    {
        try
        {
            return script.Namespaces?.AllNamespaces().Select(found => (object)new
            {
                name = found.Name,
                file = found.File,
                line = found.Line,
                lib = found.Library ? true : (bool?)null
            }).ToArray() ?? [];
        }
        catch (Exception) { return []; }
    }

    /// <summary>The project's packed variables (Parse/Packing.cs), by the workshop variable they share, global ones first:
    /// each one's bits, what it holds, how the workshop reads it and the elements each use costs more than a variable of
    /// its own, so the editor can show the cost beside it.</summary>
    static object[] ScriptPacked(DeltinScript script)
    {
        try
        {
            if (!script.IsComponent<PackedVariables>(out var component)) return [];
            var namespaces = DeclarationNamespaces(script);

            return component.Storages.Where(storage => storage.Places.Count > 0).Select(storage =>
            {
                // The workshop variable's name: packed, packed2... (_packed when one of the project's variables is named packed).
                string name = storage.Variable?.WorkshopVariable.Name ?? storage.CodeName;
                string written = (storage.IsGlobal ? "Global." : "Event Player.") + name;
                return (object)new
                {
                    kind = storage.IsGlobal ? "global" : "player",
                    name,
                    used = storage.Used,
                    vars = storage.Places.Select(place =>
                    {
                        var var = place.Var;
                        var (read, set, add) = place.Costs();
                        string? ns = var.DefinedAt is { } at && storage.IsGlobal
                            ? namespaces.GetValueOrDefault((at.uri.LocalPath, at.range.Start.Line, at.range.Start.Character))
                            : null;
                        return new
                        {
                            name = ns is null ? var.Name : ns + "." + var.Name,
                            type = var.CodeType?.GetName(),
                            offset = place.Offset,
                            bits = place.Range.Bits,
                            min = place.Range.Min,
                            max = place.Range.Max,
                            // How the workshop reads it: Round To Integer(Global.packed / 2, Down) % 16.
                            read = place.ReadInWords(written),
                            alone = place.Alone ? true : (bool?)null,
                            costs = new { read, set, add },
                            file = var.DefinedAt?.uri.LocalPath,
                            line = var.DefinedAt?.range.Start.Line
                        };
                    }).ToArray()
                };
            }).ToArray();
        }
        catch (Exception) { return []; }
    }

    /// <summary>A global variable in a namespace goes by its whole name (Shapes.count): the namespace of each declaration,
    /// by where its name is written.</summary>
    static Dictionary<(string, int, int), string?> DeclarationNamespaces(DeltinScript script)
    {
        var namespaces = new Dictionary<(string, int, int), string?>();
        foreach (var file in script.Importer.ScriptFiles)
            if (file.Context?.RootItems is not null)
                foreach (var item in file.Context.RootItems)
                    if (item.Syntax is VariableDeclaration { Identifier: { } identifier } declaration)
                        namespaces[(file.Uri.LocalPath, identifier.Range.Start.Line, identifier.Range.Start.Character)] = script.Namespaces?.EditorNamespace(declaration);
        return namespaces;
    }

    /// <summary>
    /// The project's compressed arrays (Parse/Compression.cs), in the order they decompress: each one's values, text,
    /// precision and elements written out and compressed; what they share and how many ticks they take; and the arrays
    /// written out that compressing would make smaller, with what it would save. Null when there are neither.
    /// </summary>
    static object? ScriptCompressed(DeltinScript script)
    {
        try
        {
            var candidates = CompressedVariables.Candidates(script);
            bool any = script.IsComponent<CompressedVariables>(out var component) && component.Arrays.Any();
            if (!any && candidates.Count == 0) return null;
            var namespaces = DeclarationNamespaces(script);
            string NameOf(Var var) => var.DefinedAt is { } at && namespaces.GetValueOrDefault((at.uri.LocalPath, at.range.Start.Line, at.range.Start.Character)) is string ns
                ? ns + "." + var.Name : var.Name;
            object Kept(CompressedArray array) => new
            {
                items = array.Count,
                kind = array.Vectors ? "vectors" : "numbers",
                strings = array.Strings.Length,
                itemLength = array.ItemLength,
                precision = array.Step?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                mostMoved = array.Step is null ? (double?)null : Math.Round(array.MostMoved, 10)
            };
            return new
            {
                ticks = any ? component!.Ticks : 0,
                shared = any ? component!.Shared : 0,
                arrays = any ? component!.Arrays.Select(array =>
                {
                    var (written, own) = component.Costs(array);
                    return (object)new
                    {
                        name = NameOf(array.Var),
                        kept = Kept(array),
                        written,
                        own,
                        file = array.Var.DefinedAt?.uri.LocalPath,
                        line = array.Var.DefinedAt?.range.Start.Line
                    };
                }).ToArray() : [],
                candidates = candidates.Select(candidate => new
                {
                    name = NameOf(candidate.Var),
                    kept = Kept(candidate.Array),
                    written = candidate.Written,
                    own = candidate.Own,
                    sharedMore = candidate.SharedMore,
                    saves = candidate.Saves
                }).ToArray()
            };
        }
        catch (Exception) { return null; }
    }

    static string[] FileOrder(DeltinScript script)
    {
        try { return script.Importer.ScriptFiles.Select(file => file.Uri.LocalPath).ToArray(); }
        catch (Exception) { return []; }
    }

    /// <summary>Every event in the compiled files, imports from outside the project folder included: its parameters,
    /// subroutine and how many listeners it has, so the editor can word firing it and offer it in the picker.</summary>
    static SortedDictionary<string, object> ScriptEvents(DeltinScript script)
    {
        var events = new SortedDictionary<string, object>();
        try
        {
            if (!script.IsComponent<Parse.Events.EventsComponent>(out var component)) return events;
            foreach (var eventProvider in component.Events)
                events[EditorKey(script, eventProvider.Context, eventProvider.Name)] = new
                {
                    name = eventProvider.Name,
                    ns = script.Namespaces?.EditorNamespace(eventProvider.Context),
                    @params = eventProvider.ParameterProviders.Select((parameter, i) => new
                    {
                        name = parameter.Name,
                        type = parameter.Type?.GetName(),
                        // The default value as written, for a parameter that can be left out.
                        def = eventProvider.Context.Parameters[i].InitialValue is null ? null : "default",
                        attrs = parameter.Attributes.Ref ? new[] { "ref" } : parameter.Attributes.In ? new[] { "in" } : null
                    }).ToArray(),
                    subroutine = eventProvider.SubroutineName,
                    doc = eventProvider.Context.MetaComment?.GetContents(),
                    // Where its listeners are, in the order they run.
                    listeners = eventProvider.Listeners.Select(listener => new
                    {
                        file = listener.Script.Uri.LocalPath,
                        line = listener.Context.EventName.Range.Start.Line
                    }).ToArray(),
                    file = eventProvider.DefinedAt.uri.LocalPath
                };
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return events;
    }

    /// <summary>Every sequence in the compiled files, imports from outside the project folder included: its parameters
    /// and whether it runs for each player, so the editor can word starting it and offer it in the picker.</summary>
    static SortedDictionary<string, object> ScriptSequences(DeltinScript script)
    {
        var sequences = new SortedDictionary<string, object>();
        try
        {
            if (!script.IsComponent<Parse.Sequences.SequencesComponent>(out var component)) return sequences;
            foreach (var sequence in component.Sequences)
                sequences[EditorKey(script, sequence.Context, sequence.Name)] = new
                {
                    name = sequence.Name,
                    ns = script.Namespaces?.EditorNamespace(sequence.Context),
                    @params = sequence.ParameterProviders.Select((parameter, i) => new
                    {
                        name = parameter.Name,
                        type = parameter.Type?.GetName(),
                        // A parameter with a default value can be left out.
                        def = sequence.Context.Parameters[i].InitialValue is null ? null : "default"
                    }).ToArray(),
                    playervar = sequence.IsPlayer,
                    doc = sequence.Context.MetaComment?.GetContents(),
                    file = sequence.DefinedAt.uri.LocalPath
                };
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return sequences;
    }

    /// <summary>Every work queue in the compiled files, imports from outside the project folder included: its values and
    /// pace, so the editor can word adding work and offer it in the picker.</summary>
    static SortedDictionary<string, object> ScriptWorkQueues(DeltinScript script)
    {
        var queues = new SortedDictionary<string, object>();
        try
        {
            if (!script.IsComponent<Parse.WorkSpread.WorkQueuesComponent>(out var component)) return queues;
            foreach (var queue in component.Queues)
                queues[EditorKey(script, queue.Context, queue.Name)] = new
                {
                    name = queue.Name,
                    ns = script.Namespaces?.EditorNamespace(queue.Context),
                    @params = queue.ParameterProviders.Select((parameter, i) => new
                    {
                        name = parameter.Name,
                        type = parameter.Type?.GetName(),
                        // A parameter with a default value can be left out.
                        def = queue.Context.Parameters[i].InitialValue is null ? null : "default"
                    }).ToArray(),
                    doc = queue.Context.MetaComment?.GetContents(),
                    file = queue.DefinedAt.uri.LocalPath
                };
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return queues;
    }

    /// <summary>Every save code in the compiled files, imports from outside the project folder included: what it keeps of
    /// each variable, its codes' lengths (none when an entry has an error), which of its methods the game uses, and the
    /// elements of the rules it adds: its own two subroutines, the two every save code shares, and the keypad's.</summary>
    static SortedDictionary<string, object> ScriptSaveCodes(DeltinScript script)
    {
        var saveCodes = new SortedDictionary<string, object>();
        try
        {
            if (!script.IsComponent<Parse.SaveCodes.SaveCodesComponent>(out var component)) return saveCodes;
            int Elements(Func<string, bool> named) => script.WorkshopRules.Where(rule => named(rule.Name)).Sum(rule => rule.ElementCount());
            int shared = Elements(name => name is "Save codes: make" or "Save codes: check");
            int keypad = Elements(name => name.StartsWith("Save codes: keypad"));
            foreach (var saveCode in component.SaveCodes)
            {
                var layout = saveCode.Layout;
                saveCodes[EditorKey(script, saveCode.Context, saveCode.Name)] = new
                {
                    name = saveCode.Name,
                    ns = script.Namespaces?.EditorNamespace(saveCode.Context),
                    playervar = saveCode.IsPlayer ? true : (bool?)null,
                    fields = saveCode.Fields.Select(field => new
                    {
                        name = field.Name,
                        // "Boolean", "Number" or "Enum".
                        kind = field.Kind.ToString(),
                        min = field.Min,
                        max = field.Max,
                        length = field.Length,
                        @enum = field.EnumName,
                        bits = Math.Round(Math.Log2(field.Span) * field.Count, 2)
                    }).ToArray(),
                    // Characters without dashes: the longest code, and the codes of the lowest values and of the highest.
                    mostLength = layout?.MostLength,
                    bits = layout is null ? (double?)null : Math.Round(layout.Bits, 2),
                    lowest = layout?.Encode(saveCode.Salt, new double[layout.Spans.Count]),
                    highest = layout?.Encode(saveCode.Salt, layout.Spans.Select(span => span - 1).ToArray()),
                    // Whether the game (not only tests) makes codes, loads them or asks for them.
                    coded = saveCode.IsCoded ? true : (bool?)null,
                    loaded = saveCode.IsLoaded ? true : (bool?)null,
                    asked = saveCode.IsAskedFor ? true : (bool?)null,
                    own = Elements(name => name == "Save code: " + saveCode.Name + " (code)" || name == "Save code: " + saveCode.Name + " (load)"),
                    shared,
                    keypad = saveCode.IsAskedFor ? keypad : 0,
                    doc = saveCode.Context.MetaComment?.GetContents(),
                    file = saveCode.DefinedAt.uri.LocalPath
                };
            }
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return saveCodes;
    }

    /// <summary>Every show in the compiled files, imports from outside the project folder included: whom it is for, so
    /// the editor knows the names in use.</summary>
    static SortedDictionary<string, object> ScriptShows(DeltinScript script)
    {
        var shows = new SortedDictionary<string, object>();
        try
        {
            if (!script.IsComponent<Parse.ShowsComponent>(out var component)) return shows;
            foreach (var show in component.All)
                shows[EditorKey(script, show.Context, show.Name)] = new
                {
                    name = show.Name,
                    ns = script.Namespaces?.EditorNamespace(show.Context),
                    forEach = show.ForEachPlayer ? true : (bool?)null,
                    doc = show.Context.MetaComment?.GetContents(),
                    file = show.DefinedAt.uri.LocalPath
                };
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return shows;
    }

    /// <summary>Every rule template in the compiled files (Parse/RuleTemplates.cs), found by where its 'rule' is written:
    /// its names and their types, the macro holding its list if one does, and the rules it makes, each with its name and
    /// the Team and Player a name gives it.</summary>
    static object[] ScriptTemplates(DeltinScript script)
    {
        try
        {
            if (!script.IsComponent<Parse.RuleTemplates>(out var component)) return [];
            return component.All.Select(template => (object)new
            {
                file = template.RuleAt.uri.LocalPath,
                line = template.RuleAt.range.Start.Line,
                character = template.RuleAt.range.Start.Character,
                names = template.Names.Select(name => name.Name).ToArray(),
                types = template.Names.Select(name => name.CodeType?.GetName()).ToArray(),
                macro = template.Macro,
                rules = template.Entries.Select(entry => new
                {
                    name = entry.Name,
                    team = entry.Team?.ToString(),
                    player = entry.Player?.ToString()
                }).ToArray()
            }).ToArray();
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
            return [];
        }
    }

    /// <summary>The game's asserts (Parse/Asserts.cs): whether this build checks them (it has DEBUG), what they add in all,
    /// whether the project has an assert of its own (then the name is its, not the built-in), and each one's call (the
    /// whole assert(...)), the times it was compiled and the elements it adds.</summary>
    static object? ScriptAsserts(DeltinScript script)
    {
        try
        {
            bool own = script.RulesetScope.GetAllVariables("assert", false).Any();
            if (!script.IsComponent<AssertsComponent>(out var asserts))
                return new { @checked = script.ParserSettings.Symbols.Contains(AssertsComponent.Symbol), count = 0, elements = 0, own, list = Array.Empty<object>() };
            var game = asserts.Game.Where(info => info.CallRange is not null).ToArray();
            return new
            {
                @checked = asserts.Checked,
                count = game.Length,
                elements = asserts.Elements,
                own,
                list = game.Select(info => (object)new
                {
                    file = info.Script.Uri.LocalPath,
                    r = new[] { info.CallRange!.Start.Line, info.CallRange.Start.Character, info.CallRange.End.Line, info.CallRange.End.Character },
                    compiled = info.Compiled,
                    elements = info.Elements
                }).ToArray()
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Dead code (Parse/DeadCode.cs): whether ds.toml has it left out (remove_dead_code) and whether this build did
    /// (it needs optimize_output), the elements before and after, the names of what was left out, and each finding with
    /// its kind ("unused", "unset", "never runs", "branch", "uncalled", "nothing left"), its file, where it is named (r) and
    /// all of it (whole).</summary>
    static object? ScriptDeadCode(DeltinScript script)
    {
        try
        {
            var dead = script.DeadCode;
            static int[] Range(Compiler.DocRange range) => [range.Start.Line, range.Start.Character, range.End.Line, range.End.Character];
            return new
            {
                on = script.Settings.RemoveDeadCode,
                optimized = script.Settings.OptimizeOutput,
                ran = dead.Ran,
                before = dead.ElementsBefore,
                after = dead.ElementsAfter,
                saved = dead.ElementsSaved,
                neverUsed = dead.NeverUsed,
                neverSet = dead.NeverSet,
                neverRun = dead.NeverRun,
                neverCalled = dead.NeverCalled,
                nothingLeft = dead.NothingLeft,
                branches = dead.Branches,
                findings = dead.Findings().Select(finding => (object)new
                {
                    kind = finding.Kind,
                    name = finding.Name,
                    file = finding.Location.uri.LocalPath,
                    r = Range(finding.Location.range),
                    whole = finding.Whole is null ? null : Range(finding.Whole.range)
                }).ToArray()
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Every test of the project (Parse/Tests.cs), in the order they are written: its players and asserts, and how
    /// it went when it ran in the emulator (null when the tests didn't run), with the assert that failed.</summary>
    static object[] ScriptTests(DeltinScript script)
    {
        try
        {
            if (!script.IsComponent<TestsComponent>(out var component)) return [];
            return component.All.Select(test => (object)new
            {
                name = test.Name,
                ns = script.Namespaces?.EditorNamespace(test.Context),
                players = test.Players,
                asserts = test.Asserts.Count,
                file = test.DefinedAt.uri.LocalPath,
                line = test.DefinedAt.range.Start.Line,
                status = test.Result?.Status switch
                {
                    null => null,
                    TestStatus.Passed => "passed",
                    TestStatus.Failed => "failed",
                    TestStatus.DidNotFinish => "didNotFinish",
                    TestStatus.CouldNotRun => "couldNotRun",
                    _ => "notRun"
                },
                // Why it failed, couldn't run or wasn't run; null when it passed.
                message = test.Result?.Message,
                ticks = test.Result?.Ticks,
                seconds = test.Result is null ? (double?)null : Math.Round(test.Result.Seconds, 3),
                ms = test.Result?.Milliseconds,
                // Its notes: the project's rules that stopped in the emulator, and the world actions left out.
                stopped = test.Result?.Stopped,
                leftOut = test.Result?.LeftOut,
                log = test.Result?.Log,
                // The assert that failed: its file and its condition, and whether it is in the game's code (Asserts.cs), not the
                // test's own.
                failed = test.Result?.FailedAssert is { } failed ? new
                {
                    file = failed.Script.Uri.LocalPath,
                    r = new[] { failed.Range.Start.Line, failed.Range.Start.Character, failed.Range.End.Line, failed.Range.End.Character },
                    game = failed.Test is null
                } : null
            }).ToArray();
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
            return [];
        }
    }

    /// <summary>Every extension method in the compiled files, imports from outside the project folder included, by name
    /// (one name can have overloads): the type it is called on and its other parameters, so the editor can word
    /// EventPlayer().Heal(50) as the call Heal(Event Player, 50) and offer it in the picker.</summary>
    static SortedDictionary<string, List<object>> ScriptExtensions(DeltinScript script)
    {
        var extensions = new SortedDictionary<string, List<object>>();
        try
        {
            if (!script.IsComponent<ExtensionMethodsComponent>(out var component)) return extensions;
            foreach (var method in component.Methods)
            {
                if (!extensions.TryGetValue(method.Name, out var overloads))
                    extensions[method.Name] = overloads = new List<object>();
                var parameters = method.Context.Parameters;
                overloads.Add(new
                {
                    // Code calls it on a value only where its namespace's names are seen (in it, or with using).
                    ns = script.Namespaces?.EditorNamespace(method.Context),
                    thisType = method.ParameterProviders[0].Type?.GetName(),
                    thisName = method.ParameterProviders[0].Name,
                    // The parameters after the one it is called on.
                    @params = method.ParameterProviders.Skip(1).Select((parameter, i) => new
                    {
                        name = parameter.Name,
                        type = parameter.Type?.GetName(),
                        // A parameter with a default value can be left out.
                        def = parameters[i + 1].InitialValue is null ? null : "default"
                    }).ToArray(),
                    // What it gives back, or null for a void function.
                    ret = method.ReturnType?.GetName(),
                    macro = method.Context.MacroValue is not null,
                    subroutine = method.SubroutineName,
                    doc = method.Context.MetaComment?.GetContents(),
                    file = method.DefinedAt.uri.LocalPath,
                    line = method.Context.Identifier.Range.Start.Line
                });
            }
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return extensions;
    }

    /// <summary>Every machine in the compiled files, imports from outside the project folder included: its states and
    /// whether it runs for each player, so the editor can word changing its state and offer it in the picker.</summary>
    static SortedDictionary<string, object> ScriptMachines(DeltinScript script)
    {
        var machines = new SortedDictionary<string, object>();
        try
        {
            if (!script.IsComponent<Parse.Machines.MachinesComponent>(out var component)) return machines;
            foreach (var machine in component.Machines)
                machines[EditorKey(script, machine.Context, machine.Name)] = new
                {
                    name = machine.Name,
                    ns = script.Namespaces?.EditorNamespace(machine.Context),
                    states = machine.States.Select(state => state.Name).ToArray(),
                    playervar = machine.IsPlayer,
                    doc = machine.Context.MetaComment?.GetContents(),
                    file = machine.DefinedAt.uri.LocalPath
                };
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return machines;
    }

    /// <summary>The owned fields of the compiled files' classes (Destructors.cs), by "Class.field" (with the class's
    /// namespace before it, if it has one): what each holds, learned from the create actions that set it, and the action
    /// delete destroys it with. Null values for one no create action sets.</summary>
    static SortedDictionary<string, object> ScriptOwned(DeltinScript script)
    {
        var owned = new SortedDictionary<string, object>();
        try
        {
            foreach (var type in script.Types.DefinedTypes.OfType<DefinedClassInitializer>())
            {
                string? ns = script.Namespaces?.EditorNamespace(type.Context);
                foreach (var field in type.DeclaredElements.OfType<Var>().Where(field => field.Owned))
                    owned[(ns is null ? "" : ns + ".") + type.Name + "." + field.Name] = new
                    {
                        kind = field.OwnedKind?.Article,
                        destroy = field.OwnedKind?.Destroy
                    };
            }
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return owned;
    }

    /// <summary>The entity queries (EntityQueries.cs) of every class and interface in the compiled files, by the name the
    /// editor gives it: which of All, Count and Where it has (a member of its own with the name wins), the classes whose
    /// objects they give, what a use costs, and each place the game uses one. A generic class has none.</summary>
    static SortedDictionary<string, object> ScriptQueries(DeltinScript script)
    {
        var queries = new SortedDictionary<string, object>();
        try
        {
            var uses = script.IsComponent<EntityQueriesComponent>(out var component) ? component.Uses : [];
            object Describe(CodeType type)
            {
                var costs = EntityQueries.Costs(script, type);
                return new
                {
                    names = EntityQueries.QueryNames(type),
                    classes = EntityQueries.ClassesOf(script, type),
                    elements = costs is null ? null : new { all = costs.Value.All, count = costs.Value.Count, where = costs.Value.Where },
                    uses = uses.Where(use => use.IsOf(type)).Select(use => new
                    {
                        q = use.Query,
                        file = use.Script.Uri.LocalPath,
                        r = new[] { use.Range.Start.Line, use.Range.Start.Character, use.Range.End.Line, use.Range.End.Character },
                        line = LineOf(use.Script.Document.GetContent(), use.Range.Start.Line)
                    }).OrderBy(use => use.file, StringComparer.Ordinal).ThenBy(use => use.r[0]).ThenBy(use => use.r[1]).ToArray()
                };
            }
            foreach (var initializer in script.Types.DefinedTypes.OfType<DefinedClassInitializer>())
                if (initializer.GenericsCount == 0 && initializer.WorkingInstance is CodeType type)
                    queries[EditorKey(script, initializer.Context, initializer.Name)] = Describe(type);
            if (script.IsComponent<Parse.Interfaces.InterfacesComponent>(out var interfaces))
                foreach (var provider in interfaces.Interfaces)
                    queries[EditorKey(script, provider.Context, provider.Name)] = Describe(provider.Type);
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return queries;
    }

    /// <summary>A line of a file, trimmed, for a list of places.</summary>
    static string LineOf(string text, int line)
    {
        var lines = text.Split('\n');
        if (line < 0 || line >= lines.Length) return "";
        string lineText = lines[line].TrimEnd('\r').Trim();
        return lineText.Length > 160 ? lineText[..160] + "…" : lineText;
    }

    /// <summary>Every interface in the compiled files, imports from outside the project folder included: its own methods,
    /// the interfaces it includes and the classes that say they implement it, so the editor can check a class has every
    /// method and list who implements it.</summary>
    static SortedDictionary<string, object> ScriptInterfaces(DeltinScript script)
    {
        var interfaces = new SortedDictionary<string, object>();
        try
        {
            if (!script.IsComponent<Parse.Interfaces.InterfacesComponent>(out var component)) return interfaces;
            foreach (var provider in component.Interfaces)
                interfaces[provider.Name] = new
                {
                    ns = script.Namespaces?.EditorNamespace(provider.Context),
                    methods = provider.Methods.Select(method => new
                    {
                        name = method.Name,
                        ret = method.ReturnType?.GetName() ?? "void",
                        @params = method.ParameterProviders.Select(parameter => new
                        {
                            name = parameter.Name,
                            type = parameter.Type?.GetName(),
                            attrs = parameter.Attributes.Ref ? new[] { "ref" } : parameter.Attributes.In ? new[] { "in" } : null
                        }).ToArray(),
                        subroutine = method.SubroutineName,
                        doc = method.Context.MetaComment?.GetContents()
                    }).ToArray(),
                    includes = provider.Bases.Select(included => included.Name).ToArray(),
                    implementers = provider.Implementers.ToArray(),
                    doc = provider.Context.MetaComment?.GetContents(),
                    file = provider.DefinedAt.uri.LocalPath
                };
        }
        catch (Exception)
        {
            // A script that failed partway through still gives what it has.
        }
        return interfaces;
    }

    /// <summary>Turns workshop code copied from Overwatch into OSTW.</summary>
    public static object Decompile(string workshopCode)
    {
        var result = Decompiler.Decompiler.DecompileWorkshop(workshopCode);
        if (result.Success) return new { ostw = result.Code };
        if (result.Exception is not null)
            return new { problem = "The decompiler failed: " + result.Exception.Split('\n')[0].Trim() };
        var range = result.ErrorRange;
        return new
        {
            problem = range is null
                ? "It stopped partway through."
                : $"It stopped at line {range.Start.Line + 1}, character {range.Start.Character + 1}."
        };
    }
}

/// <summary>The workshop's values, actions and enumerators, for the editor's search, dropdowns and to show
/// OSTW names in the in-game editor's wording ("ClosestPlayerTo" is shown as "Closest Player To").</summary>
static class UiElements
{
    public static object Export()
    {
        var root = ElementRoot.Instance;
        return new
        {
            values = root.Values.Select(value => Function(value, value.ReturnType)).ToArray(),
            actions = root.Actions.Select(action => Function(action, action.ReturnValue)).ToArray(),
            enums = root.Enumerators.Select(enumerator => new
            {
                name = enumerator.Name,
                hidden = enumerator.Hidden ? true : (bool?)null,
                members = enumerator.Members.Select(member => new { name = member.Name, code = member.CodeName() }).ToArray()
            }).ToArray()
        };
    }

    static object Function(ElementBaseJson element, string? type) => new
    {
        name = element.Name,
        code = element.CodeName(),
        doc = element.Documentation,
        type,
        // Position Of gives a Position, Wait's Time takes Seconds (Kinds.cs).
        kind = element is ElementJsonValue ? Kinds.OfValue(element.Name) : null,
        hidden = element.IsHidden ? true : (bool?)null,
        restricted = element.Restricted,
        @params = element.Parameters?.Select(parameter => new
        {
            name = parameter.Name,
            type = parameter.Type,
            kind = Kinds.OfParameter(element.Name, parameter.Name, parameter.Type),
            def = parameter.HasDefaultValue ? parameter.DefaultValue : null,
            hasDefault = parameter.HasDefaultValue ? true : (bool?)null,
            variableReference = parameter.IsVariableReference ? true : (bool?)null,
            doc = parameter.Documentation
        }).ToArray()
    };
}

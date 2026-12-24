using System;
using System.Linq;
using System.Collections.Generic;
using Deltin.Deltinteger.Parse.Types.Constructors;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.LanguageServer;

namespace Deltin.Deltinteger.Parse
{
    public class DefinedClassInitializer : ClassInitializer, IDefinedTypeInitializer, IDeclarationKey, IGetMeta
    {
        public Location DefinedAt { get; }
        public List<IElementProvider> DeclaredElements { get; } = new List<IElementProvider>();
        public IConstructorProvider<Constructor>[] Constructors { get; private set; }
        /// <summary>Its destructor (Destructors.cs), which delete runs; null when it has none.</summary>
        public DestructorProvider Destructor { get; private set; }
        public ParsedMetaComment Doc { get; }
        /// <summary>The interfaces it says it implements (class Zombie : Enemy, Damageable), read with its meta.</summary>
        public List<Interfaces.ImplementedInterface> Interfaces { get; } = new List<Interfaces.ImplementedInterface>();
        public ScriptFile Script => _parseInfo.Script;
        /// <summary>The class as written.</summary>
        public ClassContext Context => _typeContext;
        /// <summary>'abstract class': only the classes that extend it are made (ClassModifiers.cs).</summary>
        public bool IsAbstract => _typeContext.Abstract is not null;
        /// <summary>'sealed class': no class can extend it.</summary>
        public bool IsSealed => _typeContext.Sealed is not null;

        readonly ValueSolveSource _onReady = new ValueSolveSource();

        readonly ParseInfo _parseInfo;
        readonly ClassContext _typeContext;
        readonly List<Var> _staticVariables = new List<Var>();
        readonly Scope _scope;

        Scope _operationalObjectScope;
        Scope _operationalStaticScope;
        Scope _conflictScope;

        public DefinedClassInitializer(ParseInfo parseInfo, Scope scope, ClassContext typeContext) : base(typeContext.Identifier.GetText())
        {
            _parseInfo = parseInfo;
            _typeContext = typeContext;
            _scope = scope;
            _conflictScope = new Scope(Name);
            MetaGetter = this;
            OnReady = _onReady;
            DefinedAt = parseInfo.Script.GetLocation(typeContext.Identifier.GetRange(typeContext.Range));
            Doc = ParsedMetaComment.FromMetaComment(typeContext.Doc);

            parseInfo.TranslateInfo.StagedInitiation.On(this);

            // Get the generics.
            GenericTypes = AnonymousType.GetGenerics(parseInfo, _typeContext.Generics, this);

            if (typeContext.Identifier)
            {
                parseInfo.Script.AddHover(
                    range: typeContext.Identifier.Range,
                    content: IDefinedTypeInitializer.Hover("class", this));
                parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(typeContext.Identifier.Range, true));
            }
        }

        public void GetMeta()
        {
            // Setup scopes.
            // In the namespace it is written in (Namespaces.cs).
            _operationalStaticScope = _scope.Child(Name);
            _operationalObjectScope = _scope.Child(Name);

            // Add typeargs to scopes.
            foreach (var type in GenericTypes)
            {
                _operationalStaticScope.AddType(new GenericCodeTypeInitializer(type));
                _operationalObjectScope.AddType(new GenericCodeTypeInitializer(type));
            }

            // Their constraints: where T : Damageable (GenericConstraints.cs).
            GenericConstraints.Resolve(_parseInfo, _operationalStaticScope, GenericTypes, _typeContext.Constraints, Name);

            if (IsAbstract && IsSealed)
                _parseInfo.Script.Diagnostics.Error("A class can't be both abstract and sealed: an abstract class is made only through the classes that extend it", _typeContext.Sealed.Range);

            // The class it extends (one at most) and the interfaces it implements, in any order.
            bool extendsAClass = false;
            foreach (var inheritContext in _typeContext.Inheriting)
            {
                // Get the type being inherited.
                var inheriting = TypeFromContext.GetCodeTypeFromContext(_parseInfo, _operationalStaticScope, inheritContext);

                // GetCodeType will return null if the type is not found.
                if (inheriting == null)
                    continue;

                // Only the name: a link wider than the name ("Box<String>") cannot be renamed.
                var nameRange = inheritContext.GenericToken.GetRange(inheritContext.Range);
                inheriting.Call(_parseInfo, nameRange);

                if (inheriting is Interfaces.InterfaceType interfaceType)
                {
                    if (GenericTypes.Length > 0)
                        _parseInfo.Script.Diagnostics.Error($"{Name} has type arguments, so it can't implement an interface", nameRange);
                    else if (Interfaces.Any(implemented => implemented.Type == interfaceType))
                        _parseInfo.Script.Diagnostics.Error($"{Name} already implements {interfaceType.Name}", nameRange);
                    else
                        Interfaces.Add(new(interfaceType, nameRange));
                }
                else if (extendsAClass)
                    _parseInfo.Script.Diagnostics.Error($"A class can extend only one class: {Name} already extends {Extends?.Name ?? "a class"}, and the other types after ':' must be interfaces", nameRange);
                else
                {
                    extendsAClass = true;
                    TryToExtend(inheriting, nameRange);
                }
            }

            WorkingInstance = GetInstance();

            // Get declarations.
            foreach (var declaration in _typeContext.Declarations)
                DeclaredElements.Add(((IDefinedTypeInitializer)this).ApplyDeclaration(declaration, _parseInfo));

            // Get the constructors.
            if (_typeContext.Constructors.Count > 0)
            {
                Constructors = new IConstructorProvider<Constructor>[_typeContext.Constructors.Count];
                for (int i = 0; i < Constructors.Length; i++)
                    Constructors[i] = new DefinedConstructorProvider(this, _parseInfo, _operationalObjectScope, _typeContext.Constructors[i]);

                // new runs only the constructor of the class it makes, so an abstract class's own never run (ClassModifiers.cs).
                if (IsAbstract)
                    foreach (var constructor in _typeContext.Constructors)
                        _parseInfo.Script.Diagnostics.Warning($"{Name} is abstract, so this constructor never runs: new runs only the constructor of the class it makes, " +
                            $"not the ones of the classes it extends. Set the fields in the constructors of the classes that extend {Name}, or give them starting values",
                            constructor.ConstructorToken.Range);
            }
            else
            {
                // If there are no constructors, create a default constructor.
                Constructors = new IConstructorProvider<Constructor>[] {
                    new EmptyConstructorProvider(DefinedAt)
                };
            }

            // Its destructor (Destructors.cs): one, with no parameters.
            Destructor = Destructors.GetDestructor(this, _parseInfo, _operationalObjectScope, _typeContext.Destructors);

            (Extends as ClassType)?.Elements.AddToScope(_parseInfo.TranslateInfo, _operationalStaticScope, false);
            (Extends as ClassType)?.Elements.AddToScope(_parseInfo.TranslateInfo, _operationalObjectScope, true);

            // Its rules, run for each of its objects (ObjectRules.cs). A class with type parameters has objects of each
            // type given, which one rule can't tell apart.
            foreach (var rule in _typeContext.Rules)
                if (GenericTypes.Length > 0)
                    _parseInfo.Error($"{Name} has type parameters, so it can't have rules: its objects of each type given would each need their own", rule.RuleToken.Range);
                else
                    new ObjectRule(_parseInfo, this, rule, _operationalObjectScope, _operationalStaticScope);

            _onReady.Set();

            // TODO: update these
            // If the extend token exists, add completion that only contains all extendable classes.
            // if (_typeContext.InheritToken != null)
            //     _parseInfo.Script.AddCompletionRange(new CompletionRange(
            //         // Get the completion items of all types.
            //         _parseInfo.TranslateInfo.Types.AllTypes
            //             .Where(t => t is ClassType ct && ct.CanBeExtended)
            //             .Select(t => t.GetCompletion())
            //             .ToArray(),
            //         // Get the completion range.
            //         _typeContext.InheritToken.Range.End + _parseInfo.Script.NextToken(_typeContext.InheritToken).Range.Start,
            //         // This completion takes priority.
            //         CompletionRangeKind.ClearRest
            //     ));
            // _parseInfo.Script.AddCodeLensRange(new ReferenceCodeLensRange(this, _parseInfo, CodeLensSourceType.Type, _definedAt.range));
        }

        void TryToExtend(CodeType type, DocRange range)
        {
            // Make sure the type is a class.
            if (type is not ClassType classType)
            {
                _parseInfo.Script.Diagnostics.Error("'" + type.Name + "' is not a class or an interface", range);
                return;
            }

            // Do not extend self.
            if (classType.Provider == this)
            {
                _parseInfo.Script.Diagnostics.Error("Cannot extend self", range);
                return;
            }

            // Check for circular hierarchy.
            var current = classType.Provider.Extends?.Provider;
            while (current != null)
            {
                if (current == this)
                {
                    _parseInfo.Script.Diagnostics.Error("Circular hierarchies are not allowed", range);
                    return;
                }
                current = (current.Extends as ClassType)?.Provider;
            }

            // A sealed class: still extended, so what this class gets from it is known and errors don't pile up.
            if (classType.Provider is DefinedClassInitializer { IsSealed: true } sealedClass)
                _parseInfo.Script.Diagnostics.Error($"{sealedClass.Name} is sealed, so {Name} can't extend it", range);

            Extends = classType;

            // Ok
            if (classType.Provider.MetaGetter != null)
                _parseInfo.TranslateInfo.StagedInitiation.Meta.Depend(classType.Provider.MetaGetter);
        }

        public override CodeType GetInstance() => new DefinedClass(_parseInfo, this, GenericTypes);
        public override CodeType GetInstance(GetInstanceInfo instanceInfo) => new DefinedClass(_parseInfo, this, instanceInfo.Generics);
        public IMethod GetOverridenFunction(DeltinScript deltinScript, FunctionOverrideInfo overrideInfo) => Extends.Elements.GetVirtualFunction(deltinScript, overrideInfo.Name, overrideInfo.ParameterTypes);
        public IVariableInstance GetOverridenVariable(string variableName) => Extends?.Elements.GetVirtualVariable(variableName);
        Scope IScopeProvider.GetObjectBasedScope() => _operationalObjectScope;
        Scope IScopeProvider.GetStaticBasedScope() => _operationalStaticScope;
        void IScopeAppender.AddObjectBasedScope(IMethod function)
        {
            _operationalObjectScope.AddNativeMethod(function);
            _conflictScope.AddNative(function);
        }
        void IScopeAppender.AddStaticBasedScope(IMethod function)
        {
            _operationalStaticScope.AddNativeMethod(function);
            _conflictScope.AddNative(function);
        }
        void IScopeAppender.AddObjectBasedScope(IVariableInstance variable)
        {
            _operationalObjectScope.AddNativeVariable(variable);
            _conflictScope.AddNative(variable);
        }
        void IScopeAppender.AddStaticBasedScope(IVariableInstance variable)
        {
            _operationalStaticScope.AddNativeVariable(variable);
            _operationalObjectScope.AddNativeVariable(variable);
            _conflictScope.AddNative(variable);
            _parseInfo.TranslateInfo.GetComponent<StaticVariableCollection>().AddVariable(variable.Provider);
        }
        CodeType IScopeAppender.DefinedIn() => WorkingInstance;

        public void CheckConflict(ParseInfo parseInfo, CheckConflict identifier, DocRange range) => SemanticsHelper.ErrorIfConflicts(
            parseInfo: parseInfo,
            identifier: identifier,
            nameConflictMessage: Parse.CheckConflict.CreateNameConflictMessage(Name, identifier.Name),
            overloadConflictMessage: Parse.CheckConflict.CreateOverloadConflictMessage(Name, identifier.Name),
            range: range,
            _conflictScope);
    }
}
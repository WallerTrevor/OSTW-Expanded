#nullable enable

using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Parse.Interfaces;

namespace Deltin.Deltinteger.Parse;

/// <summary>
/// Constraints on type parameters: <c>class Pool&lt;T&gt; where T : Damageable { ... }</c>, and after a method's
/// parameters, <c>void HitAll&lt;T&gt;(T[] targets) where T : Damageable { ... }</c>. A constraint is an interface or
/// a class of the project (one class at most). A value of type T then has their methods, and the class's variables, so
/// <c>target.TakeDamage(5)</c> works, and it can be used where one of them is expected. A type given for T must
/// implement each of them: Pool&lt;Number&gt; is an error.
/// A call compiles to what would be written for the type T is where it is used: in a Pool&lt;Zombie&gt;, Zombie's own
/// method, as <c>zombie.TakeDamage(5)</c> would (with the usual switch when a class that extends Zombie overrides it).
/// Only when T is the interface itself, or a type parameter whose type isn't known, is it the interface's switch over
/// every class that implements it.
/// </summary>
public static class GenericConstraints
{
    /// <summary>Reads a type's or method's where clauses into the constraints of its type parameters.</summary>
    public static void Resolve(ParseInfo parseInfo, Scope scope, AnonymousType[] typeParameters, List<WhereClause> clauses, string ownerName)
    {
        foreach (var typeParameter in typeParameters)
            typeParameter.ConstraintOwner = ownerName;

        var constrained = new HashSet<AnonymousType>();
        foreach (var clause in clauses)
        {
            parseInfo.Script.AddToken(clause.Where.Range, SemanticTokenType.Keyword);
            var name = clause.TypeParameter.Text;
            var typeParameter = typeParameters.FirstOrDefault(type => type.Name == name);
            if (typeParameter is null)
                parseInfo.Error(typeParameters.Length == 0
                    ? $"{ownerName} has no type parameters, so it can't have a where clause"
                    : $"{ownerName} has no type parameter called {name}: it has {string.Join(", ", typeParameters.Select(type => type.Name))}", clause.TypeParameter.Range);
            else if (!constrained.Add(typeParameter))
                parseInfo.Error($"{name} already has a where clause: put all of its types in one, as in where {name} : Damageable, Healable", clause.TypeParameter.Range);

            foreach (var typeContext in clause.Types)
            {
                // The type is read even after an error above, so it still has its hover, links and errors.
                var type = TypeFromContext.GetCodeTypeFromContext(parseInfo, scope, typeContext);
                if (typeParameter is null || type is null || CodeTypeHelpers.IsUnknown(type))
                    continue;

                if (type is not InterfaceType && type is not DefinedClass)
                    parseInfo.Error($"{type.GetName()} can't be a constraint: a constraint is an interface or a class", typeContext.Range);
                else if (typeParameter.Constraints.Any(other => other.Is(type)))
                    parseInfo.Error($"{name} already has {type.GetName()} as a constraint", typeContext.Range);
                else if (type is DefinedClass && typeParameter.Constraints.OfType<DefinedClass>().FirstOrDefault() is { } other)
                    parseInfo.Error($"{name} can have one class as a constraint, and it has {other.GetName()}: a value can't be of two classes", typeContext.Range);
                else
                    typeParameter.Constraints.Add(type);
            }
            // Its hover, links and rename, with the types read so far.
            typeParameter?.Call(parseInfo, clause.TypeParameter.Range);
        }

        foreach (var typeParameter in typeParameters)
            typeParameter.SetConstraintsResolved();
    }

    /// <summary>Checks a type given for a type parameter (Pool&lt;Zombie&gt;, or HitAll(zombies)) against its constraints,
    /// once every type's and method's constraints are read.</summary>
    public static void CheckArgument(ParseInfo parseInfo, AnonymousType typeParameter, CodeType? type, DocRange range)
    {
        if (type is null)
            return;
        parseInfo.TranslateInfo.StagedInitiation.On(InitiationStage.PostMeta, () =>
        {
            if (Mismatch(typeParameter, type) is { } message)
                parseInfo.Error(message, range);
        });
    }

    /// <summary>Why <paramref name="type"/> can't be <paramref name="typeParameter"/>, or null when it can.</summary>
    public static string? Mismatch(AnonymousType typeParameter, CodeType type)
    {
        if (typeParameter.Constraints.Count == 0 || CodeTypeHelpers.IsUnknown(type))
            return null;
        var missing = typeParameter.Constraints.Where(constraint => !type.Implements(constraint)).ToArray();
        if (missing.Length == 0)
            return null;
        string name = typeParameter.Name;
        var needs = string.Join(" and ", missing.Select(constraint => constraint is DefinedClass
            ? $"be {constraint.GetName()} or a class that extends it"
            : $"implement {constraint.GetName()}"));
        string owner = Possessive(typeParameter.ConstraintOwner);
        // Another type parameter: it needs the constraint too, or a type given for it could be anything.
        if (type is AnonymousType other)
            return $"{other.Name} can't be {owner} {name}: {name} must {needs}, so {Possessive(other.ConstraintOwner)} {other.Name} needs the same constraint " +
                $"(where {other.Name} : {string.Join(", ", missing.Select(constraint => constraint.GetName()))})";
        return $"{type.GetName()} can't be {owner} {name}: {name} must {needs} " +
            $"(where {name} : {string.Join(", ", typeParameter.Constraints.Select(constraint => constraint.GetName()))})";
    }

    /// <summary>Pool's, Healers'.</summary>
    static string Possessive(string? name) => name is null ? "its" : name.EndsWith('s') ? name + "'" : name + "'s";

    /// <summary>A value's members when its type has none of its own: player variables, as for any value. A type
    /// parameter without constraints says, where a name isn't found, how it gets methods.</summary>
    public static Scope ObjectScopeOrPlayerVariables(CodeType? type, Scope playerVariables) =>
        type?.GetObjectScope() ?? (type is AnonymousType typeParameter
            ? playerVariables.Child($"player variables ({typeParameter.Name} has no methods: a type parameter gets them from a constraint, as in where {typeParameter.Name} : Damageable)")
            : playerVariables);

    /// <summary>The hover of a constrained type parameter where it is used.</summary>
    public static MarkupBuilder Hover(AnonymousType typeParameter) => new MarkupBuilder()
        .StartCodeLine().Add(Describe(typeParameter)).EndCodeLine()
        .NewSection().Add($"A type parameter of {typeParameter.ConstraintOwner}. A type given for it must " +
            string.Join(" and ", typeParameter.Constraints.Select(constraint => constraint is DefinedClass ? $"be {constraint.GetName()} or extend it" : $"implement {constraint.GetName()}")) +
            ", and its values have " + (typeParameter.Constraints.Count == 1 ? "that type's" : "those types'") + " methods.");

    /// <summary>For <see cref="CodeTypeHelpers.DoesTypeImplement"/>: a value of a constrained type parameter is one of
    /// each of its constraints, so a T value can be given where a Damageable is expected.</summary>
    public static bool Implements(CodeType baseType, CodeType otherType) =>
        otherType is AnonymousType typeParameter && typeParameter.Constraints.Any(constraint => constraint.Implements(baseType));

    /// <summary>What a value of a constrained type parameter has: its class's variables and methods, and its interfaces'
    /// methods (those the class doesn't have already). Null without constraints.</summary>
    public static Scope? ObjectScope(AnonymousType typeParameter)
    {
        var classConstraint = typeParameter.Constraints.OfType<DefinedClass>().FirstOrDefault();
        var interfaces = typeParameter.Constraints.OfType<InterfaceType>().ToArray();
        if (classConstraint is null && interfaces.Length == 0)
            return null;

        // A class only: its values' scope as it is. (The scopes made from it for a.b copy the methods of one scope, not
        // its parents', so a scope here is one flat scope, as a class's is.)
        if (interfaces.Length == 0)
            return classConstraint!.GetObjectScope();

        var scope = new Scope(typeParameter.Name);
        if (classConstraint?.GetObjectScope() is { } classScope)
        {
            foreach (var variable in classScope.Variables)
                scope.CopyVariable(variable);
            foreach (var method in classScope.Methods)
                scope.AddNativeMethod(method);
        }
        var added = new HashSet<InterfaceMethod>();
        foreach (var interfaceType in interfaces)
        {
            if (classConstraint is not null && InterfaceImplementation.ClassImplements(classConstraint, interfaceType.Provider))
                continue;
            foreach (var method in interfaceType.Provider.AllMethods())
                if (added.Add(method))
                    scope.AddNativeMethod(new ConstrainedMethod(typeParameter, method));
        }
        return scope;
    }

    /// <summary>The type where code is compiled, with the type arguments in use (T is Zombie in a Pool&lt;Zombie&gt;). A
    /// type parameter given another one (Pool&lt;T&gt; in an Outer&lt;Zombie&gt;) is followed as far as the links go:
    /// GetRealType takes one step, which was enough while a type parameter's values had no members to reach.</summary>
    public static CodeType RealType(CodeType type, InstanceAnonymousTypeLinker? linker)
    {
        if (linker is null)
            return type;
        type = type.GetRealType(linker);
        for (int step = 0; step < 16 && type is AnonymousType; step++)
        {
            var next = type.GetRealType(linker);
            if (next == type)
                break;
            type = next;
        }
        return type;
    }

    /// <summary>The label of a type parameter with constraints, for hovers: <c>T : Damageable</c>.</summary>
    public static string Describe(AnonymousType typeParameter) => typeParameter.Constraints.Count == 0
        ? typeParameter.Name
        : $"{typeParameter.Name} : {string.Join(", ", typeParameter.Constraints.Select(constraint => constraint.GetName()))}";

    /// <summary>
    /// An interface's method on a value of a type parameter: <c>target.TakeDamage(5)</c> with T : Damageable. Everything
    /// but the call is the interface method's (hover, go to definition, rename, what it uses). The call runs the method
    /// of the class T is, when that is known where it is compiled, and otherwise the interface's switch.
    /// </summary>
    sealed class ConstrainedMethod(AnonymousType typeParameter, InterfaceMethod method) : IMethod
    {
        readonly InterfaceMethodInstance _instance = method.Instance;

        public string Name => _instance.Name;
        public CodeParameter[] Parameters => _instance.Parameters;
        public IVariableInstance[] ParameterVars => _instance.ParameterVars;
        public MethodAttributes Attributes => _instance.Attributes;
        public ICodeTypeSolver? CodeType => _instance.CodeType;
        public bool WholeContext => true;
        public Location DefinedAt => _instance.DefinedAt;
        public AccessLevel AccessLevel => AccessLevel.Public;
        public MarkupBuilder? Documentation => _instance.Documentation;
        public IMethodExtensions MethodInfo => _instance.MethodInfo;
        public bool RestrictedValuesAreFatal => _instance.RestrictedValuesAreFatal;

        public object? Call(ParseInfo parseInfo, DocRange callRange) => _instance.Call(parseInfo, callRange);
        public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo) => _instance.GetLabel(deltinScript, labelInfo);

        public IWorkshopTree? Parse(ActionSet actionSet, MethodCall methodCall)
        {
            // T is a class here: its method, called as it would be on a value of that class.
            if (RealType(typeParameter, actionSet.ThisTypeLinker) is ClassType classType
                && InterfaceImplementation.Find(actionSet.DeltinScript, classType, method).Method is { } implementation)
                return implementation.Parse(actionSet, methodCall);

            // T is the interface (or one that includes it), or isn't known: every class that implements it.
            return _instance.Parse(actionSet, methodCall);
        }
    }
}

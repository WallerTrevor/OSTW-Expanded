using System.Collections.Generic;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Parse.Variables.Build;
using Deltin.Deltinteger.Parse.Variables.VanillaLink;

namespace Deltin.Deltinteger.Parse
{
    public class VarInfo
    {
        public string Name { get; }
        public Location DefinedAt { get; }
        public ParseInfo ParseInfo { get; }
        public VariableTypeHandler VariableTypeHandler { get; }

        public CodeType Type { get; set; } = null;
        public bool InferType { get; set; }
        public bool WholeContext { get; set; } = true;
        public bool Static { get; set; } = false;
        public bool InExtendedCollection { get; set; } = false;
        public bool Ref { get; set; }
        public int ID { get; set; } = -1;
        public IParseExpression InitialValueContext { get; set; } = null;
        public AccessLevel AccessLevel { get; set; } = AccessLevel.Private;
        public InitialValueResolve InitialValueResolve { get; set; } = InitialValueResolve.Instant;
        public Scope Scope { get; set; }
        public bool Recursive { get; set; }
        public SemanticTokenType TokenType { get; set; } = SemanticTokenType.Variable;
        public List<TokenModifier> TokenModifiers { get; set; } = new List<TokenModifier>();
        public bool HandleRestrictedCalls { get; set; }
        public CodeLensSourceType CodeLensType { get; set; } = CodeLensSourceType.Variable;
        public Lambda.IBridgeInvocable BridgeInvocable { get; set; }
        public bool RequiresCapture { get; set; }
        public bool IsMacro { get; set; }
        /// <summary>A property (<c>Type Name { get: value; set { ... } }</c>): a macro of its get's value.</summary>
        public bool IsProperty { get; set; }
        /// <summary>A property with a set: assigning it runs the set.</summary>
        public bool HasSetter { get; set; }
        /// <summary>Can't be assigned: a record's value (a changed copy is made with 'with').</summary>
        public bool ReadOnly { get; set; }
        /// <summary>Declared readonly: set by its starting value and, for an object's field, the constructors of its class
        /// and of the classes that extend it only (ClassModifiers.cs).</summary>
        public bool Readonly { get; set; }
        /// <summary>Declared const: a macro whose value is known when the code compiles (ClassModifiers.cs).</summary>
        public bool IsConst { get; set; }
        /// <summary>Declared owned: an object's field whose entity delete destroys (Destructors.cs).</summary>
        public bool Owned { get; set; }
        /// <summary>Declared teamvar: a value for each team, kept in a global variable (TeamVariables.cs).</summary>
        public bool IsTeamVariable { get; set; }
        /// <summary>Declared with '?' ("Player? target"): its values may be null (NullSafety.cs).</summary>
        public bool Nullable { get; set; }
        /// <summary>Its tags: @Setting, @Hud, @Inspect (Tags.cs).</summary>
        public List<TagComponent> Tags { get; } = new List<TagComponent>();
        public bool Virtual { get; set; }
        public bool Override { get; set; }
        public bool Persist { get; set; }
        public IVariableInstance Overriding { get; set; }
        public MarkupBuilder Documentation { get; set; }
        public VariableLinkExpressionCollection LinkTargetVanilla { get; set; }
        public bool NotifyContextOfGeneratedActions { get; set; }

        public VarInfo(string name, Location definedAt, ParseInfo parseInfo)
        {
            Name = name;
            DefinedAt = definedAt;
            ParseInfo = parseInfo;
            VariableTypeHandler = new VariableTypeHandler(this);
        }
    }
}
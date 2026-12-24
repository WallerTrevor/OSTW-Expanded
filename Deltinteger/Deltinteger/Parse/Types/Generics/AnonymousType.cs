using System;
using System.Collections.Generic;
using Deltin.Deltinteger.Compiler;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;
using TypeArgContext = Deltin.Deltinteger.Compiler.SyntaxTree.TypeArgContext;

namespace Deltin.Deltinteger.Parse
{
    public class AnonymousType : CodeType, IDeclarationKey
    {
        ITypeArgTrackee _context;
        public ITypeArgTrackee Context
        {
            get => _context; set
            {
                if (_context == null)
                    _context = value;
                else
                    throw new Exception("AnonymousType context already set");
            }
        }
        public AnonymousTypeAttributes AnonymousTypeAttributes { get; }
        /// <summary>Its constraints, from a where clause (GenericConstraints.cs): interfaces, and a class at most.</summary>
        public List<CodeType> Constraints { get; } = new List<CodeType>();
        /// <summary>Whether its type's or method's where clauses have been read.</summary>
        public bool ConstraintsResolved { get; private set; }
        /// <summary>The type or method it is a type parameter of, for messages.</summary>
        public string ConstraintOwner { get; set; }
        Scope _constrainedScope;
        bool _constrainedScopeMade;

        public AnonymousType(string name, AnonymousTypeAttributes attributes) : base(name)
        {
            AnonymousTypeAttributes = attributes;
            Attributes.ContainsGenerics = true;
            Attributes.IsStruct = !attributes.Single;
            ArrayHandler = new AnonymousArrayHandler(attributes.Single);
            Operations.AddAssignmentOperator();
        }

        public override IGenericUsage GetGenericUsage() => new BridgeAnonymousUsage(this);

        /// <summary>Its where clauses are read. Its constraints are classes and interfaces, so a value is a reference to
        /// an object: its variables can be set through it, as through a value of a class.</summary>
        public void SetConstraintsResolved()
        {
            ConstraintsResolved = true;
            if (Constraints.Count > 0)
                AsReferenceResetSettability = true;
        }

        /// <summary>With constraints, what their values have (GenericConstraints.cs). Without, nothing.</summary>
        public override Scope GetObjectScope()
        {
            if (!_constrainedScopeMade && ConstraintsResolved)
            {
                _constrainedScope = GenericConstraints.ObjectScope(this);
                _constrainedScopeMade = true;
            }
            return _constrainedScope;
        }

        public override CodeType GetRealType(InstanceAnonymousTypeLinker instanceInfo) => instanceInfo != null && instanceInfo.Links.TryGetValue(this, out CodeType result) ? result : this;

        public override CompletionItem GetCompletion() => new CompletionItem()
        {
            Label = Name,
            Kind = CompletionItemKind.TypeParameter
        };

        public override AnonymousType[] ExtractAnonymousTypes() => new[] { this };

        public override string GetName(GetTypeName settings = default(GetTypeName))
        {
            if (settings.MakeAnonymousTypesUnknown && !settings.TypeLinker.Links.ContainsKey(this)) return "unknown";
            return base.GetName();
        }

        // Override calls to add a link to the declaration.
        public override void Call(ParseInfo parseInfo, DocRange callRange)
        {
            // With constraints, its hover says them (GenericConstraints.cs).
            if (Constraints.Count > 0)
            {
                parseInfo.Script.AddToken(callRange, TokenType, TokenModifiers.ToArray());
                parseInfo.Script.AddHover(callRange, GenericConstraints.Hover(this));
            }
            else
                base.Call(parseInfo, callRange);
            parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(callRange, false));
        }

        // Returns the name of the type as it was declared.
        public string GetDeclarationName()
        {
            string result = Name;

            if (AnonymousTypeAttributes.Single)
                result = "single " + Name;

            return result;
        }

        public static AnonymousType[] GetGenerics(ParseInfo parseInfo, List<TypeArgContext> typeArgs, ITypeArgTrackee context)
        {
            var generics = new AnonymousType[typeArgs.Count];
            for (int i = 0; i < typeArgs.Count; i++)
            {
                var anonymousType = new AnonymousType(typeArgs[i].Identifier.GetText(), new(single: typeArgs[i].Single));
                anonymousType.Context = context;

                // Add the declaration call.
                parseInfo.Script.Elements.AddDeclarationCall(anonymousType, new DeclarationCall(typeArgs[i].Identifier.Range, true));

                generics[i] = anonymousType;
            }
            return generics;
        }

        class AnonymousArrayHandler : ITypeArrayHandler
        {
            readonly ArrayFunctionHandler _functionHandler;

            public AnonymousArrayHandler(bool isSingle)
            {
                _functionHandler = new ArrayFunctionHandler(isSingle);
            }

            public IGettableAssigner GetArrayAssigner(AssigningAttributes attributes) => new DataTypeAssigner(attributes);
            public ArrayFunctionHandler GetFunctionHandler() => _functionHandler;
            public void OverrideArray(ArrayType array) { }
        }
    }

    public struct AnonymousTypeAttributes
    {
        public bool Single { get; }
        public ICustomTypeArgValidator CustomTypeValidator { get; }

        public AnonymousTypeAttributes(bool single)
        {
            Single = single;
            CustomTypeValidator = null;
        }

        public AnonymousTypeAttributes(ICustomTypeArgValidator validator)
        {
            Single = false;
            CustomTypeValidator = validator;
        }
    }

    public interface ICustomTypeArgValidator
    {
        void IsTypeValidForArgument(CodeType type, DiagnosticsToken token);

        public static ICustomTypeArgValidator New(Action<CodeType, DiagnosticsToken> isTypeValidForArgumentAction) => new CustomTypeArgValidator(isTypeValidForArgumentAction);

        record CustomTypeArgValidator(Action<CodeType, DiagnosticsToken> Validator) : ICustomTypeArgValidator
        {
            public void IsTypeValidForArgument(CodeType type, DiagnosticsToken token) => Validator(type, token);
        }
    }
}
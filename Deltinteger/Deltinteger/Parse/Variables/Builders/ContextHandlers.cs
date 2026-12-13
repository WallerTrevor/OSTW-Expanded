using System.Collections.Generic;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Parse.Variables.Build;

namespace Deltin.Deltinteger.Parse
{
    public interface IVarContextHandler
    {
        ParseInfo ParseInfo { get; }
        Location GetDefineLocation();
        string GetName();
        DocRange GetNameRange();
        void GetComponents(VariableComponentCollection componentCollection, VariableSetKind variableSetKind);
        IParseType GetCodeType();
        DocRange GetTypeRange();
        MarkupBuilder Documentation() => null;
    }

    class DefineContextHandler : IVarContextHandler
    {
        public ParseInfo ParseInfo { get; }
        private readonly VariableDeclaration _defineContext;
        private readonly MarkupBuilder _documentation;

        public DefineContextHandler(ParseInfo parseInfo, VariableDeclaration defineContext, MarkupBuilder externalDocumentation = null)
        {
            _defineContext = defineContext;
            ParseInfo = parseInfo;
            _documentation = externalDocumentation ?? defineContext.Comment?.GetContents();
        }

        public Location GetDefineLocation() => ParseInfo.Script.GetLocation(GetNameRange());
        public string GetName() => _defineContext.Identifier.GetText();
        public DocRange GetNameRange() => _defineContext.Identifier.GetRange(_defineContext.Range);
        public IParseType GetCodeType() => _defineContext.Type;
        public DocRange GetTypeRange() => _defineContext.Type.Range;
        public MarkupBuilder Documentation() => _documentation;

        public void GetComponents(VariableComponentCollection componentCollection, VariableSetKind variableSetKind)
        {
            // Add attribute components.
            AttributesGetter.GetAttributes(ParseInfo.Script.Diagnostics, _defineContext.Attributes, componentCollection);

            // Add workshop ID
            if (_defineContext.ID)
                componentCollection.AddComponent(new WorkshopIndexComponent((int)double.Parse(_defineContext.ID.Text), _defineContext.ID.Range));

            // Extended collection
            if (_defineContext.Extended)
                componentCollection.AddComponent(new ExtendedCollectionComponent(_defineContext.Range));

            // Initial value
            if (_defineContext.InitialValue != null)
                componentCollection.AddComponent(new InitialValueComponent(_defineContext.InitialValue, _defineContext.StartToken, _defineContext.EndToken));

            // Macro (a const is one already: const Number X: 5;).
            if (_defineContext.MacroSymbol && !componentCollection.IsComponent<MacroComponent>())
                componentCollection.AddComponent(new MacroComponent(_defineContext.MacroSymbol.Range));

            // Property: a macro of its get's value, with a set.
            if (_defineContext.Property is not null)
                componentCollection.AddComponent(new Properties.PropertyComponent(_defineContext));

            // A type with '?': its values may be null.
            if (_defineContext.Type is ParseType { Nullable: not null } nullableType)
                componentCollection.AddComponent(new NullableComponent(nullableType.Nullable.Range));

            // A record's value: a field that can't be assigned.
            if (_defineContext.RecordField)
                componentCollection.AddComponent(new Records.RecordFieldComponent(_defineContext));

            // Tags: @Setting, @Hud, @Inspect (Tags.cs).
            if (_defineContext.Tags.Count > 0)
                TagComponent.AddAll(ParseInfo, _defineContext.Tags, componentCollection);

            // Target workshop variable
            if (_defineContext.Target.HasValue)
                componentCollection.AddComponent(new TargetWorkshopComponent(_defineContext.Target.Value, variableSetKind));
        }
    }
}
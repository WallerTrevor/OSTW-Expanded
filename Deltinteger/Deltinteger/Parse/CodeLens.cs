using System;
using System.Linq;
using System.Collections.Generic;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.LanguageServer;
using Newtonsoft.Json.Linq;
using Command = OmniSharp.Extensions.LanguageServer.Protocol.Models.Command;

namespace Deltin.Deltinteger.Parse
{
    [Flags]
    public enum CodeLensSourceType
    {
        None = 0,
        Function = 1,
        Type = 2,
        EnumValue = 4,
        Variable = RuleVariable | ClassVariable | ScopedVariable | ParameterVariable,
        RuleVariable = 8,
        ClassVariable = 16,
        ScopedVariable = 32,
        ParameterVariable = 64,
        Constructor = 128
    }

    public abstract class CodeLensRange
    {
        public CodeLensSourceType SourceType { get; }
        public DocRange Range { get; }

        public CodeLensRange(CodeLensSourceType sourceType, DocRange range)
        {
            SourceType = sourceType;
            Range = range;
        }

        public virtual bool ShouldUse() => true;
        public abstract Command GetCommand();
    }

    class ReferenceCodeLensRange : CodeLensRange
    {
        public object DeclarationKey { get; }
        readonly ParseInfo _parseInfo;

        public ReferenceCodeLensRange(object declarationKey, ParseInfo parseInfo, CodeLensSourceType sourceType, DocRange range) : base(sourceType, range)
        {
            DeclarationKey = declarationKey;
            _parseInfo = parseInfo;
        }

        public override Command GetCommand()
        {
            var locations = _parseInfo.TranslateInfo.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(DeclarationKey)
                .Where(c => !c.IsDeclaration).Select(c => c.Location.AsStringLocation());

            return new Command
            {
                Name = "ostw.showReferences",
                Title = locations.Count().ToString() + " references",
                Arguments = new JArray {
                    // Uri
                    JToken.FromObject(_parseInfo.Script.Uri.ToString()),
                    // Range
                    JToken.FromObject(Range.Start),
                    // Locations
                    JToken.FromObject(locations)
                }
            };
        }
    }

    class ImplementsCodeLensRange : CodeLensRange
    {
        public IMethod Method { get; }
        private readonly ScriptFile _script;

        public ImplementsCodeLensRange(IMethod method, ScriptFile script, CodeLensSourceType sourceType, DocRange range) : base(sourceType, range)
        {
            Method = method;
            _script = script;
        }

        public override bool ShouldUse()
        {
            // Only show the codelens if the method is overriden.
            // return Method.Attributes.Overriders.Length > 0;
            return false;
        }

        // TODO
        // public override string GetTitle() => Method.Attributes.Overriders.Length + " implements";

        // public override JArray GetArguments() => new JArray {
        //     // Uri
        //     JToken.FromObject(_script.Uri.ToString()),
        //     // Range
        //     JToken.FromObject(Range.Start),
        //     // Locations
        //     JToken.FromObject(Method.Attributes.Overriders.Select(overrider => overrider.DefinedAt))
        // };

        public override Command GetCommand()
        {
            throw new NotImplementedException();
        }
    }

    public class ElementCountCodeLens : CodeLensRange
    {
        private int elementCount = -1;
        private int actionCount = -1;
        /// <summary>The rules a rule template made (RuleTemplates.cs), or -1 for a rule.</summary>
        private int ruleCount = -1;

        public ElementCountCodeLens(DocRange range) : base(CodeLensSourceType.None, range)
        {
        }

        public void RuleParsed(Rule rule) => RulesParsed([rule], false);

        /// <summary>The rule made, or a rule template's rules (<paramref name="template"/>): what all of them cost.</summary>
        public void RulesParsed(IReadOnlyList<Rule> rules, bool template)
        {
            elementCount = rules.Sum(rule => rule.ElementCount());
            actionCount = rules.Sum(rule => rule.Actions.Length);
            ruleCount = template ? rules.Count : -1;
            leftOut = false;
        }

        /// <summary>Dead code left every rule out (DeadCode.cs): it never runs, or has nothing left to do.</summary>
        public void LeftOut() => leftOut = true;
        bool leftOut;

        public override Command GetCommand()
        {
            string title = leftOut ? "left out: never runs or does nothing" : elementCount == -1 ?
                "- actions, - elements" :
                (ruleCount == -1 ? "" : ruleCount + (ruleCount == 1 ? " rule, " : " rules, ")) + actionCount + " actions, " + elementCount + " elements";

            return new Command
            {
                Name = null,
                Title = title,
                Arguments = new JArray()
            };
        }
    }
}
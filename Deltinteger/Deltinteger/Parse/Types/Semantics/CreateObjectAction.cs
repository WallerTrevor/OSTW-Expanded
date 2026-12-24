using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Parse.Overload;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;

namespace Deltin.Deltinteger.Parse
{
    public class CreateObjectAction : IExpression, IStatement
    {
        private CodeType CreatingObjectOf { get; }
        private OverloadChooser OverloadChooser { get; }
        private Constructor Constructor { get; }
        private IExpression[] ConstructorValues { get; }

        public CreateObjectAction(ParseInfo parseInfo, Scope scope, NewExpression context)
        {
            if (!context.Type.Valid)
            {
                CreatingObjectOf = parseInfo.Types.Any();
                return;
            }

            // Get the type. Syntax error if there is no type name.
            CreatingObjectOf = TypeFromContext.GetCodeTypeFromContext(parseInfo, scope, context.Type);
            
            DocRange nameRange = context.Type.GenericToken.Range;

            // Making a class's object runs actions (it finds the object a place), so a condition can't make one: it
            // would read the object before the rule's actions make it. Neither can a rule template's list (RuleTemplates.cs).
            if (CreatingObjectOf is ClassType)
                parseInfo.RestrictedCallHandler?.AddRestrictedCall(new(RestrictedCallType.Action, parseInfo.GetLocation(context.Range),
                    $"new {CreatingObjectOf.Name}() makes an object with actions, so it can't be where no actions run, as in a condition") { MakesObject = true });

            // An abstract class is made only through the classes that extend it (ClassModifiers.cs).
            if (CreatingObjectOf is ClassType { Provider: DefinedClassInitializer { IsAbstract: true } abstractClass })
                parseInfo.Error(ClassModifiers.ConcreteSubclass(parseInfo.TranslateInfo, abstractClass) is string subclass
                    ? $"{abstractClass.Name} is abstract, so it can't be made with new: make one of the classes that extend it, as in new {subclass}()"
                    : $"{abstractClass.Name} is abstract, so it can't be made with new: make a class that extends it, and make that", nameRange);

            // Get the constructor to use.
            OverloadChooser = new OverloadChooser(
                CreatingObjectOf.Constructors.Select(c => new ConstructorOverload(c)).ToArray(),
                parseInfo,
                CreatingObjectOf.ReturningScope(),
                scope,
                nameRange,
                context.Range,
                context.Range,
                new OverloadError("type " + CreatingObjectOf.Name)
            );
            OverloadChooser.Apply(context.Parameters, false, null);

            Constructor = (Constructor)OverloadChooser.Overload;

            if (Constructor != null)
            {
                Constructor.Call(parseInfo, nameRange);
                parseInfo.Script.AddHover(context.Range, Constructor.GetLabel(parseInfo.TranslateInfo, LabelInfo.Hover));
                
                // Default restricted parameter values.
                OverloadChooser.Match.CheckOptionalsRestrictedCalls(parseInfo, nameRange);

                // Bridge other restricted values.
                if (Constructor.CallInfo != null)
                    RestrictedCall.BridgeMethodCall(parseInfo, Constructor.CallInfo, nameRange, context.Type.GenericToken.Text, Constructor.RestrictedValuesAreFatal);
            }
        }

        public CodeType Type() => CreatingObjectOf;
        public Scope ReturningScope() => CreatingObjectOf?.GetObjectScope();

        /// <summary>The values given, in the order of the constructor's parameters, null for one left out: a record's
        /// values, which a rule template's names read (RuleTemplates.cs).</summary>
        public IExpression[] Arguments => OverloadChooser?.Match?.OrderedParameters?.Select(parameter => parameter?.GivenExpression).ToArray() ?? [];

        public IWorkshopTree Parse(ActionSet actionSet) =>
            CreatingObjectOf.New(actionSet, Constructor, OverloadChooser.ParameterResults.Select(p => p.ToWorkshop(actionSet)).ToArray());
        
        public void Translate(ActionSet actionSet) => Parse(actionSet);
    }
}
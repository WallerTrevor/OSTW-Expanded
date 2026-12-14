using System.Collections.Generic;
using Deltin.Deltinteger.Compiler;

namespace Deltin.Deltinteger.Parse
{
    class DefinedStructInstance : StructInstance
    {
        public DefinedStructInitializer Provider { get; }

        public DefinedStructInstance(DefinedStructInitializer provider, InstanceAnonymousTypeLinker genericsLinker) : base(provider, genericsLinker)
        {
            Provider = provider;

            // Its operators come first (OperatorOverloads.cs); then the = every struct has, as StructInstance gives it.
            Operations = new OperatorOverloads.StructOperations(this, genericsLinker);
            Operations.AddAssignmentOperator();
            Operations.DefaultAssignment = !provider.Parallel;

            Constructors = new Constructor[] {
                new Constructor(this, Provider.DefinedAt, AccessLevel.Public)
            };

            Description = provider.Doc?.Description;

            // A record compares field by field.
            if (provider.IsRecord)
                Operations.AddTypeOperation(Records.RecordValues.Equality(this, provider.BooleanType));
        }

        Constructor[] _recordConstructors;

        /// <summary>A record's constructor takes its values in order (made when first asked for: it needs the fields).</summary>
        public override Constructor[] Constructors
        {
            get => Provider.IsRecord ? _recordConstructors ??= new Constructor[] { new Records.RecordConstructor(this, Provider.DeltinScript) } : base.Constructors;
            protected set => base.Constructors = value;
        }

        public override IWorkshopTree New(ActionSet actionSet, Constructor constructor, WorkshopParameter[] parameters)
            => constructor is Records.RecordConstructor ? Records.RecordValues.New(this, parameters) : base.New(actionSet, constructor, parameters);

        public override IEnumerable<CodeType> GetAssigningTypes()
        {
            yield return this; // Structs are always assigning types.

            // Get the generics that are assigning types.
            for (int i = 0; i < Generics.Length; i++)
                if (Provider.GenericAssigns[i])
                    foreach (var recursive in Generics[i].GetAssigningTypes())
                        yield return recursive;
        }

        public override void Call(ParseInfo parseInfo, DocRange callRange)
        {
            base.Call(parseInfo, callRange);
            parseInfo.Script.Elements.AddDeclarationCall(Provider, new DeclarationCall(callRange, false));
            parseInfo.Script.AddDefinitionLink(callRange, Provider.DefinedAt);
        }
    }
}
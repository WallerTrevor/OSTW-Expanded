using System;
using System.Linq;
using System.Collections.Generic;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Parse.Variables;

namespace Deltin.Deltinteger.Parse
{
    public class DefinedClass : ClassType
    {
        readonly ParseInfo _parseInfo;
        readonly DefinedClassInitializer _definedInitializer;
        readonly InstanceAnonymousTypeLinker _typeLinker;
        /// <summary>Its type arguments, for code of the class compiled for it (a destructor, Destructors.cs).</summary>
        public InstanceAnonymousTypeLinker TypeLinker => _typeLinker;

        public DefinedClass(ParseInfo parseInfo, DefinedClassInitializer initializer, CodeType[] generics) : base(initializer.Name, initializer)
        {
            CanBeDeleted = true;
            Generics = generics;

            _parseInfo = parseInfo;
            _definedInitializer = initializer;
            _typeLinker = new InstanceAnonymousTypeLinker(initializer.GenericTypes, generics);

            Description = initializer.Doc?.Description;
        }

        protected override void Setup()
        {
            base.Setup();

            Extends = _definedInitializer.Extends?.GetRealType(_typeLinker);

            ObjectScope = new Scope();
            StaticScope = new Scope();

            // Add elements to scope.
            foreach (var element in _definedInitializer.DeclaredElements)
            {
                var instance = element.AddInstance(this, _typeLinker);

                // Virtual function. An override can be overridden again (unless sealed, which an override of it is told):
                // a class that extends this one overrides this override, so a call on this class reaches it.
                if (element is DefinedMethodProvider provider && (provider.Virtual || provider.OverridingFunction is not null))
                    Elements.AddVirtualFunction((IMethod)instance);

                // Virtual variable
                if (element is Var var && var.Virtual)
                    Elements.AddVirtualVariable((IVariableInstance)instance);
            }

            if (Extends is ClassType classType)
            {
                classType.Elements.AddToScope(_parseInfo.TranslateInfo, ObjectScope, true);
                classType.Elements.AddToScope(_parseInfo.TranslateInfo, StaticScope, false);
            }

            // Drone.All, Drone.Count and Drone.Where(...) (EntityQueries.cs): its own, not inherited, and only where the
            // name isn't taken.
            if (Generics.Length == 0)
                EntityQueries.AddTo(StaticScope, this, _parseInfo.TranslateInfo.Types);

            // Add constructors.
            Constructors = new Constructor[_definedInitializer.Constructors.Length];
            for (int i = 0; i < _definedInitializer.Constructors.Length; i++)
                Constructors[i] = _definedInitializer.Constructors[i].GetInstance(this, _typeLinker);
        }

        protected override void New(ActionSet actionSet, NewClassInfo newClassInfo)
        {
            AddObjectVariablesToAssigner(actionSet.ToWorkshop, new(newClassInfo.ObjectReference), actionSet.IndexAssigner);

            // Set initial variable values.
            SetInitialVariableValues(actionSet, this);

            // Run the constructor.
            newClassInfo.Constructor.Parse(actionSet.New((Element)newClassInfo.ObjectReference.GetVariable()), newClassInfo.Parameters);
        }

        private static void SetInitialVariableValues(ActionSet actionSet, ClassType classType)
        {
            while (classType is not null)
            {
                foreach (var variable in classType.Variables)
                    VariableHelper.SetToInitialValue(actionSet, variable);
                classType = classType.Extends as ClassType;
            }
        }

        public override CodeType GetRealType(InstanceAnonymousTypeLinker instanceInfo)
        {
            var newGenerics = new CodeType[Generics.Length];

            for (int i = 0; i < newGenerics.Length; i++)
            {
                if (Generics[i] is AnonymousType at && instanceInfo.Links.ContainsKey(at))
                    newGenerics[i] = instanceInfo.Links[at];
                else
                    newGenerics[i] = Generics[i].GetRealType(instanceInfo);
            }

            return _definedInitializer.GetInstance(new GetInstanceInfo(newGenerics));
        }

        public override void Call(ParseInfo parseInfo, DocRange callRange)
        {
            base.Call(parseInfo, callRange);
            parseInfo.Script.Elements.AddDeclarationCall(_definedInitializer, new DeclarationCall(callRange, false));
            parseInfo.Script.AddDefinitionLink(callRange, _definedInitializer.DefinedAt);
        }
    }
}
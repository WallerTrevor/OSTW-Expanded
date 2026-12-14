#nullable enable
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Variables.Build;

namespace Deltin.Deltinteger.Parse.Records;

// Records: record Stats(Number Hp, Number Speed = 5); at the top of a file. A record is a struct (the parser makes one,
// with a public field for each value) whose fields can't be assigned: new Stats(100) makes one, setting the fields in
// order (Speed is 5 when left out), stats with { Hp = 50 } makes a changed copy, and == and != compare every field. So a
// record costs what a struct costs: a variable for each field, no hidden ones. 'with' works on any struct: it is the
// struct literal {Hp: 50, ..stats}, with stats worked out once, and assigning it to the variable it copies sets only the
// fields that change.

/// <summary>A record's value: a field that can't be assigned.</summary>
class RecordFieldComponent(VariableDeclaration declaration) : IVariableComponent
{
    public DocRange Range => declaration.Identifier?.Range ?? declaration.Range;
    public bool WasRejected { get; set; }
    public string RejectMessage() => "Record values can't be declared here";
    public bool CheckConflicts(VariableComponentCollection componentCollection) => true;
    public void Validate(VariableComponentCollection componentCollection) { }
    public void Apply(VarInfo varInfo) => varInfo.ReadOnly = true;
}

/// <summary>A changed copy: <c>source with { Field = value, ... }</c>, the struct literal <c>{Field: value, ..source}</c>.</summary>
class WithAction : IExpression
{
    readonly IExpression _copy;

    public WithAction(ParseInfo parseInfo, Scope scope, WithExpression context)
    {
        var source = parseInfo.ClearExpectations().GetExpression(scope, context.Source);
        var type = source.Type();
        if (type is StructInstance structType and not Tuples.TupleType)
            _copy = new StructDeclarationExpression(parseInfo.SetExpectType(structType), scope, context.Changes, source, context.Source.Range);
        else
        {
            // A variable that doesn't exist has its error already.
            if (type is not null && !CodeTypeHelpers.IsUnknown(type) && !MissingVariable.Is(source))
                parseInfo.Error($"Only a struct or a record can be copied with 'with': {type.GetName()} is neither", context.WithToken);
            _copy = source;
        }
    }

    public CodeType Type() => _copy.Type();
    public IWorkshopTree Parse(ActionSet actionSet) => _copy.Parse(actionSet);
}

/// <summary><c>new Stats(100, 5)</c>: one parameter for each of the record's values, in order, with their defaults.</summary>
class RecordConstructor : Constructor
{
    public RecordConstructor(DefinedStructInstance record, DeltinScript deltinScript) : base(record, record.Provider.DefinedAt, AccessLevel.Public)
    {
        Parameters = record.Variables.Select(field => new CodeParameter(field.Name, field.Documentation, field.CodeType.GetCodeType(deltinScript),
            (field.Provider as Var)?.InitialValue)).ToArray();
        Documentation = record.Provider.Doc?.Description;
    }
}

static class RecordValues
{
    /// <summary>A record made from its values, in order.</summary>
    public static IWorkshopTree New(DefinedStructInstance record, WorkshopParameter[] parameters)
    {
        var values = new Dictionary<string, IWorkshopTree>();
        for (int i = 0; i < record.Variables.Length; i++)
            values.Add(record.Variables[i].Name, parameters[i].Value);
        return new LinkedStructValue(values);
    }

    /// <summary>== and != on a record: every field the same (fields that are structs, field by field), or any not.</summary>
    public static ITypeOperation[] Equality(StructInstance record, CodeType boolean) => [
        new TypeOperation(TypeOperator.Equal, record, boolean, (left, right) => Compare(left, right, Operator.Equal)),
        new TypeOperation(TypeOperator.NotEqual, record, boolean, (left, right) => Compare(left, right, Operator.NotEqual))
    ];

    static IWorkshopTree Compare(IWorkshopTree left, IWorkshopTree right, Operator op)
    {
        if (left is not IStructValue && right is not IStructValue)
            return Element.Compare(left, op, right);

        var leftStruct = StructHelper.ExtractStructValue(left);
        var rightStruct = StructHelper.ExtractStructValue(right);
        IWorkshopTree? all = null;
        foreach (var name in leftStruct.GetNames())
        {
            var field = Compare(leftStruct.GetValue(name), rightStruct.GetValue(name), op);
            all = all is null ? field : op == Operator.Equal ? Element.And(all, field) : Element.Or(all, field);
        }
        return all ?? Element.Compare(left, op, right);
    }
}

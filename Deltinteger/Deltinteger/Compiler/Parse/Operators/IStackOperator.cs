#nullable enable

using System;
using System.Collections.Generic;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Model;
namespace Deltin.Deltinteger.Compiler.Parse.Operators;

enum OperatorType
{
    Other,
    Sentinel,
    Unary,
    Ternary,
    RhsTernary,
}

interface IStackOperator<T>
{
    int GetPrecedence();
    OperatorType GetOperatorType();
    Result<T, IParserError> ToExpression(IExpressionStackHelper<T> stackHelper);

    public static IStackOperator<T> Sentinel { get; } = new SentinelStackOperator();

    class SentinelStackOperator : IStackOperator<T>
    {
        public int GetPrecedence() => 0;
        public OperatorType GetOperatorType() => OperatorType.Sentinel;
        public Result<T, IParserError> ToExpression(IExpressionStackHelper<T> stackHelper) =>
            throw new NotImplementedException();
    }
}

record IndexerStackOperator<T>(Token LeftBracket, T Index, Token? RightBracket) : IStackOperator<T>
{
    public OperatorType GetOperatorType() => OperatorType.Other;
    public int GetPrecedence() => CStyleOperator.ArrayIndexPrecedence;
    public Result<T, IParserError> ToExpression(IExpressionStackHelper<T> stackHelper)
    {
        var array = stackHelper.PopOperand();
        return stackHelper.GetFactory().CreateIndexer(array, LeftBracket, Index, RightBracket);
    }
}

record InvokeStackOperator(Token LeftParentheses, Token RightParentheses, List<ParameterValue> Values) : IStackOperator<IParseExpression>
{
    public OperatorType GetOperatorType() => OperatorType.Other;
    public int GetPrecedence() => CStyleOperator.InvokePrecedence;
    public Result<IParseExpression, IParserError> ToExpression(IExpressionStackHelper<IParseExpression> stackHelper)
    {
        var value = stackHelper.PopOperand();
        return new FunctionExpression(value, LeftParentheses, RightParentheses, Values);
    }
}

/// <summary>'value with { ... }': below '.', indexing and calls (zombie.stats with { ... } copies zombie.stats), above
/// the other operators, as in C#.</summary>
record WithStackOperator(Parser Parser, Token With, StructDeclarationContext Changes) : IStackOperator<IParseExpression>
{
    public OperatorType GetOperatorType() => OperatorType.Other;
    public int GetPrecedence() => CStyleOperator.WithPrecedence;
    public Result<IParseExpression, IParserError> ToExpression(IExpressionStackHelper<IParseExpression> stackHelper)
    {
        var source = stackHelper.PopOperand();
        return Parser.EndNodeFrom(new WithExpression(source, With, Changes), source.Range?.Start ?? With.Range.Start);
    }
}

/// <summary>'value switch { ... }': as 'with' (C# puts them together, below unary operators).</summary>
record SwitchStackOperator(Parser Parser, Token SwitchToken, List<SwitchArm> Arms, Token CloseBrace) : IStackOperator<IParseExpression>
{
    public OperatorType GetOperatorType() => OperatorType.Other;
    public int GetPrecedence() => CStyleOperator.WithPrecedence;
    public Result<IParseExpression, IParserError> ToExpression(IExpressionStackHelper<IParseExpression> stackHelper)
    {
        var value = stackHelper.PopOperand();
        return Parser.EndNodeFrom(new SwitchExpression(value, SwitchToken, Arms, CloseBrace), value.Range?.Start ?? SwitchToken.Range.Start);
    }
}

/// <summary>'value!': as a call (target!.score is (target!).score).</summary>
record NonNullStackOperator(Parser Parser, Token Bang) : IStackOperator<IParseExpression>
{
    public OperatorType GetOperatorType() => OperatorType.Other;
    public int GetPrecedence() => CStyleOperator.InvokePrecedence;
    public Result<IParseExpression, IParserError> ToExpression(IExpressionStackHelper<IParseExpression> stackHelper)
    {
        var value = stackHelper.PopOperand();
        return Parser.EndNodeFrom(new NonNullExpression(value, Bang), value.Range?.Start ?? Bang.Range.Start);
    }
}

record TypeCastStackOperator(Parser Parser, IParseType CastingTo, DocPos StartPosition) : IStackOperator<IParseExpression>
{
    public OperatorType GetOperatorType() => OperatorType.Other;
    public int GetPrecedence() => CStyleOperator.TypeCastPrecedence;
    public Result<IParseExpression, IParserError> ToExpression(IExpressionStackHelper<IParseExpression> stackHelper)
    {
        var value = stackHelper.PopOperand();
        return Parser.EndNodeFrom(new TypeCast(CastingTo, value), StartPosition);
    }
}
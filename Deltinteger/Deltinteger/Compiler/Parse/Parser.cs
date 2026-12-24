using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler.Parse.Operators;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Compiler.Parse.Lexing;
using Deltin.Deltinteger.Compiler.File;
using MediatR;

namespace Deltin.Deltinteger.Compiler.Parse
{
    public class Parser
    {
        Lexer Lexer { get; }
        int Token { get; set; }
        Token Current => Lexer.ScanTokenAt(Token);
        Token CurrentOrLast => Lexer.ScanTokenAtOrLast(Token);
        Token Previous => Lexer.ScanTokenAt(Token - 1);
        TokenType Kind => Current?.TokenType ?? TokenType.EOF;
        bool IsFinished => Kind == TokenType.EOF;

        public Stack<TokenCapture> TokenCaptureStack { get; } = new Stack<TokenCapture>();
        public Stack<int> TokenRangeStart { get; } = new Stack<int>();
        public Stack<bool> TernaryCheck { get; } = new Stack<bool>();
        public Stack<bool> StringCheck { get; } = new Stack<bool>();
        public List<TokenCapture> NodeCaptures { get; } = new List<TokenCapture>();
        public List<IParserError> Errors { get; } = new List<IParserError>();

        private readonly VersionInstance _content;
        private readonly ParserSettings _parserSettings;
        private readonly IncrementalParse? _increment;

        readonly OperatorStack<IParseExpression> _operatorStack = new(new OstwOperandFactory());
        readonly OperatorStack<IVanillaExpression> _vanillaOperatorStack = new(new VanillaOperandFactory());

        private int LookaheadDepth = 0;

        public Parser(VersionInstance content, ParserSettings parserSettings, IncrementalParse? increment)
        {
            // #if lines (Directives.cs): the lexer reads the text with the lines this build leaves out blanked, and
            // never incrementally, since a change to one line can change which lines are left out.
            if (Directives.AnyIn(content.Text))
            {
                _directives = Directives.Process(content.Text, parserSettings.Symbols);
                Errors.AddRange(_directives.Errors);
                increment = null;
            }
            Lexer = new(parserSettings, increment?.IncrementalLexer, _directives is null ? content : new VersionInstance(_directives.Text));
            _content = content;
            _parserSettings = parserSettings;
            _increment = increment;
            StringCheck.Push(false);
        }

        /// <summary>The file's #if lines for this build, or null when it has none.</summary>
        readonly DirectiveResult _directives;

        Token Consume()
        {
            if (!IsFinished)
            {
                Token++;

                if (LookaheadDepth == 0)
                    Lexer.ProgressTo(Token);

                return Lexer.ScanTokenAt(Token - 1);
            }
            return null;
        }

        void StartTokenCapture()
        {
            if (LookaheadDepth == 0)
                TokenCaptureStack.Push(new TokenCapture(Token));
        }

        T EndTokenCapture<T>(T node) where T : Node
        {
            if (LookaheadDepth == 0)
            {
                var capture = TokenCaptureStack.Pop();
                capture.Finish(Token, node);
                node.Range = TokenAtOrEnd(capture.StartToken).Range + Previous.Range;
                if (capture.IsValid) NodeCaptures.Add(capture);
            }
            return node;
        }

        void PopEndTokenCapture(object node)
        {
            if (LookaheadDepth == 0)
            {
                var capture = TokenCaptureStack.Pop();
                // todo: Shouldn't this be T - 1?
                capture.Finish(Token, node);
                if (capture.IsValid)
                    NodeCaptures.Add(capture);
            }
        }

        void StartNode()
        {
            if (LookaheadDepth == 0)
                TokenRangeStart.Push(Token);
        }

        void StartNodeAtLast()
        {
            if (LookaheadDepth == 0)
                TokenRangeStart.Push(Token - 1);
        }

        T EndNode<T>(T node) where T : INodeRange
        {
            if (LookaheadDepth == 0)
                node.Range = new DocRange(
                    Lexer.GetTokenAtOrEnd(TokenRangeStart.Pop()).Range.Start,
                    Lexer.GetTokenAtOrEnd(Token - 1).Range.End);
            return node;
        }

        T EndNodeWithoutPopping<T>(T node) where T : INodeRange
        {
            if (LookaheadDepth == 0)
                node.Range = new DocRange(Lexer.ScanTokenAtOrLast(TokenRangeStart.Peek()).Range.Start, Previous.Range.End);
            return node;
        }

        public T EndNodeFrom<T>(T node, DocPos start) where T : INodeRange
        {
            if (LookaheadDepth == 0)
                node.Range = start + TokenAtOrEnd(Token - 1).Range.End;
            return node;
        }

        void PopNodeStack()
        {
            if (LookaheadDepth == 0)
                TokenRangeStart.Pop();
        }

        T Node<T>(Func<T> func) where T : INodeRange
        {
            StartNode();
            T r = func();
            return EndNode(r);
        }

        T CaptureRange<T>(Func<CaptureRangeHelper, T> func) => func(new CaptureRangeHelper(this, Token));

        readonly record struct CaptureRangeHelper(Parser Parser, int StartToken)
        {
            public readonly DocRange GetRange() => new(
                start: Parser.Lexer.GetTokenAtOrEnd(StartToken).Range.Start,
                end: Parser.Lexer.GetTokenAtOrEnd(Math.Max(Parser.Token - 1, StartToken)).Range.End);
        }

        /// <summary>Gets an existing parsing tree at the current position.</summary>
        /// <param name="node">The resulting node.</param>
        /// <typeparam name="T">The expected node type.</typeparam>
        /// <returns>A boolean determining whether a compatible node was found.</returns>
        bool GetIncrementalNode<T>(out T node)
        {
            // If the last syntax tree was not provided or the current token is inside the change range, return null.
            if (_increment is null || (Token >= _increment.Value.ChangeStartToken() && !Lexer.IsLexCompleted()))
            {
                node = default;
                return false;
            }

            // Iterate through each cached node.
            foreach (var capture in _increment.Value.NodeCaptures)
            {
                bool surpassesIncrementalChange = Token > _increment.Value.ChangeStartToken();
                int delta = surpassesIncrementalChange ? Lexer.GetTokenDelta() : 0;

                // If the node's type is equal to the expected node type
                // and the cached node's start token index is equal to the current token's index (adjusted for token difference if the current token is past the change position) 
                if (capture.Node.GetType() == typeof(T) &&
                    // The capture's end token (capture.startToken + capture.Length) preceeds (<) the token where the change starts (Lexer.IncrementalChangeStart)
                    // OR the Lexer's increment is completed (Lexer.IsPushCompleted) and the capture's start token (capture.startToken) proceeds (>) the token where
                    // the change starts (Lexer.IncrementalChangeStart)
                    //
                    // This makes sure we do not reuse a changed incremental node.
                    (capture.StartToken + capture.Length < _increment.Value.ChangeStartToken() || (Lexer.IsLexCompleted() && capture.StartToken > Lexer.LexResyncedAt())) &&
                    // If this surpasses the incremental change range, make sure the push is completed.
                    (!surpassesIncrementalChange || Lexer.IsLexCompleted()) &&
                    // Make sure the incremental node's position matches the current Token (capture.StartToken + ... = Token).
                    // If Token surpasses the incremental change range (surpassesIncrementalChange), then offset by the change delta.
                    capture.StartToken + delta == Token)
                {
                    // Then return the node then advance by the number of tokens in the cached node.
                    node = (T)capture.Node;
                    Token += capture.Length;
                    return true;
                }
            }

            // No matching node was found.
            node = default;
            return false;
        }

        T GetIncrementalNode<T>(Func<T> factory)
        {
            StartTokenCapture();
            if (!GetIncrementalNode(out T node))
                node = factory();
            PopEndTokenCapture(node);
            return node;
        }

        void AddError(IParserError error)
        {
            // If we are currently doing a lookahead, don't add errors.
            if (LookaheadDepth != 0) return;

            // If the error being added overlaps other errors, do not add it.
            foreach (var existing in Errors)
                if (error.Range.DoOverlap(existing.Range))
                    return;

            // Mark the current incremental token as containing an error.
            foreach (var item in TokenCaptureStack)
                item.HasError = true;

            // Error is good to go.
            Errors.Add(error);
        }

        void AddError(string message) => AddError(IParserError.New(CurrentOrLast.Range, message));

        void Lookahead(Action action)
        {
            LookaheadDepth++;
            int position = Token;
            action();
            Token = position;
            LookaheadDepth--;
        }

        T Lookahead<T>(Func<T> action)
        {
            T result = default(T);
            Lookahead(() =>
            {
                result = action.Invoke();
            });
            return result;
        }

        bool Is(TokenType type)
        {
            switch (type)
            {
                default: return Kind == type;
                case TokenType.Identifier: return Kind.IsIdentifier();
            }
        }

        bool Is(TokenType type, int lookahead)
        {
            TokenType currentTokenType = Lexer.ScanTokenAt(Token + lookahead)?.TokenType ?? TokenType.EOF;
            switch (type)
            {
                default: return type == currentTokenType;
                case TokenType.Identifier: return currentTokenType.IsIdentifier();
            }
        }

        static bool Is(TokenType source, TokenType type)
        {
            return type switch
            {
                TokenType.Identifier => source.IsIdentifier(),
                _ => source == type,
            };
        }

        TokenType NextNonDecorativeToken()
        {
            for (int i = 0; ; i++)
            {
                var current = Lexer.ScanTokenAt(Token + i);
                if (current == null)
                    return TokenType.EOF;
                else if (!current.TokenType.IsDecorative())
                    return current.TokenType;
            }
        }

        Token TokenAtOrEnd(int position) => Lexer.ScanTokenAtOrLast(position);

        /// <summary>If the current token's type is equal to the specified type in the 'type' parameter,
        /// advance then return true. Otherwise, error then return false.</summary>
        /// <param name="type">The expected token type.</param>
        Token ParseExpected(TokenType type)
        {
            if (Is(type))
                return Consume();
            AddError(ErrorExpected(type));
            return null;
        }

        Token ParseExpected(params TokenType[] types)
        {
            foreach (var type in types)
                if (Is(type))
                    return Consume();
            AddError(ErrorExpected(types));
            return null;
        }

        /// <summary>If the current token's type is equal to the specified type in the 'type' parameter,
        /// the out parameter 'token' will be non-null and 'true' is returned. Otherwise, 'token' will be
        /// null and 'false' is returned.</summary>
        /// <param name="type">The expected token type.</param>
        /// <param name="token">The receieved token.</param>
        /// <returns>True if the current token's type matches 'type', false otherwise.</returns>
        bool ParseExpected(TokenType type, out Token token)
        {
            if (Kind == type)
            {
                token = Consume();
                return true;
            }
            AddError(ErrorExpected(type));
            token = null;
            return false;
        }

        IParserError ErrorExpected(params TokenType[] types) => new ExpectedTokenError(CurrentOrLast.Range, types);

        /// <summary></summary>
        /// <returns></returns>
        Token ParseOptional(TokenType type)
        {
            if (Is(type))
                return Consume();
            return null;
        }

        /// <summary></summary>
        /// <param name="type"></param>
        /// <returns></returns>
        bool ParseOptional(TokenType type, out Token result)
        {
            if (Is(type))
            {
                result = Consume();
                return true;
            }
            result = null;
            return false;
        }

        bool ParseOptionalWithMetaComment(TokenType type, out Token result, out MetaComment comment)
        {
            int forwardToken = 0;
            for (; Is(TokenType.ActionComment, forwardToken); forwardToken++) { }
            if (Is(type, forwardToken))
            {
                comment = ParseMetaComment();
                result = Consume();
                return true;
            }
            result = null;
            comment = null;
            return false;
        }

        bool ParseToken(TokenType type, bool isExpected, out Token result)
        {
            result = ParseToken(type, isExpected);
            return result;
        }

        Token ParseToken(TokenType type, bool isExpected)
        {
            return isExpected ? ParseExpected(type) : ParseOptional(type);
        }

        void Unexpected(bool root)
        {
            if ((root || Kind.IsSkippable()) && Kind != TokenType.EOF)
                AddError(new UnexpectedToken(Consume()));
        }

        Token ParseSemicolon(bool parse = true)
        {
            if (parse)
                return ParseExpected(TokenType.Semicolon);
            return null;
        }

        Token ParseOptionalSemicolon(bool parse = true)
        {
            if (parse)
                return ParseOptional(TokenType.Semicolon);
            return null;
        }

        // Operators
        void PushOperator(IStackOperator<IParseExpression> op) => _operatorStack.PushOperator(op);

        enum BinaryRhsMode
        {
            Default,
            Dot,
            Squiggle
        }

        bool TryParseBinaryOperator<T>(out IStackOperator<T> stackOperator, out BinaryRhsMode binaryRhsMode)
        {
            foreach (var op in CStyleOperator.BinaryOperators)
            {
                // Do not parse '>' if we are in a formatted string and the following token is not an identifier.
                if (op.Text == ">" && StringCheck.Peek() && !Lexer.ScanTokenAt(Token + 1).TokenType.IsStartOfExpression())
                    continue;

                // Do not parse right-hand ternary if the top operator is not a left-hand ternary operator.
                if (op.Type == CStyleOperatorType.TernaryRight && !TernaryCheck.Peek())
                    continue;

                if (ParseOptional(op.OstwTokenType, out Token token))
                {
                    if (op.Type == CStyleOperatorType.TernaryLeft)
                        TernaryCheck.Push(true);
                    else if (op.Type == CStyleOperatorType.TernaryRight)
                        TernaryCheck.Pop();

                    stackOperator = op.AsStackOperator<T>(token);
                    binaryRhsMode = op == CStyleOperator.Dot ? BinaryRhsMode.Dot :
                        op == CStyleOperator.Squiggle ? BinaryRhsMode.Squiggle : BinaryRhsMode.Default;
                    return true;
                }
            }

            stackOperator = null;
            binaryRhsMode = BinaryRhsMode.Default;
            return false;
        }

        IStackOperator<IParseExpression> ParseUnaryOperator()
        {
            // Operator !expr
            if (ParseOptional(TokenType.Exclamation, out var not))
                return CStyleOperator.Not.AsStackOperator<IParseExpression>(not);

            // Operator -expr
            else if (ParseOptional(TokenType.Subtract, out var inverse))
                return CStyleOperator.Inv.AsStackOperator<IParseExpression>(inverse);

            // No unary found.
            return null;
        }

        // Expressions
        NumberExpression ParseNumber()
        {
            StartNode();

            // Negative number.
            bool negative = ParseOptional(TokenType.Subtract);

            // Get the number.
            Token numberToken = ParseExpected(TokenType.Number);

            // Parse the value.
            double value = 0;
            if (numberToken)
            {
                value = double.Parse(numberToken.Text);
                if (negative) value = -value;
            }

            // Done.
            return EndNode(new NumberExpression(value) { HasDecimalPoint = numberToken && numberToken.Text.Contains('.') });
        }

        bool IsNumber() => Is(TokenType.Number) || (Is(TokenType.Subtract) && Is(TokenType.Number, 1));

        /// <summary>Parses the current expression. In most cases, 'GetContainExpression' should be called instead.</summary>
        /// <returns>The resulting expression.</returns>
        public void GetExpressionWithArray()
        {
            IParseExpression expression;
            switch (Kind)
            {
                // Negative number or unary operator
                case TokenType.Subtract:
                    if (IsNumber())
                    {
                        expression = ParseNumber();
                        break;
                    }
                    goto case TokenType.Exclamation;

                // Unary operator
                case TokenType.Exclamation:
                    var op = ParseUnaryOperator();
                    PushOperator(op);
                    GetExpressionWithArray();
                    return;

                // Type cast
                case TokenType.LessThan:
                    // Make sure this is actually a type cast and not an operator.
                    if (IsTypeCast())
                        ParseTypeCast();
                    goto default;

                default:
                    expression = GetSubExpression();
                    break;
            }
            _operatorStack.PushOperand(expression);
            GetArrayAndInvokes();
        }

        public void GetArrayAndInvokes()
        {
            while (true)
            {
                // Get the array index.
                if (ParseOptional(TokenType.SquareBracket_Open, out var open))
                {
                    IParseExpression index = GetContainExpression();
                    // End the closing square bracket.
                    var close = ParseExpected(TokenType.SquareBracket_Close);
                    // Push operator
                    PushOperator(new IndexerStackOperator<IParseExpression>(open, index, close));
                }
                // A changed copy: value with { Field = new value, ... }
                else if (IsWord("with") && Is(TokenType.CurlyBracket_Open, 1))
                {
                    var with = Consume();
                    PushOperator(new WithStackOperator(this, with, ParseWithChanges()));
                }
                // A value said not to be null: target!, before '.', ')', ',', ';', ']' or '}'.
                else if (Is(TokenType.Exclamation) && (Is(TokenType.Dot, 1) || Is(TokenType.Parentheses_Close, 1) || Is(TokenType.Comma, 1)
                    || Is(TokenType.Semicolon, 1) || Is(TokenType.SquareBracket_Close, 1) || Is(TokenType.CurlyBracket_Close, 1)))
                {
                    PushOperator(new NonNullStackOperator(this, Consume()));
                }
                // A switch expression: value switch { Pattern => result, ... }
                else if (Is(TokenType.Switch) && Is(TokenType.CurlyBracket_Open, 1))
                {
                    var switchToken = Consume();
                    var (arms, closeBrace) = ParseSwitchArms();
                    PushOperator(new SwitchStackOperator(this, switchToken, arms, closeBrace));
                }
                // Invoke
                else if (ParseOptional(TokenType.Parentheses_Open, out Token leftParentheses))
                {
                    // Parse parameters.
                    var values = ParseParameterValues();
                    // End the parentheses.
                    Token rightParentheses = ParseExpected(TokenType.Parentheses_Close) ?? CurrentOrLast;
                    // Update the expression.
                    PushOperator(new InvokeStackOperator(leftParentheses, rightParentheses, values));
                }
                // No more array indices or invocations.
                else break;
            }
        }

        /// <summary>
        /// The arms of a switch expression: <c>{ A => x, B or C => y, Circle(radius) when radius > 5 => w, _ => z }</c>,
        /// with an optional comma after the last. A pattern that is a name alone before '=>' is read as that name, not as
        /// a lambda's parameter.
        /// </summary>
        (List<SwitchArm> Arms, Token CloseBrace) ParseSwitchArms()
        {
            ParseExpected(TokenType.CurlyBracket_Open);
            var arms = new List<SwitchArm>();
            while (!Is(TokenType.CurlyBracket_Close) && !IsFinished)
            {
                StartNode();
                var patterns = new List<IParseExpression>();
                Token discard = null;
                if (IsWord("_") && (Is(TokenType.Arrow, 1) || IsWord("when", 1)))
                    discard = Consume();
                else
                    do patterns.Add(Is(TokenType.Identifier) && Is(TokenType.Arrow, 1) ? Identifier() : GetContainExpression());
                    while (ParseOptionalWord("or"));
                var (when, guard) = ParseOptionalGuard(true);
                var arrow = ParseExpected(TokenType.Arrow);
                var result = GetContainExpression();
                arms.Add(EndNode(new SwitchArm(patterns, discard, when, guard, arrow, result)));
                if (!ParseOptional(TokenType.Comma))
                    break;
            }
            var closeBrace = ParseExpected(TokenType.CurlyBracket_Close);
            return (arms, closeBrace);
        }

        /// <summary>The token index of the '=>' that ends the 'when' guard being read, or -1. It isn't a lambda's.</summary>
        int _guardArrow = -1;

        /// <summary>
        /// An arm's or a case's 'when' and its condition, when 'when' is next: <c>when radius > 5</c>. An arm's ends at the
        /// first '=>' outside brackets, so <c>when ready => 1</c> isn't read as the lambda <c>ready => 1</c>.
        /// </summary>
        (Token When, IParseExpression Guard) ParseOptionalGuard(bool endsAtArrow)
        {
            if (!IsWord("when"))
                return (null, null);
            var when = Consume();
            int outerArrow = _guardArrow;
            _guardArrow = endsAtArrow ? GuardArrow() : -1;
            var guard = GetContainExpression();
            _guardArrow = outerArrow;
            return (when, guard);
        }

        /// <summary>The index of the first '=>' outside brackets from here, or -1 when a ',' ';' or unmatched closing bracket comes first.</summary>
        int GuardArrow()
        {
            int depth = 0;
            for (int index = Token; ; index++)
            {
                var token = Lexer.ScanTokenAt(index);
                switch (token?.TokenType ?? TokenType.EOF)
                {
                    case TokenType.Parentheses_Open:
                    case TokenType.SquareBracket_Open:
                    case TokenType.CurlyBracket_Open:
                        depth++;
                        break;
                    case TokenType.Parentheses_Close:
                    case TokenType.SquareBracket_Close:
                    case TokenType.CurlyBracket_Close:
                        if (depth == 0)
                            return -1;
                        depth--;
                        break;
                    case TokenType.Arrow when depth == 0:
                        return index;
                    case TokenType.Comma when depth == 0:
                    case TokenType.Semicolon:
                    case TokenType.EOF:
                        return -1;
                }
            }
        }

        /// <summary>Consumes a word (an identifier with that text) when it is next.</summary>
        bool ParseOptionalWord(string word)
        {
            if (!IsWord(word))
                return false;
            Consume();
            return true;
        }

        /// <summary>The changes after 'with': <c>{ Hp = 50, Speed: 2 }</c>, as a struct literal's values ('=' or ':').</summary>
        StructDeclarationContext ParseWithChanges()
        {
            StartTokenCapture();
            ParseExpected(TokenType.CurlyBracket_Open);
            var values = ParseDelimitedList(TokenType.CurlyBracket_Close, () => Is(TokenType.Identifier), () =>
            {
                StartNode();
                var identifier = ParseExpected(TokenType.Identifier);
                if (!ParseOptional(TokenType.Equal))
                    ParseExpected(TokenType.Equal, TokenType.Colon);
                var value = GetContainExpression();
                return EndNode(new StructDeclarationVariableContext(null, identifier, value));
            });
            var closingBracket = ParseExpected(TokenType.CurlyBracket_Close);
            return EndTokenCapture(new StructDeclarationContext(values, closingBracket, null));
        }

        IParseExpression GetSubExpression()
        {
            switch (Kind)
            {
                // Numbers
                case TokenType.Number: return ParseNumber();
                // Booleans
                case TokenType.True: return new BooleanExpression(Consume(), true);
                case TokenType.False: return new BooleanExpression(Consume(), false);
                // Strings
                case TokenType.String: return Node(() => new StringExpression(null, Consume()));
                // Localized strings
                case TokenType.At: return Node(() => new StringExpression(Consume(), ParseExpected(TokenType.String)));
                // Interpolated strings
                case TokenType.InterpolatedStringTail:
                case TokenType.InterpolatedStringMiddle:
                case TokenType.InterpolatedStringHead:
                    return ParseInterpolatedString();
                // Null
                case TokenType.Null: return new NullExpression(Consume());
                // This
                case TokenType.This: return new ThisExpression(Consume());
                // Root
                case TokenType.Root: return new RootExpression(Consume());
                // New
                case TokenType.New: return ParseNew();
                // Array
                case TokenType.SquareBracket_Open: return ParseCreateArray();
                // Async
                case TokenType.Async: return ParseAsyncExpression();
                // Struct declaration
                case TokenType.CurlyBracket_Open: return ParseStructDeclaration();
                // Formatted string
                case TokenType.LessThan:
                    // Make sure that the following token is a string.
                    if (Is(TokenType.String, 1) || Is(TokenType.At, 1)) return ParseFormattedString();
                    goto default;
                // Json
                case TokenType.Import: return ParseJsonImport();
                // Other
                default:
                    // Check if this is a lambda before expression group or identifier.
                    if (IsLambda())
                        return ParseLambda();

                    // 'single' struct
                    else if (Is(TokenType.Single) && Is(TokenType.CurlyBracket_Open, 1))
                        return ParseStructDeclaration();

                    // Functions and identifiers
                    else if (Is(TokenType.Identifier))
                        return Identifier();

                    // Expression group.
                    else if (Is(TokenType.Parentheses_Open))
                        return ParseGroup();

                    // Unknown node
                    AddError(new InvalidExpressionTerm(CurrentOrLast));
                    return MissingElement();
            }
        }

        /// <summary>Parses an expression and handles operators. The caller must call 'Operands.Pop()', which is also used to get the resulting expression.</summary>
        void GetExpressionWithOperators()
        {
            // Push the expression
            GetExpressionWithArray();

            // Binary operator
            while (TryParseBinaryOperator<IParseExpression>(out var stackOperator, out var rhsMode))
            {
                PushOperator(stackOperator);
                if (rhsMode == BinaryRhsMode.Default)
                {
                    GetExpressionWithArray();
                }
                else
                {
                    _operatorStack.PushOperand(Identifier());
                    GetArrayAndInvokes();

                    if (rhsMode == BinaryRhsMode.Squiggle)
                        _operatorStack.PopAllOperators();
                }
            }

            _operatorStack.PopAllOperators();
        }

        /// <summary>Contains the operator stack and parses an expression.</summary>
        /// <returns>The resulting expression.</returns>
        IParseExpression GetContainExpression(bool stringCheck = false)
        {
            StringCheck.Push(stringCheck);
            TernaryCheck.Push(false);

            var result = _operatorStack.GetExpression(GetExpressionWithOperators);

            StringCheck.Pop();
            TernaryCheck.Pop();

            return result;
        }

        /// <summary>Parses an identifier or a function.</summary>
        /// <returns>An 'Identifier' or 'FunctionExpression'.</returns>
        public IParseExpression Identifier()
        {
            StartNode();
            Token identifier = ParseExpected(TokenType.Identifier);

            // Parse array
            var indices = new List<ArrayIndex>();
            while (ParseOptional(TokenType.SquareBracket_Open, out var left))
            {
                var expression = GetContainExpression();
                var right = ParseExpected(TokenType.SquareBracket_Close);
                indices.Add(new ArrayIndex(expression, left, right));
            }

            // Parse generics
            var generics = new List<IParseType>();
            if (indices.Count == 0 && IsGenerics())
                generics = ParseGenerics();

            return EndNode(MakeIdentifier(identifier, indices, generics));
        }

        /// <summary>Parses the inner parameter values of a function.</summary>
        /// <returns></returns>
        List<ParameterValue> ParseParameterValues()
        {
            if (Is(TokenType.Parentheses_Close)) return new List<ParameterValue>();
            return ParseDelimitedList(TokenType.Parentheses_Close, IsStartOfExpression, () =>
            {
                // Get the picky parameter name.
                Token pickyName = null;

                // Only get the picky parameter if the next 2 tokens is an identifier then a colon.
                if (Lookahead(() => ParseExpected(TokenType.Identifier) && ParseExpected(TokenType.Colon)))
                {
                    pickyName = ParseExpected(TokenType.Identifier);
                    ParseExpected(TokenType.Colon);
                }

                // Get the expression.
                var expression = GetContainExpression();

                // Add the parameter.
                return new ParameterValue(pickyName, expression);
            });
        }

        List<T> ParseDelimitedList<T>(TokenType terminator, Func<bool> elementDeterminer, Func<T> parseElement)
        {
            return ParseDelimitedList(terminator, elementDeterminer, _ => parseElement(), null);
        }

        List<T> ParseDelimitedList<T>(TokenType terminator, Func<bool> elementDeterminer, Func<Token, T> parseElement, Func<Token, T> onMissing)
        {
            var values = new List<T>();

            Token lastComma = null;
            bool requireThisTime = false;
            while (true)
            {
                if (elementDeterminer())
                {
                    requireThisTime = false;
                    int s = Token;

                    T lastElement = parseElement(lastComma);
                    values.Add(lastElement);

                    if (ParseOptional(TokenType.Comma, out lastComma))
                    {
                        requireThisTime = true;
                        if (lastElement is IListComma listComma) listComma.NextComma = lastComma;
                        continue;
                    }

                    // Stop parsing list if this is the terminator.
                    if (Is(terminator))
                        break;

                    // There is a missing comma or terminator.
                    ParseExpected(TokenType.Comma);

                    // No tokens were consumed.
                    if (s == Token)
                    {
                        // If the current token cannot be skipped, stop parsing elements.
                        if (!Kind.IsSkippable())
                            break;
                        // Otherwise, consume the current token then continue.
                        else
                            Consume();
                    }
                    continue;
                }
                else if (requireThisTime && onMissing is not null)
                {
                    values.Add(onMissing(lastComma));
                }
                lastComma = null;
                requireThisTime = false;

                if (Is(terminator))
                    break;

                // If the current token cannot be skipped, stop parsing elements.
                if (!Kind.IsSkippable())
                    break;
                // Otherwise, consume the current token.
                else
                    Unexpected(false);
            }

            return values;
        }


        List<T> ParseList<T>(TokenType terminator, Func<bool> isElement, Func<T> parseElement) => ParseList(() => Is(terminator), isElement, parseElement);

        List<T> ParseList<T>(Func<bool> isTerminator, Func<bool> isElement, Func<T> parseElement)
        {
            var elements = new List<T>();
            while (!isTerminator.Invoke())
            {
                if (isElement())
                {
                    int s = Token;

                    // Parse the element.
                    elements.Add(parseElement());

                    // No tokens were consumed.
                    if (s == Token)
                    {
                        // If the current token cannot be skipped, stop parsing elements.
                        if (!Kind.IsSkippable())
                            break;
                        // Otherwise, consume the current token then continue.
                        else
                            Consume();
                    }
                }
                else
                {
                    // If the current token cannot be skipped, stop parsing elements.
                    if (!Kind.IsSkippable())
                        break;
                    // Otherwise, consume the current token.
                    else
                        Unexpected(false);
                }
            }
            return elements;
        }

        /// <summary>Parses a block.</summary>
        /// <returns>The resulting block.</returns>
        Block ParseBlock()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out Block block)) return EndTokenCapture(block);

            // Open block
            ParseExpected(TokenType.CurlyBracket_Open);

            // List of statements in the block
            var statements = ParseList(() => Is(TokenType.CurlyBracket_Close) || (Is(TokenType.ActionComment) && Is(TokenType.CurlyBracket_Close, 1)), () => Kind.IsStartOfStatement(), () => ParseStatement());


            //End Comment
            MetaComment metaComment = ParseMetaComment();
            // Close block
            ParseExpected(TokenType.CurlyBracket_Close);

            // Create the block
            var result = new Block(statements, metaComment);

            EndTokenCapture(result);

            // Done
            return result;
        }

        IParseStatement ParseStatement(bool parseSemicolon = true)
        {
            MetaComment metaComment = ParseMetaComment();

            IParseStatement statement;

            switch (Kind)
            {
                // Block
                case TokenType.CurlyBracket_Open: statement = ParseBlock(); break;
                // Continue and break
                case TokenType.Break: statement = ParseBreak(); break;
                case TokenType.Continue: statement = ParseContinue(); break;
                // Return
                case TokenType.Return: statement = ParseReturn(); break;
                // If
                case TokenType.If: statement = ParseIf(); break;
                // Switch
                case TokenType.Switch: statement = ParseSwitch(); break;
                // Loops
                case TokenType.For: statement = ParseFor(); break;
                case TokenType.While: statement = ParseWhile(); break;
                case TokenType.Foreach: statement = ParseForeach(); break;
                // Delete
                case TokenType.Delete: statement = ParseDelete(); break;
                // Declaration and expression statements.
                default:
                    // A tuple taken apart: (x, y) = Find(); (Destructuring.cs).
                    if (IsDestructuring())
                        statement = ParseDestructuring(parseSemicolon);
                    // Declaration
                    else if (IsDeclaration(false))
                        statement = ParseDeclaration(parseSemicolon);
                    // Expression statement
                    else
                        statement = ParseExpressionStatement(parseSemicolon);
                    break;
            }

            statement.Comment = metaComment;
            return statement;
        }

        IParseStatement ParseExpressionStatement(bool parseSemicolon)
        {
            StartNode();
            var comment = ParseOptional(TokenType.ActionComment);
            var expression = GetContainExpression();

            // Default if the current token is a semicolon.
            if (ParseOptionalSemicolon(parseSemicolon))
            {
                PopNodeStack();
                return ExpressionStatement(expression, comment);
            }

            IParseStatement result = null;

            // Assignment
            if (Kind.IsAssignmentOperator())
            {
                Token assignmentToken = Consume();

                // Get the value.
                var value = GetContainExpression();
                result = new Assignment(expression, assignmentToken, value, comment);
            }

            // Increment
            if (ParseOptional(TokenType.PlusPlus))
                result = new Increment(expression, false);

            // Decrement
            if (ParseOptional(TokenType.MinusMinus))
                result = new Increment(expression, true);

            // Statement found.
            if (result != null)
            {
                EndNode((Node)result);
                ParseSemicolon(parseSemicolon);
                return result;
            }
            // Default
            else
            {
                PopNodeStack();
                result = ExpressionStatement(expression, comment);
                ParseSemicolon(parseSemicolon);
                return result;
            }
        }

        /// <summary>
        /// A tuple taken apart (Destructuring.cs): parentheses with a comma between them and an assignment operator after
        /// them, (x, y) = ..., or 'define (' (define (health, at) = ...). (x) = 5 and (a, b) => ... are not.
        /// </summary>
        bool IsDestructuring()
        {
            bool define = Is(TokenType.Define) && Is(TokenType.Parentheses_Open, 1);
            if (!define && !Is(TokenType.Parentheses_Open))
                return false;
            return define || Lookahead(() => SkipTupleParentheses() && Kind.IsAssignmentOperator());
        }

        /// <summary>Skips the parentheses that start here, and says whether a comma is between them, not deeper: (a, b) but
        /// not (a + b) or ((a, b)).</summary>
        bool SkipTupleParentheses()
        {
            int depth = 0;
            bool comma = false;
            do
            {
                if (IsFinished) return false;
                if (Is(TokenType.Parentheses_Open)) depth++;
                else if (Is(TokenType.Parentheses_Close)) depth--;
                else if (Is(TokenType.Comma) && depth == 1) comma = true;
                Consume();
            }
            while (depth > 0);
            return comma;
        }

        /// <summary><c>(x, y) = value;</c>, <c>(Number health, Vector at) = value;</c> or <c>define (health, at) = value;</c>.
        /// The operator is checked when the code is compiled: only '=' takes a tuple apart.</summary>
        Destructuring ParseDestructuring(bool parseSemicolon)
        {
            StartNode();
            var define = ParseOptional(TokenType.Define);
            var pattern = ParseDestructuringPattern(define is not null);
            var assignment = Kind.IsAssignmentOperator() ? Consume() : ParseExpected(TokenType.Equal);
            var value = GetContainExpression();
            var result = EndNode(new Destructuring(define, pattern, assignment, value));
            ParseSemicolon(parseSemicolon);
            return result;
        }

        /// <summary>The parentheses a tuple is taken apart into. After 'define (' they hold only names (and parentheses).</summary>
        DestructuringPattern ParseDestructuringPattern(bool namesOnly)
        {
            StartNode();
            var left = ParseExpected(TokenType.Parentheses_Open);
            var elements = new List<DestructuringElement>();
            do elements.Add(ParseDestructuringElement(namesOnly));
            while (ParseOptional(TokenType.Comma));
            var right = ParseExpected(TokenType.Parentheses_Close);
            return EndNode(new DestructuringPattern(left, elements, right));
        }

        /// <summary>Where one value goes: parentheses taking it apart in turn, a new variable (a type and a name), '_', or a
        /// variable that exists.</summary>
        DestructuringElement ParseDestructuringElement(bool namesOnly)
        {
            StartNode();
            // ((a, b), c): parentheses with a comma between them, then the next value or the end.
            if (Is(TokenType.Parentheses_Open) && Lookahead(() => SkipTupleParentheses() && (Is(TokenType.Comma) || Is(TokenType.Parentheses_Close))))
                return EndNode(new DestructuringElement(null, null, null, ParseDestructuringPattern(namesOnly)));

            // define (health, at): a name.
            if (namesOnly)
                return EndNode(new DestructuringElement(null, ParseExpected(TokenType.Identifier), null, null));

            // Number health: a type and a name, then the next value or the end.
            if (Lookahead(() => ParseType().LookaheadValid && Is(TokenType.Identifier) && (Is(TokenType.Comma, 1) || Is(TokenType.Parentheses_Close, 1))))
            {
                var type = ParseType();
                return EndNode(new DestructuringElement(type, ParseExpected(TokenType.Identifier), null, null));
            }

            // _: a value to skip.
            if (IsWord("_") && (Is(TokenType.Comma, 1) || Is(TokenType.Parentheses_Close, 1)))
                return EndNode(new DestructuringElement(null, Consume(), null, null));

            // A variable that exists.
            return EndNode(new DestructuringElement(null, null, GetContainExpression(), null));
        }

        // Parses a struct or statement without the block/struct conflict. Used in places where either an expression or statement is expected.
        IParseStatement ParseStructOrStatement() => IsStructDeclaration() ? ExpressionStatement(ParseStructDeclaration(), null) : ParseStatement(false);

        Break ParseBreak()
        {
            StartNode();
            ParseExpected(TokenType.Break);
            var result = EndNode(new Break());
            ParseSemicolon();
            return result;
        }

        Continue ParseContinue()
        {
            StartNode();
            ParseExpected(TokenType.Continue);
            var result = EndNode(new Continue());
            ParseSemicolon();
            return result;
        }

        Return ParseReturn()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out Return ret)) return EndTokenCapture(ret);

            var returnToken = ParseExpected(TokenType.Return);
            IParseExpression expression = null;
            // Get the value being returned if the next token is not a semicolon.
            if (!Is(TokenType.Semicolon)) expression = GetContainExpression();
            // Parse the semicolon.
            ParseSemicolon();
            return EndTokenCapture(new Return(returnToken, expression));
        }

        If ParseIf()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out If @if)) return EndTokenCapture(@if);

            ParseExpected(TokenType.If);

            // Parse the expression.
            ParseExpected(TokenType.Parentheses_Open);
            var expression = GetContainExpression();
            ParseExpected(TokenType.Parentheses_Close);

            // The if's statement.
            var statement = ParseStatement();

            // The list of else-ifs.
            var elifs = new List<ElseIf>();

            // The else block.
            Else els = null;

            // Get the else-ifs and elses.
            while (ParseOptionalWithMetaComment(TokenType.Else, out _, out MetaComment branchComment))
            {
                // Each part's range starts at its 'else' (DeadCode.cs tells where a part never runs).
                StartNodeAtLast();

                // Else if
                if (ParseOptional(TokenType.If))
                {
                    // Parse the else-if's expression.
                    ParseExpected(TokenType.Parentheses_Open);
                    var elifExpr = GetContainExpression();
                    ParseExpected(TokenType.Parentheses_Close);

                    // Parse the else-if's statement.
                    var elifStatement = ParseStatement();

                    elifs.Add(EndNode(new ElseIf(elifExpr, elifStatement, branchComment)));
                }
                // Else
                else
                {
                    // Parse the else's block.
                    var elseStatement = ParseStatement();
                    els = EndNode(new Else(elseStatement, branchComment));

                    // Since this is an else, break since we don't need any more else-if or elses.
                    break;
                }
            }

            return EndTokenCapture(new If(expression, statement, elifs, els));
        }

        Switch ParseSwitch()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out Switch @switch)) return EndTokenCapture(@switch);

            // Start the switch.
            ParseExpected(TokenType.Switch);
            ParseExpected(TokenType.Parentheses_Open);

            // Get the switch's expression.
            var expression = GetContainExpression();

            ParseExpected(TokenType.Parentheses_Close);
            ParseExpected(TokenType.CurlyBracket_Open);

            // Get the statements.
            var statements = ParseList(TokenType.CurlyBracket_Close, () => Kind.IsStartOfStatement() || Is(TokenType.Case) || Is(TokenType.Default), () =>
            {
                // Case
                if (ParseOptional(TokenType.Case, out var caseToken))
                {
                    StartNodeAtLast();
                    // Get the case's value, and its 'when' guard if it has one.
                    var caseValue = GetContainExpression();
                    var (when, guard) = ParseOptionalGuard(false);
                    ParseExpected(TokenType.Colon);

                    // Add the case statement.
                    return EndNode(new SwitchCase(caseToken, caseValue, when, guard));
                }
                // Default
                else if (ParseOptional(TokenType.Default, out var defaultToken))
                {
                    StartNodeAtLast();
                    ParseExpected(TokenType.Colon);

                    // Add the default statement.
                    return EndNode(new SwitchCase(defaultToken));
                }
                // Normal statement
                else return ParseStatement();
            });

            ParseExpected(TokenType.CurlyBracket_Close);
            return EndTokenCapture(new Switch(expression, statements));
        }

        For ParseFor()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out For @for)) return EndTokenCapture(@for);

            ParseExpected(TokenType.For);
            ParseExpected(TokenType.Parentheses_Open);

            // Get the initializer.
            IParseStatement initializer = null;
            Token initializerToken = ParseOptionalSemicolon();
            if (!initializerToken)
            {
                initializer = ParseStatement(false);
                initializerToken = ParseSemicolon();
            }

            // Get the condition.
            IParseExpression condition = null;
            if (!ParseOptionalSemicolon())
            {
                condition = GetContainExpression();
                ParseSemicolon();
            }

            // Get the iterator.
            IParseStatement iterator = null;
            if (!Is(TokenType.Parentheses_Close))
                iterator = ParseStatement(false);

            // End the for parameters.
            ParseExpected(TokenType.Parentheses_Close);

            // 4 per tick, 1 every 0.5 (WorkSpread.cs).
            var pace = ParseLoopPace();

            // Get the for's statement.
            var statement = ParseStatement();

            // Done
            return EndTokenCapture(new For(initializer, condition, iterator, statement, initializerToken) { Pace = pace });
        }

        While ParseWhile()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out While node)) return EndTokenCapture(node);

            ParseExpected(TokenType.While);
            ParseExpected(TokenType.Parentheses_Open);

            // Get the condition.
            var condition = GetContainExpression();

            // End the while's condition closing parentheses.
            ParseExpected(TokenType.Parentheses_Close);

            // 4 per tick, 1 every 0.5 (WorkSpread.cs).
            var pace = ParseLoopPace();

            // Get the while's statement.
            var statement = ParseStatement();

            // Done
            return EndTokenCapture(new While(condition, statement) { Pace = pace });
        }

        Foreach ParseForeach()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out Foreach node)) return EndTokenCapture(node);

            ParseExpected(TokenType.Foreach);
            ParseExpected(TokenType.Parentheses_Open);

            // Each value taken apart (Destructuring.cs): foreach ((Number id, Vector at) in pairs),
            // foreach (define (id, at) in pairs). foreach ((Number, Vector) pair in pairs) has a variable.
            IParseType type = null;
            Token identifier = null, extended = null, patternDefine = null;
            DestructuringPattern pattern = null;
            if ((Is(TokenType.Define) && Is(TokenType.Parentheses_Open, 1)) ||
                (Is(TokenType.Parentheses_Open) && Lookahead(() => SkipTupleParentheses() && Is(TokenType.In))))
            {
                patternDefine = ParseOptional(TokenType.Define);
                pattern = ParseDestructuringPattern(patternDefine is not null);
            }
            else
            {
                // Get the variable.
                type = ParseType();
                identifier = ParseExpected(TokenType.Identifier);
                extended = ParseOptional(TokenType.Exclamation);
            }

            // Parse in.
            ParseExpected(TokenType.In);

            // Parse the value.
            var value = GetContainExpression();

            ParseExpected(TokenType.Parentheses_Close);

            // 4 per tick, 1 every 0.5 (WorkSpread.cs).
            var pace = ParseLoopPace();

            // Get the foreach's statement.
            var statement = ParseStatement();

            // Done
            return EndTokenCapture(new Foreach(type, identifier, value, statement, extended) { Pattern = pattern, PatternDefine = patternDefine, Pace = pace });
        }

        /// <summary>A loop's pace, after its head (WorkSpread.cs): <c>4 per tick</c> or <c>1 every 0.5</c>, or null.</summary>
        LoopPace ParseLoopPace() => !Is(TokenType.CurlyBracket_Open) && IsLoopPace() ? ParsePace() : null;

        /// <summary>Whether a pace comes next: a count, then the word 'per' or 'every'. The count's tokens are only stepped
        /// over, never parsed: nodes made in a lookahead have no ranges, and a call's node reads its target's range, so
        /// parsing <c>Heal(AllPlayers(), 5)</c> here would throw. Outside brackets a count holds only what a value can,
        /// so a loop's action written without braces stops the scan at its first '=', '++', ';' or keyword, and a
        /// variable declared as that action (<c>foreach (x in a) Number per;</c>) is told apart by the ';' or '=' after
        /// its name. 'per tick' or 'every 0.5' with no count before it is a pace too, for ParsePace to say what is
        /// missing.</summary>
        bool IsLoopPace() => Lookahead(() =>
        {
            if (IsPaceWithoutCount()) return true;
            int depth = 0;
            bool first = true;
            while (!IsFinished && !Is(TokenType.Semicolon))
            {
                if (depth == 0)
                {
                    if (!first && IsPaceWord()) return true;
                    if (!IsPaceCountToken()) return false;
                }
                if (Is(TokenType.Parentheses_Open) || Is(TokenType.SquareBracket_Open) || Is(TokenType.CurlyBracket_Open)) depth++;
                else if (Is(TokenType.Parentheses_Close) || Is(TokenType.SquareBracket_Close) || Is(TokenType.CurlyBracket_Close)) depth--;
                Consume();
                first = false;
            }
            return false;
        });

        /// <summary>A token that a pace's count can hold outside brackets.</summary>
        bool IsPaceCountToken() => Kind.IsIdentifier() || Kind is TokenType.Number or TokenType.String or TokenType.True or TokenType.False
            or TokenType.Null or TokenType.This or TokenType.Root or TokenType.Dot or TokenType.Exclamation
            or TokenType.Hat or TokenType.Multiply or TokenType.Divide or TokenType.Modulo or TokenType.Add
            or TokenType.Subtract or TokenType.And or TokenType.Or or TokenType.NotEqual or TokenType.EqualEqual
            or TokenType.LessThan or TokenType.GreaterThan or TokenType.LessThanOrEqual or TokenType.GreaterThanOrEqual
            or TokenType.QuestionMark or TokenType.Colon or TokenType.NullCoalesce
            or TokenType.Parentheses_Open or TokenType.SquareBracket_Open;

        /// <summary>'per' or 'every' where a pace's count ends.</summary>
        bool IsPaceWord() => (IsWord("per") || IsWord("every")) &&
            !Is(TokenType.Semicolon, 1) && !Is(TokenType.Equal, 1) && !Is(TokenType.Dot, 1);

        /// <summary>'per tick' or 'every' and a number, with the count left out.</summary>
        bool IsPaceWithoutCount() => (IsWord("per") && IsWord("tick", 1)) || (IsWord("every") && Is(TokenType.Number, 1));

        /// <summary>A pace: <c>4 per tick</c> or <c>1 every 0.5</c>, the count any value.</summary>
        LoopPace ParsePace()
        {
            StartNode();
            IParseExpression count;
            if (IsPaceWithoutCount())
            {
                count = MissingElement();
                AddError(IParserError.New(CurrentOrLast.Range, "Write how many go between waits first: 4 per tick, 1 every 0.5"));
            }
            else count = GetContainExpression();
            Token per = null, tick = null, every = null;
            IParseExpression seconds = null;
            if (IsWord("per"))
            {
                per = Consume();
                if (IsWord("tick")) tick = Consume();
                else AddError(IParserError.New(CurrentOrLast.Range, "Write 'per tick', or 'every' and the seconds: 4 per tick, 1 every 0.5"));
            }
            else if (IsWord("every"))
            {
                every = Consume();
                seconds = GetContainExpression();
            }
            else AddError(IParserError.New(CurrentOrLast.Range, "Write 'per tick', or 'every' and the seconds: 4 per tick, 1 every 0.5"));
            return EndNode(new LoopPace(count, per, tick, every, seconds));
        }

        Delete ParseDelete()
        {
            StartNode();
            var delete = ParseExpected(TokenType.Delete);

            // Get the expression
            var expression = GetContainExpression();

            ParseExpected(TokenType.Semicolon);
            return EndNode(new Delete(delete, expression));
        }

        IParseType ParseType()
        {
            StartNode();

            if (ParseOptional(TokenType.Void, out var @void))
                return EndNode(new ParseType(@void));

            var const_ = ParseOptional(TokenType.Const);

            // If we parse a parentheses, we can assume this is a lambda type.
            if (!ParseOptional(TokenType.Parentheses_Open))
            {
                // No parentheses found.
                // This is either a normal type or a lambda with a single parameter.

                // Get the type name.
                var identifier = ParseExpected(TokenType.Identifier, TokenType.Define);

                // A type in a namespace: Library.Set<Number>, Shapes.Round.Circle (Namespaces.cs). The parts before
                // the last are the namespace's.
                var qualifier = new List<Token>();
                while (identifier is not null && identifier.TokenType != TokenType.Define && Is(TokenType.Dot) && Is(TokenType.Identifier, 1))
                {
                    qualifier.Add(identifier);
                    Consume();
                    identifier = Consume();
                }

                var typeArgs = new List<IParseType>();

                // Get the type arguments.
                if (ParseOptional(TokenType.LessThan))
                {
                    do typeArgs.Add(ParseType());
                    while (ParseOptional(TokenType.Comma));

                    ParseExpected(TokenType.GreaterThan);
                }

                // A type whose values may be null: Player?
                var nullable = ParseOptional(TokenType.QuestionMark);

                // Get the array indices
                int arrayCount = ParseTypeArray();

                IParseType result = EndNodeWithoutPopping(new ParseType(identifier, typeArgs, arrayCount) { Nullable = nullable, Qualifier = qualifier });

                // Get pipe
                while (ParseOptional(TokenType.Pipe))
                {
                    IParseType right = ParseType();
                    result = EndNodeWithoutPopping(new PipeTypeContext(result, right));
                }

                // If we parse an arrow, this is a lambda type with a single parameter.
                if (!ParseToken(TokenType.Arrow, const_, out Token arrow))
                {
                    PopNodeStack();
                    return result;
                }
                // Lambda type
                else
                {
                    // Parse the lambda's return type.
                    var returnType = ParseType();
                    return EndNode(new LambdaType(result, const_, returnType, arrow));
                }
            }
            else // A lambda with parenthesized parameters, a tuple, or a type in parentheses.
            {
                // Get the types. A tuple's can have names: (Number health, Vector at) (Tuples.cs).
                var elements = ParseDelimitedList(TokenType.Parentheses_Close, () => Kind.IsStartOfType(), ParseTupleTypeElement);

                // End the type list parentheses.
                var right = ParseExpected(TokenType.Parentheses_Close);

                // A method type: an arrow, which 'const' and '()' need.
                if (elements.Count == 0 || const_ || Is(TokenType.Arrow))
                {
                    var arrow = ParseExpected(TokenType.Arrow);

                    // A method type's parameters have no names.
                    foreach (var element in elements)
                        if (element.Name)
                            AddError(IParserError.New(element.Name.Range, "A method type's parameters have no names"));

                    // Get the return type.
                    var returnType = ParseType();

                    // Done.
                    return EndNode(new LambdaType(elements.Select(element => element.Type).ToList(), const_, returnType, arrow));
                }
                // One type in parentheses.
                else if (elements.Count == 1 && !elements[0].Name)
                {
                    IParseType child = elements[0].Type;

                    // Get the array indices
                    int arrayCount = ParseTypeArray();

                    // Done.
                    return EndNode(new GroupType(child, arrayCount));
                }
                // A tuple: two or more types.
                else
                {
                    if (elements.Count == 1)
                        AddError(IParserError.New(elements[0].Range, "A tuple has two values or more"));

                    // Get the array indices
                    int arrayCount = ParseTypeArray();

                    // Done.
                    return EndNode(new TupleTypeContext(elements, right, arrayCount));
                }
            }
        }

        /// <summary>A type in parentheses, with the name a tuple can give it: 'Number' or 'Number health' (Tuples.cs).</summary>
        TupleTypeElement ParseTupleTypeElement()
        {
            StartNode();
            var type = ParseType();
            ParseOptional(TokenType.Identifier, out Token name);
            return EndNode(new TupleTypeElement(type, name));
        }

        int ParseTypeArray()
        {
            // Get the array indices
            int arrayCount = 0;
            while (ParseOptional(TokenType.SquareBracket_Open))
            {
                ParseExpected(TokenType.SquareBracket_Close);
                arrayCount++;
            }
            return arrayCount;
        }

        bool IsDeclaration(bool functionDeclaration) => Lookahead(() =>
        {
            ParseMetaComment();
            SkipTags();
            ParseAttributes();
            var typeParse = ParseType();
            // An operator: Vec2 operator +(...).
            if (functionDeclaration && typeParse.LookaheadValid && IsOperatorName())
                return true;
            return typeParse.LookaheadValid && (ParseExpected(TokenType.Identifier) && (
                // This is a declaration if the following token is:
                Is(TokenType.Semicolon) ||   // End declaration statement.
                Is(TokenType.Equal) ||       // Initial value.
                Is(TokenType.Exclamation) || // Extended collection marker.
                Is(TokenType.Number) ||      // Assigned workshop ID.
                Is(TokenType.Colon) ||       // Macro variable value.
                Is(TokenType.CurlyBracket_Open) || // Target vanilla value
                (functionDeclaration && (Is(TokenType.Parentheses_Open) || Is(TokenType.LessThan))) || // Function parameter start.
                IsFinished                   // EOF was reached.
            ));
        });

        /// <summary>A constructor: 'constructor', maybe after a '#' comment (its documentation) and modifiers.</summary>
        bool IsConstructor() => Lookahead(() =>
        {
            while (Is(TokenType.ActionComment)) Consume();
            ParseAttributes();
            return Is(TokenType.Constructor);
        });

        /// <summary>A destructor (Destructors.cs): the word 'destructor' and '(', maybe after a '#' comment and modifiers
        /// (an error). "void destructor()" and "Number destructor;" are declarations, which are checked first.</summary>
        bool IsDestructor() => Lookahead(() =>
        {
            while (Is(TokenType.ActionComment)) Consume();
            ParseAttributes();
            return IsWord("destructor") && Is(TokenType.Parentheses_Open, 1);
        });

        /// <summary>Determines if the current context is a type cast.</summary>
        bool IsTypeCast()
        {
            if (!Is(TokenType.LessThan))
                return false;

            return Lookahead(() =>
            {
                // Consume the less-than token.
                Consume();

                // Parse the type.
                return Is(TokenType.GreaterThan) || (ParseType().LookaheadValid && Is(TokenType.GreaterThan));
            });
        }

        /// <summary>Determines if the current context is a formatted string.</summary>
        bool IsFormattedString() => Is(TokenType.LessThan) && (Is(TokenType.String, 1) || (Is(TokenType.At, 1) && Is(TokenType.String, 2)));

        /// <summary>Determines if this is a lambda operator.</summary>
        bool IsLambda() =>
            // Lambda operator without parameters. An error will be thrown later when the lambda is parsed.
            (Is(TokenType.Arrow) && Token != _guardArrow)
            // Search for arrow.
            || Lookahead(() =>
            {
                // Lambda with parenthesized parameters.
                if (ParseOptional(TokenType.Parentheses_Open))
                {
                    // Zero parameters if the next token is a closing parentheses.
                    if (ParseOptional(TokenType.Parentheses_Close))
                        // This is a lambda if the following token is an arrow.
                        return IsLambdaArrow();

                    // Parse the parameters.
                    do
                    {
                        ParseType();
                        ParseOptional(TokenType.Identifier);
                    }
                    // Keep parsing while a comma is matched.
                    while (ParseOptional(TokenType.Comma));

                    // Close the lambda parameter group.
                    ParseExpected(TokenType.Parentheses_Close);
                    // This is a lambda if the following token is an arrow.
                    return IsLambdaArrow();
                }
                // Lambda with a single parameter.
                else
                {
                    // A lambda without an opening parentheses has a single parameter.
                    ParseExpected(TokenType.Identifier);
                    // This is a lambda if the following token is an arrow.
                    return IsLambdaArrow();
                }
            });

        /// <summary>An arrow is next, and not the one that ends a switch arm's 'when' guard.</summary>
        bool IsLambdaArrow() => Token != _guardArrow && ParseExpected(TokenType.Arrow);

        bool IsHook() => Lookahead(() =>
        {
            bool parsedAny = false;
            do parsedAny = ParseExpected(TokenType.Identifier) || parsedAny;
            while (ParseOptional(TokenType.Dot));
            return parsedAny && Is(TokenType.Equal);
        });

        bool IsStartOfParameter() => Is(TokenType.Ref) || Is(TokenType.In) || Is(TokenType.This) || Is(TokenType.At) || Kind.IsStartOfType();

        bool IsStartOfExpression() => Kind.IsStartOfExpression() || Kind.IsBinaryOperator();

        bool IsGenerics() => Lookahead(() =>
        {
            if (Kind != TokenType.LessThan) return false;

            // Brackets must be balanced to be considered type arguments.
            // See #384
            var bracketBalance = new Stack<BracketBalance>();
            while (Kind.IsPartOfTypeArgs())
            {
                (BracketBalance type, bool open)? balanceResult = Kind switch
                {
                    TokenType.LessThan => (BracketBalance.TypeArgs, true),
                    TokenType.GreaterThan => (BracketBalance.TypeArgs, false),
                    TokenType.Parentheses_Open => (BracketBalance.Parentheses, true),
                    TokenType.Parentheses_Close => (BracketBalance.Parentheses, false),
                    _ => null
                };
                if (balanceResult is not null)
                {
                    var (type, open) = balanceResult.Value;
                    if (open)
                    {
                        bracketBalance.Push(type);
                    }
                    // closing
                    // On a wrong closing like `(x < y) > z` the `)` will make this return false.
                    else if (bracketBalance.Peek() != type)
                    {
                        return false;
                    }
                    else
                    {
                        bracketBalance.Pop();
                        if (bracketBalance.Count == 0)
                            return true;
                    }
                }
                Consume();
            }

            return false;
        });

        enum BracketBalance
        {
            Parentheses,
            TypeArgs,
        }

        LambdaExpression ParseLambda()
        {
            StartNode();

            // Get the parameters.
            List<LambdaParameter> parameters;

            // Parenthesized parameters.
            if (ParseOptional(TokenType.Parentheses_Open))
            {
                parameters = ParseDelimitedList(TokenType.Parentheses_Close, () => Kind.IsStartOfType(), ParseLambdaParameter);

                // Close the parentheses.
                ParseExpected(TokenType.Parentheses_Close);
            }
            // Single parameter
            else
            {
                parameters = new List<LambdaParameter>();
                if (ParseExpected(TokenType.Identifier, out var name))
                    parameters.Add(new LambdaParameter(null, name));
            }

            // Arrow.
            var arrow = ParseExpected(TokenType.Arrow);

            // Get the statement.
            var statement = ParseStructOrStatement();

            // Done.
            return EndNode(new LambdaExpression(parameters, arrow, statement));
        }

        LambdaParameter ParseLambdaParameter()
        {
            StartNode();
            Token identifier;
            var type = ParseType();

            // If the parsed type is *definitely* a type, parse an expected identifier.
            if (type.DefinitelyType)
                identifier = ParseExpected(TokenType.Identifier);
            // Otherwise, parse an optional identifier.
            else if (!ParseOptional(TokenType.Identifier, out identifier))
            {
                // If no identifier is parsed, set the identifier to the type's identifier.
                identifier = type.GenericToken;
                // The type is actually the identifier, so set the type to null.
                type = null;
            }

            return EndNode(new LambdaParameter(type, identifier));
        }

        List<VariableDeclaration> ParseParameters()
        {
            var parameters = new List<VariableDeclaration>();
            if (IsStartOfParameter())
            {
                do parameters.Add(ParseDeclaration(false, parameter: true));
                while (ParseOptional(TokenType.Comma));
            }
            return parameters;
        }

        /// <summary>Tags before a declaration: <c>@Name</c> or <c>@Name(values)</c>, any number.</summary>
        List<TagSyntax> ParseTags()
        {
            var tags = new List<TagSyntax>();
            while (Is(TokenType.At) && Is(TokenType.Identifier, 1))
            {
                StartNode();
                var at = Consume();
                var name = Consume();
                List<ParameterValue> values = null;
                if (ParseOptional(TokenType.Parentheses_Open))
                {
                    values = ParseParameterValues();
                    ParseExpected(TokenType.Parentheses_Close);
                }
                tags.Add(EndNode(new TagSyntax(at, name, values)));
            }
            return tags;
        }

        /// <summary>Steps over tags in a lookahead. Their values are not parsed (nodes made in a lookahead have no
        /// ranges, which a value such as Location.Top needs): only the parentheses are matched.</summary>
        void SkipTags()
        {
            while (Is(TokenType.At) && Is(TokenType.Identifier, 1))
            {
                Consume();
                Consume();
                if (!Is(TokenType.Parentheses_Open))
                    continue;
                int depth = 0;
                do
                {
                    if (Is(TokenType.Parentheses_Open))
                        depth++;
                    else if (Is(TokenType.Parentheses_Close))
                        depth--;
                    Consume();
                }
                while (depth > 0 && !IsFinished);
            }
        }

        IDeclaration ParseVariableOrFunctionDeclaration()
        {
            StartNode();
            var metaComment = ParseMetaComment();
            var tags = ParseTags();
            var attributes = ParseAttributes();
            var type = ParseType();

            // An operator: Vec2 operator +(Vec2 left, Vec2 right): value;
            if (IsOperatorName())
                return ParseOperator(metaComment, tags, attributes, type);

            // Get the identifier.
            var identifier = ParseExpected(TokenType.Identifier);

            // Get the type args.
            var typeArgs = ParseOptionalTypeArguments(out bool hasGenerics);

            // Function
            if (hasGenerics || Is(TokenType.Parentheses_Open))
            {
                foreach (var tag in tags)
                    AddError(IParserError.New(tag.Name?.Range ?? tag.At.Range, $"Tags go on variables: @{tag.Name?.Text} can't be on a method"));
                ParseExpected(TokenType.Parentheses_Open);

                // Get the parameters.
                var parameters = ParseParameters();

                // End the parameter list.
                var closeParen = ParseExpected(TokenType.Parentheses_Close);

                // Its type parameters' constraints: where T : Damageable.
                var constraints = ParseWhereClauses();

                // Macro
                if (ParseOptional(TokenType.Colon, out var colon))
                {
                    // Get the macro's value.
                    var value = GetContainExpression();
                    var endToken = CurrentOrLast;
                    ParseSemicolon();
                    return EndNode(new FunctionContext(attributes, type, identifier, typeArgs, parameters, colon, value, endToken, metaComment) { Constraints = constraints, ParametersClose = closeParen });
                }
                // Normal function
                else
                {
                    // Get optional subroutine attributes.
                    Token globalvar = null, playervar = null;
                    FunctionSubroutineSyntax subroutine = null;

                    // This will parse either the globalvar or playervar tokens.
                    if (ParseOptional(TokenType.GlobalVar, out globalvar) || ParseOptional(TokenType.PlayerVar, out playervar))
                    {
                        // Get the subroutine name.
                        subroutine = ParseSubroutineName(true);
                    }
                    // Get the optional subroutine name.
                    else subroutine = ParseSubroutineName(false);

                    // No body: an abstract method (ClassModifiers.cs says when one can be).
                    if (ParseOptional(TokenType.Semicolon, out var semicolon))
                        return EndNode(new FunctionContext(attributes, type, identifier, typeArgs, parameters, null, globalvar, playervar, subroutine, metaComment) { Semicolon = semicolon, Constraints = constraints, ParametersClose = closeParen });

                    // Get the function's block.
                    Block block = ParseBlock();
                    return EndNode(new FunctionContext(attributes, type, identifier, typeArgs, parameters, block, globalvar, playervar, subroutine, metaComment) { Constraints = constraints, ParametersClose = closeParen });
                }
            }
            // Property: Type Name { get: value; set { ... } }
            else if (IsPropertyBody())
            {
                var property = ParseProperty(attributes, type, identifier);
                // A macro of the get's value. Without a get (an error), a missing value keeps it one.
                var getColon = property.GetColon ?? property.OpenBrace;
                var getValue = property.GetValue ?? new MissingElement(property.OpenBrace.Range);
                return EndNode(new VariableDeclaration(attributes, type, identifier, getValue, null, null, getColon, getColon, property.GetEnd ?? property.CloseBrace ?? CurrentOrLast, metaComment, null)
                {
                    Property = property,
                    Tags = tags
                });
            }
            // Variable
            else
            {
                var (InitialValue, Ext, Id, Macro, StartToken, EndToken, Target) = ParseVariableElements();
                return EndNode(new VariableDeclaration(attributes, type, identifier, InitialValue, Ext, Id, Macro, StartToken, EndToken, metaComment, Target) { Tags = tags });
            }
        }

        /// <summary>
        /// After a declaration's type: the word 'operator', an operator and '(' (OperatorOverloads.cs). 'operator' is a
        /// word with this meaning only there, so a variable or method named operator still is one. The compiler says
        /// which operators can be given: any is read here, so that it can. (Tokens are looked at in order: the lexer
        /// reads one only after the one before it.)
        /// </summary>
        bool IsOperatorName() => IsWord("operator") && Lexer.ScanTokenAt(Token + 1)?.TokenType is
            TokenType.Add or TokenType.Subtract or TokenType.Multiply or TokenType.Divide or TokenType.Modulo or TokenType.Hat or
            TokenType.EqualEqual or TokenType.NotEqual or TokenType.LessThan or TokenType.LessThanOrEqual or TokenType.GreaterThan or
            TokenType.GreaterThanOrEqual or TokenType.Exclamation or TokenType.And or TokenType.Or or TokenType.PlusPlus or
            TokenType.MinusMinus or TokenType.Squiggle or TokenType.Pipe or TokenType.NullCoalesce
            && Is(TokenType.Parentheses_Open, 2);

        /// <summary>
        /// An operator, after its type: <c>operator +(Vec2 left, Vec2 right): value;</c>, or with a block as a method's
        /// body. It is a method whose name is the operator (the '+'), with no type arguments and no subroutine.
        /// </summary>
        FunctionContext ParseOperator(MetaComment metaComment, List<TagSyntax> tags, AttributeTokens attributes, IParseType type)
        {
            var operatorWord = Consume();
            var symbol = Consume();
            foreach (var tag in tags)
                AddError(IParserError.New(tag.Name?.Range ?? tag.At.Range, $"Tags go on variables: @{tag.Name?.Text} can't be on an operator"));

            ParseExpected(TokenType.Parentheses_Open);
            var parameters = ParseParameters();
            ParseExpected(TokenType.Parentheses_Close);
            var typeArgs = new List<TypeArgContext>();

            // Its value: Vec2 operator -(Vec2 value): {X: -value.X, Y: -value.Y};
            if (ParseOptional(TokenType.Colon, out var colon))
            {
                var value = GetContainExpression();
                var endToken = CurrentOrLast;
                ParseSemicolon();
                return EndNode(new FunctionContext(attributes, type, symbol, typeArgs, parameters, colon, value, endToken, metaComment) { OperatorWord = operatorWord });
            }
            // No body (the compiler says it needs one).
            if (ParseOptional(TokenType.Semicolon, out var semicolon))
                return EndNode(new FunctionContext(attributes, type, symbol, typeArgs, parameters, null, null, null, null, metaComment) { Semicolon = semicolon, OperatorWord = operatorWord });

            var block = ParseBlock();
            return EndNode(new FunctionContext(attributes, type, symbol, typeArgs, parameters, block, null, null, null, metaComment) { OperatorWord = operatorWord });
        }

        /// <summary>After a declaration's name: '{' and then 'get' or 'set' (who can use the set may come before it). A
        /// '{' with a string after it is a variable's target workshop variables instead.</summary>
        bool IsPropertyBody() => Is(TokenType.CurlyBracket_Open) && (IsWord("get", 1) || IsWord("set", 1)
            || ((Is(TokenType.Public, 1) || Is(TokenType.Protected, 1) || Is(TokenType.Private, 1)) && IsWord("set", 2)));

        /// <summary>
        /// Parses a property's body: <c>{ get: value; [public|protected|private] set [globalvar|playervar] ["Subroutine"] { ... } }</c>,
        /// in either order. The set becomes a method, <c>void Name(Type value) { ... }</c>, whose access is the set's
        /// own or else the property's, and which is static when the property is.
        /// </summary>
        PropertySyntax ParseProperty(AttributeTokens attributes, IParseType type, Token identifier)
        {
            var property = new PropertySyntax() { OpenBrace = ParseExpected(TokenType.CurlyBracket_Open) };
            while (!Is(TokenType.CurlyBracket_Close) && !IsFinished)
            {
                if (IsWord("get"))
                {
                    var get = Consume();
                    var colon = ParseExpected(TokenType.Colon);
                    var value = colon ? GetContainExpression() : null;
                    var end = CurrentOrLast;
                    ParseSemicolon();
                    if (property.Get)
                        AddError(IParserError.New(get.Range, "A property has one get"));
                    else
                    {
                        property.Get = get;
                        property.GetColon = colon;
                        property.GetValue = value;
                        property.GetEnd = end;
                    }
                }
                else if (IsWord("set") || ((Is(TokenType.Public) || Is(TokenType.Protected) || Is(TokenType.Private)) && IsWord("set", 1)))
                {
                    var setAttributes = ParseAttributes();
                    var set = Consume();

                    // An optional subroutine, as a method's.
                    Token globalvar = null, playervar = null;
                    FunctionSubroutineSyntax subroutine;
                    if (ParseOptional(TokenType.GlobalVar, out globalvar) || ParseOptional(TokenType.PlayerVar, out playervar))
                        subroutine = ParseSubroutineName(true);
                    else
                        subroutine = ParseSubroutineName(false);

                    var block = ParseBlock();
                    if (property.Set)
                    {
                        AddError(IParserError.New(set.Range, "A property has one set"));
                        continue;
                    }
                    property.Set = set;
                    property.SetAttributes = setAttributes;
                    property.SetBlock = block;

                    // The set as a method, void Name(Type value) { ... }: the property's name, so messages about it
                    // name the property, and 'value' where the word 'set' is.
                    var setterAttributes = new AttributeTokens();
                    var access = setAttributes.Public ?? setAttributes.Protected ?? setAttributes.Private
                        ?? attributes.Public ?? attributes.Protected ?? attributes.Private;
                    if (access)
                    {
                        if (access.TokenType == TokenType.Public) setterAttributes.Public = access;
                        else if (access.TokenType == TokenType.Protected) setterAttributes.Protected = access;
                        else setterAttributes.Private = access;
                        setterAttributes.AllAttributes.Add(access);
                    }
                    if (attributes.Static)
                    {
                        setterAttributes.Static = attributes.Static;
                        setterAttributes.AllAttributes.Add(attributes.Static);
                    }
                    var valueParameter = new VariableDeclaration(new AttributeTokens(), type, new Token("value", set.Range, TokenType.Identifier),
                        null, null, null, null, null, null, null, null) { Range = set.Range };
                    property.Setter = new FunctionContext(setterAttributes, new ParseType(new Token("void", set.Range, TokenType.Void)) { Range = set.Range },
                        identifier, new List<TypeArgContext>(), new List<VariableDeclaration>() { valueParameter }, block, globalvar, playervar, subroutine, null)
                    {
                        Range = new DocRange(set.Range.Start, block?.Range?.End ?? set.Range.End)
                    };
                }
                else
                {
                    AddError(IParserError.New(CurrentOrLast.Range, "A property holds 'get: value;' and 'set { ... }'"));
                    var before = Token;
                    Unexpected(true);
                    if (Token == before) break;
                }
            }
            property.CloseBrace = ParseExpected(TokenType.CurlyBracket_Close);
            if (!property.Get)
                AddError(IParserError.New(identifier?.Range ?? property.OpenBrace.Range, "A property needs a get: the value it gives, such as 'get: health;'"));
            return property;
        }

        TargetWorkshopVariable? ParseOptionalTargetWorkshopVariable() => CaptureRange<TargetWorkshopVariable?>(r =>
        {
            // globalvar and playervar variables can target vanilla workshop variables.
            // Examples:
            //    globalvar Number myVar!"a";
            //    globalvar Number myVar!{"a"};
            //    globalvar Number myVar!{"a", "b"};
            //    globalvar Number myVar!"a"[0];
            //    globalvar Number myVar!{"a"[0]};
            //    globalvar Number myVar!{"a"[0], "b"[0]};

            // Parses a chain of [..] or [expr] following the target variable string.
            List<SpreadOrExpression> ParseVanillaTargetIndexer()
            {
                var indexer = new List<SpreadOrExpression>();

                while (ParseOptional(TokenType.SquareBracket_Open))
                {
                    // [..]
                    if (ParseOptional(TokenType.Spread, out var spread))
                    {
                        indexer.Add(new(spread, null));
                    }
                    // [expr]
                    else
                    {
                        indexer.Add(new(spread, GetContainExpression()));
                    }

                    ParseExpected(TokenType.SquareBracket_Close);
                }

                return indexer;
            }

            var targets = new List<StackTarget>();

            if (ParseOptional(TokenType.CurlyBracket_Open))
            {
                // Parse targets while there are strings.
                do
                {
                    if (ParseExpected(TokenType.String, out var target))
                    {
                        targets.Add(new(target, ParseVanillaTargetIndexer()));
                    }
                }
                while (ParseOptional(TokenType.Comma));
                ParseExpected(TokenType.CurlyBracket_Close);
            }
            else return null;
            return new TargetWorkshopVariable(r.GetRange(), targets);
        });

        FunctionSubroutineSyntax ParseSubroutineName(bool required)
        {
            Token name = required ? ParseExpected(TokenType.String) : ParseOptional(TokenType.String);
            Token target = null;

            if (name && ParseOptional(TokenType.Colon))
            {
                target = ParseExpected(TokenType.String);
            }

            return new(name, target);
        }

        /// <summary>A variable, or with <paramref name="parameter"/> a parameter, which may start with 'this' (ExtensionMethods.cs).</summary>
        VariableDeclaration ParseDeclaration(bool parseSemicolon, bool parameter = false)
        {
            StartNode();
            var metaComment = ParseMetaComment();
            var tags = ParseTags();
            var attributes = ParseAttributes(parameter);
            var type = ParseType();
            var identifier = ParseExpected(TokenType.Identifier);

            var (InitialValue, Ext, Id, Macro, StartToken, EndToken, Target) = ParseVariableElements(parseSemicolon);
            return EndNode(new VariableDeclaration(attributes, type, identifier, InitialValue, Ext, Id, Macro, StartToken, EndToken, metaComment, Target) { Tags = tags });
        }

        (IParseExpression InitialValue, Token Ext, Token Id, Token Macro, Token StartToken, Token EndToken, TargetWorkshopVariable? Target) ParseVariableElements(bool parseSemicolon = true)
        {
            // Parse an optional variable ID or extended collection marker.
            Token id = null, ext = null, macro = null;
            TargetWorkshopVariable? target = null;
            if (!ParseOptional(TokenType.Number, out id))
                if (!ParseOptional(TokenType.Exclamation, out ext))
                    target = ParseOptionalTargetWorkshopVariable();

            // Initial value
            IParseExpression initialValue = null;
            if (ParseOptional(TokenType.Equal, out var equals) || ParseOptional(TokenType.Colon, out macro))
                // Get the value.
                initialValue = GetContainExpression();

            Token endToken = CurrentOrLast;
            ParseSemicolon(parseSemicolon);

            return (
                InitialValue: initialValue,
                Ext: ext,
                Id: id,
                Macro: macro,
                StartToken: equals ?? macro,
                EndToken: endToken,
                Target: target);
        }

        ConstructorContext ParseConstructor()
        {
            var doc = ParseMetaComment();
            var attributes = ParseAttributes();
            var constructor = ParseExpected(TokenType.Constructor);
            ParseExpected(TokenType.Parentheses_Open);

            // Get the parameters.
            var parameters = ParseParameters();

            // End the parentheses.
            ParseExpected(TokenType.Parentheses_Close);

            Token subroutineName = ParseOptional(TokenType.String);

            // Get the constructor's block.
            Block block = ParseBlock();

            return new ConstructorContext(attributes, constructor, parameters, subroutineName, block) { Doc = doc };
        }

        /// <summary>Parses a destructor like a constructor: <c>destructor() ["Subroutine name"] { ... }</c>.</summary>
        DestructorContext ParseDestructor()
        {
            var doc = ParseMetaComment();
            var attributes = ParseAttributes();
            var destructor = Consume();
            ParseExpected(TokenType.Parentheses_Open);
            var parameters = ParseParameters();
            ParseExpected(TokenType.Parentheses_Close);
            Token subroutineName = ParseOptional(TokenType.String);
            Block block = ParseBlock();
            return new DestructorContext(attributes, destructor, parameters, subroutineName, block) { Doc = doc };
        }

        NewExpression ParseNew()
        {
            StartNode();
            ParseExpected(TokenType.New);

            // Parse the class identifier.
            var type = ParseType();

            // Start the parentheses.
            ParseExpected(TokenType.Parentheses_Open);

            // Parse the parameters.
            List<ParameterValue> parameterValues = ParseParameterValues();

            // End the parentheses.
            ParseExpected(TokenType.Parentheses_Close);

            return EndNode(new NewExpression(type, parameterValues));
        }

        CreateArray ParseCreateArray()
        {
            StartNode();
            // Start the array creation.
            Token left = ParseExpected(TokenType.SquareBracket_Open);

            // Create the list that stores the parsed values.
            List<IParseExpression> values = new List<IParseExpression>();

            // If the next token is not a ], get the array values.
            if (!Is(TokenType.SquareBracket_Close))
                do values.Add(GetContainExpression());
                while (ParseOptional(TokenType.Comma));

            // End the array creation.
            Token right = ParseExpected(TokenType.SquareBracket_Close);

            return EndNode(new CreateArray(values, left, right));
        }

        /// <summary>An expression in parentheses, or a tuple value: (5, v), (health: 5, at: v) (Tuples.cs).</summary>
        IParseExpression ParseGroup()
        {
            StartNode();
            // Start the parentheses.
            var left = ParseExpected(TokenType.Parentheses_Open);

            // A tuple's values can have names: 'health: 5'.
            StartNode();
            var firstName = ParseTupleValueName();

            // Get the expression.
            var expression = GetContainExpression();

            // A tuple value: a comma after the first value, or a name before it.
            if (firstName is not null || Is(TokenType.Comma))
            {
                var values = new List<TupleValueSyntax> { EndNode(new TupleValueSyntax(firstName, expression)) };
                while (ParseOptional(TokenType.Comma))
                {
                    StartNode();
                    var name = ParseTupleValueName();
                    values.Add(EndNode(new TupleValueSyntax(name, GetContainExpression())));
                }

                if (values.Count == 1)
                    AddError(IParserError.New(values[0].Range, "A tuple has two values or more"));

                var tupleRight = ParseExpected(TokenType.Parentheses_Close);
                return EndNode(new TupleExpression(values, left, tupleRight));
            }
            PopNodeStack();

            // End the parentheses.
            var right = ParseExpected(TokenType.Parentheses_Close);

            return EndNode(new ExpressionGroup(expression, left, right));
        }

        /// <summary>The name of a tuple's value, 'health' in 'health: 5', or null when it has none.</summary>
        Token ParseTupleValueName()
        {
            if (!Is(TokenType.Identifier) || !Is(TokenType.Colon, 1))
                return null;
            var name = Consume();
            Consume();
            return name;
        }

        void ParseTypeCast()
        {
            DocPos startPosition = Current.Range.Start;

            // Parse the opening angled bracket.
            ParseExpected(TokenType.LessThan);

            // Parse the type.
            var type = ParseType();

            // Parse the closing angled bracket.
            ParseExpected(TokenType.GreaterThan);

            PushOperator(new TypeCastStackOperator(this, type, startPosition));
        }

        StringExpression ParseFormattedString()
        {
            StartNode();
            ParseExpected(TokenType.LessThan);

            // Get the optional localized token.
            var localized = ParseOptional(TokenType.At);

            // Get the string token.
            var str = ParseExpected(TokenType.String);

            // Get the formats.
            var formats = new List<IParseExpression>();
            while (ParseOptional(TokenType.Comma))
                formats.Add(GetContainExpression(true));

            ParseExpected(TokenType.GreaterThan);
            return EndNode(new StringExpression(localized, str, formats));
        }

        List<IParseType> ParseGenerics()
        {
            var generics = new List<IParseType>();

            if (ParseOptional(TokenType.LessThan))
            {
                generics = ParseDelimitedList(TokenType.GreaterThan, () => Lookahead(() => ParseType().LookaheadValid), ParseType);
                ParseExpected(TokenType.GreaterThan);
            }

            return generics;
        }

        /// <summary>'where', a name and ':': a constraint on a type parameter (GenericConstraints.cs). 'where' is a word
        /// with this meaning only there, after a type's name and what it extends or a method's parameters, so a variable
        /// named where is still one. (Tokens are looked at in order: the lexer reads one only after the one before it.)</summary>
        bool IsWhereClause() => IsWord("where") && Is(TokenType.Identifier, 1) && Is(TokenType.Colon, 2);

        /// <summary>Parses <c>where T : Damageable, Healable</c>, as many as are written.</summary>
        List<WhereClause> ParseWhereClauses()
        {
            var clauses = new List<WhereClause>();
            while (IsWhereClause())
            {
                var where = Consume();
                var typeParameter = Consume();
                var colon = Consume();
                var types = new List<IParseType>();
                do types.Add(ParseType());
                while (ParseOptional(TokenType.Comma));
                clauses.Add(new WhereClause(where, typeParameter, colon, types));
            }
            return clauses;
        }

        List<TypeArgContext> ParseOptionalTypeArguments(out bool anyGenerics)
        {
            var generics = new List<TypeArgContext>();
            if (ParseOptional(TokenType.LessThan))
            {
                generics = ParseDelimitedList(
                    TokenType.GreaterThan,
                    () => Kind.IsIdentifier(),
                    () =>
                    {
                        Token single = ParseOptional(TokenType.Single);
                        Token identifier = ParseExpected(TokenType.Identifier);
                        return new TypeArgContext(identifier, single);
                    }
                );
                ParseExpected(TokenType.GreaterThan);
                anyGenerics = true;
            }
            else anyGenerics = false;
            return generics;
        }

        AsyncContext ParseAsyncExpression()
        {
            StartNode();
            var asyncToken = ParseExpected(TokenType.Async);
            var ignoreIfRunning = ParseOptional(TokenType.Exclamation);
            var expression = GetContainExpression();
            return EndNode(new AsyncContext(asyncToken, ignoreIfRunning, expression));
        }

        StructDeclarationContext ParseStructDeclaration()
        {
            // Get the incremental data
            StartTokenCapture();
            if (GetIncrementalNode(out StructDeclarationContext rule)) return EndTokenCapture(rule);

            // Inline single struct
            var single = ParseOptional(TokenType.Single);

            // Start the struct declaration.
            ParseExpected(TokenType.CurlyBracket_Open);

            // Parse the struct values.
            // Both of these are accepted:
            // {XYZ: Vector.Up, W: 0}
            // {Vector XYZ: Vector.Up, Number W: 0}
            var values = ParseDelimitedList(TokenType.CurlyBracket_Close, () => Lookahead(() => Kind == TokenType.Spread || ParseType().LookaheadValid), () =>
            {
                StartNode();
                var spread = ParseOptional(TokenType.Spread);
                if (spread)
                {
                    var spreadValue = GetContainExpression();
                    return EndNode(new StructDeclarationVariableContext(spread, spreadValue));
                }

                var typeOrIdentifier = ParseType(); // Parse the variable type.
                var identifier = ParseOptional(TokenType.Identifier); // Parse the identifier.
                ParseExpected(TokenType.Colon); // Parse the struct value seperator.
                var value = GetContainExpression(); // Parse the value.

                if (!identifier && typeOrIdentifier is ITypeContextHandler typeContextHandler)
                {
                    identifier = typeContextHandler.Identifier;
                    typeOrIdentifier = null;
                }

                return EndNode(new StructDeclarationVariableContext(typeOrIdentifier, identifier, value));
            });

            // End the struct declaration.
            var closingBracket = ParseExpected(TokenType.CurlyBracket_Close);

            return EndTokenCapture(new StructDeclarationContext(values, closingBracket, single));
        }

        bool IsStructDeclaration() => Lookahead(() =>
        {
            // 'single' token followed by opening curly bracket (to ensure this isn't a variable named 'single'.)
            if (ParseOptional(TokenType.Single) && ParseOptional(TokenType.CurlyBracket_Open))
                return true;

            // Start of struct '{'
            if (!ParseExpected(TokenType.CurlyBracket_Open))
                return false;

            if (ParseOptional(TokenType.Spread))
                return true;

            var typeOrIdentifier = ParseType();
            var identifier = ParseOptional(TokenType.Identifier);
            var colon = ParseExpected(TokenType.Colon);

            return ((typeOrIdentifier.LookaheadValid && identifier) || (typeOrIdentifier is ITypeContextHandler && !identifier)) && colon;
        });

        InterpolatedStringExpression ParseInterpolatedString()
        {
            StartNode();

            // Interpolated string with no values.
            if (ParseOptional(TokenType.InterpolatedStringHead, out Token existingHead))
                return EndNode(new InterpolatedStringExpression(existingHead, null));

            // Get the interpolated string tail.
            var tail = ParseExpected(TokenType.InterpolatedStringTail);

            // Determines if the string is single or double quotes.
            bool single = tail && ((tail.Flags & TokenFlags.StringSingleQuotes) == TokenFlags.StringSingleQuotes);

            // Get the interpolated value.
            var interpolatedValue = GetContainExpression();

            var parts = new List<InterpolatedStringPart>();

            // Continue string.
            Lexer.InContext(single ? LexerContextKind.InterpolatedStringSingle : LexerContextKind.InterpolatedStringDouble, () =>
            {
                while (true)
                {
                    // } {
                    if (ParseOptional(TokenType.InterpolatedStringMiddle, out Token middle))
                    {
                        parts.Add(new InterpolatedStringPart(interpolatedValue, middle));
                        interpolatedValue = Lexer.InContext(LexerContextKind.Normal, () => GetContainExpression());
                    }
                    // }"
                    else if (ParseOptional(TokenType.InterpolatedStringHead, out Token head) || ParseOptional(TokenType.String, out head))
                    {
                        parts.Add(new InterpolatedStringPart(interpolatedValue, head));
                        break;
                    }
                    else
                    {
                        AddError(new InterpolationMissingTerminator(tail.Range));
                        break;
                    }
                }
                return Unit.Value;
            });

            return EndNode(new InterpolatedStringExpression(tail, parts));
        }

        ImportJsonSyntax ParseJsonImport()
        {
            StartNode();
            ParseExpected(TokenType.Import);
            ParseExpected(TokenType.Parentheses_Open);
            var file = ParseExpected(TokenType.String);
            ParseExpected(TokenType.Parentheses_Close);

            return EndNode(new ImportJsonSyntax(file));
        }

        /// <summary>Parses the root of a file.</summary>
        public DocumentParseResult Parse()
        {
            var context = new RootContext();
            while (!IsFinished) ParseScriptRootElement(context);

            return new(context, Lexer.CurrentController.GetTokenList(), Errors, NodeCaptures, _content) { Directives = _directives };
        }

        /// <summary>The namespace being parsed: the block the parser is in, or the file's <c>namespace X;</c>.</summary>
        NamespaceSyntax _namespace;

        /// <summary>Parses a single import, rule, variable, class, etc., and marks what it adds with the namespace it is
        /// written in.</summary>
        void ParseScriptRootElement(RootContext context)
        {
            var namespaceSyntax = _namespace;
            int items = context.RootItems.Count, hooks = context.Hooks.Count;

            ParseScriptRootElementIn(context);

            if (namespaceSyntax is null)
                return;
            // A namespace block's own elements were marked with it already.
            for (int i = items; i < context.RootItems.Count; i++)
                if (context.RootItems[i].Namespace is null)
                    context.RootItems[i] = context.RootItems[i] with { Namespace = namespaceSyntax };
            for (int i = hooks; i < context.Hooks.Count; i++)
                context.HookNamespaces.TryAdd(context.Hooks[i], namespaceSyntax);
        }

        /// <summary>Parses a single import, rule, variable, class, etc.</summary>
        void ParseScriptRootElementIn(RootContext context)
        {
            // abstract class, sealed class: the words come before 'class' (and 'single'), so they are looked past here.
            if (IsModifiedClass())
            {
                context.RootItems.Add(new(ParseClassOrStruct()));
                return;
            }

            switch (NextNonDecorativeToken())
            {
                // Class
                case TokenType.Class:
                case TokenType.Struct:
                    context.RootItems.Add(new(ParseClassOrStruct()));
                    return;

                // Enum
                case TokenType.Enum:
                    context.RootItems.Add(new(ParseEnum()));
                    return;
            }

            // Workshop variable or subroutine collection
            if (Is(TokenType.WorkshopVariables) || Is(TokenType.WorkshopVariablesEn) ||
                Is(TokenType.WorkshopSubroutines) || Is(TokenType.WorkshopSubroutinesEn))
            {
                context.RootItems.Add(new(ParseVanillaVariableCollection()));
                return;
            }

            // Vanilla settings
            if (Is(TokenType.WorkshopSettings) || Is(TokenType.WorkshopSettingsEn))
            {
                context.RootItems.Add(new(ParseVanillaLobbySettings()));
                return;
            }

            // Workshop rule
            if (IsVanillaRule())
            {
                context.RootItems.Add(new(ParseVanillaRule()));
                return;
            }

            // Return false if the EOF was reached.
            switch (Kind)
            {
                // Rule
                case TokenType.Rule:
                case TokenType.Disabled:
                    context.RootItems.Add(new(ParseRule()));
                    break;

                // Import
                case TokenType.Import:
                    // Imports are for the whole file: one in a namespace block still imports, with an error.
                    if (_namespace is { FileScoped: false })
                        AddError(IParserError.New(CurrentOrLast.Range, "Put imports at the top of the file, outside namespace blocks"));
                    context.RootItems.Add(new(ParseImport()));
                    break;

                case TokenType.Type:
                    context.RootItems.Add(new(ParseTypeAlias()));
                    break;

                case TokenType.GlobalVar:
                    if (Is(TokenType.CurlyBracket_Open, 1))
                    {
                        context.GlobalvarReservations.AddRange(ParseVariableReservation());
                    }
                    else goto default;
                    break;
                case TokenType.PlayerVar:
                    if (Is(TokenType.CurlyBracket_Open, 1))
                    {
                        context.PlayervarReservations.AddRange(ParseVariableReservation());
                    }
                    else goto default;
                    break;

                // Others
                default:
                    // Namespace: namespace Name { ... } or namespace Name;
                    if (IsNamespace())
                        ParseNamespace(context);
                    // Using: using Name;
                    else if (IsUsing())
                        context.Usings.Add(ParseUsing());
                    // Event: event Name(parameters);
                    else if (IsEventDeclaration())
                        context.RootItems.Add(new(ParseEventDeclaration()));
                    // Listener: on Name { ... }
                    else if (IsListener())
                        context.RootItems.Add(new(ParseListener()));
                    // Sequence: playervar sequence Name(parameters) { ... }
                    else if (IsSequence())
                        context.RootItems.Add(new(ParseSequence()));
                    // Work queue: workqueue Name(parameters) 2 per tick { ... }
                    else if (IsWorkQueue())
                        context.RootItems.Add(new(ParseWorkQueue()));
                    // Show: show Name for each player while (condition) { ... }
                    else if (IsShow())
                        context.RootItems.Add(new(ParseShow()));
                    // Test: test "name" for 2 players { ... assert(...); }
                    else if (IsTest())
                        context.RootItems.Add(new(ParseTest()));
                    // Save code: playervar savecode Name { level(1, 50); quests[24]; }
                    else if (IsSaveCode())
                        context.RootItems.Add(new(ParseSaveCode()));
                    // Machine: playervar machine Name { state A { ... } ... }
                    else if (IsMachine())
                        context.RootItems.Add(new(ParseMachine()));
                    // Interface: interface Name { void Method(); ... }
                    else if (IsInterface())
                        context.RootItems.Add(new(ParseInterface()));
                    // Record: record Name(Type Value, ...);
                    else if (IsRecord())
                        context.RootItems.Add(new(ParseRecord()));
                    // Variable declaration
                    else if (IsDeclaration(true))
                        context.RootItems.Add(new(ParseVariableOrFunctionDeclaration()));
                    // Hook
                    else if (IsHook())
                        context.Hooks.Add(ParseHook());
                    // Unknown
                    else
                        Unexpected(true);
                    break;
            }
        }


        List<Token> ParseVariableReservation()
        {
            if (Is(TokenType.GlobalVar))
            {
                ParseExpected(TokenType.GlobalVar);
            }
            else
            {
                ParseExpected(TokenType.PlayerVar);
            }
            ParseExpected(TokenType.CurlyBracket_Open);
            var variables = ParseDelimitedList(TokenType.CurlyBracket_Close, () => true, () => ParseOptional(TokenType.String) ?? ParseOptional(TokenType.Number));
            ParseExpected(TokenType.CurlyBracket_Close);
            return variables;

            //TODO
        }

        /// <summary>Parses a rule.</summary>
        /// <param name="context">If Kind is not TokenType.Rule, this out parameter will be null.</param>
        /// <returns>If Kind is not TokenType.Rule, false will be returned. Otherwise, true is returned.</returns>
        /// <summary>Parses a rule. In a class (<paramref name="inClass"/>), its name is optional: <c>rule every 0.25 { ... }</c>
        /// (ObjectRules.cs). 'for' and 'every' are read anywhere, so the compiler can say where they go.</summary>
        RuleContext ParseRule(bool inClass = false)
        {
            StartTokenCapture();
            if (!inClass && GetIncrementalNode(out RuleContext rule)) return EndTokenCapture(rule);

            // In a class, a '#' comment describes the rule, as one describes a method.
            MetaComment doc = inClass ? ParseMetaComment() : null;
            Token disabled = ParseOptional(TokenType.Disabled);
            Token ruleToken = ParseExpected(TokenType.Rule);

            Token name = null;
            NumberExpression order = null;
            if (!inClass || Is(TokenType.Colon))
            {
                // Colon
                ParseExpected(TokenType.Colon);

                name = ParseExpected(TokenType.String);
                if (IsNumber()) order = ParseNumber();
            }

            // Get the rule options, a template's list, and a class's rule's 'for' and 'every', in any order.
            var settings = new List<RuleSetting>();
            Token forToken = null, forVariable = null, everyToken = null;
            IParseExpression every = null;
            RuleTemplateSyntax template = null;
            while (true)
            {
                // A rule template (RuleTemplates.cs): for hero in [...], for (hero, price) in [...].
                if (forToken is null && template is null && Is(TokenType.For) &&
                    (Is(TokenType.Parentheses_Open, 1) || (Is(TokenType.Identifier, 1) && Is(TokenType.In, 2))))
                {
                    StartNode();
                    var templateFor = Consume();
                    DestructuringPattern pattern = null;
                    Token templateName = null;
                    if (Is(TokenType.Parentheses_Open))
                        pattern = ParseDestructuringPattern(namesOnly: true);
                    else
                        templateName = ParseExpected(TokenType.Identifier);
                    var inToken = ParseExpected(TokenType.In);
                    template = EndNode(new RuleTemplateSyntax(templateFor, templateName, pattern, inToken, GetContainExpression()));
                }
                else if (forToken is null && template is null && Is(TokenType.For))
                {
                    forToken = Consume();
                    forVariable = ParseExpected(TokenType.Identifier);
                }
                else if (everyToken is null && IsWord("every") && !Is(TokenType.Dot, 1))
                {
                    everyToken = Consume();
                    every = GetContainExpression();
                }
                // The 'disabled' token is accepted as an identifier, so do another check
                // to make sure we do not handle a disabled condition as a rule setting.
                else if (!Is(TokenType.Disabled) && ParseOptional(TokenType.Identifier, out Token settingIdentifier))
                {
                    StartNodeAtLast();
                    settings.Add(EndNode(new RuleSetting(settingIdentifier, ParseExpected(TokenType.Dot), ParseExpected(TokenType.Identifier))));
                }
                else break;
            }

            // Get the conditions
            List<IfCondition> conditions = new List<IfCondition>();
            while (TryGetRuleCondition(out var condition)) conditions.Add(condition);

            // Get the block.
            var statement = ParseStatement();

            return EndTokenCapture(new RuleContext(ruleToken, name, disabled, order, settings, conditions, statement)
            {
                ForToken = forToken,
                ForVariable = forVariable,
                EveryToken = everyToken,
                Every = every,
                Doc = doc,
                Template = template
            });
        }

        /// <summary>A rule in a class or a struct: 'rule', maybe after a '#' comment and 'disabled' (ObjectRules.cs).</summary>
        bool IsClassRule()
        {
            int start = MetaCommentLength();
            return Is(TokenType.Rule, start) || (Is(TokenType.Disabled, start) && Is(TokenType.Rule, start + 1));
        }

        // 'event' and 'on' are words, not keywords: they mean something only at the top of a file and before a name,
        // so code that already uses them as names (a variable called 'on', a parameter called 'event') still parses.
        bool IsWord(string word, int lookahead = 0)
        {
            var token = Lexer.ScanTokenAt(Token + lookahead);
            return token is not null && token.TokenType == TokenType.Identifier && token.Text == word;
        }

        int MetaCommentLength()
        {
            int length = 0;
            while (Is(TokenType.ActionComment, length)) length++;
            return length;
        }

        /// <summary>'namespace' followed by a name and then '{', '.' or ';': <c>namespace Shapes { ... }</c>,
        /// <c>namespace Shapes;</c>. ("namespace x;" would otherwise declare a variable of a type named namespace.)</summary>
        bool IsNamespace()
        {
            int start = MetaCommentLength();
            return IsWord("namespace", start) && Is(TokenType.Identifier, start + 1) &&
                (Is(TokenType.CurlyBracket_Open, start + 2) || Is(TokenType.Dot, start + 2) || Is(TokenType.Semicolon, start + 2) || Is(TokenType.EOF, start + 2));
        }

        /// <summary>Parses a namespace: <c>namespace Name { ... }</c>, whose elements are parsed into the file's like
        /// any others and marked with it, or <c>namespace Name;</c>, which marks the rest of the file.</summary>
        void ParseNamespace(RootContext context)
        {
            StartNode();
            var metaComment = ParseMetaComment();
            var keyword = ParseExpected(TokenType.Identifier);
            var name = ParseDottedName();
            var outer = _namespace;

            // namespace Name;
            if (Is(TokenType.Semicolon) || IsFinished)
            {
                ParseSemicolon();
                var fileScoped = EndNode(new NamespaceSyntax(metaComment, keyword, name, outer, true));
                context.Namespaces.Add(fileScoped);

                if (outer is { FileScoped: true })
                    AddError(IParserError.New(fileScoped.Range, "A file can have only one 'namespace Name;'"));
                else if (outer is not null)
                    AddError(IParserError.New(fileScoped.Range, "'namespace Name;' is for a whole file: inside a namespace block, write namespace Name { ... }"));
                else if (context.RootItems.Any(item => !item.IsImport) || context.Hooks.Count > 0)
                    AddError(IParserError.New(fileScoped.Range, "Put 'namespace Name;' before the file's other code (only imports and usings can come first)"));

                _namespace = fileScoped;
                return;
            }

            // namespace Name { ... }
            var block = new NamespaceSyntax(metaComment, keyword, name, outer, false);
            context.Namespaces.Add(block);
            block.Open = ParseExpected(TokenType.CurlyBracket_Open);
            _namespace = block;
            while (!Is(TokenType.CurlyBracket_Close) && !IsFinished)
                ParseScriptRootElement(context);
            _namespace = outer;
            block.Close = ParseExpected(TokenType.CurlyBracket_Close);
            EndNode(block);
        }

        /// <summary>'using' followed by a name and then '.' or ';': <c>using Shapes;</c>.</summary>
        bool IsUsing() => IsWord("using") && Is(TokenType.Identifier, 1) &&
            (Is(TokenType.Semicolon, 2) || Is(TokenType.Dot, 2) || Is(TokenType.EOF, 2));

        /// <summary>Parses <c>using Name;</c>.</summary>
        UsingSyntax ParseUsing()
        {
            StartNode();
            var keyword = ParseExpected(TokenType.Identifier);
            var name = ParseDottedName();
            ParseSemicolon();
            var inside = _namespace is { FileScoped: false } ? _namespace : null;
            var syntax = EndNode(new UsingSyntax(keyword, name, inside));

            // It still counts, for the whole file.
            if (inside is not null)
                AddError(IParserError.New(syntax.Range, "Put using at the top of the file, outside namespace blocks"));
            return syntax;
        }

        /// <summary>A name with dots: Shapes.Round.</summary>
        List<Token> ParseDottedName()
        {
            var name = new List<Token>();
            do
            {
                var part = ParseExpected(TokenType.Identifier);
                if (part is null)
                    break;
                name.Add(part);
            }
            while (ParseOptional(TokenType.Dot));
            return name;
        }

        /// <summary>'event' followed by a name: <c>event ZombieKilled(...)</c>.</summary>
        bool IsEventDeclaration()
        {
            int start = MetaCommentLength();
            return IsWord("event", start) && Is(TokenType.Identifier, start + 1);
        }

        /// <summary>'on' followed by a name or a block: <c>on ZombieKilled { ... }</c>. A listener still being typed
        /// (<c>on {</c>, or 'on' at the end of the file) is read as one too, so the name can be completed.</summary>
        bool IsListener()
        {
            int start = MetaCommentLength();
            return IsWord("on", start) && (Is(TokenType.Identifier, start + 1) || Is(TokenType.CurlyBracket_Open, start + 1) || Is(TokenType.EOF, start + 1));
        }

        /// <summary>Parses an event: <c>event Name(parameters);</c>, optionally with a subroutine like a method's
        /// (<c>"Name"</c>, <c>globalvar "Name"</c> or <c>playervar "Name"</c>).</summary>
        EventContext ParseEventDeclaration()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out EventContext eventContext)) return EndTokenCapture(eventContext);

            var metaComment = ParseMetaComment();
            var eventToken = ParseExpected(TokenType.Identifier);
            var identifier = ParseExpected(TokenType.Identifier);

            // The parameters.
            ParseExpected(TokenType.Parentheses_Open);
            var parameters = ParseParameters();
            ParseExpected(TokenType.Parentheses_Close);

            // The optional subroutine.
            Token globalvar = null, playervar = null;
            FunctionSubroutineSyntax subroutine;
            if (ParseOptional(TokenType.GlobalVar, out globalvar) || ParseOptional(TokenType.PlayerVar, out playervar))
                subroutine = ParseSubroutineName(true);
            else
                subroutine = ParseSubroutineName(false);

            ParseSemicolon();
            return EndTokenCapture(new EventContext(metaComment, eventToken, identifier, parameters, globalvar, playervar, subroutine));
        }

        /// <summary>Parses a listener: <c>on Name { ... }</c>.</summary>
        ListenerContext ParseListener()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out ListenerContext listener)) return EndTokenCapture(listener);

            var metaComment = ParseMetaComment();
            var onToken = ParseExpected(TokenType.Identifier);
            var eventName = ParseExpected(TokenType.Identifier);
            var block = ParseBlock();
            return EndTokenCapture(new ListenerContext(metaComment, onToken, eventName, block));
        }

        /// <summary>'sequence' followed by a name, after an optional globalvar or playervar:
        /// <c>playervar sequence Burn(...)</c>.</summary>
        bool IsSequence()
        {
            int start = MetaCommentLength();
            if (Is(TokenType.GlobalVar, start) || Is(TokenType.PlayerVar, start)) start++;
            // The "(" tells it from a variable whose type is named sequence: "globalvar sequence x;".
            return IsWord("sequence", start) && Is(TokenType.Identifier, start + 1) && Is(TokenType.Parentheses_Open, start + 2);
        }

        /// <summary>Parses a sequence: <c>[globalvar|playervar] sequence Name(parameters) { ... }</c>.</summary>
        SequenceContext ParseSequence()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out SequenceContext sequence)) return EndTokenCapture(sequence);

            var metaComment = ParseMetaComment();
            Token globalvar = null, playervar = null;
            if (!ParseOptional(TokenType.GlobalVar, out globalvar))
                ParseOptional(TokenType.PlayerVar, out playervar);
            var sequenceToken = ParseExpected(TokenType.Identifier);
            var identifier = ParseExpected(TokenType.Identifier);

            // The parameters.
            ParseExpected(TokenType.Parentheses_Open);
            var parameters = ParseParameters();
            ParseExpected(TokenType.Parentheses_Close);

            var block = ParseBlock();
            return EndTokenCapture(new SequenceContext(metaComment, globalvar, playervar, sequenceToken, identifier, parameters, block));
        }

        /// <summary>'workqueue' followed by a name and '(', after an optional globalvar or playervar:
        /// <c>workqueue Respawn(Player player) 2 per tick { ... }</c> (WorkSpread.cs).</summary>
        bool IsWorkQueue()
        {
            int start = MetaCommentLength();
            if (Is(TokenType.GlobalVar, start) || Is(TokenType.PlayerVar, start)) start++;
            // The "(" tells it from a variable whose type is named workqueue: "globalvar workqueue x;".
            return IsWord("workqueue", start) && Is(TokenType.Identifier, start + 1) && Is(TokenType.Parentheses_Open, start + 2);
        }

        /// <summary>Parses a work queue: <c>workqueue Name(parameters) [pace] { ... }</c>. Anything between the values
        /// and the block is its pace.</summary>
        WorkQueueContext ParseWorkQueue()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out WorkQueueContext workQueue)) return EndTokenCapture(workQueue);

            var metaComment = ParseMetaComment();
            Token globalvar = null, playervar = null;
            if (!ParseOptional(TokenType.GlobalVar, out globalvar))
                ParseOptional(TokenType.PlayerVar, out playervar);
            var workQueueToken = ParseExpected(TokenType.Identifier);
            var identifier = ParseExpected(TokenType.Identifier);

            // The values each piece of work has.
            ParseExpected(TokenType.Parentheses_Open);
            var parameters = ParseParameters();
            ParseExpected(TokenType.Parentheses_Close);

            var pace = Is(TokenType.CurlyBracket_Open) ? null : ParsePace();
            var block = ParseBlock();
            return EndTokenCapture(new WorkQueueContext(metaComment, globalvar, playervar, workQueueToken, identifier, parameters, pace, block));
        }

        /// <summary>'savecode' followed by a name and '{', after an optional globalvar or playervar:
        /// <c>playervar savecode Progress { level(1, 50); }</c> (SaveCodes.cs). A string after the '{' would make it a
        /// variable whose type is named savecode and that targets vanilla variables, and get or set (or who can set it) a
        /// property.</summary>
        bool IsSaveCode()
        {
            int start = MetaCommentLength();
            if (Is(TokenType.GlobalVar, start) || Is(TokenType.PlayerVar, start)) start++;
            return IsWord("savecode", start) && Is(TokenType.Identifier, start + 1) && Is(TokenType.CurlyBracket_Open, start + 2)
                && !Is(TokenType.String, start + 3) && !IsWord("get", start + 3) && !IsWord("set", start + 3)
                && !Is(TokenType.Public, start + 3) && !Is(TokenType.Protected, start + 3) && !Is(TokenType.Private, start + 3);
        }

        /// <summary>Parses a save code: <c>[globalvar|playervar] savecode Name { entry; ... }</c>, each entry a variable's
        /// name, then its length in [] for an array, then its lowest and highest values in () for a Number.</summary>
        SaveCodeContext ParseSaveCode()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out SaveCodeContext saveCode)) return EndTokenCapture(saveCode);

            var metaComment = ParseMetaComment();
            Token globalvar = null, playervar = null;
            if (!ParseOptional(TokenType.GlobalVar, out globalvar))
                ParseOptional(TokenType.PlayerVar, out playervar);
            var saveCodeToken = ParseExpected(TokenType.Identifier);
            var identifier = ParseExpected(TokenType.Identifier);

            var entries = new List<SaveCodeEntry>();
            var open = ParseExpected(TokenType.CurlyBracket_Open);
            while (!Is(TokenType.CurlyBracket_Close) && !IsFinished)
            {
                if (Is(TokenType.Identifier))
                    entries.Add(ParseSaveCodeEntry());
                // A meta comment with nothing to describe.
                else if (Is(TokenType.ActionComment))
                    Consume();
                else
                    Unexpected(true);
            }
            var close = ParseExpected(TokenType.CurlyBracket_Close);
            return EndTokenCapture(new SaveCodeContext(metaComment, globalvar, playervar, saveCodeToken, identifier, open, close, entries));
        }

        /// <summary>Parses a save code's entry: <c>name[length](lowest, highest);</c>, the [] and the () each optional.</summary>
        SaveCodeEntry ParseSaveCodeEntry()
        {
            StartTokenCapture();
            var identifier = ParseExpected(TokenType.Identifier);

            IParseExpression count = null;
            if (ParseOptional(TokenType.SquareBracket_Open) is not null)
            {
                count = GetContainExpression();
                ParseExpected(TokenType.SquareBracket_Close);
            }

            IParseExpression min = null, max = null;
            if (ParseOptional(TokenType.Parentheses_Open) is not null)
            {
                min = GetContainExpression();
                ParseExpected(TokenType.Comma);
                max = GetContainExpression();
                ParseExpected(TokenType.Parentheses_Close);
            }

            ParseSemicolon();
            return EndTokenCapture(new SaveCodeEntry(identifier, count, min, max));
        }

        /// <summary>'show' followed by a name and then 'for', 'while' or '{':
        /// <c>show ShieldRing for each player while (EventPlayer().shield > 0) { ... }</c> (Shows.cs). A '(' after the
        /// name makes it a function whose type is named show, ':' a macro, '{' and then get, set or who can set it a
        /// property, and '{' and then a string the workshop variables a variable targets.</summary>
        bool IsShow()
        {
            int start = MetaCommentLength();
            return IsWord("show", start) && Is(TokenType.Identifier, start + 1) &&
                (Is(TokenType.For, start + 2) || Is(TokenType.While, start + 2) ||
                 (Is(TokenType.CurlyBracket_Open, start + 2) && !IsWord("get", start + 3) && !IsWord("set", start + 3) &&
                  !Is(TokenType.Public, start + 3) && !Is(TokenType.Protected, start + 3) && !Is(TokenType.Private, start + 3) &&
                  !Is(TokenType.String, start + 3)));
        }

        /// <summary>Parses a show: <c>show Name [for each player] [while (condition)] { ... }</c>.</summary>
        ShowContext ParseShow()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out ShowContext show)) return EndTokenCapture(show);

            var metaComment = ParseMetaComment();
            var showToken = ParseExpected(TokenType.Identifier);
            var identifier = ParseExpected(TokenType.Identifier);

            // Who it is shown for: the game, or each player.
            Token forToken = null, eachToken = null, playerToken = null;
            if (ParseOptional(TokenType.For, out forToken))
            {
                if (IsWord("each")) eachToken = Consume();
                if (IsWord("player")) playerToken = Consume();
                if (eachToken is null || playerToken is null)
                    AddError(IParserError.New(CurrentOrLast.Range, "Write 'for each player', or nothing for one for the game"));
            }

            // While what holds.
            Token whileToken = null;
            IParseExpression condition = null;
            if (ParseOptional(TokenType.While, out whileToken))
            {
                ParseExpected(TokenType.Parentheses_Open);
                condition = GetContainExpression();
                ParseExpected(TokenType.Parentheses_Close);
            }

            var block = ParseBlock();
            return EndTokenCapture(new ShowContext(metaComment, showToken, identifier, forToken, eachToken, playerToken, whileToken, condition, block));
        }

        /// <summary>'test' followed by a string, then '{' or 'for': <c>test "Double works" { ... }</c> (Tests.cs). Nothing
        /// else has a string after a name there.</summary>
        bool IsTest()
        {
            int start = MetaCommentLength();
            return IsWord("test", start) && Is(TokenType.String, start + 1) && (Is(TokenType.CurlyBracket_Open, start + 2) || Is(TokenType.For, start + 2));
        }

        /// <summary>Parses a test: <c>test "name" [for N players] { ... }</c>.</summary>
        TestContext ParseTest()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out TestContext test)) return EndTokenCapture(test);

            var metaComment = ParseMetaComment();
            var testToken = ParseExpected(TokenType.Identifier);
            var name = ParseExpected(TokenType.String);

            // The players in the game it runs in: none, or 'for 2 players'.
            Token forToken = null, playerCount = null, playersToken = null;
            if (ParseOptional(TokenType.For, out forToken))
            {
                if (Is(TokenType.Number)) playerCount = Consume();
                if (IsWord("players") || IsWord("player")) playersToken = Consume();
                if (playerCount is null || playersToken is null)
                    AddError(IParserError.New(CurrentOrLast.Range, "Write 'for 2 players', or nothing for a test with no players"));
            }

            var block = ParseBlock();
            return EndTokenCapture(new TestContext(metaComment, testToken, name, forToken, playerCount, playersToken, block));
        }

        /// <summary>'machine' followed by a name and '{', after an optional globalvar or playervar:
        /// <c>playervar machine Brain { state Idle { ... } }</c>. A string after the '{' would make it a variable whose
        /// type is named machine and that targets vanilla variables (<c>globalvar machine x {"target"};</c>).</summary>
        bool IsMachine()
        {
            int start = MetaCommentLength();
            if (Is(TokenType.GlobalVar, start) || Is(TokenType.PlayerVar, start)) start++;
            return IsWord("machine", start) && Is(TokenType.Identifier, start + 1) && Is(TokenType.CurlyBracket_Open, start + 2)
                && !Is(TokenType.String, start + 3);
        }

        /// <summary>Parses a machine: <c>[globalvar|playervar] machine Name { state A { ... } exit { ... } ... }</c>.</summary>
        MachineContext ParseMachine()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out MachineContext machine)) return EndTokenCapture(machine);

            var metaComment = ParseMetaComment();
            Token globalvar = null, playervar = null;
            if (!ParseOptional(TokenType.GlobalVar, out globalvar))
                ParseOptional(TokenType.PlayerVar, out playervar);
            var machineToken = ParseExpected(TokenType.Identifier);
            var identifier = ParseExpected(TokenType.Identifier);

            // The states.
            var states = new List<MachineStateContext>();
            ParseExpected(TokenType.CurlyBracket_Open);
            while (!Is(TokenType.CurlyBracket_Close) && !IsFinished)
            {
                if (IsWord("state", MetaCommentLength()))
                    states.Add(ParseMachineState());
                // An exit belongs to the state right before it.
                else if (IsWord("exit") && Is(TokenType.CurlyBracket_Open, 1))
                {
                    AddError(IParserError.New(CurrentOrLast.Range, "An exit goes right after the state it belongs to: state Name { ... } exit { ... }"));
                    Consume();
                    ParseBlock();
                }
                // A meta comment with nothing to describe.
                else if (Is(TokenType.ActionComment))
                    Consume();
                else
                    Unexpected(true);
            }
            ParseExpected(TokenType.CurlyBracket_Close);
            return EndTokenCapture(new MachineContext(metaComment, globalvar, playervar, machineToken, identifier, states));
        }

        /// <summary>Parses a machine's state: <c>state Name { ... }</c>, then optionally <c>exit { ... }</c>.</summary>
        MachineStateContext ParseMachineState()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out MachineStateContext state)) return EndTokenCapture(state);

            var metaComment = ParseMetaComment();
            var stateToken = ParseExpected(TokenType.Identifier);
            var identifier = ParseExpected(TokenType.Identifier);
            var block = ParseBlock();

            Token exitToken = null;
            Block exitBlock = null;
            if (IsWord("exit") && Is(TokenType.CurlyBracket_Open, 1))
            {
                exitToken = Consume();
                exitBlock = ParseBlock();
            }
            return EndTokenCapture(new MachineStateContext(metaComment, stateToken, identifier, block, exitToken, exitBlock));
        }

        /// <summary>'interface' followed by a name, then '{' or ':' and a name: <c>interface Damageable { ... }</c> or
        /// <c>interface Boss : Damageable { ... }</c>.</summary>
        bool IsInterface()
        {
            int start = MetaCommentLength();
            return IsWord("interface", start) && Is(TokenType.Identifier, start + 1) &&
                (Is(TokenType.CurlyBracket_Open, start + 2) || (Is(TokenType.Colon, start + 2) && Is(TokenType.Identifier, start + 3)));
        }

        /// <summary>Parses an interface: <c>interface Name [: Other, ...] { Type Method(parameters); ... }</c>.</summary>
        InterfaceContext ParseInterface()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out InterfaceContext interfaceContext)) return EndTokenCapture(interfaceContext);

            var metaComment = ParseMetaComment();
            var interfaceToken = ParseExpected(TokenType.Identifier);
            var identifier = ParseExpected(TokenType.Identifier);

            // The interfaces it includes.
            var inheriting = new List<IParseType>();
            if (ParseOptional(TokenType.Colon, out Token inheritToken))
                do inheriting.Add(ParseType());
                while (ParseOptional(TokenType.Comma));

            // The methods.
            var methods = new List<InterfaceMethodContext>();
            ParseExpected(TokenType.CurlyBracket_Open);
            while (!Is(TokenType.CurlyBracket_Close) && !IsFinished)
            {
                if (IsConstructor())
                {
                    AddError(IParserError.New(Lexer.ScanTokenAt(Token + MetaCommentLength()).Range, "An interface has no constructor: the classes that implement it have theirs"));
                    ParseConstructor();
                }
                else if (IsDestructor())
                {
                    AddError(IParserError.New(Lexer.ScanTokenAt(Token + MetaCommentLength()).Range, "An interface has no destructor: the classes that implement it have theirs"));
                    ParseDestructor();
                }
                else if (IsDeclaration(true))
                {
                    var method = ParseInterfaceMethod();
                    if (method is not null)
                        methods.Add(method);
                }
                // A meta comment with nothing to describe.
                else if (Is(TokenType.ActionComment))
                    Consume();
                else
                {
                    var before = Token;
                    Unexpected(true);
                    if (Token == before) break;
                }
            }
            ParseExpected(TokenType.CurlyBracket_Close);
            return EndTokenCapture(new InterfaceContext(metaComment, interfaceToken, identifier, inheritToken, inheriting, methods));
        }

        /// <summary>Parses a method of an interface: <c>Type Name(parameters) [globalvar|playervar] ["Subroutine"];</c>.
        /// A variable, a body, a macro's value or attributes are reported and read past; a variable gives null.</summary>
        InterfaceMethodContext ParseInterfaceMethod()
        {
            StartNode();
            var metaComment = ParseMetaComment();
            var attributes = ParseAttributes();
            foreach (var attribute in attributes.AllAttributes)
                AddError(IParserError.New(attribute.Range, "An interface's methods are public and belong to objects: '" + attribute.Text + "' can't be used here"));
            var type = ParseType();
            var identifier = ParseExpected(TokenType.Identifier);

            // Methods only.
            var typeArgs = ParseOptionalTypeArguments(out bool hasGenerics);
            if (!hasGenerics && !Is(TokenType.Parentheses_Open))
            {
                AddError(IParserError.New(identifier?.Range ?? CurrentOrLast.Range, "An interface holds methods only, such as void " + (identifier?.Text ?? "Name") + "(); the classes that implement it hold the variables"));
                var (InitialValue, Ext, Id, Macro, StartToken, EndToken, Target) = ParseVariableElements();
                EndNode(new VariableDeclaration(attributes, type, identifier, InitialValue, Ext, Id, Macro, StartToken, EndToken, metaComment, Target));
                return null;
            }
            if (hasGenerics)
                AddError(IParserError.New(identifier?.Range ?? CurrentOrLast.Range, "An interface's methods can't have type arguments"));

            ParseExpected(TokenType.Parentheses_Open);
            var parameters = ParseParameters();
            ParseExpected(TokenType.Parentheses_Close);

            // The optional subroutine.
            Token globalvar = null, playervar = null;
            FunctionSubroutineSyntax subroutine;
            if (ParseOptional(TokenType.GlobalVar, out globalvar) || ParseOptional(TokenType.PlayerVar, out playervar))
                subroutine = ParseSubroutineName(true);
            else
                subroutine = ParseSubroutineName(false);

            // No body: the classes have it.
            if (Is(TokenType.CurlyBracket_Open))
            {
                AddError(IParserError.New(CurrentOrLast.Range, "An interface's method has no body: write it in each class that implements the interface, and end this line with ';'"));
                ParseBlock();
            }
            else if (ParseOptional(TokenType.Colon, out Token colon))
            {
                AddError(IParserError.New(colon.Range, "An interface's method has no value: write it in each class that implements the interface, and end this line with ';'"));
                GetContainExpression();
                ParseSemicolon();
            }
            else
                ParseSemicolon();

            return EndNode(new InterfaceMethodContext(metaComment, type, identifier, parameters, globalvar, playervar, subroutine));
        }

        /// <summary>Parses a type alias. </summary>
        TypeAliasContext ParseTypeAlias()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out TypeAliasContext type)) return EndTokenCapture(type);

            ParseExpected(TokenType.Type);
            Token nameToken = ParseExpected(TokenType.Identifier);
            ParseExpected(TokenType.Equal);
            var parseType = ParseType();
            ParseExpected(TokenType.Semicolon);

            return EndTokenCapture(new TypeAliasContext(nameToken, parseType));

        }

        /// <summary>Parses a class.</summary>
        ClassContext ParseClassOrStruct()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out ClassContext @class)) return EndTokenCapture(@class);

            var doc = ParseMetaComment();

            // 'single', 'abstract' and 'sealed', in any order (ClassModifiers.cs says which go together).
            Token single = null, @abstract = null, @sealed = null;
            while (true)
            {
                if (Is(TokenType.Single) && single is null) single = Consume();
                else if (IsWord("abstract") && @abstract is null) @abstract = Consume();
                else if (IsWord("sealed") && @sealed is null) @sealed = Consume();
                else break;
            }

            var declareToken = ParseExpected(TokenType.Class, TokenType.Struct);

            var identifier = ParseExpected(TokenType.Identifier);

            // Get the type parameters.
            var generics = ParseOptionalTypeArguments(out _);

            // Get the types being inherited.
            var inheriting = new List<IParseType>();
            if (ParseOptional(TokenType.Colon, out Token inheritToken))
                do inheriting.Add(ParseType());
                while (ParseOptional(TokenType.Comma));

            // Its type parameters' constraints: where T : Damageable.
            var constraints = ParseWhereClauses();

            // Start the class group.
            ParseExpected(TokenType.CurlyBracket_Open);

            ClassContext context = new ClassContext(declareToken, identifier, generics, inheritToken, inheriting, single, doc)
            {
                Abstract = @abstract,
                Sealed = @sealed,
                Constraints = constraints
            };

            // Get the class elements.
            while (!Is(TokenType.CurlyBracket_Close) && !IsFinished)
                // Events, listeners, sequences, machines and interfaces belong to the file, not to a class: say so, and
                // read past them.
                if (IsInterface())
                {
                    AddError(IParserError.New(Lexer.ScanTokenAt(Token + MetaCommentLength()).Range, "Interfaces go at the top of a file, outside classes and structs"));
                    ParseInterface();
                }
                else if (IsEventDeclaration() || IsListener() || IsSequence() || IsMachine() || IsWorkQueue())
                {
                    int start = MetaCommentLength();
                    if ((IsSequence() || IsMachine() || IsWorkQueue()) && !IsWord("sequence", start) && !IsWord("machine", start) && !IsWord("workqueue", start)) start++;
                    AddError(IParserError.New(Lexer.ScanTokenAt(Token + start).Range,
                        (IsEventDeclaration() ? "Events" : IsListener() ? "Listeners" : IsSequence() ? "Sequences" : IsMachine() ? "Machines" : "Work queues") + " go at the top of a file, outside classes and structs"));
                    if (IsEventDeclaration()) ParseEventDeclaration();
                    else if (IsListener()) ParseListener();
                    else if (IsSequence()) ParseSequence();
                    else if (IsMachine()) ParseMachine();
                    else ParseWorkQueue();
                }
                else if (IsSaveCode())
                {
                    int start = MetaCommentLength();
                    if (!IsWord("savecode", start)) start++;
                    AddError(IParserError.New(Lexer.ScanTokenAt(Token + start).Range, "Save codes go at the top of a file, outside classes and structs"));
                    ParseSaveCode();
                }
                else if (IsRecord())
                {
                    AddError(IParserError.New(Lexer.ScanTokenAt(Token + MetaCommentLength()).Range, "Records go at the top of a file, outside classes and structs"));
                    ParseRecord();
                }
                else if (IsShow())
                {
                    AddError(IParserError.New(Lexer.ScanTokenAt(Token + MetaCommentLength()).Range, "Shows go at the top of a file, outside classes and structs"));
                    ParseShow();
                }
                else if (IsDeclaration(true))
                    context.Declarations.Add(ParseVariableOrFunctionDeclaration());
                else if (IsConstructor())
                    context.Constructors.Add(ParseConstructor());
                else if (IsDestructor())
                    context.Destructors.Add(ParseDestructor());
                // A rule run for each object (ObjectRules.cs).
                else if (IsClassRule())
                    context.Rules.Add(ParseRule(inClass: true));
                else
                {
                    // TODO: error recovery
                    break;
                }

            // End the class group.
            ParseExpected(TokenType.CurlyBracket_Close);

            return EndTokenCapture(context);
        }

        /// <summary>'abstract' or 'sealed' (with 'single', in any order) and then 'class' or 'struct'.</summary>
        bool IsModifiedClass()
        {
            int position = MetaCommentLength();
            bool anyWord = false;
            while (Is(TokenType.Single, position) || IsWord("abstract", position) || IsWord("sealed", position))
            {
                anyWord |= !Is(TokenType.Single, position);
                position++;
            }
            return anyWord && (Is(TokenType.Class, position) || Is(TokenType.Struct, position));
        }

        /// <summary>'record' followed by a name and '(' or type arguments: <c>record Stats(Number Hp)</c>.</summary>
        bool IsRecord()
        {
            int start = MetaCommentLength();
            return IsWord("record", start) && Is(TokenType.Identifier, start + 1)
                && (Is(TokenType.Parentheses_Open, start + 2) || Is(TokenType.LessThan, start + 2));
        }

        /// <summary>
        /// Parses a record: <c>record Name[&lt;T&gt;](Type Value [= default], ...);</c>, or with members as a struct's
        /// in braces instead of ';'. It is a struct whose first declarations are public fields made from its values.
        /// </summary>
        ClassContext ParseRecord()
        {
            StartTokenCapture();
            var doc = ParseMetaComment();
            var keyword = Consume();
            var identifier = ParseExpected(TokenType.Identifier);
            var generics = ParseOptionalTypeArguments(out _);
            var record = new RecordSyntax() { Keyword = keyword, OpenParen = ParseExpected(TokenType.Parentheses_Open) };
            record.Values = ParseParameters();
            record.CloseParen = ParseExpected(TokenType.Parentheses_Close);
            var constraints = ParseWhereClauses();

            var context = new ClassContext(new Token("struct", keyword.Range, TokenType.Struct), identifier, generics, null, new List<IParseType>(), null, doc)
            {
                Record = record,
                Constraints = constraints
            };

            // Each value is a public field, which the compiler keeps from being assigned.
            foreach (var value in record.Values)
            {
                foreach (var attribute in value.Attributes.AllAttributes)
                    AddError(IParserError.New(attribute.Range, $"A record's values are its fields: '{attribute.Text}' can't be used here"));
                var attributes = new AttributeTokens();
                var at = value.Identifier?.Range.Start ?? keyword.Range.Start;
                attributes.Public = new Token("public", new DocRange(at, at), TokenType.Public);
                attributes.AllAttributes.Add(attributes.Public);
                var field = new VariableDeclaration(attributes, value.Type, value.Identifier, value.InitialValue, null, null, null, value.StartToken, value.EndToken, value.Comment, null)
                {
                    Range = value.Range,
                    RecordField = true
                };
                record.FieldDeclarations.Add(field);
                context.Declarations.Add(field);
            }

            // Members, as a struct's: macros, methods.
            if (ParseOptional(TokenType.CurlyBracket_Open))
            {
                while (!Is(TokenType.CurlyBracket_Close) && !IsFinished)
                    if (IsDeclaration(true))
                        context.Declarations.Add(ParseVariableOrFunctionDeclaration());
                    // A record is never deleted: the compiler says so (Destructors.cs).
                    else if (IsDestructor())
                        context.Destructors.Add(ParseDestructor());
                    // A record has no objects to run a rule for: the compiler says so (ObjectRules.cs).
                    else if (IsClassRule())
                        context.Rules.Add(ParseRule(inClass: true));
                    else
                    {
                        var before = Token;
                        Unexpected(true);
                        if (Token == before) break;
                    }
                ParseExpected(TokenType.CurlyBracket_Close);
            }
            else
                ParseSemicolon();

            return EndTokenCapture(context);
        }

        EnumContext ParseEnum()
        {
            StartTokenCapture();
            if (GetIncrementalNode(out EnumContext @enum)) return EndTokenCapture(@enum);

            var doc = ParseMetaComment();

            var single = ParseOptional(TokenType.Single);

            ParseExpected(TokenType.Enum);
            var identifier = ParseExpected(TokenType.Identifier);

            // Get the type parameters.
            var generics = ParseOptionalTypeArguments(out _);

            // Start the value group.
            ParseExpected(TokenType.CurlyBracket_Open);

            // Get the values
            var values = ParseDelimitedList(TokenType.CurlyBracket_Close, () => Is(NextNonDecorativeToken(), TokenType.Identifier), () => Node(() =>
            {
                var doc = ParseMetaComment();

                var valueIdentifier = ParseExpected(TokenType.Identifier);

                // Get the enum value's type.
                var valueType = TryParseEnumValueType();

                IParseExpression value = null;
                // Get the enum's value.
                if (ParseOptional(TokenType.Equal))
                    value = GetContainExpression();

                // Add the value to the list.
                return new EnumValue(doc, valueIdentifier, value, valueType);
            }));

            // End the value group.
            ParseExpected(TokenType.CurlyBracket_Close);

            return EndTokenCapture(new EnumContext(doc, single, identifier, values, generics));
        }

        EnumValueTypeContext TryParseEnumValueType()
        {
            // Parentheses syntax.
            if (ParseOptional(TokenType.Parentheses_Open))
            {
                var parameterTypes = ParseDelimitedList(TokenType.Parentheses_Close, () => Kind.IsStartOfType(), ParseType);
                ParseExpected(TokenType.Parentheses_Close);
                return new(parameterTypes);
            }
            return null;
        }

        /// <summary>Parses a list of attributes.</summary>
        /// <returns>The resulting attribute tokens.</returns>
        /// <summary>The words before a declaration. In a parameter list, 'this' is one too: it starts no expression there.</summary>
        AttributeTokens ParseAttributes(bool parameter = false)
        {
            AttributeTokens tokens = new AttributeTokens();

            while (true)
            {
                Token token;
                if (ParseOptional(TokenType.Public, out token)) tokens.Public = token;
                else if (ParseOptional(TokenType.Private, out token)) tokens.Private = token;
                else if (ParseOptional(TokenType.Protected, out token)) tokens.Protected = token;
                else if (ParseOptional(TokenType.Static, out token)) tokens.Static = token;
                else if (ParseOptional(TokenType.Override, out token)) tokens.Override = token;
                else if (ParseOptional(TokenType.Virtual, out token)) tokens.Virtual = token;
                else if (ParseOptional(TokenType.Recursive, out token)) tokens.Recursive = token;
                else if (ParseOptional(TokenType.GlobalVar, out token)) tokens.GlobalVar = token;
                else if (ParseOptional(TokenType.PlayerVar, out token)) tokens.PlayerVar = token;
                else if (ParseOptional(TokenType.Ref, out token)) tokens.Ref = token;
                else if (ParseOptional(TokenType.In, out token)) tokens.In = token;
                else if (ParseOptional(TokenType.Persist, out token)) tokens.Persist = token;
                else if (parameter && ParseOptional(TokenType.This, out token)) tokens.This = token;
                else if (IsModifierWord("abstract")) tokens.Abstract = token = Consume();
                else if (IsModifierWord("sealed")) tokens.Sealed = token = Consume();
                else if (IsModifierWord("readonly")) tokens.Readonly = token = Consume();
                else if (IsModifierWord("owned")) tokens.Owned = token = Consume();
                else if (IsModifierWord("teamvar")) tokens.TeamVar = token = Consume();
                // 'const' before a lambda type ("const () => void action") is the type's: a constant lambda.
                else if (Is(TokenType.Const) && !IsConstLambdaType()) tokens.Const = token = Consume();
                else break;
                tokens.AllAttributes.Add(token);
            }

            return tokens;
        }

        /// <summary>
        /// The word ('abstract', 'sealed', 'readonly', 'owned', 'teamvar') used as a modifier: followed by what a declaration goes on with, a
        /// type, another modifier, or 'class'. Anywhere else it is a name, as it was before these modifiers.
        /// </summary>
        bool IsModifierWord(string word) => IsWord(word) && (Lexer.ScanTokenAt(Token + 1)?.TokenType switch
        {
            TokenType.Identifier or TokenType.Define or TokenType.Void or TokenType.Const or
            TokenType.Class or TokenType.Struct or TokenType.Single or
            TokenType.Public or TokenType.Private or TokenType.Protected or TokenType.Static or TokenType.Override or
            TokenType.Virtual or TokenType.Recursive or TokenType.GlobalVar or TokenType.PlayerVar or TokenType.Ref or
            TokenType.In or TokenType.Persist => true,
            // A type that starts with '(' and the name after it: a tuple, "readonly (Number, Vector) Spawn;" (Tuples.cs),
            // or a method type, "readonly (Number) => Number Twice;". A call, "readonly(5);", is no type and a name.
            TokenType.Parentheses_Open => Lookahead(() =>
            {
                Consume();
                return ParseType().LookaheadValid && Is(TokenType.Identifier);
            }),
            _ => false
        });

        /// <summary>'const' starts a lambda's type: "const () => void" or "const Number => Number".</summary>
        bool IsConstLambdaType() => Lookahead(() =>
        {
            Consume();
            return Is(TokenType.Parentheses_Open) || ParseType() is LambdaType;
        });

        /// <summary>Parses an if condition. The block is not included.</summary>
        /// <param name="condition">The resulting condition.</param>
        /// <returns>Returns true if 'Kind' is 'TokenType.If'.</returns>
        bool TryGetRuleCondition(out IfCondition condition)
        {
            var metaComment = ParseMetaComment();
            var disabled = ParseOptional(TokenType.Disabled);
            var ifToken = ParseToken(TokenType.If, isExpected: disabled || metaComment is not null);

            if (!ifToken)
            {
                condition = null;
                return false;
            }

            var leftParen = ParseExpected(TokenType.Parentheses_Open);
            var expression = GetContainExpression();
            var rightParen = ParseExpected(TokenType.Parentheses_Close);

            condition = new IfCondition(disabled, ifToken, leftParen, expression, rightParen, metaComment);
            return true;
        }

        Import ParseImport()
        {
            ParseExpected(TokenType.Import);
            var fileToken = ParseExpected(TokenType.String);

            // Parse optional 'as'.
            Token asIdentifier = null;
            if (ParseOptional(TokenType.As, out Token @as))
                asIdentifier = ParseExpected(TokenType.Identifier);

            ParseExpected(TokenType.Semicolon);
            return new Import(fileToken, @as, asIdentifier);
        }

        Hook ParseHook()
        {
            var variableExpression = GetContainExpression();
            ParseExpected(TokenType.Equal);
            var variableValue = GetContainExpression();
            ParseSemicolon();
            return new Hook(variableExpression, variableValue);
        }

        bool IsVanillaRule() => Lookahead(() =>
        {
            ParseOptional(TokenType.Disabled);
            return ParseExpected(TokenType.Rule, TokenType.WorkshopRule) && ParseExpected(TokenType.Parentheses_Open);
        });

        VanillaRule ParseVanillaRule() => GetIncrementalNode<VanillaRule>(() =>
        {
            var disabled = ParseOptional(TokenType.Disabled);
            var keyword = ParseExpected(TokenType.Rule, TokenType.WorkshopRule);

            // Parentheses containing name.
            ParseExpected(TokenType.Parentheses_Open);
            var name = ParseExpected(TokenType.String);
            ParseExpected(TokenType.Parentheses_Close);

            // Inner data
            var begin = ParseExpected(TokenType.CurlyBracket_Open);

            var ruleContent = new List<VanillaRuleContent>();
            while (TryParseVanillaRuleContent(out var nextElement))
                ruleContent.Add(nextElement);

            ParseExpected(TokenType.CurlyBracket_Close);
            var end = Previous;

            return new(disabled, keyword, name, begin, ruleContent.ToArray(), end);
        });

        bool TryParseVanillaRuleContent(out VanillaRuleContent nextElement)
        {
            nextElement = Lexer.InVanillaWorkshopContext(() => Kind switch
            {
                TokenType.WorkshopEvent => ParseVanillaRuleContent(Kind),
                TokenType.WorkshopConditions => ParseVanillaRuleContent(Kind),
                TokenType.WorkshopActions => ParseVanillaRuleContent(Kind),
                _ => default
            });
            return nextElement != null;
        }

        VanillaRuleContent ParseVanillaRuleContent(TokenType initiatingTokenType) => CaptureRange(r =>
        {
            var groupToken = ParseExpected(initiatingTokenType);
            ParseExpected(TokenType.CurlyBracket_Open);

            List<CommentedVanillaExpression> items = new();
            while (Kind.IsWorkshopExpression() || Is(TokenType.Semicolon) || Is(TokenType.DisabledWorkshopItem))
            {
                var comment = ParseOptional(TokenType.String);
                var disabled = ParseOptional(TokenType.DisabledWorkshopItem);
                var expression = ParseVanillaExpression();
                var semicolon = ParseExpected(TokenType.Semicolon);
                items.Add(new(comment, disabled, expression, semicolon));
            }

            ParseExpected(TokenType.CurlyBracket_Close);
            return new VanillaRuleContent(r.GetRange(), groupToken, items.ToArray());
        });

        IVanillaExpression ParseVanillaExpression()
        {
            var expr = _vanillaOperatorStack.GetExpression(() =>
            {
                TernaryCheck.Push(false);
                ParseVanillaOperandToStack();

                while (true)
                {
                    // Binary operators
                    if (TryParseBinaryOperator<IVanillaExpression>(out var op, out _))
                    {
                        _vanillaOperatorStack.PushOperator(op);
                        ParseVanillaOperandToStack();
                    }
                    // Array indexer
                    else if (ParseOptional(TokenType.SquareBracket_Open, out var open))
                    {
                        var indexer = ParseVanillaExpression();
                        var close = ParseExpected(TokenType.SquareBracket_Close);
                        _vanillaOperatorStack.PushOperator(
                            new IndexerStackOperator<IVanillaExpression>(open, indexer, close));

                    }
                    else break;
                }
                TernaryCheck.Pop();
            });
            // Assignment operators
            if (TokenExtensions.Assignment_Tokens.Contains(Kind))
            {
                var token = Consume();
                var rhs = ParseVanillaExpression();
                expr = new VanillaAssignmentExpression(expr, token, rhs);
            }

            return expr;
        }

        void ParseVanillaOperandToStack()
        {
            // Check for NOT operator
            if (ParseOptional(TokenType.Exclamation, out var not))
            {
                _vanillaOperatorStack.PushOperator(
                    CStyleOperator.Not.AsStackOperator<IVanillaExpression>(not)
                );
                ParseVanillaOperandToStack();
            }
            else
                _vanillaOperatorStack.PushOperand(ParseVanillaExpressionTerm());
        }

        IVanillaExpression ParseVanillaExpressionTerm() => CaptureRange(r =>
        {
            IVanillaExpression expression;
            // Numbers
            if (IsNumber())
            {
                expression = ParseNumber();
            }
            // Strings
            else if (Is(TokenType.String))
            {
                expression = new VanillaStringExpression(Consume());
            }
            // Identifiers, constants, and workshop functions
            else if (Is(TokenType.WorkshopSymbol) || Is(TokenType.WorkshopConstant))
            {
                expression = new VanillaSymbolExpression(Consume());
            }
            // Expression contained in parentheses.
            else if (Is(TokenType.Parentheses_Open))
            {
                Consume();
                var innerExpression = ParseVanillaExpression();
                var rightParentheses = ParseExpected(TokenType.Parentheses_Close);
                expression = new ParenthesizedVanillaExpression(r.GetRange(), innerExpression);
            }
            // Team sugar
            else if (Is(TokenType.AllTeams) || Is(TokenType.Team1) || Is(TokenType.Team2))
            {
                expression = new VanillaTeamSugarExpression(Consume());
            }
            // Unknown
            else
            {
                Consume();
                AddError(new InvalidExpressionTerm(CurrentOrLast));
                return new MissingVanillaExpression(r.GetRange());
            }

            // Invoke
            if (ParseOptional(TokenType.Parentheses_Open, out var leftParentheses))
            {
                var arguments = ParseDelimitedList(
                    TokenType.Parentheses_Close,
                    () => Kind.IsWorkshopExpression(),
                    previousComma => new VanillaInvokeParameter(previousComma, ParseVanillaExpression()),
                    previousComma =>
                    {
                        AddError(new UnexpectedToken(CurrentOrLast));
                        return new VanillaInvokeParameter(previousComma, new MissingVanillaExpression(CurrentOrLast));
                    });

                // End parameter list
                var rightParentheses = ParseExpected(TokenType.Parentheses_Close);

                expression = new VanillaInvokeExpression(r.GetRange(), expression, arguments, leftParentheses, rightParentheses);
            }

            return expression;
        });

        VanillaVariableCollection ParseVanillaVariableCollection() => CaptureRange(r =>
        {
            var openingToken = ParseExpected(
                TokenType.WorkshopVariablesEn,
                TokenType.WorkshopVariables,
                TokenType.WorkshopSubroutinesEn,
                TokenType.WorkshopSubroutines
            );
            return Lexer.InVanillaWorkshopContext(() =>
            {
                ParseExpected(TokenType.CurlyBracket_Open);

                var items = new List<GroupOrName>();
                while (true)
                {
                    // New group
                    if (ParseOptional(TokenType.WorkshopSymbol, out var groupToken))
                    {
                        ParseExpected(TokenType.Colon);
                        items.Add(new(new VariableGroup(groupToken)));
                    }
                    // Assigned variable in current group
                    else if (ParseOptional(TokenType.Number, out var varId))
                    {
                        ParseExpected(TokenType.Colon);
                        var name = ParseExpected(TokenType.WorkshopSymbol, TokenType.WorkshopConstant);
                        items.Add(new(new VariableName(varId, name)));
                    }
                    else break;
                }

                ParseExpected(TokenType.CurlyBracket_Close);
                return new VanillaVariableCollection(openingToken, r.GetRange(), items);
            });
        });

        VanillaSettingsSyntax ParseVanillaLobbySettings()
        {
            var openingToken = ParseExpected(TokenType.WorkshopSettings, TokenType.WorkshopSettingsEn);
            return Lexer.InSettingsContext(() =>
            {
                var group = ParseListOfSettings();
                return new VanillaSettingsSyntax(openingToken, group);
            });
        }

        VanillaSettingsGroupSyntax ParseListOfSettings() => CaptureRange(r =>
        {
            var openingBracket = ParseExpected(TokenType.CurlyBracket_Open);

            var settings = new List<VanillaSettingSyntax>();

            while (Is(TokenType.WorkshopSymbol) || Is(TokenType.WorkshopConstant) || Is(TokenType.DisabledWorkshopItem))
            {
                var disabled = ParseOptional(TokenType.DisabledWorkshopItem);
                var settingToken = Consume();

                // Extensions will not have a value.
                IVanillaSettingValueSyntax settingValue = null;

                Token tokenAfterColon = null;

                // Key/value pair
                if (ParseOptional(TokenType.Colon, out var colon))
                {
                    tokenAfterColon = Current;
                    // Keyword
                    if (Is(TokenType.WorkshopConstant) || Is(TokenType.WorkshopSymbol))
                    {
                        settingValue = new SymbolSettingSyntax(Consume());
                    }
                    // Number
                    else if (ParseOptional(TokenType.Number, out var numberToken))
                    {
                        // Percent sign
                        var percentSign = ParseOptional(TokenType.Modulo);
                        settingValue = new NumberSettingSyntax(numberToken, percentSign);
                    }
                    // String
                    else if (ParseOptional(TokenType.String, out var stringToken))
                    {
                        settingValue = new StringSettingSyntax(stringToken);
                    }
                    // Error
                    else AddError("Expected symbol, number, or string");
                }
                // Sublist
                else if (Is(TokenType.CurlyBracket_Open))
                {
                    settingValue = ParseListOfSettings();
                }
                // Map ID thing (ex: Workshop Island Night 972777519512064579)
                else if (ParseOptional(TokenType.Number))
                {
                    // ...not sure what to do with this
                }

                settings.Add(new(disabled, settingToken, colon, tokenAfterColon, settingValue));
            }

            ParseExpected(TokenType.CurlyBracket_Close);

            return new VanillaSettingsGroupSyntax(r.GetRange(), openingBracket, settings.ToArray());
        });

        Identifier MakeIdentifier(Token identifier, List<ArrayIndex> indices, List<IParseType> generics) => new Identifier(identifier, indices, generics, Current);
        MetaComment ParseMetaComment()
        {
            if (!Is(TokenType.ActionComment))
                return null;

            StartNode();
            List<Token> comments = new List<Token>();
            while (ParseOptional(TokenType.ActionComment, out Token comment)) comments.Add(comment);
            return EndNode(new MetaComment(comments));
        }

        MissingElement MissingElement() => new MissingElement(CurrentOrLast.Range);
        IParseStatement ExpressionStatement(IParseExpression expression, Token actionComment)
        {
            if (expression is IParseStatement statement) return statement;
            return new ExpressionStatement(expression, actionComment);
        }
    }
}

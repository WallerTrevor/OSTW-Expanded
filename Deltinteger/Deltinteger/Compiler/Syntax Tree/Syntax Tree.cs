using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler.Parse;

namespace Deltin.Deltinteger.Compiler.SyntaxTree
{
    public class RootContext
    {
        public List<RootElement> RootItems { get; } = new();

        public List<Token> PlayervarReservations { get; } = new();
        public List<Token> GlobalvarReservations { get; } = new();

        public List<Hook> Hooks { get; } = new();

        /// <summary>Every namespace written in the file, blocks and <c>namespace X;</c>, in order (Namespaces.cs).</summary>
        public List<NamespaceSyntax> Namespaces { get; } = new();
        /// <summary>The file's <c>using X;</c> lines, in order.</summary>
        public List<UsingSyntax> Usings { get; } = new();
        /// <summary>The namespace each hook written inside one is in.</summary>
        public Dictionary<Hook, NamespaceSyntax> HookNamespaces { get; } = new();
    }

    public class Node : INodeRange
    {
        public DocRange Range { get; set; }
    }

    // Interfaces
    public interface INodeRange
    {
        DocRange Range { get; set; }
    }
    public interface IParseExpression : INodeRange { }
    public interface IParseStatement : INodeRange
    {
        MetaComment Comment { get; set; }
    }
    public interface IDeclaration
    {
        AttributeTokens Attributes { get; }
        IParseType Type { get; }
        Token Identifier { get; }
    }
    public interface IListComma
    {
        Token NextComma { get; set; }
    }
    public interface IParseType : INodeRange
    {
        Token GenericToken { get; }
        bool LookaheadValid { get; }
        bool IsVoid { get; }
        bool DefinitelyType { get; }
        bool Infer => false;
        bool Valid { get; }
    }
    public interface ITypeContextHandler
    {
        Token Identifier { get; }
        List<IParseType> TypeArgs { get; }
        int ArrayCount { get; }
        bool IsDefault { get; }
        bool Infer { get; }
    }

    public class ParseType : Node, IParseType, ITypeContextHandler
    {
        public Token Identifier { get; }
        public List<IParseType> TypeArgs { get; }
        public int ArrayCount { get; }
        public bool IsVoid { get; }

        public ParseType(Token identifier, List<IParseType> typeArgs, int arrayCount)
        {
            Identifier = identifier;
            TypeArgs = typeArgs;
            ArrayCount = arrayCount;
            IsVoid = false;
        }

        public ParseType(Token @void)
        {
            Identifier = @void;
            IsVoid = true;
        }

        public bool HasTypeArgs => TypeArgs != null && TypeArgs.Count > 0;
        public bool LookaheadValid => Identifier != null;
        public bool IsDefault => !Identifier || Identifier.TokenType == TokenType.Define;
        public bool Infer => Identifier && Identifier.TokenType == TokenType.Define;
        public bool DefinitelyType => IsVoid || Identifier.TokenType == TokenType.Define || TypeArgs.Count > 0;
        Token IParseType.GenericToken => Identifier;
        public bool Valid => Identifier;
        /// <summary>The '?' of a type whose values may be null: <c>Player?</c> (NullSafety.cs).</summary>
        public Token Nullable { get; init; }
        /// <summary>The namespace the type is written with: Library in <c>Library.Set&lt;Number&gt;</c>, Shapes and Round
        /// in <c>Shapes.Round.Circle</c> (Namespaces.cs). Empty when there is none.</summary>
        public List<Token> Qualifier { get; init; } = new();
    }

    public class LambdaType : Node, IParseType
    {
        public Token ArrowToken { get; }
        public Token Const { get; }
        public List<IParseType> Parameters { get; }
        public IParseType ReturnType { get; }

        public LambdaType(IParseType singleParameter, Token const_, IParseType returnType, Token arrowToken)
        {
            ArrowToken = arrowToken;
            Const = const_;
            Parameters = new List<IParseType> { singleParameter };
            ReturnType = returnType;
        }

        public LambdaType(List<IParseType> parameters, Token const_, IParseType returnType, Token arrowToken)
        {
            ArrowToken = arrowToken;
            Const = const_;
            Parameters = parameters;
            ReturnType = returnType;
        }

        public bool LookaheadValid => ArrowToken && ReturnType.LookaheadValid;
        public bool IsVoid => false;
        public bool DefinitelyType => true;
        public bool Valid => ArrowToken;
        Token IParseType.GenericToken => null;
    }

    public class GroupType : Node, IParseType
    {
        public IParseType Type { get; }
        public int ArrayCount { get; }

        public GroupType(IParseType type, int arrayCount)
        {
            Type = type;
            ArrayCount = arrayCount;
        }

        public bool LookaheadValid => Type.LookaheadValid;
        public bool IsVoid => Type.IsVoid;
        public bool DefinitelyType => Type.DefinitelyType;
        Token IParseType.GenericToken => Type.GenericToken;
        public bool Valid => Type.Valid;
    }

    /// <summary>A tuple type: <c>(Number, Vector)</c>, or with names, <c>(Number health, Vector at)</c> (Tuples.cs).</summary>
    public class TupleTypeContext : Node, IParseType
    {
        public List<TupleTypeElement> Elements { get; }
        public int ArrayCount { get; }
        public Token Right { get; }

        public TupleTypeContext(List<TupleTypeElement> elements, Token right, int arrayCount)
        {
            Elements = elements;
            Right = right;
            ArrayCount = arrayCount;
        }

        public bool LookaheadValid => Right && Elements.All(element => element.Type.LookaheadValid);
        public bool IsVoid => false;
        public bool DefinitelyType => true;
        public bool Valid => Right;
        Token IParseType.GenericToken => null;
    }

    /// <summary>One value of a tuple type: its type and, if it has one, its name.</summary>
    public class TupleTypeElement : Node
    {
        public IParseType Type { get; }
        public Token Name { get; }

        public TupleTypeElement(IParseType type, Token name)
        {
            Type = type;
            Name = name;
        }
    }

    public class PipeTypeContext : Node, IParseType
    {
        public IParseType Left { get; }
        public IParseType Right { get; }

        public PipeTypeContext(IParseType left, IParseType right)
        {
            Left = left;
            Right = right;
        }

        public Token GenericToken => throw new NotImplementedException();
        public bool LookaheadValid => true;
        public bool IsVoid => false;
        public bool DefinitelyType => true;
        public bool Valid => true;
    }

    public class RuleContext : Node
    {
        public Token RuleToken { get; }
        public Token NameToken { get; }
        public Token Disabled { get; }
        public NumberExpression Order { get; }
        public List<RuleSetting> Settings { get; }
        public List<IfCondition> Conditions { get; }
        public IParseStatement Statement { get; }
        /// <summary>The rule's name, or null: a class's rule needs none (ObjectRules.cs).</summary>
        public string Name => NameToken is null ? null : Extras.RemoveQuotes(NameToken.GetText());
        /// <summary>A class's rule (ObjectRules.cs): 'for' and the player variable whose object it runs for, as in
        /// rule for self { ... }, or null.</summary>
        public Token ForToken { get; init; }
        public Token ForVariable { get; init; }
        /// <summary>A class's rule: 'every' and how often it runs, in seconds, as in rule every 0.25 { ... }, or null.</summary>
        public Token EveryToken { get; init; }
        public IParseExpression Every { get; init; }
        /// <summary>A class's rule's '#' comment, which describes it as one describes a method; null for others.</summary>
        public MetaComment Doc { get; init; }
        /// <summary>A rule template's 'for … in [list]' (RuleTemplates.cs): one rule is made for each value of the list.
        /// Null for other rules.</summary>
        public RuleTemplateSyntax Template { get; init; }

        public RuleContext(Token ruleToken, Token name, Token disabled, NumberExpression order, List<RuleSetting> settings, List<IfCondition> conditions, IParseStatement statement)
        {
            RuleToken = ruleToken;
            NameToken = name;
            Disabled = disabled;
            Order = order;
            Settings = settings;
            Conditions = conditions;
            Statement = statement;
        }
    }

    /// <summary>A rule template's head (RuleTemplates.cs): <c>for hero in [Hero.Ana, Hero.Mercy]</c>, or
    /// <c>for (hero, price) in [(Hero.Ana, 500), (Hero.Mercy, 750)]</c>, after the rule's name.</summary>
    public class RuleTemplateSyntax : Node
    {
        public Token ForToken { get; }
        /// <summary>The one name each value is given, or null when the values are taken apart (<see cref="Pattern"/>).</summary>
        public Token Name { get; }
        /// <summary>The names each value is taken apart into, or null.</summary>
        public DestructuringPattern Pattern { get; }
        public Token InToken { get; }
        public IParseExpression List { get; }

        public RuleTemplateSyntax(Token forToken, Token name, DestructuringPattern pattern, Token inToken, IParseExpression list)
        {
            ForToken = forToken;
            Name = name;
            Pattern = pattern;
            InToken = inToken;
            List = list;
        }
    }

    public class RuleSetting : Node
    {
        public Token Setting { get; }
        public Token Dot { get; }
        public Token Value { get; }

        public RuleSetting(Token setting, Token dot, Token value)
        {
            Setting = setting;
            Dot = dot;
            Value = value;
        }
    }

    public class TypeArgContext
    {
        public Token Identifier { get; }
        public Token Single { get; }

        public TypeArgContext(Token identifier, Token single)
        {
            Identifier = identifier;
            Single = single;
        }
    }

    /// <summary>A constraint on a type parameter (GenericConstraints.cs): <c>where T : Damageable, Healable</c>, after a
    /// class's, struct's or record's name and the types it extends, or after a method's parameters.</summary>
    public class WhereClause
    {
        public Token Where { get; }
        public Token TypeParameter { get; }
        public Token Colon { get; }
        public List<IParseType> Types { get; }

        public WhereClause(Token where, Token typeParameter, Token colon, List<IParseType> types)
        {
            Where = where;
            TypeParameter = typeParameter;
            Colon = colon;
            Types = types;
        }
    }

    public class ClassContext : Node
    {
        public Token DeclaringToken { get; }
        public Token Identifier { get; }
        public List<TypeArgContext> Generics { get; }
        public Token InheritToken { get; }
        public List<IParseType> Inheriting { get; }
        /// <summary>Its where clauses (GenericConstraints.cs), after the types it extends.</summary>
        public List<WhereClause> Constraints { get; init; } = new();
        /// <summary>Its rules, run for each of its objects (ObjectRules.cs).</summary>
        public List<RuleContext> Rules { get; } = new();
        public Token Single { get; }
        public List<IDeclaration> Declarations { get; } = new List<IDeclaration>();
        public List<ConstructorContext> Constructors { get; } = new List<ConstructorContext>();
        /// <summary>Its destructors (Destructors.cs): one at most, which the compiler checks.</summary>
        public List<DestructorContext> Destructors { get; } = new List<DestructorContext>();
        public MetaComment Doc { get; }
        /// <summary>A record's own syntax (<c>record Stats(Number Hp, Number Speed);</c>), or null. A record is a
        /// struct (DeclaringToken is a 'struct' token made for it) whose first declarations are its values' fields.</summary>
        public RecordSyntax Record { get; init; }
        /// <summary>'abstract' before 'class': only the classes that extend it are made (ClassModifiers.cs).</summary>
        public Token Abstract { get; init; }
        /// <summary>'sealed' before 'class': no class can extend it.</summary>
        public Token Sealed { get; init; }

        public ClassContext(Token declaringToken, Token identifier, List<TypeArgContext> generics, Token inheritToken, List<IParseType> inheriting, Token single, MetaComment doc)
        {
            DeclaringToken = declaringToken;
            Identifier = identifier;
            Generics = generics;
            InheritToken = inheritToken;
            Inheriting = inheriting;
            Single = single;
            Doc = doc;
        }
    }

    /// <summary>
    /// A record: <c>record Name[&lt;T&gt;](Type Value [= default], ...) [{ members }]</c>. Each value is a public field
    /// that can't be assigned (FieldDeclarations, which the parser makes), set in order by <c>new Name(...)</c>; a
    /// changed copy is made with <c>value with { Field = ... }</c>.
    /// </summary>
    public class RecordSyntax
    {
        public Token Keyword { get; set; }
        public Token OpenParen { get; set; }
        public Token CloseParen { get; set; }
        /// <summary>The values as written: their types, names and defaults.</summary>
        public List<VariableDeclaration> Values { get; set; }
        /// <summary>The fields made from the values, first among the record's declarations.</summary>
        public List<VariableDeclaration> FieldDeclarations { get; } = new();
    }

    public class EnumContext : Node
    {
        public MetaComment Doc { get; }
        public Token Single { get; }
        public Token Identifier { get; }
        public List<EnumValue> Values { get; }
        public List<TypeArgContext> Generics { get; }

        public EnumContext(MetaComment doc, Token single, Token identifier, List<EnumValue> values, List<TypeArgContext> generics)
        {
            Doc = doc;
            Single = single;
            Identifier = identifier;
            Values = values;
            Generics = generics;
        }
    }

    public class EnumValue : Node
    {
        public MetaComment Doc { get; }
        public Token Identifier { get; }
        public IParseExpression Value { get; }
        public EnumValueTypeContext ValueType { get; }

        public EnumValue(MetaComment doc, Token identifier, IParseExpression value, EnumValueTypeContext valueType)
        {
            Doc = doc;
            Identifier = identifier;
            Value = value;
            ValueType = valueType;
        }
    }

    public record class EnumValueTypeContext(List<IParseType> Items);

    public class FunctionContext : Node, IDeclaration
    {
        public AttributeTokens Attributes { get; }
        public IParseType Type { get; }
        public Token Identifier { get; }
        public List<TypeArgContext> TypeArguments { get; }
        public List<VariableDeclaration> Parameters { get; }
        public MetaComment MetaComment { get; }
        /// <summary>Its where clauses (GenericConstraints.cs), after the parameters.</summary>
        public List<WhereClause> Constraints { get; init; } = new();
        /// <summary>The ')' that ends its parameters (the editor writes a where clause after it), or null.</summary>
        public Token ParametersClose { get; init; }

        // Block
        public Block Block { get; }
        public Token GlobalVar { get; }
        public Token PlayerVar { get; }
        public FunctionSubroutineSyntax Subroutine { get; }

        // Macro
        public Token Colon { get; }
        public Token EndToken { get; }
        public IParseExpression MacroValue { get; }

        /// <summary>The ';' that ends a method without a body (an abstract method), or null. Block and MacroValue are
        /// then both null.</summary>
        public Token Semicolon { get; init; }

        /// <summary>An operator (OperatorOverloads.cs): the word 'operator' in <c>Vec2 operator +(Vec2 left, Vec2 right): ...</c>,
        /// or null. Identifier is then the operator itself, the '+'.</summary>
        public Token OperatorWord { get; init; }

        public FunctionContext(AttributeTokens attributes, IParseType type, Token identifier, List<TypeArgContext> typeArgs, List<VariableDeclaration> parameters, Block block, Token globalvar, Token playervar, FunctionSubroutineSyntax subroutine, MetaComment metaComment)
        {
            Attributes = attributes;
            Type = type;
            Identifier = identifier;
            TypeArguments = typeArgs;
            Parameters = parameters;
            Block = block;
            GlobalVar = globalvar;
            PlayerVar = playervar;
            Subroutine = subroutine;
            MetaComment = metaComment;
        }

        public FunctionContext(AttributeTokens attributes, IParseType type, Token identifier, List<TypeArgContext> typeArgs, List<VariableDeclaration> parameters, Token colon, IParseExpression macroValue, Token endToken, MetaComment metaComment)
        {
            Attributes = attributes;
            Type = type;
            Identifier = identifier;
            TypeArguments = typeArgs;
            Parameters = parameters;
            Colon = colon;
            EndToken = endToken;
            MacroValue = macroValue;
            MetaComment = metaComment;
        }
    }

    public record FunctionSubroutineSyntax(Token Name, Token Target);

    /// <summary>
    /// An event: <c>event ZombieKilled(Player killer, Vector position);</c>. Like a method, it may be compiled once as a
    /// subroutine: <c>event ZombieKilled(...) "On Zombie Killed";</c> (<c>globalvar</c> or <c>playervar</c> before the
    /// name says where its parameters are stored). 'event' is a word with this meaning only at the top of a file.
    /// </summary>
    public class EventContext : Node
    {
        public MetaComment MetaComment { get; }
        public Token EventToken { get; }
        public Token Identifier { get; }
        public List<VariableDeclaration> Parameters { get; }
        public Token GlobalVar { get; }
        public Token PlayerVar { get; }
        public FunctionSubroutineSyntax Subroutine { get; }

        public EventContext(MetaComment metaComment, Token eventToken, Token identifier, List<VariableDeclaration> parameters, Token globalvar, Token playervar, FunctionSubroutineSyntax subroutine)
        {
            MetaComment = metaComment;
            EventToken = eventToken;
            Identifier = identifier;
            Parameters = parameters;
            GlobalVar = globalvar;
            PlayerVar = playervar;
            Subroutine = subroutine;
        }
    }

    /// <summary>
    /// A listener: <c>on ZombieKilled { ... }</c> runs its block every time the event is fired, with the event's
    /// parameters in scope. 'on' is a word with this meaning only at the top of a file.
    /// </summary>
    public class ListenerContext : Node
    {
        public MetaComment MetaComment { get; }
        public Token OnToken { get; }
        public Token EventName { get; }
        public Block Block { get; }

        public ListenerContext(MetaComment metaComment, Token onToken, Token eventName, Block block)
        {
            MetaComment = metaComment;
            OnToken = onToken;
            EventName = eventName;
            Block = block;
        }
    }

    /// <summary>
    /// A sequence: <c>playervar sequence Burn(Number damage) { ... }</c>, actions that run over time (with waits) once
    /// started, one at a time for each player (playervar) or for the whole game. 'sequence' is a word with this meaning
    /// only at the top of a file.
    /// </summary>
    public class SequenceContext : Node
    {
        public MetaComment MetaComment { get; }
        public Token GlobalVar { get; }
        public Token PlayerVar { get; }
        public Token SequenceToken { get; }
        public Token Identifier { get; }
        public List<VariableDeclaration> Parameters { get; }
        public Block Block { get; }

        public SequenceContext(MetaComment metaComment, Token globalvar, Token playervar, Token sequenceToken, Token identifier, List<VariableDeclaration> parameters, Block block)
        {
            MetaComment = metaComment;
            GlobalVar = globalvar;
            PlayerVar = playervar;
            SequenceToken = sequenceToken;
            Identifier = identifier;
            Parameters = parameters;
            Block = block;
        }
    }

    /// <summary>
    /// A work queue: <c>workqueue Reward(Player player, Vector at) 2 per tick { ... }</c>, work any rule can add
    /// (<c>Reward.Add(EventPlayer(), spot)</c>), done a few at a time by a rule of its own so the server load stays
    /// down (Parse/WorkSpread.cs). 'workqueue' is a word, not a keyword: it means this only at the top of a file, before
    /// a name and '('.
    /// </summary>
    public class WorkQueueContext : Node
    {
        public MetaComment MetaComment { get; }
        /// <summary>'globalvar' or 'playervar' written before 'workqueue', or null. A work queue is the game's:
        /// playervar is an error.</summary>
        public Token GlobalVar { get; }
        public Token PlayerVar { get; }
        public Token WorkQueueToken { get; }
        public Token Identifier { get; }
        public List<VariableDeclaration> Parameters { get; }
        /// <summary>How fast it goes, or null for 1 per tick.</summary>
        public LoopPace Pace { get; }
        public Block Block { get; }

        public WorkQueueContext(MetaComment metaComment, Token globalvar, Token playervar, Token workQueueToken, Token identifier, List<VariableDeclaration> parameters, LoopPace pace, Block block)
        {
            MetaComment = metaComment;
            GlobalVar = globalvar;
            PlayerVar = playervar;
            WorkQueueToken = workQueueToken;
            Identifier = identifier;
            Parameters = parameters;
            Pace = pace;
            Block = block;
        }
    }

    /// <summary>
    /// A save code: <c>playervar savecode Progress { level(1, 50); beatBoss; quests[24]; }</c>, the variables a code
    /// keeps between games, in order (Parse/SaveCodes/SaveCodes.cs). <c>Progress.Code(player)</c> makes a player's code,
    /// <c>Progress.Load(player, code)</c> checks one and sets the variables, and <c>Progress.AskForCode(player)</c> lets
    /// a player type theirs on a keypad. 'savecode' is a word, not a keyword: it means this only at the top of a file,
    /// before a name and '{'.
    /// </summary>
    public class SaveCodeContext : Node
    {
        public MetaComment MetaComment { get; }
        /// <summary>'globalvar' or 'playervar' written before 'savecode', or null (the game's, as globalvar).</summary>
        public Token GlobalVar { get; }
        public Token PlayerVar { get; }
        public Token SaveCodeToken { get; }
        public Token Identifier { get; }
        /// <summary>The braces around the entries, or null when one is missing.</summary>
        public Token Open { get; }
        public Token Close { get; }
        public List<SaveCodeEntry> Entries { get; }

        public SaveCodeContext(MetaComment metaComment, Token globalvar, Token playervar, Token saveCodeToken, Token identifier, Token open, Token close, List<SaveCodeEntry> entries)
        {
            MetaComment = metaComment;
            GlobalVar = globalvar;
            PlayerVar = playervar;
            SaveCodeToken = saveCodeToken;
            Identifier = identifier;
            Open = open;
            Close = close;
            Entries = entries;
        }
    }

    /// <summary>A variable a save code keeps: <c>level(1, 50);</c>, <c>beatBoss;</c>, <c>quests[24];</c> or
    /// <c>levels[10](0, 5);</c>. The count is an array's length; the two numbers are a Number's lowest and highest.</summary>
    public class SaveCodeEntry : Node
    {
        public Token Identifier { get; }
        /// <summary>The length written in [], or null for a value that isn't an array.</summary>
        public IParseExpression Count { get; }
        /// <summary>The lowest and highest values written in (), or null.</summary>
        public IParseExpression Min { get; }
        public IParseExpression Max { get; }

        public SaveCodeEntry(Token identifier, IParseExpression count, IParseExpression min, IParseExpression max)
        {
            Identifier = identifier;
            Count = count;
            Min = min;
            Max = max;
        }
    }

    /// <summary>
    /// A show: <c>show ShieldRing for each player while (EventPlayer().shield > 0) { CreateEffect(...); }</c>. What its
    /// create actions make is there while the condition holds (always, without one), once for the game or once for each
    /// player: the compiler stores the ids, destroys what they name when the condition stops holding or the player
    /// leaves, and makes it again when the condition holds again (Parse/Shows.cs). 'show' is a word, not a keyword: it
    /// means this only at the top of a file, before a name and 'for', 'while' or '{'.
    /// </summary>
    public class ShowContext : Node
    {
        public MetaComment MetaComment { get; }
        public Token ShowToken { get; }
        public Token Identifier { get; }
        /// <summary>'for each player', or null when it is the game's.</summary>
        public Token ForToken { get; }
        public Token EachToken { get; }
        public Token PlayerToken { get; }
        /// <summary>'while' and the condition, or null when it is always shown.</summary>
        public Token WhileToken { get; }
        public IParseExpression Condition { get; }
        public Block Block { get; }

        public ShowContext(MetaComment metaComment, Token showToken, Token identifier, Token forToken, Token eachToken, Token playerToken, Token whileToken, IParseExpression condition, Block block)
        {
            MetaComment = metaComment;
            ShowToken = showToken;
            Identifier = identifier;
            ForToken = forToken;
            EachToken = eachToken;
            PlayerToken = playerToken;
            WhileToken = whileToken;
            Condition = condition;
            Block = block;
        }
    }

    /// <summary>
    /// A test: <c>test "Double works" { assert(Double(4) == 8); }</c>, or <c>test "Burns" for 2 players { ... }</c>. Its
    /// actions run in the fork's emulator when the project compiles, with the project's rules, and assert(...) checks a
    /// value there (Parse/Tests.cs). It is never part of the workshop code. 'test' is a word, not a keyword: it means this
    /// only at the top of a file or in a namespace, before a string.
    /// </summary>
    public class TestContext : Node
    {
        public MetaComment MetaComment { get; }
        public Token TestToken { get; }
        /// <summary>The name: a string.</summary>
        public Token Name { get; }
        /// <summary>'for N players', or null for none.</summary>
        public Token ForToken { get; }
        public Token PlayerCount { get; }
        public Token PlayersToken { get; }
        public Block Block { get; }

        public TestContext(MetaComment metaComment, Token testToken, Token name, Token forToken, Token playerCount, Token playersToken, Block block)
        {
            MetaComment = metaComment;
            TestToken = testToken;
            Name = name;
            ForToken = forToken;
            PlayerCount = playerCount;
            PlayersToken = playersToken;
            Block = block;
        }
    }

    /// <summary>
    /// A state machine: <c>playervar machine Brain { state Idle { ... } state Chase { ... } exit { ... } }</c>. It is
    /// in one state at a time (for each player, with playervar), running that state's actions; going to another state
    /// stops them, runs the exit actions of the state it leaves and starts the new state's. 'machine', 'state' and
    /// 'exit' are words with this meaning only here.
    /// </summary>
    public class MachineContext : Node
    {
        public MetaComment MetaComment { get; }
        public Token GlobalVar { get; }
        public Token PlayerVar { get; }
        public Token MachineToken { get; }
        public Token Identifier { get; }
        public List<MachineStateContext> States { get; }

        public MachineContext(MetaComment metaComment, Token globalvar, Token playervar, Token machineToken, Token identifier, List<MachineStateContext> states)
        {
            MetaComment = metaComment;
            GlobalVar = globalvar;
            PlayerVar = playervar;
            MachineToken = machineToken;
            Identifier = identifier;
            States = states;
        }
    }

    /// <summary>A state of a machine: <c>state Chase { ... }</c>, its actions, then optionally <c>exit { ... }</c>, the
    /// actions that run when the machine leaves it.</summary>
    public class MachineStateContext : Node
    {
        public MetaComment MetaComment { get; }
        public Token StateToken { get; }
        public Token Identifier { get; }
        public Block Block { get; }
        public Token ExitToken { get; }
        public Block ExitBlock { get; }

        public MachineStateContext(MetaComment metaComment, Token stateToken, Token identifier, Block block, Token exitToken, Block exitBlock)
        {
            MetaComment = metaComment;
            StateToken = stateToken;
            Identifier = identifier;
            Block = block;
            ExitToken = exitToken;
            ExitBlock = exitBlock;
        }
    }

    /// <summary>
    /// An interface: <c>interface Damageable : Living { void TakeDamage(Number amount); Number Health(); }</c>, methods
    /// without bodies that classes promise to have (<c>class Zombie : Enemy, Damageable</c>). A variable of the
    /// interface's type holds an object of any class that implements it, and calling one of its methods runs that
    /// class's method. 'interface' is a word with this meaning only at the top of a file.
    /// </summary>
    public class InterfaceContext : Node
    {
        public MetaComment MetaComment { get; }
        public Token InterfaceToken { get; }
        public Token Identifier { get; }
        public Token InheritToken { get; }
        /// <summary>The interfaces this one includes: their methods are its methods too.</summary>
        public List<IParseType> Inheriting { get; }
        public List<InterfaceMethodContext> Methods { get; }

        public InterfaceContext(MetaComment metaComment, Token interfaceToken, Token identifier, Token inheritToken, List<IParseType> inheriting, List<InterfaceMethodContext> methods)
        {
            MetaComment = metaComment;
            InterfaceToken = interfaceToken;
            Identifier = identifier;
            InheritToken = inheritToken;
            Inheriting = inheriting;
            Methods = methods;
        }
    }

    /// <summary>A method of an interface: <c>Number Health();</c>, a return type (or void), a name and parameters, and no
    /// body. Like a method's, a subroutine name after it (<c>"Take Damage"</c>, with globalvar or playervar before it)
    /// compiles calling it once, as a subroutine.</summary>
    public class InterfaceMethodContext : Node
    {
        public MetaComment MetaComment { get; }
        public IParseType Type { get; }
        public Token Identifier { get; }
        public List<VariableDeclaration> Parameters { get; }
        public Token GlobalVar { get; }
        public Token PlayerVar { get; }
        public FunctionSubroutineSyntax Subroutine { get; }

        public InterfaceMethodContext(MetaComment metaComment, IParseType type, Token identifier, List<VariableDeclaration> parameters, Token globalvar, Token playervar, FunctionSubroutineSyntax subroutine)
        {
            MetaComment = metaComment;
            Type = type;
            Identifier = identifier;
            Parameters = parameters;
            GlobalVar = globalvar;
            PlayerVar = playervar;
            Subroutine = subroutine;
        }
    }

    public class ConstructorContext
    {
        public AttributeTokens Attributes { get; }
        public Token ConstructorToken { get; }
        public List<VariableDeclaration> Parameters { get; }
        public Token SubroutineName { get; }
        public Block Block { get; }
        /// <summary>The '#' comment written before it, if any: its documentation.</summary>
        public MetaComment Doc { get; init; }

        public ConstructorContext(AttributeTokens attributes, Token constructorToken, List<VariableDeclaration> parameters, Token subroutineName, Block block)
        {
            Attributes = attributes;
            ConstructorToken = constructorToken;
            Parameters = parameters;
            SubroutineName = subroutineName;
            Block = block;
        }
    }

    /// <summary>
    /// A class's destructor (Destructors.cs): <c>destructor() { ... }</c>, maybe with a subroutine name like a
    /// constructor's. 'delete' runs it. 'destructor' is a word, not a keyword: followed by '(' in a class only.
    /// The parser reads modifiers and parameters so it can say a destructor takes neither.
    /// </summary>
    public class DestructorContext(AttributeTokens attributes, Token destructorToken, List<VariableDeclaration> parameters, Token subroutineName, Block block)
    {
        public AttributeTokens Attributes { get; } = attributes;
        public Token DestructorToken { get; } = destructorToken;
        public List<VariableDeclaration> Parameters { get; } = parameters;
        public Token SubroutineName { get; } = subroutineName;
        public Block Block { get; } = block;
        /// <summary>The '#' comment written before it, if any.</summary>
        public MetaComment Doc { get; init; }
    }

    public class AttributeTokens
    {
        public Token Public { get; set; }
        public Token Private { get; set; }
        public Token Protected { get; set; }
        public Token Static { get; set; }
        public Token Override { get; set; }
        public Token Virtual { get; set; }
        public Token Recursive { get; set; }
        public Token GlobalVar { get; set; }
        public Token PlayerVar { get; set; }
        /// <summary>'teamvar' (TeamVariables.cs): a value for each team, kept in a global variable. A word like 'readonly'.</summary>
        public Token TeamVar { get; set; }
        public Token Ref { get; set; }
        public Token In { get; set; }
        public Token Persist { get; set; }
        // Class modifiers (ClassModifiers.cs). 'abstract', 'sealed' and 'readonly' are words, not keywords: they are
        // modifiers only before what a declaration can go on with, so code that uses them as names still parses.
        public Token Abstract { get; set; }
        public Token Sealed { get; set; }
        public Token Readonly { get; set; }
        public Token Const { get; set; }
        /// <summary>'owned' on a field (Destructors.cs): the entity it holds is destroyed when its object is deleted.
        /// A word like 'readonly'.</summary>
        public Token Owned { get; set; }
        /// <summary>'this' before a function's first parameter: an extension method, called on that value as in
        /// EventPlayer().Heal(50) (ExtensionMethods.cs). Read only in parameter lists, where 'this' starts no expression.</summary>
        public Token This { get; set; }
        public List<Token> AllAttributes { get; } = new List<Token>();
    }

    public class IfCondition(Token disabled, Token ifToken, Token leftParen, IParseExpression expression, Token rightParen, MetaComment comment)
    {
        public Token Disabled { get; } = disabled;
        public Token If { get; } = ifToken;
        public Token LeftParen { get; } = leftParen;
        public IParseExpression Expression { get; } = expression;
        public Token RightParen { get; } = rightParen;
        public MetaComment Comment { get; } = comment;

        public override string ToString() => "if (" + Expression.ToString() + ")";
    }

    public class TypeAliasContext : Node
    {
        public Token NewTypeName;
        public IParseType OtherType;

        public TypeAliasContext(Token newTypeName, IParseType otherType)
        {
            NewTypeName = newTypeName;
            OtherType = otherType;
        }
    }

    public class Import
    {
        public Token File { get; }
        public Token As { get; }
        public Token Identifier { get; }

        public Import(Token file, Token @as, Token identifier)
        {
            File = file;
            As = @as;
            Identifier = identifier;
        }
    }

    public class Hook
    {
        public IParseExpression Variable { get; }
        public IParseExpression Value { get; }

        public Hook(IParseExpression variable, IParseExpression value)
        {
            Variable = variable;
            Value = value;
        }
    }

    // Both expressions and statements
    public class FunctionExpression : Node, IParseExpression, IParseStatement
    {
        public IParseExpression Target { get; }
        public Token LeftParentheses { get; }
        public Token RightParentheses { get; }
        public List<ParameterValue> Parameters { get; }
        public MetaComment Comment { get; set; }

        public FunctionExpression(IParseExpression target, Token leftParentheses, Token rightParentheses, List<ParameterValue> parameters)
        {
            Target = target;
            LeftParentheses = leftParentheses;
            RightParentheses = rightParentheses;
            Parameters = parameters;
            Range = target.Range.Start + rightParentheses.Range.End;
        }

        public override string ToString() => Target.ToString() + "(" + string.Join(", ", Parameters.Select(p => p.ToString())) + ")";
    }

    public class ParameterValue : IListComma
    {
        public Token PickyParameter { get; }
        public IParseExpression Expression { get; }
        public Token NextComma { get; set; }

        public ParameterValue(Token pickyParameter, IParseExpression value)
        {
            PickyParameter = pickyParameter;
            Expression = value;
        }

        public override string ToString() => Expression.ToString();
    }

    public class NewExpression : Node, IParseExpression, IParseStatement
    {
        public IParseType Type { get; }
        public List<ParameterValue> Parameters { get; }
        public MetaComment Comment { get; set; }

        public NewExpression(IParseType type, List<ParameterValue> parameters)
        {
            Type = type;
            Parameters = parameters;
        }

        public override string ToString() => "new " + Type.ToString() + "(" + string.Join(", ", Parameters.Select(p => p.ToString())) + ")";
    }

    // Expressions
    public class BooleanExpression : Node, IParseExpression
    {
        public Token Token { get; }
        public bool Value { get; }

        public BooleanExpression(Token token, bool value)
        {
            Token = token;
            Value = value;
            Range = Token.Range;
        }

        public override string ToString() => Value.ToString();
    }

    public class NumberExpression : Node, IParseExpression, IVanillaExpression
    {
        public double Value { get; }
        /// <summary>Written with a point, as 1.0 or 0.5 (Tags.cs: @Setting makes a real-number setting of those).</summary>
        public bool HasDecimalPoint { get; init; }

        public NumberExpression(double value)
        {
            Value = value;
        }

        public override string ToString() => Value.ToString();
    }

    public class StringExpression : Node, IParseExpression
    {
        public Token Localized { get; }
        public Token Token { get; }
        public List<IParseExpression> Formats { get; }
        public bool ClassicFormatSyntax { get; }

        public StringExpression(Token localized, Token token)
        {
            Localized = localized;
            Token = token;
        }

        public StringExpression(Token localized, Token token, List<IParseExpression> formats) : this(localized, token)
        {
            Formats = formats;
            ClassicFormatSyntax = true;
        }

        public override string ToString() => Token.Text;
    }

    public class InterpolatedStringExpression : Node, IParseExpression
    {
        public Token Tail { get; }
        public List<InterpolatedStringPart> Parts { get; }

        public InterpolatedStringExpression(Token tail, List<InterpolatedStringPart> parts)
        {
            Tail = tail;
            Parts = parts;
        }
    }

    public class InterpolatedStringPart
    {
        public IParseExpression Expression { get; }
        public Token Right { get; }

        public InterpolatedStringPart(IParseExpression expression, Token right)
        {
            Expression = expression;
            Right = right;
        }
    }

    public class Identifier : Node, IParseExpression, ITypeContextHandler
    {
        public Token Token { get; }
        public List<ArrayIndex> Index { get; }
        public List<IParseType> TypeArgs { get; }
        public Token NextToken { get; }

        Token ITypeContextHandler.Identifier => Token;
        int ITypeContextHandler.ArrayCount => 0;
        bool ITypeContextHandler.IsDefault => false;
        bool ITypeContextHandler.Infer => false;

        public Identifier(Token token, List<ArrayIndex> index, List<IParseType> generics, Token nextToken)
        {
            Token = token;
            Index = index;
            TypeArgs = generics;
            NextToken = nextToken;
        }

        public override string ToString() => Token.Text + string.Concat(Index.Select(i => i.ToString()));
    }

    public class ArrayIndex
    {
        public IParseExpression Expression { get; }
        public Token LeftBracket { get; }
        public Token RightBracket { get; }

        public ArrayIndex(IParseExpression expression, Token leftBracket, Token rightBracket)
        {
            Expression = expression;
            LeftBracket = leftBracket;
            RightBracket = rightBracket;
        }

        public override string ToString() => "[" + Expression.ToString() + "]";
    }

    public class ValueInArray : Node, IParseExpression
    {
        public IParseExpression Array { get; }
        public IParseExpression Index { get; }

        public ValueInArray(IParseExpression array, IParseExpression index, DocPos endPosition)
        {
            Array = array;
            Index = index;
            Range = new DocRange(Array.Range.Start, endPosition);
        }

        public override string ToString() => Array.ToString() + "[" + Index.ToString() + "]";
    }

    public class CreateArray : Node, IParseExpression
    {
        public List<IParseExpression> Values { get; }
        public Token LeftBracket { get; }
        public Token RightBracket { get; }

        public CreateArray(List<IParseExpression> values, Token leftBracket, Token rightBracket)
        {
            Values = values;
            LeftBracket = leftBracket;
            RightBracket = rightBracket;
        }
    }

    public class NullExpression : Node, IParseExpression
    {
        public Token Token { get; }

        public NullExpression(Token token)
        {
            Token = token;
            Range = Token.Range;
        }

        public override string ToString() => "null";
    }

    public class ThisExpression : Node, IParseExpression
    {
        public Token Token { get; }

        public ThisExpression(Token token)
        {
            Token = token;
            Range = Token.Range;
        }

        public override string ToString() => "this";
    }

    public class RootExpression : Node, IParseExpression
    {
        public Token Token { get; }

        public RootExpression(Token token)
        {
            Token = token;
            Range = Token.Range;
        }

        public override string ToString() => "root";
    }

    public class ExpressionGroup : Node, IParseExpression
    {
        public IParseExpression Expression { get; }
        public Token Left { get; }
        public Token Right { get; }

        public ExpressionGroup(IParseExpression expression, Token left, Token right)
        {
            Expression = expression;
            Left = left;
            Right = right;
        }
    }

    /// <summary>A tuple value: <c>(5, EventPlayer())</c>, or with names, <c>(health: 5, at: EventPlayer())</c> (Tuples.cs).</summary>
    public class TupleExpression : Node, IParseExpression
    {
        public List<TupleValueSyntax> Values { get; }
        public Token Left { get; }
        public Token Right { get; }

        public TupleExpression(List<TupleValueSyntax> values, Token left, Token right)
        {
            Values = values;
            Left = left;
            Right = right;
        }
    }

    /// <summary>One value of a tuple value, maybe with a name: <c>health: 5</c>.</summary>
    public class TupleValueSyntax : Node
    {
        public Token Name { get; }
        public IParseExpression Value { get; }

        public TupleValueSyntax(Token name, IParseExpression value)
        {
            Name = name;
            Value = value;
        }
    }

    public class TypeCast : Node, IParseExpression
    {
        public IParseType Type { get; }
        public IParseExpression Expression { get; }

        public TypeCast(IParseType type, IParseExpression expression)
        {
            Type = type;
            Expression = expression;
        }

        public override string ToString() => "<" + Type.ToString() + ">" + Expression.ToString();
    }

    public class LambdaExpression : Node, IParseExpression
    {
        public List<LambdaParameter> Parameters { get; }
        public Token Arrow { get; }
        public IParseStatement Statement { get; }

        public LambdaExpression(List<LambdaParameter> parameters, Token arrow, IParseStatement statement)
        {
            Parameters = parameters;
            Arrow = arrow;
            Statement = statement;
        }
    }

    public class LambdaParameter : Node
    {
        public IParseType Type { get; }
        public Token Identifier { get; }

        public LambdaParameter(IParseType type, Token identifier)
        {
            Type = type;
            Identifier = identifier;
        }

        public LambdaParameter(Token identifier)
        {
            Identifier = identifier;
        }
    }

    public class AsyncContext : Node, IParseExpression
    {
        public Token AsyncToken { get; }
        public Token IgnoreIfRunning { get; }
        public IParseExpression Expression { get; }

        public AsyncContext(Token asyncToken, Token ignoreIfRunning, IParseExpression expression)
        {
            AsyncToken = asyncToken;
            IgnoreIfRunning = ignoreIfRunning;
            Expression = expression;
        }
    }

    public class StructDeclarationContext : Node, IParseExpression
    {
        public List<StructDeclarationVariableContext> Values { get; }
        public Token ClosingBracket { get; }
        public Token Single { get; }

        public StructDeclarationContext(List<StructDeclarationVariableContext> values, Token closingBracket, Token single)
        {
            Values = values;
            ClosingBracket = closingBracket;
            Single = single;
        }
    }

    public class StructDeclarationVariableContext : Node
    {
        public IParseType Type { get; }
        public Token Identifier { get; }
        public IParseExpression Value { get; }

        public Token SpreadToken { get; }
        public IParseExpression SpreadValue { get; }

        public StructDeclarationVariableContext(IParseType type, Token identifier, IParseExpression value)
        {
            Type = type;
            Identifier = identifier;
            Value = value;
        }

        public StructDeclarationVariableContext(Token spreadToken, IParseExpression spreadValue)
        {
            SpreadToken = spreadToken;
            SpreadValue = spreadValue;
        }
    }

    public class ImportJsonSyntax : Node, IParseExpression
    {
        public Token File { get; }

        public ImportJsonSyntax(Token file)
        {
            File = file;
        }
    }

    // Statements
    public class ExpressionStatement : Node, IParseStatement
    {
        public IParseExpression Expression { get; }
        public Token ActionComment { get; }
        public MetaComment Comment { get; set; }

        public ExpressionStatement(IParseExpression expression, Token actionComment)
        {
            Expression = expression;
            ActionComment = actionComment;
            Range = expression.Range;
        }

        public override string ToString() => Expression.ToString();
    }

    public class Block : Node, IParseStatement
    {
        public List<IParseStatement> Statements { get; }
        public MetaComment Comment { get; set; }
        public MetaComment EndComment { get; set; }

        public Block(List<IParseStatement> statements, MetaComment endComment)
        {
            EndComment = endComment;
            Statements = statements;
        }

        public override string ToString() => "block [" + Statements.Count + " statements]";
    }

    public class Assignment : Node, IParseStatement
    {
        public IParseExpression VariableExpression { get; }
        public Token AssignmentToken { get; }
        public IParseExpression Value { get; }
        public Token ActionComment { get; }
        public MetaComment Comment { get; set; }

        public Assignment(IParseExpression variableExpression, Token assignmentToken, IParseExpression value, Token actionComment)
        {
            VariableExpression = variableExpression;
            AssignmentToken = assignmentToken;
            Value = value;
            ActionComment = actionComment;
        }

        public override string ToString() => VariableExpression.ToString() + " " + AssignmentToken.Text + " " + Value.ToString();
    }

    /// <summary>A tuple taken apart into variables (Destructuring.cs): <c>(x, y) = (y, x);</c>,
    /// <c>(Number health, Vector at) = Find();</c>, <c>define (health, at) = Find();</c>.</summary>
    public class Destructuring : Node, IParseStatement
    {
        /// <summary>'define' before the parentheses: every name in them is a new variable, its type the value's.</summary>
        public Token Define { get; }
        public DestructuringPattern Pattern { get; }
        public Token AssignmentToken { get; }
        public IParseExpression Value { get; }
        public MetaComment Comment { get; set; }

        public Destructuring(Token define, DestructuringPattern pattern, Token assignmentToken, IParseExpression value)
        {
            Define = define;
            Pattern = pattern;
            AssignmentToken = assignmentToken;
            Value = value;
        }
    }

    /// <summary>The parentheses a tuple is taken apart into: where each of its values goes.</summary>
    public class DestructuringPattern : Node
    {
        public Token Left { get; }
        public List<DestructuringElement> Elements { get; }
        public Token Right { get; }

        public DestructuringPattern(Token left, List<DestructuringElement> elements, Token right)
        {
            Left = left;
            Elements = elements;
            Right = right;
        }
    }

    /// <summary>Where one value of a tuple goes: a new variable (<c>Number health</c>, or a name after 'define ('),
    /// a variable that exists (<c>x</c>, <c>zombie.hp</c>, <c>list[i]</c>), <c>_</c> to skip it (<c>Number _</c> checks its
    /// type), or parentheses taking it apart in turn.</summary>
    public class DestructuringElement : Node
    {
        /// <summary>A new variable's type, or a skipped value's; null for a name after 'define ('.</summary>
        public IParseType Type { get; }
        /// <summary>A new variable's name, or '_'.</summary>
        public Token Name { get; }
        /// <summary>A variable that exists.</summary>
        public IParseExpression Expression { get; }
        public DestructuringPattern Nested { get; }

        public DestructuringElement(IParseType type, Token name, IParseExpression expression, DestructuringPattern nested)
        {
            Type = type;
            Name = name;
            Expression = expression;
            Nested = nested;
        }

        /// <summary>'_' or 'Number _': the value is skipped.</summary>
        public bool IsSkip => Name?.Text == "_";
    }

    public class Return : Node, IParseStatement
    {
        public Token Token { get; }
        public IParseExpression Expression { get; }
        public MetaComment Comment { get; set; }

        public Return(Token token, IParseExpression expression)
        {
            Token = token;
            Expression = expression;
        }

        public override string ToString() => "return " + Expression.ToString();
    }

    public class Continue : Node, IParseStatement
    {
        public MetaComment Comment { get; set; }
        public override string ToString() => "continue";
    }

    public class Break : Node, IParseStatement
    {
        public MetaComment Comment { get; set; }
        public override string ToString() => "break";
    }

    public class If : Node, IParseStatement
    {
        public IParseExpression Expression { get; }
        public IParseStatement Statement { get; }
        public List<ElseIf> ElseIfs { get; }
        public Else Else { get; }
        public MetaComment Comment { get; set; }

        public If(IParseExpression expression, IParseStatement statement, List<ElseIf> elseIfs, Else els)
        {
            Expression = expression;
            Statement = statement;
            ElseIfs = elseIfs;
            Else = els;
        }
    }

    // ElseIf inherits 'IParseStatement' in the case of an 'else if' without an 'if'.
    public class ElseIf : Node, IParseStatement
    {
        public IParseExpression Expression { get; }
        public IParseStatement Statement { get; }
        public MetaComment Comment { get; set; }

        public ElseIf(IParseExpression expression, IParseStatement statement, MetaComment comment)
        {
            Expression = expression;
            Statement = statement;
            Comment = comment;
        }
    }

    // Else inherits 'IParseStatement' in the case of an 'else' without an 'if' or 'else if'.
    public class Else : Node, IParseStatement
    {
        public IParseStatement Statement { get; }
        public MetaComment Comment { get; set; }

        public Else(IParseStatement statement, MetaComment comment)
        {
            Statement = statement;
            Comment = comment;
        }
    }

    public class Switch : Node, IParseStatement
    {
        public IParseExpression Expression { get; }
        public List<IParseStatement> Statements { get; }
        public MetaComment Comment { get; set; }

        public Switch(IParseExpression expression, List<IParseStatement> statements)
        {
            Expression = expression;
            Statements = statements;
        }
    }

    public class SwitchCase : Node, IParseStatement
    {
        public Token Token { get; }
        public IParseExpression Value { get; }
        public bool IsDefault { get; }
        public MetaComment Comment { get; set; }
        /// <summary>The 'when' of <c>case Circle(radius) when radius > 5:</c>, or null (SwitchPatterns.cs).</summary>
        public Token When { get; }
        /// <summary>The condition after 'when', or null.</summary>
        public IParseExpression Guard { get; }

        public SwitchCase(Token caseToken, IParseExpression value, Token when = null, IParseExpression guard = null)
        {
            Token = caseToken;
            Value = value;
            IsDefault = false;
            When = when;
            Guard = guard;
        }

        public SwitchCase(Token defaultToken)
        {
            Token = defaultToken;
            IsDefault = true;
        }
    }

    /// <summary>
    /// A loop's or a work queue's pace, so its work is spread over ticks (Parse/WorkSpread.cs): <c>4 per tick</c> waits a
    /// tick after every 4, <c>1 every 0.5</c> waits half a second after each. Written after a loop's head
    /// (<c>foreach (Player player in AllPlayers()) 4 per tick { ... }</c>) or a work queue's values.
    /// </summary>
    public class LoopPace : Node
    {
        /// <summary>How many go between waits.</summary>
        public IParseExpression Count { get; }
        /// <summary>'per', followed by 'tick' (null when it is missing): a wait of a tick. Null with 'every'.</summary>
        public Token PerToken { get; }
        public Token TickToken { get; }
        /// <summary>'every', followed by the seconds each wait lasts. Null with 'per tick'.</summary>
        public Token EveryToken { get; }
        public IParseExpression Seconds { get; }

        public LoopPace(IParseExpression count, Token perToken, Token tickToken, Token everyToken, IParseExpression seconds)
        {
            Count = count;
            PerToken = perToken;
            TickToken = tickToken;
            EveryToken = everyToken;
            Seconds = seconds;
        }
    }

    public class For : Node, IParseStatement
    {
        public IParseStatement Initializer { get; }
        public IParseExpression Condition { get; }
        public IParseStatement Iterator { get; }
        public IParseStatement Block { get; }
        public Token InitializerSemicolon { get; }
        public MetaComment Comment { get; set; }
        /// <summary>4 per tick or 1 every 0.5 after its head, or null (Parse/WorkSpread.cs).</summary>
        public LoopPace Pace { get; init; }

        public For(IParseStatement initializer, IParseExpression condition, IParseStatement iterator, IParseStatement block, Token initializerSemicolon)
        {
            Initializer = initializer;
            Condition = condition;
            Iterator = iterator;
            Block = block;
            InitializerSemicolon = initializerSemicolon;
        }
    }

    public class While : Node, IParseStatement
    {
        public IParseExpression Condition { get; }
        public IParseStatement Statement { get; }
        public MetaComment Comment { get; set; }
        /// <summary>4 per tick or 1 every 0.5 after its head, or null (Parse/WorkSpread.cs).</summary>
        public LoopPace Pace { get; init; }

        public While(IParseExpression condition, IParseStatement statement)
        {
            Condition = condition;
            Statement = statement;
        }
    }

    public class Foreach : Node, IParseStatement
    {
        public IParseType Type { get; }
        public Token Identifier { get; }
        public IParseExpression Expression { get; }
        public IParseStatement Statement { get; }
        public MetaComment Comment { get; set; }
        public Token Extended { get; set; }
        /// <summary>Each value taken apart in place of a variable: foreach ((Number id, Vector at) in pairs) (Destructuring.cs).</summary>
        public DestructuringPattern Pattern { get; set; }
        /// <summary>'define' before the pattern: foreach (define (id, at) in pairs).</summary>
        public Token PatternDefine { get; set; }
        /// <summary>4 per tick or 1 every 0.5 after its head, or null (Parse/WorkSpread.cs).</summary>
        public LoopPace Pace { get; init; }

        public Foreach(IParseType type, Token identifier, IParseExpression expression, IParseStatement statement, Token extended)
        {
            Type = type;
            Identifier = identifier;
            Expression = expression;
            Statement = statement;
            Extended = extended;
        }
    }

    public class VariableDeclaration : Node, IParseStatement, IDeclaration
    {
        public AttributeTokens Attributes { get; }
        public IParseType Type { get; }
        public Token Identifier { get; }
        public IParseExpression InitialValue { get; }
        public Token Extended { get; }
        public Token ID { get; }
        public Token MacroSymbol { get; }
        public Token StartToken { get; }
        public Token EndToken { get; }
        public MetaComment Comment { get; set; }
        public TargetWorkshopVariable? Target { get; }
        /// <summary>A property's get and set (<c>Type Name { get: value; set { ... } }</c>), or null for a variable or a
        /// macro. A property is a macro of its get's value (InitialValue, after MacroSymbol), with a set.</summary>
        public PropertySyntax Property { get; init; }
        /// <summary>A record's value as a field: it can't be assigned (a changed copy is made with 'with').</summary>
        public bool RecordField { get; init; }
        /// <summary>The tags before the declaration: @Setting(...), @Hud, @Inspect (Tags.cs).</summary>
        public List<TagSyntax> Tags { get; init; } = new();

        public VariableDeclaration(
            AttributeTokens attributes,
            IParseType type,
            Token identifier,
            IParseExpression initialValue,
            Token ext,
            Token id,
            Token macroSymbol,
            Token startToken,
            Token endToken,
            MetaComment metaComment,
            TargetWorkshopVariable? target)
        {
            Attributes = attributes;
            Type = type;
            Identifier = identifier;
            InitialValue = initialValue;
            Extended = ext;
            ID = id;
            MacroSymbol = macroSymbol;
            StartToken = startToken;
            EndToken = endToken;
            Comment = metaComment;
            Target = target;
        }
    }

    /// <summary>
    /// A property's body: <c>{ get: value; [public|protected|private] set [globalvar|playervar] ["Subroutine"] { ... } }</c>.
    /// The get's value is read like a macro's. The set runs when the property is assigned (=, +=, ++...), with the new
    /// value as <c>value</c>: the parser makes it a method, <c>void Name(Type value) { ... }</c> (Setter), that is not
    /// in any scope, so code can't call it by name.
    /// </summary>
    public class PropertySyntax
    {
        public Token OpenBrace { get; set; }
        public Token CloseBrace { get; set; }
        /// <summary>The word 'get', or null when the property has none (an error).</summary>
        public Token Get { get; set; }
        public Token GetColon { get; set; }
        public IParseExpression GetValue { get; set; }
        /// <summary>The token after the get's value: where its completion stops.</summary>
        public Token GetEnd { get; set; }
        /// <summary>The word 'set', or null when the property has none: then it can't be assigned.</summary>
        public Token Set { get; set; }
        /// <summary>Who can assign the property, when the set says (<c>private set</c>); else the property's own access.</summary>
        public AttributeTokens SetAttributes { get; set; }
        public Block SetBlock { get; set; }
        /// <summary>The set as a method: <c>void Name(Type value) { ... }</c>, with the set's subroutine if it has one.</summary>
        public FunctionContext Setter { get; set; }
    }

    public record struct TargetWorkshopVariable(DocRange Range, List<StackTarget> Targets);

    public record struct StackTarget(Token Target, List<SpreadOrExpression> Indexer);

    public record struct SpreadOrExpression(Token Spread, IParseExpression Expression);

    public class MacroVarDeclaration : Node, IDeclaration
    {
        public AttributeTokens Attributes { get; }
        public IParseType Type { get; }
        public Token Identifier { get; }
        public IParseExpression Value { get; }

        public MacroVarDeclaration(AttributeTokens attributes, IParseType type, Token identifier, IParseExpression value)
        {
            Attributes = attributes;
            Type = type;
            Identifier = identifier;
            Value = value;
        }
    }

    /// <summary>
    /// A changed copy of a struct or record: <c>stats with { Hp = 50, Speed: 2 }</c>. The changes are a struct
    /// literal's values; the fields they don't name come from Source, as with <c>{Hp: 50, ..stats}</c>.
    /// </summary>
    public class WithExpression : Node, IParseExpression
    {
        public IParseExpression Source { get; }
        public Token WithToken { get; }
        public StructDeclarationContext Changes { get; }

        public WithExpression(IParseExpression source, Token withToken, StructDeclarationContext changes)
        {
            Source = source;
            WithToken = withToken;
            Changes = changes;
        }
    }

    /// <summary>
    /// A switch expression: <c>part switch { BossPart.Cannon => 10, BossPart.Shield or BossPart.Core => 20, _ => 0 }</c>.
    /// The first arm whose value matches gives its result; '_' matches anything.
    /// </summary>
    public class SwitchExpression : Node, IParseExpression
    {
        public IParseExpression Value { get; }
        public Token SwitchToken { get; }
        public List<SwitchArm> Arms { get; }
        public Token CloseBrace { get; }

        public SwitchExpression(IParseExpression value, Token switchToken, List<SwitchArm> arms, Token closeBrace)
        {
            Value = value;
            SwitchToken = switchToken;
            Arms = arms;
            CloseBrace = closeBrace;
        }
    }

    /// <summary>An arm of a switch expression: <c>A or B => result</c>, <c>Circle(radius) when radius > 5 => result</c>,
    /// or <c>_ => result</c>.</summary>
    public class SwitchArm : Node
    {
        /// <summary>The values it matches ('or' between them): none for '_', which matches anything.</summary>
        public List<IParseExpression> Patterns { get; }
        /// <summary>The '_', or null.</summary>
        public Token Discard { get; }
        /// <summary>The 'when', or null (SwitchPatterns.cs).</summary>
        public Token When { get; }
        /// <summary>The condition after 'when', which must be true too for the arm to be chosen; or null.</summary>
        public IParseExpression Guard { get; }
        public Token Arrow { get; }
        public IParseExpression Result { get; }

        public SwitchArm(List<IParseExpression> patterns, Token discard, Token when, IParseExpression guard, Token arrow, IParseExpression result)
        {
            Patterns = patterns;
            Discard = discard;
            When = when;
            Guard = guard;
            Arrow = arrow;
            Result = result;
        }
    }

    /// <summary>A tag before a declaration: <c>@Name</c> or <c>@Name(values)</c>, such as
    /// <c>@Setting("Zombies", "Starting wave", min: 1, max: 50)</c> (Tags.cs).</summary>
    public class TagSyntax : Node
    {
        public Token At { get; }
        public Token Name { get; }
        /// <summary>The values in its parentheses, or null without parentheses.</summary>
        public List<ParameterValue> Values { get; }

        public TagSyntax(Token at, Token name, List<ParameterValue> values)
        {
            At = at;
            Name = name;
            Values = values;
        }
    }

    /// <summary>A value said not to be null: <c>target!</c>. Only the compiler's null checks see it.</summary>
    public class NonNullExpression : Node, IParseExpression
    {
        public IParseExpression Value { get; }
        public Token Bang { get; }

        public NonNullExpression(IParseExpression value, Token bang)
        {
            Value = value;
            Bang = bang;
        }
    }

    public class Increment : Node, IParseStatement
    {
        public IParseExpression VariableExpression { get; }
        public bool Decrement { get; }
        public MetaComment Comment { get; set; }

        public Increment(IParseExpression variableExpression, bool decrement)
        {
            VariableExpression = variableExpression;
            Decrement = decrement;
        }

        public override string ToString() => VariableExpression.ToString() + (Decrement ? "--" : "++");
    }

    public class Delete : Node, IParseStatement
    {
        public Token DeleteToken { get; }
        public IParseExpression Deleting { get; }
        public MetaComment Comment { get; set; }

        public Delete(Token deleteToken, IParseExpression deleting)
        {
            DeleteToken = deleteToken;
            Deleting = deleting;
        }
    }

    public class MetaComment : Node
    {
        public List<Token> Comments { get; }

        public MetaComment(List<Token> comments)
        {
            Comments = comments;
        }

        public string GetContents()
        {
            string result = string.Empty;
            bool addNewline = false;
            foreach (var comment in Comments)
            {
                if (addNewline) result += '\n';
                // Substring(1) skips the first #
                result += comment.Text.Substring(1).Trim();
                addNewline = true;
            }
            return result;
        }

        public IEnumerable<string> GetLines()
        {
            foreach (var comment in Comments)
            {
                string value = comment.Text.Substring(1);

                if (value.Length > 0 && char.IsWhiteSpace(value.First()))
                    yield return value.Substring(1);
                else
                    yield return value;
            }
        }
    }

    // Errors
    public class MissingElement : Node, IParseExpression, IParseStatement
    {
        public MetaComment Comment { get; set; }

        public MissingElement(DocRange range)
        {
            Range = range;
        }
    }
}

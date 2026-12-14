"""Mutation check for operators of structs (#15): breaks one line of the compiler at a time, builds the tests, runs
OperatorsTest (with RecordsTest, SwitchesTest, PropertiesTest and NullSafetyTest, for a record's ==, a switch's
patterns, a property's += and ! on other values) and reports whether the tests caught it. The files are put back after
each, and at the end.
Usage: python3 mutate_operators.py [number...]   (--check: only say whether each line is there once)

Left out as they change nothing a program can see: an override, virtual, recursive, abstract, sealed or ref operator
taking that modifier anyway (each is an error on an operator already, so no such program compiles); an operator with
'this' counting as an extension method (also an error already); the access an operator is given, public whatever is
written (nothing reads it: an operator is called where it is used, and the editor shows the words written); an operator
kept out of its struct's scope (a struct adds only its methods, which have no operators, and an operator in a class is
an error); -value's operator having to take the struct (a one-value operator that doesn't is an error); the return after
"An operator goes in the struct or record..." (without it the code doesn't build: the struct is unassigned); the 'break'
after the first duplicate found (a third alike would only say so twice); BinaryOperation.SameAs comparing the operators
too (the same method is always the same operator); StructOperations asking for the struct's meta first, keeping its
operators only once the meta is done, and MetaDone itself (expressions, which ask for operators, are read after every
type's meta: the check is for safety, and keeping them is for speed); the ( after the symbol in IsOperatorName (only
code with errors, such as "Vec2 operator + ;", reads otherwise); the type arguments the call is given (operators take
none); and ElementName and ObjectStackName (only a subroutine is named by the first, only a recursive method has an
object stack, and an operator can't be either). The editor's export (UiSyntax: operator, operatorR, macroValueR) and its
pages, dialog, picker and wording are checked by the browser test, test_operators.py. RenameHandler's refusal to rename
an operator needs a running language server, so no test checks it."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = ('FullyQualifiedName~OperatorsTest|FullyQualifiedName~RecordsTest|FullyQualifiedName~SwitchesTest'
          '|FullyQualifiedName~PropertiesTest|FullyQualifiedName~NullSafetyTest')

P = 'Compiler/Parse/Parser.cs'
M = 'Parse/Functions/User/DefinedMethod.cs'
O = 'Parse/OperatorOverloads.cs'
E = 'Parse/Expression.cs'
A = 'Parse/OperatorAction.cs'
S = 'Parse/Variables/Semantics/SetVariable.cs'
PR = 'Parse/Properties/Properties.cs'
W = 'Parse/SwitchExpressions.cs'
SP = 'Parse/Types/Structs/User/DefinedStructProvider.cs'
SI = 'Parse/Types/Structs/User/DefinedStructInstance.cs'
U = 'Parse/Functions/Builder/User/UserFunctionController.cs'
PI = 'Parse/ParseInfo.cs'
V = 'Parse/Variables/User/Var.cs'

MUTATIONS = [
    # Reading the code (Parser.cs).
    ('an operator is never read as one', P,
     'if (IsOperatorName())', 'if (false)'),
    ("a declaration's lookahead doesn't see an operator", P,
     'if (functionDeclaration && typeParse.LookaheadValid && IsOperatorName())', 'if (false)'),
    ("! is not an operator's symbol", P,
     'TokenType.GreaterThanOrEqual or TokenType.Exclamation or TokenType.And or', 'TokenType.GreaterThanOrEqual or TokenType.And or'),
    ("the symbols an operator can't be are not read as one", P,
     'TokenType.Exclamation or TokenType.And or TokenType.Or or TokenType.PlusPlus or', 'TokenType.Exclamation or'),
    ('tags on an operator say nothing', P,
     'AddError(IParserError.New(tag.Name?.Range ?? tag.At.Range, $"Tags go on variables: @{tag.Name?.Text} can\'t be on an operator"));', '{ }'),
    ('an operator with a value is not an operator', P,
     'parameters, colon, value, endToken, metaComment) { OperatorWord = operatorWord });', 'parameters, colon, value, endToken, metaComment));'),
    ('an operator with a block is not an operator', P,
     'parameters, block, null, null, null, metaComment) { OperatorWord = operatorWord });', 'parameters, block, null, null, null, metaComment));'),
    ('an operator with no body is not an operator', P,
     '{ Semicolon = semicolon, OperatorWord = operatorWord }', '{ Semicolon = semicolon }'),

    # The method an operator is (DefinedMethod.cs).
    ('an operator is not static', M,
     'Static = attributes.IsStatic || isOperator;', 'Static = attributes.IsStatic;'),
    ("'this' is refused as for extension methods", M,
     'thisRefused: isOperator ? OperatorOverloads.ThisRefused : ExtensionMethods.Refusal(Name, containingType));',
     'thisRefused: ExtensionMethods.Refusal(Name, containingType));'),
    ("an operator's declaration is not checked", M,
     'OperatorOverloads.CheckDeclaration(parseInfo, this, containingType);', '{ }'),
    ('an operator has nothing where it is declared', M,
     'OperatorOverloads.OnDeclared(parseInfo, this);', '{ }'),
    ("a void operator also says 'Inline functions cannot be void'", M,
     'if (!IsOperator)\n                        parseInfo.Error("Inline functions cannot be void", Context.Identifier);',
     'parseInfo.Error("Inline functions cannot be void", Context.Identifier);'),
    ("the label has no 'operator'", M,
     'IsOperator ? "operator " + Name : Name', 'Name'),
    ('the workshop name is the operator itself', M,
     'public string WorkshopName => IsOperator ? OperatorOverloads.WorkshopName(this) : Name;', 'public string WorkshopName => Name;'),
    ('returnValue_ is named by the operator itself', U,
     '"returnValue_" + _function.Provider.WorkshopName', '"returnValue_" + _function.Provider.Name'),

    # Which operators, and their names (OperatorOverloads.cs).
    ('+ is subtraction', O,
     '["+"] = TypeOperator.Add,', '["+"] = TypeOperator.Subtract,'),
    ('< is >', O,
     '["<"] = TypeOperator.LessThan,', '["<"] = TypeOperator.GreaterThan,'),
    ("+'s workshop word is Plus", O,
     '[TypeOperator.Add] = "Add",', '[TypeOperator.Add] = "Plus",'),
    ('a one-value operator is also a two-value one', O,
     'method.ParameterProviders.Length == 2 && binaryOperators.TryGetValue(method.Name, out var op) ? op : null;',
     'binaryOperators.TryGetValue(method.Name, out var op) ? op : null;'),
    ('a two-value operator is also a one-value one', O,
     'method.ParameterProviders.Length != 1 ? null : method.Name switch', 'method.Name switch'),
    ("-value's workshop word is Not", O,
     '(unary == UnaryTypeOperator.Minus ? "Negate" : "Not")', '"Not"'),
    ('a one-value operator is described with its type first', O,
     'return types.Length == 1 ? method.Name + types[0] :', 'return types.Length == 1 ? types[0] + method.Name :'),
    ('two values are described without spaces', O,
     'string.Join(" " + method.Name + " ", types);', 'string.Join(method.Name, types);'),

    # Checking a declaration.
    ("'operator' is not a keyword", O,
     'parseInfo.Script.AddToken(context.OperatorWord.Range, SemanticTokenType.Keyword);', '{ }'),
    ("a class's operator gets the top level's message", O,
     'parseInfo.Error(containingType is null', 'parseInfo.Error(containingType is not null'),
    ('! is refused', O,
     'if (!binaryOperators.ContainsKey(op) && op != "!")', 'if (!binaryOperators.ContainsKey(op))'),
    ('|| gets the plain message', O,
     'op is "&&" or "||"', 'op is "&&"'),
    ('! may take two values', O,
     'if (op == "!" && count != 1)', 'if (op == "!" && count > 2)'),
    ('- may take three values', O,
     'count is not (1 or 2))', 'count is not (1 or 2 or 3))'),
    ('+ may take one value', O,
     'else if (op != "-" && op != "!" && count != 2)', 'else if (op != "-" && op != "!" && count > 2)'),
    ('no value need be the struct', O,
     'else if (!method.ParameterTypes.Any(type => IsStructOf(type, structType)))', 'else if (false)'),
    ('any struct counts as the struct', O,
     'type is DefinedStructInstance instance && instance.Provider == structType;', 'type is DefinedStructInstance;'),
    ("a record's operator says struct", O,
     'the {(structType.IsRecord ? "record" : "struct")} it is in', 'the struct it is in'),
    ('a value may have a default', O,
     'if (method.ParameterProviders[i].DefaultValue is not null)', 'if (false)'),
    ('a value may be ref', O,
     'if (parameter.Attributes?.Ref is not null)', 'if (false)'),
    ('a void operator is fine', O,
     'if (context.Type is null || context.Type.IsVoid)', 'if (context.Type is null)'),
    ('an operator may be private', O,
     'foreach (var word in new[] { attributes.Private, attributes.Protected })', 'foreach (var word in new[] { attributes.Protected })'),
    ('an operator may be virtual', O,
     'new[] { attributes.Virtual, attributes.Override, attributes.Abstract, attributes.Sealed }',
     'new[] { attributes.Override, attributes.Abstract, attributes.Sealed }'),
    ('an operator may be recursive', O,
     'if (attributes.Recursive is not null)', 'if (false)'),
    ('an operator may be ref', O,
     'if (attributes.Ref is not null)', 'if (false)'),
    ('an operator needs no body', O,
     'if (context.Block is null && context.MacroValue is null)', 'if (false)'),
    ('no hover where it is declared', O,
     'parseInfo.Script.AddHover(range, method.GetLabel(parseInfo.TranslateInfo, LabelInfo.Hover));', '{ }'),
    ('no code lens where it is declared', O,
     'parseInfo.Script.AddCodeLensRange(new ReferenceCodeLensRange(method, parseInfo, CodeLensSourceType.Function, range));', '{ }'),
    ('its declaration is not linked to its uses', O,
     'parseInfo.Script.Elements.AddDeclarationCall(method, new DeclarationCall(range, true));', '{ }'),
    ('a one-value - and a two-value - are alike', O,
     '&& operators[i].ParameterTypes.Length == operators[j].ParameterTypes.Length', ''),
    ('two operators with the same symbol and count are alike', O,
     'pair.First is not null && pair.Second is not null && pair.First.Is(pair.Second)', 'pair.First is not null && pair.Second is not null'),

    # Finding the operator for a use.
    ("the right side's struct is not looked at", O,
     'var fromRight = rightOperations.FindBinary(op, left, right);', 'BinaryOperation? fromRight = null;'),
    ("both sides' operators are fine", O,
     'if (!leftOperation.SameAs(fromRight))', 'if (false)'),
    ("what every value has comes before a struct's own", O,
     'return fromRight;', 'return fromLeft ?? fromRight;'),
    ("+= doesn't look at the value's struct", O,
     'return method is not null && valueOperations.Gives(method, variableType) ? new CompoundAssignment(new OperatorCall(method), op, valueType) : null;',
     'return null;'),
    ("+= takes what the value's struct gives, whatever it is", O,
     'return method is not null && valueOperations.Gives(method, variableType) ?', 'return method is not null ?'),
    ('%= is /=', O,
     'AssignmentOperator.ModuloEqual => TypeOperator.Modulo,', 'AssignmentOperator.ModuloEqual => TypeOperator.Divide,'),
    ('^= has no operator', O,
     'AssignmentOperator.PowEqual => TypeOperator.Pow,', ''),
    ('/= has no operator', O,
     'AssignmentOperator.DivideEqual => TypeOperator.Divide,', ''),
    ('the symbol in messages is a word', O,
     'static string Symbol(TypeOperator op) => binaryOperators.First(pair => pair.Value == op).Key;', 'static string Symbol(TypeOperator op) => op.ToString();'),
    ('what an operator gives fits anything', O,
     'is { } result && result.Implements(type);', 'is { };'),
    ('the right side need not fit', O,
     '&& left.Implements(ParameterType(method, 0)) && right.Implements(ParameterType(method, 1)));', '&& left.Implements(ParameterType(method, 0)));'),
    ('the left side need not fit', O,
     '&& left.Implements(ParameterType(method, 0)) && right.Implements(ParameterType(method, 1)));', '&& right.Implements(ParameterType(method, 1)));'),
    ('!= is not made from ==', O,
     'if (op is TypeOperator.Equal or TypeOperator.NotEqual', 'if (op is TypeOperator.Equal'),
    ('!= is made from !=', O,
     'Match(op == TypeOperator.Equal ? TypeOperator.NotEqual : TypeOperator.Equal, left, right)', 'Match(op, left, right)'),
    ("an opposite that isn't a Boolean is made too", O,
     '&& opposite.CodeType?.GetCodeType(DeltinScript) is { } oppositeType && CodeTypeHelpers.IsCompatibleWithAny(oppositeType))', ')'),
    ('!= gives what == gives', O,
     'DeltinScript.Types.Boolean(), true);', 'DeltinScript.Types.Boolean(), false);'),
    ('the struct finds no operator with itself on the left', O,
     '(right is null ? null : FindBinary(op, instance, right)) ?? base.GetOperation(op, right);', 'base.GetOperation(op, right);'),
    ("a record's own == comes after the one it has", O,
     '(right is null ? null : FindBinary(op, instance, right)) ?? base.GetOperation(op, right);',
     'base.GetOperation(op, right) ?? (right is null ? null : FindBinary(op, instance, right));'),
    ("= is not every struct's", O,
     'if (base.GetOperation(op, value) is { } assignment)', 'if (false && base.GetOperation(op, value) is { } assignment)'),
    ('+= takes any operator for its value', O,
     'Match(binary, instance, value) is { } method && Gives(method, instance))', 'Match(binary, instance, value) is { } method)'),

    # A use of an operator.
    ("an operator's use is not a call", O,
     'method.Call(parseInfo, range);', '{ }'),
    ('no hover where it is used', O,
     'parseInfo.Script.AddHover(range, Provider.GetLabel(parseInfo.TranslateInfo, LabelInfo.Hover));', '{ }'),
    ('what it uses is not passed on', O,
     'parseInfo.RestrictedCallHandler.AddRestrictedCall(new RestrictedCall(type, parseInfo.GetLocation(range), Restricted(provider, type), true));', '{ }'),
    ('the two messages are swapped', O,
     '=> type is RestrictedCallType.Action', '=> type is not RestrictedCallType.Action'),
    ('every operator is the same', O,
     'public bool SameAs(OperatorCall other) => other.Provider == Provider;', 'public bool SameAs(OperatorCall other) => true;'),
    ('no operator is the same as itself', O,
     'public bool SameAs(OperatorCall other) => other.Provider == Provider;', 'public bool SameAs(OperatorCall other) => false;'),
    ('left op right is not checked where used', O,
     'public void Validate(ParseInfo parseInfo, DocRange range, IExpression left, IExpression right) => call.Validate(parseInfo, range);',
     'public void Validate(ParseInfo parseInfo, DocRange range, IExpression left, IExpression right) { }'),
    ('!= gives what == gives, again', O,
     'return opposite ? Element.Not(result) : result;', 'return result;'),
    ('the sides are swapped', O,
     'call.Call(actionSet, left.Parse(actionSet), right.Parse(actionSet));', 'call.Call(actionSet, right.Parse(actionSet), left.Parse(actionSet));'),
    ('-value is not checked where used', O,
     'public CodeType ReturnType => returnType;\n        public void Validate(ParseInfo parseInfo, DocRange range, IExpression value) => call.Validate(parseInfo, range);',
     'public CodeType ReturnType => returnType;\n        public void Validate(ParseInfo parseInfo, DocRange range, IExpression value) { }'),
    ('+= is not checked where used', O,
     'public bool IsModification => true;\n        public void Validate(ParseInfo parseInfo, DocRange range, IExpression value) => call.Validate(parseInfo, range);',
     'public bool IsModification => true;\n        public void Validate(ParseInfo parseInfo, DocRange range, IExpression value) { }'),
    ('+= is an overwrite', O,
     'public bool IsModification => true;', 'public bool IsModification => false;'),
    ('+= swaps its sides', O,
     'call.Call(info.ActionSet, info.Variable.GetVariable(info.Target), info.Value)', 'call.Call(info.ActionSet, info.Value, info.Variable.GetVariable(info.Target))'),

    # Where operators are used (Expression.cs, OperatorAction.cs, SetVariable.cs, Properties.cs, SwitchExpressions.cs).
    ("a struct without - gets the number's", E,
     'if (Value.Type() is null || !CodeTypeHelpers.IsCompatibleWithAny(Value.Type()))', 'if (Value.Type() is null)'),
    ('no error for -value without an operator', E,
     'parseInfo.Error($"Operator \'{op}\' cannot be applied to the type \'{Value?.Type().GetNameOrAny()}\'.", expression.Operator.Token.Range);', '{ }'),
    ('-value is not checked where used, again', E,
     '_operation.Validate(parseInfo, expression.Operator.Token.Range, Value);', '{ }'),
    ('the struct on the right is not looked at', A,
     'Operation = OperatorOverloads.WithRight(parseInfo, Operation, Left.Type(), typeOperator, Right.Type(), context.Operator.Token.Range);', '{ }'),
    ("a failed operator's value is Any", A,
     '_defaultType = parseInfo.Types.Unknown();', '_defaultType = parseInfo.Types.Any();'),
    ("+= doesn't look at the value's struct, again", S,
     '_operation ??= OperatorOverloads.CompoundWithRight(variableType, op, valueType);', '{ }'),
    ("+= doesn't say why it can't use a struct's operator", S,
     '(why is null ? "" : ": " + why)', '""'),
    ("one struct's operator for += is said to be both structs'", O,
     '&& ownMethod.Provider != otherMethod.Provider)', ')'),
    ("why looks only at the value's struct", O,
     'var method = (variableType.Operations as StructOperations)?.Match(binary, variableType, valueType)',
     'var method = (null as StructOperations)?.Match(binary, variableType, valueType)'),
    ("why looks only at the variable's struct", O,
     '?? (valueType.Operations as StructOperations)?.Match(binary, variableType, valueType);', ';'),
    ("a property's += doesn't look at the value's struct", PR,
     'combine = OperatorOverloads.WithRight(null, combine, propertyType, typeOperator, value.Type(), operatorRange);', '{ }'),
    ("a property's += says both structs have one twice", PR,
     'WithRight(null, combine, propertyType', 'WithRight(parseInfo, combine, propertyType'),
    ("*= doesn't look at both structs", S,
     'OperatorOverloads.CheckBothSides(parseInfo, variableType, op, valueType, assignmentToken.Range);', '{ }'),
    ("a switch's == is not checked where used", W,
     'equality[i]?.Validate(armParseInfo, armContext.Patterns[i].Range, _value, patterns[i]);', '{ }'),

    # No 'this' in an operator, a static method or a static variable's value (fixed: it crashed the compiler).
    ("'this' is allowed where there is no object", E,
     'if (parseInfo.NoThis is { } why)', 'if (parseInfo.NoThis is { } why && why == "")'),
    ("a copy of the parse info forgets there is no 'this'", PI,
     'NoThis = other.NoThis;', ''),
    ("a static method has 'this'", M,
     '.SetNoThis(!Static || ContainingType is null ? null : IsOperator', '.SetNoThis(true ? null : IsOperator'),
    ("an operator's 'this' is said as a static method's", M,
     'IsOperator ? OperatorOverloads.NoThis', 'false ? OperatorOverloads.NoThis'),
    ("a struct's static method belongs to its objects", M,
     '(ContainingType is DefinedStructInitializer ? "values" : "objects")', '"objects"'),
    ("a static variable's value has 'this'", V,
     'if (Static && parseInfo.TypeInitializer is { } owner)', 'if (false && parseInfo.TypeInitializer is { } owner)'),
    ("no variable's value has 'this'", V,
     'if (Static && parseInfo.TypeInitializer is { } owner)', 'if (parseInfo.TypeInitializer is { } owner)'),
    ("a struct's static variable is one for each object", V,
     '(owner is DefinedStructInitializer ? "values" : "objects")', '"objects"'),

    # A struct's operators (DefinedStructProvider.cs, DefinedStructInstance.cs).
    ('operators are kept as methods', SP,
     'if (element is DefinedMethodProvider { IsOperator: true } op)', 'if (false && element is DefinedMethodProvider { IsOperator: true } op)'),
    ('two operators alike are fine', SP,
     'OperatorOverloads.CheckDuplicates(_parseInfo, this, Operators);', '{ }'),
    ("a struct's values have no operators", SI,
     'Operations = new OperatorOverloads.StructOperations(this, genericsLinker);', 'Operations = new TypeOperatorInfo(this);'),
]


def run(command, cwd):
    return subprocess.run(command, cwd=cwd, env=ENV, capture_output=True, text=True, timeout=900)


def mutated(number):
    """The file's path, its bytes, and its text with the mutation made (None when the line is not there once)."""
    label, relative, old, new = MUTATIONS[number - 1]
    path = SRC / relative
    original = path.read_bytes()
    text = original.decode()
    # The files may be CRLF: match either.
    crlf = '\r\n' in text
    old_text, new_text = (old.replace('\n', '\r\n'), new.replace('\n', '\r\n')) if crlf else (old, new)
    count = text.count(old_text)
    return path, original, (text.replace(old_text, new_text) if count == 1 else None), count


def main():
    args = [arg for arg in sys.argv[1:] if arg != '--check']
    chosen = [int(arg) for arg in args] or range(1, len(MUTATIONS) + 1)
    if '--check' in sys.argv:
        for number in chosen:
            count = mutated(number)[3]
            if count != 1:
                print(f'{number:2} {MUTATIONS[number - 1][0]}: the line is there {count} times', flush=True)
        print('checked', len(chosen), flush=True)
        return
    survived = []
    for number in chosen:
        label = MUTATIONS[number - 1][0]
        path, original, text, count = mutated(number)
        if text is None:
            print(f'{number:2} {label}: the line is not there once ({count})', flush=True)
            survived.append(number)
            continue
        try:
            path.write_bytes(text.encode())
            build = run(['dotnet', 'build'], TESTS)
            if build.returncode != 0:
                print(f'{number:2} {label}: KILLED (does not build)', flush=True)
                continue
            test = run(['dotnet', 'test', '--no-build', '--filter', FILTER], TESTS)
            failed = [line.strip() for line in test.stdout.splitlines() if line.strip().startswith('Failed ')]
            if test.returncode != 0:
                print(f'{number:2} {label}: KILLED by {len(failed)}: {"; ".join(failed)[:300]}', flush=True)
            else:
                print(f'{number:2} {label}: SURVIVED', flush=True)
                survived.append(number)
        finally:
            path.write_bytes(original)
    print('survived:', survived or 'none', flush=True)
    run(['dotnet', 'build'], TESTS)


if __name__ == '__main__':
    main()

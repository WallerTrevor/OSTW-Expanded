"""Mutation check for rules of a class (#19, rule every 0.25 { ... } and rule for self { ... }): breaks one line of the
compiler at a time, builds the tests, runs ObjectRulesTest and reports whether the tests caught it. The files are put
back after each, and at the end.
Usage: python3 mutate_object_rules.py [number...]   (--check: only say whether each line is there once)

Left out as they change nothing a program can see: the parser's reading of a rule's order number after its name (a
class's rule has no order: nothing reads it), and the reference with the object's generation that the loop makes when
the classes keep generations (no test makes them: it is the reference every object variable read uses, as in
methods). The editor's export (UiSyntax: a class's rules, with for and every) and its RULES card, rule page, dialogs
and edits are checked by the browser test, test_object_rules.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~ObjectRulesTest'

P = 'Compiler/Parse/Parser.cs'
S = 'Compiler/Syntax Tree/Syntax Tree.cs'
O = 'Parse/ObjectRules.cs'
R = 'Parse/RuleAction.cs'
C = 'Parse/Types/Classes/User/DefinedClassProvider.cs'
D = 'Parse/Types/Structs/User/DefinedStructProvider.cs'
T = 'Parse/Translate.cs'

MUTATIONS = [
    # Reading them.
    ("a class's rule needs a name", P, 'if (!inClass || Is(TokenType.Colon))', 'if (true)'),
    ("'for' is never read", P, 'if (forToken is null && Is(TokenType.For))', 'if (false)'),
    ("'every' is never read", P, 'else if (everyToken is null && IsWord("every") && !Is(TokenType.Dot, 1))', 'else if (false)'),
    ('every.Thing is read as every', P, '&& IsWord("every") && !Is(TokenType.Dot, 1))', '&& IsWord("every"))'),
    ("a disabled rule in a class isn't read", P,
     'return Is(TokenType.Rule, start) || (Is(TokenType.Disabled, start) && Is(TokenType.Rule, start + 1));', 'return Is(TokenType.Rule, start);'),
    ("a '#' comment before a class's rule isn't looked past", P, 'int start = MetaCommentLength();\n            return Is(TokenType.Rule, start)',
     'int start = 0;\n            return Is(TokenType.Rule, start)'),
    ("a class's rule's '#' comment isn't read", P, 'MetaComment doc = inClass ? ParseMetaComment() : null;', 'MetaComment doc = null;'),
    ("a class's rules are never read", P,
     '                // A rule run for each object (ObjectRules.cs).\n                else if (IsClassRule())',
     '                // A rule run for each object (ObjectRules.cs).\n                else if (false)'),
    ("a record's rules are never read", P,
     '                    // A record has no objects to run a rule for: the compiler says so (ObjectRules.cs).\n                    else if (IsClassRule())',
     '                    // A record has no objects to run a rule for: the compiler says so (ObjectRules.cs).\n                    else if (false)'),
    ("a rule's name can't be missing", S,
     'public string Name => NameToken is null ? null : Extras.RemoveQuotes(NameToken.GetText());', 'public string Name => Extras.RemoveQuotes(NameToken.GetText());'),
    ("for and every on a rule at the top say nothing", R, 'parseInfo.Error(ObjectRules.OnlyInClass, classOnly.Range);', '{ }'),

    # Where they go.
    ("a struct's rules say nothing", O,
     'parseInfo.Error($"Rules run for a class\'s objects, and a struct\'s values aren\'t kept where a rule could find them: make {name} a class for its rules", rule.RuleToken.Range);', '{ }'),
    ("a struct's rules are never checked", D, 'ObjectRules.RejectInStruct(_parseInfo, _context, Name);', '{ }'),
    ('a class with type parameters can have rules', C,
     '_parseInfo.Error($"{Name} has type parameters, so it can\'t have rules: its objects of each type given would each need their own", rule.RuleToken.Range);', '{ }'),
    ("a class's rules are never made", C, 'new ObjectRule(_parseInfo, this, rule, _operationalObjectScope, _operationalStaticScope);', '{ }'),

    # What each kind needs.
    ("for and every aren't keywords", O, 'parseInfo.Script.AddToken(word.Range, SemanticTokenType.Keyword);', '{ }'),
    ('a loop can have an event', O, '            if (_settings.AnySet)\n', '            if (false)\n'),
    ('a loop needs no interval', O, 'if (context.EveryToken is null)', 'if (false)'),
    ("a player's rule can be Ongoing - Global", O, 'setting.Setting?.Text == "Event" && setting.Value?.Text == "OngoingGlobal"', 'false'),
    ("the rule's content is never read", O, 'parseInfo.TranslateInfo.StagedInitiation.On(this);', '{ }'),
    ('the rule is never kept', O, 'parseInfo.TranslateInfo.GetComponent<ObjectRules>().Add(this);', '{ }'),
    ("a player's rule's event is always Ongoing - Each Player", O,
     '(_settings.AnySet && _settings.EventType != RuleEvent.OngoingGlobal ? _settings.EventType : RuleEvent.OngoingPlayer)', 'RuleEvent.OngoingPlayer'),
    ('a global variable will do', O, '_parseInfo.TranslateInfo.PlayerVariableScope.GetAllVariables(name, false)', '_parseInfo.TranslateInfo.GlobalScope.GetAllVariables(name, false)'),
    ('a missing player variable says nothing', O,
     '_parseInfo.Error($"{name} isn\'t a player variable: rule for {name} runs for the object a player\'s {name} holds, as in playervar {_class.Name} {name};", forVariable.Range);', '{ }'),
    ('for self is no use of self', O, '_player.Call(_parseInfo, forVariable.Range);', '{ }'),
    ('a player variable of any type will do', O, 'if (type is null || !classType.Implements(type))', 'if (false)'),
    ("a field as a loop's interval is read as any name", O,
     'if (!ForPlayer && every is Identifier { Token: { } word }', 'if (ForPlayer && every is Identifier { Token: { } word }'),
    ("a player's interval is read without the object", O, 'GetExpression(ForPlayer ? _objectScope : _staticScope, every)', 'GetExpression(_staticScope, every)'),
    ('the interval can be any value', O, 'SemanticsHelper.ExpectValueType(parseInfo, _every, _parseInfo.Types.Number(), every.Range);', '{ }'),
    ('a condition can run actions', O,
     '                if (call.CallType == RestrictedCallType.Action)\n                    call.AddDiagnostic(_parseInfo.Script.Diagnostics);',
     '                if (false)\n                    call.AddDiagnostic(_parseInfo.Script.Diagnostics);'),
    ("a condition's restricted values are never checked", O, '                else\n                    callInfo.AddRestrictedCall(call);', '                else { }'),
    ('a condition can be a constant', O, 'if (!CodeTypeHelpers.IsCompatibleWithAny(expression.Type()))', 'if (false)'),
    ("the conditions' checks aren't known in the actions", O, '_block = parseInfo.SetNullFlow(flow).SetReturnType(null)', '_block = parseInfo.SetReturnType(null)'),
    ('restricted values are never checked', O, 'callInfo.CheckRestrictedCalls(EventType);', '{ }'),

    # Its name in the workshop.
    ("a named rule isn't named", O, '_class.Name + ": " + (_context.Name', '_class.Name + ": " + ((string?)null'),
    ("an unnamed player's rule isn't named for its variable", O, '"for " + _context.ForVariable?.Text', '"for"'),
    ("an unnamed loop isn't named for its interval", O, '"every " + (_context.Every is NumberExpression number ? number.Value.ToString() : "…")', '"every"'),

    # What it compiles to.
    ('a class never made still has its rules', O, 'if (ids.Length == 0 || _block is null', 'if (_block is null'),
    ("only the class's own objects", O, '.Where(relation => relation.Instance.Implements(classType))', '.Where(relation => relation.Instance == classType)'),
    ('one class is checked as a list', O, 'return ids.Length == 1', 'return ids.Length == 0'),
    ("a player's rule has no Team", O, 'ForPlayer ? _settings.Team : Team.All', 'Team.All'),
    ("a player's rule has no Player", O, 'ForPlayer ? _settings.Player : PlayerSelector.All', 'PlayerSelector.All'),
    ("a disabled rule isn't", O, '_context.Disabled is not null);', 'false);'),
    ("a player's rule runs for any object", O, 'rule.Conditions.Add(new Condition(IsOfClass(classData.GetPointer((Element)self))));', '{ }'),
    ("a player's rule has none of its conditions", O, '                rule.Conditions.Add(new Condition((Element)condition.Parse(objectSet)));', '                { }'),
    ("a player's rule doesn't wait", O, 'rule.ActionSet.AddAction(Wait(_every.Parse(objectSet)));', '{ }'),
    ("a player's rule doesn't run again", O, 'rule.ActionSet.AddAction(Element.LoopIfConditionIsTrue());', '{ }'),
    ('the loop starts at slot 0', O, 'Element.CountOf(classData.ClassIndexes.Get()), Element.Num(1));', 'Element.CountOf(classData.ClassIndexes.Get()));'),
    ('the loop ignores the conditions', O, 'test = Element.And(test, (Element)condition.Parse(objectSet));', 'test = test;'),
    ('the loop runs for every slot', O, 'actionSet.AddAction(Element.If(test));', 'actionSet.AddAction(Element.If(Element.True()));'),
    ('the loop waits a second', O, 'actionSet.AddAction(Wait(_every!.Parse(actionSet)));', 'actionSet.AddAction(Wait(Element.Num(1)));'),
    ('the loop runs once', O, 'actionSet.AddAction(Element.Part("Loop"));', '{ }'),
    ("the object's fields aren't the object's", O,
     '_class.WorkingInstance.AddObjectVariablesToAssigner(toWorkshop, new SourceIndexReference(reference), objectSet.IndexAssigner);', '{ }'),
    ("this isn't the object", O, '.New(reference).SetThis(reference)', '.New(reference)'),
    ("return doesn't skip", O, 'returnHandler.ApplyReturnSkips();', '{ }'),
    ("a class's rules aren't in the workshop", T, 'GetComponent<ObjectRules>().ToWorkshop(WorkshopConverter);', '{ }'),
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

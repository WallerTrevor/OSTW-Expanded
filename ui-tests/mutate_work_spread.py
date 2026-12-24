"""Mutation check for work spread over ticks (#22: paced loops and work queues, Parse/WorkSpread.cs): breaks one place of
the compiler at a time, builds the tests, runs WorkSpreadTest and reports whether the tests caught it. The files are
put back after each, and at the end.
Usage: python3 mutate_work_spread.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- The semantic tokens, hovers and completions of the words per, tick, every and workqueue, and of a work queue's name
  (colors and tooltips in VS Code).
- PaceText and GetLabel, the hover's text.
The language server's parts (go to definition) are left to VS Code, and the editor's (UiSyntax's export of paces and
work queues, UiCompile's list of them, the pages, dialogs and picker) to the browser test, test_work_spread.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~WorkSpreadTest'

P = 'Compiler/Parse/Parser.cs'
W = 'Parse/WorkSpread.cs'
L = 'Parse/Loops.cs'
B = 'Parse/PatternBuilders.cs'
T = 'Parse/Translate.cs'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # Reading a loop's pace.
    ('loops never read a pace', P,
     'LoopPace ParseLoopPace() => !Is(TokenType.CurlyBracket_Open) && IsLoopPace() ? ParsePace() : null;', 'LoopPace ParseLoopPace() => null;'),
    ('the lookahead parses the count (a call in it throws)', P,
     '        bool IsLoopPace() => Lookahead(() =>\n        {\n            if (IsPaceWithoutCount()) return true;',
     '        bool IsLoopPace() => Lookahead(() =>\n        {\n            if (!IsPaceWithoutCount()) { GetContainExpression(); return IsPaceWord(); }'),
    ("the first word of a loop's action can be its pace", P, 'if (!first && IsPaceWord()) return true;', 'if (IsPaceWord()) return true;'),
    ('any token can be in a count', P, '                    if (!IsPaceCountToken()) return false;\n', ''),
    ("a string can't be a count", P, 'TokenType.Number or TokenType.String or TokenType.True', 'TokenType.Number or TokenType.True'),
    ('brackets in a count are not stepped over', P,
     'if (Is(TokenType.Parentheses_Open) || Is(TokenType.SquareBracket_Open) || Is(TokenType.CurlyBracket_Open)) depth++;', 'if (false) depth++;'),
    ("'per' before '=' is a pace", P, '!Is(TokenType.Semicolon, 1) && !Is(TokenType.Equal, 1) && !Is(TokenType.Dot, 1);', '!Is(TokenType.Semicolon, 1) && !Is(TokenType.Dot, 1);'),
    ("'per tick' without a count is not a pace", P, '            if (IsPaceWithoutCount()) return true;\n            int depth = 0;', '            int depth = 0;'),
    ('a missing count says nothing', P,
     '                AddError(IParserError.New(CurrentOrLast.Range, "Write how many go between waits first: 4 per tick, 1 every 0.5"));', ''),
    ("'per' without 'tick' says nothing", P,
     '                if (IsWord("tick")) tick = Consume();\n                else AddError(IParserError.New(CurrentOrLast.Range, "Write \'per tick\', or \'every\' and the seconds: 4 per tick, 1 every 0.5"));',
     '                if (IsWord("tick")) tick = Consume();'),
    ("'every' reads no seconds", P, '                every = Consume();\n                seconds = GetContainExpression();', '                every = Consume();'),

    # Reading a work queue.
    ('workqueue at the top of a file is not read', P, '                    else if (IsWorkQueue())\n                        context.RootItems.Add(new(ParseWorkQueue()));\n', ''),
    ('a work queue reads no pace', P, 'var pace = Is(TokenType.CurlyBracket_Open) ? null : ParsePace();', 'LoopPace pace = null;'),

    # Checking a pace.
    ('a count below 1 is allowed', W, 'written.Value < 1 ||', 'written.Value < 0 ||'),
    ('a count with a fraction is allowed', W, ' || written.Value != Math.Floor(written.Value)', ''),
    ("a count's type is not checked", W,
     'if (SemanticsHelper.ExpectValueType(parseInfo, count, number, syntax.Count.Range) && count is NumberAction written', 'if (count is NumberAction written'),
    ('a wait of 0 seconds is allowed', W, 'time.Value <= 0', 'time.Value < 0'),

    # A loop's waits.
    ('the first pass waits too', W, 'Element started = Element.Compare(passes, Operator.GreaterThan, Element.Num(0));', 'Element started = Element.True();'),
    ('every pass waits', W, 'Element condition = WrittenCount == 1 ? started', 'Element condition = true ? started'),
    ("'every' waits a tick", W, 'public Element Wait(ActionSet actionSet) => Seconds is null', 'public Element Wait(ActionSet actionSet) => true'),
    ('a counter is not set to 0', W, '            actionSet.AddAction(counter.SetVariable(Element.Num(0)));\n', ''),
    ('a counter does not count', W, '        actionSet.AddAction(_counter.ModifyVariable(Operation.Add, Element.Num(1)));\n', ''),
    ("a recursive call's counter is not reset", W, '            actionSet.InitialSet().AddAction(_stack.Reset());\n', ''),
    ("a recursive call's counter is not pushed", W, '            actionSet.AddAction(_stack.Push(Element.Num(0)));\n', ''),
    ("a recursive call's counter is not popped", W, '        _actionSet.AddAction(_stack.Pop());\n', ''),
    ('a recursive method shares one counter', W, '        if (actionSet.IsRecursive)\n        {\n            // A call of its own', '        if (false)\n        {\n            // A call of its own'),
    ('a while has no pace', L, '                actionSet.AddAction(Element.While(condition).AddComment(Comment));\n                counter?.Pass(actionSet, Pace);',
     '                actionSet.AddAction(Element.While(condition).AddComment(Comment));'),
    ('a while whose condition needs actions has no pace', L, '                actionSet.AddAction(whileEndSkip);\n                counter?.Pass(actionSet, Pace);',
     '                actionSet.AddAction(whileEndSkip);'),
    ('a for loop has no pace', L, '            actionSet.AddAction(Element.While(condition));\n            counter?.Pass(actionSet, Pace);', '            actionSet.AddAction(Element.While(condition));'),
    ('for (i = 0; n; 1) gets a counter', L,
     'if (canAutoFor && start is NumberElement { Value: 0 } && step is NumberElement { Value: 1 })', 'if (false)'),
    ('for (i = 2; n; 2) counts with its variable', L,
     'if (canAutoFor && start is NumberElement { Value: 0 } && step is NumberElement { Value: 1 })', 'if (canAutoFor)'),
    ("an auto-for's pace is left out", L, '            if (passes != null)\n                Pace.WaitBefore(actionSet, passes);\n            else\n                counter?.Pass(actionSet, Pace);', ''),
    ('a foreach has no pace', L, '            Pace?.WaitBefore(actionSet, foreachBuilder.Index);\n', ''),
    ("a foreach counts with its array's value", B, 'public IWorkshopTree Index => forIndex.GetVariable();', 'public IWorkshopTree Index => Element.Num(1);'),

    # A work queue's checks.
    ('a playervar work queue is allowed', W,
     '        if (context.PlayerVar is not null)\n            parseInfo.Error(', '        if (false)\n            parseInfo.Error('),
    ('a struct value is allowed', W, 'if (ParameterProviders[i].Type?.Attributes.IsStruct == true)', 'if (false)'),
    ("a name that's taken is allowed", W,
     'if (SemanticsHelper.Conflicts(rootScope, new(Name), parseInfo.TranslateInfo) == ScopeConflict.NoConflict)', 'if (true)'),
    ("Event Player can be used in a work queue", W, '        CallInfo.CheckRestrictedCalls(RuleEvent.OngoingGlobal);\n', ''),
    ('Add can be in a condition', W,
     '        Attributes.CallInfo.AddRestrictedCall(new RestrictedCall(RestrictedCallType.Action, provider.DefinedAt, kind == WorkQueueMethodKind.Add ? "Adding work is an action" : "Clearing a work queue is an action"));\n', ''),

    # A work queue's workshop.
    ('nothing counts as adding work', W, '            _provider.IsAdded = true;', '            _provider.IsAdded = _provider.IsAdded;'),
    ('a work queue nothing adds to still gets a rule', W, '        if (!IsAdded) return;\n        WorkshopFor(toWorkshop).AddRule();', '        WorkshopFor(toWorkshop).AddRule();'),
    ('Add appends (an array takes many places)', W,
     'actionSet.AddAction(_waiting[i].SetVariable((Element)values[i], null, Element.CountOf(_waiting[i].Get())));',
     'actionSet.AddAction(_waiting[i].ModifyVariable(Operation.AppendToArray, (Element)values[i]));'),
    ('a queue without values does not count up', W, '            actionSet.AddAction(_waiting[0].ModifyVariable(Operation.Add, Element.Num(1)));\n            return;', '            return;'),
    ('Clear does nothing', W, '            actionSet.AddAction(waiting.SetVariable(_counted ? Element.Num(0) : Element.EmptyArray()));', '            { }'),
    ("Count of a queue without values counts its counter's places", W,
     'public Element Count() => _counted ? _waiting[0].Get() : Element.CountOf(_waiting[0].Get());', 'public Element Count() => Element.CountOf(_waiting[0].Get());'),
    ('the rule has no condition', W, '        rule.Conditions.Add(new Condition(Count(), Operator.GreaterThan, Element.Num(0)));\n', ''),
    ('1 at a time still loops', W, 'bool batches = pace is not null && pace.WrittenCount != 1;', 'bool batches = pace is not null;'),
    ('a batch goes on when nothing is left', W, '            actionSet.AddAction(Element.Part("Abort If Condition Is False"));\n', ''),
    ('the last added is taken first', W, 'value.Set(actionSet, Element.FirstOf(_waiting[i].Get()));', 'value.Set(actionSet, Element.LastOf(_waiting[i].Get()));'),
    ('what is taken stays', W, '                actionSet.AddAction(_waiting[i].ModifyVariable(Operation.RemoveFromArrayByIndex, Element.Num(0)));\n', ''),
    ('a queue without values does not count down', W, '            actionSet.AddAction(_waiting[0].ModifyVariable(Operation.Subtract, Element.Num(1)));\n', '            { }\n'),
    ('return is not resolved', W, '            returnHandler.ApplyReturnSkips();\n', ''),
    ('no wait between batches', W, '        actionSet.AddAction(pace?.Wait(actionSet) ?? Element.Wait());\n', ''),
    ('a batch has no End', W, '        if (batches) actionSet.AddAction(Element.End());\n', ''),
    ('the rule does not loop', W, '        actionSet.AddAction(Element.LoopIfConditionIsTrue());\n', ''),
    ('the rules are not made', T, '                workQueues.ToWorkshop(WorkshopConverter);', '                { }'),

    # A count worked out as the game runs.
    ('a computed count is not rounded', W, 'Element.Max(Element.RoundToInt(count, Rounding.Up), Element.Num(1))', 'Element.Max(count, Element.Num(1))'),
    ('a computed count is rounded down', W, 'Element.RoundToInt(count, Rounding.Up)', 'Element.RoundToInt(count, Rounding.Down)'),
    ('a computed count can be 0', W, 'Element.Max(Element.RoundToInt(count, Rounding.Up), Element.Num(1))', 'Element.RoundToInt(count, Rounding.Up)'),
    ('a written count is rounded too', W, 'return WrittenCount is not null ? count : Element.Max(', 'return false ? count : Element.Max('),
    ("a loop's computed count is used as it is", W, 'Element.Modulo(passes, CountValue(actionSet))', 'Element.Modulo(passes, Count.Parse(actionSet))'),
    ("a work queue's computed batch is used as it is", W, '(Element)pace!.CountValue(actionSet)', '(Element)pace!.Count.Parse(actionSet)'),
]


def run(command, cwd):
    return subprocess.run(command, cwd=cwd, env=ENV, capture_output=True, text=True, timeout=900)


def places(number):
    entry = MUTATIONS[number - 1]
    return entry[2] if len(entry) == 3 else [(entry[2], entry[3])]


def mutated(number):
    """The file's path, its bytes, and its text with the mutation made (None when a place is not there once), and the
    counts of each place."""
    label, relative = MUTATIONS[number - 1][:2]
    path = SRC / relative
    original = path.read_bytes()
    text = original.decode()
    # The files may be CRLF: match either.
    crlf = '\r\n' in text
    counts = []
    for old, new in places(number):
        old_text, new_text = (old.replace('\n', '\r\n'), new.replace('\n', '\r\n')) if crlf else (old, new)
        counts.append(text.count(old_text))
        text = text.replace(old_text, new_text)
    return path, original, (text if all(count == 1 for count in counts) else None), counts


def main():
    args = [arg for arg in sys.argv[1:] if arg != '--check']
    chosen = [int(arg) for arg in args] or range(1, len(MUTATIONS) + 1)
    if '--check' in sys.argv:
        for number in chosen:
            counts = mutated(number)[3]
            if any(count != 1 for count in counts):
                print(f'{number:2} {MUTATIONS[number - 1][0]}: the place is there {counts} times', flush=True)
        print('checked', len(chosen), flush=True)
        return
    survived = []
    for number in chosen:
        label = MUTATIONS[number - 1][0]
        path, original, text, counts = mutated(number)
        if text is None:
            print(f'{number:2} {label}: the place is not there once ({counts})', flush=True)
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

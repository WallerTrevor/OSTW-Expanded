"""Mutation check for save codes (#31: Parse/SaveCodes): breaks one place of the compiler at a time, builds the tests,
runs SaveCodesTest and reports whether the tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_savecodes.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- The semantic tokens and the hovers (colors and tooltips in VS Code): GetLabel, Summary, Describe, Show, and the
  methods' parameter and documentation text.
- IsCoded and IsLoaded: only the editor reads them (its IN THE GAME card), as it does UiCompile's facts: the editor's
  parts (UiSyntax's export, UiCompile's list, the outline, page, dialogs and picker) are left to the browser test,
  test_savecodes.py.
- The keypad's looks: each key's position, label, size and color, and the HUD text's words. The emulator counts texts
  but doesn't show them; only Overwatch can (see the README's "Not tried in Overwatch").
- "place > 1" before a chunk's test: a chunk's first value always fits, and an empty chunk makes no digits either way.
- "Layout is null" in Compile, and "ok": an entry with an error stops the compile, so nothing is made from them.
- "var.IsConst" and "var.ReadOnly": a const can't be a globalvar or playervar, and a record's values aren't either.
- "If (Sum)" before working out the values in "Save codes: check": Load sets nothing from a wrong code anyway, so it
  only saves work.
- "_workshop.ToWorkshop != toWorkshop" in WorkshopFor: each build is a DeltinScript of its own (the tests' build too,
  Tests.cs), which runs ToWorkshop once. Kept as Sequences, Machines and WorkSpread keep it.

The first run (167 mutations) left 3: the one above; a playervar not found by the save code's scope (one declared in
another namespace, kept as EventPlayer().level is), which got a test; and an enum not counted from its lowest member,
which the test's Gold hid (the highest member, kept at the top of the range anyway): it uses Silver now."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~SaveCodesTest'

P = 'Compiler/Parse/Parser.cs'
T = 'Parse/Translate.cs'
C = 'Parse/SaveCodes/SaveCodes.cs'
L = 'Parse/SaveCodes/SaveCodeLayout.cs'
W = 'Parse/SaveCodes/SaveCodeWorkshop.cs'
E = 'Emulator/EmulateValue.cs'

IS_SAVE_CODE = '                && !Is(TokenType.Public, start + 3) && !Is(TokenType.Protected, start + 3) && !Is(TokenType.Private, start + 3);'
WHOSE = '            if (!ParseOptional(TokenType.GlobalVar, out globalvar))\n                ParseOptional(TokenType.PlayerVar, out playervar);\n            var saveCodeToken'
SPEC = 'new List<Element> { Element.Num(provider.Salt), Element.Num(layout.MostLength) }'
NUMBER_SPAN = 'SaveCodeKind.Number => Element.Min(Element.Max(Plus(Element.RoundToInt(value, Rounding.Nearest), -field.Min), Element.Num(0)), Element.Num(field.Span - 1)),'
CHECK_WEIGHT = 'Element.Max(Element.CountOf(Digits.Get()) - 1, Element.Num(0)) * Start.Get()'
AIMED = 'return (row + 2) * 5 + (Element.Num(2) - turned);'
STEPS = 'Element.RoundToInt(degrees / KeySpacing, Rounding.Nearest)'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # Reading a save code.
    ('a save code at the top of a file is not read', P, '                    else if (IsSaveCode())\n                        context.RootItems.Add(new(ParseSaveCode()));\n', ''),
    ("'globalvar savecode' is not a save code", P,
     'if (Is(TokenType.GlobalVar, start) || Is(TokenType.PlayerVar, start)) start++;\n            return IsWord("savecode", start)',
     'if (Is(TokenType.PlayerVar, start)) start++;\n            return IsWord("savecode", start)'),
    ("'savecode Name {\"x\"}' is a save code", P, '\n                && !Is(TokenType.String, start + 3) && !IsWord("get", start + 3)', '\n                && !IsWord("get", start + 3)'),
    ("'savecode Name { get' is a save code", P, ' && !IsWord("get", start + 3) && !IsWord("set", start + 3)\n', ' && !IsWord("set", start + 3)\n'),
    ("'savecode Name { set' is a save code", P, ' && !IsWord("get", start + 3) && !IsWord("set", start + 3)\n', ' && !IsWord("get", start + 3)\n'),
    ("'savecode Name { public set' is a save code", P, IS_SAVE_CODE, IS_SAVE_CODE.replace('!Is(TokenType.Public, start + 3) && ', '')),
    ("'savecode Name { protected set' is a save code", P, IS_SAVE_CODE, IS_SAVE_CODE.replace(' && !Is(TokenType.Protected, start + 3)', '')),
    ("'savecode Name { private set' is a save code", P, IS_SAVE_CODE, IS_SAVE_CODE.replace(' && !Is(TokenType.Private, start + 3)', '')),
    ("'playervar savecode' is the game's", P, WHOSE, WHOSE.replace('out playervar', 'out globalvar')),
    ("'globalvar savecode' is each player's", P, WHOSE, WHOSE.replace('GlobalVar, out globalvar', 'GlobalVar, out playervar')),
    ('a save code keeps no description', P, 'return EndTokenCapture(new SaveCodeContext(metaComment, globalvar', 'return EndTokenCapture(new SaveCodeContext(null, globalvar'),
    ('an entry reads no length', P, '            IParseExpression count = null;\n            if (ParseOptional(TokenType.SquareBracket_Open) is not null)',
     '            IParseExpression count = null;\n            if (false)'),
    ('an entry reads no range', P, '            IParseExpression min = null, max = null;\n            if (ParseOptional(TokenType.Parentheses_Open) is not null)',
     '            IParseExpression min = null, max = null;\n            if (false)'),
    ('a # comment in a save code is unexpected', P,
     '                else if (Is(TokenType.ActionComment))\n                    Consume();\n                else\n                    Unexpected(true);\n            }\n            var close = ParseExpected(TokenType.CurlyBracket_Close);\n            return EndTokenCapture(new SaveCodeContext',
     '                else\n                    Unexpected(true);\n            }\n            var close = ParseExpected(TokenType.CurlyBracket_Close);\n            return EndTokenCapture(new SaveCodeContext'),
    ('a save code in a class is not an error', P,
     '                    AddError(IParserError.New(Lexer.ScanTokenAt(Token + start).Range, "Save codes go at the top of a file, outside classes and structs"));\n', ''),

    # Wiring.
    ('save codes are not declared', T,
     'saveCode: saveCodeContext => GetComponent<SaveCodes.SaveCodesComponent>().Declare(parseInfo, Namespaces.ScopeFor(script, item.Namespace), saveCodeContext)',
     'saveCode: saveCodeContext => { }'),
    ("a save code isn't in its namespace", T, 'Declare(parseInfo, Namespaces.ScopeFor(script, item.Namespace), saveCodeContext)', 'Declare(parseInfo, RulesetScope, saveCodeContext)'),
    ('no keypad is made', T, '            if (IsComponent<SaveCodes.SaveCodesComponent>(out var saveCodes))\n                saveCodes.ToWorkshop(WorkshopConverter);\n', ''),

    # Checking a save code.
    ("a save code's name can be taken", C, 'if (SemanticsHelper.Conflicts(rootScope, new(Name), parseInfo.TranslateInfo) == ScopeConflict.NoConflict)', 'if (true)'),
    ('a variable can be kept twice', C, 'else if (!kept.Add(field.Var))', 'else if (!kept.Add(field.Var) && false)'),
    ('an empty save code is fine', C, 'if (Context.Entries.Count == 0)', 'if (Context.Entries.Count < 0)'),
    ('a code of 101 characters is fine', C, 'if (layout.MostLength > SaveCodeLayout.MostCharacters)', 'if (layout.MostLength > SaveCodeLayout.MostCharacters + 1)'),
    ('a code of 100 characters is an error', C, 'if (layout.MostLength > SaveCodeLayout.MostCharacters)', 'if (layout.MostLength >= SaveCodeLayout.MostCharacters)'),
    ('a code of 41 characters is no warning', C, 'if (layout.MostLength > LongCode)', 'if (layout.MostLength > LongCode + 1)'),
    ('a code of 40 characters is a warning', C, 'if (layout.MostLength > LongCode)', 'if (layout.MostLength >= LongCode)'),
    ('a playervar is not found', C, '\n            ?? translateInfo.PlayerVariableScope.GetAllVariables(name, false).FirstOrDefault(RuleLevel);', ';'),
    ('a macro is a variable', C, '_scope.GetAllVariables(name, false).FirstOrDefault(RuleLevel)', '_scope.GetAllVariables(name, false).FirstOrDefault()'),
    ("a variable's entry is not one of its uses", C, '        instance.Call(_parseInfo, range);\n', ''),
    ("a globalvar goes in a player's save code", C, 'if ((var.VariableType == VariableType.Player) != IsPlayer)', 'if (false)'),
    ('a team variable can be kept', C, 'string? cannot = var.IsTeamVariable ?', 'string? cannot = false ?'),
    ('a compressed array can be kept', C, ': var.IsCompressed ?', ': false ?'),
    ('a readonly variable can be kept', C, 'var.IsConst || var.Readonly || var.ReadOnly ?', 'var.IsConst || var.ReadOnly ?'),
    ('a length may be a fraction', C, 'count.Value != Math.Floor(count.Value) || count.Value < 1', 'count.Value < 1'),
    ('a length may be 0', C, ' || count.Value < 1 ||', ' ||'),
    ('a length may be over 1000', C, ' || count.Value > Constants.MAX_ARRAY_LENGTH)\n', ')\n'),
    ('an array needs no length', C, '        else if (type is ArrayType)\n        {', '        else if (false)\n        {'),
    ('a Boolean takes a range', C, '        if (valueType is BooleanType)\n        {\n            if (entry.Min is not null)', '        if (valueType is BooleanType)\n        {\n            if (false)'),
    ('an enum takes a range', C, '            if (entry.Min is not null)\n            {\n                _parseInfo.Error($"{name} holds {enumType.GetName()}',
     '            if (false)\n            {\n                _parseInfo.Error($"{name} holds {enumType.GetName()}'),
    ('an enum without members is kept', C, '            if (numbers.Length == 0)\n', '            if (false)\n'),
    ("an enum's members may be fractions", C, 'number is not double value || value != Math.Floor(value) || ', 'number is not double value || '),
    ("an enum's members may be beyond 2^24", C, ' || Math.Abs(value) >= SaveCodeLayout.LargestSpan)\n', ')\n'),
    ("an enum's members may be far apart", C, '\n                || numbers.Max()!.Value - numbers.Min()!.Value >= SaveCodeLayout.LargestSpan)', ')'),
    ("an enum's lowest member is 0", C, 'Kind = SaveCodeKind.Enum, Min = numbers.Min()!.Value', 'Kind = SaveCodeKind.Enum, Min = 0'),
    ("a packed Number's range isn't used", C, 'if (entry.Min is null && length is null && var.Packing is PackedRange packed)', 'if (false && var.Packing is PackedRange packed)'),
    ('a Number needs no range', C, '            if (entry.Min is null || entry.Max is null)\n', '            if (false)\n'),
    ('a range may be worked out', C, '            if (low is null || high is null)\n', '            if (false)\n'),
    ('the highest value may have a fraction', C, 'if (low.Value != Math.Floor(low.Value) || high.Value != Math.Floor(high.Value))', 'if (low.Value != Math.Floor(low.Value))'),
    ('the lowest value may have a fraction', C, 'if (low.Value != Math.Floor(low.Value) || high.Value != Math.Floor(high.Value))', 'if (high.Value != Math.Floor(high.Value))'),
    ('the highest may be the lowest', C, 'if (high.Value <= low.Value)', 'if (high.Value < low.Value)'),
    ('a range may hold over 2^24 numbers', C, 'if (high.Value - low.Value + 1 > SaveCodeLayout.LargestSpan || ', 'if ('),
    ('the lowest may be beyond 2^24', C, ' || Math.Abs(low.Value) > SaveCodeLayout.LargestSpan', ''),
    ('the highest may be beyond 2^24', C, ' || Math.Abs(high.Value) > SaveCodeLayout.LargestSpan)', ')'),
    ('a Vector is no error', C, '        _parseInfo.Error($"{name} holds {Holds(valueType)}: a save code keeps', '        if (false) _parseInfo.Error($"{name} holds {Holds(valueType)}: a save code keeps'),

    # Its methods.
    ("the game's AskForCode takes no player", C, 'if (provider.IsPlayer || kind is SaveCodeMethodKind.AskForCode or SaveCodeMethodKind.IsAsking)', 'if (provider.IsPlayer)'),
    ("the game's keypad is for no player", C, 'bool takesPlayer = IsPlayer || kind is SaveCodeMethodKind.AskForCode or SaveCodeMethodKind.IsAsking;', 'bool takesPlayer = IsPlayer;'),
    ("Load's code is the player", C, '(Element)values[takesPlayer ? 1 : 0]', '(Element)values[0]'),
    ("IsAsking is the keypad's though nothing asks", C, 'return IsAskedFor ? workshop.IsAsking(this, player!) : Element.False();', 'return workshop.IsAsking(this, player!);'),
    ('making a code is fine in a condition', C, '        if (kind != SaveCodeMethodKind.IsAsking)\n        {', '        if (false)\n        {'),
    ('IsAsking is an action', C, '        if (kind != SaveCodeMethodKind.IsAsking)\n        {', '        if (true)\n        {'),
    ("what only tests ask for makes the game's keypad", C, '        if (parseInfo.TranslateInfo.CountsUses)\n', '        if (true)\n'),
    ('AskForCode makes no keypad', C, 'case SaveCodeMethodKind.AskForCode: _provider.IsAskedFor = true; break;', 'case SaveCodeMethodKind.AskForCode: break;'),
    ('the keypad is for save codes no one asks for', C, '_saveCodes.Where(saveCode => saveCode.IsAskedFor && saveCode.Layout is not null)', '_saveCodes.Where(saveCode => saveCode.Layout is not null)'),
    ('a keypad with no save codes', C, '        if (asked.Length > 0)\n', '        if (true)\n'),
    ('each call makes the workshop parts again', C, 'if (_workshop is null || _workshop.ToWorkshop != toWorkshop)', 'if (true)'),

    # How values become characters (C#).
    ('chunks take values past 2^23', L, '            if (i == Spans.Count || (place > 1 && place * Spans[i] > ChunkLimit))\n            {\n                if (i > first)',
     '            if (i == Spans.Count || (place > 1 && place * Spans[i] > ChunkLimit * 2))\n            {\n                if (i > first)'),
    ('a digit too few', L, '        while (place > 1)\n        {\n            place = Math.Ceiling(place / Base);', '        while (place > Base)\n        {\n            place = Math.Ceiling(place / Base);'),
    ('places are rounded down', L, '            place = Math.Ceiling(place / Base);\n            digits++;', '            place = Math.Floor(place / Base);\n            digits++;'),
    ('dashes are counted wrong', L, 'characters + Math.Max(0, (characters - 1) / 4)', 'characters + characters / 4'),
    ('the salt changes', L, 'hash *= 16777619;', 'hash *= 16777618;'),
    ('Encode: chunks take values past 2^23', L, '            if (i == Spans.Count || (place > 1 && place * Spans[i] > ChunkLimit))\n                while (place > 1)',
     '            if (i == Spans.Count || (place > 1 && place * Spans[i] > ChunkLimit * 2))\n                while (place > 1)'),
    ('Encode: zeros at the end are kept', L, '        while (digits.Count > 0 && digits[^1] == 0)\n            digits.RemoveAt(digits.Count - 1);\n', ''),
    ("Encode: the check's digits are swapped", L, 'digits.InsertRange(0, [check % Base, check / Base]);', 'digits.InsertRange(0, [check / Base, check % Base]);'),
    ('Encode: a dash after every 5', L, 'if (i > 0 && i % 4 == 0)', 'if (i > 0 && i % 5 == 0)'),
    ('Decode: a code too long is right', L, 'if (digits.Count < 2 || digits.Count > MostLength)', 'if (digits.Count < 2)'),
    ('the check weighs from 0', L, 'sum += (long)(i + 1) * digits[i];', 'sum += (long)i * digits[i];'),
    ('the check has no modulus', L, 'return (int)(sum % CheckModulus);', 'return (int)sum;'),
    ('Decode: a digit left out is not 0', L, '(next < digits.Count ? digits[next] : 0)', 'digits[next]'),

    # The workshop: the methods.
    ('Code reads a random player again', W, '            if (Sequences.SequenceProvider.UsesRandom(player))\n                player = Player.Get();\n', ''),
    ('AskForCode picks a random player again', W, '        if (player is null || !Sequences.SequenceProvider.UsesRandom(player))\n            return player;', '        return player;'),
    ('Load reads no player', W, '        if (player is not null)\n            actionSet.AddAction(Player.SetVariable(player));\n        actionSet.AddAction(Text.SetVariable(code));',
     '        actionSet.AddAction(Text.SetVariable(code));'),
    ('asked twice, the player is in twice', W,
     '        actionSet.AddAction(Askers.ModifyVariable(Operation.RemoveFromArrayByValue, player));\n        actionSet.AddAction(Askers.ModifyVariable(Operation.AppendToArray, player));',
     '        actionSet.AddAction(Askers.ModifyVariable(Operation.AppendToArray, player));'),
    ('the keypad works while Interact is held', W, 'Asking.SetVariable(Element.Num(-provider.Id), player)', 'Asking.SetVariable(Element.Num(provider.Id), player)'),
    ('what was typed before stays', W, '        actionSet.AddAction(Typed.SetVariable(Element.CustomString(""), player));\n', ''),
    ('the way they faced is not kept', W, '        actionSet.AddAction(Facing.SetVariable(Element.Part("Horizontal Facing Angle Of", player), player));\n', ''),
    ('IsAsking is false until Interact is let go', W, 'Element.Compare(Element.Abs(Asking.Get(player)), Operator.Equal', 'Element.Compare(Asking.Get(player), Operator.Equal'),
    ("a player's code is the game's", W, 'Script.VarCollection.Assign(provider.Name + "Code", !provider.IsPlayer, false)', 'Script.VarCollection.Assign(provider.Name + "Code", true, false)'),

    # A save code's subroutines.
    ('values are added to the last code', W, '                : Values.SetVariable(Element.CreateArray(waiting.ToArray())));',
     '                : Values.ModifyVariable(Operation.AppendToArray, Element.CreateArray(waiting.ToArray())));'),
    ("an array first is added to the last code's values", W, '                actions.AddAction(Values.SetVariable(Element.EmptyArray()));\n                started = true;', '                started = true;'),
    ("only an array's first value", W, 'Element.ForGlobalVariable(Index.WorkshopVariable, 0, field.Length.Value, 1)', 'Element.ForGlobalVariable(Index.WorkshopVariable, 0, 1, 1)'),
    ("an array's values are not kept in their range", W, 'Operation.AppendToArray, InSpan(field, Element.ValueInArray(value, Index.Get()))', 'Operation.AppendToArray, Element.ValueInArray(value, Index.Get())'),
    ('the code is not kept', W, '        actions.AddAction(CodeOf(provider).SetVariable(Text.Get(), target));\n', ''),
    ('a wrong code sets the variables', W, '        actions.AddAction(Element.If(Sum.Get()));\n        int at = 0;', '        actions.AddAction(Element.If(Element.True()));\n        int at = 0;'),
    ("a Boolean array's values load as numbers", W, 'value = field.Kind == SaveCodeKind.Boolean ? Element.Map(slice', 'value = false ? Element.Map(slice'),
    ("an array's values don't start at their lowest", W, '                    : field.Min == 0 ? slice\n', '                    : true ? slice\n'),
    ('a Boolean loads as a number', W, 'value = field.Kind == SaveCodeKind.Boolean ? Element.Compare(stored, Operator.Equal, Element.Num(1)) : Plus(stored, field.Min);',
     'value = Plus(stored, field.Min);'),
    ("a value's lowest is not added back", W, ': Plus(stored, field.Min);', ': stored;'),
    ('every value is read from the next place', W, '            at += field.Count;\n', '            at += 1;\n'),
    ('a Number is not rounded', W, 'Plus(Element.RoundToInt(value, Rounding.Nearest), -field.Min)', 'Plus(value, -field.Min)'),
    ('a Number below its lowest', W, NUMBER_SPAN, 'SaveCodeKind.Number => Element.Min(Plus(Element.RoundToInt(value, Rounding.Nearest), -field.Min), Element.Num(field.Span - 1)),'),
    ('a Number above its highest', W, NUMBER_SPAN, 'SaveCodeKind.Number => Element.Max(Plus(Element.RoundToInt(value, Rounding.Nearest), -field.Min), Element.Num(0)),'),
    ('an enum is not kept in its range', W, '_ => Element.Min(Element.Max(Plus(value, -field.Min), Element.Num(0)), Element.Num(field.Span - 1))', '_ => Plus(value, -field.Min)'),
    ('an enum is not counted from its lowest', W, '_ => Element.Min(Element.Max(Plus(value, -field.Min), Element.Num(0))', '_ => Element.Min(Element.Max(value, Element.Num(0))'),
    ('Plus adds a number below 0', W, '_ => Element.Subtract(value, Element.Num(-number))', '_ => Element.Add(value, Element.Num(-number))'),
    ("the spec's runs are not joined", W, '            if (span == next)\n            {\n                count++;\n                continue;\n            }\n', ''),
    ("the spec's last run is left out", W, '        if (span is double final)\n            spec.AddRange([Element.Num(final), Element.Num(count)]);\n', ''),
    ('the spec has no salt', W, SPEC, SPEC.replace('Element.Num(provider.Salt)', 'Element.Num(0)')),
    ("the spec's longest code is 100", W, SPEC, SPEC.replace('Element.Num(layout.MostLength)', 'Element.Num(SaveCodeLayout.MostCharacters)')),

    # "Save codes: make".
    ('chunks take values past 2^23 (workshop)', W, 'Element.ValueInArray(Spans.Get(), Index.Get()) > SaveCodeLayout.ChunkLimit',
     'Element.ValueInArray(Spans.Get(), Index.Get()) > SaveCodeLayout.LargestSpan'),
    ('the last chunk has no digits', W, 'Element.Compare(Index.Get(), Operator.Equal, Element.CountOf(Spans.Get())),', 'Element.False(),'),
    ("Make: a digit isn't taken off the chunk", W, 'Chunk.SetVariable(Element.RoundToInt(Chunk.Get() / SaveCodeLayout.Base, Rounding.Down))', 'Chunk.SetVariable(Chunk.Get() / SaveCodeLayout.Base)'),
    ('Make: places are rounded down', W,
     'Rounding.Up)));\n        actions.AddAction(Element.End());\n        actions.AddAction(Element.End());\n        actions.AddAction(Chunk.ModifyVariable',
     'Rounding.Down)));\n        actions.AddAction(Element.End());\n        actions.AddAction(Element.End());\n        actions.AddAction(Chunk.ModifyVariable'),
    ("Make: a value isn't put in its place", W, 'Element.ValueInArray(Values.Get(), Index.Get()) * Place.Get()', 'Element.ValueInArray(Values.Get(), Index.Get())'),
    ("Make: the place doesn't grow", W,
     '        actions.AddAction(Place.ModifyVariable(Operation.Multiply, Element.ValueInArray(Spans.Get(), Index.Get())));\n        actions.AddAction(Element.End());\n\n',
     '        actions.AddAction(Element.End());\n\n'),
    ('Make: zeros at the end are kept', W, 'Element.Compare(Element.LastOf(Digits.Get()), Operator.Equal, Element.Num(0))',
     'Element.Compare(Element.LastOf(Digits.Get()), Operator.Equal, Element.Num(-1))'),
    ('Make: the check has no salt', W,
     '        actions.AddAction(Sum.SetVariable(Element.FirstOf(Spec.Get())));\n        actions.AddAction(Element.ForGlobalVariable(Index.WorkshopVariable, 0, Element.CountOf(Digits.Get()), 1));',
     '        actions.AddAction(Sum.SetVariable(Element.Num(0)));\n        actions.AddAction(Element.ForGlobalVariable(Index.WorkshopVariable, 0, Element.CountOf(Digits.Get()), 1));'),
    ('Make: the check weighs from 0', W, '(Index.Get() + 1) * Element.ValueInArray(Digits.Get(), Index.Get())', 'Index.Get() * Element.ValueInArray(Digits.Get(), Index.Get())'),
    ('Make: the check has no modulus', W, '        actions.AddAction(Sum.ModifyVariable(Operation.Modulo, Element.Num(SaveCodeLayout.CheckModulus)));\n', ''),
    ("Make: the check's digits are swapped", W,
     'Element.CreateArray(Sum.Get() % SaveCodeLayout.Base, Element.RoundToInt(Sum.Get() / SaveCodeLayout.Base, Rounding.Down))',
     'Element.CreateArray(Element.RoundToInt(Sum.Get() / SaveCodeLayout.Base, Rounding.Down), Sum.Get() % SaveCodeLayout.Base)'),
    ('Make: no dashes', W, 'Element.CustomString("-"),', 'Element.CustomString(""),'),
    ('Make: a dash first', W, 'Element.And(Index.Get() > 0, Element.Compare(Index.Get() % 4, Operator.Equal, Element.Num(0)))',
     'Element.Compare(Index.Get() % 4, Operator.Equal, Element.Num(0))'),

    # "Save codes: check".
    ('Check: characters not in codes are read', W, 'actions.AddAction(Element.If(Start.Get() >= 0));', 'actions.AddAction(Element.If(Element.True()));'),
    ("Check: the check's own digits are weighed", W, CHECK_WEIGHT, '(Element.CountOf(Digits.Get()) - 1) * Start.Get()'),
    ('Check: the weights are one less', W, CHECK_WEIGHT, 'Element.Max(Element.CountOf(Digits.Get()) - 2, Element.Num(0)) * Start.Get()'),
    ('Check: one character is a code', W, 'Element.CountOf(Digits.Get()) >= 2,', 'Element.CountOf(Digits.Get()) >= 1,'),
    ('Check: a code too long is right', W,
     'Element.And(Element.CountOf(Digits.Get()) >= 2, Element.CountOf(Digits.Get()) <= Element.ValueInArray(Spec.Get(), Element.Num(1))),',
     'Element.CountOf(Digits.Get()) >= 2,'),
    ('Check: no modulus', W, '                Sum.Get() % SaveCodeLayout.CheckModulus,', '                Sum.Get(),'),
    ("Check: the check's digits are swapped", W, 'Element.FirstOf(Digits.Get()) + Element.ValueInArray(Digits.Get(), Element.Num(1)) * SaveCodeLayout.Base',
     'Element.FirstOf(Digits.Get()) * SaveCodeLayout.Base + Element.ValueInArray(Digits.Get(), Element.Num(1))'),
    ("Check: the check's digits are read as values", W,
     '        actions.AddAction(Digits.SetVariable(Element.Slice(Digits.Get(), Element.Num(2), Element.Num(Constants.MAX_ARRAY_LENGTH))));\n', ''),
    ('Check: the first chunk starts at the last digit', W, '        actions.AddAction(Start.SetVariable(Element.Num(0)));\n', ''),
    ("Check: a digit's place doesn't grow", W, '        actions.AddAction(Inner.ModifyVariable(Operation.Multiply, Element.Num(SaveCodeLayout.Base)));\n', ''),
    ("Check: a digit isn't put in its place", W, 'Element.FirstOf(Digits.Get()) * Inner.Get()', 'Element.FirstOf(Digits.Get())'),
    ('Check: the same digit again', W, '        actions.AddAction(Digits.ModifyVariable(Operation.RemoveFromArrayByIndex, Element.Num(0)));\n', ''),
    ('Check: places are rounded down', W,
     'Rounding.Up)));\n        actions.AddAction(Element.End());\n        actions.AddAction(Element.ForGlobalVariable(Inner',
     'Rounding.Down)));\n        actions.AddAction(Element.End());\n        actions.AddAction(Element.ForGlobalVariable(Inner'),
    ("Check: a chunk's values from the first", W, 'Element.ForGlobalVariable(Inner.WorkshopVariable, Start.Get(), Index.Get(), 1)', 'Element.ForGlobalVariable(Inner.WorkshopVariable, 0, Index.Get(), 1)'),
    ('Check: a value is the whole chunk', W, 'Operation.AppendToArray, Chunk.Get() % Element.ValueInArray(Spans.Get(), Inner.Get())', 'Operation.AppendToArray, Chunk.Get()'),
    ("Check: the next chunk starts at the first", W, '        actions.AddAction(Start.SetVariable(Index.Get()));\n', ''),
    ("Check: the place doesn't grow", W,
     '        actions.AddAction(Place.ModifyVariable(Operation.Multiply, Element.ValueInArray(Spans.Get(), Index.Get())));\n        actions.AddAction(Element.End());\n        actions.AddAction(Element.End());\n        Finish(rule);',
     '        actions.AddAction(Element.End());\n        actions.AddAction(Element.End());\n        Finish(rule);'),

    # The spans, from the spec.
    ('the spans pile up', W, '        actions.AddAction(Spans.SetVariable(Element.EmptyArray()));\n', ''),
    ('each span once', W, 'Element.ValueInArray(Spec.Get(), Index.Get() + 1), 1)', 'Element.Num(1), 1)'),
    ('the salt is a span', W, 'Element.ForGlobalVariable(Index.WorkshopVariable, 2, Element.CountOf(Spec.Get()), 2)', 'Element.ForGlobalVariable(Index.WorkshopVariable, 0, Element.CountOf(Spec.Get()), 2)'),

    # The keypad.
    ('the askers start as 0', W, '        Script.InitialGlobal.ActionSet.AddAction(Askers.SetVariable(Element.EmptyArray()));\n', ''),
    ('row 4 has 5 keys', W, '        actions.AddAction(Element.SkipIf(Element.And(key >= 20, Element.Compare(key % 2, Operator.Equal, Element.Num(0))), Element.Num(1)));\n', ''),
    ('the ready rule is for everyone', W, '        ready.Conditions.Add(new Condition(Asking.Get(), Operator.LessThan, Element.Num(0)));\n', ''),
    ("the ready rule doesn't wait for Interact to be let go", W,
     '        ready.Conditions.Add(new Condition(Element.Part("Is Button Held", Element.EventPlayer(), Interact()), Operator.Equal, Element.False()));\n', ''),
    ('a press types before Interact is let go', W, 'new Condition(Asking.Get(), Operator.GreaterThan, Element.Num(0))', 'new Condition(Asking.Get(), Operator.NotEqual, Element.Num(0))'),
    ('letting go presses', W, 'press.Conditions.Add(new Condition(Element.Part("Is Button Held", Element.EventPlayer(), Interact()), Operator.Equal, Element.True()));',
     'press.Conditions.Add(new Condition(Element.Part("Is Button Held", Element.EventPlayer(), Interact()), Operator.Equal, Element.False()));'),
    ("X can't be typed", W, 'actions.AddAction(Element.If(Start.Get() < 20));', 'actions.AddAction(Element.If(Start.Get() < 19));'),
    ('BACK takes two', W, 'Element.StringLength(typed) - 1', 'Element.StringLength(typed) - 2'),
    ('DONE with nothing typed loads it', W, 'actions.AddAction(Element.If(Element.StringLength(typed) > 0));', 'actions.AddAction(Element.If(Element.True()));'),
    ("DONE loads another player's", W, '        actions.AddAction(Player.SetVariable(player));\n        actions.AddAction(Text.SetVariable(typed));', '        actions.AddAction(Text.SetVariable(typed));'),
    ('DONE loads every save code asked for', W, [
        ('            if (asked.Count > 1)\n            {', '            if (asked.Count > 2)\n            {'),
        ('        if (asked.Count > 1)\n            actions.AddAction(Element.End());', '        if (asked.Count > 2)\n            actions.AddAction(Element.End());')]),
    ("DONE loads the first save code's", W, 'Element.Num(asked[i].Id)', 'Element.Num(asked[0].Id)'),
    ('the messages are swapped', W, 'Element.CustomString("Save code loaded"),\n            Element.CustomString("That code is wrong: check it and try again")',
     'Element.CustomString("That code is wrong: check it and try again"),\n            Element.CustomString("Save code loaded")'),
    ('a wrong code closes the keypad', W, '        actions.AddAction(Element.AbortIf(Element.Not(Sum.Get())));\n', ''),
    ("DONE doesn't take the keypad away", W, '        actions.AddAction(Askers.ModifyVariable(Operation.RemoveFromArrayByValue, player));\n        actions.AddAction(Element.Part("Wait Until"',
     '        actions.AddAction(Element.Part("Wait Until"'),
    ('IsAsking is false while Interact is still held', W, '        actions.AddAction(Element.Part("Wait Until", Element.Not(Element.Part("Is Button Held", player, Interact())), Element.Num(99999)));\n', ''),
    ('a keypad asked for meanwhile is closed', W, '        actions.AddAction(Element.SkipIf(Element.Contains(Askers.Get(), player), Element.Num(1)));\n', ''),
    ('the keypad stays asking', W, '        actions.AddAction(Asking.SetVariable(Element.Num(0)));\n        actions.AddAction(Element.End());\n        Finish(press);',
     '        actions.AddAction(Element.End());\n        Finish(press);'),

    # The key aimed at.
    ('the rows are one off', W, AIMED, AIMED.replace('(row + 2)', '(row + 1)')),
    ('the columns are mirrored', W, AIMED, AIMED.replace('(Element.Num(2) - turned)', '(Element.Num(2) + turned)')),
    ('the aim is not kept on the keypad', W, f'Element.Min(Element.Max({STEPS}, Element.Num(-2)), Element.Num(2))', STEPS),
    ('the aim is rounded down', W, STEPS, STEPS.replace('Nearest', 'Down')),
    ('the aim is rounded up', W, STEPS, STEPS.replace('Nearest', 'Up')),
    ("the turn doesn't wrap at 180", W, 'Element.Part("Angle Difference", Facing.Get(player), Element.Part("Horizontal Facing Angle Of", player))',
     'Element.Part("Horizontal Facing Angle Of", player) - Facing.Get(player)'),

    # The emulator.
    ('any button held is Interact', E, '                    && held.HeldButtons.Contains(button))),', '                    && held.HeldButtons.Count > 0)),'),
    ('the vertical facing is the horizontal', E, '?.VerticalFacing ?? 0)', '?.HorizontalFacing ?? 0)'),
]


def run(command, cwd):
    return subprocess.run(command, cwd=cwd, env=ENV, capture_output=True, text=True)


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
                print(f'{number:3} {MUTATIONS[number - 1][0]}: the place is there {counts} times', flush=True)
        print('checked', len(chosen), flush=True)
        return
    survived = []
    for number in chosen:
        label = MUTATIONS[number - 1][0]
        path, original, text, counts = mutated(number)
        if text is None:
            print(f'{number:3} {label}: the place is not there once ({counts})', flush=True)
            survived.append(number)
            continue
        try:
            path.write_bytes(text.encode())
            build = run(['dotnet', 'build'], TESTS)
            if build.returncode != 0:
                print(f'{number:3} {label}: KILLED (does not build)', flush=True)
                continue
            test = run(['timeout', '600', 'dotnet', 'test', '--no-build', '--filter', FILTER], TESTS)
            failed = [line.strip() for line in test.stdout.splitlines() if line.strip().startswith('Failed ')]
            if test.returncode != 0:
                print(f'{number:3} {label}: KILLED by {len(failed)}: {"; ".join(failed)[:300]}', flush=True)
            else:
                print(f'{number:3} {label}: SURVIVED', flush=True)
                survived.append(number)
        finally:
            path.write_bytes(original)
    print('survived:', survived or 'none', flush=True)
    run(['dotnet', 'build'], TESTS)


if __name__ == '__main__':
    main()

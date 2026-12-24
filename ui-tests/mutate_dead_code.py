"""Mutation check for dead code (#35: Parse/DeadCode.cs, and what it asks of the translation, the optimizer, the parser,
the declarations and the language server): breaks one place of the compiler at a time, builds the tests, runs
DeadCodeTest with TestsTest and reports whether the tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_dead_code.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- The editor's parts (UiCompile's deadCode, UiBuild's remove_dead_code, the Build box line, tags and the Dead code page)
  are left to the browser test, test_dead_code.py.
- UseValues' "test" for an action's first value: DecideOne works the same tests out itself (a variable starts at 0, so
  one alone can only be worked out false, and an If, While or Skip If never true goes either way).
- A title that is a subroutine: a subroutine rule has no conditions, and Tidy never takes one out.
- The For loop's "Loop: false" in LeaveOutSets: Scan marks a For loop's variable used, so its sets never go.
- Structure's "an Else after the Else" and "a block left open": the compiler never makes either.
- CountValue's whole-number test: the compiler's skips count whole actions.
- The empty-subroutine test's Untouched: a subroutine with no actions that is disabled does nothing when called either.
- "if (!Ran) return findings": with dead code left in nothing is found, so there is nothing to tell either way.
- CodeLens's "leftOut = false" when counted again: a lens is counted once a compile.

Survive, and kept (run 2026-12-23: the others are caught; these change nothing a program can see):
- "an untouched rule's sets aren't kept" and "a kept set isn't used": a disabled rule's sets stay either way (LeaveOutSets
  skips the rule), a lobby setting's and a For loop's too, and what they set is counted among the variable's values
  as any set's is. Only another set of the same variable could go, and nothing reads it. Kept so the variables of what
  is left as it is are left as they are.
- "a set with a lobby setting goes" (LeaveOutSets): Scan marks the variable used, so the set stays, as with the For
  loop's "Loop: false" above.
- "a set at a place not worked out spreads nothing", "a collection read whole spreads nothing", "a spread collection's
  places don't feed", "Declarations: a spread collection's places go" and "Declarations: a collection read whole
  doesn't spread": the compiler gives each variable in an extended collection a place written as a number (checked on
  zombies, and on extended arrays, arrays of arrays, loops, foreach and player variables), so no program spreads one.
  Kept in case one does.
- "And: both true is not true", "Or: one true is not enough" and "Or: both false is not false": the parts are worked out
  to True or False one by one, then the optimizer folds True && True, True || x and False || False the same.
- "CanTakeOut: the actions as made needn't line up" and "CanTakeOut: a marker without the actions as made is fine":
  markers come only from TranslateRule, which keeps a rule's actions as made, and map builds and the optimizer change
  actions where they are, so the two line up. "CanTakeOut: a marker kept elsewhere is fine": the compiler puts
  markers only in a skip's count or a switch's table of counts (TranslateRule.cs, PatternBuilders.cs), which
  SkipCounts reads. Kept against later changes.
- "Value In Array: a switch's marker is cast to an element": Index Of Array Value never folds, so no switch's table is
  read at a place the optimizer knows.
"""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~DeadCodeTest|FullyQualifiedName~TestsTest'

DC = 'Parse/DeadCode.cs'
OP = 'Elements/Optimize.cs'
P = 'Compiler/Parse/Parser.cs'
IF = 'Parse/IfAction.cs'
TR = 'Parse/Translate.cs'
RA = 'Parse/RuleAction.cs'
UF = 'Parse/Functions/Builder/User/UserFunctionController.cs'
SB = 'Parse/Functions/Builder/SubroutineBuilder.cs'
RU = 'Elements/Rule.cs'
VC = 'Parse/Variables/Workshop/VarCollection.cs'
SC = 'Parse/SubroutineCollection.cs'
CL = 'Parse/CodeLens.cs'
LS = 'Language Server/Model/IScriptCompiler.cs'
ST = 'Parse/Settings.cs'

KEPT_IF = 'if (write.Target is not Place target || untouched || write.Loop || write.Effect)'
AND = 'return a == false || b == false ? false : a == true && b == true ? true : null;'
OR = 'return a == true || b == true ? true : a == false && b == false ? false : null;'
EQUAL = 'return a.Boolean == b.Boolean || numbers == (a.Truthy == b.Truthy) ? numbers : null;'
LANDS = 'if (remove.Contains(landing) && landing != first && landing != last && from.Any(skip => !remove.Contains(skip)))'
TIDY_RULE = 'if (rule.Actions.Length == 0 && rule.RuleType != RuleType.Subroutine && !_titles.Contains(rule))'
DECIDE_RULES = 'if (Untouched(rule) || _titles.Contains(rule) || rule.Conditions is null || rule.Conditions.Length == 0)'
KEEP_ONLY = 'Variables.KeepOnly(variables.Contains, (isGlobal, index) => spread[isGlobal ? 0 : 1] || places.Contains((isGlobal, index)));'
UNCALLED = 'if (rule.RuleType == RuleType.Subroutine && !Untouched(rule) && !facts.Called.Contains(rule.Subroutine))'
SKIP_OF_NOTHING = 'if (actions[i].Function.Name is "Skip" or "Skip If" && SkipCounts(actions[i]).All(count => CountValue(count.Count) == 0))'
EMPTY_IF = 'if (Enumerable.Range(0, chain.Headers.Count).All(part => chain.BodyEnd(part) == chain.Headers[part] + 1))'
RUNS = 'if (Settings.OptimizeOutput && Settings.RemoveDeadCode && !MeasuringPackage)'
NEUTRAL = 'if (Value.Of(p[i]) is Value known && known.Truthy == (element.Function.Name == "And") && p[1 - i] is Element other)'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # The pass.
    ('it is done once', DC, 'for (int pass = 0; pass < MaxPasses; pass++)', 'for (int pass = 0; pass < 1; pass++)'),
    ('the declarations go before the names', DC, '        Report();\n        Declarations(working);\n', '        Declarations(working);\n        Report();\n'),
    ('no titles', DC, 'if ((rule.Actions?.Length ?? 0) == 0 && rule.RuleType != RuleType.Subroutine)', 'if (false)'),

    # The values a variable may hold.
    ('True is a number', DC, 'Element { Function.Name: "True" } => new Value(true, 1),', 'Element { Function.Name: "True" } => new Value(false, 1),'),
    ('== compares numbers only', DC, EQUAL, 'return numbers;'),
    ('== compares by whether each is true', DC, EQUAL, 'return a.Boolean == b.Boolean ? numbers : a.Truthy == b.Truthy;'),
    ('an order of a Boolean is of numbers', DC, '        if (left.Boolean || right.Boolean)\n            return null;\n', ''),
    ("a variable doesn't start at 0", DC, 'public readonly HashSet<Value> Set = [Value.Zero];', 'public readonly HashSet<Value> Set = [];'),
    ('AlwaysZero: a variable that may hold anything is 0', DC, 'public bool AlwaysZero => !Any && Set.Count == 1', 'public bool AlwaysZero => Set.Count == 1'),
    ('Possible: anything is its values set', DC, 'return values.Any ? null : values.Set;', 'return values.Set;'),

    # Scan: what is used, set and fed.
    ('conditions use nothing', DC, 'Reads(condition.Element, facts, place => facts.Used.Add(place));', 'Reads(condition.Element, facts, place => { });'),
    ('actions use nothing', DC, '                    Reads(action, facts, place => facts.Used.Add(place));\n                    continue;', '                    continue;'),
    ("an untouched rule's sets aren't kept", DC, KEPT_IF, KEPT_IF.replace(' || untouched', '')),
    ("a For loop's variable isn't kept", DC, KEPT_IF, KEPT_IF.replace(' || write.Loop', '')),
    ("a set with a lobby setting isn't kept", DC, KEPT_IF, KEPT_IF.replace(' || write.Effect', '')),
    ("a kept set's values are known", DC, '                        facts.Used.Add(kept);\n                        facts.ValuesOf(kept).Any = true;\n', '                        facts.Used.Add(kept);\n'),
    ("a kept set isn't used", DC, '                        facts.Used.Add(kept);\n                        facts.ValuesOf(kept).Any = true;\n', '                        facts.ValuesOf(kept).Any = true;\n'),
    ("a kept set's reads aren't used", DC, '                    foreach (var read in write.Reads)\n                        Reads(read, facts, place => facts.Used.Add(place));\n                    continue;', '                    continue;'),
    ("a set's reads don't feed", DC, '                foreach (var read in write.Reads)\n                    Reads(read, facts, place => feeds.Add(place));\n', ''),
    ("a set's value isn't one it may hold", DC, '                    values.Set.Add(value);', '                    { }'),
    ('a set of a value worked out at runtime is known', DC, '                else if (!write.KeepsValue)\n                    values.Any = true;\n', ''),
    ('Stop Chasing changes the value', DC, 'else if (!write.KeepsValue)', 'else'),
    ('a set at a place not worked out spreads nothing', DC, '                    facts.Spread[collection.IsGlobal ? 0 : 1] = true;\n', ''),
    ('a collection read whole spreads nothing', DC, 'facts.Spread[variable.IsGlobal ? 0 : 1] = true;', '{ }'),
    ("a spread collection's places don't feed", DC, '                facts.Used.Add(place);\n                facts.ValuesOf(place).Any = true;\n', '                facts.ValuesOf(place).Any = true;\n'),
    ("what used variables' values read is used one step only", DC, '                    if (facts.Used.Add(fed))\n                        stack.Push(fed);', '                    facts.Used.Add(fed);'),
    ('nothing feeds', DC, 'var stack = new Stack<Place>(facts.Used);', 'var stack = new Stack<Place>();'),

    # Decide: tests worked out.
    ('Compare: a pair the game may compare either way is false', DC, 'if (Compare(a, compare.Operator, b) is not bool answer) return null;',
     'bool answer = Compare(a, compare.Operator, b) ?? false;'),
    ('Compare: the first pair decides', DC, '                            if (result is null) result = answer;\n                            else if (result != answer) return null;',
     '                            return answer;'),
    ("Not isn't turned over", DC, 'return !Decide(p[0], facts);', 'return Decide(p[0], facts);'),
    ('And: one false is not enough', DC, AND, AND.replace('a == false || b == false', 'a == false && b == false')),
    ('And: both true is not true', DC, AND, 'return a == false || b == false ? false : null;'),
    ('Or: one true is not enough', DC, OR, OR.replace('a == true || b == true', 'a == true && b == true')),
    ('Or: both false is not false', DC, OR, 'return a == true || b == true ? true : null;'),
    ('a variable as a test: one true value is enough', DC, 'if (values.All(value => value.Truthy)) return true;', 'if (values.Any(value => value.Truthy)) return true;'),
    ('a variable as a test: one false value is enough', DC, 'if (values.All(value => !value.Truthy)) return false;', 'if (values.Any(value => !value.Truthy)) return false;'),
    ('< is <=', DC, 'Operator.LessThan => left.Number < right.Number,', 'Operator.LessThan => left.Number <= right.Number,'),
    ('<= is <', DC, 'Operator.LessThanOrEqual => left.Number <= right.Number,', 'Operator.LessThanOrEqual => left.Number < right.Number,'),
    ('> is >=', DC, 'Operator.GreaterThan => left.Number > right.Number,', 'Operator.GreaterThan => left.Number >= right.Number,'),
    ('>= is >', DC, '_ => left.Number >= right.Number,', '_ => left.Number > right.Number,'),
    ('!= is ==', DC, 'equal == (op == Operator.Equal)', 'equal'),

    # UseValues and Replace.
    ("uses of a variable always 0 aren't 0", DC, '            _reasons.TryAdd(place, "unset");\n            return Element.Num(0);', '            _reasons.TryAdd(place, "unset");\n            return null;'),
    ('a variable always 0 has no reason', DC, '            _reasons.TryAdd(place, "unset");\n', ''),
    ("a comparison in a value isn't worked out", DC, 'if ((test || element.Function.Name == "Compare") && Decide(element, facts) is bool decided)',
     'if (test && Decide(element, facts) is bool decided)'),
    ("the parts of !, && and || aren't tests", DC, 'bool partsAreTests = element.Function.Name is "Not" or "And" or "Or";', 'bool partsAreTests = false;'),
    ("an If-Then-Else's test isn't one", DC, '(element.Function.Name == "If-Then-Else" && i == 0)', 'false'),
    ('False || x stays', DC, NEUTRAL, 'if (false)'),
    ('True || x is x', DC, NEUTRAL, NEUTRAL.replace('known.Truthy == (element.Function.Name == "And")', 'known.Truthy != (element.Function.Name == "And")')),
    ('False || x is x in a value too', DC, 'if (test && p.Length == 2 && element.Function.Name is "And" or "Or")', 'if (p.Length == 2 && element.Function.Name is "And" or "Or")'),
    ("UseValues: an untouched rule's values are worked out", DC, '            if (Untouched(rule))\n                continue;\n            if (rule.Conditions is not null)', '            if (rule.Conditions is not null)'),

    # DecideRules.
    ('a condition never true is kept', DC, '                    case false: never = true; break;', '                    case false: kept.Add(condition); break;'),
    ('a condition always true is kept', DC, '                    case true: break;', '                    case true: kept.Add(condition); break;'),
    ("a rule that never runs isn't told", DC, '                NeverRun.Add(rule.Name);\n', ''),
    ("an untouched rule's conditions are worked out", DC, DECIDE_RULES, DECIDE_RULES.replace('Untouched(rule) || ', '')),
    ("a title's conditions are worked out", DC, DECIDE_RULES, DECIDE_RULES.replace(' || _titles.Contains(rule)', '')),

    # DecideBranches and DecideOne.
    ("branches of a rule that can't lose actions are worked out", DC, '            if (Untouched(rule) || !CanTakeOut(rule))\n                continue;\n            // One at a time',
     '            if (Untouched(rule))\n                continue;\n            // One at a time'),
    ('a Skip If, Abort If or Loop If always true goes', DC, '"Skip If" or "Abort If" or "Loop If" && Decide(actions[i].ParameterValues[0], facts) == false)',
     '"Skip If" or "Abort If" or "Loop If" && Decide(actions[i].ParameterValues[0], facts) == true)'),
    ('a while never true is kept', DC, '            if (Decide(actions[loop.Start].ParameterValues[0], facts) == false)', '            if (false)'),
    ("a part always true doesn't end the if", DC, '                if (decisions[part] == true) break;\n', ''),
    ('a first part always true keeps its test', DC, '                remove.ExceptWith(Range(chain.Headers[kept[0]] + 1, chain.BodyEnd(kept[0]) - 1));',
     '                remove.ExceptWith(Range(chain.Headers[kept[0]], chain.BodyEnd(kept[0]) - 1));'),
    ("a first part always true loses its actions", DC, '                remove.ExceptWith(Range(chain.Headers[kept[0]] + 1, chain.BodyEnd(kept[0]) - 1));\n', ''),
    ("the first part left isn't made the If", DC, '                if (first.Function.Name != "If")\n                    replace[chain.Headers[kept[0]]] = Element.If(first.ParameterValues[0]).AddComment(first.Comment);\n', ''),
    ("a later part always true isn't made the Else", DC,
     '                if (kept.Count > 1 && decisions[last] == true && actions[chain.Headers[last]].Function.Name != "Else")\n                    replace[chain.Headers[last]] = Element.Else().AddComment(actions[chain.Headers[last]].Comment);\n', ''),
    ("a skip landing inside doesn't keep the if", DC, '            if (Lands(landings, remove, chain.Headers[0], chain.End))\n                continue;\n', ''),
    ('the parts that never run count as one', DC, '            Branches += decisions.Count - kept.Count;', '            Branches++;'),
    ("an if's parts left out aren't counted", DC,
     '                        _ifCounts[track.Source].Removed[parts[part]] = _ifCounts[track.Source].Removed.GetValueOrDefault(parts[part]) + 1;', '                        { }'),
    ("the If left forgets its parts", DC, '                    _ifs[newFirst] = new IfTrack(track.Source, kept.Select(part => parts[part]).ToArray());', '                    { }'),
    ("the If left's parts count from 0", DC, 'var parts = track.Parts ?? Enumerable.Range(0, chain.Headers.Count).ToArray();', 'var parts = Enumerable.Range(0, chain.Headers.Count).ToArray();'),

    # Lands and Landings.
    ('Lands: landing on the test or the End keeps it', DC, LANDS, 'if (remove.Contains(landing) && from.Any(skip => !remove.Contains(skip)))'),
    ('Lands: a skip inside keeps it', DC, LANDS, 'if (remove.Contains(landing) && landing != first && landing != last)'),
    ('Landings: a skip lands one early', DC, '                    if (!landings.TryGetValue(i + 1 + value, out var from))\n                        landings[i + 1 + value] = from = new();',
     '                    if (!landings.TryGetValue(i + value, out var from))\n                        landings[i + value] = from = new();'),

    # LeaveOutUncalled.
    ('subroutines nothing calls stay', DC, UNCALLED, 'if (false)'),
    ("a subroutine nothing calls isn't told", DC, '                NeverCalled.Add(rule.Name);\n', ''),
    ('calls of empty subroutines stay', DC, '                if (calls.Count > 0)\n                {\n                    TakeOut(rule, calls);', '                if (false)\n                {\n                    TakeOut(rule, calls);'),

    # LeaveOutSets.
    ('sets of variables never used stay', DC, '{ Target: Place target, Loop: false, Effect: false } && !facts.IsUsed(target))', '{ Target: Place target, Loop: false, Effect: false } && false)'),
    ('a set with a lobby setting goes', DC, '{ Target: Place target, Loop: false, Effect: false }', '{ Target: Place target, Loop: false }'),
    ('a variable never used has no reason', DC, '                    _reasons.TryAdd(target, "unused");\n', ''),
    ("sets in a rule that can't lose actions go", DC, '            if (Untouched(rule) || !CanTakeOut(rule))\n                continue;\n            var dead = new HashSet<int>();',
     '            if (Untouched(rule))\n                continue;\n            var dead = new HashSet<int>();'),

    # Tidy.
    ('a title goes', DC, TIDY_RULE, TIDY_RULE.replace(' && !_titles.Contains(rule)', '')),
    ('a subroutine with nothing left goes', DC, TIDY_RULE, TIDY_RULE.replace(' && rule.RuleType != RuleType.Subroutine', '')),
    ('a rule with nothing left stays', DC, TIDY_RULE, 'if (false)'),
    ("a rule with nothing left isn't told", DC, '                NothingLeft.Add(rule.Name);\n', ''),
    ("a rule that can't lose actions is tidied", DC, '            if (CanTakeOut(rule))\n                while (TidyOne(rule))', '            while (TidyOne(rule))'),
    ("an Abort at a subroutine's end goes", DC, 'if (actions[^1].Function.Name == "Abort" && rule.RuleType != RuleType.Subroutine)', 'if (actions[^1].Function.Name == "Abort")'),
    ('an Abort at the end stays', DC, 'if (actions[^1].Function.Name == "Abort" && rule.RuleType != RuleType.Subroutine)', 'if (false)'),
    ('a skip of nothing stays', DC, SKIP_OF_NOTHING, 'if (false)'),
    ("a switch's skip with one count of nothing goes", DC, SKIP_OF_NOTHING, SKIP_OF_NOTHING.replace('.All(', '.Any(')),
    ('an if with nothing in it stays', DC, EMPTY_IF, 'if (false)'),
    ('an if with one part empty goes', DC, EMPTY_IF, EMPTY_IF.replace('.All(', '.Any(')),
    ('an empty part at the end stays', DC, 'if (last > 0 && chain.BodyEnd(last) == chain.Headers[last] + 1)', 'if (false)'),

    # The actions of a rule.
    ("Structure: a For isn't a block", DC, '                    open.Push(("For", i, []));\n', ''),
    ("SkipCounts: a switch's counts aren't each", DC, 'if (count is Element { Function.Name: "Value In Array", ParameterValues: [Element { Function.Name: "Array" } array, _] })',
     'if (count is Element { Function.Name: "Value In Arrays", ParameterValues: [Element { Function.Name: "Array" } array, _] })'),
    ("CountValue: a marker's count isn't known", DC, 'DynamicSkip skip => skip.Value(),', 'DynamicSkip skip => null,'),
    ("CanTakeOut: the actions as made needn't line up", DC, 'if (rule.Made is not null && rule.Made.Count(item => item.IsAction) != rule.Actions.Length)\n            return false;',
     'if (false)\n            return false;'),
    ('CanTakeOut: a marker without the actions as made is fine', DC, 'if (count is DynamicSkip && rule.Made is null) return false;', '{ }'),
    ('CanTakeOut: any count is fine', DC, 'if (count is not (DynamicSkip or NumberElement) || CountValue(count) is null) return false;', '{ }'),
    ('CanTakeOut: a marker kept elsewhere is fine', DC, '            if (DynamicSkips(action) != counted)\n                return false;\n', ''),
    ("TakeOut: a skip over what is taken out skips as many", DC, '                    if (over > 0)\n                        parent.ParameterValues[position] = Element.Num(span - over);\n', ''),
    ('TakeOut: the last action skipped is left out of the count', DC, 'int over = indexes.Count(index => index > i && index <= i + span);', 'int over = indexes.Count(index => index > i && index < i + span);'),
    ("TakeOut: the actions as made keep them", DC, '                if (item.IsAction && indexes.Contains(action++))\n                    continue;\n', ''),

    # Declarations.
    ('Declarations: every variable stays', DC, KEEP_ONLY, KEEP_ONLY.replace('Variables.KeepOnly(variables.Contains,', 'Variables.KeepOnly(_ => true,')),
    ("Declarations: every place stays", DC, KEEP_ONLY, 'Variables.KeepOnly(variables.Contains, (isGlobal, index) => true);'),
    ("Declarations: a spread collection's places go", DC, KEEP_ONLY, KEEP_ONLY.replace('spread[isGlobal ? 0 : 1] || ', '')),
    ('Declarations: every subroutine stays', DC, 'script.SubroutineCollection.KeepOnly(subroutine => subroutines.Contains(subroutine.Name));', 'script.SubroutineCollection.KeepOnly(subroutine => true);'),
    ("Declarations: a place read isn't named", DC, '                        places.Add((place.Variable.IsGlobal, place.Index));\n                        if (player is not null) Name(player);',
     '                        if (player is not null) Name(player);'),
    ("Declarations: a place set isn't named", DC, '                    if (WriteOf(element) is { Target: Place { Index: >= 0 } target })\n                        places.Add((target.Variable.IsGlobal, target.Index));\n', ''),
    ("Declarations: the player of an extended read isn't named", DC, '                        if (player is not null) Name(player);\n', ''),
    ("Declarations: a collection read whole doesn't spread", DC,
     '                        if (part is WorkshopVariable variable && IsCollection(variable) && !(WriteOf(element) is { Target.Index: >= 0 }))\n                            spread[variable.IsGlobal ? 0 : 1] = true;\n', ''),
    ("VarCollection: the others don't close up", VC, '                    for (int i = 0; i < ordered.Count; i++)\n                        ordered[i].ID = i;', ''),
    ('VarCollection: a variable given its place goes', VC, '!keep(variable) && !placed.Contains(variable) && ', '!keep(variable) && '),
    ("SubroutineCollection: the others don't close up", SC, '                for (int i = 0; i < Subroutines.Count; i++)\n                    Subroutines[i].ID = i;', ''),

    # Report, NameOf and the lenses.
    ('Report: the reasons are swapped', DC, '(reason == "unused" ? NeverUsed : NeverSet).Add(NameOf(place));', '(reason == "unset" ? NeverUsed : NeverSet).Add(NameOf(place));'),
    ("Report: a lens isn't told it is left out", DC, '            if (kept.Count == 0) lens.LeftOut();', '            if (kept.Count == 0) { }'),
    ("Report: a lens isn't counted again", DC, '            else lens.RulesParsed(kept, template);', '            else { }'),
    ('NameOf: a place of a collection has no name', DC, ': Variables.ExtendedName(place.Variable.IsGlobal, place.Index) ?? $"{place.Variable.Name}[{place.Index}]";',
     ': $"{place.Variable.Name}[{place.Index}]";'),
    ("CodeLens: a lens left out counts", CL, 'string title = leftOut ? "left out: never runs or does nothing" : elementCount == -1 ?', 'string title = elementCount == -1 ?'),
    ("Translate: the lenses aren't counted again", TR, '                        DeadCode.Counted(ostwRule.ElementCountLens, made, ostwRule.Template is not null);\n', ''),

    # Findings, for the editor and VS Code.
    ("Findings: an extended collection's variable isn't found", DC,
     ': reference.Index.Length == 1 && PlaceAt(reference.Index[0]) is int index ? new Place(reference.WorkshopVariable, index) : null;', ': null;'),
    ('Findings: a template is told when one of its rules is left out', DC, '            if (group.Count() < _made.GetValueOrDefault(group.Key))\n                continue;\n', ''),
    ("Findings: a rule that never runs is said to do nothing", DC, 'string kind = NeverRun.Contains(rule.Name) ? "never runs" : NeverCalled.Contains(rule.Name) ? "uncalled" : "nothing left";',
     'string kind = NeverCalled.Contains(rule.Name) ? "uncalled" : "nothing left";'),
    ('Findings: a part left out once is told', DC, 'if (removed >= count.Translations && source.PartRange(part) is DocRange range)', 'if (removed > 0 && source.PartRange(part) is DocRange range)'),
    ("Findings: a rule is named as the workshop has it", DC, 'findings.Add(new(kind, group.Key.Written ?? rule.Name,', 'findings.Add(new(kind, rule.Name,'),
    ("RuleAction: a rule's place isn't kept", RA, '                Origin = new RuleOrigin(parseInfo.Script.Uri, nameRange, ruleContext.Range, Name);', '                Origin = null;'),
    ("Translate: the rules made lose their place", TR, '                            newRule.Origin = ostwRule.Origin;\n', ''),
    ("Rule.Optimized: the place is lost", RU, '            optimized.Origin = Origin;\n', ''),
    ("SubroutineBuilder: a subroutine's place isn't kept", SB, '            translatedRule.Origin = _context.Origin;\n', ''),
    ("UserFunctionController: a subroutine is named by its rule", UF, '_function.Provider.Context.Range, _function.Provider.Name)', '_function.Provider.Context.Range)'),
    ("IfAction: the If isn't told", IF, '            actionSet.DeltinScript.DeadCode.Translated(newIf, this);\n', ''),
    ("IfAction: an else if's range is the else's", IF, ': part <= _context.ElseIfs.Count ? _context.ElseIfs[part - 1].Range', ': part <= _context.ElseIfs.Count ? _context.Else?.Range'),
    ("Parser: an else's range starts at its block", P, "                // Each part's range starts at its 'else' (DeadCode.cs tells where a part never runs).\n                StartNodeAtLast();\n", ''),
    ("IScriptCompiler: a variable always 0 is faded", LS, 'unnecessary = finding.Kind != "unset"', 'unnecessary = true'),
    ('HintOf: a part of an if is said to have a condition', DC, '"branch" => "Never runs: its test always comes out the same', '"branchy" => "Never runs: its test always comes out the same'),

    # When it runs.
    ('Translate: it runs when measuring a package', TR, RUNS, RUNS.replace(' && !MeasuringPackage', '')),
    ('Translate: it runs without optimize_output', TR, RUNS, RUNS.replace('Settings.OptimizeOutput && ', '')),
    ('Translate: remove_dead_code is ignored', TR, RUNS, RUNS.replace(' && Settings.RemoveDeadCode', '')),
    ('Settings: off unless ds.toml says', ST, 'public bool RemoveDeadCode { get; set; } = true;', 'public bool RemoveDeadCode { get; set; } = false;'),
    ('reset_nonpersistent is ignored', DC, 'var facts = new Facts { NoValues = script.Settings.ResetNonpersistent };', 'var facts = new Facts();'),

    # The optimizer's folds that dead code needs.
    ('Divide: 5 / 0 is Infinity', OP, 'op      : (a, b) => b == 0 ? 0 : a / b,', 'op      : (a, b) => a / b,'),
    ('Modulo: 5 % 0 is NaN', OP, 'return b.Value == 0 ? 0 : a.Value % b.Value;', 'return a.Value % b.Value;'),
    ('Modulo: 1 % x is 1', OP, 'if (a != null && a.Value == 0) return 0;', 'if (a != null && a.Value == 0) return 0;\n                if (a != null && a.Value == 1) return 1;'),
    ("If-Then-Else: a test worked out doesn't pick", OP, '                if (test is bool picked && element.ParameterValues[picked ? 1 : 2] is Element chosen)\n                    return chosen;\n', ''),
    ('If-Then-Else: picks the other value', OP, 'element.ParameterValues[picked ? 1 : 2] is Element chosen', 'element.ParameterValues[picked ? 2 : 1] is Element chosen'),
    ("Value In Array: a switch's marker is cast to an element", OP,
     'if (index >= 0 && index < array.ParameterValues.Length && array.ParameterValues[index] is Element picked)\n                            return picked;',
     'if (index >= 0 && index < array.ParameterValues.Length)\n                            return (Element)array.ParameterValues[index];'),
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

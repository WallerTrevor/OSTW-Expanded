"""Mutation check for team variables (#18, teamvar Number score;): breaks one line of the compiler at a time, builds
the tests, runs TeamVariablesTest (with EmulatorTest, as the emulator got Opposite Team Of) and reports whether the
tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_teams.py [number...]   (--check: only say whether each line is there once)

Left out as they change nothing a program can see: ForeachVariable's, StructValueVariable's and StructVariable's
teamvar in their lists of what they refuse (a foreach's variable and a struct literal's values are read without
modifiers, so teamvar is a type or a name there, and nothing makes a StructVariable: a struct's fields are
ClassVariables, whose refusal is checked); and the words MemberMeaning has for Opposite, OnDefense and OnOffense (only
Score's are in a test; each is one string). The
editor's export (UiSyntax: scope "team"; UiCompile: teams) and its TEAM table, dialog, outline count, wording and
picker group are checked by the browser test, test_teams.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~TeamVariablesTest|FullyQualifiedName~EmulatorTest'

P = 'Compiler/Parse/Parser.cs'
A = 'Parse/Attributes.cs'
C = 'Parse/Variables/Builders/IVariableComponent.cs'
R = 'Parse/Variables/Builders/RuleLevelVariable.cs'
V = 'Parse/Variables/User/Var.cs'
I = 'Parse/Variables/User/VarInstance.cs'
T = 'Parse/Translate.cs'
G = 'Parse/TeamVariables.cs'
W = 'Parse/Types/Global/WorkshopEnum.cs'
F = 'Parse/ParseInfo.cs'
E = 'Emulator/EmulateValue.cs'
B = 'Parse/Variables/Builders/'

MUTATIONS = [
    # Reading teamvar.
    ("'teamvar' is never read", P,
     'else if (IsModifierWord("teamvar")) tokens.TeamVar = token = Consume();', '{ }'),
    ('teamvar is no attribute', A,
     'getter.CheckAttribute(diagnostics, attributes.TeamVar, AttributeType.TeamVar);', '{ }'),
    ("teamvar on a method says nothing", A,
     '                case AttributeType.TeamVar:\n                    diagnostics.Error(TeamVariables.Place, attribute.Range);\n                    return false;',
     '                case AttributeType.TeamVar:\n                    return false;'),
    ('a teamvar is not a team variable', C,
     'varInfo.IsTeamVariable = true;', '{ }'),
    ("a teamvar is not kept in a global variable", C,
     '                case AttributeType.TeamVar:\n                    varInfo.VariableTypeHandler.SetAttribute(true);', '                case AttributeType.TeamVar:'),
    ("teamvar where it can't go says it plainly", C,
     'case AttributeType.TeamVar: return TeamVariables.Place;', '{ }'),
    ('globalvar and teamvar together are fine', C,
     'return Conflict(collection, AttributeType.GlobalVar, TeamVariables.OneKind) && Conflict(collection, AttributeType.PlayerVar, TeamVariables.OneKind);', 'return true;'),
    ('a rule\'s variable can be a teamvar', B + 'ScopedVariable.cs',
     'AttributeType.GlobalVar, AttributeType.PlayerVar, AttributeType.TeamVar', 'AttributeType.GlobalVar, AttributeType.PlayerVar'),
    ("a class's field can be a teamvar", B + 'ClassVariable.cs',
     'AttributeType.GlobalVar, AttributeType.PlayerVar, AttributeType.TeamVar', 'AttributeType.GlobalVar, AttributeType.PlayerVar'),
    ('a parameter can be a teamvar', B + 'ParameterVariable.cs',
     'AttributeType.GlobalVar, AttributeType.PlayerVar, AttributeType.TeamVar', 'AttributeType.GlobalVar, AttributeType.PlayerVar'),
    ('a property can be a teamvar', 'Parse/Properties/Properties.cs',
     'new[] { AttributeType.GlobalVar, AttributeType.PlayerVar, AttributeType.TeamVar, AttributeType.Persist }', 'new[] { AttributeType.GlobalVar, AttributeType.PlayerVar, AttributeType.Persist }'),
    ('a const can be a teamvar', 'Parse/ClassModifiers.cs',
     'AttributeType.GlobalVar or AttributeType.PlayerVar or AttributeType.TeamVar or AttributeType.Persist =>', 'AttributeType.GlobalVar or AttributeType.PlayerVar or AttributeType.Persist =>'),
    ('a teamvar at the top needs globalvar or playervar', R,
     '                !ComponentCollection.IsAttribute(AttributeType.PlayerVar) &&\n                !ComponentCollection.IsAttribute(AttributeType.TeamVar))',
     '                !ComponentCollection.IsAttribute(AttributeType.PlayerVar))'),
    ("'teamvar' is not shown as a keyword", R,
     '_parseInfo.Script.AddToken(word.Range, SemanticTokenType.Keyword);', '{ }'),
    ('a macro can be a teamvar', R,
     '_diagnostics.Error("A macro is a value, not a variable that keeps one for each team: remove teamvar, or the \':\' and its value", _nameRange);', '{ }'),
    ('a property and a const say so twice', R,
     'ComponentCollection.IsComponent<MacroComponent>() && !ComponentCollection.IsComponent<Properties.PropertyComponent>()\n                    && !ComponentCollection.IsComponent<ConstComponent>())',
     'ComponentCollection.IsComponent<MacroComponent>())'),
    ('a teamvar can have tags', R,
     'RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect));\n            }', '{ }\n            }'),
    ('Var forgets it is a team variable', V,
     'IsTeamVariable = varInfo.IsTeamVariable;', '{ }'),

    # Where team variables are and where they are kept.
    ('team values have no team variables', T,
     'GetComponent<TeamVariables>().Declared(variableParseInfo, var);', '{ }'),
    ("a team variable is kept as a variable of one value", T,
     '                    GetComponent<TeamVariables>().Assign(variable, InitialGlobal.ActionSet);\n                    continue;', '                    { }'),
    ("a team variable can have the name of what team values have", G,
     'if (teamType.HasMember(variable.Name))', 'if (false)'),
    ('a team variable is not added to team values', G,
     '            teamType.AddTeamVariable(variable.GetDefaultInstance(null));', '            { }'),
    ('there is no starting value', G,
     'InitialValueOverride = variable.InitialValueExpression is { } initial ? EachTeam(initial.Parse(initialGlobal)) : null', 'InitialValueOverride = null'),
    ("a struct's starting value is an array of values", G,
     'value is IStructValue structValue\n        ? new StructArray([structValue, structValue])', 'value is IStructValue structValue && false\n        ? new StructArray([structValue, structValue])'),
    ('alone, it is no team\'s', G,
     '_deltinScript.DefaultIndexAssigner.Add(variable, Of(storage, Element.Part("Team Of", Element.EventPlayer())));', '{ }'),
    ("team.score is not this team's", G,
     '            assigner.Add(variable, Of(storage, team));', '            { }'),
    ('a team written out is worked out too', G,
     'if (team is Element { Function.Name: "Team" } written && written.ParameterValues.FirstOrDefault() is ElementEnumMember member)',
     'if (team is Element { Function.Name: "Team" } written && written.ParameterValues.FirstOrDefault() is ElementEnumMember member && false)'),
    ('Team 2 is at 0', G,
     'return Element.Num(member.EqualTo(ElementEnumMember.Team(Team.Team2)) ? 1 : 0);', 'return Element.Num(member.EqualTo(ElementEnumMember.Team(Team.Team2)) ? 0 : 1);'),
    ('a team is worked out as Team 1', G,
     'return Element.Compare(team, Operator.Equal, ElementEnumMember.Team(Team.Team2).ToElement());', 'return Element.Compare(team, Operator.Equal, ElementEnumMember.Team(Team.Team1).ToElement());'),
    ('Team.All has team variables', G,
     'expression is CallVariableAction { Calling: EnumValuePair pair } && pair.Member.EqualTo(ElementEnumMember.Team(Team.All));', 'false;'),

    # Using one (ParseInfo.cs, WorkshopEnum.cs).
    ('alone in a global rule is fine', F,
     '                if (_parseInfo.SourceExpression == null)\n                    TeamVariableEventPlayer();', '                if (_parseInfo.SourceExpression == null) { }'),
    ('root.score in a global rule is fine', F,
     '                        if (target.Expression is RootAction)\n                            TeamVariableEventPlayer();', '                        if (target.Expression is RootAction) { }'),
    ('Team.All.score says nothing', F,
     '_parseInfo.Error(TeamVariables.AllTeams(_name), CallRange);', '{ }'),
    ("a team value's variables can't be set through it", W,
     '            AsReferenceResetSettability = true;\n            Opposite', '            Opposite'),
    ('Score is no member of team values', W,
     'public bool HasMember(string name) => new[] { Opposite, Score, OnDefense, OnOffense }.Any(member => member.Name == name);', 'public bool HasMember(string name) => false;'),
    ("Score's meaning is another's", W,
     '"Score" => "the team\'s score in the game",', '"Score" => "the other team",'),

    # Hovers and the emulator.
    ("the declaration's hover is a plain variable's", V,
     '            if (IsTeamVariable)\n                return TeamVariables.Label(CodeType, Name, Documentation);', '            if (false)\n                return TeamVariables.Label(CodeType, Name, Documentation);'),
    ("a use's hover is a plain variable's", I,
     '=> Var.IsTeamVariable\n            ? TeamVariables.Label(CodeType, Name, documentation)', '=> false\n            ? TeamVariables.Label(CodeType, Name, documentation)'),
    ('the emulator has no other team', E,
     '? Team(team switch { "Team 1" => "Team 2", "Team 2" => "Team 1", _ => team })', '? Team(team)'),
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

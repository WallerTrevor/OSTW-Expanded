#nullable enable

using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Elements;

namespace Deltin.Deltinteger.Parse;

/// <summary>
/// Team variables: <c>teamvar Number score;</c> holds a value for each team, in one global variable: Team 1's value
/// first, Team 2's second. Code reads and sets a team's through a team value, as a player's variable through a player:
/// <c>TeamOf(EventPlayer()).score += 1</c>, <c>Team.Team2.score</c>. In a rule for each player, <c>score</c> alone is the
/// event player's team's; a global rule has to say whose. A team written out is its place (Team.Team2.score is score[1]);
/// any other is worked out where it is used: <c>Team Of(Event Player) == Team 2</c>, which is 1 for Team 2 and 0
/// otherwise. In a mode without teams every player's team is All Teams, which is Team 1's place.
/// </summary>
public class TeamVariables : IComponent
{
    public const string Place = "teamvar goes on a variable at the top of a file, as in teamvar Number score;";
    public const string OneKind = "A variable is a globalvar, a playervar or a teamvar, only one: a teamvar is kept in a global variable, with a value for each team";

    DeltinScript _deltinScript = null!;
    /// <summary>The global variable that holds each team variable's values, once variables have places.</summary>
    readonly Dictionary<Var, IGettable> _storage = new();

    public void Init(DeltinScript deltinScript) => _deltinScript = deltinScript;

    /// <summary>A team variable is declared: team values have it, unless it has the name of what they have already
    /// (Score is the team's score in the game).</summary>
    public void Declared(ParseInfo parseInfo, Var variable)
    {
        var teamType = (TeamGroupType)parseInfo.Types.Team();
        if (teamType.HasMember(variable.Name))
            parseInfo.Script.Diagnostics.Error($"Every team value has {variable.Name} already ({teamType.MemberMeaning(variable.Name)}): give the team variable another name", variable.DefinedAt.range);
        else
            teamType.AddTeamVariable(variable.GetDefaultInstance(null));
    }

    /// <summary>
    /// Gives a team variable the global variable that holds its values, with each team's starting value, in its place
    /// among the variables of the top level (a starting value reads those declared before it). Where code uses it alone
    /// (in a rule for each player), it is the event player's team's.
    /// </summary>
    public void Assign(Var variable, ActionSet initialGlobal)
    {
        var storage = new ArrayType(_deltinScript.Types, variable.CodeType)
            .GetGettableAssigner(new AssigningAttributes(variable.Name, true, variable.InExtendedCollection)
            {
                ID = variable.ID,
                VariableType = VariableType.Global,
                Persist = variable.Persist
            })
            .GetValue(new GettableAssignerValueInfo(initialGlobal)
            {
                SetInitialValue = SetInitialValue.SetIfExists,
                // The starting value, worked out for each team.
                InitialValueOverride = variable.InitialValueExpression is { } initial ? EachTeam(initial.Parse(initialGlobal)) : null
            });
        _storage[variable] = storage;
        _deltinScript.DefaultIndexAssigner.Add(variable, Of(storage, Element.Part("Team Of", Element.EventPlayer())));
    }

    /// <summary>The value of each team variable for the team <paramref name="team"/>, for team.score (TeamGroupType).</summary>
    public void AddToAssigner(IWorkshopTree team, VarIndexAssigner assigner)
    {
        foreach (var (variable, storage) in _storage)
            assigner.Add(variable, Of(storage, team));
    }

    /// <summary>A team's value of a team variable: its place in the global variable.</summary>
    static IGettable Of(IGettable storage, IWorkshopTree team) => storage.ChildFromClassReference(Index(team));

    /// <summary>A team's place: Team 1's is 0, Team 2's is 1. A team written out is its number; any other is worked out
    /// where it is used, team == Team 2 (true is 1), so All Teams is Team 1's place.</summary>
    public static Element Index(IWorkshopTree team)
    {
        if (team is Element { Function.Name: "Team" } written && written.ParameterValues.FirstOrDefault() is ElementEnumMember member)
            return Element.Num(member.EqualTo(ElementEnumMember.Team(Team.Team2)) ? 1 : 0);
        return Element.Compare(team, Operator.Equal, ElementEnumMember.Team(Team.Team2).ToElement());
    }

    /// <summary>A starting value for each team: the value twice, as an array.</summary>
    static IWorkshopTree EachTeam(IWorkshopTree value) => value is IStructValue structValue
        ? new StructArray([structValue, structValue])
        : Element.CreateArray(value, value);

    /// <summary>Whether an expression is Team.All, which has no team variables: they are Team 1's and Team 2's.</summary>
    public static bool IsAllTeams(IExpression? expression) =>
        expression is CallVariableAction { Calling: EnumValuePair pair } && pair.Member.EqualTo(ElementEnumMember.Team(Team.All));

    /// <summary>A team variable's hover: "teamvar Number score", what it is and where its values are.</summary>
    public static MarkupBuilder Label(CodeType? type, string name, MarkupBuilder? documentation)
    {
        var builder = new MarkupBuilder().StartCodeLine().Add($"teamvar {type?.GetName() ?? "define"} {name}").EndCodeLine();
        if (documentation is not null)
            builder.NewSection().Add(documentation);
        return builder.NewSection().Add($"A value for each team, kept in the global variable {name}: Team 1's first, Team 2's second. " +
            $"TeamOf(player).{name} is a team's; {name} alone, in a rule for each player, is the event player's team's.");
    }

    public static string NoTeam(string name) =>
        $"The variable '{name}' is a team variable, and a global rule has no event player whose team it could be: say whose, as in Team.Team1.{name} or TeamOf(player).{name}";

    public static string AllTeams(string name) =>
        $"All Teams has no {name}: a team variable has a value for Team 1 and one for Team 2. In a mode without teams, every player's team is All Teams, which reads Team 1's";
}

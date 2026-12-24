using System.Text.RegularExpressions;
using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Team variables (Parse/TeamVariables.cs): <c>teamvar Number score;</c> is one global variable with a value for each
/// team, Team 1's first and Team 2's second. A team's is read and set through a team value (Team.Team2.score,
/// TeamOf(EventPlayer()).score), and score alone, in a rule for each player, is the event player's team's. A team written
/// out is its place; any other is worked out where it is used, team == Team 2.
/// </summary>
[TestClass]
public class TeamVariablesTest
{
    static string[] Messages(CompileResult result) => result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();

    const string Outputs = """
    globalvar Number outA;
    globalvar Number outB;
    globalvar Number outC;

    """;

    [TestMethod("Team variables: a team written out is its place, any other is worked out; a starting value is each team's")]
    public void Basics()
    {
        var result = Compile(Outputs + """
        teamvar Number score;
        teamvar Number lives = 3;
        globalvar Team winner;
        rule: "Teams"
        {
            Team.Team1.score += 5;
            Team.Team2.score = 7;
            winner = Team.Team2;
            winner.score += 1;
            outA = Team.Team1.score + Team.Team2.lives;
            outB = winner.score;
            outC = winner.Opposite.score;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("score", new EmulateValue[] { 5, 8 })
            .AssertVariable("lives", new EmulateValue[] { 3, 3 })
            .AssertVariable("outA", 8)
            .AssertVariable("outB", 8)
            // The other team's: Team 1's.
            .AssertVariable("outC", 5);
        // As written by hand: one global variable, an array of a value for each team.
        result.AssertText("Global.lives = Array(3, 3);")
            .AssertText("Global.score[0] += 5;")
            .AssertText("Global.score[1] = 7;")
            .AssertText("Global.score[Global.winner == Team 2] += 1;")
            .AssertText("Global.outC = Global.score[Opposite Team Of(Global.winner) == Team 2];");
    }

    [TestMethod("Team variables: alone in a rule for each player, the event player's team's")]
    public void PlayerRules()
    {
        var result = Compile(Outputs + """
        teamvar Number score;
        teamvar Number lives = 3;
        rule: "Scored" Event.OngoingPlayer
        {
            score += 1;
            TeamOf(EventPlayer()).lives -= 1;
        }
        """).AssertOk().AssertNoWarnings();
        result.AssertText("Global.score[Team Of(Event Player) == Team 2] += 1;")
            .AssertText("Global.lives[Team Of(Event Player) == Team 2] -= 1;");
        // Here every player's team is All Teams, as in a mode without teams: that is Team 1's place.
        result.Emulate(null, TestUtils.HostName).Tick()
            .AssertVariable("score", new EmulateValue[] { 1 })
            .AssertVariable("lives", new EmulateValue[] { 2, 3 });
    }

    [TestMethod("Team variables: a struct's fields and an array, a value for each team")]
    public void StructsAndArrays()
    {
        var result = Compile(Outputs + """
        struct Vec2 { public Number X; public Number Y; }
        teamvar Vec2 home = {X: 1, Y: 2};
        // An array starts empty for each team, as any array variable is given [] to start.
        teamvar Number[] kills = [];
        rule: "Teams"
        {
            Team.Team2.home = {X: 5, Y: 6};
            Team.Team1.home.X += 1;
            Team.Team1.kills += 4;
            outA = Team.Team2.home.Y + Team.Team1.kills[0];
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("home_X", new EmulateValue[] { 2, 5 })
            .AssertVariable("home_Y", new EmulateValue[] { 2, 6 })
            .AssertVariable("outA", 10);
        result.AssertText("Global.home_X = Array(1, 1);").AssertText("Global.home_X[1] = 5;").AssertText("Global.kills = Array(Empty Array, Empty Array);");
    }

    [TestMethod("Team variables: in a condition, a method, a class's method and a HUD")]
    public void Elsewhere()
    {
        var result = Compile(Outputs + """
        teamvar Number score;
        void Award(Team team, Number points) { team.score += points; }
        class Referee
        {
            public Team Side;
            public void Award() { Side.score += 10; }
        }
        globalvar Referee referee;
        rule: "Setup"
        {
            Award(Team.Team2, 3);
            referee = new Referee();
            referee.Side = Team.Team1;
            referee.Award();
            CreateHudText(AllPlayers(), Team.Team1.score, null, null, Location.Top, 0, Color.White, Color.White, Color.White, HudTextRev.VisibleToAndString, Spectators.DefaultVisibility);
        }
        rule: "Won"
        if (Team.Team1.score >= 10)
        {
            outA = 1;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("score", new EmulateValue[] { 10, 3 })
            .AssertVariable("outA", 1);
    }

    [TestMethod("Team variables: where teamvar can go, and a team they need, each with its message")]
    public void Mistakes()
    {
        var messages = Messages(Compile(Outputs + """
        teamvar Number score;
        teamvar Number Score;
        teamvar Number five: 5;
        globalvar teamvar Number both;
        @Hud teamvar Number shown;
        teamvar Number Total { get: 5; }
        teamvar const Number limit = 5;
        // A starting value is set where there is no event player, as a globalvar's.
        teamvar Vector start = PositionOf(EventPlayer());
        class Box { teamvar Number inside; }
        struct Pair { teamvar Number First; }
        void Give(teamvar Number amount) { }
        teamvar void Act() { }
        rule: "Global"
        {
            score += 1;
            root.score = 3;
            Team.All.score = 2;
            teamvar Number local = 1;
        }
        """));
        string[] expected =
        [
            "Every team value has Score already (the team's score in the game): give the team variable another name",
            "A macro is a value, not a variable that keeps one for each team: remove teamvar, or the ':' and its value",
            "A variable is a globalvar, a playervar or a teamvar, only one: a teamvar is kept in a global variable, with a value for each team",
            "@Hud goes on a globalvar or a playervar",
            "A property keeps no value of its own, so it can't be 'teamvar': the variables its get and set use can",
            "A const is a value, not a variable: remove teamvar",
            "A restricted value of type 'Event Player' cannot be called in this rule.",
            "teamvar goes on a variable at the top of a file, as in teamvar Number score;",
            "All Teams has no score: a team variable has a value for Team 1 and one for Team 2. In a mode without teams, every player's team is All Teams, which reads Team 1's",
            "The variable 'score' is a team variable, and a global rule has no event player whose team it could be: say whose, as in Team.Team1.score or TeamOf(player).score",
        ];
        foreach (var message in expected)
            CollectionAssert.Contains(messages, message, string.Join("\n", messages));
        // A class's field, a struct's, a parameter, a method and a rule's variable.
        Assert.AreEqual(5, messages.Count(message => message == "teamvar goes on a variable at the top of a file, as in teamvar Number score;"), string.Join("\n", messages));
        // A property and a const say so once, in their own words.
        Assert.AreEqual(1, messages.Count(message => message.StartsWith("A macro is a value")), string.Join("\n", messages));
        // score alone, and root.score: the top level's, which in a global rule has no team.
        Assert.AreEqual(2, messages.Count(message => message.StartsWith("The variable 'score' is a team variable")), string.Join("\n", messages));
    }

    [TestMethod("Team variables: 'teamvar' is still a name for variables, parameters and fields")]
    public void TeamvarIsAName()
    {
        Compile(Outputs + """
        globalvar Number teamvar;
        Number Twice(Number teamvar): teamvar * 2;
        struct Box { public Number teamvar; }
        globalvar Box box;
        rule: "Names"
        {
            teamvar = Twice(3);
            box = {teamvar: 4};
            outA = box.teamvar;
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
            .AssertVariable("teamvar", 6)
            .AssertVariable("outA", 4);
    }

    [TestMethod("Team variables: hovers say what one is, 'teamvar' is a keyword, and its uses are found")]
    public void Editor()
    {
        string code = """
        # Points this round.
        teamvar Number score;
        rule: "Scored" Event.OngoingPlayer
        {
            score += 1;
            Team.Team1.score = 0;
        }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        int Line(string text) => Array.FindIndex(lines, line => line.Contains(text));
        string HoverAt(int line, int character) =>
            file.GetHoverRanges().Last(range => range.Range.IsInside(new DocPos(line, character))).Content.ToString(false);

        int declaration = Line("teamvar Number score");
        var declared = HoverAt(declaration, lines[declaration].IndexOf("score"));
        StringAssert.Contains(declared, "teamvar Number score");
        StringAssert.Contains(declared, "Points this round.");
        StringAssert.Contains(declared, "A value for each team, kept in the global variable score: Team 1's first, Team 2's second.");
        int dotted = Line("Team.Team1.score");
        StringAssert.Contains(HoverAt(dotted, lines[dotted].IndexOf("score")), "teamvar Number score");

        Assert.IsTrue(file.GetSemanticTokens().Any(token => token.Range.Start.Line == declaration && token.Range.Start.Character == lines[declaration].IndexOf("teamvar")
            && token.TokenType == "keyword"), "'teamvar' is not a keyword");

        var key = file.Elements.KeyFromPosition(new DocPos(declaration, lines[declaration].IndexOf("score"))).key;
        Assert.IsNotNull(key);
        var uses = script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(key).Select(link => link.Location.range.Start.Line).ToArray();
        CollectionAssert.IsSubsetOf(new[] { declaration, Line("score += 1"), dotted }, uses);
    }
}

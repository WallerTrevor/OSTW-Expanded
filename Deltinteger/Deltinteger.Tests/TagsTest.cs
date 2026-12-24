namespace Deltinteger.Tests;

/// <summary>
/// Tags (Parse/Tags.cs): @Setting makes a variable's value a lobby setting, @Hud shows it on the screen, and @Inspect
/// logs each assignment to the Workshop Inspector.
/// </summary>
[TestClass]
public class TagsTest
{
    const string Hud = ", White, White, White, Visible To And String, Default Visibility);";

    [TestMethod("Tags: @Setting makes the value a lobby setting, of the kind its type is")]
    public void Settings()
    {
        Compile("""
        enum Difficulty { Easy, Normal, VeryHard }
        enum Speed { Slow = 5, Fast = 10 }

        @Setting("Zombies", "Starting wave", min: 1, max: 50)
        globalvar Number startWave = 1;
        @Setting("Zombies", min: 0.5, max: 3)
        globalvar Number damageScale = 1;
        @Setting("Zombies")
        globalvar Boolean hardMode = true;
        @Setting("Zombies", order: 10)
        globalvar Difficulty difficulty = Difficulty.Normal;
        @Setting("Zombies", "Waves to win", min: 1, max: 100)
        Number wavesToWin: 20;
        @Setting("Race")
        globalvar Speed speed = Speed.Fast;
        @Setting("Race", "Lives", min: -5, max: 10)
        playervar Number lives = 3;
        @Setting("Race")
        globalvar Number laps;
        globalvar Number goal;

        rule: "Goal"
        {
            goal = wavesToWin;
        }
        """).AssertOk()
            .AssertText("""Global.startWave = Workshop Setting Integer(Custom String("Zombies"), Custom String("Starting wave"), 1, 1, 50, 0);""")
            // A number written with a point makes a real-number setting. The name is the variable's, in words.
            .AssertText("""Global.damageScale = Workshop Setting Real(Custom String("Zombies"), Custom String("Damage Scale"), 1, 0.5, 3, 1);""")
            .AssertText("""Global.hardMode = Workshop Setting Toggle(Custom String("Zombies"), Custom String("Hard Mode"), True, 2);""")
            // An enum is a choice of its members, which gives the chosen one's place; order: sorts it.
            .AssertText("""Global.difficulty = Workshop Setting Combo(Custom String("Zombies"), Custom String("Difficulty"), 1, Array(Custom String("Easy"), Custom String("Normal"), Custom String("Very Hard")), 10);""")
            // A macro has no variable: each use is the setting.
            .AssertText("""Global.goal = Workshop Setting Integer(Custom String("Zombies"), Custom String("Waves to win"), 20, 1, 100, 4);""")
            // An enum with values of its own: the place gives the member's value. Each category is sorted on its own.
            .AssertText("""Global.speed = Array(5, 10)[Workshop Setting Combo(Custom String("Race"), Custom String("Speed"), 1, Array(Custom String("Slow"), Custom String("Fast")), 0)];""")
            // A player variable's setting is in the Initial Player rule.
            .AssertText("""Event Player.lives = Workshop Setting Integer(Custom String("Race"), Custom String("Lives"), 3, -5, 10, 1);""")
            // Without a value, the default is the variable's own, 0, between 0 and 100.
            .AssertText("""Global.laps = Workshop Setting Integer(Custom String("Race"), Custom String("Laps"), 0, 0, 100, 2);""")
            .Emulate(null, TestUtils.HostName).Tick()
            .AssertVariable("startWave", 1)
            .AssertVariable("damageScale", 1)
            .AssertVariable("hardMode", true)
            .AssertVariable("difficulty", 1)
            .AssertVariable("goal", 20)
            .AssertVariable("speed", 10)
            .AssertPlayerVariable(TestUtils.HostName, "lives", 3);
    }

    [TestMethod("Tags: a Hero setting")]
    public void HeroSetting()
    {
        Compile("""
        @Setting("Zombies", "Boss hero") globalvar Hero bossHero = Hero.Reinhardt;
        """).AssertOk()
            .AssertText("""Global.bossHero = Workshop Setting Hero(Custom String("Zombies"), Custom String("Boss hero"), Reinhardt, 0);""");
    }

    [TestMethod("Tags: @Hud shows the value on the screen, each player their own")]
    public void Huds()
    {
        Compile("""
        @Hud("Wave") globalvar Number wave;
        @Hud(location: Right) playervar Number gold;
        @Hud(location: Location.Right) playervar Number maxHP;
        @Hud globalvar Number wave_count;
        """).AssertOk()
            .AssertText("""Create HUD Text(All Players(All Teams), Null, Null, Custom String("Wave: {0}", Global.wave), Left, 0""" + Hud)
            // A player variable: each player sees their own, by Local Player. Each place on the screen is sorted on its own.
            .AssertText("""Create HUD Text(All Players(All Teams), Null, Null, Custom String("Gold: {0}", Local Player.gold), Right, 0""" + Hud)
            .AssertText("""Create HUD Text(All Players(All Teams), Null, Null, Custom String("Max HP: {0}", Local Player.maxHP), Right, 1""" + Hud)
            .AssertText("""Create HUD Text(All Players(All Teams), Null, Null, Custom String("Wave Count: {0}", Global.wave_count), Left, 1""" + Hud)
            .Emulate(null, TestUtils.HostName).Tick();
    }

    [TestMethod("Tags: @Inspect logs each assignment to the Workshop Inspector")]
    public void Inspect()
    {
        Compile("""
        @Inspect globalvar Number wave;
        @Inspect playervar Number gold;
        globalvar Number plain;

        rule: "Start"
        {
            wave = 3;
            wave++;
            plain = 1;
        }

        rule: "Gold" Event.OngoingPlayer
        {
            gold += 5;
            EventPlayer().gold--;
        }
        """).AssertOk()
            .AssertText("""Log To Inspector(Custom String("wave = {0}", Global.wave));""")
            .AssertText("""Log To Inspector(Custom String("{0}.gold = {1}", Event Player, Event Player.gold));""")
            .AssertNoText("plain = {0}")
            .Emulate(null, TestUtils.HostName).Tick()
            .AssertSearchLog("wave = 3")
            .AssertSearchLog("wave = 4")
            .AssertSearchLog("Player('host').gold = 5")
            .AssertSearchLog("Player('host').gold = 4");
    }

    [TestMethod("Tags: mistakes in a tag's values")]
    public void Mistakes()
    {
        Compile("""
        enum Shape { Circle(Number), Square }
        struct Pair { public Number A; public Number B; }

        @Foo globalvar Number one;
        @hud globalvar Number two;
        @Hud @Hud globalvar Number three;
        @Setting globalvar Number four;
        @Setting("Zombies") globalvar Number five = 500;
        @Setting("Zombies", min: 10, max: 5) globalvar Number six = 7;
        @Setting("Zombies") globalvar Number seven = 1 + 2;
        @Setting("Zombies", min: 1) globalvar Boolean eight = true;
        @Setting("Zombies") globalvar Hero nine;
        @Setting("Zombies") globalvar Vector ten;
        @Setting(Zombies) globalvar Number eleven;
        @Setting("Zombies", step: 2) globalvar Number twelve;
        @Hud globalvar Pair thirteen;
        @Inspect("x") globalvar Number fourteen;
        @Hud(location: Middle) globalvar Number fifteen;
        @Setting("Zombies", order: two) globalvar Number sixteen;
        @Setting("Zombies") globalvar Number seventeen = -5;
        @Setting("Zombies") globalvar Boolean eighteen = 1;
        @Setting("Zombies") globalvar Hero nineteen = HeroOf(HostPlayer());
        @Setting("Zombies", order: 1, "Name") globalvar Number twenty;
        @Setting("Zombies", min: 1, max: 10) globalvar Number twentyOne;
        """)
            .AssertSearchError("There is no tag @Foo: the tags are @Setting, @Hud, @Inspect, @Packed and @Compressed")
            .AssertSearchError("There is no tag @hud: did you mean @Hud?")
            .AssertSearchError("@Hud is given twice")
            .AssertSearchError("""@Setting needs the category of the lobby's settings to put it in, as in @Setting("Zombies")""")
            .AssertSearchError("The default, 500, is above max: 100: give a higher max, as in max: 500")
            .AssertSearchError("max: 5 is below min: 10")
            .AssertSearchError("A setting's default is a number written out, as in = 10: the lobby makes the setting before the game starts")
            .AssertSearchError("min: is for a Number setting: a Boolean has none")
            .AssertSearchError("A Hero setting needs a default hero, as in = Hero.Ana")
            .AssertSearchError("@Setting makes a lobby setting of a Number, a Boolean, a Hero or one of your enums: a Vector can't be one")
            .AssertSearchError("@Setting's category is a string written out, as in \"Zombies\"")
            .AssertSearchError("@Setting has no value named step: it takes a category and a name, as in @Setting(\"Zombies\", \"Starting wave\"), then min:, max: and order:")
            .AssertSearchError("@Hud shows one value, and a Pair is kept as several")
            .AssertSearchError("@Inspect takes no values")
            .AssertSearchError("location: is Left, Top or Right")
            .AssertSearchError("order: is a number written out, as in order: 10")
            .AssertSearchError("The default, -5, is below min: 0: give a lower min, as in min: -5")
            .AssertSearchError("A setting's default is true or false written out")
            .AssertSearchError("A setting's default is a hero written out, as in = Hero.Ana")
            .AssertSearchError("The values given in order come before those given by name")
            .AssertSearchError("Without a value, the setting's default is 0, which is below min: 1: give one, as in = 1");
    }

    [TestMethod("Tags: tags go on globalvars and playervars (and @Setting on macros outside classes)")]
    public void Placement()
    {
        // Each misplaced tag on its own, so each message is known to come from its case.
        Refused("@Hud Number shown: 3;", "@Hud goes on a globalvar or a playervar");
        Refused("@Inspect Number logged: 3;", "@Inspect goes on a globalvar or a playervar");
        Refused("@Setting(\"Zombies\") Number total { get: 3; }", "@Setting goes on a globalvar, a playervar or a macro outside classes");
        Refused("@Hud(\"Bad\") void Nope() { }", "Tags go on variables: @Hud can't be on a method");
        Refused("class Zombie { @Hud public Number Health; }", "@Hud goes on a globalvar or a playervar");
        Refused("class Zombie { @Setting(\"Zombies\") public Number Speed: 1; }", "@Setting goes on a globalvar, a playervar or a macro outside classes");
        Refused("void Spend(@Inspect Number amount) { }", "@Inspect goes on a globalvar or a playervar");
        Refused("rule: \"Local\" { @Hud Number local = 1; }", "@Hud goes on a globalvar or a playervar");

        // A macro outside classes can be a setting.
        Compile("@Setting(\"Zombies\") Number shown: 3;").AssertOk();
    }

    /// <summary>The code compiles with that one error, and no other.</summary>
    static void Refused(string code, string message)
    {
        var errors = Compile(code).Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();
        CollectionAssert.AreEqual(new[] { message }, errors, code + ": " + string.Join(" | ", errors));
    }
}

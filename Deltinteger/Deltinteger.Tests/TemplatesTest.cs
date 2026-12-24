using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Rule templates (Parse/RuleTemplates.cs): <c>rule: "Buy {hero}" for (hero, price) in [(Hero.Ana, 500), ...]</c> makes a
/// rule for each value of a list written out as the code compiles. Each is the rule you'd write by hand: the names read
/// their value wherever they are used, and {hero} in the name is replaced by its words. Team.team and Player.slot take
/// each rule's team or player from a name.
/// </summary>
[TestClass]
public class TemplatesTest
{
    static string[] Messages(CompileResult result) => result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();

    static void AssertMessage(string code, string message)
    {
        var messages = Messages(Compile(code));
        Assert.IsTrue(messages.Any(found => found.Contains(message)), $"No message '{message}' among: {string.Join(" | ", messages)}");
    }

    static string[] RuleNames(CompileResult result) => result.Rules.Select(rule => rule.Name).ToArray();

    const string Buy = """
    playervar Number money = 1000;
    playervar Number bought;
    rule: "Buy {item}" for (item, price) in [(1, 300), (2, 900), (3, 400)]
    Event.OngoingPlayer
    if (EventPlayer().money >= price)
    {
        EventPlayer().money -= price;
        EventPlayer().bought += item;
    }
    """;

    [TestMethod("Templates: a rule for each value, its names written in where they are used, as written by hand")]
    public void ARuleForEachValue()
    {
        var result = Compile("""
        playervar Number money;
        rule: "Buy {hero}" for (hero, spot, price) in [
            (Hero.Ana, Vector(10, 0, 5), 500),
            (Hero.Mercy, Vector(-4, 0, 12), 750)
        ]
        Event.OngoingPlayer
        if (IsButtonHeld(EventPlayer(), Button.Interact))
        if (DistanceBetween(EventPlayer(), spot) < 2)
        if (HeroOf(EventPlayer()) != hero)
        if (EventPlayer().money >= price)
        {
            EventPlayer().money -= price;
            ForcePlayerHero(EventPlayer(), hero);
        }
        """).AssertOk();
        CollectionAssert.AreEqual(new[] { "Buy Ana", "Buy Mercy" }, RuleNames(result).Where(name => name.StartsWith("Buy")).ToArray());
        result.AssertText("""
        rule("Buy Ana")
        {
            event
            {
                Ongoing - Each Player;
                All;
                All;
            }

            conditions
            {
                Is Button Held(Event Player, Button(Interact)) == True;
                Distance Between(Event Player, Vector(10, 0, 5)) < 2;
                Hero Of(Event Player) != Hero(Ana);
                Event Player.money >= 500;
            }

            actions
            {
                Event Player.money -= 500;
                Start Forcing Player To Be Hero(Event Player, Hero(Ana));
            }
        }
        """.ReplaceLineEndings("\n"))
            .AssertText("Distance Between(Event Player, Vector(-4, 0, 12)) < 2;")
            .AssertText("Event Player.money -= 750;")
            .AssertText("Start Forcing Player To Be Hero(Event Player, Hero(Mercy));")
            // Nothing is kept in a variable: the values are written in.
            .AssertNoText("Set Player Variable").AssertNoText("_extended");
    }

    [TestMethod("Templates: each rule checks its own conditions with its own values (emulated)")]
    public void Emulated()
    {
        // In order: 1 costs 300 (700 left), 2 costs 900 (too much), 3 costs 400 (300 left).
        Compile(Buy).AssertOk()
            .EmulateTick(new EmulateTickSettings(WithHostPlayer: true))
            .AssertPlayerVariable(TestUtils.HostName, "money", 300)
            .AssertPlayerVariable(TestUtils.HostName, "bought", 4);

        // Global rules, one name: 1 + 2 + 3; the rule whose level matches gives its reward.
        Compile("""
        globalvar Number total;
        globalvar Number level = 2;
        globalvar Number gold;
        rule: "Add {amount}" for amount in [1, 2, 3] { total += amount; }
        rule: "Level {wanted}" for (wanted, reward) in [(1, 10), (2, 20), (3, 30)] if (level == wanted) { gold += reward; }
        """).AssertOk().EmulateTick()
            .AssertVariable("total", 6)
            .AssertVariable("gold", 20);
    }

    [TestMethod("Templates: the list is a macro's, a class's static macro, or written out; one name or several, nested too")]
    public void Lists()
    {
        var result = Compile("""
        globalvar Number total;
        Button[] Buttons: [Button.Ability1, Button.Interact];
        class Shop { public static Number[] Prices: [5, 7]; }
        rule: "Pressed" for button in Buttons Event.OngoingPlayer if (IsButtonHeld(EventPlayer(), button)) { total++; }
        rule: "Price {price}" for price in Shop.Prices { total += price; }
        rule: "Nested {hero}" for ((hero, price), at) in [((Hero.Ana, 1.5), Vector(1, 2, 3))] { total += price; }
        rule: "Pair" for pair in [(1, 2), (3, 4)] { total += pair.Item1; }
        """).AssertOk();
        CollectionAssert.AreEqual(new[] { "Pressed Ability 1", "Pressed Interact", "Price 5", "Price 7", "Nested Ana", "Pair 1", "Pair 2" }, RuleNames(result));
        result.AssertText("Is Button Held(Event Player, Button(Ability 1)) == True;")
            .AssertText("Is Button Held(Event Player, Button(Interact)) == True;")
            .AssertText("Global.total += 5;").AssertText("Global.total += 7;")
            .AssertText("Global.total += 1.5;")
            .AssertText("Global.total += 1;").AssertText("Global.total += 3;");
    }

    [TestMethod("Templates: the rules' names: {name} replaced by its value's words, or the first value's after the name")]
    public void Names()
    {
        var result = Compile("""
        enum Weapon { Rifle, Shotgun }
        record Offer(Hero hero, Number price);
        globalvar Number total;
        rule: "Weapon {weapon}" for weapon in [Weapon.Rifle, Weapon.Shotgun] { total += 1; }
        rule: "Offer {hero} for {price}" for (hero, price) in [new Offer(Hero.Ana, 500)] { total += price; }
        rule: "Word {word} {flag}" for (word, flag) in [("Hello", true), ("Bye", false)] { total += 1; }
        rule: "Spot {spot}" for spot in [Vector(1, 2, 3), Vector(4, 5, 6)] { total += 1; }
        rule: "Buy" for (hero, _) in [(Hero.Reaper, 1), (Hero.Soldier76, 2)] { total += 1; }
        rule: "" for amount in [0.25] { total += amount; }
        rule: "{price} then {hero}" for (hero, price) in [(Button.PrimaryFire, 2)] { total += price; }
        """).AssertOk();
        CollectionAssert.AreEqual(new[] {
            "Weapon Rifle", "Weapon Shotgun",
            "Offer Ana for 500",
            "Word Hello True", "Word Bye False",
            // A value that has no words gives its place in the list.
            "Spot 1", "Spot 2",
            "Buy Reaper", "Buy Soldier: 76",
            "0.25",
            "2 then Primary Fire" }, RuleNames(result));
    }

    [TestMethod("Templates: Team.team and Player.slot give each rule its team or player, and make them player rules")]
    public void Settings()
    {
        var result = Compile("""
        globalvar Number total;
        rule: "Team {team}" for team in [Team.Team1, Team.Team2] Team.team { total += 2; }
        rule: "Slot" for slot in [0, 11] Player.slot { total += 3; }
        rule: "Hero" for hero in [Hero.Ana, Hero.Soldier76] Event.OnDeath Player.hero { total += 4; }
        rule: "Both {team}" for (team, slot) in [(Team.Team2, 5)] Team.team Player.slot { total += 5; }
        rule: "Nested {team}" for ((team, slot), amount) in [((Team.Team1, 7), 6)] Team.team Player.slot { total += amount; }
        """).AssertOk();
        result.AssertText("""
        rule("Team Team 1")
        {
            event
            {
                Ongoing - Each Player;
                Team 1;
                All;
            }
        """.ReplaceLineEndings("\n"))
            .AssertText("rule(\"Team Team 2\")\n{\n    event\n    {\n        Ongoing - Each Player;\n        Team 2;\n        All;")
            .AssertText("rule(\"Slot 0\")\n{\n    event\n    {\n        Ongoing - Each Player;\n        All;\n        Slot 0;")
            .AssertText("rule(\"Slot 11\")\n{\n    event\n    {\n        Ongoing - Each Player;\n        All;\n        Slot 11;")
            .AssertText("rule(\"Hero Ana\")\n{\n    event\n    {\n        Player Died;\n        All;\n        Ana;")
            .AssertText("rule(\"Hero Soldier: 76\")\n{\n    event\n    {\n        Player Died;\n        All;\n        Soldier: 76;")
            .AssertText("rule(\"Both Team 2\")\n{\n    event\n    {\n        Ongoing - Each Player;\n        Team 2;\n        Slot 5;")
            .AssertText("rule(\"Nested Team 1\")\n{\n    event\n    {\n        Ongoing - Each Player;\n        Team 1;\n        Slot 7;");

        AssertMessage("rule: \"I\" for team in [Hero.Ana] Team.team { }", "Team.team gives each rule the team its team is: write it as Team.Team1, Team.Team2 or Team.All");
        AssertMessage("rule: \"J\" for slot in [12] Player.slot { }", "Player.slot gives each rule the player its slot is: write it as a hero (Hero.Ana) or a slot's number from 0 to 11");
        AssertMessage("rule: \"J\" for slot in [1.5] Player.slot { }", "Player.slot gives each rule the player its slot is");
        AssertMessage("rule: \"K\" for slot in [1] Event.OngoingGlobal Player.slot { }", "Can't change rule Player type with an event type of Ongoing Global.");
        AssertMessage("rule: \"K\" for team in [Team.Team1] Event.OngoingGlobal Team.team { }", "Can't change rule Team type with an event type of Ongoing Global.");
        // A name that isn't the template's is still a setting's value to check.
        AssertMessage("rule: \"L\" for team in [Team.Team1] Team.other { }", "Invalid Team value.");

        // With no Event, they are player rules as the code is read too: Event Player is there, and the rule's own
        // variables are each player's.
        Compile("""
        playervar Number score;
        rule: "Score {team}" for team in [Team.Team1] Team.team { Number before = EventPlayer().score; EventPlayer().score = before + 1; }
        rule: "Slot {slot}" for slot in [3] Player.slot { EventPlayer().score += 2; }
        """).AssertOk().AssertText("Event Player.before = Event Player.score;");

        // A macro's value with a problem: it is shown on the list's name in the rule, not where the macro is.
        var fromMacro = Compile("Hero[] Wrong: [Hero.Ana];\nrule: \"W\" for team in Wrong Team.team { }");
        var wrong = fromMacro.Diagnostics.Enumerate().Single(diagnostic => diagnostic.message.StartsWith("Team.team gives"));
        Assert.AreEqual(1, wrong.range.Start.Line);
        Assert.AreEqual("rule: \"W\" for team in ".Length, wrong.range.Start.Character);
    }

    [TestMethod("Templates: the list must be written out, an array, and can't read the names or run actions")]
    public void ListErrors()
    {
        AssertMessage("globalvar Number[] spots = [1, 2]; rule: \"A\" for spot in spots { }", RuleTemplate.WrittenOut);
        AssertMessage("rule: \"B\" for spot in 5 { }", "A rule template makes a rule for each value of a list: Number isn't one");
        AssertMessage("rule: \"G\" for spot in [spot] { }", "The variable spot does not exist in the current scope.");
        AssertMessage("rule: \"H\" for spot in [EventPlayer()] { }", "A restricted value of type 'Event Player' cannot be called in this rule.");
        AssertMessage("class Thing { } rule: \"L\" for thing in [new Thing()] { }", "new Thing() makes an object with actions, so it can't be where no actions run");
        AssertMessage("class Thing { } Thing Made: new Thing(); rule: \"N\" for thing in [Made] { }", "cannot be used in a condition because it generates actions");
        AssertMessage("class Turret { rule for x in [1] { } }", RuleTemplate.InClass);
        // Not a template: 'for' without 'in' is a class's rule's.
        AssertMessage("rule: \"C\" for self { }", ObjectRules.OnlyInClass);
    }

    [TestMethod("Templates: the names: read-only, typed from the list, taken apart as a foreach does, only in the rule")]
    public void NameErrors()
    {
        AssertMessage("globalvar Number total; rule: \"F\" for spot in [1] { spot = 2; }", "The variable 'spot' cannot be set");
        AssertMessage("rule: \"E\" for (a, b) in [(1, 2, 3)] { }", "(Number, Number, Number) has 3 values, not 2: give a variable for each, or _ to skip one");
        AssertMessage("rule: \"E\" for (a, b) in [1, 2] { }", "Only a tuple or a record can be taken apart: Number is neither");
        AssertMessage("rule: \"T\" for amount in [1] Event.OngoingPlayer if (IsButtonHeld(EventPlayer(), amount)) { }", "Cannot convert type 'Number' to 'Button'");
        AssertMessage("rule: \"S\" for hero in [Hero.Ana] { } rule: \"R\" { Wait(hero); }", "The variable hero does not exist in the current scope.");
        // Fewer values than names: an error, not a crash.
        AssertMessage("rule: \"U\" for (first, second, third) in [(1, 2)] { }", "(Number, Number) has 2 values, not 3");
        // A macro that is its own value: OSTW's error, and the list isn't written out.
        AssertMessage("Number[] Loop: Loop; rule: \"V\" for amount in Loop { }", RuleTemplate.WrittenOut);
    }

    [TestMethod("Templates: what the editor is given: each template's names and types, its macro, and the rules it makes")]
    public void EditorData()
    {
        TestUtils.Setup();
        string code = """
        globalvar Number total;
        Button[] Buttons: [Button.Ability1, Button.Interact];
        class Shop { public static Number[] Prices: [5, 7]; }
        rule: "Pressed" for button in Buttons Event.OngoingPlayer { total++; }
        rule: "Price {price}" for price in Shop.Prices { total += price; }
        rule: "Team {team}" for (team, slot) in [(Team.Team1, 2), (Team.Team2, 3)] Team.team Player.slot { total += 2; }
        """;
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code));
        var templates = script.GetComponent<RuleTemplates>().All;
        Assert.AreEqual(3, templates.Count);
        CollectionAssert.AreEqual(new[] { "Buttons", "Prices", null }, templates.Select(template => template.Macro).ToArray());
        CollectionAssert.AreEqual(new[] { "button" }, templates[0].Names.Select(name => name.Name).ToArray());
        Assert.AreEqual("Button", templates[0].Names[0].CodeType.GetName());
        CollectionAssert.AreEqual(new[] { "team", "slot" }, templates[2].Names.Select(name => name.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "Team Team 1", "Team Team 2" }, templates[2].Entries.Select(entry => entry.Name).ToArray());
        CollectionAssert.AreEqual(new Team?[] { Team.Team1, Team.Team2 }, templates[2].Entries.Select(entry => entry.Team).ToArray());
        CollectionAssert.AreEqual(new PlayerSelector?[] { PlayerSelector.Slot2, PlayerSelector.Slot3 }, templates[2].Entries.Select(entry => entry.Player).ToArray());
        Assert.AreEqual(5, templates[2].RuleAt.range.Start.Line);
    }

    [TestMethod("Templates: an empty list makes no rules, and a {name} that isn't one is kept, each with a warning")]
    public void Warnings()
    {
        var empty = Compile("globalvar Number total; rule: \"C\" for spot in [] { total += 1; }");
        Assert.IsFalse(empty.Rules.Any(rule => rule.Name.StartsWith("C")), "an empty list made a rule");
        CollectionAssert.Contains(Messages(empty), RuleTemplate.Empty);

        var unknown = Compile("globalvar Number total; rule: \"D {sopt}\" for spot in [1] { total += spot; }");
        CollectionAssert.Contains(RuleNames(unknown), "D {sopt}");
        var warning = unknown.Diagnostics.Enumerate().Single(diagnostic => diagnostic.message.StartsWith("{sopt}"));
        Assert.AreEqual("{sopt} isn't one of the template's names (spot): the rules' names keep it as it is written", warning.message);
        // On the {…} itself.
        Assert.AreEqual("globalvar Number total; rule: \"D ".Length, warning.range.Start.Character);
        Assert.AreEqual("globalvar Number total; rule: \"D {sopt}".Length, warning.range.End.Character);

        // A macro's empty list: the warning is on the list's name.
        AssertMessage("Number[] None: []; rule: \"E\" for spot in None { }", RuleTemplate.Empty);
    }

    [TestMethod("Templates: disabled and the order are every rule's; the code lens counts all the rules made")]
    public void DisabledOrderAndCounts()
    {
        var result = Compile("""
        globalvar Number total;
        rule: "Last" 9 { total = 0; }
        disabled rule: "Off {n}" 5 for n in [1, 2] { total += n; }
        """).AssertOk();
        CollectionAssert.AreEqual(new[] { "Off 1", "Off 2", "Last" }, RuleNames(result));
        Assert.IsTrue(result.Rules.Where(rule => rule.Name.StartsWith("Off")).All(rule => rule.Disabled));
        result.AssertText("disabled rule(\"Off 1\")").AssertText("disabled rule(\"Off 2\")");

        // The code lens over 'rule': what both rules cost together.
        TestUtils.Setup();
        string code = "globalvar Number total;\nrule: \"Add {n}\" for n in [1, 2] { total += n; Wait(1); }\nrule: \"One\" { total = 0; }";
        // Dead code left in: nothing reads total, and leaving its sets out would leave fewer actions to count.
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { SourcedSettings = new(null, new() { RemoveDeadCode = false }) });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var titles = file.GetCodeLensRanges().OfType<ElementCountCodeLens>().OrderBy(lens => lens.Range.Start.Line).Select(lens => lens.GetCommand().Title).ToArray();
        Assert.AreEqual(2, titles.Length);
        int elements = script.WorkshopRules.Where(rule => rule.Name.StartsWith("Add")).Sum(rule => rule.ElementCount());
        Assert.AreEqual($"2 rules, 4 actions, {elements} elements", titles[0]);
        StringAssert.StartsWith(titles[1], "1 actions, ");

        // One value: one rule.
        var single = new DeltinScript(new TranslateSettings(new Diagnostics(), "globalvar Number total;\nrule: \"Add\" for n in [1] { total += n; }") { SourcedSettings = new(null, new() { RemoveDeadCode = false }) });
        StringAssert.StartsWith(single.ScriptFromUri(new Uri("inmemory://temp.ostw"))!.GetCodeLensRanges().OfType<ElementCountCodeLens>().Single().GetCommand().Title, "1 rule, 1 actions, ");
    }

    [TestMethod("Templates: a name's hover says each rule has its own value, and goes to where it is given")]
    public void Hover()
    {
        TestUtils.Setup();
        string code = "globalvar Number total;\nrule: \"Add\" for amount in [1, 2]\n{ total += amount; }";
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var use = new DocPos(2, "{ total += am".Length);
        var hover = file.GetHoverRanges().Last(range => range.Range.IsInside(use)).Content.ToString(false);
        StringAssert.Contains(hover, "each rule made has its own");
        var link = file.GetDefinitionLinks().Single(link => link.OriginSelectionRange!.Start.Line == 2 && link.OriginSelectionRange.Start.Character == "{ total += ".Length);
        Assert.AreEqual(1, link.TargetRange.Start.Line);
    }

    [TestMethod("Templates: {price} in the rule's name is a use of price: renamed with it, with its hover and definition")]
    public void PlaceholderIsAUse()
    {
        TestUtils.Setup();
        string code = "globalvar Number total;\nrule: \"Buy {hero} for {price}\" for (hero, price) in [(Hero.Ana, 5)]\n{ total += price; }";
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        int inName = lines[1].IndexOf("{price}") + 1, given = lines[1].IndexOf("price)"), used = lines[2].IndexOf("price");
        var key = file.Elements.KeyFromPosition(new DocPos(1, given)).key;
        Assert.IsNotNull(key);
        var uses = script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(key)
            .Select(link => (link.Location.range.Start.Line, link.Location.range.Start.Character, link.Location.range.End.Character)).ToArray();
        // Renaming price renames it where it is given, used, and in the name: the name's text only, not its braces.
        CollectionAssert.AreEquivalent(new[] { (1, inName, inName + 5), (1, given, given + 5), (2, used, used + 5) }, uses);

        // Inside the name: the name's hover, and its definition where the template gives it.
        var hover = file.GetHoverRanges().Last(range => range.Range.IsInside(new DocPos(1, inName + 1))).Content.ToString(false);
        StringAssert.Contains(hover, "each rule made has its own");
        var link = file.GetDefinitionLinks().Single(link => link.OriginSelectionRange!.Start.Line == 1 && link.OriginSelectionRange.Start.Character == inName);
        Assert.AreEqual(given, link.TargetRange.Start.Character);
    }

    [TestMethod("Templates: new for a class's object can't be in a condition, but a starting value can make one")]
    public void NewInConditions()
    {
        AssertMessage("""
        class Thing { public Number hp = 5; }
        globalvar Thing made;
        rule: "M" if (new Thing() != null) { made = null; }
        """, "new Thing() makes an object with actions, so it can't be where no actions run, as in a condition");

        // Starting values are set by actions: they can.
        Compile("""
        class Thing { public Number hp = 5; }
        Thing Made: new Thing();
        globalvar Thing made = Made;
        playervar Thing mine = new Thing();
        globalvar Thing[] all = [new Thing(), new Thing()];
        record Offer(Number price);
        rule: "x" if (new Offer(5).price == 5) { made = new Thing(); }
        """).AssertOk();
    }
}

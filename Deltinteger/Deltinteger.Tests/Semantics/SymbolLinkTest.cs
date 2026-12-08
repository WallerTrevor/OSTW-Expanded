using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Rename and find-uses (in VS Code and in the editor) follow the compiler's links from a declaration to every
/// place that names it. A place the compiler does not link is missed by a rename, which then breaks it.
/// </summary>
[TestClass]
public class SymbolLinkTest
{
    const string Code = """
        struct Tier
        {
            public Number Cost;
            public Number Rate;
        }
        globalvar Tier[] tiers;
        enum Attack
        {
            Punch,
            Hit(Number)
        }
        globalvar Attack attack;

        rule: 'Links'
        {
            tiers += [{Cost: 1, Rate: 2}];
            tiers[0].Cost = 5;
            attack = Attack.Hit(3);
            if (attack is Attack.Punch) { }
        }
        """;

    const string ClassCode = """
        class Weapon
        {
            public Number Ammo;
            public static Number Made;
            public constructor(in Number ammo)
            {
                Ammo = ammo;
                Made += 1;
            }
            public virtual void Fire()
            {
                Ammo -= 1;
            }
        }
        class Shotgun : Weapon
        {
            public override void Fire()
            {
            }
        }
        class Box<T>
        {
            public T Held;
        }
        class LabelBox : Box<String>
        {
        }
        globalvar Weapon rifle = new Weapon(30);
        globalvar Shotgun pump = new Shotgun();

        rule: 'Classes'
        {
            rifle.Fire();
            pump.Fire();
            rifle.Ammo = Weapon.Made;
        }
        """;

    const string EventCode = """
        globalvar Number total;
        event Scored(Number points);
        on Scored
        {
            total += points;
        }
        rule: 'Fire'
        {
            Scored(3);
        }
        """;

    /// <summary>
    /// The places that name what is declared at `name` on the first line containing `lineText`: each place's
    /// trimmed line, and the text the link covers (a rename replaces exactly that text).
    /// </summary>
    static List<(string line, string text)> Links(string code, string lineText, string name)
    {
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
        int lineIndex = Array.FindIndex(lines, line => line.Contains(lineText));
        var key = file.Elements.KeyFromPosition(new DocPos(lineIndex, lines[lineIndex].IndexOf(name) + 1)).key;
        Assert.IsNotNull(key, $"Nothing is declared at {name}.");
        return script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(key).Select(link =>
        {
            var range = link.Location.range;
            string line = lines[range.Start.Line];
            string text = range.Start.Line == range.End.Line ? line[range.Start.Character..range.End.Character] : line[range.Start.Character..];
            return (line.Trim(), text);
        }).ToList();
    }

    static List<string> Uses(string code, string lineText, string name) => Links(code, lineText, name).Select(link => link.line).ToList();

    [TestMethod("Struct literal keys are uses of the struct's variables")]
    public void StructLiteralKeys()
    {
        var uses = Uses(Code, "public Number Cost;", "Cost");
        CollectionAssert.Contains(uses, "tiers += [{Cost: 1, Rate: 2}];");
        CollectionAssert.Contains(uses, "tiers[0].Cost = 5;");
    }

    [TestMethod("A struct's name links to where it is used as a type")]
    public void StructTypeUse()
    {
        CollectionAssert.Contains(Uses(Code, "struct Tier", "Tier"), "globalvar Tier[] tiers;");
    }

    [TestMethod("An enum member holding values links to its uses")]
    public void EnumMemberWithValues()
    {
        CollectionAssert.Contains(Uses(Code, "Hit(Number)", "Hit"), "attack = Attack.Hit(3);");
    }

    [TestMethod("An enum member links to the patterns that match it")]
    public void EnumMemberPattern()
    {
        CollectionAssert.Contains(Uses(Code, "Punch,", "Punch"), "if (attack is Attack.Punch) { }");
    }

    [TestMethod("A class's name links to its types, objects, subclasses and static uses")]
    public void ClassNameUses()
    {
        var uses = Uses(ClassCode, "class Weapon", "Weapon");
        CollectionAssert.Contains(uses, "class Shotgun : Weapon");
        CollectionAssert.Contains(uses, "globalvar Weapon rifle = new Weapon(30);");
        CollectionAssert.Contains(uses, "rifle.Ammo = Weapon.Made;");
    }

    [TestMethod("A virtual method links to its overrides and to calls made through subclasses")]
    public void VirtualMethodOverrides()
    {
        var uses = Uses(ClassCode, "public virtual void Fire()", "Fire");
        CollectionAssert.Contains(uses, "public override void Fire()");
        CollectionAssert.Contains(uses, "rifle.Fire();");
        CollectionAssert.Contains(uses, "pump.Fire();");
    }

    [TestMethod("An override stands for the method it overrides")]
    public void OverrideStandsForBase()
    {
        var uses = Uses(ClassCode, "public override void Fire()", "Fire");
        CollectionAssert.Contains(uses, "public virtual void Fire()");
        CollectionAssert.Contains(uses, "rifle.Fire();");
        CollectionAssert.Contains(uses, "pump.Fire();");
    }

    [TestMethod("Every link to a generic class covers only its name")]
    public void GenericBaseClassLink()
    {
        var links = Links(ClassCode, "class Box<T>", "Box");
        CollectionAssert.Contains(links.Select(link => link.line).ToList(), "class LabelBox : Box<String>");
        foreach (var (line, text) in links)
            Assert.AreEqual("Box", text, $"The link in '{line}' covers more than the name.");
    }

    [TestMethod("An event links to its listeners and to the places that fire it, each link covering only its name")]
    public void EventLinks()
    {
        var links = Links(EventCode, "event Scored", "Scored");
        var lines = links.Select(link => link.line).ToList();
        CollectionAssert.Contains(lines, "on Scored");
        CollectionAssert.Contains(lines, "Scored(3);");
        foreach (var (line, text) in links)
            Assert.AreEqual("Scored", text, $"The link in '{line}' covers more than the name.");

        // Renaming from a listener renames the event.
        CollectionAssert.Contains(Uses(EventCode, "on Scored", "Scored"), "event Scored(Number points);");
    }

    [TestMethod("An event's parameters link to their uses in listeners")]
    public void EventParameterLinks()
    {
        CollectionAssert.Contains(Uses(EventCode, "event Scored", "points"), "total += points;");
    }
}

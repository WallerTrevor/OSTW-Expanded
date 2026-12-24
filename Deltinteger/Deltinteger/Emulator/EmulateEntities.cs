#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace Deltin.Deltinteger.Emulator;

/// <summary>
/// The entities the rules make and destroy: effects, icons, texts, damage and healing over time, damage and healing
/// modifications, health pools, assists and dummy bots. Each create action makes one with a new ID (from 1), which its
/// "Last ..." value gives back; a destroy action given the ID of one of its kind removes it, and anything else does
/// nothing. Tests count what is left (Destructors.cs destroys what owned fields hold).
/// A dummy bot is a number here, not a player: its slot is its ID, Team Of gives All Teams, and Entity Exists says
/// whether it is still there. No rule runs for it. IDs start at 1, so 0 (null, a player) names none.
/// </summary>
public class EmulateEntities
{
    /// <summary>The create actions: the value that gives back what each made, and the kind it is.</summary>
    static readonly Dictionary<string, (string Last, string Kind)> creates = new()
    {
        ["Create Effect"] = ("Last Created Entity", "Effect"),
        ["Create Beam Effect"] = ("Last Created Entity", "Effect"),
        ["Create Projectile Effect"] = ("Last Created Entity", "Effect"),
        ["Create Icon"] = ("Last Created Entity", "Icon"),
        ["Create Dummy Bot"] = ("Last Created Entity", "Dummy Bot"),
        ["Create HUD Text"] = ("Last Text ID", "HUD Text"),
        ["Create In-World Text"] = ("Last Text ID", "In-World Text"),
        ["Create Progress Bar HUD Text"] = ("Last Text ID", "Progress Bar HUD Text"),
        ["Create Progress Bar In-World Text"] = ("Last Text ID", "Progress Bar In-World Text"),
        ["Start Damage Over Time"] = ("Last Damage Over Time ID", "Damage Over Time"),
        ["Start Heal Over Time"] = ("Last Heal Over Time ID", "Heal Over Time"),
        ["Start Damage Modification"] = ("Last Damage Modification ID", "Damage Modification"),
        ["Start Healing Modification"] = ("Last Healing Modification ID", "Healing Modification"),
        ["Add Health Pool To Player"] = ("Last Created Health Pool", "Health Pool"),
        ["Start Assist"] = ("Last Assist ID", "Assist"),
    };

    /// <summary>The destroy actions, with the kind each destroys. Destroy Dummy Bot takes a team and a slot instead.</summary>
    static readonly Dictionary<string, string> destroys = new()
    {
        ["Destroy Effect"] = "Effect",
        ["Destroy Icon"] = "Icon",
        ["Destroy HUD Text"] = "HUD Text",
        ["Destroy In-World Text"] = "In-World Text",
        ["Destroy Progress Bar HUD Text"] = "Progress Bar HUD Text",
        ["Destroy Progress Bar In-World Text"] = "Progress Bar In-World Text",
        ["Stop Damage Over Time"] = "Damage Over Time",
        ["Stop Heal Over Time"] = "Heal Over Time",
        ["Stop Damage Modification"] = "Damage Modification",
        ["Stop Healing Modification"] = "Healing Modification",
        ["Remove Health Pool From Player"] = "Health Pool",
        ["Stop Assist"] = "Assist",
    };

    /// <summary>The actions that destroy every entity of a kind.</summary>
    static readonly Dictionary<string, string> destroyAlls = new()
    {
        ["Destroy All Effects"] = "Effect",
        ["Destroy All Icons"] = "Icon",
        ["Destroy All HUD Text"] = "HUD Text",
        ["Destroy All In-World Text"] = "In-World Text",
        ["Destroy All Progress Bar HUD Text"] = "Progress Bar HUD Text",
        ["Destroy All Progress Bar In-World Text"] = "Progress Bar In-World Text",
        ["Destroy All Dummy Bots"] = "Dummy Bot",
        ["Stop All Damage Modifications"] = "Damage Modification",
        ["Stop All Assists"] = "Assist",
    };

    /// <summary>The actions that stop every entity of a kind a player has. Entities have no owner here.</summary>
    static readonly Dictionary<string, string> stopAllsOfPlayer = new()
    {
        ["Stop All Damage Over Time"] = "Damage Over Time",
        ["Stop All Heal Over Time"] = "Heal Over Time",
        ["Remove All Health Pools From Player"] = "Health Pool",
    };

    public static bool IsCreate(string action) => creates.ContainsKey(action);
    public static bool IsDestroy(string action) => destroys.ContainsKey(action);
    public static bool IsDestroyAll(string action) => destroyAlls.ContainsKey(action);
    public static bool IsStopAllOfPlayer(string action) => stopAllsOfPlayer.ContainsKey(action);
    public static bool IsLastValue(string value) => creates.Values.Any(create => create.Last == value);

    readonly Dictionary<double, string> live = new();
    readonly Dictionary<string, double> last = new();
    double nextId;

    /// <summary>A create action ran: a new entity of its kind.</summary>
    public void Create(string action)
    {
        var (lastValue, kind) = creates[action];
        double id = ++nextId;
        live[id] = kind;
        last[lastValue] = id;
    }

    /// <summary>A destroy action ran with an ID: the entity of its kind with that ID is gone.</summary>
    public void Destroy(string action, EmulateValue id)
    {
        if (live.TryGetValue(id.AsNumber(), out var kind) && kind == destroys[action])
            live.Remove(id.AsNumber());
    }

    /// <summary>Destroy Dummy Bot ran with a slot: the bot in it (whose ID it is) is gone.</summary>
    public void DestroyBot(EmulateValue slot)
    {
        if (live.TryGetValue(slot.AsNumber(), out var kind) && kind == "Dummy Bot")
            live.Remove(slot.AsNumber());
    }

    /// <summary>Destroy All Effects and the like: every entity of the action's kind is gone.</summary>
    public void DestroyAll(string action)
    {
        string kind = destroyAlls[action];
        foreach (var id in live.Where(entity => entity.Value == kind).Select(entity => entity.Key).ToList())
            live.Remove(id);
    }

    /// <summary>The entities of the kind a Stop All ... of a player action stops.</summary>
    public int CountFor(string stopAllOfPlayer) => Count(stopAllsOfPlayer[stopAllOfPlayer]);

    /// <summary>The ID a "Last ..." value gives: what the last create action of its kinds made, or 0.</summary>
    public double Last(string value) => last.TryGetValue(value, out var id) ? id : 0;

    /// <summary>Whether an entity with the ID is made and not destroyed.</summary>
    public bool Exists(EmulateValue id) => live.ContainsKey(id.AsNumber());

    /// <summary>The entities of a kind ("Effect", "HUD Text"...), or of every kind, made and not destroyed.</summary>
    public int Count(string? kind = null) => kind is null ? live.Count : live.Values.Count(liveKind => liveKind == kind);

    /// <summary>Each entity made and not destroyed, as "Kind #ID", in the order they were made.</summary>
    public IEnumerable<string> Describe() => live.OrderBy(entity => entity.Key).Select(entity => $"{entity.Value} #{entity.Key}");
}

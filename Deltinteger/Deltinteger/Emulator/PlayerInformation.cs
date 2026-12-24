#nullable enable

using System.Collections.Generic;
using System.Linq;

namespace Deltin.Deltinteger.Emulator;

/// <summary>Represents an emulated player.</summary>
public class PlayerInformation(string name, bool isHost)
{
    /// <summary>The name of the player in the emulator.</summary>
    public string Name { get; } = name;
    /// <summary>The unique emulation value referencing this player.</summary>
    public EmulateValue.Player Value { get; } = new(name);
    /// <summary>Is this player the host of the game?</summary>
    public bool IsHost { get; } = isHost;
    /// <summary>The player's personal variable set (Player Variables)</summary>
    public EmulateVariableSet Variables { get; } = new();
    /// <summary>The way the player faces, in degrees, as Horizontal Facing Angle Of and Vertical Facing Angle Of give it
    /// (vertical is positive looking down). A test sets it (EmulateScript.SetFacing).</summary>
    public double HorizontalFacing { get; set; }
    public double VerticalFacing { get; set; }
    /// <summary>The buttons the player holds down, by their workshop names (Interact): Is Button Held. A test sets them
    /// (EmulateScript.HoldButton).</summary>
    public HashSet<string> HeldButtons { get; } = [];
}

/// <summary>Holds a list of emulated players.</summary>
public class PlayerList
{
    readonly List<PlayerInformation> players = [];

    /// <summary>The players, in the order they joined.</summary>
    public IEnumerable<PlayerInformation> Players => players;

    /// <summary>Finds a player in the emulation using it's unique emulation value.</summary>
    public PlayerInformation? GetPlayerInformationFromValue(EmulateValue value)
        => players.FirstOrDefault(p => p.Value == value);

    /// <summary>Finds a player by it's name.</summary>
    public PlayerInformation? GetPlayerInformationFromName(string name)
        => players.FirstOrDefault(p => p.Value.Name == name);

    /// <summary>Adds a player to the emulation.</summary>
    public PlayerInformation AddPlayer(string name, bool isHost)
    {
        var instance = new PlayerInformation(name, isHost);
        players.Add(instance);
        return instance;
    }

    /// <summary>A player leaves: they are no longer found, and Entity Exists of them is false.</summary>
    public void RemovePlayer(PlayerInformation player) => players.Remove(player);

    /// <summary>Finds the simulated host of the game.</summary>
    public EmulateValue? GetHostValue() => players.FirstOrDefault(p => p.IsHost)?.Value;
}
#nullable enable

using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Elements;

namespace Deltin.Deltinteger.Parse.SaveCodes;

/// <summary>
/// What save codes become in the workshop, for one build (see the top of SaveCodes.cs). Each part is made the first
/// time code that uses it is compiled: the shared variables, the two shared subroutines, and each save code's two.
/// The subroutines never wait, so the shared variables are never in use by two rules at once.
/// </summary>
class SaveCodeWorkshop
{
    // The keypad: 5 keys a row, 8 degrees apart, 3 meters away. Rows 0 to 3 are the characters; in row 4, column 1 is
    // BACK and column 3 DONE.
    const double KeySpacing = 8, KeyDistance = 3, KeyScale = 2;
    const int Back = 21, Done = 23;

    public Workshop.ToWorkshop ToWorkshop { get; }
    DeltinScript Script => ToWorkshop.DeltinScript;

    // The values the subroutines pass and work with.
    IndexReference? _text, _values, _spec, _digits, _spans, _index, _inner, _chunk, _place, _sum, _start, _player;
    IndexReference Text => _text ??= Global("saveCodeText");
    IndexReference Values => _values ??= Global("saveCodeValues");
    IndexReference Spec => _spec ??= Global("saveCodeSpec");
    IndexReference Digits => _digits ??= Global("saveCodeDigits");
    IndexReference Spans => _spans ??= Global("saveCodeSpans");
    IndexReference Index => _index ??= Global("saveCodeIndex");
    IndexReference Inner => _inner ??= Global("saveCodeInner");
    IndexReference Chunk => _chunk ??= Global("saveCodeChunk");
    IndexReference Place => _place ??= Global("saveCodePlace");
    /// <summary>The check's sum; after checking a code, whether it was right.</summary>
    IndexReference Sum => _sum ??= Global("saveCodeSum");
    /// <summary>A chunk's first value; for a moment, a character's digit, or the key pressed.</summary>
    IndexReference Start => _start ??= Global("saveCodeStart");
    /// <summary>The player whose variables a save code's subroutine reads or sets.</summary>
    IndexReference Player => _player ??= Global("saveCodePlayer");

    // The keypad's: who has it open, and each player's save code (its number; negative until Interact is let go), what
    // they typed, and the way they faced when it opened.
    IndexReference? _askers, _asking, _typed, _facing;
    IndexReference Askers => _askers ??= Global("saveCodeAskers");
    IndexReference Asking => _asking ??= Script.VarCollection.Assign("saveCodeAsking", false, false);
    IndexReference Typed => _typed ??= Script.VarCollection.Assign("saveCodeTyped", false, false);
    IndexReference Facing => _facing ??= Script.VarCollection.Assign("saveCodeFacing", false, false);

    Subroutine? _make, _check;
    readonly Dictionary<SaveCodeProvider, Subroutine> _codeSubroutines = [], _loadSubroutines = [];
    readonly Dictionary<SaveCodeProvider, IndexReference> _codes = [];

    public SaveCodeWorkshop(Workshop.ToWorkshop toWorkshop) => ToWorkshop = toWorkshop;

    IndexReference Global(string name) => Script.VarCollection.Assign(name, true, false);

    static Element Alphabet() => Element.CustomString(SaveCodeLayout.Alphabet);

    // ---- The methods ----

    /// <summary>Code(player): the save code's subroutine makes the code; it is kept for the player (or the game).</summary>
    public Element Code(ActionSet actionSet, SaveCodeProvider provider, Element? player)
    {
        if (player is not null)
        {
            actionSet.AddAction(Player.SetVariable(player));
            // The code is read for the same player: one picked at random would be picked again.
            if (Sequences.SequenceProvider.UsesRandom(player))
                player = Player.Get();
        }
        actionSet.AddAction(Element.CallSubroutine(CodeSubroutine(provider)));
        return CodeOf(provider).Get(player);
    }

    /// <summary>Load(player, code): the save code's subroutine checks it and sets the variables. Gives whether it was right.</summary>
    public Element Load(ActionSet actionSet, SaveCodeProvider provider, Element? player, Element code)
    {
        if (player is not null)
            actionSet.AddAction(Player.SetVariable(player));
        actionSet.AddAction(Text.SetVariable(code));
        actionSet.AddAction(Element.CallSubroutine(LoadSubroutine(provider)));
        return Sum.Get();
    }

    /// <summary>AskForCode(player): the keypad opens for them, empty, in the way they face. It works once Interact is let
    /// go (the keypad's rules).</summary>
    public void AskForCode(ActionSet actionSet, SaveCodeProvider provider, Element player)
    {
        player = Steady(actionSet, player)!;
        actionSet.AddAction(Askers.ModifyVariable(Operation.RemoveFromArrayByValue, player));
        actionSet.AddAction(Askers.ModifyVariable(Operation.AppendToArray, player));
        actionSet.AddAction(Asking.SetVariable(Element.Num(-provider.Id), player));
        actionSet.AddAction(Typed.SetVariable(Element.CustomString(""), player));
        actionSet.AddAction(Facing.SetVariable(Element.Part("Horizontal Facing Angle Of", player), player));
    }

    /// <summary>IsAsking(player): the keypad is open for this save code.</summary>
    public Element IsAsking(SaveCodeProvider provider, Element player)
        => Element.Compare(Element.Abs(Asking.Get(player)), Operator.Equal, Element.Num(provider.Id));

    /// <summary>A player picked at random is picked once, as each action would pick again.</summary>
    Element? Steady(ActionSet actionSet, Element? player)
    {
        if (player is null || !Sequences.SequenceProvider.UsesRandom(player))
            return player;
        actionSet.AddAction(Player.SetVariable(player));
        return Player.Get();
    }

    /// <summary>The variable that keeps a save code's last code: a player variable for a playervar save code.</summary>
    IndexReference CodeOf(SaveCodeProvider provider)
    {
        if (!_codes.TryGetValue(provider, out var code))
            _codes[provider] = code = Script.VarCollection.Assign(provider.Name + "Code", !provider.IsPlayer, false);
        return code;
    }

    // ---- A save code's subroutines ----

    /// <summary>"Save code: Progress (code)": its values in order, each from 0 below its span, then the shared
    /// subroutine makes the code, kept for the player.</summary>
    Subroutine CodeSubroutine(SaveCodeProvider provider)
    {
        if (_codeSubroutines.TryGetValue(provider, out var subroutine))
            return subroutine;
        subroutine = _codeSubroutines[provider] = NewSubroutine("Save code: " + provider.Name + " (code)", provider.Name + "MakeCode", out var rule);
        var actions = rule.ActionSet;
        var target = provider.IsPlayer ? Player.Get() : null;

        // Values that aren't arrays, side by side, are added at once.
        bool started = false;
        var waiting = new List<Element>();
        void AddWaiting()
        {
            if (waiting.Count == 0) return;
            actions.AddAction(started
                ? Values.ModifyVariable(Operation.AppendToArray, waiting.Count == 1 ? waiting[0] : Element.CreateArray(waiting.ToArray()))
                : Values.SetVariable(Element.CreateArray(waiting.ToArray())));
            started = true;
            waiting.Clear();
        }

        foreach (var field in provider.Fields)
        {
            var value = (Element)Script.DefaultIndexAssigner[field.Var].GetVariable(target);
            if (field.Length is null)
            {
                waiting.Add(InSpan(field, value));
                continue;
            }
            AddWaiting();
            if (!started)
            {
                actions.AddAction(Values.SetVariable(Element.EmptyArray()));
                started = true;
            }
            // An array: each of its values, up to the length kept (a value it doesn't have is 0).
            actions.AddAction(Element.ForGlobalVariable(Index.WorkshopVariable, 0, field.Length.Value, 1));
            actions.AddAction(Values.ModifyVariable(Operation.AppendToArray, InSpan(field, Element.ValueInArray(value, Index.Get()))));
            actions.AddAction(Element.End());
        }
        AddWaiting();

        actions.AddAction(Spec.SetVariable(SpecOf(provider)));
        actions.AddAction(Element.CallSubroutine(Make()));
        actions.AddAction(CodeOf(provider).SetVariable(Text.Get(), target));
        Finish(rule);
        return subroutine;
    }

    /// <summary>"Save code: Progress (load)": the shared subroutine checks the code and works out the values; when the
    /// code is right, each variable is set from them.</summary>
    Subroutine LoadSubroutine(SaveCodeProvider provider)
    {
        if (_loadSubroutines.TryGetValue(provider, out var subroutine))
            return subroutine;
        subroutine = _loadSubroutines[provider] = NewSubroutine("Save code: " + provider.Name + " (load)", provider.Name + "LoadCode", out var rule);
        var actions = rule.ActionSet;
        var target = provider.IsPlayer ? Player.Get() : null;

        actions.AddAction(Spec.SetVariable(SpecOf(provider)));
        actions.AddAction(Element.CallSubroutine(Check()));
        actions.AddAction(Element.If(Sum.Get()));
        int at = 0;
        foreach (var field in provider.Fields)
        {
            Element value;
            if (field.Length is int length)
            {
                var slice = Element.Slice(Values.Get(), Element.Num(at), Element.Num(length));
                value = field.Kind == SaveCodeKind.Boolean ? Element.Map(slice, Element.Compare(Element.ArrayElement(), Operator.Equal, Element.Num(1)))
                    : field.Min == 0 ? slice
                    : Element.Map(slice, Plus(Element.ArrayElement(), field.Min));
            }
            else
            {
                var stored = Element.ValueInArray(Values.Get(), Element.Num(at));
                value = field.Kind == SaveCodeKind.Boolean ? Element.Compare(stored, Operator.Equal, Element.Num(1)) : Plus(stored, field.Min);
            }
            Script.DefaultIndexAssigner[field.Var].Set(actions, value, target, []);
            at += field.Count;
        }
        actions.AddAction(Element.End());
        Finish(rule);
        return subroutine;
    }

    /// <summary>A value from 0 below its span: a Boolean as it is (true counts as 1), a Number rounded and kept within
    /// its range, an enum's member counted from the lowest.</summary>
    static Element InSpan(SaveCodeField field, Element value) => field.Kind switch
    {
        SaveCodeKind.Boolean => value,
        SaveCodeKind.Number => Element.Min(Element.Max(Plus(Element.RoundToInt(value, Rounding.Nearest), -field.Min), Element.Num(0)), Element.Num(field.Span - 1)),
        _ => Element.Min(Element.Max(Plus(value, -field.Min), Element.Num(0)), Element.Num(field.Span - 1))
    };

    /// <summary>A value plus a number written out: value + 3, value - 8, or the value alone for 0.</summary>
    static Element Plus(Element value, double number) => number switch
    {
        0 => value,
        > 0 => Element.Add(value, Element.Num(number)),
        _ => Element.Subtract(value, Element.Num(-number))
    };

    /// <summary>The spec the shared subroutines follow: [salt, most characters, span, count, span, count...], each span
    /// with how many values in a row have it.</summary>
    static Element SpecOf(SaveCodeProvider provider)
    {
        var layout = provider.Layout!;
        var spec = new List<Element> { Element.Num(provider.Salt), Element.Num(layout.MostLength) };
        double? span = null;
        int count = 0;
        foreach (var next in layout.Spans)
        {
            if (span == next)
            {
                count++;
                continue;
            }
            if (span is double last)
                spec.AddRange([Element.Num(last), Element.Num(count)]);
            span = next;
            count = 1;
        }
        if (span is double final)
            spec.AddRange([Element.Num(final), Element.Num(count)]);
        return Element.CreateArray(spec.ToArray());
    }

    // ---- The shared subroutines ----

    /// <summary>"Save codes: make": the code of saveCodeValues, following saveCodeSpec, in saveCodeText.</summary>
    Subroutine Make()
    {
        if (_make is not null)
            return _make;
        _make = NewSubroutine("Save codes: make", "SaveCodesMake", out var rule);
        var actions = rule.ActionSet;

        ExpandSpans(actions);

        // The values, a chunk at a time: when the next value doesn't fit (or there is none), the chunk's digits.
        actions.AddAction(Digits.SetVariable(Element.EmptyArray()));
        actions.AddAction(Chunk.SetVariable(Element.Num(0)));
        actions.AddAction(Place.SetVariable(Element.Num(1)));
        actions.AddAction(Element.ForGlobalVariable(Index.WorkshopVariable, 0, Element.CountOf(Spans.Get()) + 1, 1));
        actions.AddAction(Element.If(ChunkEnds()));
        actions.AddAction(Element.While(Place.Get() > 1));
        actions.AddAction(Digits.ModifyVariable(Operation.AppendToArray, Chunk.Get() % SaveCodeLayout.Base));
        actions.AddAction(Chunk.SetVariable(Element.RoundToInt(Chunk.Get() / SaveCodeLayout.Base, Rounding.Down)));
        actions.AddAction(Place.SetVariable(Element.RoundToInt(Place.Get() / SaveCodeLayout.Base, Rounding.Up)));
        actions.AddAction(Element.End());
        actions.AddAction(Element.End());
        actions.AddAction(Chunk.ModifyVariable(Operation.Add, Element.ValueInArray(Values.Get(), Index.Get()) * Place.Get()));
        actions.AddAction(Place.ModifyVariable(Operation.Multiply, Element.ValueInArray(Spans.Get(), Index.Get())));
        actions.AddAction(Element.End());

        // Digits of 0 at the end are left out: the check reads them as 0.
        actions.AddAction(Element.While(Element.And(
            Element.CountOf(Digits.Get()) > 0,
            Element.Compare(Element.LastOf(Digits.Get()), Operator.Equal, Element.Num(0)))));
        actions.AddAction(Digits.ModifyVariable(Operation.RemoveFromArrayByIndex, Element.CountOf(Digits.Get()) - 1));
        actions.AddAction(Element.End());

        // The check goes first: (salt + 1 * d0 + 2 * d1 ...) % 397, as two digits.
        actions.AddAction(Sum.SetVariable(Element.FirstOf(Spec.Get())));
        actions.AddAction(Element.ForGlobalVariable(Index.WorkshopVariable, 0, Element.CountOf(Digits.Get()), 1));
        actions.AddAction(Sum.ModifyVariable(Operation.Add, (Index.Get() + 1) * Element.ValueInArray(Digits.Get(), Index.Get())));
        actions.AddAction(Element.End());
        actions.AddAction(Sum.ModifyVariable(Operation.Modulo, Element.Num(SaveCodeLayout.CheckModulus)));
        actions.AddAction(Digits.SetVariable(Element.Append(
            Element.CreateArray(Sum.Get() % SaveCodeLayout.Base, Element.RoundToInt(Sum.Get() / SaveCodeLayout.Base, Rounding.Down)),
            Digits.Get())));

        // The characters, with a dash after every 4.
        actions.AddAction(Text.SetVariable(Element.CustomString("")));
        actions.AddAction(Element.ForGlobalVariable(Index.WorkshopVariable, 0, Element.CountOf(Digits.Get()), 1));
        actions.AddAction(Text.SetVariable(Element.CustomString("{0}{1}{2}",
            Text.Get(),
            Element.TernaryConditional(
                Element.And(Index.Get() > 0, Element.Compare(Index.Get() % 4, Operator.Equal, Element.Num(0))),
                Element.CustomString("-"),
                Element.CustomString("")),
            Element.Part("Char In String", Alphabet(), Element.ValueInArray(Digits.Get(), Index.Get())))));
        actions.AddAction(Element.End());
        Finish(rule);
        return _make;
    }

    /// <summary>"Save codes: check": whether saveCodeText is right for saveCodeSpec, in saveCodeSum, and when it is,
    /// its values in saveCodeValues.</summary>
    Subroutine Check()
    {
        if (_check is not null)
            return _check;
        _check = NewSubroutine("Save codes: check", "SaveCodesCheck", out var rule);
        var actions = rule.ActionSet;

        // Each character's digit (characters that aren't in codes are skipped), and the sum the check should be.
        actions.AddAction(Digits.SetVariable(Element.EmptyArray()));
        actions.AddAction(Sum.SetVariable(Element.FirstOf(Spec.Get())));
        actions.AddAction(Element.ForGlobalVariable(Index.WorkshopVariable, 0, Element.StringLength(Text.Get()), 1));
        actions.AddAction(Start.SetVariable(Element.Part("Index Of String Char", Alphabet(), Element.Part("Char In String", Text.Get(), Index.Get()))));
        actions.AddAction(Element.If(Start.Get() >= 0));
        actions.AddAction(Sum.ModifyVariable(Operation.Add, Element.Max(Element.CountOf(Digits.Get()) - 1, Element.Num(0)) * Start.Get()));
        actions.AddAction(Digits.ModifyVariable(Operation.AppendToArray, Start.Get()));
        actions.AddAction(Element.End());
        actions.AddAction(Element.End());

        // Right: the check, and no more digits than the longest code has.
        actions.AddAction(Sum.SetVariable(Element.And(
            Element.And(Element.CountOf(Digits.Get()) >= 2, Element.CountOf(Digits.Get()) <= Element.ValueInArray(Spec.Get(), Element.Num(1))),
            Element.Compare(
                Sum.Get() % SaveCodeLayout.CheckModulus,
                Operator.Equal,
                Element.FirstOf(Digits.Get()) + Element.ValueInArray(Digits.Get(), Element.Num(1)) * SaveCodeLayout.Base))));

        // The values: a chunk's digits (a digit left out is 0), then its values, the first the lowest.
        actions.AddAction(Element.If(Sum.Get()));
        ExpandSpans(actions);
        actions.AddAction(Values.SetVariable(Element.EmptyArray()));
        actions.AddAction(Digits.SetVariable(Element.Slice(Digits.Get(), Element.Num(2), Element.Num(Constants.MAX_ARRAY_LENGTH))));
        actions.AddAction(Place.SetVariable(Element.Num(1)));
        actions.AddAction(Start.SetVariable(Element.Num(0)));
        actions.AddAction(Element.ForGlobalVariable(Index.WorkshopVariable, 0, Element.CountOf(Spans.Get()) + 1, 1));
        actions.AddAction(Element.If(ChunkEnds()));
        actions.AddAction(Chunk.SetVariable(Element.Num(0)));
        actions.AddAction(Inner.SetVariable(Element.Num(1)));
        actions.AddAction(Element.While(Place.Get() > 1));
        actions.AddAction(Chunk.ModifyVariable(Operation.Add, Element.FirstOf(Digits.Get()) * Inner.Get()));
        actions.AddAction(Digits.ModifyVariable(Operation.RemoveFromArrayByIndex, Element.Num(0)));
        actions.AddAction(Inner.ModifyVariable(Operation.Multiply, Element.Num(SaveCodeLayout.Base)));
        actions.AddAction(Place.SetVariable(Element.RoundToInt(Place.Get() / SaveCodeLayout.Base, Rounding.Up)));
        actions.AddAction(Element.End());
        actions.AddAction(Element.ForGlobalVariable(Inner.WorkshopVariable, Start.Get(), Index.Get(), 1));
        actions.AddAction(Values.ModifyVariable(Operation.AppendToArray, Chunk.Get() % Element.ValueInArray(Spans.Get(), Inner.Get())));
        actions.AddAction(Chunk.SetVariable(Element.RoundToInt(Chunk.Get() / Element.ValueInArray(Spans.Get(), Inner.Get()), Rounding.Down)));
        actions.AddAction(Element.End());
        actions.AddAction(Start.SetVariable(Index.Get()));
        actions.AddAction(Element.End());
        actions.AddAction(Place.ModifyVariable(Operation.Multiply, Element.ValueInArray(Spans.Get(), Index.Get())));
        actions.AddAction(Element.End());
        actions.AddAction(Element.End());
        Finish(rule);
        return _check;
    }

    /// <summary>Each value's span, from the spec's (span, count) pairs.</summary>
    void ExpandSpans(ActionSet actions)
    {
        actions.AddAction(Spans.SetVariable(Element.EmptyArray()));
        actions.AddAction(Element.ForGlobalVariable(Index.WorkshopVariable, 2, Element.CountOf(Spec.Get()), 2));
        actions.AddAction(Element.ForGlobalVariable(Inner.WorkshopVariable, 0, Element.ValueInArray(Spec.Get(), Index.Get() + 1), 1));
        actions.AddAction(Spans.ModifyVariable(Operation.AppendToArray, Element.ValueInArray(Spec.Get(), Index.Get())));
        actions.AddAction(Element.End());
        actions.AddAction(Element.End());
    }

    /// <summary>Whether the chunk ends before the value at saveCodeIndex: there is none, or it doesn't fit.</summary>
    Element ChunkEnds() => Element.Or(
        Element.Compare(Index.Get(), Operator.Equal, Element.CountOf(Spans.Get())),
        Element.And(Place.Get() > 1, Place.Get() * Element.ValueInArray(Spans.Get(), Index.Get()) > SaveCodeLayout.ChunkLimit));

    // ---- The keypad ----

    /// <summary>The keypad's rules, for the save codes asked for: its texts, the rule that lets it work once Interact is
    /// let go, and the rule that takes each press.</summary>
    public void AddKeypad(IReadOnlyList<SaveCodeProvider> asked)
    {
        var localPlayer = Element.Part("Local Player");

        // No one asks at first: an array from the start, before any rule adds to it.
        Script.InitialGlobal.ActionSet.AddAction(Askers.SetVariable(Element.EmptyArray()));

        // The keys and the HUD text, made once for everyone: each player sees their own, in front of them.
        var texts = new TranslateRule(Script, "Save codes: keypad", RuleEvent.OngoingGlobal);
        var actions = texts.ActionSet;
        var key = Index.Get();
        var label = Element.TernaryConditional(key < 20,
            Element.Part("Char In String", Alphabet(), key),
            Element.TernaryConditional(Element.Compare(key, Operator.Equal, Element.Num(Back)), Element.CustomString("BACK"), Element.CustomString("DONE")));
        actions.AddAction(Element.ForGlobalVariable(Index.WorkshopVariable, 0, 25, 1));
        // Row 4 has only BACK and DONE.
        actions.AddAction(Element.SkipIf(Element.And(key >= 20, Element.Compare(key % 2, Operator.Equal, Element.Num(0))), Element.Num(1)));
        actions.AddAction(Element.Part("Create In-World Text",
            Askers.Get(),
            EvaluateOnce(label),
            KeyPosition(localPlayer,
                EvaluateOnce(Element.Num(2 * KeySpacing) - key % 5 * KeySpacing),
                EvaluateOnce(Element.RoundToInt(key / 5, Rounding.Down) * KeySpacing - Element.Num(2 * KeySpacing))),
            Element.Num(KeyScale),
            ElementRoot.Instance.GetEnumValueFromWorkshop("Clipping", "Do Not Clip"),
            ElementRoot.Instance.GetEnumValueFromWorkshop("InworldTextRev", "Visible To, Position, String, and Color"),
            Element.TernaryConditional(Element.Compare(AimedKey(localPlayer), Operator.Equal, EvaluateOnce(key)), Color("Yellow"), Color("White")),
            ElementRoot.Instance.GetEnumValueFromWorkshop("Spectators", "Default Visibility")));
        actions.AddAction(Element.End());
        actions.AddAction(Element.Hud(
            players: Askers.Get(),
            header: Element.CustomString("Save code: {0}", Typed.Get(localPlayer)),
            subheader: Element.CustomString("Aim at a key and press {0}", Element.Part("Input Binding String", Interact())),
            location: "Top",
            reevaluation: "Visible To And String"));
        Finish(texts);

        // Interact let go since the keypad opened: it works.
        var ready = new TranslateRule(Script, "Save codes: keypad ready", RuleEvent.OngoingPlayer);
        ready.Conditions.Add(new Condition(Asking.Get(), Operator.LessThan, Element.Num(0)));
        ready.Conditions.Add(new Condition(Element.Part("Is Button Held", Element.EventPlayer(), Interact()), Operator.Equal, Element.False()));
        ready.ActionSet.AddAction(Asking.SetVariable(Element.Abs(Asking.Get())));
        Finish(ready);

        // A press: the key aimed at.
        var press = new TranslateRule(Script, "Save codes: keypad press", RuleEvent.OngoingPlayer);
        press.Conditions.Add(new Condition(Asking.Get(), Operator.GreaterThan, Element.Num(0)));
        press.Conditions.Add(new Condition(Element.Part("Is Button Held", Element.EventPlayer(), Interact()), Operator.Equal, Element.True()));
        actions = press.ActionSet;
        var player = Element.EventPlayer();
        var typed = Typed.Get();
        actions.AddAction(Start.SetVariable(AimedKey(player)));
        // A character: added to what they typed.
        actions.AddAction(Element.If(Start.Get() < 20));
        actions.AddAction(Typed.SetVariable(Element.CustomString("{0}{1}", typed, Element.Part("Char In String", Alphabet(), Start.Get()))));
        // BACK: the last character goes.
        actions.AddAction(Element.ElseIf(Element.Compare(Start.Get(), Operator.Equal, Element.Num(Back))));
        actions.AddAction(Typed.SetVariable(Element.StringSlice(typed, Element.Num(0), Element.StringLength(typed) - 1)));
        // DONE: the code loads, or they are told it is wrong. With nothing typed, the keypad just closes.
        actions.AddAction(Element.ElseIf(Element.Compare(Start.Get(), Operator.Equal, Element.Num(Done))));
        actions.AddAction(Element.If(Element.StringLength(typed) > 0));
        actions.AddAction(Player.SetVariable(player));
        actions.AddAction(Text.SetVariable(typed));
        for (int i = 0; i < asked.Count; i++)
        {
            if (asked.Count > 1)
            {
                var isThis = Element.Compare(Asking.Get(), Operator.Equal, Element.Num(asked[i].Id));
                actions.AddAction(i == 0 ? Element.If(isThis) : Element.ElseIf(isThis));
            }
            actions.AddAction(Element.CallSubroutine(LoadSubroutine(asked[i])));
        }
        if (asked.Count > 1)
            actions.AddAction(Element.End());
        actions.AddAction(Element.Part("Small Message", player, Element.TernaryConditional(Sum.Get(),
            Element.CustomString("Save code loaded"),
            Element.CustomString("That code is wrong: check it and try again"))));
        actions.AddAction(Element.AbortIf(Element.Not(Sum.Get())));
        actions.AddAction(Element.End());
        // The keypad goes at once, but IsAsking stays true until Interact is let go: the press that closed it doesn't
        // reach the game's own Interact rules, which check IsAsking. A keypad asked for meanwhile stays.
        actions.AddAction(Askers.ModifyVariable(Operation.RemoveFromArrayByValue, player));
        actions.AddAction(Element.Part("Wait Until", Element.Not(Element.Part("Is Button Held", player, Interact())), Element.Num(99999)));
        actions.AddAction(Element.SkipIf(Element.Contains(Askers.Get(), player), Element.Num(1)));
        actions.AddAction(Asking.SetVariable(Element.Num(0)));
        actions.AddAction(Element.End());
        Finish(press);
    }

    /// <summary>A key's place: in front of the player's eyes, turned from the way they faced when the keypad opened.</summary>
    Element KeyPosition(Element player, Element turn, Element vertical) =>
        Element.EyePosition(player) + Element.Part("Direction From Angles", Facing.Get(player) + turn, vertical) * KeyDistance;

    /// <summary>The key a player aims at: row * 5 + column, the row and column nearest the way they look, kept on the
    /// keypad. Each 8 degrees to the left is a column back; each 8 degrees down is a row on.</summary>
    Element AimedKey(Element player)
    {
        Element Steps(Element degrees) => Element.Min(Element.Max(Element.RoundToInt(degrees / KeySpacing, Rounding.Nearest), Element.Num(-2)), Element.Num(2));
        var row = Steps(Element.Part("Vertical Facing Angle Of", player));
        var turned = Steps(Element.Part("Angle Difference", Facing.Get(player), Element.Part("Horizontal Facing Angle Of", player)));
        return (row + 2) * 5 + (Element.Num(2) - turned);
    }

    static Element EvaluateOnce(Element value) => Element.Part("Evaluate Once", value);
    static Element Interact() => Element.Part("Button", ElementRoot.Instance.GetEnumValueFromWorkshop("Button", "Interact"));
    static Element Color(string color) => Element.Part("Color", ElementRoot.Instance.GetEnumValueFromWorkshop("Color", color));

    // ---- Rules ----

    Subroutine NewSubroutine(string ruleName, string subroutineName, out TranslateRule rule)
    {
        var subroutine = Script.SubroutineCollection.NewSubroutine(subroutineName);
        rule = new TranslateRule(Script, subroutine, ruleName, true);
        return subroutine;
    }

    void Finish(TranslateRule rule) => Script.WorkshopRules.Add(Script.GetRule(rule.GetRule()));
}

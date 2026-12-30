using Offhand.Actions;
using Offhand.Model;

namespace Offhand.Server;

/// <summary>
/// The part of a screen a phone needs to draw it. What the controls do (typed text, commands, paths) stays on the PC.
/// </summary>
public static class ClientView
{
    public static object Of(DeckScreen s) => new
    {
        s.Id, s.Name, s.Icon, s.Color,
        HasFn = s.Pages.SelectMany(p => p.Buttons).Any(b => b?.Fn is not null) || s.DialPages.SelectMany(p => p.Dials).Any(d => d?.Fn is not null),
        Pages = s.Pages.Select(p => new { p.Id, p.Name, p.Slots, p.Columns, p.Folder, p.DialPageId, p.Dynamic, Buttons = p.Buttons.Select(Button) }),
        DialPages = s.DialPages.Select(p => new { p.Id, p.Name, p.View, p.Dynamic, Dials = p.Dials.Select(Dial) }),
    };

    static object? Button(DeckButton? b) => b is null ? null : new
    {
        b.Id, b.Label, b.Icon, b.Color, b.Style, b.Widget, b.Kind, b.Wide, b.Tall, b.View,
        // Sliders and steppers. "Range" is for a number of its own, and "OnRelease" waits for the finger to lift.
        Level = b.Kind is not null && HasLevel(b.Turn) ? true : (bool?)null,
        Step = b.Kind is not null ? StepOf(b.Turn) : null,
        OnRelease = b.Turn is { Type: "value", Mode: not "live" } ? true : (bool?)null,
        Range = b.Turn is { Type: "value" } value ? ValueRange.Of(value) : (ValueRange?)null,
        b.Turn?.Unit,
        Speed = b.Kind is not null ? b.Speed : null,
        Options = b.Options?.Select(o => new { o.Id, o.Label, o.Icon, o.Color }),
        Hold = b.Hold is not null ? true : (bool?)null,
        Momentary = ActionRunner.IsHold(b.Press) ? true : (bool?)null,
        Repeat = b.Repeat ? true : (bool?)null,
        Confirm = b.Confirm ? true : (bool?)null,
        Source = b.Source is not null ? true : (bool?)null,
        First = b.Kind == "type" && b.Press is not null ? true : (bool?)null,
        Idle = b.Kind is null && b.Press is null && b.Hold is null && b.Widget is null && b.Fn is null ? true : (bool?)null,
        Folder = b.Press is { Type: "nav", Op: "page" } ? true : (bool?)null,
        Fn = b.Fn is null ? null : new { b.Fn.Label, b.Fn.Icon, Momentary = ActionRunner.IsHold(b.Fn.Press) },
    };

    static object? Dial(DeckDial? d) => d is null ? null : new
    {
        d.Id, d.Label, d.Icon, d.Color,
        Level = IsLevel(d.Turn) ? true : (bool?)null,
        Step = StepOf(d.Turn) * d.Speed,
        Press = d.Press is not null,
        Fn = d.Fn is null ? null : new { d.Fn.Label, d.Fn.Icon, Level = IsLevel(d.Fn.Turn) },
    };

    static bool IsLevel(ActionDef? turn) => turn?.Type is "volume" or "brightness";
    static bool HasLevel(ActionDef? turn) => IsLevel(turn) || turn?.Type == "value";

    /// <summary>One step as a part of the whole range.</summary>
    static double? StepOf(ActionDef? turn) => turn?.Type switch
    {
        "volume" => (turn.Step ?? 2) / 100,
        "brightness" => (turn.Step ?? 5) / 100,
        "value" when ValueRange.Of(turn) is var r => r.Step / (r.Max - r.Min),
        _ => null,
    };
}

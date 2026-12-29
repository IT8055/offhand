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
        b.Id, b.Label, b.Icon, b.Color, b.Style, b.Widget,
        Hold = b.Hold is not null ? true : (bool?)null,
        Momentary = ActionRunner.IsHold(b.Press) ? true : (bool?)null,
        Repeat = b.Repeat ? true : (bool?)null,
        Idle = b.Press is null && b.Hold is null && b.Widget is null && b.Fn is null ? true : (bool?)null,
        Folder = b.Press is { Type: "nav", Op: "page" } ? true : (bool?)null,
        Fn = b.Fn is null ? null : new { b.Fn.Label, b.Fn.Icon, Momentary = ActionRunner.IsHold(b.Fn.Press) },
    };

    static object? Dial(DeckDial? d) => d is null ? null : new
    {
        d.Id, d.Label, d.Icon, d.Color,
        Level = IsLevel(d.Turn) ? true : (bool?)null,
        Step = IsLevel(d.Turn) ? (d.Turn!.Step ?? (d.Turn.Type == "brightness" ? 5 : 2)) * d.Speed / 100 : (double?)null,
        Press = d.Press is not null,
        Fn = d.Fn is null ? null : new { d.Fn.Label, d.Fn.Icon, Level = IsLevel(d.Fn.Turn) },
    };

    static bool IsLevel(ActionDef? turn) => turn?.Type is "volume" or "brightness";
}

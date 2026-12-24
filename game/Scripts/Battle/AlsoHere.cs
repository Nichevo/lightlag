using Godot;

namespace Lightlag.Game;

/// <summary>
/// "Also here: Weald supply 2 (1 ship) ▸" at the foot of a battle view column: fleets close by that are not in the fight,
/// on one line. Click it to list them (remembered), and click a fleet to pick it.
/// </summary>
public partial class AlsoHere : VBoxContainer
{
    public sealed record Entry(int FleetId, string Name, string? Badge, string Detail);

    private readonly string _openKey;
    private readonly bool _ours;
    private readonly Action<int> _picked;
    private readonly Button _head = new() { Flat = true, Alignment = HorizontalAlignment.Left, FocusMode = FocusModeEnum.None, ClipText = true };
    private readonly VBoxContainer _rows = new();
    private string _key = "";

    public AlsoHere() : this("", true, _ => { }, "") { }
    public AlsoHere(string openKey, bool ours, Action<int> picked, string tip)
    {
        (_openKey, _ours, _picked) = (openKey, ours, picked);
        AddThemeConstantOverride("separation", 2);
        _head.AddThemeFontSizeOverride("font_size", 12);
        _head.AddThemeColorOverride("font_color", Ui.Dim);
        _head.TooltipText = tip;
        _head.Pressed += () => PlayerInfo.SetOpen(_openKey, !Open);
        AddChild(_head);
        _rows.AddThemeConstantOverride("separation", 2);
        AddChild(_rows);
    }

    private bool Open => PlayerInfo.OpenSections.Contains(_openKey);

    /// <summary>A small framed word saying what a fleet is there for (SUPPLY, TROOPS).</summary>
    public static Label BadgeLabel(string text = "")
    {
        var l = Ui.Label(text, 10, Ui.Dim);
        l.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        l.AddThemeStyleboxOverride("normal", new StyleBoxFlat
        {
            BgColor = new Color(Ui.Dim, 0.12f), BorderColor = new Color(Ui.Dim, 0.6f), BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 3, CornerRadiusTopRight = 3, CornerRadiusBottomLeft = 3, CornerRadiusBottomRight = 3, ContentMarginLeft = 4, ContentMarginRight = 4,
        });
        return l;
    }

    public void Refresh(List<Entry> fleets)
    {
        Visible = fleets.Count > 0;
        if (fleets.Count == 0) return;
        _head.Text = Open ? $"▾ Also here ({fleets.Count}), not in the fight"
            : $"▸ Also here: {string.Join(", ", fleets.Select(f => $"{f.Name} ({f.Detail})"))}";
        _rows.Visible = Open;
        var key = string.Join("|", fleets.Select(f => f.ToString()));
        if (!Open || key == _key || Ui.MouseHeld) return;
        _key = key;
        Ui.ClearChildren(_rows);
        foreach (var f in fleets)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 4);
            row.AddChild(new FleetTag(f.FleetId, _ours));
            if (f.Badge is string badge) row.AddChild(BadgeLabel(badge));
            var id = f.FleetId;
            var pick = CardBuilder.Small($"{f.Name} · {f.Detail}", _head.TooltipText, () => _picked(id));
            pick.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            pick.Alignment = HorizontalAlignment.Left;
            pick.ClipText = true;
            row.AddChild(pick);
            _rows.AddChild(row);
        }
    }
}

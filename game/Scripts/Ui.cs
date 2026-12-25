using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>Shared colours and small helpers. Cyan is the player, amber the rival.</summary>
public static class Ui
{
    /// <summary>The tooltip for a rival difficulty button (title screen and New game screen).</summary>
    public static string DifficultyTip(Difficulty d) => d switch
    {
        Difficulty.Easy => "Rivals that build and fight less sharply: for learning the game",
        Difficulty.Hard => "Rivals that think twice as often, time attacks with solar flares and contested prizes, strike where they last saw you thin "
                           + "and build against the ships they have seen. No bonus resources and no extra sight",
        _ => "Rivals that play by your rules at full strength",
    };

    /// <summary>
    /// Removes a node's children from the tree at once and frees them at the end of the frame. QueueFree alone
    /// leaves them in place until then, so a panel rebuilt in the same frame is measured with both the old and
    /// the new children and jumps in size for one frame (the Needs you tray flicker).
    /// </summary>
    public static void ClearChildren(Node node)
    {
        foreach (var c in node.GetChildren())
        {
            node.RemoveChild(c);
            c.QueueFree();
        }
    }

    /// <summary>
    /// Gives a wrapping row its height as soon as it is filled. Godot's flow container only learns it when it is first laid
    /// out, a frame late, so a panel built again (the Needs you tray does it often) was drawn too short for one frame and
    /// then jumped. Call it once the row is in the tree, where its buttons know their fonts.
    /// </summary>
    public static void FitFlow(HFlowContainer row, float width)
    {
        float h = row.GetThemeConstant("h_separation"), v = row.GetThemeConstant("v_separation");
        float x = 0, tall = 0, height = 0;
        foreach (var c in row.GetChildren().OfType<Control>().Where(c => c.Visible))
        {
            var size = c.GetCombinedMinimumSize();
            if (x > 0 && x + size.X > width)
            {
                height += tall + v;
                x = tall = 0;
            }
            x += size.X + h;
            tall = Mathf.Max(tall, size.Y);
        }
        row.CustomMinimumSize = new Vector2(row.CustomMinimumSize.X, height + tall);
    }

    /// <summary>
    /// Menu id for a "none" choice (no escort, Auto, end the run). Not -1: PopupMenu.AddItem treats -1 as "use the
    /// item's index", so a -1 item came back as id 0 and was read as the first fleet, plan or fuel.
    /// </summary>
    public const int MenuNone = 999_999_999;

    /// <summary>
    /// True while a mouse button is held down. Screens that rebuild their buttons when the game moves on put
    /// the rebuild off until the button is let go: a button only fires on release, so a rebuild between press
    /// and release (easy at high speed) swallowed the click.
    /// </summary>
    public static bool MouseHeld => Input.IsMouseButtonPressed(MouseButton.Left) || Input.IsMouseButtonPressed(MouseButton.Right);

    public static readonly Color Player = new("3fd0ff");
    public static readonly Color Rival = new("ffb347");

    /// <summary>The second rival in a three-race game.</summary>
    public static readonly Color Third = new("d48cff");

    /// <summary>Each side's colour on the map and in lists: you blue, the rival amber, a second rival violet.</summary>
    public static Color SideColor(Side side) => side switch { Side.Player => Player, Side.Third => Third, _ => Rival };

    public static Color SideColor(Side? side) => side is Side s ? SideColor(s) : Text;
    public static readonly Color Text = new("d8e2f0");
    public static readonly Color Dim = new("7d8aa0");
    public static readonly Color Orbit = new(0.45f, 0.55f, 0.7f, 0.25f);
    public static readonly Color PanelBg = new(0.04f, 0.06f, 0.1f, 0.94f);

    /// <summary>Behind a full screen: solid, or the map's labels and the news line show through its text.</summary>
    public static readonly Color ScreenBg = new(0.02f, 0.03f, 0.045f);
    public static readonly Color Danger = new("ff6b6b");
    /// <summary>Warnings and things on their way (yellow, kept clear of the rival's orange).</summary>
    public static readonly Color Warn = new("ffdb4d");

    public static Label Label(string text, int size = 16, Color? color = null)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color ?? Text);
        return l;
    }

    public static Button Button(string text, Action onPressed, int size = 20)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(320, 48) };
        b.AddThemeFontSizeOverride("font_size", size);
        b.Pressed += () => Main.Instance.RunGuarded($"button '{text}'", onPressed);
        return b;
    }

    public static PanelContainer Panel(Control content, int padding = 24)
    {
        var p = new PanelContainer();
        StylePanel(p, padding);
        p.AddChild(content);
        return p;
    }

    /// <param name="solid">For the big windows over the middle of the map, whose text the map would show through.</param>
    public static void StylePanel(PanelContainer p, int padding, bool solid = false)
    {
        var box = new StyleBoxFlat { BgColor = PanelBg, BorderColor = new Color(Player, 0.4f) };
        box.SetBorderWidthAll(1);
        box.SetCornerRadiusAll(6);
        box.SetContentMarginAll(padding);
        if (Graphics.Fancy)
        {
            // Medium and High: a faint glass edge (a lighter rim and a soft shadow) and a short fade when it opens.
            box.BgColor = new Color(PanelBg, 0.9f);
            box.BorderColor = new Color(Player.Lightened(0.35f), 0.45f);
            box.ShadowColor = new Color(0, 0, 0, 0.35f);
            box.ShadowSize = 8;
            FadeIn(p);
        }
        if (solid) box.BgColor = new Color(PanelBg, 1);
        p.AddThemeStyleboxOverride("panel", box);
    }

    /// <summary>Fade a control in over a moment each time it is shown.</summary>
    public static void FadeIn(CanvasItem c)
    {
        c.VisibilityChanged += () =>
        {
            if (!c.Visible || !c.IsInsideTree()) return;
            c.Modulate = new Color(c.Modulate, 0);
            c.CreateTween().TweenProperty(c, "modulate:a", 1f, 0.14);
        };
    }

    /// <summary>A compact button for HUD bars and panels. Keyboard focus is off so keys keep driving the map.</summary>
    public static Button SmallButton(string text, Action pressed, string tip)
    {
        var b = new Button { Text = text, TooltipText = tip, CustomMinimumSize = new Vector2(44, 32), FocusMode = Control.FocusModeEnum.None };
        b.AddThemeFontSizeOverride("font_size", 15);
        b.Pressed += () => Main.Instance.RunGuarded($"button '{text}'", pressed);
        return b;
    }

    /// <summary>A full-screen layer that centres one child.</summary>
    public static CenterContainer Centered(Control child)
    {
        var c = new CenterContainer();
        c.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        c.AddChild(child);
        return c;
    }
}

/// <summary>
/// The short messages that come and go: under the top bar, the battle line and the event banner, never over them, newest
/// at the bottom. A message that comes again only stays longer, and with more than a few up the oldest goes.
/// </summary>
public partial class ToastStack : VBoxContainer
{
    /// <summary>How many are up at most (fewer in the battle view, which they would cover).</summary>
    public static int Most { get; set; } = 4;
    private const float Wide = 500;

    public ToastStack()
    {
        ProcessMode = ProcessModeEnum.Always;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("separation", 6);
    }

    public void Say(string text, string? folder = null, Action? onClick = null)
    {
        var up = GetChildren().OfType<Toast>().Where(t => !t.IsQueuedForDeletion()).ToList();
        foreach (var again in up.Where(t => t.Text == text)) { up = up.Where(t => t != again).ToList(); again.QueueFree(); }
        foreach (var old in up.Take(Math.Max(0, up.Count - Most + 1))) old.QueueFree();
        AddChild(new Toast(text, folder, onClick));
    }

    /// <summary>Takes one message down (what it says has been done).</summary>
    public void Drop(string text)
    {
        foreach (var t in GetChildren().OfType<Toast>().Where(t => t.Text == text)) t.QueueFree();
    }

    /// <summary>Takes every message down (a new game starts: the last game's news is no use).</summary>
    public void Clear()
    {
        foreach (var t in GetChildren().OfType<Toast>()) t.QueueFree();
    }

    /// <summary>Kept under whatever is at the top of the screen now (worked out from the window, so it never slides off the edge).</summary>
    public override void _Process(double delta)
    {
        if (GetChildCount() == 0) return;
        var view = GetViewportRect().Size;
        var width = Mathf.Min(Wide, view.X - 32);
        Size = new Vector2(width, 0);
        Position = new Vector2((view.X - width) / 2, Main.Instance.Sim != null ? Hud.CentreBottom + 6 : 24);
    }
}

/// <summary>One message of the stack: it fades by itself, and a click opens its folder or goes to what it is about.</summary>
public partial class Toast : PanelContainer
{
    private readonly string? _folder;
    private readonly Action? _onClick;

    public string Text { get; }

    public Toast() : this("") { }

    public Toast(string text, string? folder = null, Action? onClick = null)
    {
        Text = text;
        _folder = folder;
        _onClick = onClick;
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Ready()
    {
        var label = Ui.Label(_folder != null ? $"{Text}  (click to open)" : _onClick != null ? $"{Text}  (click to go there)" : Text, 16);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Ui.StylePanel(this, 10);
        AddChild(label);
        GuiInput += e =>
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            if (_folder != null) OS.ShellOpen(_folder);
            if (_onClick != null) Main.Instance.RunGuarded("toast click", _onClick);
            QueueFree(); // a click also just puts it away
        };
        var tween = CreateTween();
        tween.TweenInterval(_onClick != null ? 8.0 : 4.0);
        tween.TweenProperty(this, "modulate:a", 0.0, 1.0);
        tween.TweenCallback(Callable.From(QueueFree));
    }
}

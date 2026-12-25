using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// Parts of the old Empire screen that live on elsewhere: the pull-back defaults (the Fights pane of the fleets
/// screen's Operations tab), the watch for new events and the automation shape the Automation menu uses.
/// </summary>
public sealed class EmpireTabs
{
    private readonly float Width;
    private readonly GameScreen _screen;
    private readonly VBoxContainer _box;

    public EmpireTabs(GameScreen screen, VBoxContainer box, float width = 520)
    {
        Width = width;
        _screen = screen;
        _box = box;
    }

    // ---- Events ---------------------------------------------------------------------------------

    /// <summary>
    /// New events for the player: a toast for each (click: the Needs you tray). Returns true to pause:
    /// an event waiting for a call with the Events area on Manual ("ask me and stop").
    /// </summary>
    public static bool WatchEvents(World w, HashSet<int> seen, Action<string, bool> toast)
    {
        var pause = false;
        foreach (var e in w.Events.Where(e => e.Side == Side.Player && !e.Done))
        {
            if (!seen.Add(e.Id)) continue;
            var stop = e.Call.Open && Stewards.LevelFor(w, Side.Player, AutoArea.Events) == AutoLevel.Manual;
            var text = e.Call.Open ? $"{Events.KindName(e.Kind)}: {e.Title}. Your call (Needs you); Auto picks {e.Call.Options[e.Call.AutoPick]} in {Format.Hours(e.Call.DueHour - w.Hour)}"
                : $"{Events.KindName(e.Kind)}: {e.Title}. Auto picked {e.Call.Options[e.Call.Picked ?? e.Call.AutoPick]}";
            toast(text, stop);
            pause |= stop;
        }
        return pause;
    }

    // ---- Automation -----------------------------------------------------------------------------

    public static string AutomationShape(World w)
    {
        var state = Economy.Of(w, Side.Player);
        return string.Join(",", Stewards.Areas.Select(a => Stewards.LevelFor(w, Side.Player, a)))
               + "|" + string.Join(",", state.AutoOverrides.Select(o => $"{o.Area}{o.BodyId}{o.FleetId}{o.Level}"))
               + "|" + string.Join(",", state.PullDefaults.Select(p => p.Key + p.Value));
    }

    private static readonly string[] Situations = { "home", "colony", "general", "raid", "outnumbered", "support" };

    /// <summary>The rule Auto gives fleets in each situation (in the Fights pane).</summary>
    public void PullDefaults(World w)
    {
        var state = Economy.Of(w, Side.Player);
        Heading("Pull-back defaults");
        Text("The rule Auto gives fleets in each situation. Change it here, or keep changing fleets by hand and it will offer to learn.", 12);
        foreach (var situation in Situations)
        {
            var row = Row();
            var label = Ui.Label(Format.Title(BattleRules.SituationName(situation)), 13);
            label.CustomMinimumSize = new Vector2(170, 0);
            row.AddChild(label);
            var pick = new OptionButton { FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(200, 26) };
            pick.AddThemeFontSizeOverride("font_size", 12);
            var presets = Enum.GetValues<PullPreset>().Where(p => p != PullPreset.Custom).ToList();
            var learned = state.PullDefaults.ContainsKey(situation);
            pick.AddItem($"Built in ({PresetName(BattleRules.BuiltIn(situation))})");
            foreach (var p in presets) pick.AddItem(PresetName(p));
            pick.Selected = learned ? 1 + presets.IndexOf(state.PullDefaults[situation]) : 0;
            var s = situation;
            pick.ItemSelected += index => _screen.IssueNow(new SetPullDefaultCommand(Side.Player, s, index == 0 ? null : presets[(int)index - 1]), "setting a pull-back default");
            row.AddChild(pick);
        }
    }

    public static string PresetName(PullPreset p) => p switch
    {
        PullPreset.Cautious => "Cautious",
        PullPreset.Standard => "Standard",
        PullPreset.FightOn => "Fight on",
        PullPreset.ToTheLast => "To the last",
        _ => p.ToString(),
    };

    // ---- Helpers --------------------------------------------------------------------------------

    private void Heading(string text) => _box.AddChild(Ui.Label(text, 15, Ui.Player));

    private void Text(string text, int size = 13, Color? color = null)
    {
        var l = Ui.Label(text, size, color ?? Ui.Dim);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(Width, 0);
        _box.AddChild(l);
    }

    private HBoxContainer Row()
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        _box.AddChild(row);
        return row;
    }
}

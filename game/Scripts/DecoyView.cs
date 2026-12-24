using System.Collections.Generic;
using System.Linq;
using Lightlag.Sim.Core;

namespace Lightlag.Game;

/// <summary>
/// What the player's screens show of a fleet: its real ships, or for a rival signature drone not yet seen through,
/// stand-in ships of the fleet it passes for (made once per fleet and mimic, so drawing stays steady).
/// </summary>
public static class DecoyView
{
    private static readonly Dictionary<int, (string Key, List<Ship> Ships)> _phantoms = new();

    public static List<Ship> Ships(World w, Fleet f)
    {
        if (!Decoys.Masked(w, f, Side.Player)) return w.ShipsOf(f).ToList();
        var (cls, n) = Decoys.Mimic(w, f);
        var key = $"{cls}:{n}";
        if (!_phantoms.TryGetValue(f.Id, out var held) || held.Key != key)
            _phantoms[f.Id] = held = (key, Decoys.Phantoms(w, f));
        // Keep the stand-ins with the drone as it flies.
        var at = w.ShipsOf(f).FirstOrDefault()?.Position ?? f.Position;
        for (var i = 0; i < held.Ships.Count; i++)
            held.Ships[i].Position = at + new Vec2(DetMath.Cos(i * 2.1), DetMath.Sin(i * 2.1)) * (i == 0 ? 0 : Fleets.FormationSpacing);
        return held.Ships;
    }
}

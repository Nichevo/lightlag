namespace Lightlag.Sim.Core;

/// <summary>
/// Watching the computers play (spectator mode): every side, the player's too, is run by a computer mind
/// (GameOptions.Watch). The person can take their side back at any moment (TakeOverCommand), and from then on it
/// plays like a normal game: the automation (Stewards, fleet autonomy) picks up where the mind left off.
/// </summary>
public static class Spectate
{
    /// <summary>The person is watching: their side is run by the computer.</summary>
    public static bool Watching(World w) => w.Minds.Exists(m => m.Side == Side.Player);
}

/// <summary>Hand a computer-run side over to the person: its mind stops, its fleets keep their current orders.</summary>
public sealed record TakeOverCommand(Side Side) : GameCommand
{
    public override (Side Side, Vec2 At)? Destination(World world) => null;

    public override void Apply(World world, Simulation sim)
    {
        var mind = Mind.Of(world, Side);
        if (mind == null || world.Winner != null)
        {
            sim.Log.Warn("game", "Can't take over this side", new { side = Side.ToString(), Source });
            return;
        }
        world.Minds.Remove(mind);
        sim.Log.Info("game", "Side taken over from the computer", new { side = Side.ToString(), day = world.Day, personality = mind.Personality.ToString(), Source });
    }
}

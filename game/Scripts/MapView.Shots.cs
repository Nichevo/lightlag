using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// Shots on Medium and High. A railgun slug is drawn as a burst of tracers leaving a flash at the muzzle and
/// racing to the target, a hit as a flash with sparks thrown back at the shooter, a missile as a dart with its
/// flame and a trail of smoke behind, and a strike as a fireball with a shock ring and smoke. Shots stay with the
/// ships that fired them and took them, so they line up while both are moving. The game clock times it all: pausing
/// freezes a fight in mid shot, and a faster clock draws each shot for longer in game time so it can still be seen.
/// </summary>
public partial class MapView
{
    /// <summary>One effect being drawn, and the ships at each end of it (as they were when it was first seen).</summary>
    private sealed class Shot
    {
        public required CombatEffect E;
        public required int Key;
        /// <summary>One beat of this shot in game hours: a slug is fired, flies and lands within it.</summary>
        public required double Beat;
        public int? FromId, ToId;
        /// <summary>From each ship to its end of the shot (a miss lands off the target).</summary>
        public Vec2 FromOff, ToOff;
        public Vec2 FromDrift, ToDrift;
    }

    private readonly List<Shot> _shots = new();
    /// <summary>Effects already taken up. Two guns of one ship can hit the same target in the same instant, so they are told apart by which, not by what they hold.</summary>
    private readonly HashSet<CombatEffect> _seenEffects = new(ReferenceEqualityComparer.Instance);
    private int _shotCount;

    /// <summary>A missile's trail: where it was, moving on with its target so that the trail shows its path as the ships in the fight see it.</summary>
    private sealed class Trail
    {
        public readonly List<(Vec2 At, double Hour)> Puffs = new();
        public Vec2 Drift;
        public Side Side;
        public double? Launched;
        public bool Flying;
    }

    private readonly Dictionary<int, Trail> _trails = new();

    /// <summary>One beat in game hours: a game minute, or half a second on screen at a faster clock.</summary>
    private double Beat => Math.Clamp(ClockRate * 0.5, 1.0 / 60, 0.15);

    /// <summary>How long smoke hangs behind a missile: three game minutes, or a second and a half on screen at a faster clock.</summary>
    private double SmokeLife => Math.Clamp(ClockRate * 1.5, 3.0 / 60, 0.4);

    private void ForgetShots()
    {
        _shots.Clear();
        _seenEffects.Clear();
        _trails.Clear();
    }

    /// <summary>How many beats each kind of effect lasts.</summary>
    private static float Beats(EffectKind k) => k switch
    {
        EffectKind.RailHit => 1.5f,
        EffectKind.MissileHit => 2.6f,
        EffectKind.MineBlast => 2f,
        _ => 1f,
    };

    // ---- Taking up new shots -----------------------------------------------------------------------

    private void TakeUpShots()
    {
        foreach (var e in Sim.Effects)
        {
            if (DrawHour < e.Hour - 1e-9 || DrawHour - e.Hour > Beat || !_seenEffects.Add(e)) continue;
            var shot = new Shot { E = e, Key = ++_shotCount, Beat = Beat };
            // Point defence and decoys end at a missile, not a ship.
            var from = ShipAt(e.From, e.Hour);
            var to = e.Kind is EffectKind.PointDefenceKill or EffectKind.Decoy ? null : ShipAt(e.To, e.Hour, except: from);
            if (from != null) (shot.FromId, shot.FromOff, shot.FromDrift) = (from.Id, e.Kind == EffectKind.MissileHit ? e.From - from.Position : Vec2.Zero, DriftOf(from));
            if (to != null) (shot.ToId, shot.ToOff, shot.ToDrift) = (to.Id, e.Kind == EffectKind.RailMiss ? e.To - to.Position : Vec2.Zero, DriftOf(to));
            _shots.Add(shot);
            if (e.Kind is EffectKind.RailHit or EffectKind.MissileHit) ThrowDebris(shot);
        }
        _shots.RemoveAll(s => DrawHour < s.E.Hour - 1e-9 || DrawHour - s.E.Hour > s.Beat * Beats(s.E.Kind));
        if (_shots.Count > 500) _shots.RemoveRange(0, _shots.Count - 500);
        if (_seenEffects.Count > 0) _seenEffects.RemoveWhere(e => DrawHour - e.Hour > 0.3 && !Sim.Effects.Contains(e));
        _debris.RemoveAll(d => DrawHour - d.Hour > DebrisLife);
        if (_debris.Count > 1500) _debris.RemoveRange(0, _debris.Count - 1500);
    }

    /// <summary>The ship that was at a point the simulation gave at that hour (it may have moved on a step or two since), or none.</summary>
    private Ship? ShipAt(Vec2 at, double hour, Ship? except = null)
    {
        Ship? best = null;
        var bestD = Fleets.FormationSpacing * 0.45;
        var since = Sim.World.Hour - hour;
        foreach (var s in Sim.World.Ships)
        {
            var d = Vec2.Distance(s.Position - DriftOf(s) * since, at);
            if (s != except && d < bestD) { bestD = d; best = s; }
        }
        return best;
    }

    private Vec2 DriftOf(Ship s) => Sim.World.FleetOf(s)?.Velocity ?? Vec2.Zero;

    private void ThrowDebris(Shot shot)
    {
        var strike = shot.E.Kind == EffectKind.MissileHit;
        var ship = shot.ToId is int id ? Sim.World.FindShip(id) : null;
        var reach = ship != null ? Mathf.Clamp(HullOnScreen(ship) / 45f, 0.8f, 2.6f) : 1f;
        var pieces = strike ? 14 : 7;
        for (var i = 0; i < pieces; i++)
        {
            var a = (float)(H(shot.Key, i) * Math.Tau);
            var speed = (8f + 26f * (float)H(shot.Key, i + 50)) * reach;
            var grey = 0.45f + 0.4f * (float)H(shot.Key, i + 90);
            var hot = H(shot.Key, i + 70) < 0.35;
            _debris.Add(new Debris(shot.E.To, shot.ToDrift, new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * speed,
                shot.E.Hour + (strike ? 0 : shot.Beat * SlugLands), (float)(H(shot.Key, i + 20) - 0.5) * 8f, (1.2f + 2.2f * (float)H(shot.Key, i + 30)) * Mathf.Sqrt(reach),
                hot ? new Color(1f, 0.6f, 0.25f) : new Color(grey, grey, grey * 1.05f)));
        }
    }

    // ---- Where on the screen -----------------------------------------------------------------------

    private float HullOnScreen(Ship s) => Shapes && GameData.ShipClasses.TryGetValue(s.ClassId, out var cls) ? HullPx(cls) : 14f;

    /// <summary>A spot on a ship as drawn, given as shares of the hull's length (forward) and half its breadth (to the side).</summary>
    private Vector2 OnHull(Ship s, float along, float across)
    {
        var fleet = Sim.World.FleetOf(s);
        var apart = ShipsApart && _drawn.TryGetValue(s.Id, out _);
        var at = apart || fleet == null ? Camera.ToScreen(_drawn.TryGetValue(s.Id, out var p) ? p : s.Position)
            : FleetSpot(fleet, _drawn.TryGetValue(fleet.Id, out var fp) ? fp : fleet.Position);
        var hull = apart ? HullOnScreen(s) : 10f;
        var heading = fleet == null ? 0 : (float)(_shownFacing.TryGetValue(fleet.Id, out var shown) ? shown : fleet.Facing);
        return at + new Vector2(along * hull, across * hull * 0.14f).Rotated(heading);
    }

    private Vector2 ShotStart(Shot s)
    {
        if (s.FromId is int id && Sim.World.FindShip(id) is Ship ship)
        {
            var side = s.Key % 2 == 0 ? 1f : -1f;
            return s.E.Kind switch
            {
                EffectKind.PointDefenceKill => OnHull(ship, 0.14f, side),
                EffectKind.Decoy or EffectKind.MissileHit => OnHull(ship, 0, 0),
                _ => OnHull(ship, 0.3f, 0.6f * side), // the guns
            };
        }
        return Camera.ToScreen(s.E.From + s.FromDrift * (DrawHour - s.E.Hour));
    }

    private Vector2 ShotEnd(Shot s)
    {
        if (s.ToId is int id && Sim.World.FindShip(id) is Ship ship)
        {
            // Somewhere along the hull for a hit; a miss passes by as far off as the simulation put it, and always clear of the hull.
            if (s.E.Kind != EffectKind.RailMiss)
                return OnHull(ship, (float)(H(s.Key, 400) - 0.5) * 0.6f, (float)(H(s.Key, 401) - 0.5));
            var off = new Vector2((float)s.ToOff.X, (float)s.ToOff.Y) * (float)Camera.Scale;
            var clear = HullOnScreen(ship) * 0.35f + 4f;
            if (off.Length() < clear) off = (off.LengthSquared() > 0.01f ? off.Normalized() : Vector2.FromAngle((float)(H(s.Key, 402) * Math.Tau))) * clear;
            return OnHull(ship, 0, 0) + off;
        }
        return Camera.ToScreen(s.E.To + s.ToDrift * (DrawHour - s.E.Hour));
    }

    /// <summary>Would you see this shot: one of the ships in it is on your map (or it is a shot with no ship left to ask about).</summary>
    private bool ShotSeen(Shot s)
    {
        if (RevealAll) return true;
        bool Seen(int? id) => id is int i && Sim.World.FindShip(i) is Ship ship && Sim.World.FleetOf(ship) is Fleet f && Shown(f);
        return Seen(s.FromId) || Seen(s.ToId) || (s.ToId is int gone && Sim.World.FindShip(gone) == null) || s.ToId == null;
    }

    // ---- Brushes -----------------------------------------------------------------------------------

    /// <summary>A soft round glow.</summary>
    private void Glow(Vector2 at, float r, Color c)
    {
        if (c.A > 0.005f && r > 0.3f) DrawTextureRect(Graphics.SoftDot, new Rect2(at - Vector2.One * r, Vector2.One * r * 2), false, c);
    }

    /// <summary>A soft streak ending at a point: a glow in one colour with a hot core.</summary>
    private void Streak(Vector2 head, Vector2 dir, float length, float width, Color glow, Color core)
    {
        DrawSetTransform(head, dir.Angle(), Vector2.One);
        DrawTextureRect(Graphics.SoftDot, new Rect2(-length, -width / 2, length + width * 0.4f, width), false, glow);
        // The core sits towards the front, so it tapers off behind.
        DrawTextureRect(Graphics.SoftDot, new Rect2(-length * 0.6f, -width * 0.2f, length * 0.6f + 1, width * 0.4f), false, core);
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }

    /// <summary>Sparks flying out from a point within an arc, slowing as they go.</summary>
    private void Sparks(Vector2 at, float mid, float spread, int count, float reach, float v, int key)
    {
        if (v is <= 0 or >= 1) return;
        for (var i = 0; i < count; i++)
        {
            var a = mid + (float)(H(key, i + 500) - 0.5) * 2 * spread;
            var far = reach * (0.45f + 0.55f * (float)H(key, i + 540));
            var dir = Vector2.FromAngle(a);
            var d = far * (1 - Mathf.Exp(-3.2f * v));
            var length = Mathf.Max(1.5f, far * 0.3f * (1 - v));
            DrawLine(at + dir * Mathf.Max(0, d - length), at + dir * d, Graphics.Hot(new Color(1f, 0.82f - 0.3f * v, 0.5f - 0.3f * v, (1 - v) * 0.95f), 1.8f), 1.3f, true);
        }
    }

    /// <summary>A fireball: a white flash, flame swelling and cooling, a shock ring, sparks and smoke left behind. v runs 0..1.</summary>
    private void Fireball(Vector2 at, float size, float v, int key)
    {
        if (v is < 0 or >= 1) return;
        // Smoke first, underneath: it comes out of the flame and drifts apart.
        var smoke = Mathf.Clamp((v - 0.12f) / 0.3f, 0, 1) * (1 - v);
        for (var i = 0; i < 6 && smoke > 0; i++)
        {
            var p = at + Vector2.FromAngle((float)(H(key, i + 600) * Math.Tau)) * size * (0.25f + 0.9f * v) * (0.5f + 0.5f * (float)H(key, i + 620));
            Glow(p, size * (0.35f + 0.75f * v), new Color(0.42f, 0.38f, 0.36f, 0.5f * smoke));
        }
        var cool = Mathf.Pow(1 - v, 2f);
        Glow(at, size * (0.55f + 1.0f * Mathf.Sqrt(v)), Graphics.Hot(new Color(1f, 0.42f, 0.12f, 0.85f * cool), 1.8f));
        for (var i = 0; i < 4; i++)
        {
            var p = at + Vector2.FromAngle((float)(H(key, i + 640) * Math.Tau)) * size * 0.42f * Mathf.Sqrt(v);
            Glow(p, size * (0.3f + 0.35f * Mathf.Sqrt(v)), Graphics.Hot(new Color(1f, 0.7f, 0.3f, 0.8f * cool), 2f));
        }
        var flash = Mathf.Clamp(1 - v / 0.3f, 0, 1);
        Glow(at, size * (0.45f + 0.5f * flash), Graphics.Hot(new Color(1f, 0.96f, 0.86f, flash), 3f));
        if (flash > 0) // the flash's cross of light
        {
            var c = Graphics.Hot(new Color(1f, 0.93f, 0.8f, 0.7f * flash), 2f);
            Streak(at + Vector2.Right * size * 1.7f * flash, Vector2.Right, size * 3.4f * flash, 5f, c, c);
        }
        DrawArc(at, size * (0.4f + 1.7f * Mathf.Sqrt(v)), 0, Mathf.Tau, 40, new Color(1f, 0.85f, 0.65f, 0.55f * cool), 1.6f, true);
        Sparks(at, 0, Mathf.Pi, 14, size * 2.1f, v, key);
    }

    // ---- Drawing the shots ---------------------------------------------------------------------------

    private const int Rounds = 4;            // tracers in a slug's burst
    private const float RoundGap = 0.06f;    // beats between them
    private const float RoundFlight = 0.3f;  // beats from gun to target
    private const float SlugLands = RoundFlight + RoundGap; // when a hit starts to show

    private void DrawShots()
    {
        TakeUpShots();
        DrawWreckBlasts();
        foreach (var s in _shots)
        {
            if (!ShotSeen(s)) continue;
            var from = ShotStart(s);
            var to = ShotEnd(s);
            if (!Camera.OnScreen(to, 200) && !Camera.OnScreen(from, 200)) continue;
            var u = (float)((DrawHour - s.E.Hour) / s.Beat);
            var side = Ui.SideColor(s.E.Side);
            var target = s.ToId is int id ? Sim.World.FindShip(id) : null;
            switch (s.E.Kind)
            {
                case EffectKind.RailHit:
                case EffectKind.RailMiss:
                    DrawSlug(s, from, to, u, side, target);
                    break;
                case EffectKind.Volley:
                    DrawVolley(s.E, from, to, u, side);
                    break;
                case EffectKind.MissileHit:
                    Fireball(to, StrikeSize(target), u / Beats(EffectKind.MissileHit), s.Key);
                    if (target != null) DrawShieldShimmer(target, OnHull(target, 0, 0), (from - to).Angle(), 1 - u, s.Key);
                    break;
                case EffectKind.MineBlast:
                    Fireball(to, StrikeSize(target) * 0.8f, u / Beats(EffectKind.MineBlast), s.Key);
                    break;
                case EffectKind.PointDefenceKill:
                    DrawFlak(from, to, u, side, s.Key);
                    break;
                case EffectKind.Beam:
                    DrawLance(from, to, u, target, s.Key);
                    break;
                case EffectKind.Decoy:
                {
                    // A glowing heat sink tumbling away from the ship, the fooled missile's path bending after it.
                    Glow(from, 5 + 9 * u, Graphics.Hot(new Color(1f, 0.55f, 0.15f, 0.8f * (1 - u)), 2f));
                    Glow(from, 3, Graphics.Hot(new Color(1f, 0.9f, 0.7f, 1 - u), 2.5f));
                    DrawLine(to, from, new Color(1f, 0.7f, 0.3f, 0.35f * (1 - u)), 1, true);
                    break;
                }
                default:
                    DrawNewEffect(s.E, from, to, 1 - u);
                    break;
            }
        }
        DrawDebris();
    }

    private float StrikeSize(Ship? target) => target != null && ShipsApart ? Mathf.Clamp(HullOnScreen(target) * 0.42f, 18f, 90f) : 16f;

    /// <summary>One railgun slug: a flash at the gun, a burst of tracers down the line, and where they land a hit or nothing.</summary>
    private void DrawSlug(Shot s, Vector2 from, Vector2 to, float u, Color side, Ship? target)
    {
        var hit = s.E.Kind == EffectKind.RailHit;
        var way = to - from;
        var length = way.Length();
        if (length < 1) return;
        var dir = way / length;
        var big = ShipsApart ? Mathf.Clamp(HullOnScreenOf(s.FromId) / 45f, 0.8f, 2.2f) : 0.7f;
        // The path of the burst, so it is plain who fired at whom.
        if (u < 1) DrawLine(from, to, new Color(side, 0.16f * (1 - u)), 1f, true);
        // The flash at the muzzle.
        var flash = Mathf.Clamp(1 - u / 0.32f, 0, 1);
        if (flash > 0)
        {
            Glow(from, 11 * big * flash, Graphics.Hot(new Color(side.Lightened(0.35f), 0.7f * flash), 1.8f));
            var fire = Graphics.Hot(new Color(1f, 0.95f, 0.85f, flash), 2.4f);
            Streak(from + dir * 24 * big * flash, dir, 28 * big * flash, 8 * big, new Color(side.Lightened(0.3f), 0.8f * flash), fire);
        }
        // The tracers: bright heads with a tail in the side's colour. A miss flies on past.
        var past = hit ? 0 : Mathf.Min(length * 0.5f, 90f);
        var streak = Mathf.Clamp(length * 0.16f, 7f, 46f) * Mathf.Min(1.2f, big);
        for (var i = 0; i < Rounds; i++)
        {
            var fly = (u - i * RoundGap) / RoundFlight;
            var end = 1 + past / length;
            if (fly <= 0 || fly >= end) continue;
            var sway = new Vector2(-dir.Y, dir.X) * (float)(H(s.Key, i + 300) - 0.5) * 5f * big;
            var head = from + dir * length * fly + sway * Mathf.Min(1, fly * 3);
            var show = fly > 1 ? 1 - (fly - 1) / (end - 1) : 1f;
            var tail = Mathf.Min(streak, length * fly);
            Streak(head, dir, tail, 6.5f * Mathf.Min(1.4f, big), new Color(side, 0.75f * show), Graphics.Hot(new Color(side.Lightened(0.75f), show), 2.2f));
        }
        if (!hit) return;
        // Where it lands: a flash, sparks back towards the gun and a glowing scar.
        var v = (u - SlugLands) / (Beats(EffectKind.RailHit) - SlugLands);
        if (v is <= 0 or >= 1) return;
        var size = target != null && ShipsApart ? Mathf.Clamp(HullOnScreen(target) * 0.24f, 10f, 50f) : 9f;
        var bright = Mathf.Pow(1 - v, 2);
        Glow(to, size * (0.7f + 0.8f * Mathf.Sqrt(v)), Graphics.Hot(new Color(1f, 0.62f, 0.25f, 0.85f * bright), 2f));
        Glow(to, size * 0.55f * (1 - v), Graphics.Hot(new Color(1f, 0.96f, 0.88f, bright), 3f));
        Glow(to, Mathf.Max(2f, size * 0.2f), Graphics.Hot(new Color(1f, 0.5f, 0.15f, 0.9f * (1 - v)), 1.6f));
        Sparks(to, (-dir).Angle(), 1.2f, 9, size * 2.4f, v, s.Key);
        if (target != null) DrawShieldShimmer(target, OnHull(target, 0, 0), (-dir).Angle(), 1 - v, s.Key);
    }

    private float HullOnScreenOf(int? shipId) => shipId is int id && Sim.World.FindShip(id) is Ship s ? HullOnScreen(s) : 45f;

    /// <summary>The fan a volley covers, faintly: how wide the spread is at the target.</summary>
    private void DrawVolley(CombatEffect e, Vector2 from, Vector2 to, float u, Color side)
    {
        var dir = (to - from).Normalized();
        var across = new Vector2(-dir.Y, dir.X);
        var half = Mathf.Max((float)(e.Width * Camera.Scale) / 2, e.Width > 1 ? 6f : 1.5f);
        var tip = to + dir * half * 0.5f;
        this.FillPolygon(new[] { from, tip + across * half, tip - across * half }, new Color(side, 0.07f * (1 - u)));
        if (e.Width <= 1) return;
        DrawLine(from, tip + across * half, new Color(side, 0.2f * (1 - u)), 1, true);
        DrawLine(from, tip - across * half, new Color(side, 0.2f * (1 - u)), 1, true);
    }

    /// <summary>Point defence: a stream of small tracers, and the missile bursting among puffs of flak.</summary>
    private void DrawFlak(Vector2 from, Vector2 to, float u, Color side, int key)
    {
        var way = to - from;
        var length = way.Length();
        var dir = length > 0.5f ? way / length : Vector2.Right;
        for (var i = 0; i < 9 && length > 4; i++)
        {
            var fly = (u - i * 0.035f) / 0.2f;
            if (fly is <= 0 or >= 1) continue;
            var sway = new Vector2(-dir.Y, dir.X) * (float)(H(key, i + 700) - 0.5) * Mathf.Min(10f, length * 0.12f) * fly;
            Streak(from + dir * length * fly + sway, dir, Mathf.Min(12f, length * fly), 3.4f, new Color(side.Lightened(0.2f), 0.8f), Graphics.Hot(new Color(1f, 0.95f, 0.75f), 1.8f));
        }
        var v = (u - 0.2f) / 0.8f;
        if (v <= 0) return;
        for (var i = 0; i < 6; i++)
        {
            var at = to + Vector2.FromAngle((float)(H(key, i) * Math.Tau)) * (4 + 12 * (float)H(key, i + 9)) * (0.4f + 0.6f * v);
            Glow(at, 3 + 6 * v, new Color(0.75f, 0.74f, 0.7f, 0.45f * (1 - v)));
        }
        Glow(to, 5 + 11 * Mathf.Sqrt(v), Graphics.Hot(new Color(1f, 0.55f, 0.2f, 0.9f * (1 - v) * (1 - v)), 2f));
        Glow(to, 6 * (1 - v), Graphics.Hot(new Color(1f, 0.95f, 0.8f, 1 - v), 2.6f));
        Sparks(to, dir.Angle(), Mathf.Pi, 6, 20, v, key);
    }

    /// <summary>A pulse lance: a violet-white beam that flares and thins, burning where it touches.</summary>
    private void DrawLance(Vector2 from, Vector2 to, float u, Ship? target, int key)
    {
        var fade = (1 - u) * (1 - u);
        var flick = 0.85f + 0.15f * Mathf.Sin(u * 60);
        DrawLine(from, to, new Color(0.6f, 0.4f, 1f, 0.14f * fade * flick), 11f, true);
        DrawLine(from, to, new Color(0.7f, 0.5f, 1f, 0.4f * fade * flick), 4.5f, true);
        DrawLine(from, to, Graphics.Hot(new Color(0.96f, 0.92f, 1f, 0.95f * fade), 2.2f), 1.7f, true);
        Glow(from, 9 * fade + 2, Graphics.Hot(new Color(0.8f, 0.65f, 1f, fade), 2f));
        var size = target != null && ShipsApart ? Mathf.Clamp(HullOnScreen(target) * 0.22f, 9f, 40f) : 8f;
        Glow(to, size, Graphics.Hot(new Color(0.85f, 0.65f, 1f, 0.9f * fade), 2.2f));
        Glow(to, size * 0.4f, Graphics.Hot(new Color(1f, 0.97f, 1f, fade), 3f));
        Sparks(to, (from - to).Angle(), 1.1f, 7, size * 2, u, key);
        if (target != null) DrawShieldShimmer(target, OnHull(target, 0, 0), (from - to).Angle(), 1 - u, key);
    }

    /// <summary>A ship breaking up: a blast larger than any hit, over the wreck it leaves.</summary>
    private void DrawWreckBlasts()
    {
        foreach (var wr in Sim.World.Wrecks)
        {
            var v = (float)((DrawHour - wr.Hour) / (Beat * 4));
            if (v is < 0 or >= 1 || !WreckKnown(wr)) continue;
            var at = Camera.ToScreen(wr.BodyId is int bid && _drawn.TryGetValue(bid, out var bp) ? bp + wr.Offset : wr.Position);
            if (!Camera.OnScreen(at, 300)) continue;
            var hull = ShipsApart && GameData.ShipClasses.TryGetValue(wr.ClassId, out var cls) ? HullPx(cls) : 20f;
            Fireball(at, Mathf.Clamp(hull * 0.8f, 20f, 170f), v, wr.Id);
            // Its magazines go one after another.
            for (var i = 0; i < 3; i++)
            {
                var spot = at + new Vector2((float)(H(wr.Id, i + 800) - 0.5), (float)(H(wr.Id, i + 810) - 0.5) * 0.5f) * hull;
                Fireball(spot, Mathf.Clamp(hull * 0.35f, 9f, 70f), (v - 0.12f * (i + 1)) / 0.45f, wr.Id + i + 1);
            }
        }
    }

    // ---- Missiles --------------------------------------------------------------------------------------

    /// <summary>Where a missile is drawn, in world units: blended between steps, and moved with its target when that is drawn from old news.</summary>
    private Vec2 MissilePoint(Missile m)
    {
        var p = m.Position;
        if (_prevMissile.TryGetValue(m.Id, out var prev)) p = prev + (p - prev) * Blend;
        return p + MissileShift(m);
    }

    /// <summary>The way a missile is going as its target sees it.</summary>
    private Vec2 MissileWay(Missile m)
    {
        var target = Sim.World.FindShip(m.TargetShipId);
        var way = m.Velocity - (target != null ? DriftOf(target) : Vec2.Zero);
        return way.Length > 1e-6 ? way.Normalized() : m.Velocity.Normalized();
    }

    /// <summary>Smoke behind missiles: a trail that starts as flame, cools to grey, spreads and fades; and the puff of the launch.</summary>
    private void DrawMissileSmoke()
    {
        var life = SmokeLife;
        var every = life / 45;
        foreach (var t in _trails.Values) t.Flying = false;
        foreach (var m in Sim.World.Missiles)
        {
            var p = MissilePoint(m);
            if (!_trails.TryGetValue(m.Id, out var trail))
            {
                _trails[m.Id] = trail = new Trail { Side = m.Side };
                // Seen to leave its ship (not one already under way when the view opened): the puff of the launch.
                if (Sim.World.FindShip(m.FromShipId) is Ship from && Vec2.Distance(from.Position, m.Position) < 1.5) trail.Launched = DrawHour;
            }
            trail.Flying = true;
            if (Sim.World.FindShip(m.TargetShipId) is Ship target) trail.Drift = DriftOf(target);
            if (trail.Puffs.Count == 0 || DrawHour - trail.Puffs[^1].Hour >= every) trail.Puffs.Add((p, DrawHour));
        }
        var many = _trails.Count > 80; // a big exchange: lines only, no puffs
        List<int>? gone = null;
        foreach (var (id, trail) in _trails)
        {
            trail.Puffs.RemoveAll(x => DrawHour - x.Hour > life || x.Hour > DrawHour + 1e-9);
            if (trail.Puffs.Count == 0) { if (!trail.Flying) (gone ??= new()).Add(id); continue; }
            Vector2 At((Vec2 At, double Hour) x) => Camera.ToScreen(x.At + trail.Drift * (DrawHour - x.Hour));
            if (trail.Launched is double left && trail.Puffs.Count > 0)
            {
                var v = (float)((DrawHour - left) / (Beat * 1.2));
                if (v is >= 0 and < 1 && trail.Puffs[0].Hour <= left + 1e-9)
                {
                    var at = At(trail.Puffs[0]);
                    Glow(at, 6 + 10 * v, new Color(0.8f, 0.8f, 0.82f, 0.4f * (1 - v)));
                    Glow(at, 9 * (1 - v), Graphics.Hot(new Color(1f, 0.75f, 0.4f, 0.9f * (1 - v)), 2f));
                }
            }
            if (trail.Puffs.Count < 2) continue;
            var pts = new Vector2[trail.Puffs.Count];
            var (low, high) = (new Vector2(float.MaxValue, float.MaxValue), new Vector2(float.MinValue, float.MinValue));
            for (var i = 0; i < pts.Length; i++)
            {
                pts[i] = At(trail.Puffs[i]);
                low = low.Min(pts[i]);
                high = high.Max(pts[i]);
            }
            if (!new Rect2(Vector2.Zero, Camera.ScreenSize).Grow(20).Intersects(new Rect2(low, high - low).Grow(1)) || (high - low).Length() < 2) continue;
            var smoke = new Color(0.72f, 0.75f, 0.8f).Lerp(Ui.SideColor(trail.Side), 0.35f);
            var (wide, thin) = (new Color[pts.Length], new Color[pts.Length]);
            for (var i = 0; i < pts.Length; i++)
            {
                var t = (float)((DrawHour - trail.Puffs[i].Hour) / life);
                var heat = trail.Flying ? Mathf.Clamp(1 - t * 5f, 0, 1) : 0;
                var c = smoke.Lerp(new Color(1f, 0.7f, 0.35f), heat);
                wide[i] = new Color(c, 0.2f * (1 - t));
                thin[i] = new Color(c, (0.5f + 0.4f * heat) * (1 - t) * (1 - t));
            }
            DrawPolylineColors(pts, wide, 5f, true);
            DrawPolylineColors(pts, thin, 1.8f, true);
            if (many) continue;
            for (var i = 0; i < pts.Length; i += 3)
            {
                var t = (float)((DrawHour - trail.Puffs[i].Hour) / life);
                var wobble = new Vector2((float)H(id, i % 60) - 0.5f, (float)H(id, i % 60 + 60) - 0.5f) * 5f * t;
                Glow(pts[i] + wobble, 2.5f + 6.5f * t, new Color(smoke, 0.28f * (1 - t)));
            }
        }
        if (gone != null) foreach (var id in gone) _trails.Remove(id);
    }

    /// <summary>The missiles themselves: a dart in the side's colour with its motor burning (dark once its fuel is spent).</summary>
    private void DrawMissileDarts()
    {
        var size = Mathf.Lerp(3.4f, 9f, Mathf.Clamp((Mathf.Log((float)Math.Max(Camera.Scale, 1e-6)) - Mathf.Log(1.5f)) / 4.6f, 0, 1));
        foreach (var m in Sim.World.Missiles)
        {
            var at = Camera.ToScreen(MissilePoint(m));
            if (!Camera.OnScreen(at, 40)) continue;
            var way = MissileWay(m);
            var dir = new Vector2((float)way.X, (float)way.Y);
            if (dir.LengthSquared() < 0.5f) dir = Vector2.Right;
            var side = Ui.SideColor(m.Side);
            if (m.DeltaVLeft > 0)
            {
                var flick = 0.85f + 0.15f * Mathf.Sin(Time.GetTicksMsec() / 35f + m.Id * 1.7f);
                Streak(at - dir * size * 0.6f, dir, size * 4.2f * flick, size * 1.5f, Graphics.Hot(new Color(1f, 0.55f, 0.2f, 0.85f), 1.6f), Graphics.Hot(new Color(1f, 0.95f, 0.8f), 2.6f));
                Glow(at - dir * size * 0.8f, size * 1.6f, Graphics.Hot(new Color(1f, 0.65f, 0.3f, 0.55f * flick), 1.6f));
            }
            var across = new Vector2(-dir.Y, dir.X);
            var body = new[]
            {
                at + dir * size, at + dir * size * 0.35f + across * size * 0.26f, at - dir * size * 0.55f + across * size * 0.26f, at - dir * size * 0.95f + across * size * 0.7f,
                at - dir * size * 0.75f, at - dir * size * 0.95f - across * size * 0.7f, at - dir * size * 0.55f - across * size * 0.26f, at + dir * size * 0.35f - across * size * 0.26f,
            };
            this.FillPolygon(body, side.Lightened(0.45f));
        }
    }
}

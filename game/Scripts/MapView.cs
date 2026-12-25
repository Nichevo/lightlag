using Godot;
using Lightlag.Sim.Core;
using Side = Lightlag.Sim.Core.Side;

namespace Lightlag.Game;

/// <summary>
/// Draws the system: orbits, belt, star, planets, moons, fleets and their routes. Read-only: it never changes the
/// simulation. Between simulation ticks (one game hour) it blends from the previous tick to the
/// current one, so motion looks smooth at every speed.
/// </summary>
public partial class MapView : Node2D
{
    private const int BeltDots = 1200;

    public Simulation Sim = null!;
    public MapCamera Camera = null!;
    public int? SelectedId;
    public int? HoverId;

    /// <summary>Fleets picked together (box or Shift+click), drawn with a ring each.</summary>
    public IReadOnlyCollection<int> GroupIds = Array.Empty<int>();

    /// <summary>Waypoints of the route being planned (drawn as numbered diamonds you can drag).</summary>
    public IReadOnlyList<WaypointDraft>? PlannerWaypoints;

    /// <summary>Debug (F7): draw every fleet, seen or not, and enemy routes.</summary>
    public bool RevealAll;

    /// <summary>Just the scenery (the title screen's backdrop): no labels, routes, bars, marks or panels.</summary>
    public bool Quiet;

    /// <summary>The box being dragged out to pick fleets, in screen pixels.</summary>
    public Rect2? SelectionBox;

    /// <summary>A zone being drawn: its centre and radius on screen, colour, and the hint line shown at the top.</summary>
    public (Vector2 At, float Radius, Color Color, string Hint)? ZoneDraft;

    /// <summary>Which way each fleet's ships are drawn pointing; turns towards the fleet's facing over time.</summary>
    private readonly Dictionary<int, double> _shownFacing = new();

    /// <summary>How fast ship icons swing round to a new facing, in radians per real second.</summary>
    private const double TurnRate = 5;

    /// <summary>The game hour being drawn (between the last step and the current one).</summary>
    public double DrawHour;

    /// <summary>The route the planner is showing, if any.</summary>
    public FlightPlan? Preview;

    /// <summary>0..1: how far between the previous tick and the current one to draw.</summary>
    public double Blend = 1;

    private readonly Dictionary<int, Vec2> _prevShip = new();
    private readonly Dictionary<int, Vec2> _prevFleet = new();
    private readonly Dictionary<int, Vec2> _prevMissile = new();
    private readonly Dictionary<int, Vec2> _drawn = new();
    private Font _font = null!;

    public override void _Ready() => _font = ThemeDB.FallbackFont;

    /// <summary>Call just before each simulation step, to remember where things were.</summary>
    public void BeforeStep()
    {
        foreach (var s in Sim.World.Ships) _prevShip[s.Id] = s.Position;
        foreach (var f in Sim.World.Fleets) _prevFleet[f.Id] = f.Position;
        _prevMissile.Clear();
        foreach (var m in Sim.World.Missiles) _prevMissile[m.Id] = m.Position;
    }

    /// <summary>Swing each fleet's drawn facing towards its real one, so a flip to brake is seen as a turn.</summary>
    public void TurnShips(double delta)
    {
        foreach (var f in Sim.World.Fleets)
        {
            if (!_shownFacing.TryGetValue(f.Id, out var shown)) { _shownFacing[f.Id] = f.Facing; continue; }
            var diff = Math.IEEERemainder(f.Facing - shown, Math.Tau);
            var step = TurnRate * delta;
            _shownFacing[f.Id] = Math.Abs(diff) <= step ? f.Facing : shown + Math.Sign(diff) * step;
        }
    }

    /// <summary>Forget the previous tick (after loading, so nothing blends from the old game).</summary>
    public void ResetBlend()
    {
        _prevShip.Clear();
        _prevFleet.Clear();
        _shownFacing.Clear();
        Blend = 1;
    }

    /// <summary>Where a body, ship or fleet is drawn this frame (blended), in world units.</summary>
    public Vec2? DrawnPosition(int id) => _drawn.TryGetValue(id, out var p) ? p : null;

    /// <summary>Where a body, ship or fleet is on screen this frame; a fleet in orbit stands beside its planet when the view is far out.</summary>
    public Vector2? SpotOf(int id) => DrawnPosition(id) is Vec2 v && v.IsFinite ? _fleetAt.TryGetValue(id, out var beside) ? beside : Camera.ToScreen(v) : null;

    public double ScreenRadius(Body b) => Math.Max(MinRadius(b), b.Radius * Camera.Scale);

    /// <summary>
    /// The smallest a body is drawn, however far out the view is. On Medium and High planets and moons stay
    /// big enough to read as small lit spheres (and to click); Low keeps the old dots.
    /// </summary>
    private static float MinRadius(Body b) => Graphics.Fancy
        ? b.Kind switch
        {
            BodyKind.Star => 9f,
            BodyKind.Moon => 4.5f,
            BodyKind.Asteroid => 3f,
            BodyKind.Station => 4f,
            _ => b.Type is "gas" or "ice-giant" ? 7.5f : 6f,
        }
        : b.Kind switch
        {
            BodyKind.Star => 7f,
            BodyKind.Moon => 2.5f,
            _ => b.Type is "gas" or "ice-giant" ? 5f : 4f,
        };

    /// <summary>A moon whose whole orbit is a few pixels across sits on its planet: hide it.</summary>
    public bool IsVisible(Body b) => b.Kind != BodyKind.Moon || b.OrbitRadius * Camera.Scale >= 7;

    /// <summary>Works out where everything is this frame. Call before drawing and before hit-testing.</summary>
    public void UpdatePositions()
    {
        _drawn.Clear();
        var w = Sim.World;
        var t = Blend;
        foreach (var b in w.Bodies)
        {
            if (b.ParentId is not int pid || !_drawn.TryGetValue(pid, out var parentPos))
            {
                _drawn[b.Id] = b.Position;
                continue;
            }
            // Bodies move once per game hour in the simulation, but in battle time an hour takes many
            // steps: draw them where they are at the drawn hour, so they glide instead of jumping.
            var angle = b.Angle;
            if (b.OrbitPeriodDays > 0) angle += Math.Tau * (DrawHour - w.Tick) / (b.OrbitPeriodDays * 24);
            _drawn[b.Id] = parentPos + new Vec2(Math.Cos(angle), Math.Sin(angle)) * b.OrbitRadius;
        }
        foreach (var s in w.Ships)
        {
            var p = s.Position;
            if (_prevShip.TryGetValue(s.Id, out var prev) && prev.IsFinite && p.IsFinite)
                p = prev + (p - prev) * t;
            _drawn[s.Id] = p;
        }
        foreach (var f in w.Fleets)
        {
            var p = f.Position;
            if (_prevFleet.TryGetValue(f.Id, out var prev) && prev.IsFinite && p.IsFinite && Vec2.Distance(prev, p) < 1e7)
                p = prev + (p - prev) * t;
            _drawn[f.Id] = p;
        }
        ApplyLag();
        // The planet pictures follow in SyncSprites, once the camera has moved this frame (placing them here too cost as much again).
        if (BenchProbe.OldWay) SyncPlanets();
    }

    /// <summary>
    /// Puts the planet sprites where the camera now shows their bodies. Call after the camera has moved this
    /// frame: placed before it, a followed planet's picture lagged a frame behind its orbit line and label.
    /// </summary>
    public void SyncSprites() => SyncPlanets();

    private readonly Dictionary<int, PlanetSprite> _planets = new();

    /// <summary>Move each planet and moon sprite to where its body is drawn this frame.</summary>
    private void SyncPlanets()
    {
        var w = Sim.World;
        var star = w.Bodies.FirstOrDefault(b => b.ParentId == null);
        var starAt = star != null ? _drawn[star.Id] : Vec2.Zero;
        foreach (var gone in _planets.Keys.Where(id => w.FindBody(id) == null).ToList())
        {
            _planets[gone].QueueFree();
            _planets.Remove(gone);
        }
        SyncSun(star);
        SyncBelts();
        var spin = (float)(Math.Tau * DrawHour / (24 * 30));
        var cloudTime = (float)(DrawHour % 100000);
        foreach (var b in w.Bodies)
        {
            if (b.Kind == BodyKind.Star) continue;
            if (!_planets.TryGetValue(b.Id, out var sprite))
            {
                sprite = PlanetSprite.For(b);
                _planets[b.Id] = sprite;
                AddChild(sprite);
            }
            var at = Camera.ToScreen(_drawn[b.Id]);
            var r = (float)ScreenRadius(b);
            sprite.Visible = IsVisible(b) && Camera.OnScreen(at, r * 1.2f + 4);
            if (!sprite.Visible) continue;
            var toStar = starAt - _drawn[b.Id];
            sprite.Set(at, r, new Vector2((float)toStar.X, (float)toStar.Y), spin + (float)(b.Id * 1.3), cloudTime);
            if (Graphics.Fancy) sprite.SetLights((float)EclipseOf(b, starAt), CityOf(b));
        }
    }

    private readonly System.Diagnostics.Stopwatch _drawClock = new();

    /// <summary>
    /// A dashed line cut to the screen (plus a margin) first. Zoomed in, a route or track can be a million pixels long:
    /// Godot makes one dash every few pixels of it, on screen or not, and that was most of each frame (lag at 8x+).
    /// The cut keeps the dashes in step with the full line, so they don't crawl as the map moves.
    /// </summary>
    private void Dashed(Vector2 from, Vector2 to, Color color, float width = -1, float dash = 2)
    {
        if (!OnScreenPart(from, to, 64, out var t0, out var t1)) return;
        var d = to - from;
        var length = d.Length();
        if (length < 1e-3f) return;
        // Start on a whole dash period from the line's own start.
        var period = Mathf.Max(1, dash * 2);
        var startPx = Mathf.Floor(t0 * length / period) * period;
        var a = from + d * (startPx / length);
        var b = from + d * t1;
        if (a.DistanceSquaredTo(b) < 1) return;
        DrawDashedLine(a, b, color, width, dash);
    }

    /// <summary>Which part of a line (0 at its start, 1 at its end) lies on the screen or within the margin round it. False when none does.</summary>
    private bool OnScreenPart(Vector2 from, Vector2 to, float margin, out float t0, out float t1)
    {
        var size = Camera.ScreenSize;
        var d = to - from;
        float start = 0, end = 1;
        bool Clip(float p, float q)
        {
            if (Mathf.Abs(p) < 1e-9f) return q >= 0;
            var r = q / p;
            if (p < 0) { if (r > end) return false; if (r > start) start = r; }
            else { if (r < start) return false; if (r < end) end = r; }
            return true;
        }
        var on = Clip(-d.X, from.X + margin) && Clip(d.X, size.X + margin - from.X) && Clip(-d.Y, from.Y + margin) && Clip(d.Y, size.Y + margin - from.Y);
        (t0, t1) = (start, end);
        return on;
    }

    /// <summary>A thin circle that looks round at any size: more pieces the bigger it is.</summary>
    private void Circle(Vector2 at, float r, Color color, float width) =>
        DrawArc(at, r, 0, Mathf.Tau, Math.Clamp((int)(r / 3), 48, 1024), color, width, true);

    /// <summary>
    /// A filled circle that looks round at any size. Godot's own has 64 straight sides, which show once it is bigger
    /// than the screen: then only the part on screen is filled, with a fine edge.
    /// </summary>
    private void Disc(Vector2 at, float r, Color color)
    {
        if (r < 300) { DrawCircle(at, r, color); return; }
        var screen = new Rect2(Vector2.Zero, Camera.ScreenSize);
        var corners = new[] { screen.Position, new Vector2(screen.End.X, 0), screen.End, new Vector2(0, screen.End.Y) };
        if (corners.All(c => c.DistanceTo(at) <= r)) { DrawRect(screen, color); return; }
        // The slice of the circle that faces the screen; all of it when its middle is on or near the screen.
        var toScreen = screen.GetCenter() - at;
        var across = screen.Size.Length() / 2;
        var half = toScreen.Length() > 2 * across ? Mathf.Asin(across / toScreen.Length()) * 1.2f : Mathf.Pi;
        var n = Math.Clamp((int)(half * r / 6), 48, 1024);
        var points = new List<Vector2>(n + 2);
        if (half < Mathf.Pi) points.Add(at);
        for (var i = 0; i <= n; i++)
            if (i < n || half < Mathf.Pi) points.Add(at + Vector2.FromAngle(toScreen.Angle() - half + 2 * half * i / n) * r);
        foreach (var piece in Geometry2D.IntersectPolygons(points.ToArray(), corners)) this.FillPolygon(piece, color);
    }

    public override void _Draw()
    {
        _drawClock.Restart();
        DrawMap();
        BenchProbe.Add("MAP-DRAW", _drawClock.Elapsed.TotalMilliseconds);
        FrameTimes.AddDraw(_drawClock.Elapsed.TotalMilliseconds);
    }

    private void DrawMap()
    {
        if (Sim == null) return;
        var w = Sim.World;
        var star = w.Bodies.FirstOrDefault(b => b.ParentId == null);

        var fancy = Graphics.Fancy;
        SpreadOrbiters();
        _lateNotes.Clear();
        BeginFx();
        if (!fancy) foreach (var belt in w.Belts.Where(b => b.Kind != BeltKind.Radiation)) DrawBelt(belt);
        else DrawBeltDust();
        if (!Quiet && PlayerInfo.Has(MapLayer.Hazards)) DrawHazards();
        if (fancy && (Quiet || PlayerInfo.Has(MapLayer.Wells))) DrawWells();
        if (fancy && !Quiet) DrawRocks();

        foreach (var b in w.Bodies)
        {
            if (b.ParentId is not int pid || !IsVisible(b) || !(Quiet || PlayerInfo.Has(MapLayer.Orbits))) continue;
            if (fancy) DrawOrbitFading(_drawn[pid], b.OrbitRadius, b.Kind == BodyKind.Moon ? 0.2f : 0.3f, _drawn[b.Id], ScreenRadius(b) + 2);
            else DrawOrbit(_drawn[pid], b.OrbitRadius, b.Kind == BodyKind.Moon ? 0.16f : 0.22f, _drawn[b.Id], ScreenRadius(b) + 2);
        }

        if (!Quiet) DrawShadows();
        if (fancy && star != null) DrawComet(star);

        foreach (var b in w.Bodies)
        {
            if (!IsVisible(b)) continue;
            var at = Camera.ToScreen(_drawn[b.Id]);
            var r = (float)ScreenRadius(b);
            if (!Camera.OnScreen(at, r + 200)) continue;
            if (b.Kind == BodyKind.Star && !fancy) DrawStar(b, at, r); // planets and moons are PlanetSprite children; on Medium and High so is the star
        }

        if (!Quiet)
        {
            if (fancy && PlayerInfo.Has(MapLayer.NameTags))
            {
                DrawBodyTags();
                PlaceFleetNotes();
            }
            else DrawBodyLabels();
        }

        if (!Quiet)
        {
            foreach (var f in w.Fleets.Where(f => f.Side == Side.Player || RevealAll)) DrawRoute(f, f.Flight, false);
            foreach (var (fleet, flight) in PendingFlights()) DrawRoute(fleet, flight, false);
            if (Preview?.Flight is Flight preview && SelectedId is int sel && w.FindFleet(sel) is Fleet pf)
                DrawRoute(pf, preview, true, Preview.Ok);
            if (BattlePreview is (int bpId, Flight bp) && w.FindFleet(bpId) is Fleet bpf) DrawRoute(bpf, bp, true);
            if (PlayerInfo.Has(MapLayer.Lanes)) DrawLanesAndZones();
            if (PlayerInfo.Has(MapLayer.SupplyRuns)) DrawSupplyRuns();
            DrawPlannerWaypoints();
            if (Engagement == null && SelectedId is int selected && w.FindFleet(selected) is Fleet sf && Shown(sf)) DrawRanges(sf);
            RecordTracks();
            if (PlayerInfo.Has(MapLayer.OldSightings)) DrawTracks();
            DrawEngagement();
            if (PlayerInfo.Has(MapLayer.OldSightings)) { DrawOldIntel(); DrawLastSeen(); DrawHeardPlans(); }
            if (PlayerInfo.Has(MapLayer.Possible)) DrawPossible();
            if (PlayerInfo.Has(MapLayer.TheySee)) DrawTheySee();
            if (RevealAll) DrawMindJobs();
            DrawPrizes();
        }
        DrawWrecks();
        DrawLifeboats();
        foreach (var f in w.Fleets.Where(Shown)) DrawFleet(f);
        if (!Quiet) DrawLag();
        DrawLateNotes();
        DrawMarkedBattle();
        if (fancy) DrawMissileSmoke();
        DrawMinefields();
        DrawMissiles();
        if (fancy) DrawEffectsFancy();
        else DrawEffects();
        EndFx();
        if (SelectionBox is Rect2 box)
        {
            DrawRect(box, new Color(Ui.Player, 0.08f));
            DrawRect(box, new Color(Ui.Player, 0.7f), false, 1);
        }
        if (ZoneDraft is var (zAt, zR, zColor, zHint))
        {
            if (zR > 0)
            {
                Disc(zAt, zR, new Color(zColor, 0.08f));
                Circle(zAt, zR, new Color(zColor, 0.85f), 1.5f);
            }
            DrawCircle(zAt, 3, zColor);
            var size = _font.GetStringSize(zHint, HorizontalAlignment.Left, -1, 15);
            var top = new Vector2((Camera.ScreenSize.X - size.X) / 2, Hud.ContentTop + 56);
            DrawRect(new Rect2(top - new Vector2(10, size.Y), size + new Vector2(20, 12)), new Color(0, 0, 0, 0.7f));
            DrawString(_font, top, zHint, HorizontalAlignment.Left, -1, 15, zColor);
        }
    }

    /// <summary>Weapon reach of the selected fleet: railguns, missiles and contact.</summary>
    private void DrawRanges(Fleet f)
    {
        if (!_drawn.TryGetValue(f.Id, out var p) || !p.IsFinite) return;
        var at = Camera.ToScreen(p);
        var color = Ui.SideColor(f.Side);
        var c = GameData.Combat;
        var ships = Sim.World.ShipsOf(f).ToList();
        void Ring(double mm, float alpha, string label)
        {
            var r = (float)(mm * Camera.Scale);
            if (r < 12 || r > 5000) return;
            Circle(at, r, new Color(color, alpha), 1);
            Note(at, new Vector2(6, -r - 4), label, 13, new Color(color, alpha + 0.45f));
        }
        string Km(double mm) => $"{mm * 1000:#,0} km";
        Ring(c.ContactRangeMm, 0.12f, $"Contact {Km(c.ContactRangeMm)}: battle time starts");
        Ring(c.ContactRangeMm * Combat.ClosingContactFactor, 0.06f, $"{Km(c.ContactRangeMm * Combat.ClosingContactFactor)}: battle time starts if closing");
        if (ships.Any(s => s.Missiles > 0)) Ring(c.Missile.LaunchRangeMm, 0.2f, $"Missile launch {Km(c.Missile.LaunchRangeMm)}");
        if (ships.Any(s => Fitting.Spec(s).Railguns > 0)) Ring(c.Railgun.RangeMm, 0.28f, $"Railguns {Km(c.Railgun.RangeMm)}");
        if (f.Side == Side.Player)
        {
            // How far this fleet's sensors pick up a single cold frigate.
            var cold = GameData.ShipClasses.Values.Min(k => k.SignatureSize) * GameData.Sensors.Cold;
            var sees = Sensors.Range(Sensors.SensorOf(Sim.World, f), cold);
            var r = (float)(sees * Camera.Scale);
            if (r >= 12 && r <= 5000)
            {
                Circle(at, r, new Color(Ui.Text, 0.12f), 1);
                Note(at, new Vector2(6, r + 14), $"Sees a cold frigate {Km(sees)}", 13, new Color(Ui.Text, 0.45f));
            }
        }
    }

    /// <summary>Recent shots: railgun tracers (bright on a hit), point defence killing missiles, missile strikes. Each fades over a game minute.</summary>
    private void DrawEffects()
    {
        const double life = 1.0 / 60; // one game minute
        foreach (var e in Sim.Effects)
        {
            var age = DrawHour - e.Hour;
            if (age < -1e-9 || age > life) continue;
            var fade = (float)(1 - age / life);
            var mine = Ui.SideColor(e.Side);
            var from = Camera.ToScreen(e.From);
            var to = Camera.ToScreen(e.To);
            if (!Camera.OnScreen(to, 200) && !Camera.OnScreen(from, 200)) continue;
            switch (e.Kind)
            {
                case EffectKind.RailHit:
                    DrawLine(from, to, new Color(mine, 0.8f * fade), 1.5f);
                    DrawCircle(to, 3 + 4 * fade, new Color(1, 0.9f, 0.6f, 0.9f * fade));
                    break;
                case EffectKind.RailMiss:
                    DrawLine(from, to, new Color(mine, 0.3f * fade), 1);
                    break;
                case EffectKind.Decoy:
                    // A hot heat sink tumbling away, the missile turning after it.
                    DrawCircle(from, 2 + 3 * fade, new Color(1f, 0.55f, 0.15f, 0.8f * fade));
                    DrawLine(to, from, new Color(1f, 0.7f, 0.3f, 0.4f * fade), 1);
                    break;
                case EffectKind.PointDefenceKill:
                    Dashed(from, to, new Color(mine, 0.7f * fade), 1, 3);
                    DrawArc(to, 3 + 6 * (1 - fade), 0, Mathf.Tau, 12, new Color(1, 1, 1, 0.9f * fade), 1.5f, true);
                    break;
                case EffectKind.Volley:
                {
                    // The fan of slugs: from the guns out to the target, as wide as the spread there.
                    var dir = (to - from).Normalized();
                    var across = new Vector2(-dir.Y, dir.X);
                    var half = Mathf.Max((float)(e.Width * Camera.Scale) / 2, e.Width > 1 ? 6f : 1.5f);
                    var tip = to + dir * half * 0.5f;
                    var incoming = e.Side != Side.Player;
                    var c = incoming ? new Color(1f, 0.4f, 0.35f) : mine;
                    this.FillPolygon(new[] { from, tip + across * half, tip - across * half }, new Color(c, 0.12f * fade));
                    DrawLine(from, tip + across * half, new Color(c, 0.4f * fade), 1);
                    DrawLine(from, tip - across * half, new Color(c, 0.4f * fade), 1);
                    break;
                }
                case EffectKind.MissileHit:
                    DrawCircle(to, 4 + 10 * (1 - fade), new Color(1, 0.6f, 0.2f, 0.8f * fade));
                    break;
                default:
                    DrawNewEffect(e, from, to, fade);
                    break;
            }
        }
    }

    /// <summary>Pulse lance beams, mine blasts and squadron sorties (simple shapes; the same at every graphics level).</summary>
    private void DrawNewEffect(CombatEffect e, Vector2 from, Vector2 to, float fade)
    {
        var mine = Ui.SideColor(e.Side);
        switch (e.Kind)
        {
            case EffectKind.Beam:
                // A straight violet-white beam, gone almost at once.
                DrawLine(from, to, new Color(0.75f, 0.6f, 1f, 0.25f * fade), 5f, true);
                DrawLine(from, to, new Color(0.95f, 0.9f, 1f, 0.9f * fade), 1.5f, true);
                DrawCircle(to, 2 + 4 * fade, new Color(0.9f, 0.8f, 1f, 0.8f * fade));
                break;
            case EffectKind.MineBlast:
                DrawCircle(to, 3 + 12 * (1 - fade), new Color(1f, 0.75f, 0.3f, 0.7f * fade));
                DrawArc(to, 5 + 20 * (1 - fade), 0, Mathf.Tau, 20, new Color(1f, 0.9f, 0.6f, 0.6f * fade), 1.2f, true);
                break;
            case EffectKind.Sortie:
                // Squadrons streaking out from the planet: a few dotted lines.
                var dir = (to - from).Normalized();
                var across = new Vector2(-dir.Y, dir.X);
                for (var i = -1; i <= 1; i++)
                    Dashed(from + across * i * 4, to + across * i * 4, new Color(mine, 0.6f * fade), 1.2f, 5);
                break;
        }
    }

    /// <summary>Minefields known to the player: a dotted ring, warm for theirs, with how many mines are left.</summary>
    private void DrawMinefields()
    {
        foreach (var m in Sim.World.Minefields)
        {
            if (!RevealAll && !Mines.Known(m, Side.Player)) continue;
            var at = Camera.ToScreen(m.Position);
            var r = Mathf.Max(6f, (float)(m.RadiusMm * Camera.Scale));
            if (!Camera.OnScreen(at, r + 20)) continue;
            var c = m.Side == Side.Player ? Ui.Player : Ui.Danger;
            DrawCircle(at, r, new Color(c, 0.05f));
            Circle(at, r, new Color(c, 0.55f), 1.2f);
            for (var i = 0; i < 8; i++)
            {
                var a = i * Mathf.Tau / 8;
                DrawCircle(at + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r * 0.6f, 1.5f, new Color(c, 0.6f));
            }
            Note(at, new Vector2(r + 4, 4), $"{(m.Side == Side.Player ? "Our" : "Enemy")} mines ({m.Mines:0}{(m.Iff ? ", IFF" : "")})", 11, new Color(c, 0.8f));
        }
    }

    private void DrawMissiles()
    {
        foreach (var m in Sim.World.Missiles)
        {
            var p = m.Position;
            if (_prevMissile.TryGetValue(m.Id, out var prev)) p = prev + (p - prev) * Blend;
            p += MissileShift(m);
            var at = Camera.ToScreen(p);
            if (!Camera.OnScreen(at, 20)) continue;
            var color = Ui.SideColor(m.Side);
            // A short tail pointing back along its path relative to the target, so salvos read as streaks.
            var tail = Camera.ToScreen(p - m.Velocity.Normalized() * (12 / Camera.Scale));
            DrawLine(tail, at, new Color(color, 0.5f), 1.2f, true);
            DrawCircle(at, 2f, color.Lightened(0.4f));
        }
        // Our own dropped missiles drifting dark (the enemy's are hidden): a dim ring, with the time left to wake.
        var w = Sim.World;
        var shown = 0;
        foreach (var m in w.Dropped)
        {
            if (m.Side != Side.Player && !RevealAll) continue;
            var at = Camera.ToScreen(m.Position);
            if (!Camera.OnScreen(at, 20)) continue;
            var color = Ui.SideColor(m.Side);
            DrawArc(at, 3, 0, Mathf.Tau, 10, new Color(color, 0.6f), 1);
            if (shown++ == 0 || Camera.Scale > 2)
                Note(at, new Vector2(6, 4), m.WakeHour > w.Hour ? $"wakes in {Format.Hours(m.WakeHour - w.Hour)}" : "armed", 10, new Color(color, 0.7f));
        }
    }

    // ---- Pieces ---------------------------------------------------------------------------

    /// <summary>Plain text names (Low graphics, or the Name tags layer off): a held planet in its side's colour, the shipyard and any claim noted.</summary>
    private void DrawBodyLabels()
    {
        var w = Sim.World;
        foreach (var b in w.Bodies)
        {
            if (!IsVisible(b) || !ShowLabel(b)) continue;
            if (!PlayerInfo.Has(MapLayer.Labels) && b.Id != SelectedId && b.Id != HoverId && b.ClaimSide == null) continue;
            var at = Camera.ToScreen(_drawn[b.Id]);
            if (!Camera.OnScreen(at, 100)) continue;
            var r = (float)ScreenRadius(b);
            // Held planets take their side's colour; a shipyard is marked; a claim shows as a filling ring.
            var side = b.Owner is Side o ? Ui.SideColor(o) : (Color?)null;
            var color = b.Id == SelectedId ? Ui.Text : b.Id == HoverId ? new Color(Ui.Text, 0.85f) : side is Color sc ? new Color(sc, 0.85f) : Ui.Dim;
            var name = b.Name + (b.Shipyard ? " · shipyard" : "");
            if (b.Shipyard && b.LastBombardedHour is double hit && w.Hour - hit <= 24) name += " · under attack";
            if (w.Loop && w.Fleets.FirstOrDefault(f => f.Side == Side.Player && f.PeopleRun is { OneTrip: true, Back: false } run && run.ToBodyId == b.Id) is { Flight: { } settling })
                name += $" · settlers land in {Format.Hours(Math.Max(0, settling.ArriveHour - w.Hour))}";
            if (b.ClaimSide is Side claimer)
            {
                var share = (float)(b.ClaimHours / Economy.ClaimHoursFor(b));
                var cc = Ui.SideColor(claimer);
                DrawArc(at, r + 9, -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * share, 40, cc, 2.5f, true);
                DrawArc(at, r + 9, 0, Mathf.Tau, 40, new Color(cc, 0.2f), 1, true);
                name += $" · claiming {share * 100:0} %";
            }
            var gap = b.ClaimSide != null ? 14 : 5; // clear of the claim ring
            DrawString(_font, at + new Vector2(r + gap, 5), name, HorizontalAlignment.Left, -1, b.Kind == BodyKind.Moon ? 12 : 14, color);
            if (b.Id == SelectedId) Circle(at, r + 5, new Color(Ui.Text, 0.8f), 1.2f);
        }
    }

    private bool ShowLabel(Body b) => b.Kind switch
    {
        BodyKind.Star => true,
        BodyKind.Moon => b.OrbitRadius * Camera.Scale >= 30 || b.Id == SelectedId || b.Id == HoverId,
        // Inner planets bunch up around the star when zoomed out: label them once there is room.
        _ => b.OrbitRadius * Camera.Scale >= 40 || b.Id == SelectedId || b.Id == HoverId,
    };

    /// <summary>
    /// An orbit circle. Small ones are drawn whole; huge ones (zoomed in close) only near the view,
    /// worked out in double precision so they stay smooth and in the right place.
    /// </summary>
    /// <summary>An orbit line, with a gap where its own body sits (the planet is drawn underneath).</summary>
    private void DrawOrbit(Vec2 parentWorld, double radiusMm, float alpha, Vec2 bodyWorld, double gapPx)
    {
        var scale = Camera.Scale;
        var rPx = radiusMm * scale;
        if (rPx < 3) return;
        var color = new Color(Ui.Orbit, alpha);
        var diag = Camera.ScreenSize.Length();
        if (rPx < 20000)
        {
            var c = Camera.ToScreen(parentWorld);
            if (!Camera.OnScreen(c, (float)rPx + 10)) return;
            var segments = (int)Math.Clamp(rPx / 2, 48, 720);
            var at = bodyWorld - parentWorld;
            var gap = Math.Min(Math.PI, gapPx / rPx);
            var start = (float)(Math.Atan2(at.Y, at.X) + gap);
            if (gap * rPx < 2) DrawArc(c, (float)rPx, 0, Mathf.Tau, segments, color, 1, true);
            else DrawArc(c, (float)rPx, start, start + (float)(Math.Tau - 2 * gap), segments, color, 1, true);
            return;
        }
        var toView = Camera.Center - parentWorld;
        if (Math.Abs(toView.Length - radiusMm) * scale > diag) return;
        var mid = Math.Atan2(toView.Y, toView.X);
        var half = Math.Min(Math.PI, diag * 1.2 / rPx);
        const int n = 96;
        var pts = new Vector2[n + 1];
        for (var i = 0; i <= n; i++)
        {
            var a = mid - half + 2 * half * i / n;
            pts[i] = Camera.ToScreen(parentWorld + new Vec2(Math.Cos(a), Math.Sin(a)) * radiusMm);
        }
        // Leave a gap where the body sits.
        var bodyAt = Camera.ToScreen(bodyWorld);
        var run = new List<Vector2>();
        foreach (var p in pts)
        {
            if (p.DistanceTo(bodyAt) < gapPx)
            {
                if (run.Count >= 2) DrawPolyline(run.ToArray(), color, 1, true);
                run.Clear();
                continue;
            }
            run.Add(p);
        }
        if (run.Count >= 2) DrawPolyline(run.ToArray(), color, 1, true);
    }

    private void DrawBelt(Belt belt)
    {
        var parent = Sim.World.FindBody(belt.ParentId);
        if (parent == null) return;
        var scale = Camera.Scale;
        if ((belt.OuterRadius - belt.InnerRadius) * scale < 3) return;
        var center = _drawn[parent.Id];
        var hours = DrawHour;
        var color = new Color(belt.Color);
        var size = (float)Math.Clamp(0.4 + scale * 2, 0.8, 2.0);
        for (var i = 0; i < BeltDots; i++)
        {
            // Fixed pseudo-random spread per dot; each dot orbits at its own Kepler speed.
            var h1 = Hash(i * 2 + 1);
            var h2 = Hash(i * 2 + 2);
            var r = belt.InnerRadius + (belt.OuterRadius - belt.InnerRadius) * (0.5 + 0.5 * Math.Sin((h1 - 0.5) * Math.PI));
            var period = Physics.OrbitPeriodHours(r, parent.Gm);
            var a = h2 * Math.Tau + Math.Tau * hours / period;
            var p = Camera.ToScreen(center + new Vec2(Math.Cos(a), Math.Sin(a)) * r);
            if (!Camera.OnScreen(p, 4)) continue;
            DrawCircle(p, size, new Color(color, 0.25f + 0.35f * (float)Hash(i + 7777)));
        }
    }

    private static double Hash(int n)
    {
        unchecked
        {
            var x = (uint)n * 0x9E3779B1u;
            x ^= x >> 15; x *= 0x85EBCA77u; x ^= x >> 13; x *= 0xC2B2AE3Du; x ^= x >> 16;
            return x / 4294967296.0;
        }
    }

    private void DrawStar(Body b, Vector2 at, float r)
    {
        var core = new Color(b.Color);
        for (var i = 5; i >= 1; i--)
            DrawCircle(at, r * (1 + i * 0.6f), new Color(core, 0.05f));
        DrawCircle(at, r, core);
        DrawCircle(at, r * 0.7f, core.Lightened(0.35f));
    }

    /// <summary>Is the formation spread out enough on screen to draw each ship on its own?</summary>
    private bool ShipsApart => Fleets.FormationSpacing * Camera.Scale >= 22;

    private void DrawFleet(Fleet f)
    {
        if (!_drawn.TryGetValue(f.Id, out var world) || !world.IsFinite) return;
        var at = FleetSpot(f, world);
        if (!Camera.OnScreen(at, 400)) return;
        var onlyThere = OnlyThere.Contains(f.Id) && f.Id != SelectedId && f.Id != HoverId;
        var color = new Color(Ui.SideColor(f.Side), onlyThere ? 0.45f : 1);
        var nameSize = onlyThere ? 10 : 12;
        var heading = (float)(_shownFacing.TryGetValue(f.Id, out var shown) ? shown : f.Facing);
        var apart = ShipsApart;
        var ships = RevealAll ? Sim.World.ShipsOf(f).ToList() : DecoyView.Ships(Sim.World, f);
        // Enemy ships show as plain blips until a close look tells their class.
        var known = f.Side == Side.Player || RevealAll || Sensors.Find(Sim.World, Side.Player, f.Id, seat: true) is { Classes.Count: > 0 };
        if (apart)
        {
            foreach (var s in ships)
            {
                var p = Camera.ToScreen(_drawn.TryGetValue(s.Id, out var sp) ? sp : world);
                DrawShipOrBlip(p, s, color, heading, known);
                if (Quiet) continue;
                if (known && !CloseUp) DrawDamageStrip(p + new Vector2(-8, -16), new[] { s });
                if (Camera.Scale > 0.05 || f.Id == SelectedId)
                    Note(p, new Vector2(12, -8), known ? s.Name : "unknown ship", nameSize, color, f.Id == SelectedId);
            }
        }
        else
        {
            // Zoomed out: a tight cluster with one mark per ship (up to eight), so the count shows at a glance.
            var count = Math.Min(ships.Count, 8);
            for (var i = count - 1; i >= 0; i--)
                DrawShipOrBlip(at + ClusterOffset(i, heading), ships[i], color, heading, known);
            if (Quiet) return;
            // One strip for the fleet: the worst of each bar.
            if (known && ships.Count > 0) DrawDamageStrip(at + new Vector2(-8, -18), ships);
            if (ships.Count > count)
                DrawString(_font, at + new Vector2(-4, 26), $"+{ships.Count - count}", HorizontalAlignment.Left, -1, 11, color);
        }
        if (Quiet) return;
        if (FleetTags.Of(f.Id) is Color tagged)
            FleetTags.Draw(this, at + new Vector2(-16, apart ? 18 : -12), onlyThere ? 7 : 10, new Color(tagged, onlyThere ? 0.6f : 1), f.Side == Side.Player);
        if (apart && SpeedTag(f) is { Length: > 0 } tag)
            Note(at, new Vector2(12, 22), $"{f.Name}{tag}", nameSize, color, f.Id == SelectedId);
        if (!apart)
        {
            // Zoomed out: the fleet is one icon with a count.
            var label = FleetLabel(f, ships, known);
            if (NotesGiveWay)
            {
                if (_fleetNote.TryGetValue(f.Id, out var spot)) DrawNote(spot, label, nameSize, color);
            }
            else if (f.Id == SelectedId || f.Id == HoverId || Camera.Scale > 0.01)
                DrawString(_font, at + new Vector2(12, -8), label, HorizontalAlignment.Left, -1, nameSize, color);
        }
        if (f.Side == Side.Player) DrawHeat(f, ships, at);
        // A stuck or refused order shows under the name, so it is seen without opening the fleet.
        if (f.Side == Side.Player && (f.Id == SelectedId || f.Id == HoverId || Camera.Scale > 0.01)
            && FleetPanel.OrderStatus(Sim.World, f).FirstOrDefault(IsWarning) is string stuck)
            Note(at, new Vector2(apart ? 12 : NameGap(f), apart ? 36 : 18), stuck.Length > 60 ? stuck[..58] + "…" : stuck, 11, Ui.Warn, must: true);
        if (f.Id == SelectedId || GroupIds.Contains(f.Id))
        {
            var radius = apart ? (float)(Fleets.FormationSpacing * 1.6 * Camera.Scale) + 14 : 14f;
            Circle(at, radius, color, 1.5f);
        }
    }

    private static bool IsWarning(string status) =>
        status.StartsWith("Can't") || status.StartsWith("Lost contact") || status.StartsWith("Looking for") || status.Contains("can't reach") || status.StartsWith("No tanker");

    /// <summary>
    /// Stat bars under your ships: armour (green), supplies (yellow), shield (cyan) and heat (blue, orange
    /// when hot, red when overheated). Zoomed in, one set under each ship; zoomed out, one set for the
    /// fleet (average armour and shield, lowest supplies, hottest ship). Plus a word when radiators are in.
    /// </summary>
    private void DrawHeat(Fleet f, List<Ship> ships, Vector2 at)
    {
        if (ships.Count == 0) return;
        var w = Sim.World;
        if (ShipsApart)
            foreach (var s in ships)
                DrawBars(Camera.ToScreen(_drawn.TryGetValue(s.Id, out var sp) ? sp : f.Position) + new Vector2(-10, 12), new[] { s });
        else DrawBars(at + new Vector2(-10, 14), ships);
        var overheated = ships.Any(s => s.Overheated);
        var radiatorsIn = ships.Any(s => !Heat.RadiatorsOut(w, f, s));
        var tag = overheated ? "OVERHEATED" : f.Radiators == RadiatorMode.Cold ? (Heat.ColdClockHours(w, f) is double c ? $"running cold, {Format.Hours(c)} left" : "running cold")
            : radiatorsIn ? "radiators in" : null;
        if (tag != null && (f.Id == SelectedId || overheated || Camera.Scale > 0.01))
            Note(at, new Vector2(ShipsApart ? 12 : NameGap(f), 22), tag, 10, overheated ? Ui.Danger : new Color(Ui.Rival, 0.85f), overheated);
    }

    private void DrawBars(Vector2 origin, IReadOnlyList<Ship> ships)
    {
        var w = Sim.World;
        double Avg(Func<Ship, double> f) => ships.Average(f);
        var armour = Avg(s => Math.Max(0, s.Armour) / Math.Max(1, Tech.MaxArmour(w, s)));
        var supplies = ships.Min(s => s.Supplies / Math.Max(1e-9, Fitting.MaxSupplies(w, s)));
        var shieldMax = ships.Sum(s => Heat.MaxShield(w, s));
        var shield = shieldMax > 0 ? ships.Sum(s => s.Shield) / shieldMax : -1;
        var heat = ships.Max(s => Heat.Capacity(s) > 0 ? s.Heat / Heat.Capacity(s) : 0);
        var hot = ships.Any(s => s.Overheated);
        var bars = new List<(double Value, Color Color)>
        {
            (armour, armour < 0.5 ? Ui.Danger : new Color("6bd16b")),
            (supplies, supplies < 0.25 ? Ui.Danger : new Color("e8d35a")),
        };
        if (shield >= 0) bars.Add((shield, new Color("5ee0e6")));
        bars.Add((hot ? 1 : heat, hot ? Ui.Danger : heat >= 0.75 ? Ui.Rival : new Color("6b8cff")));
        const float width = 20, height = 2, gap = 1;
        for (var i = 0; i < bars.Count; i++)
        {
            var y = origin + new Vector2(0, i * (height + gap));
            DrawRect(new Rect2(y, new Vector2(width, height)), new Color(0.12f, 0.12f, 0.16f, 0.85f));
            DrawRect(new Rect2(y, new Vector2(width * (float)Math.Clamp(bars[i].Value, 0, 1), height)), bars[i].Color);
        }
    }

    /// <summary>Debug (F7): each computer-run fleet's job, as a faint line to its target and a tag.</summary>
    private void DrawMindJobs()
    {
        var w = Sim.World;
        foreach (var m in w.Minds)
        {
            var color = Ui.SideColor(m.Side);
            foreach (var job in m.Jobs)
            {
                if (w.FindFleet(job.FleetId) is not Fleet f || !_drawn.TryGetValue(f.Id, out var p) || !p.IsFinite) continue;
                var target = job.BodyId is int b && w.FindBody(b) is Body body ? body.Position
                    : job.EnemyFleetId is int e && w.FindFleet(e) is Fleet enemy ? enemy.Position : job.Point;
                var at = Camera.ToScreen(p);
                var to = Camera.ToScreen(target);
                if (at.DistanceTo(to) > 6) Dashed(at, to, new Color(color, 0.35f), 1, 8);
                DrawString(_font, at + new Vector2(12, 36), $"[{job.Kind}]", HorizontalAlignment.Left, -1, 11, new Color(Ui.Text, 0.75f));
            }
        }
    }

    private void DrawPlannerWaypoints()
    {
        if (PlannerWaypoints == null) return;
        for (var i = 0; i < PlannerWaypoints.Count; i++)
        {
            var wp = PlannerWaypoints[i];
            var at = Camera.ToScreen(wp.Point);
            DrawDiamond(at, 8, Ui.Player, wp.Stop);
            var label = $"{i + 1}" + (wp.Stop ? " stop" + (wp.WaitHours > 0 ? $", wait {wp.WaitHours:0} h" : "") : "")
                        + (wp.Speed is double sp ? $" · {sp:P0} speed" : "");
            DrawString(_font, at + new Vector2(12, -8), label, HorizontalAlignment.Left, -1, 13, Ui.Player);
        }
    }

    private void DrawDiamond(Vector2 at, float r, Color color, bool filled)
    {
        var pts = new[] { at + new Vector2(0, -r), at + new Vector2(r, 0), at + new Vector2(0, r), at + new Vector2(-r, 0), at + new Vector2(0, -r) };
        if (filled) this.FillPolygon(pts[..4], new Color(color, 0.6f));
        DrawPolyline(pts, color, 1.5f, true);
    }

    /// <summary>The planner waypoint under a screen point, if any.</summary>
    public int? HitTestWaypoint(Vector2 screen)
    {
        if (PlannerWaypoints == null) return null;
        for (var i = PlannerWaypoints.Count - 1; i >= 0; i--)
            if (Camera.ToScreen(PlannerWaypoints[i].Point).DistanceTo(screen) <= 12) return i;
        return null;
    }

    public static readonly Color SpeedUp = new("6be38a");
    public static readonly Color Braking = new("c48bff");

    /// <summary>Green where a burn is speeding the fleet up, violet where it is braking.</summary>
    private static Color BurnColor(FlightLeg leg, double hour) =>
        Vec2.Dot(leg.A - leg.Match, leg.RelativeVelocityAt(hour)) >= 0 ? SpeedUp : Braking;

    /// <summary>Waypoints of a flight not reached yet (older saves only have the points).</summary>
    private List<Vec2> AheadPoints(Flight flight) => flight.WaypointPlan.Count > 0
        ? flight.ChosenWaypointsAhead(DrawHour).Select(w => w.Point).ToList()
        : flight.Waypoints;

    /// <summary>Is the end of the route being planned, or else of the selected fleet's current route, under a screen point?</summary>
    public bool HitTestRouteEnd(Vector2 screen)
    {
        Vec2? end = Preview?.Flight?.Target;
        if (end == null && PlannerWaypoints == null && SelectedId is int id && Sim.World.FindFleet(id) is { Side: Side.Player, Flight: Flight f })
            end = f.Target;
        return end is Vec2 e && Camera.ToScreen(e).DistanceTo(screen) <= 12;
    }

    /// <summary>A not-yet-reached waypoint of the selected fleet's current route under a screen point.</summary>
    public int? HitTestFlightWaypoint(Vector2 screen)
    {
        if (SelectedId is not int id || Sim.World.FindFleet(id) is not { Side: Side.Player, Flight: Flight flight }) return null;
        if (flight.WaypointPlan.Count == 0) return null;
        var ahead = flight.ChosenWaypointsAhead(Sim.World.Hour).Select(w => w.Point).ToList();
        for (var i = ahead.Count - 1; i >= 0; i--)
            if (Camera.ToScreen(ahead[i]).DistanceTo(screen) <= 12) return i;
        return null;
    }

    /// <summary>Is this fleet drawn: yours, an enemy your side can see, or everything in debug view.</summary>
    public bool Shown(Fleet f)
    {
        if (RevealAll) return true;
        FreshStep();
        if (_shownMemo.TryGetValue(f.Id, out var shown)) return shown;
        return _shownMemo[f.Id] = Lagging ? ShownLagging(f) : f.Side == Side.Player || Sensors.Sees(Sim.World, Side.Player, f);
    }

    /// <summary>The engagement screen's overlay (null when it is closed).</summary>
    public EngagementInfo? Engagement { get; set; }

    /// <summary>
    /// Engagement screen: weapon reach around your fleet (solid) and around the enemy (dashed, what it
    /// could carry), both fleets' courses ahead if nothing changes, and where they pass closest.
    /// </summary>
    private void DrawEngagement()
    {
        if (Engagement is not EngagementInfo e) return;
        var w = Sim.World;
        var c = GameData.Combat;
        if (!_drawn.TryGetValue(e.Mine.Id, out var mineWorld)) mineWorld = e.Mine.Position;
        var me = Camera.ToScreen(mineWorld);
        var enemyWorld = _drawn.TryGetValue(e.EnemyId, out var ew) && Shown(w.FindFleet(e.EnemyId)!) ? ew : e.EnemyAt;
        var them = Camera.ToScreen(enemyWorld);
        var scale = (float)Camera.Scale;

        var view = new Rect2(Vector2.Zero, GetViewportRect().Size);
        // Labels go in the open middle of the screen, clear of the engagement panels.
        var open = new Rect2(350, 130, Math.Max(100, view.Size.X - 350 - 430), Math.Max(100, view.Size.Y - 130 - 280));
        foreach (var ring in EngagementRings.For(e))
        {
            var at = ring.AroundMine ? me : them;
            var r = (float)ring.Mm * scale;
            if (EngagementRings.Status(at, r, view) != RingStatus.Shown) continue;
            if (ring.Dashed) DrawDashes(at, r, new Color(ring.Color, 0.75f), ring.Width, Math.Clamp((int)(r * Mathf.Tau / 12), 48, 4000)); // dashes about 12 px long
            else
            {
                var lit = BattleReach == ring.Color;
                DrawArc(at, r, 0, Mathf.Tau, Math.Clamp((int)(r / 3), 96, 1024), new Color(ring.Color, lit ? 1f : 0.85f), lit ? ring.Width * 2.2f : ring.Width, true);
                if (lit) Disc(at, r, new Color(ring.Color, 0.08f));
                if (ring.Color == EngagementRings.Railguns) Disc(at, r, new Color(ring.Color, 0.06f)); // where your guns bite
            }
            if (EngagementRings.LabelPoint(at, r, open) is Vector2 lp)
            {
                var text = $"{ring.Label} {Format.Distance(ring.Mm)}";
                var width = _font.GetStringSize(text, HorizontalAlignment.Left, -1, 12).X;
                var x = Math.Min(lp.X + 4, open.End.X + 20 - width); // keep it clear of the right-hand panel
                DrawString(_font, new Vector2(x, lp.Y - 4), text, HorizontalAlignment.Left, -1, 12, ring.Color.Lightened(0.15f));
            }
        }

        DrawBattlePaths(e);
    }

    // Recent track of each enemy fleet you have seen: where it was each hour, and whether it was burning.
    private readonly Dictionary<int, List<(Vec2 At, bool Burn, long Tick)>> _tracks = new();
    private long _trackTick = -1;
    private const int TrackHours = 72;

    /// <summary>Once a game hour: note where each enemy fleet in sight is, and whether it is burning.</summary>
    private void RecordTracks()
    {
        var w = Sim.World;
        if (w.Tick == _trackTick) return;
        if (w.Tick < _trackTick) _tracks.Clear(); // a load went back in time
        _trackTick = w.Tick;
        foreach (var f in w.Fleets)
        {
            if (f.Side == Side.Player || !Sensors.Sees(w, Side.Player, f, seat: Lagging) || !f.Position.IsFinite) continue;
            if (!_tracks.TryGetValue(f.Id, out var list)) _tracks[f.Id] = list = new();
            list.Add((Lagging && News(f) is Sighting news ? news.Position : f.Position, f.Thrusting || f.Warm && w.Hour - f.LastBurnHour < 1.01, w.Tick));
        }
        foreach (var (id, list) in _tracks.ToList())
        {
            list.RemoveAll(p => w.Tick - p.Tick > TrackHours);
            if (list.Count == 0 || w.FindFleet(id) == null && Sensors.Find(w, Side.Player, id, seat: Lagging) == null) _tracks.Remove(id);
        }
    }

    /// <summary>
    /// Enemy tracks: where seen fleets have been over the last few days (bright and thick where they burned,
    /// faint where they coasted), a flame behind a fleet burning now, and its course ahead if it keeps going.
    /// </summary>
    private void DrawTracks()
    {
        var w = Sim.World;
        foreach (var (id, list) in _tracks)
        {
            if (RevealAll && w.FindFleet(id) is { Side: Side.Player }) continue;
            for (var i = 1; i < list.Count; i++)
            {
                if (list[i].Tick - list[i - 1].Tick > 1) continue; // out of sight in between
                var a = Camera.ToScreen(list[i - 1].At);
                var b = Camera.ToScreen(list[i].At);
                if (!Camera.OnScreen(a, 200) && !Camera.OnScreen(b, 200)) continue;
                var age = (float)(w.Tick - list[i].Tick) / TrackHours;
                var burn = list[i].Burn;
                DrawLine(a, b, burn ? new Color(1f, 0.6f, 0.2f, 0.95f - 0.6f * age) : new Color(Ui.Rival, 0.35f - 0.25f * age), burn ? 3f : 1f);
            }
        }
        foreach (var f in w.Fleets)
        {
            if (f.Side == Side.Player || !Shown(f) || !_drawn.TryGetValue(f.Id, out var world)) continue;
            var at = Camera.ToScreen(world);
            if (!Camera.OnScreen(at, 300)) continue;
            if (f.Velocity.Length > 1e-6)
            {
                // Its course for the next day if nothing changes.
                var ahead = Camera.ToScreen(world + f.Velocity * 24);
                Dashed(at, ahead, new Color(Ui.Rival, 0.4f), 1, 6);
            }
            if (Sensors.StateOf(f) == SignatureState.Burn && Graphics.Fancy)
            {
                // A plume out of the engines, and the ring that says it can be seen from far off.
                var facing = (float)(_shownFacing.TryGetValue(f.Id, out var sh) ? sh : f.Facing);
                AddPlume(at - new Vector2(Mathf.Cos(facing), Mathf.Sin(facing)) * 6, facing, 34, 10, 1f, f.Id);
                var pulse = 0.75f + 0.25f * Mathf.Sin((float)Time.GetTicksMsec() / 90f);
                DrawArc(at, 20 + 4 * pulse, 0, Mathf.Tau, 32, new Color(1f, 0.6f, 0.2f, 0.5f), 1.5f, true);
            }
            else if (Sensors.StateOf(f) == SignatureState.Burn)
            {
                // A flame out of the engines, opposite the way the thrust pushes.
                var facing = (float)(_shownFacing.TryGetValue(f.Id, out var sh) ? sh : f.Facing);
                var back = new Vector2(-Mathf.Cos(facing), -Mathf.Sin(facing));
                var pulse = 0.75f + 0.25f * Mathf.Sin((float)Time.GetTicksMsec() / 90f);
                DrawLine(at + back * 8, at + back * (30 * pulse), new Color(1f, 0.75f, 0.3f, 0.9f), 4f);
                DrawLine(at + back * 8, at + back * (18 * pulse), new Color(1f, 1f, 0.85f, 0.95f), 2f);
                DrawArc(at, 20 + 4 * pulse, 0, Mathf.Tau, 32, new Color(1f, 0.6f, 0.2f, 0.5f), 1.5f, true);
            }
        }
    }

    /// <summary>How long a lost fleet's course is guessed on the map; after that only a faint cross marks where it was.</summary>
    private const double GuessHours = 3 * 24;

    /// <summary>Enemy fleets out of sight: a faint mark where they were last seen, and a dashed guess of where they went.</summary>
    private void DrawLastSeen()
    {
        var w = Sim.World;
        foreach (var s in Sensors.Known(w, seat: Lagging))
        {
            if (s.SeenBy != Side.Player || s.Visible || s.Own) continue;
            if (RevealAll && w.FindFleet(s.FleetId) != null) continue;
            var at = Camera.ToScreen(s.Position);
            var guess = Camera.ToScreen(s.Guess(DrawHour));
            if (!Camera.OnScreen(at, 300) && !Camera.OnScreen(guess, 300)) continue;
            var tint = Ui.SideColor(s.Owner(w));
            if (DrawHour - s.Hour > GuessHours)
            {
                // Old news: a guess of where it went days ago means little (it has likely turned, joined another
                // fleet or gone home), so only a faint cross where it was, named when hovered or selected.
                var faint = new Color(tint, 0.25f);
                DrawLine(at + new Vector2(-4, -4), at + new Vector2(4, 4), faint, 1);
                DrawLine(at + new Vector2(-4, 4), at + new Vector2(4, -4), faint, 1);
                if (s.FleetId == SelectedId || s.FleetId == HoverId)
                {
                    Note(at, new Vector2(10, -6), $"{s.Name} ({Wording.Count(s.Ships, "ship")}): last seen {Format.Hours(Math.Max(0, DrawHour - s.Hour))} ago", 12, new Color(tint, 0.6f));
                    DrawArc(at, 12, 0, Mathf.Tau, 32, tint, 1.5f, true);
                }
                continue;
            }
            var color = new Color(tint, 0.45f);
            if (at.DistanceTo(guess) > 4) Dashed(at, guess, new Color(tint, 0.3f), 1, 5);
            DrawArc(at, 9, 0, Mathf.Tau, 20, color, 1.2f, true);
            DrawLine(at + new Vector2(-5, -5), at + new Vector2(5, 5), color, 1.2f);
            DrawLine(at + new Vector2(-5, 5), at + new Vector2(5, -5), color, 1.2f);
            var ago = Format.Hours(Math.Max(0, DrawHour - s.Hour));
            // Where it should be now if it kept its course: a hollow marker that moves along the track.
            var moving = at.DistanceTo(guess) > 4;
            // One faint pip per ship seen, under the marker.
            var mark = moving ? guess : at;
            for (var i = 0; i < Math.Min(s.Ships, 8); i++)
                DrawCircle(mark + new Vector2(-3.5f * (Math.Min(s.Ships, 8) - 1) + 7 * i, 14), 2.2f, new Color(tint, 0.6f));
            if (moving)
            {
                DrawDiamond(guess, 7, new Color(tint, 0.75f), false);
                Note(guess, new Vector2(s.FleetId == SelectedId ? 20 : 12, -8), $"{s.Name} ({Wording.Count(s.Ships, "ship")}): predicted, last seen {ago} ago", 12, new Color(tint, 0.75f));
            }
            else if (s.FleetId == SelectedId || s.FleetId == HoverId || Camera.Scale > 0.01)
                Note(at, new Vector2(s.FleetId == SelectedId ? 20 : 12, -8), $"{s.Name} ({Wording.Count(s.Ships, "ship")}): last seen {ago} ago", 12, color);
            if (s.FleetId == SelectedId) DrawArc(moving ? guess : at, 15, 0, Mathf.Tau, 32, tint, 1.5f, true);
        }
    }

    /// <summary>" · seen 4 min ago" on an enemy fleet when what you see of it is old (light lag), else "".</summary>
    private string AgeTag(Fleet f)
    {
        var age = Light.AgeHours(Sim.World, Side.Player, f.Id);
        return age > 1 / 60.0 && !double.IsInfinity(age) ? $" · seen {Format.Hours(age)} ago" : "";
    }

    /// <summary>" · 12 km/s" for a moving fleet in contact with an enemy (or selected), else "".</summary>
    private string SpeedTag(Fleet f)
    {
        var speed = f.Velocity.Length;
        if (speed < 1e-6) return f.Id == SelectedId || InContact(f) ? " · stopped" : "";
        return f.Id == SelectedId || InContact(f) || f.InFlight ? $" · {Format.Speed(speed)}" : "";
    }

    private bool InContact(Fleet f) =>
        Sim.World.Fleets.Any(o => o.Side != f.Side && Vec2.Distance(o.Position, f.Position) <= GameData.Combat.ContactRangeMm);

    /// <summary>Where the i-th ship of a zoomed-out fleet sits: the lead at the centre, the rest in a small V behind it.</summary>
    private static Vector2 ClusterOffset(int i, float heading)
    {
        if (i == 0) return Vector2.Zero;
        var row = (i + 1) / 2;
        var side = i % 2 == 1 ? -1 : 1;
        return new Vector2(-9 * row, side * 7 * row).Rotated(heading);
    }

    /// <summary>Zoomed in close: ships are drawn from the approved drawings instead of icons.</summary>
    private bool CloseUp => Fleets.FormationSpacing * Camera.Scale >= 90;

    private void DrawShipOrBlip(Vector2 at, Ship s, Color color, float heading, bool known)
    {
        // A crippled ship tumbles slowly.
        var shown = s.Crippled ? heading + Tumble(s.Id) : heading;
        if (CloseUp && DrawShipDrawing(at, s, shown, known)) return;
        if (known)
        {
            if (Sim.World.FleetOf(s) is { Thrusting: true } fleet && EnginesLit(s)) IconPlume(at, s, heading, fleet);
            DrawHeatGlow(at, s, 9f);
            DrawShipIcon(at, s, color, shown);
            return;
        }
        DrawCircle(at, 4, color);
        DrawArc(at, 4, 0, Mathf.Tau, 12, color.Darkened(0.5f), 1, true);
    }

    /// <summary>
    /// A ship from its approved drawing, nose along its heading. Sizes keep the real lengths in step
    /// (a cruiser is about 2.4 frigates long), scaled up with the zoom so the formation stays readable.
    /// Rival ships are only drawn in full once a close look tells their fittings; until then, a dark
    /// outline. Damage shows on the drawing: darker when hurt, a red mark for a part knocked out, a glow
    /// when overheated, a brighter plume while burning.
    /// </summary>
    private bool DrawShipDrawing(Vector2 at, Ship s, float heading, bool known)
    {
        if (!GameData.ShipClasses.TryGetValue(s.ClassId, out var cls)) return false;
        var art = ShipArt.For(cls, Races.Of(Sim.World, s.Side).Id);
        if (Art.Texture("Ships", art) is not Texture2D tex) return false;
        var spacingPx = (float)(Fleets.FormationSpacing * Camera.Scale);
        var hullPx = Mathf.Clamp(spacingPx * 0.75f * (float)(cls.LengthM / 260.0), 10f, 900f);
        var width = hullPx / ShipArt.HullShare(art);
        var height = width * tex.GetHeight() / tex.GetWidth();
        var share = (float)Math.Clamp(s.Armour / Tech.MaxArmour(Sim.World, s), 0, 1);
        var tint = !known ? new Color(0.18f, 0.21f, 0.27f, 0.9f)
            : s.Crippled ? new Color(0.3f, 0.29f, 0.3f)
            : s.Side == Side.Player ? Colors.White.Lerp(new Color(0.45f, 0.45f, 0.5f), (1 - share) * 0.6f)
            : new Color(1f, 0.88f, 0.75f).Lerp(new Color(0.45f, 0.4f, 0.35f), (1 - share) * 0.6f);
        var fleet = Sim.World.FleetOf(s);
        var fancy = Graphics.Fancy;
        if (known && fancy)
        {
            if (fleet is { Thrusting: true } && EnginesLit(s))
            {
                var burn = BurnLevel(fleet);
                var stern = at - new Vector2(Mathf.Cos(heading), Mathf.Sin(heading)) * (hullPx * 0.5f);
                AddPlume(stern, heading, hullPx * (0.45f + 1.3f * burn), Mathf.Max(6f, hullPx * (0.16f + 0.08f * burn)), burn, s.Id);
            }
            DrawHeatGlow(at, s, hullPx * 0.45f);
        }
        DrawSetTransform(at, heading, Vector2.One);
        if (known && !fancy && fleet is { Thrusting: true } && EnginesLit(s))
        {
            // A burn: a bright plume behind the engine bell.
            var stern = -hullPx / 2;
            for (var i = 3; i >= 1; i--)
                DrawCircle(new Vector2(stern - hullPx * 0.12f * i, 0), hullPx * 0.05f * (4 - i), new Color(0.75f, 0.92f, 1f, 0.12f * i));
        }
        if (known && !fancy && s.Overheated) DrawCircle(Vector2.Zero, hullPx * 0.45f, new Color(1f, 0.5f, 0.2f, 0.18f));
        DrawTextureRect(tex, new Rect2(-(width - hullPx) - hullPx / 2, -height / 2, width, height), false, tint);
        if (known)
        {
            DrawShipDamage(s, hullPx, height);
            if (!s.Crippled) DrawRunningLights(hullPx, height, s.Id);
        }
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        return true;
    }

    private void DrawShipIcon(Vector2 at, Ship s, Color color, float heading)
    {
        // Damaged ships darken; a ship with a part knocked out gets a red mark.
        var share = (float)(s.Armour / Fitting.Spec(s).Armour);
        color = color.Lerp(new Color(0.35f, 0.35f, 0.4f), Math.Clamp(1 - share, 0, 1) * 0.7f);
        if (s.Disabled != null) DrawCircle(at + new Vector2(0, -10), 2.5f, Ui.Danger);
        var shape = ShipIcons.For(GameData.ShipClasses.TryGetValue(s.ClassId, out var cls) ? cls.Icon : "frigate");
        // A crippled ship fades and gets a cross.
        if (s.Crippled) color = new Color(color.Darkened(0.3f), 0.45f);
        // Same shape per class for every race; the race shows in the fill (board 28): humans solid, the Hive
        // rounded and swollen with a dark centre, the Lattice a hollow frame with a bright core. The colour stays the side's.
        var race = Races.Of(Sim.World, s.Side).Id;
        var swell = race == Races.Hive ? 1.15f : 1f;
        var pts = new Vector2[shape.Length];
        for (var i = 0; i < shape.Length; i++) pts[i] = at + (shape[i] * swell).Rotated(heading);
        var outline = new Vector2[pts.Length + 1];
        pts.CopyTo(outline, 0);
        outline[^1] = pts[0];
        if (race == Races.Lattice)
        {
            this.FillPolygon(pts, new Color(0.043f, 0.059f, 0.082f, color.A));
            DrawPolyline(outline, color, 1.2f, true);
            DrawCircle(at, 1.6f, color);
        }
        else if (race == Races.Hive)
        {
            this.FillPolygon(pts, color);
            DrawPolyline(outline, color.Darkened(0.55f), 2.4f, true);
            DrawCircle(at, 1.5f, color.Darkened(0.7f));
        }
        else
        {
            this.FillPolygon(pts, color);
            DrawPolyline(outline, color.Darkened(0.5f), 1, true);
        }
        if (s.Crippled) DrawCross(at, 7, Ui.Danger, 1.6f);
    }

    /// <summary>
    /// A flight's path: bright where the engines burn, faint where it coasts, a ring where it ends and
    /// (for a planet) a faint ghost of where the planet will be by then.
    /// </summary>
    private void DrawRoute(Fleet f, Flight? flight, bool preview, bool ok = true)
    {
        if (flight == null || flight.Legs.Count == 0) return;
        var baseColor = !ok ? Ui.Danger : Ui.SideColor(f.Side);
        var alpha = preview ? 0.9f : f.Id == SelectedId ? 0.6f : 0.35f;
        var now = DrawHour;
        if (!flight.Started && _drawn.TryGetValue(f.Id, out var here))
        {
            // Still waiting to leave: a dotted line from here to the departure point.
            Dashed(Camera.ToScreen(here), Camera.ToScreen(flight.Legs[0].P0), new Color(baseColor, alpha * 0.6f), 1, 3);
        }
        foreach (var leg in flight.Legs)
        {
            if (leg.End <= now) continue;
            var from = Math.Max(leg.Start, now);
            const int n = 24;
            var pts = new Vector2[n + 1];
            for (var i = 0; i <= n; i++) pts[i] = Camera.ToScreen(leg.PositionAt(from + (leg.End - from) * i / n));
            if (!leg.IsBurn)
            {
                DrawPolyline(pts, new Color(baseColor, alpha * 0.55f), 1.2f, true);
                continue;
            }
            // Your own routes show what the engines do: speeding up or braking (a turn brakes, then speeds up).
            var colored = ok && f.Side == Side.Player;
            var colors = new Color[n];
            for (var i = 0; i < n; i++)
                colors[i] = colored ? BurnColor(leg, from + (leg.End - from) * (i + 0.5) / n) : baseColor;
            var startAt = 0;
            for (var i = 1; i <= n; i++)
            {
                if (i < n && colors[i] == colors[startAt]) continue;
                DrawPolyline(pts[startAt..(i + 1)], new Color(colors[startAt], alpha), 2.5f, true);
                startAt = i;
            }
            // Burns are short next to the coasts: zoomed out, mark each with a dot so it can still be seen.
            if (pts[0].DistanceTo(pts[n]) < 10) DrawCircle(pts[n / 2], 3.5f, new Color(colors[n / 2], Math.Min(1f, alpha + 0.2f)));
        }
        var end = Camera.ToScreen(flight.Target);
        DrawArc(end, 5, 0, Mathf.Tau, 16, new Color(baseColor, alpha), 1.2f, true);
        if (!preview)
        {
            var ahead = AheadPoints(flight);
            var stops = flight.WaypointPlan.Count > 0 ? flight.ChosenWaypointsAhead(DrawHour).Select(w => w.Stop).ToList() : null;
            var mine = f.Id == SelectedId && f.Side == Side.Player && PlannerWaypoints == null;
            for (var i = 0; i < ahead.Count; i++)
            {
                var at = Camera.ToScreen(ahead[i]);
                DrawDiamond(at, mine ? 7 : 5, new Color(baseColor, mine ? 0.9f : alpha), stops?[i] == true);
                if (mine) DrawString(_font, at + new Vector2(10, -6), $"{i + 1}", HorizontalAlignment.Left, -1, 12, new Color(baseColor, 0.9f));
            }
            if (mine && ahead.Count > 0)
                Note(Camera.ToScreen(ahead[^1]), new Vector2(10, 10), "drag to change", 11, new Color(baseColor, 0.6f));
        }
        if (flight.Arrival == ArrivalStyle.FastPass)
        {
            // Carries on past the target.
            var last = flight.Legs[^1];
            var v = last.VelocityAt(last.End);
            if (v.Length > 1e-9)
                Dashed(end, Camera.ToScreen(flight.Target + v * 24 * 3), new Color(baseColor, alpha * 0.4f), 1, 6);
        }
        if (flight.FlybyBodyId is int flybyId && flight.FlybyHour > DrawHour && Sim.World.FindBody(flybyId) is Body swing)
        {
            // The slingshot: where the planet will be at the swing, and the swing point.
            var at = Camera.ToScreen(flight.FlybyPoint);
            var planetThen = Camera.ToScreen(FlightPlanner.PredictBody(Sim.World, swing, flight.FlybyHour));
            DrawArc(planetThen, (float)ScreenRadius(swing) + 3, 0, Mathf.Tau, 24, new Color(baseColor, alpha * 0.5f), 1, true);
            DrawArc(at, 6, 0, Mathf.Tau, 12, new Color(baseColor, Math.Min(1f, alpha + 0.2f)), 1.5f, true);
            Note(at, new Vector2(9, 14), $"swing past {swing.Name}", 11, new Color(baseColor, 0.8f));
        }
        if (flight.TargetBodyId is int bodyId && Sim.World.FindBody(bodyId) is Body body)
        {
            var ghost = Camera.ToScreen(FlightPlanner.PredictBody(Sim.World, body, flight.ArriveHour));
            DrawArc(ghost, (float)ScreenRadius(body) + 3, 0, Mathf.Tau, 24, new Color(baseColor, alpha * 0.5f), 1, true);
        }
        // Time and distance still to go, on every route of yours (in full on the selected one).
        var left = Math.Max(0, flight.ArriveHour - now);
        var togo = RemainingLength(flight, now);
        var short_ = $"{Format.Hours(left)} · {Format.Distance(togo)} to go";
        if (preview || f.Id == SelectedId)
            Note(end, new Vector2(8, 16), $"{GameTime.Format((long)flight.ArriveHour)} · {short_}", 12, new Color(baseColor, alpha), true);
        else if ((f.Side == Side.Player || RevealAll) && (!_drawn.TryGetValue(f.Id, out var fleetAt) || FleetSpot(f, fleetAt).DistanceTo(end) > 50)) // a route too short to see on screen needs no words
            Note(end, new Vector2(8, 16), short_, 11, new Color(baseColor, alpha * 0.9f));
    }

    /// <summary>Length of the path still ahead (Mm), sampled along each leg.</summary>
    private static double RemainingLength(Flight flight, double now)
    {
        double total = 0;
        foreach (var leg in flight.Legs)
        {
            if (leg.End <= now) continue;
            var from = Math.Max(leg.Start, now);
            const int n = 12;
            var prev = leg.PositionAt(from);
            for (var i = 1; i <= n; i++)
            {
                var p = leg.PositionAt(from + (leg.End - from) * i / n);
                total += Vec2.Distance(prev, p);
                prev = p;
            }
        }
        return total;
    }

    /// <summary>Orders given while paused only reach the simulation on its next tick; show them now anyway.</summary>
    private IEnumerable<(Fleet, Flight)> PendingFlights()
    {
        // Several orders to one fleet while paused: only the last one counts, so only it is drawn.
        var last = new Dictionary<int, GameCommand>();
        foreach (var c in Sim.PendingCommands)
            if (c is PlanFlightCommand pf) last[pf.FleetId] = c;
            else if (c is SendAheadCommand sa) last[sa.FleetId] = c;
        foreach (var c in last.Values)
        {
            var (fleetId, request) = c switch
            {
                PlanFlightCommand pf => (pf.FleetId, pf.Request),
                SendAheadCommand sa => (sa.FleetId, sa.Request),
                _ => (0, (FlightRequest?)null),
            };
            if (request != null && Sim.World.FindFleet(fleetId) is Fleet f
                && FlightPlanner.Plan(Sim.World, f, request) is { Ok: true, Flight: Flight flight })
                yield return (f, flight);
        }
    }

    /// <summary>The fleet or body under a screen point, fleets first. Clicking any ship picks its fleet.</summary>
    public int? HitTest(Vector2 screen)
    {
        int? best = null;
        var bestD = 14f;
        foreach (var s in Sim.World.Ships)
        {
            if (Sim.World.FleetOf(s) is not Fleet owner || !Shown(owner)) continue;
            if (!_drawn.TryGetValue(s.FleetId, out var fp) || !fp.IsFinite) continue;
            var p = ShipsApart && _drawn.TryGetValue(s.Id, out var sp) ? sp : fp;
            var d = (ShipsApart ? Camera.ToScreen(p) : FleetSpot(owner, p)).DistanceTo(screen);
            if (d < bestD) { bestD = d; best = s.FleetId; }
        }
        foreach (var sight in Sensors.Known(Sim.World, seat: Lagging))
        {
            if (sight.SeenBy != Side.Player || sight.Visible || sight.Own) continue;
            var d = Math.Min(Camera.ToScreen(sight.Position).DistanceTo(screen), Camera.ToScreen(sight.Guess(DrawHour)).DistanceTo(screen));
            if (d < bestD) { bestD = d; best = sight.FleetId; }
        }
        return best ?? HitTestBody(screen);
    }

    /// <summary>The single ship under a screen point, only when zoomed in far enough that ships are drawn apart.</summary>
    public int? HitTestShip(Vector2 screen)
    {
        if (!ShipsApart) return null;
        int? best = null;
        var bestD = 14f;
        foreach (var s in Sim.World.Ships)
        {
            if (Sim.World.FleetOf(s) is not Fleet owner || !Shown(owner)) continue;
            if (!_drawn.TryGetValue(s.Id, out var sp) || !sp.IsFinite) continue;
            var d = Camera.ToScreen(sp).DistanceTo(screen);
            if (d < bestD) { bestD = d; best = s.Id; }
        }
        return best;
    }

    /// <summary>The body under a screen point (the smallest, so a moon wins over its planet).</summary>
    public int? HitTestBody(Vector2 screen)
    {
        int? best = null;
        var bestBody = double.MaxValue;
        foreach (var b in Sim.World.Bodies)
        {
            if (!IsVisible(b)) continue;
            var d = Camera.ToScreen(_drawn[b.Id]).DistanceTo(screen);
            var r = ScreenRadius(b) + 6;
            if (d <= r && r < bestBody) { bestBody = r; best = b.Id; }
        }
        return best;
    }
}

/// <summary>Ship icon shapes, pointing right (+x), about 20 px long.</summary>
public static class ShipIcons
{
    private static readonly Vector2[] Frigate = { new(9, 0), new(-6, 6), new(-3, 0), new(-6, -6) };
    private static readonly Vector2[] Destroyer = { new(11, 0), new(3, 4.5f), new(-9, 4.5f), new(-6, 0), new(-9, -4.5f), new(3, -4.5f) };

    private static readonly Vector2[] Escort = { new(7, 0), new(-5, 4.5f), new(-3, 0), new(-5, -4.5f) };
    private static readonly Vector2[] Cruiser = { new(14, 0), new(6, 5.5f), new(-11, 5.5f), new(-8, 0), new(-11, -5.5f), new(6, -5.5f) };
    private static readonly Vector2[] Hauler = { new(9, 0), new(6, 4), new(-9, 4), new(-9, -4), new(6, -4) };

    /// <summary>A sail ship: a wide square sail across a thin hull.</summary>
    private static readonly Vector2[] Sail = { new(9, 0), new(3, 1.5f), new(3, 8), new(0, 8), new(0, 1.5f), new(-8, 1.5f), new(-8, -1.5f), new(0, -1.5f), new(0, -8), new(3, -8), new(3, -1.5f) };

    public static Vector2[] For(string icon) => icon switch
    {
        "destroyer" => Destroyer,
        "escort" => Escort,
        "cruiser" => Cruiser,
        "tanker" or "freighter" => Hauler,
        "sail" => Sail,
        _ => Frigate,
    };
}

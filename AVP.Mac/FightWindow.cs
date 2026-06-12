using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using System.Runtime.InteropServices;

namespace AvpMac;

/// <summary>
/// Full-width, click-through, transparent overlay anchored to the bottom of
/// the screen (above the Dock). Runs the same Alien vs Predator choreography
/// as the Windows FightOverlay: walk-in under the AVP title card, a centered
/// brawl, a random finisher (inner-jaw headbite or shoulder-laser), the
/// victory roar and the corpse drag off-screen.
/// </summary>
public sealed class FightWindow : Window
{
    private readonly FightView _view;

    public event EventHandler? FightFinished;

    public FightWindow(TimeSpan duration)
    {
        var screen = Screens.Primary!;
        double scaling = screen.Scaling;
        double screenW = screen.Bounds.Width / scaling;
        double workBottom = screen.WorkingArea.Bottom / scaling;
        double screenLeft = screen.Bounds.X / scaling;

        _view = new FightView(duration, screenW);
        _view.Finished += (_, _) =>
        {
            FightFinished?.Invoke(this, EventArgs.Empty);
            Close();
        };

        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Topmost = true;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Content = _view;
        Width = screenW;
        Height = _view.FormHeight;
        Position = new PixelPoint(
            (int)(screenLeft * scaling),
            (int)((workBottom - _view.FormHeight) * scaling));

        Opened += (_, _) => MakeClickThrough();
    }

    public void Abort()
    {
        _view.Stop();
        Music.Stop();
        Close();
    }

    // ---------- macOS click-through (NSWindow.ignoresMouseEvents) ----------

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static extern nint SelRegisterName(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void ObjcMsgSendBool(nint receiver, nint selector, bool arg);

    private void MakeClickThrough()
    {
        if (!OperatingSystem.IsMacOS()) return;
        try
        {
            var handle = TryGetPlatformHandle();
            if (handle != null && handle.Handle != 0)
                ObjcMsgSendBool(handle.Handle, SelRegisterName("setIgnoresMouseEvents:"), true);
        }
        catch
        {
            // worst case the overlay eats clicks for its duration
        }
    }
}

/// <summary>The fight simulation + renderer (port of the Windows overlay).</summary>
public sealed class FightView : Control
{
    private const int TickMs = 60;

    private enum Phase { WalkIn, Fight, Finisher, Death, Roar, Drag, Done }
    private enum Kill { Headbite, Plasma }

    private sealed class Fighter
    {
        public required Sprites.CharacterSprites Art;
        public double X, TargetX, PrevX;
        public int WalkPhase;
        public double YOff;
        public int Dir;
        public int AttackTicks, AttackTotal;
        public int FlashTicks;
        public bool Dead;
        public double DeadTilt;
        public double LeanAngle;
        public bool DragPose;
        public Color BloodColor;

        public Sprites.Frame Current()
        {
            if (Dead) return Art.Dead;
            if (DragPose && Art.Drag.Length > 0)
                return Art.Drag[(WalkPhase / 4) % Art.Drag.Length];
            if (AttackTicks > 0)
            {
                int idx = AttackTicks > 1000 || AttackTotal <= 0
                    ? Art.Attack.Length - 1
                    : Math.Min(Art.Attack.Length - 1,
                        (AttackTotal - AttackTicks) * Art.Attack.Length / AttackTotal);
                return Art.Attack[idx];
            }
            return Art.Walk[(WalkPhase / 2) % Art.Walk.Length];
        }

        public void StartAttack(int ticks) { AttackTicks = ticks; AttackTotal = ticks; }
    }

    private struct Particle { public double X, Y, Vx, Vy; public int Life, Size; public Color Color; }
    private enum FxKind { Star, Ring, Dust, BigStar }
    private struct Impact { public double X, Y; public int Dir, Age; public FxKind Kind; }
    private struct PendingHit { public Fighter Attacker, Victim; public int AtTick; }

    private static readonly Color[] ExplosionColors =
    {
        Color.FromRgb(255, 230, 120), Color.FromRgb(255, 140, 50),
        Color.FromRgb(140, 220, 255), Colors.White,
    };

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(TickMs) };
    private readonly Random _rng = new();
    private readonly Fighter _alien, _pred;
    private readonly List<Particle> _particles = new();
    private readonly List<Impact> _impacts = new();
    private readonly List<PendingHit> _pendingHits = new();
    private int _shakeTicks, _shakeAmp;

    private readonly double _scale;
    private readonly double _floorY;
    private readonly double _screenW;
    private readonly int _totalTicks;
    private int _tick, _deathAtTick;
    private Phase _phase = Phase.WalkIn;
    private int _phaseTick, _nextActionAt;
    private Fighter? _winner, _loser;
    private int _dragExitDir;
    private readonly double _walkSpeed, _dragSpeed;
    private readonly Bitmap? _logo;
    private int _fightStartTick = -1;

    private Kill _kill;
    private int _finStage, _stageTick;
    private double _jawProgress;

    private const int LaserSightUntil = 16, LaserBeamAt = 16, LaserKillAt = 18, LaserBeamUntil = 26;

    public double FormHeight { get; }

    public event EventHandler? Finished;

    public FightView(TimeSpan duration, double screenW)
    {
        _screenW = screenW;
        // sprites are drawn at _scale logical px per map unit
        _scale = Math.Max(2.0, Math.Round(screenW / 960.0));
        _alien = new Fighter
        {
            Art = Sprites.BuildAlien(),
            Dir = +1,
            BloodColor = Color.FromRgb(190, 230, 60),
        };
        _pred = new Fighter
        {
            Art = Sprites.BuildPredator(),
            Dir = -1,
            BloodColor = Color.FromRgb(80, 255, 120),
        };

        double maxH = Math.Max(
            Math.Max(_alien.Art.Walk.Max(f => f.H), _alien.Art.Attack.Max(f => f.H)),
            Math.Max(_pred.Art.Walk.Max(f => f.H), _pred.Art.Drag.Max(f => f.H)))
            * _scale / Sprites.MapScale;
        FormHeight = maxH + 30 * _scale;
        _floorY = FormHeight;
        _walkSpeed = 2.4 * _scale;
        _dragSpeed = 1.4 * _scale;

        _alien.X = -W(_alien);
        _pred.X = _screenW;
        _alien.TargetX = _alien.PrevX = _alien.X;
        _pred.TargetX = _pred.PrevX = _pred.X;

        _totalTicks = (int)(duration.TotalMilliseconds / TickMs);
        int dragTicks = (int)((_screenW / 2 + 400) / _dragSpeed) + 40;
        _deathAtTick = Math.Max(_totalTicks / 4, _totalTicks - dragTicks - 11000 / TickMs);
        _nextActionAt = 10;

        string logoPath = Path.Combine(AppContext.BaseDirectory, "assets", "Logo.png");
        if (File.Exists(logoPath)) _logo = new Bitmap(logoPath);

        Music.Start();
        Log.Write($"overlay created: screenW={_screenW:F0}, h={FormHeight:F0}, scale={_scale}, ticks={_totalTicks}");
        _timer.Tick += (_, _) => Step();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    // ---------- helpers ----------

    private double W(Fighter f) => f.Current().W * _scale / Sprites.MapScale;
    private double H(Fighter f) => f.Current().H * _scale / Sprites.MapScale;

    private Point MapAnchor(Fighter f, Point mapPt)
    {
        double u = _scale; // logical px per map unit
        double ax = f.Dir > 0 ? mapPt.X * u : W(f) - mapPt.X * u;
        var p = new Point(f.X + ax, _floorY - H(f) + f.YOff + mapPt.Y * u);
        if (f.LeanAngle != 0 && !f.Dead)
        {
            double cx = f.X + W(f) / 2, cy = _floorY + f.YOff;
            double rad = f.LeanAngle * Math.PI / 180;
            double dx = p.X - cx, dy = p.Y - cy;
            p = new Point(cx + dx * Math.Cos(rad) - dy * Math.Sin(rad),
                          cy + dx * Math.Sin(rad) + dy * Math.Cos(rad));
        }
        return p;
    }

    // ---------- simulation (ported 1:1 from the Windows overlay) ----------

    private void Step()
    {
        _tick++;
        _phaseTick++;
        if (_tick == 1) Log.Write("overlay first tick");
        if (_tick % 200 == 0) Log.Write($"overlay tick {_tick}, phase {_phase}");

        switch (_phase)
        {
            case Phase.WalkIn: StepWalkIn(); break;
            case Phase.Fight: StepFight(); break;
            case Phase.Finisher: StepFinisher(); break;
            case Phase.Death: StepDeath(); break;
            case Phase.Roar: StepRoar(); break;
            case Phase.Drag: StepDrag(); break;
            case Phase.Done: return;
        }

        if (_tick % 16 == 0) Music.Tick();
        if (_phase == Phase.Drag && _winner != null)
        {
            double span = _screenW / 2 + 400;
            double gone = _dragExitDir > 0
                ? _winner.X - _screenW / 2
                : _screenW / 2 - (_winner.X + W(_winner));
            Music.Fade((float)(1 - Math.Clamp(gone / span, 0, 1)));
        }

        for (int i = _pendingHits.Count - 1; i >= 0; i--)
        {
            if (_pendingHits[i].AtTick > _tick) continue;
            var hit = _pendingHits[i];
            _pendingHits.RemoveAt(i);
            ResolveHit(hit.Attacker, hit.Victim);
        }

        foreach (var f in new[] { _alien, _pred })
        {
            if (!f.Dead && Math.Abs(f.TargetX - f.X) > 0.5)
                f.X += Math.Sign(f.TargetX - f.X) * Math.Min(_walkSpeed, Math.Abs(f.TargetX - f.X));
            if (Math.Abs(f.X - f.PrevX) > 0.3) f.WalkPhase++;
            f.PrevX = f.X;
        }

        StepParticles();
        if (_alien.AttackTicks > 0) _alien.AttackTicks--;
        if (_pred.AttackTicks > 0) _pred.AttackTicks--;
        if (_alien.FlashTicks > 0) _alien.FlashTicks--;
        if (_pred.FlashTicks > 0) _pred.FlashTicks--;
        foreach (var f in new[] { _alien, _pred })
        {
            if (f == _alien && _phase == Phase.Finisher && _kill == Kill.Headbite) continue;
            if (!f.Dead && f.LeanAngle != 0)
                f.LeanAngle = Math.Abs(f.LeanAngle) < 1.5 ? 0 : f.LeanAngle * 0.72;
        }
        if (_shakeTicks > 0 && --_shakeTicks == 0) _shakeAmp = 0;

        InvalidateVisual();
    }

    private void SetPhase(Phase p) { _phase = p; _phaseTick = 0; }

    private void FaceEachOther()
    {
        _alien.Dir = _alien.X + W(_alien) / 2 < _pred.X + W(_pred) / 2 ? +1 : -1;
        _pred.Dir = -_alien.Dir;
    }

    private void StepWalkIn()
    {
        double gapTarget = 30 * _scale;
        double meetL = _screenW / 2 - gapTarget / 2 - W(_alien);
        double meetR = _screenW / 2 + gapTarget / 2;
        _alien.TargetX = meetL;
        _pred.TargetX = meetR;
        if (_alien.X >= meetL - 1 && _pred.X <= meetR + 1)
        {
            SetPhase(Phase.Fight);
            _fightStartTick = _tick;
            _nextActionAt = _tick + 6;
        }
        if (_tick >= _deathAtTick) BeginFinisher();
    }

    private void StepFight()
    {
        if (_tick >= _deathAtTick) { BeginFinisher(); return; }
        if (_alien.AttackTicks == 0 && _pred.AttackTicks == 0) FaceEachOther();
        foreach (var f in new[] { _alien, _pred })
            if (f.YOff < 0) f.YOff = Math.Min(0, f.YOff + 3.5 * _scale);

        if (_tick < _nextActionAt) return;
        _nextActionAt = _tick + _rng.Next(6, 16);

        double gap = Gap();
        double strikeRange = 16 * _scale;
        if (gap > strikeRange) { Approach(); return; }

        switch (_rng.Next(10))
        {
            case <= 3: Attack(_alien, _pred, pounce: _rng.Next(3) == 0); break;
            case <= 6: Attack(_pred, _alien, pounce: false); break;
            case 7:
                Attack(_alien, _pred, pounce: false);
                Attack(_pred, _alien, pounce: false);
                break;
            default: Separate(); break;
        }
    }

    private double Gap()
    {
        double aR = _alien.X + W(_alien);
        return _alien.X < _pred.X ? _pred.X - aR : _alien.X - (_pred.X + W(_pred));
    }

    private void Approach()
    {
        double step = _rng.Next(3, 8) * _scale;
        _alien.TargetX = _alien.X + step * _alien.Dir;
        _pred.TargetX = _pred.X + step * _pred.Dir;
        KeepOnStage(0.30);
    }

    private void Separate()
    {
        double step = _rng.Next(4, 10) * _scale;
        _alien.TargetX = _alien.X - step * _alien.Dir;
        _pred.TargetX = _pred.X - step * _pred.Dir;
        KeepOnStage(0.30);
    }

    private static void Snap(Fighter f) => f.TargetX = f.X;

    private void KeepOnStage(double margin)
    {
        double lo = _screenW * margin, hi = _screenW * (1 - margin);
        _alien.X = Math.Clamp(_alien.X, lo, hi - W(_alien));
        _pred.X = Math.Clamp(_pred.X, lo, hi - W(_pred));
        _alien.TargetX = Math.Clamp(_alien.TargetX, lo, hi - W(_alien));
        _pred.TargetX = Math.Clamp(_pred.TargetX, lo, hi - W(_pred));
    }

    private void Attack(Fighter attacker, Fighter victim, bool pounce)
    {
        attacker.StartAttack(12);
        double lunge = Math.Min(Gap() + 4 * _scale, 22 * _scale);
        double maxX = victim.X + W(victim) / 2 - W(attacker) / 2 - 6 * _scale * attacker.Dir;
        if (lunge > 0)
        {
            attacker.X += lunge * attacker.Dir;
            attacker.X = attacker.Dir > 0 ? Math.Min(attacker.X, maxX) : Math.Max(attacker.X, maxX);
        }
        if (pounce) attacker.YOff = -14 * _scale;
        Snap(attacker);
        KeepOnStage(0.30);
        _pendingHits.Add(new PendingHit { Attacker = attacker, Victim = victim, AtTick = _tick + 8 });
    }

    private void ResolveHit(Fighter attacker, Fighter victim)
    {
        if (victim.Dead || attacker.Dead) return;
        victim.FlashTicks = 5;
        victim.X += 5 * _scale * attacker.Dir;
        victim.LeanAngle = 14 * attacker.Dir;
        Snap(victim);
        KeepOnStage(0.30);

        double hitX = attacker.Dir > 0 ? attacker.X + W(attacker) - 4 * _scale : attacker.X + 4 * _scale;
        double hitY = _floorY - H(victim) * 0.55;

        AddImpact(hitX, hitY, attacker.Dir, FxKind.Star);
        if (_rng.Next(3) == 0) AddImpact(hitX, hitY, attacker.Dir, FxKind.Ring);
        AddImpact(victim.X + W(victim) / 2, _floorY - 2 * _scale, attacker.Dir, FxKind.Dust);
        SpawnBurst(hitX, hitY, _rng.Next(14, 30), attacker.Dir, victim.BloodColor);
        SoundFx.Play(_rng.Next(3) switch
        {
            0 => victim == _alien ? "pain_alien" : "pain_pred",
            1 => "hit1",
            _ => "hit2",
        });
        Shake(2);
    }

    private void AddImpact(double x, double y, int dir, FxKind kind) =>
        _impacts.Add(new Impact { X = x, Y = y, Dir = dir, Age = 0, Kind = kind });

    private void Shake(int amp)
    {
        _shakeAmp = Math.Max(_shakeAmp, amp);
        _shakeTicks = Math.Max(_shakeTicks, 4);
    }

    private void SpawnBurst(double x, double y, int n, int dir, params Color[] colors)
    {
        for (int i = 0; i < n; i++)
        {
            _particles.Add(new Particle
            {
                X = x, Y = y,
                Vx = (_rng.NextDouble() * 5.5 - 1.3) * _scale * dir,
                Vy = (-_rng.NextDouble() * 5.5 - 1.5) * _scale,
                Life = _rng.Next(14, 36),
                Size = _rng.Next((int)_scale, (int)(2.8 * _scale) + 1),
                Color = colors[_rng.Next(colors.Length)],
            });
        }
    }

    private void BeginFinisher()
    {
        _pendingHits.Clear();
        bool alienWins = _rng.Next(2) == 0;
        _winner = alienWins ? _alien : _pred;
        _loser = alienWins ? _pred : _alien;
        _kill = alienWins ? Kill.Headbite : Kill.Plasma;
        _finStage = 0;
        _stageTick = 0;
        _jawProgress = 0;
        SetPhase(Phase.Finisher);
    }

    private void StepFinisher()
    {
        FaceEachOther();
        if (_finStage == 0)
        {
            bool ready;
            if (_kill == Kill.Headbite)
            {
                double gap = Gap();
                if (gap > 2 * _scale) _alien.X += Math.Min(_walkSpeed, gap - 2 * _scale) * _alien.Dir;
                ready = Gap() <= 2 * _scale;
            }
            else
            {
                double gap = Gap();
                if (gap < 42 * _scale)
                {
                    _pred.X -= _walkSpeed * _pred.Dir;
                    _alien.X += 0.4 * _scale * _alien.Dir;
                }
                KeepOnStage(0.13);
                ready = Gap() >= 42 * _scale;
            }
            Snap(_alien);
            Snap(_pred);
            if (ready || _phaseTick > 90)
            {
                _finStage = 1;
                _stageTick = 0;
                if (_kill == Kill.Headbite) _alien.AttackTicks = int.MaxValue / 2;
            }
            return;
        }

        int t = _stageTick++;
        if (_kill == Kill.Headbite) StepHeadbite(t);
        else StepPlasma(t);
    }

    private void StepHeadbite(int t)
    {
        var headAnchor = MapAnchor(_pred, Sprites.PredHeadTarget);
        if (t == 2) _pred.FlashTicks = 2;
        if (t is >= 2 and <= 7) _alien.LeanAngle = -_alien.Dir * (t - 1) * 2.6;
        if (t is >= 8 and <= 26) _alien.LeanAngle = -_alien.Dir * 12;
        if (t is >= 8 and <= 12) _jawProgress = (t - 7) / 5.0;
        if (t == 12)
        {
            _pred.FlashTicks = 8;
            SpawnBurst(headAnchor.X, headAnchor.Y, 55, _alien.Dir, _pred.BloodColor);
            AddImpact(headAnchor.X, headAnchor.Y, _alien.Dir, FxKind.BigStar);
            AddImpact(headAnchor.X, headAnchor.Y, _alien.Dir, FxKind.Ring);
            SoundFx.Play("bite");
            Shake(4);
        }
        if (t is > 12 and <= 26 && t % 3 == 0)
            SpawnBurst(headAnchor.X, headAnchor.Y, 6, _alien.Dir, _pred.BloodColor);
        if (t is > 26 and <= 32) _jawProgress = (32 - t) / 6.0;
        if (t == 28) SoundFx.Play("death_pred");
        if (t == 33)
        {
            _jawProgress = 0;
            _alien.AttackTicks = 0;
            _pred.Dead = true;
            SpawnBurst(_pred.X + W(_pred) / 2, _floorY - 6 * _scale, 26, -_alien.Dir, _pred.BloodColor);
            SetPhase(Phase.Death);
        }
    }

    private void StepPlasma(int t)
    {
        if (t == 1) SoundFx.Play("lock");
        if (t == LaserSightUntil - 4) SoundFx.Play("charge");
        if (t == LaserBeamAt) SoundFx.Play("laser");
        if (t == LaserKillAt && !_alien.Dead)
        {
            SoundFx.Play("explode");
            var target = MapAnchor(_alien, Sprites.AlienHeadTarget);
            SpawnBurst(target.X, target.Y, 64, -_pred.Dir, ExplosionColors);
            SpawnBurst(target.X, target.Y, 30, _pred.Dir, _alien.BloodColor);
            AddImpact(target.X, target.Y, -_pred.Dir, FxKind.BigStar);
            AddImpact(target.X, target.Y, -_pred.Dir, FxKind.Ring);
            Shake(5);
            _alien.FlashTicks = 8;
            _alien.Dead = true;
        }
        if (t >= LaserBeamUntil)
        {
            SoundFx.Play("death_alien");
            SetPhase(Phase.Death);
        }
    }

    private void StepDeath()
    {
        if (_phaseTick == 1 && _winner == _alien) _alien.AttackTicks = int.MaxValue / 2;
        if (_phaseTick % 4 == 0 && _loser != null)
            SpawnBurst(_loser.X + _rng.NextDouble() * Math.Max(1, W(_loser)), _floorY - 4 * _scale,
                       4, _rng.Next(2) == 0 ? 1 : -1, _loser.BloodColor);
        if (_phaseTick >= 2500 / TickMs) SetPhase(Phase.Roar);
    }

    private void StepRoar()
    {
        if (_phaseTick == 1) SoundFx.Play(_winner == _pred ? "roar_pred" : "roar_alien");
        _winner!.X += (_phaseTick % 2 == 0 ? 1 : -1) * _scale;
        Snap(_winner);
        if (_phaseTick >= 1500 / TickMs)
        {
            _winner.AttackTicks = 0;
            _dragExitDir = _winner == _alien ? -1 : +1;
            _winner.Dir = _dragExitDir;
            _winner.DragPose = true;
            SetPhase(Phase.Drag);
        }
    }

    private void StepDrag()
    {
        var w = _winner!;
        var l = _loser!;
        w.X += _dragSpeed * _dragExitDir;
        Snap(w);
        double lw = W(l);
        l.DeadTilt = 0;
        if (w == _pred)
        {
            double overlap = W(w) * 0.34;
            l.X = _dragExitDir > 0 ? w.X + overlap - lw : w.X + W(w) - overlap;
            l.YOff = (_tick / 3) % 2 == 0 ? 0 : -_scale;
        }
        else
        {
            var hand = MapAnchor(w, Sprites.AlienGripHand);
            l.X = _dragExitDir > 0 ? hand.X + 5 * _scale - lw : hand.X - 5 * _scale;
            l.YOff = 0;
        }

        if (_tick % 9 == 0)
            SpawnBurst(l.X + lw / 2, _floorY - 2 * _scale, 2, -_dragExitDir, l.BloodColor);

        bool off = _dragExitDir > 0
            ? Math.Min(w.X, l.X) > _screenW
            : Math.Max(w.X + W(w), l.X + lw) < 0;
        if (off || _tick > _totalTicks + 400)
        {
            SetPhase(Phase.Done);
            _timer.Stop();
            Music.Stop();
            Finished?.Invoke(this, EventArgs.Empty);
        }
    }

    private void StepParticles()
    {
        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vy += 0.7 * _scale;
            if (p.Y >= _floorY - _scale) { p.Y = _floorY - _scale; p.Vy = 0; p.Vx *= 0.4; }
            p.Life--;
            if (p.Life <= 0) _particles.RemoveAt(i); else _particles[i] = p;
        }
        for (int i = _impacts.Count - 1; i >= 0; i--)
        {
            var s = _impacts[i];
            s.Age++;
            int maxAge = s.Kind switch
            {
                FxKind.BigStar => 10, FxKind.Ring => 8, FxKind.Dust => 9, _ => 6,
            };
            if (s.Age > maxAge) _impacts.RemoveAt(i); else _impacts[i] = s;
        }
    }

    // ---------- rendering ----------

    public override void Render(DrawingContext ctx)
    {
        using var shake = _shakeTicks > 0
            ? ctx.PushTransform(Matrix.CreateTranslation(
                _rng.Next(-_shakeAmp, _shakeAmp + 1) * _scale / 2,
                _rng.Next(-_shakeAmp, _shakeAmp + 1) * _scale / 2))
            : default;

        DrawLogo(ctx);

        foreach (var p in _particles)
        {
            int sz = p.Life > 6 ? p.Size : Math.Max(1, p.Size / 2);
            ctx.FillRectangle(new SolidColorBrush(p.Color), new Rect(p.X, p.Y, sz, sz));
        }

        if (_pred.Dead) { DrawFighter(ctx, _pred); DrawFighter(ctx, _alien); }
        else { DrawFighter(ctx, _alien); DrawFighter(ctx, _pred); }

        if (_phase == Phase.Finisher)
        {
            if (_kill == Kill.Headbite && _jawProgress > 0) DrawJaw(ctx);
            if (_kill == Kill.Plasma && _finStage == 1) DrawPlasma(ctx);
        }

        foreach (var s in _impacts) DrawImpact(ctx, s);
    }

    private void DrawLogo(DrawingContext ctx)
    {
        if (_logo == null) return;
        double alpha;
        if (_phase == Phase.WalkIn) alpha = Math.Min(1, _tick / 10.0);
        else if (_fightStartTick >= 0 && _tick - _fightStartTick < 16)
            alpha = 1 - (_tick - _fightStartTick) / 16.0;
        else return;

        double w = _screenW * 0.22;
        double h = w * _logo.PixelSize.Height / _logo.PixelSize.Width;
        double x = (_screenW - w) / 2;
        double y = Math.Max(0, _floorY - h - 60 * _scale);
        using (ctx.PushOpacity(alpha))
            ctx.DrawImage(_logo, new Rect(x, y, w, h));
    }

    private void DrawFighter(DrawingContext ctx, Fighter f)
    {
        var frame = f.Current();
        bool right = f.Dir > 0;
        var bmp = f.FlashTicks > 0
            ? (right ? frame.White : frame.WhiteFlip)
            : (right ? frame.Normal : frame.Flip);
        double w = frame.W * _scale / Sprites.MapScale;
        double h = frame.H * _scale / Sprites.MapScale;
        double x = f.X + (f.FlashTicks > 0 ? ((_tick % 2) * 2 - 1) * _scale : 0);
        double y = _floorY - h + f.YOff;

        if (!f.Dead && f.LeanAngle != 0)
        {
            var m = Matrix.CreateTranslation(-(f.X + w / 2), -(_floorY + f.YOff))
                * Matrix.CreateRotation(f.LeanAngle * Math.PI / 180)
                * Matrix.CreateTranslation(f.X + w / 2, _floorY + f.YOff);
            using (ctx.PushTransform(m))
                ctx.DrawImage(bmp, new Rect(x, y, w, h));
            return;
        }
        if (f.Dead && f.DeadTilt != 0)
        {
            double pivotX = f.DeadTilt < 0 ? f.X : f.X + w;
            var m = Matrix.CreateTranslation(-pivotX, -(_floorY + f.YOff))
                * Matrix.CreateRotation(f.DeadTilt * Math.PI / 180)
                * Matrix.CreateTranslation(pivotX, _floorY + f.YOff);
            using (ctx.PushTransform(m))
                ctx.DrawImage(bmp, new Rect(x, y, w, h));
            return;
        }
        ctx.DrawImage(bmp, new Rect(x, y, w, h));
    }

    private void DrawJaw(DrawingContext ctx)
    {
        var from = MapAnchor(_alien, Sprites.AlienMouth);
        var to = MapAnchor(_pred, Sprites.PredHeadTarget);
        double dx = to.X - from.X, dy = to.Y - from.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1) return;
        double ux = dx / len, uy = dy / len, px = -uy, py = ux;
        double tipX = from.X + dx * _jawProgress, tipY = from.Y + dy * _jawProgress;

        ctx.DrawEllipse(new SolidColorBrush(Color.FromRgb(26, 10, 12)), null,
            new Point(from.X, from.Y), 3.2 * _scale, 2.6 * _scale);

        var sheath = new Pen(new SolidColorBrush(Color.FromRgb(30, 36, 46)), 3.4 * _scale,
            lineCap: PenLineCap.Round);
        ctx.DrawLine(sheath, new Point(from.X, from.Y),
            new Point(from.X + dx * _jawProgress * 0.55, from.Y + dy * _jawProgress * 0.55));
        var rod = new Pen(new SolidColorBrush(Color.FromRgb(172, 180, 188)), 2.0 * _scale);
        ctx.DrawLine(rod, new Point(from.X, from.Y), new Point(tipX, tipY));
        var ring = new Pen(new SolidColorBrush(Color.FromRgb(96, 104, 114)), Math.Max(1, _scale / 2));
        for (double s = 0.18; s < _jawProgress; s += 0.16)
            ctx.DrawLine(ring,
                new Point(from.X + dx * s + px * 1.2 * _scale, from.Y + dy * s + py * 1.2 * _scale),
                new Point(from.X + dx * s - px * 1.2 * _scale, from.Y + dy * s - py * 1.2 * _scale));

        ctx.DrawEllipse(new SolidColorBrush(Color.FromRgb(150, 158, 168)), null,
            new Point(tipX, tipY), 2.2 * _scale, 2.0 * _scale);
        double open = (0.4 + 0.6 * _jawProgress) * 2.2 * _scale;
        var teeth = new Pen(new SolidColorBrush(Color.FromRgb(228, 226, 214)),
            Math.Max(1.5, 0.9 * _scale));
        ctx.DrawLine(teeth, new Point(tipX, tipY),
            new Point(tipX + ux * 2.6 * _scale + px * open, tipY + uy * 2.6 * _scale + py * open));
        ctx.DrawLine(teeth, new Point(tipX, tipY),
            new Point(tipX + ux * 2.6 * _scale - px * open, tipY + uy * 2.6 * _scale - py * open));
    }

    private void DrawPlasma(DrawingContext ctx)
    {
        var shoulder = MapAnchor(_pred, Sprites.PredShoulder);
        var target = MapAnchor(_alien, Sprites.AlienHeadTarget);
        int t = _stageTick;

        double ang = Math.Atan2(target.Y - shoulder.Y, target.X - shoulder.X);
        double blen = 9 * _scale;
        var muzzle = new Point(shoulder.X + Math.Cos(ang) * blen, shoulder.Y + Math.Sin(ang) * blen);
        ctx.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(50, 54, 62)), 4 * _scale),
            shoulder, muzzle);
        ctx.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(96, 104, 116)), 2 * _scale),
            new Point(shoulder.X, shoulder.Y - _scale), new Point(muzzle.X, muzzle.Y - _scale));

        if (t < LaserSightUntil && t % 4 < 3)
        {
            ctx.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(170, 255, 48, 32)),
                Math.Max(1, _scale / 2)), muzzle, target);
            var dot = new SolidColorBrush(Color.FromRgb(255, 48, 32));
            double r = _scale / 2;
            ctx.DrawEllipse(dot, null, new Point(target.X, target.Y - 2 * _scale), r, r);
            ctx.DrawEllipse(dot, null, new Point(target.X - 2 * _scale, target.Y + _scale), r, r);
            ctx.DrawEllipse(dot, null, new Point(target.X + _scale, target.Y + _scale), r, r);
        }

        if (t >= LaserSightUntil - 4 && t < LaserBeamAt)
        {
            double r = (t - (LaserSightUntil - 6)) * _scale;
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(90, 255, 60, 40)), null, muzzle, r, r);
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(220, 255, 120, 90)), null, muzzle, r / 2, r / 2);
        }

        if (t >= LaserBeamAt && t < LaserBeamUntil)
        {
            ctx.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(70, 255, 40, 30)), 9 * _scale), muzzle, target);
            ctx.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(230, 255, 48, 32)), 4.5 * _scale), muzzle, target);
            ctx.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(255, 255, 220, 200)), 1.6 * _scale), muzzle, target);
        }
    }

    private void DrawImpact(DrawingContext ctx, Impact s)
    {
        switch (s.Kind)
        {
            case FxKind.Star:
            case FxKind.BigStar:
            {
                bool big = s.Kind == FxKind.BigStar;
                int maxAge = big ? 10 : 6;
                double life = 1 - s.Age / (double)maxAge;
                double grow = Math.Min(1, s.Age / 2.0);
                double r = (big ? 16.0 : 9.0) * _scale * grow * (0.55 + 0.45 * life);
                if (r < 1) return;
                double rot = s.Age * 0.25 * s.Dir;
                DrawStar(ctx, new SolidColorBrush(big ? Color.FromRgb(255, 150, 40) : Color.FromRgb(255, 205, 40)),
                    s.X, s.Y, 8, r, r * 0.42, rot);
                DrawStar(ctx, new SolidColorBrush(Color.FromRgb(255, 235, 120)),
                    s.X, s.Y, 8, r * 0.62, r * 0.26, -rot * 1.4);
                DrawStar(ctx, Brushes.White, s.X, s.Y, 4, r * 0.30, r * 0.13, rot);
                break;
            }
            case FxKind.Ring:
            {
                double r = (3 + s.Age * 3.2) * _scale;
                byte alpha = (byte)Math.Max(0, 220 - s.Age * 28);
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, 255, 245, 200)),
                    Math.Max(1, _scale * (1.6 - s.Age * 0.15)));
                ctx.DrawEllipse(null, pen, new Point(s.X, s.Y), r, r * 0.7);
                break;
            }
            case FxKind.Dust:
            {
                byte alpha = (byte)Math.Max(0, 170 - s.Age * 19);
                var b = new SolidColorBrush(Color.FromArgb(alpha, 200, 195, 185));
                for (int i = 0; i < 4; i++)
                {
                    double px = s.X - s.Dir * (2 + s.Age * 1.6 + i * 3.5) * _scale * 0.6
                                + (i % 2 == 0 ? 1.2 : -0.8) * _scale;
                    double py = s.Y - (s.Age * 0.55 + (i % 3) * 1.1) * _scale * 0.6;
                    double pr = (2.4 + i * 0.5 + s.Age * 0.25) * _scale * 0.6;
                    ctx.DrawEllipse(b, null, new Point(px, py), pr, pr);
                }
                break;
            }
        }
    }

    private static void DrawStar(DrawingContext ctx, IBrush brush,
        double cx, double cy, int spikes, double rOut, double rIn, double rot)
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            for (int i = 0; i < spikes * 2; i++)
            {
                double r = i % 2 == 0 ? rOut : rIn;
                double a = rot + Math.PI * i / spikes;
                var pt = new Point(cx + r * Math.Cos(a), cy + r * Math.Sin(a));
                if (i == 0) g.BeginFigure(pt, true);
                else g.LineTo(pt);
            }
            g.EndFigure(true);
        }
        ctx.DrawGeometry(brush, null, geo);
    }
}

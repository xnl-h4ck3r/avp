namespace Avp;

/// <summary>
/// Full-width, click-through, transparent overlay anchored to the top of the
/// taskbar. Runs the Alien vs Predator choreography for a fixed duration:
/// walk-in, a fight pinned to the center of the screen, a finishing move
/// (alien inner-jaw headbite or predator plasma-caster shot, chosen at
/// random), and the winner dragging the loser off-screen.
/// </summary>
internal sealed class FightOverlay : Form
{
    private const int TickMs = 60;

    private enum Phase { WalkIn, Fight, Finisher, Death, Roar, Drag, Done }
    private enum Kill { Headbite, Plasma }

    private sealed class Fighter
    {
        public required Sprites.CharacterSprites Art;
        public float X;                 // left edge of sprite, screen-relative
        public float TargetX;           // glide destination (walking happens over ticks)
        public float PrevX;             // X last tick, to detect movement
        public int WalkPhase;           // advances only while actually moving
        public float YOff;              // vertical offset (jumps), 0 = on floor
        public int Dir;                 // +1 facing right, -1 facing left
        public int AttackTicks;         // >0 while playing the attack sequence
        public int AttackTotal;         // length the current attack started at
        public int FlashTicks;          // >0 while flashing white (hit)
        public bool Dead;
        public float DeadTilt;          // degrees; corpse end lifted while dragged
        public float LeanAngle;         // degrees; render-only body lean (rearing)
        public bool DragPose;           // hold the arm-back pose while hauling the corpse
        public Color BloodColor;

        public Bitmap Current(int frame)
        {
            bool right = Dir > 0;
            if (Dead) return right ? Art.Dead : Art.DeadFlip;
            if (DragPose && Art.Drag.Length > 0)
            {
                // hauling: walking legs, raised fist gripping the corpse;
                // stride alternates with movement like the walk cycle
                var drag = right ? Art.Drag : Art.DragFlip;
                return drag[(WalkPhase / 4) % drag.Length];
            }
            if (AttackTicks > 0)
            {
                var atk = right ? Art.Attack : Art.AttackFlip;
                // held kill poses (huge tick counts) freeze on the strike frame
                int idx = AttackTicks > 1000 || AttackTotal <= 0
                    ? atk.Length - 1
                    : Math.Min(atk.Length - 1,
                        (AttackTotal - AttackTicks) * atk.Length / AttackTotal);
                return atk[idx];
            }
            // animate the stride only while moving; stand in frame 0 otherwise
            var walk = right ? Art.Walk : Art.WalkFlip;
            return walk[(WalkPhase / 2) % walk.Length];
        }

        public void StartAttack(int ticks)
        {
            AttackTicks = ticks;
            AttackTotal = ticks;
        }

        public int Width(int frame) => Current(frame).Width;
        public int Height(int frame) => Current(frame).Height;
    }

    private struct Particle
    {
        public float X, Y, Vx, Vy;
        public int Life, Size;
        public Color Color;
    }

    private enum FxKind { Star, Ring, Dust, BigStar }

    private struct Impact
    {
        public float X, Y;
        public int Dir, Age;
        public FxKind Kind;
    }

    private struct PendingHit
    {
        public Fighter Attacker, Victim;
        public int AtTick;
    }

    private static readonly Color[] ExplosionColors =
    {
        Color.FromArgb(255, 230, 120), Color.FromArgb(255, 140, 50),
        Color.FromArgb(140, 220, 255), Color.White,
    };

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = TickMs };
    private readonly Random _rng = new();
    private readonly Fighter _alien;
    private readonly Fighter _pred;
    private readonly List<Particle> _particles = new();
    private readonly List<Impact> _impacts = new();
    private readonly List<PendingHit> _pendingHits = new();
    private int _shakeTicks;
    private int _shakeAmp;

    private readonly int _scale;
    private readonly int _floorY;        // y inside this form where feet rest
    private readonly int _screenW;
    private readonly int _totalTicks;
    private int _tick;
    private int _deathAtTick;
    private Phase _phase = Phase.WalkIn;
    private int _phaseTick;
    private int _nextActionAt;
    private Fighter? _winner, _loser;
    private int _dragExitDir;            // which side the winner hauls the corpse out
    private readonly float _walkSpeed, _dragSpeed;
    private readonly Bitmap? _logo;      // AVP title card, shown during walk-in
    private int _fightStartTick = -1;    // tick the Fight phase began (logo fade-out)

    // finisher state
    private Kill _kill;
    private int _finStage;               // 0 = get into position, 1 = the kill
    private int _stageTick;
    private float _jawProgress;          // 0..1, inner jaw extension

    public event EventHandler? FightFinished;

    public FightOverlay(TimeSpan duration)
    {
        var screen = Screen.PrimaryScreen!;
        var bounds = screen.Bounds;
        _screenW = bounds.Width;

        // Taskbar top edge: bottom of working area when the taskbar is at the
        // bottom; otherwise just stand on the bottom edge of the screen.
        int taskbarTop = screen.WorkingArea.Bottom < bounds.Bottom
            ? screen.WorkingArea.Bottom
            : bounds.Bottom - 48;

        // map units are arcade pixels (~96 for a standing predator); pick a
        // scale that puts him around 280-300px tall on common screens
        _scale = Math.Max(2, bounds.Height / 480);
        _alien = new Fighter
        {
            Art = Sprites.BuildAlien(_scale),
            Dir = +1,
            BloodColor = Color.FromArgb(190, 230, 60), // acid yellow-green
        };
        _pred = new Fighter
        {
            Art = Sprites.BuildPredator(_scale),
            Dir = -1,
            BloodColor = Color.FromArgb(80, 255, 120), // luminous green
        };

        int maxH = Math.Max(
            Math.Max(_alien.Art.Walk.Max(b => b.Height), _alien.Art.Attack.Max(b => b.Height)),
            Math.Max(_pred.Art.Walk.Max(b => b.Height),
                     _pred.Art.Drag.Length > 0 ? _pred.Art.Drag.Max(b => b.Height) : 0));
        int formH = maxH + 30 * _scale; // headroom for jumps, bolts, particles
        _floorY = formH;
        _walkSpeed = 2.4f * _scale;
        _dragSpeed = 1.4f * _scale;

        _alien.X = -_alien.Art.Walk.Max(b => b.Width);
        _pred.X = _screenW;
        _alien.TargetX = _alien.PrevX = _alien.X;
        _pred.TargetX = _pred.PrevX = _pred.X;

        _totalTicks = (int)(duration.TotalMilliseconds / TickMs);
        // Reserve the tail of the timeline: finisher (~7s) + death + roar
        // (~4s) + dragging the corpse off (half screen at drag speed).
        int dragTicks = (int)((_screenW / 2f + 400) / _dragSpeed) + 40;
        int endTicks = 11000 / TickMs;
        _deathAtTick = Math.Max(_totalTicks / 4, _totalTicks - dragTicks - endTicks);
        _nextActionAt = 10;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        // Near-black key: anything semi-transparent (effect glows, AA edges)
        // blends toward black, which reads as shadow instead of a colored
        // halo. Exact (1,2,3) is vanishingly unlikely in the sprite art.
        BackColor = Color.FromArgb(1, 2, 3);
        TransparencyKey = Color.FromArgb(1, 2, 3);
        Bounds = new Rectangle(bounds.Left, taskbarTop - formH, bounds.Width, formH);
        DoubleBuffered = true;

        string logoPath = Path.Combine(AppContext.BaseDirectory, "assets", "Logo.png");
        if (File.Exists(logoPath)) _logo = new Bitmap(logoPath);

        SoundFx.Preload();   // so the very first hit is audible
        Music.Start();

        Log.Write($"overlay created: bounds={Bounds}, scale={_scale}, ticks={_totalTicks}");
        _timer.Tick += (_, _) => Step();
        _timer.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80,
                      WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8;
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            return cp;
        }
    }

    public void Abort()
    {
        _timer.Stop();
        Music.Stop();
        Close();
    }

    // ---------- simulation ----------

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

        // strikes land when their swing reaches the hit frame
        for (int i = _pendingHits.Count - 1; i >= 0; i--)
        {
            if (_pendingHits[i].AtTick > _tick) continue;
            var hit = _pendingHits[i];
            _pendingHits.RemoveAt(i);
            ResolveHit(hit.Attacker, hit.Victim);
        }

        // glide toward targets and advance stride phase only while moving
        foreach (var f in new[] { _alien, _pred })
        {
            if (!f.Dead && Math.Abs(f.TargetX - f.X) > 0.5f)
                f.X += Math.Sign(f.TargetX - f.X) * Math.Min(_walkSpeed, Math.Abs(f.TargetX - f.X));
            if (Math.Abs(f.X - f.PrevX) > 0.3f) f.WalkPhase++;
            f.PrevX = f.X;
        }

        if (_tick % 16 == 0) Music.Tick();   // keep the track looping
        if (_phase == Phase.Drag && _winner != null)
        {
            // fade the music with the winner's progress toward the exit
            float span = _screenW / 2f + 400;
            float gone = _dragExitDir > 0
                ? _winner.X - _screenW / 2f
                : _screenW / 2f - (_winner.X + _winner.Width(_tick));
            Music.Fade(1f - Math.Clamp(gone / span, 0f, 1f));
        }

        StepParticles();
        if (_alien.AttackTicks > 0) _alien.AttackTicks--;
        if (_pred.AttackTicks > 0) _pred.AttackTicks--;
        if (_alien.FlashTicks > 0) _alien.FlashTicks--;
        if (_pred.FlashTicks > 0) _pred.FlashTicks--;
        // stagger lean eases back upright (except scripted finisher leans,
        // which StepHeadbite drives explicitly each tick)
        foreach (var f in new[] { _alien, _pred })
        {
            if (f == _alien && _phase == Phase.Finisher && _kill == Kill.Headbite) continue;
            if (!f.Dead && f.LeanAngle != 0)
                f.LeanAngle = Math.Abs(f.LeanAngle) < 1.5f ? 0 : f.LeanAngle * 0.72f;
        }

        Invalidate();
    }

    private void SetPhase(Phase p)
    {
        _phase = p;
        _phaseTick = 0;
    }

    private void FaceEachOther()
    {
        _alien.Dir = _alien.X + _alien.Width(_tick) / 2f < _pred.X + _pred.Width(_tick) / 2f ? +1 : -1;
        _pred.Dir = -_alien.Dir;
    }

    private void StepWalkIn()
    {
        int gapTarget = 30 * _scale;
        float meetL = _screenW / 2f - gapTarget / 2f - _alien.Width(_tick);
        float meetR = _screenW / 2f + gapTarget / 2f;

        _alien.TargetX = meetL;
        _pred.TargetX = meetR;

        if (_alien.X >= meetL - 1 && _pred.X <= meetR + 1)
        {
            SetPhase(Phase.Fight);
            _fightStartTick = _tick;
            _nextActionAt = _tick + 6;
        }
        if (_tick >= _deathAtTick) BeginFinisher(); // safety for tiny durations
    }

    private void StepFight()
    {
        if (_tick >= _deathAtTick) { BeginFinisher(); return; }

        // never re-face mid-swing — flipping while attacking makes the
        // attacker look like the one being hit
        if (_alien.AttackTicks == 0 && _pred.AttackTicks == 0)
            FaceEachOther();

        // Settle jump arcs back to the floor.
        foreach (var f in new[] { _alien, _pred })
            if (f.YOff < 0) f.YOff = Math.Min(0, f.YOff + 3.5f * _scale);

        if (_tick < _nextActionAt) return;
        _nextActionAt = _tick + _rng.Next(6, 16);

        float gap = Gap();
        float strikeRange = 16 * _scale;

        // melee only connects up close — close the distance first
        if (gap > strikeRange) { Approach(); return; }

        // attacks dominate once they're in the middle; movement is the exception
        switch (_rng.Next(10))
        {
            case <= 3: Attack(_alien, _pred, pounce: _rng.Next(3) == 0); break;
            case <= 6: Attack(_pred, _alien, pounce: false); break;
            case 7:
                Attack(_alien, _pred, pounce: false);
                Attack(_pred, _alien, pounce: false);   // simultaneous clash
                break;
            default: Separate(); break;
        }
    }

    private float Gap()
    {
        float aR = _alien.X + _alien.Width(_tick);
        return _alien.X < _pred.X ? _pred.X - aR : _alien.X - (_pred.X + _pred.Width(_tick));
    }

    private void Approach()
    {
        float step = _rng.Next(3, 8) * _scale;
        _alien.TargetX = _alien.X + step * _alien.Dir;
        _pred.TargetX = _pred.X + step * _pred.Dir;
        KeepOnStage(0.30f);
    }

    private void Separate()
    {
        float step = _rng.Next(4, 10) * _scale;
        _alien.TargetX = _alien.X - step * _alien.Dir;
        _pred.TargetX = _pred.X - step * _pred.Dir;
        KeepOnStage(0.30f);
    }

    /// <summary>Pin a fighter where it stands (cancel any pending glide).</summary>
    private static void Snap(Fighter f) => f.TargetX = f.X;

    /// <summary>Clamp both fighters to the middle of the screen; the fight
    /// stays centered. <paramref name="margin"/> is the fraction of screen
    /// width kept clear on each side.</summary>
    private void KeepOnStage(float margin)
    {
        float lo = _screenW * margin, hi = _screenW * (1 - margin);
        _alien.X = Math.Clamp(_alien.X, lo, hi - _alien.Width(_tick));
        _pred.X = Math.Clamp(_pred.X, lo, hi - _pred.Width(_tick));
        _alien.TargetX = Math.Clamp(_alien.TargetX, lo, hi - _alien.Width(_tick));
        _pred.TargetX = Math.Clamp(_pred.TargetX, lo, hi - _pred.Width(_tick));
    }

    private void Attack(Fighter attacker, Fighter victim, bool pounce)
    {
        attacker.StartAttack(12);
        // step in close, but keep the centers apart so facing stays stable
        float lunge = Math.Min(Gap() + 4 * _scale, 22 * _scale);
        float maxX = attacker.Dir > 0
            ? victim.X + victim.Width(_tick) / 2f - attacker.Width(_tick) / 2f - 6 * _scale
            : victim.X + victim.Width(_tick) / 2f - attacker.Width(_tick) / 2f + 6 * _scale;
        if (lunge > 0)
        {
            attacker.X += lunge * attacker.Dir;
            attacker.X = attacker.Dir > 0 ? Math.Min(attacker.X, maxX) : Math.Max(attacker.X, maxX);
        }
        if (pounce) attacker.YOff = -14 * _scale;
        Snap(attacker);
        KeepOnStage(0.30f);

        // the blow lands when the strike frame shows, not at wind-up
        _pendingHits.Add(new PendingHit { Attacker = attacker, Victim = victim, AtTick = _tick + 8 });
    }

    /// <summary>The strike frame has landed: flash, knock back, splatter.</summary>
    private void ResolveHit(Fighter attacker, Fighter victim)
    {
        if (victim.Dead || attacker.Dead) return;

        victim.FlashTicks = 5;
        victim.X += 5 * _scale * attacker.Dir;
        // recoil: lean away from the blow, recovering over the next ticks
        victim.LeanAngle = 14 * attacker.Dir;
        Snap(victim);
        KeepOnStage(0.30f);

        float hitX = attacker.Dir > 0
            ? attacker.X + attacker.Width(_tick) - 4 * _scale
            : attacker.X + 4 * _scale;
        float hitY = _floorY - victim.Height(_tick) * 0.55f;

        AddImpact(hitX, hitY, attacker.Dir, FxKind.Star);
        if (_rng.Next(3) == 0) AddImpact(hitX, hitY, attacker.Dir, FxKind.Ring);
        // dust kicked up at the victim's feet from the knockback
        AddImpact(victim.X + victim.Width(_tick) / 2f, _floorY - 2 * _scale,
                  attacker.Dir, FxKind.Dust);
        SpawnBurst(hitX, hitY, _rng.Next(14, 30), attacker.Dir, victim.BloodColor);
        // wet impact, sometimes the victim crying out instead
        SoundFx.Play(_rng.Next(3) switch
        {
            0 => victim == _alien ? "pain_alien" : "pain_pred",
            1 => "hit1",
            _ => "hit2",
        });
        Shake(2);
    }

    private void AddImpact(float x, float y, int dir, FxKind kind) =>
        _impacts.Add(new Impact { X = x, Y = y, Dir = dir, Age = 0, Kind = kind });

    private void Shake(int amp)
    {
        _shakeAmp = Math.Max(_shakeAmp, amp);
        _shakeTicks = Math.Max(_shakeTicks, 4);
    }

    private void SpawnBurst(float x, float y, int n, int dir, params Color[] colors)
    {
        for (int i = 0; i < n; i++)
        {
            _particles.Add(new Particle
            {
                X = x, Y = y,
                Vx = (float)(_rng.NextDouble() * 5.5 - 1.3) * _scale * dir,
                Vy = (float)(-_rng.NextDouble() * 5.5 - 1.5) * _scale,
                Life = _rng.Next(14, 36),
                Size = _rng.Next(_scale, (int)(2.8f * _scale) + 1),
                Color = colors[_rng.Next(colors.Length)],
            });
        }
    }

    // ---------- finishers ----------

    private void BeginFinisher()
    {
        _pendingHits.Clear();   // no stray fight hits during the kill sequence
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
                // The alien closes in until it is right on top of the predator.
                float gap = Gap();
                if (gap > 2 * _scale) _alien.X += Math.Min(_walkSpeed, gap - 2 * _scale) * _alien.Dir;
                ready = Gap() <= 2 * _scale;
            }
            else
            {
                // The predator backs off to firing range while the alien
                // creeps forward, hissing.
                float gap = Gap();
                if (gap < 42 * _scale)
                {
                    _pred.X -= _walkSpeed * _pred.Dir;
                    _alien.X += 0.4f * _scale * _alien.Dir;
                }
                KeepOnStage(0.13f);
                ready = Gap() >= 42 * _scale;
            }
            Snap(_alien);
            Snap(_pred);

            if (ready || _phaseTick > 90)
            {
                _finStage = 1;
                _stageTick = 0;
                // headbite: hold the lunge; laser: the predator stays in his
                // braced stance while the shoulder cannon does the work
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

        if (t == 2) _pred.FlashTicks = 2;                       // grabbed
        // the alien rears back, lifting its head to strike...
        if (t is >= 2 and <= 7) _alien.LeanAngle = -_alien.Dir * (t - 1) * 2.6f;
        // ...and holds the head raised while the inner jaw punches out of
        // its mouth into the predator's skull
        if (t is >= 8 and <= 26) _alien.LeanAngle = -_alien.Dir * 12f;
        if (t is >= 8 and <= 12) _jawProgress = (t - 7) / 5f;
        if (t == 12)                                            // skull pierced
        {
            _pred.FlashTicks = 8;
            SpawnBurst(headAnchor.X, headAnchor.Y, 55, _alien.Dir, _pred.BloodColor);
            AddImpact(headAnchor.X, headAnchor.Y, _alien.Dir, FxKind.BigStar);
            AddImpact(headAnchor.X, headAnchor.Y, _alien.Dir, FxKind.Ring);
            SoundFx.Play("bite");
            Shake(4);
        }
        if (t is > 12 and <= 26 && t % 3 == 0)                  // dripping
            SpawnBurst(headAnchor.X, headAnchor.Y, 6, _alien.Dir, _pred.BloodColor);
        if (t is > 26 and <= 32) _jawProgress = (32 - t) / 6f;  // jaw retracts
        if (t == 28) SoundFx.Play("death_pred");                // dying scream
        if (t == 33)
        {
            _jawProgress = 0;
            _alien.AttackTicks = 0;
            _pred.Dead = true;
            SpawnBurst(_pred.X + _pred.Width(_tick) / 2f, _floorY - 6 * _scale,
                       26, -_alien.Dir, _pred.BloodColor);
            SetPhase(Phase.Death);
        }
    }

    // shoulder-laser timeline (ticks within finisher stage 1)
    private const int LaserSightUntil = 16;   // blinking target laser
    private const int LaserBeamAt = 16;       // beam switches on
    private const int LaserKillAt = 18;       // alien's head explodes
    private const int LaserBeamUntil = 26;    // beam dies, death phase starts

    private void StepPlasma(int t)
    {
        if (t == 1) SoundFx.Play("lock");           // targeting laser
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

    // ---------- death / roar / drag ----------

    private void StepDeath()
    {
        // Blood pools under the corpse while the winner holds its pose.
        if (_phaseTick == 1 && _winner == _alien) _alien.AttackTicks = int.MaxValue / 2;
        if (_phaseTick % 4 == 0 && _loser != null)
            SpawnBurst(_loser.X + _rng.Next(Math.Max(1, _loser.Width(_tick))), _floorY - 4 * _scale,
                       4, _rng.Next(2) == 0 ? 1 : -1, _loser.BloodColor);
        if (_phaseTick >= 2500 / TickMs) SetPhase(Phase.Roar);
    }

    private void StepRoar()
    {
        if (_phaseTick == 1) SoundFx.Play(_winner == _pred ? "roar_pred" : "roar_alien");
        // Victory shake.
        _winner!.X += (_phaseTick % 2 == 0 ? 1 : -1) * _scale;
        Snap(_winner);
        if (_phaseTick >= 1500 / TickMs)
        {
            _winner.AttackTicks = 0;
            // Walk off toward the exit, corpse in tow behind. The predator
            // holds his arm-raised-behind pose (gripping the body); the
            // alien hauls its prey with its trailing tail.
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
        w.X += _dragSpeed * _dragExitDir;   // walking toward the exit
        Snap(w);
        float lw = l.Width(_tick);
        l.DeadTilt = 0;
        if (w == _pred)
        {
            // The corpse slides under the predator's trailing leg: he is
            // drawn over it, so the overlap reads as a physical grip.
            float overlap = w.Width(_tick) * 0.34f;
            l.X = _dragExitDir > 0 ? w.X + overlap - lw : w.X + w.Width(_tick) - overlap;
            l.YOff = (_tick / 3) % 2 == 0 ? 0 : -_scale;   // jostles as he steps
        }
        else
        {
            // The alien hauls its prey at its trailing tail.
            var hand = MapAnchor(w, Sprites.AlienGripHand);
            l.X = _dragExitDir > 0 ? hand.X + 5 * _scale - lw : hand.X - 5 * _scale;
            l.YOff = 0;
        }

        if (_tick % 9 == 0)
            SpawnBurst(l.X + l.Width(_tick) / 2f, _floorY - 2 * _scale, 2, -_dragExitDir, l.BloodColor);

        bool off = _dragExitDir > 0
            ? Math.Min(w.X, l.X) > _screenW
            : Math.Max(w.X + w.Width(_tick), l.X + l.Width(_tick)) < 0;
        if (off || _tick > _totalTicks + 400)
        {
            SetPhase(Phase.Done);
            _timer.Stop();
            Music.Stop();
            FightFinished?.Invoke(this, EventArgs.Empty);
            Close();
        }
    }

    private void StepParticles()
    {
        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.X += p.Vx;
            p.Y += p.Vy;
            p.Vy += 0.7f * _scale;
            if (p.Y >= _floorY - _scale) { p.Y = _floorY - _scale; p.Vy = 0; p.Vx *= 0.4f; }
            p.Life--;
            if (p.Life <= 0) _particles.RemoveAt(i); else _particles[i] = p;
        }
        for (int i = _impacts.Count - 1; i >= 0; i--)
        {
            var s = _impacts[i];
            s.Age++;
            int maxAge = s.Kind switch
            {
                FxKind.BigStar => 10,
                FxKind.Ring => 8,
                FxKind.Dust => 9,
                _ => 6,
            };
            if (s.Age > maxAge) _impacts.RemoveAt(i); else _impacts[i] = s;
        }
        if (_shakeTicks > 0 && --_shakeTicks == 0) _shakeAmp = 0;
    }

    /// <summary>Map a sprite-map anchor (right-facing map pixels) to screen
    /// coordinates for the fighter's current frame and facing, following
    /// any body lean so the anchor stays glued to the drawn sprite.</summary>
    private PointF MapAnchor(Fighter f, Point mapPt)
    {
        var bmp = f.Current(_tick);
        float ax = f.Dir > 0 ? mapPt.X * _scale : bmp.Width - mapPt.X * _scale;
        var p = new PointF(f.X + ax, _floorY - bmp.Height + f.YOff + mapPt.Y * _scale);
        if (f.LeanAngle != 0 && !f.Dead)
        {
            // same pivot/rotation as DrawFighter's lean transform
            float cx = f.X + bmp.Width / 2f, cy = _floorY + f.YOff;
            float rad = f.LeanAngle * MathF.PI / 180f;
            float dx = p.X - cx, dy = p.Y - cy;
            p = new PointF(cx + dx * MathF.Cos(rad) - dy * MathF.Sin(rad),
                           cy + dx * MathF.Sin(rad) + dy * MathF.Cos(rad));
        }
        return p;
    }

    // ---------- rendering ----------

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;

        if (_shakeTicks > 0)
            g.TranslateTransform(_rng.Next(-_shakeAmp, _shakeAmp + 1) * _scale / 2f,
                                 _rng.Next(-_shakeAmp, _shakeAmp + 1) * _scale / 2f);

        foreach (var p in _particles)
        {
            using var b = new SolidBrush(p.Color);
            // droplets shrink as they expire
            int sz = p.Life > 6 ? p.Size : Math.Max(1, p.Size / 2);
            g.FillRectangle(b, p.X, p.Y, sz, sz);
        }

        DrawLogo(g);    // behind the fighters

        // a dead fighter is drawn first so the winner's grip overlaps the corpse
        if (_pred.Dead) { DrawFighter(g, _pred); DrawFighter(g, _alien); }
        else { DrawFighter(g, _alien); DrawFighter(g, _pred); }

        if (_phase == Phase.Finisher)
        {
            if (_kill == Kill.Headbite && _jawProgress > 0) DrawJaw(g);
            if (_kill == Kill.Plasma && _finStage == 1) DrawPlasma(g);
        }

        foreach (var s in _impacts) DrawImpact(g, s);
    }

    /// <summary>The AVP title card: full strength while the fighters walk
    /// in, fading out over the first second of the fight.</summary>
    private void DrawLogo(Graphics g)
    {
        if (_logo == null) return;
        float alpha;
        if (_phase == Phase.WalkIn) alpha = Math.Min(1f, _tick / 10f);
        else if (_fightStartTick >= 0 && _tick - _fightStartTick < 16)
            alpha = 1f - (_tick - _fightStartTick) / 16f;
        else return;

        int w = (int)(_screenW * 0.22f);
        int h = w * _logo.Height / _logo.Width;
        int x = (_screenW - w) / 2;
        int y = Math.Max(0, _floorY - h - 60 * _scale);

        using var ia = new System.Drawing.Imaging.ImageAttributes();
        ia.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = alpha });
        g.DrawImage(_logo, new Rectangle(x, y, w, h),
            0, 0, _logo.Width, _logo.Height, GraphicsUnit.Pixel, ia);
    }

    /// <summary>Cartoon impact effects: filled starbursts, expanding
    /// shockwave rings, and dust puffs.</summary>
    private void DrawImpact(Graphics g, Impact s)
    {
        switch (s.Kind)
        {
            case FxKind.Star:
            case FxKind.BigStar:
            {
                bool big = s.Kind == FxKind.BigStar;
                int maxAge = big ? 10 : 6;
                // pop in fast, hold, shrink out
                float life = 1f - s.Age / (float)maxAge;
                float grow = Math.Min(1f, s.Age / 2f);
                float r = (big ? 16f : 9f) * _scale * grow * (0.55f + 0.45f * life);
                if (r < 1) return;
                float rot = s.Age * 0.25f * s.Dir;
                using var outer = new SolidBrush(big ? Color.FromArgb(255, 150, 40) : Color.FromArgb(255, 205, 40));
                using var mid = new SolidBrush(Color.FromArgb(255, 235, 120));
                using var core = new SolidBrush(Color.White);
                g.FillPolygon(outer, StarPoints(s.X, s.Y, 8, r, r * 0.42f, rot));
                g.FillPolygon(mid, StarPoints(s.X, s.Y, 8, r * 0.62f, r * 0.26f, -rot * 1.4f));
                g.FillPolygon(core, StarPoints(s.X, s.Y, 4, r * 0.30f, r * 0.13f, rot));
                break;
            }
            case FxKind.Ring:
            {
                float r = (3f + s.Age * 3.2f) * _scale;
                int alpha = Math.Max(0, 220 - s.Age * 28);
                using var pen = new Pen(Color.FromArgb(alpha, 255, 245, 200), Math.Max(1f, _scale * (1.6f - s.Age * 0.15f)));
                g.DrawEllipse(pen, s.X - r, s.Y - r * 0.7f, 2 * r, 1.4f * r);
                break;
            }
            case FxKind.Dust:
            {
                int alpha = Math.Max(0, 170 - s.Age * 19);
                using var b = new SolidBrush(Color.FromArgb(alpha, 200, 195, 185));
                for (int i = 0; i < 4; i++)
                {
                    // puffs drift away from the hit direction and rise
                    float px = s.X - s.Dir * (2 + s.Age * 1.6f + i * 3.5f) * _scale * 0.6f
                               + (i % 2 == 0 ? 1.2f : -0.8f) * _scale;
                    float py = s.Y - (s.Age * 0.55f + (i % 3) * 1.1f) * _scale * 0.6f;
                    float pr = (2.4f + i * 0.5f + s.Age * 0.25f) * _scale * 0.6f;
                    g.FillEllipse(b, px - pr, py - pr, 2 * pr, 2 * pr);
                }
                break;
            }
        }
    }

    private static PointF[] StarPoints(float cx, float cy, int spikes, float rOut, float rIn, float rot)
    {
        var pts = new PointF[spikes * 2];
        for (int i = 0; i < spikes * 2; i++)
        {
            float r = i % 2 == 0 ? rOut : rIn;
            float a = rot + (float)(Math.PI * i / spikes);
            pts[i] = new PointF(cx + r * MathF.Cos(a), cy + r * MathF.Sin(a));
        }
        return pts;
    }

    /// <summary>The alien's telescoping inner jaw firing out of its opened
    /// mouth: a glistening segmented piston ending in a small silver jaw
    /// with snapping teeth.</summary>
    private void DrawJaw(Graphics g)
    {
        var from = MapAnchor(_alien, Sprites.AlienMouth);
        var to = MapAnchor(_pred, Sprites.PredHeadTarget);
        float dx = to.X - from.X, dy = to.Y - from.Y;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1) return;
        float ux = dx / len, uy = dy / len;       // along the strike
        float px = -uy, py = ux;                  // perpendicular

        float tipX = from.X + dx * _jawProgress;
        float tipY = from.Y + dy * _jawProgress;

        // gaping outer mouth: dark opening with drool-slick edges
        using (var mouth = new SolidBrush(Color.FromArgb(26, 10, 12)))
            g.FillEllipse(mouth, from.X - 3.2f * _scale, from.Y - 2.6f * _scale,
                          6.4f * _scale, 5.2f * _scale);

        // segmented piston: tapering dark sheath, then silver rod
        using (var sheath = new Pen(Color.FromArgb(30, 36, 46), 3.4f * _scale)
            { EndCap = System.Drawing.Drawing2D.LineCap.Round })
            g.DrawLine(sheath, from.X, from.Y,
                       from.X + dx * _jawProgress * 0.55f, from.Y + dy * _jawProgress * 0.55f);
        using (var rod = new Pen(Color.FromArgb(172, 180, 188), 2.0f * _scale))
            g.DrawLine(rod, from.X, from.Y, tipX, tipY);
        // segment rings along the extended rod
        using (var ring = new Pen(Color.FromArgb(96, 104, 114), Math.Max(1, _scale / 2)))
            for (float s = 0.18f; s < _jawProgress; s += 0.16f)
                g.DrawLine(ring,
                    from.X + dx * s + px * 1.2f * _scale, from.Y + dy * s + py * 1.2f * _scale,
                    from.X + dx * s - px * 1.2f * _scale, from.Y + dy * s - py * 1.2f * _scale);

        // the little jaw at the tip: silver head, opening teeth
        float open = (0.4f + 0.6f * _jawProgress) * 2.2f * _scale;  // gape widens
        using (var head = new SolidBrush(Color.FromArgb(150, 158, 168)))
            g.FillEllipse(head, tipX - 2.2f * _scale, tipY - 2.0f * _scale,
                          4.4f * _scale, 4.0f * _scale);
        using (var teeth = new Pen(Color.FromArgb(228, 226, 214), Math.Max(1.5f, 0.9f * _scale)))
        {
            // upper and lower fangs spreading from the tip
            g.DrawLine(teeth, tipX, tipY,
                tipX + ux * 2.6f * _scale + px * open, tipY + uy * 2.6f * _scale + py * open);
            g.DrawLine(teeth, tipX, tipY,
                tipX + ux * 2.6f * _scale - px * open, tipY + uy * 2.6f * _scale - py * open);
        }

        // glistening drip while extended
        if (_jawProgress > 0.5f && _tick % 3 == 0)
            _particles.Add(new Particle
            {
                X = tipX, Y = tipY + 2 * _scale, Vx = 0, Vy = 1.2f * _scale,
                Life = 8, Size = Math.Max(1, _scale / 2),
                Color = Color.FromArgb(190, 200, 205),
            });
    }

    /// <summary>Shoulder cannon, blinking target laser, then the red kill
    /// beam from the predator's shoulder to the alien's head.</summary>
    private void DrawPlasma(Graphics g)
    {
        var shoulder = MapAnchor(_pred, Sprites.PredShoulder);
        var target = MapAnchor(_alien, Sprites.AlienHeadTarget);
        int t = _stageTick;

        // the cannon itself: a stubby barrel on the shoulder, aimed at the alien
        float ang = MathF.Atan2(target.Y - shoulder.Y, target.X - shoulder.X);
        float blen = 9 * _scale;
        var muzzle = new PointF(shoulder.X + MathF.Cos(ang) * blen,
                                shoulder.Y + MathF.Sin(ang) * blen);
        using (var barrel = new Pen(Color.FromArgb(50, 54, 62), 4f * _scale))
        using (var barrelTop = new Pen(Color.FromArgb(96, 104, 116), 2f * _scale))
        {
            g.DrawLine(barrel, shoulder.X, shoulder.Y, muzzle.X, muzzle.Y);
            g.DrawLine(barrelTop, shoulder.X, shoulder.Y - _scale, muzzle.X, muzzle.Y - _scale);
        }

        if (t < LaserSightUntil && t % 4 < 3)
        {
            // triple laser sight: thin red beam + dot triangle on the target
            using var sight = new Pen(Color.FromArgb(170, 255, 48, 32), Math.Max(1, _scale / 2));
            g.DrawLine(sight, muzzle.X, muzzle.Y, target.X, target.Y);
            using var dot = new SolidBrush(Color.FromArgb(255, 48, 32));
            float r = _scale;
            g.FillEllipse(dot, target.X - r / 2, target.Y - 2 * _scale, r, r);
            g.FillEllipse(dot, target.X - 2 * _scale, target.Y + _scale, r, r);
            g.FillEllipse(dot, target.X + _scale, target.Y + _scale, r, r);
        }

        if (t is >= LaserSightUntil - 4 and < LaserBeamAt)
        {
            // red charge glow building at the muzzle
            float r = (t - (LaserSightUntil - 6)) * _scale;
            using var glow = new SolidBrush(Color.FromArgb(90, 255, 60, 40));
            using var core = new SolidBrush(Color.FromArgb(220, 255, 120, 90));
            g.FillEllipse(glow, muzzle.X - r, muzzle.Y - r, 2 * r, 2 * r);
            g.FillEllipse(core, muzzle.X - r / 2, muzzle.Y - r / 2, r, r);
        }

        if (t is >= LaserBeamAt and < LaserBeamUntil)
        {
            // the kill beam: red glow, red body, white-hot core
            using var glow = new Pen(Color.FromArgb(70, 255, 40, 30), 9f * _scale);
            using var body = new Pen(Color.FromArgb(230, 255, 48, 32), 4.5f * _scale);
            using var core = new Pen(Color.FromArgb(255, 255, 220, 200), 1.6f * _scale);
            g.DrawLine(glow, muzzle.X, muzzle.Y, target.X, target.Y);
            g.DrawLine(body, muzzle.X, muzzle.Y, target.X, target.Y);
            g.DrawLine(core, muzzle.X, muzzle.Y, target.X, target.Y);
        }
    }

    private void DrawFighter(Graphics g, Fighter f)
    {
        var bmp = f.Current(_tick);
        float y = _floorY - bmp.Height + f.YOff;

        if (!f.Dead && f.LeanAngle != 0)
        {
            // stagger/rear: tilt the whole body about the center of its feet
            var state = g.Save();
            g.TranslateTransform(f.X + bmp.Width / 2f, _floorY + f.YOff);
            g.RotateTransform(f.LeanAngle);
            DrawFighterBitmap(g, f, bmp, -bmp.Width / 2f, -bmp.Height);
            g.Restore(state);
            return;
        }

        if (f.Dead && f.DeadTilt != 0)
        {
            // rotate about the floor-side end so the gripped end lifts up
            float pivotX = f.DeadTilt < 0 ? f.X : f.X + bmp.Width;
            var state = g.Save();
            g.TranslateTransform(pivotX, _floorY + f.YOff);
            g.RotateTransform(f.DeadTilt);
            g.DrawImage(bmp, f.X - pivotX, -bmp.Height, bmp.Width, bmp.Height);
            g.Restore(state);
            return;
        }

        DrawFighterBitmap(g, f, bmp, f.X, y);
    }

    /// <summary>Draw the fighter bitmap at the given position, applying the
    /// white hit-flash and judder if active. Coordinates may be in a
    /// transformed (rotated) space.</summary>
    private void DrawFighterBitmap(Graphics g, Fighter f, Bitmap bmp, float x, float y)
    {
        if (f.FlashTicks > 0)
        {
            // staggering: white flash + side-to-side judder (render-only)
            float jx = x + ((_tick % 2) * 2 - 1) * _scale;
            using var ia = new System.Drawing.Imaging.ImageAttributes();
            ia.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix
            {
                Matrix00 = 1, Matrix11 = 1, Matrix22 = 1, Matrix33 = 1,
                Matrix40 = 0.8f, Matrix41 = 0.8f, Matrix42 = 0.8f, Matrix44 = 1,
            });
            g.DrawImage(bmp, new Rectangle((int)jx, (int)y, bmp.Width, bmp.Height),
                0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel, ia);
        }
        else
        {
            g.DrawImage(bmp, x, y, bmp.Width, bmp.Height);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}

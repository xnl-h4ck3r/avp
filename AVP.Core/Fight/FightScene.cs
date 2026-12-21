using SkiaSharp;

namespace Avp.Core;

public sealed record FightOptions
{
    public required TimeSpan Duration { get; init; }
    /// <summary>Width of the stage in units (screen pixels / scale).</summary>
    public required float StageWidth { get; init; }
    public int? Seed { get; init; }
    /// <summary>All-time wins before this fight, shown on the result card.</summary>
    public int AlienWins { get; init; }
    public int PredatorWins { get; init; }
    /// <summary>Break time left after this fight (more bouts follow), so the
    /// on-screen clock always counts down the whole break.</summary>
    public TimeSpan ClockOffset { get; init; }
}

/// <summary>
/// The whole show: walk-in, best-of-N rounds, a finisher, and the winner
/// dragging the loser off — timed to end just inside the given duration.
/// Simulation runs on a fixed tick; <see cref="Draw"/> interpolates between
/// ticks, so it is smooth at any frame rate. y = 0 is the floor, negative is
/// up. Platform-free: hosts only supply a canvas, a clock and audio.
/// </summary>
public sealed partial class FightScene
{
    public const double TickSeconds = 0.06;
    /// <summary>Units of stage height: a leaping fighter plus the HUD.</summary>
    public const float Height = 168;

    private static readonly SKColor AcidBlood = new(196, 236, 48);
    private static readonly SKColor PredBlood = new(64, 255, 120);
    private static readonly SKColor[] Fire =
        [new(255, 230, 120), new(255, 140, 50), new(140, 220, 255), SKColors.White];

    private readonly FightOptions _opt;
    private readonly SpriteSet _art;
    private readonly IFightAudio _audio;
    private readonly Random _rng;
    private readonly Fighter _alien, _pred;
    private readonly Fighter[] _both;
    private readonly ScriptRunner _script;

    private readonly List<Bit> _bits = new();
    private readonly List<Fx> _fx = new();
    private readonly List<Shot> _shots = new();
    private readonly List<Stain> _stains = new();
    private Caption? _caption;

    private readonly float _w;
    private readonly int _deadline;         // everything must be over by this tick
    private int _tick;
    private double _acc;                    // seconds since the last tick
    private int _shake;
    private float _shakeAmp;
    private bool _musicFading;

    // rounds
    private readonly Fighter _winner, _loser;
    private int _roundsToWin = 1;
    private int _roundStart, _roundEnd;
    private Fighter? _roundLoser;
    private float _roundWinnerHp;           // where the round winner's bar ends up
    private bool _hud;
    private float _hudAlpha;
    private int _combo;
    private Fighter? _comboBy;
    private int _lastHitTick;

    // intro / finisher props
    private int _logoFrom, _logoTo = int.MaxValue;
    private float _jaw;                     // 0..1 inner jaw extension
    private int _sight = -1, _beam = -1;    // tick they switched on, or -1

    public bool Finished { get; private set; }
    public Side Winner => _winner.Side;
    internal int Tick => _tick;
    internal int Deadline => _deadline;
    internal float AlienX => _alien.X;
    internal float PredatorX => _pred.X;

    public FightScene(FightOptions options, SpriteSet art, IFightAudio audio)
    {
        _opt = options;
        _art = art;
        _audio = audio;
        _rng = options.Seed is { } s ? new Random(s) : new Random();
        _w = options.StageWidth;
        _deadline = Math.Max(1, (int)(options.Duration.TotalSeconds / TickSeconds));

        _alien = new Fighter { Side = Side.Alien, Art = art.Alien, Blood = AcidBlood, Dir = 1, X = -90 };
        _pred = new Fighter { Side = Side.Predator, Art = art.Predator, Blood = PredBlood, Dir = -1, X = _w + 90 };
        _both = [_alien, _pred];
        foreach (var f in _both) { f.TargetX = f.PrevX = f.X; }

        (_winner, _loser) = _rng.Next(2) == 0 ? (_alien, _pred) : (_pred, _alien);
        _script = new ScriptRunner(Show());
        _audio.StartMusic();
    }

    private Fighter Other(Fighter f) => f == _alien ? _pred : _alien;
    private float Dist => Math.Abs(_alien.X - _pred.X);
    private float Center => _w / 2;

    /// <summary>Advance by real elapsed time. Long stalls are caught up, so
    /// the fight always ends when the break does.</summary>
    public void Advance(double seconds)
    {
        _acc += Math.Clamp(seconds, 0, 600);
        while (_acc >= TickSeconds && !Finished)
        {
            _acc -= TickSeconds;
            StepOnce();
        }
        if (Finished) _acc = 0;
    }

    // ---------- per-tick simulation ----------

    private void StepOnce()
    {
        _tick++;
        foreach (var f in _both) { f.PrevX = f.X; f.PrevY = f.Y; f.PrevLean = f.Lean; }
        foreach (var s in _shots) { s.PrevX = s.X; s.PrevY = s.Y; }

        _script.Tick();

        foreach (var f in _both)
        {
            float gap = f.TargetX - f.X;
            if (!f.Down && Math.Abs(gap) > 0.01f)
                f.X += Math.Sign(gap) * Math.Min(f.Speed, Math.Abs(gap));
            if (f.Y <= 0.01f) f.Stride += Math.Abs(f.X - f.PrevX);
            if (f.Flash > 0) f.Flash--;
            if (!f.HoldLean && f.Lean != 0)
                f.Lean = Math.Abs(f.Lean) < 1.2f ? 0 : f.Lean * 0.72f;
            f.Cloak += Math.Clamp(f.CloakTarget - f.Cloak, -0.14f, 0.14f);
            f.GhostHp += Math.Clamp(f.Hp - f.GhostHp, -0.012f, 1);
        }
        foreach (var s in _shots)
        {
            s.Age++;
            s.Vy += s.Gravity;
            s.X += s.Vx;
            s.Y += s.Vy;
            TrailFor(s);
        }

        StepBits();
        if (_caption is { } cap && ++cap.Age > cap.Life) _caption = null;
        if (_shake > 0 && --_shake == 0) _shakeAmp = 0;
        _hudAlpha += Math.Clamp((_hud ? 1 : 0) - _hudAlpha, -0.1f, 0.1f);
        if (_tick % 16 == 0 && !_musicFading) _audio.KeepMusicPlaying();

        if (_script.Done || _tick >= _deadline) Finish();
    }

    private void Finish()
    {
        if (Finished) return;
        Finished = true;
        _audio.StopMusic();
    }

    private void StepBits()
    {
        for (int i = _bits.Count - 1; i >= 0; i--)
        {
            var b = _bits[i];
            b.X += b.Vx;
            b.Y += b.Vy;
            switch (b.Kind)
            {
                case BitKind.Smoke: b.Vx *= 0.92f; b.Vy *= 0.95f; b.Size += 0.25f; break;
                case BitKind.Ember: b.Vy += 0.08f; b.Vx *= 0.96f; break;
                default:
                    b.Vy += 0.7f;
                    if (b.Y >= -0.5f)
                    {
                        if (b.Kind == BitKind.Blood && b.Vy > 2 && _rng.Next(4) == 0) AddStain(b.X, b.Size * 2.2f, b.Color);
                        b.Y = -0.5f;
                        b.Vy = b.Kind == BitKind.Spark ? -b.Vy * 0.4f : 0;
                        b.Vx *= 0.4f;
                    }
                    break;
            }
            if (--b.Life <= 0) _bits.RemoveAt(i); else _bits[i] = b;
        }
        for (int i = _fx.Count - 1; i >= 0; i--)
        {
            var s = _fx[i];
            if (++s.Age > s.MaxAge) _fx.RemoveAt(i); else _fx[i] = s;
        }
        for (int i = _stains.Count - 1; i >= 0; i--)
        {
            var s = _stains[i];
            if (++s.Age > Stain.MaxAge) { _stains.RemoveAt(i); continue; }
            _stains[i] = s;
            // acid eats into your taskbar
            if (s.Color == AcidBlood && s.Age < 120 && s.W > 5 && _rng.Next(26) == 0)
                AddBit(BitKind.Smoke, s.X, -1, (R() - 0.5f) * 0.4f, -0.7f - R() * 0.5f, 2, 22, new SKColor(190, 220, 150, 90));
        }
    }

    private void TrailFor(Shot s)
    {
        switch (s.Kind)
        {
            case ShotKind.Plasma:
                for (int i = 0; i < 3; i++)
                    AddBit(BitKind.Ember, s.X - s.Vx * R(), s.Y + (R() - 0.5f) * 4, s.Vx * 0.1f, (R() - 0.5f) * 0.8f, 2.4f, 9, new SKColor(90, 190, 255));
                break;
            case ShotKind.Acid:
                AddBit(BitKind.Blood, s.X, s.Y, s.Vx * 0.2f, 0, 1.4f, 12, AcidBlood);
                break;
        }
    }

    // ---------- effects ----------

    private float R() => _rng.NextSingle();

    private void AddBit(BitKind kind, float x, float y, float vx, float vy, float size, int life, SKColor color)
    {
        if (_bits.Count > 700) return;
        _bits.Add(new Bit { Kind = kind, X = x, Y = y, Vx = vx, Vy = vy, Size = size, Life = life, MaxLife = life, Color = color });
    }

    private void Splatter(SKPoint at, int n, int dir, params SKColor[] colors)
    {
        for (int i = 0; i < n; i++)
            AddBit(BitKind.Blood, at.X, at.Y, (R() * 5.5f - 1.3f) * dir, -R() * 5.5f - 1.2f,
                1 + R() * 1.7f, _rng.Next(14, 36), colors[_rng.Next(colors.Length)]);
    }

    private void Sparks(SKPoint at, int n)
    {
        for (int i = 0; i < n; i++)
        {
            float a = R() * MathF.Tau, v = 2 + R() * 5;
            AddBit(BitKind.Spark, at.X, at.Y, MathF.Cos(a) * v, MathF.Sin(a) * v - 1.5f, 1, _rng.Next(6, 16),
                R() < 0.5f ? new SKColor(255, 240, 170) : new SKColor(255, 180, 60));
        }
    }

    private void Explode(SKPoint at, int n)
    {
        for (int i = 0; i < n; i++)
        {
            float a = R() * MathF.Tau, v = 1 + R() * 6;
            AddBit(BitKind.Ember, at.X, at.Y, MathF.Cos(a) * v, MathF.Sin(a) * v, 2 + R() * 4, _rng.Next(8, 22), Fire[_rng.Next(Fire.Length)]);
        }
        for (int i = 0; i < n / 4; i++)
            AddBit(BitKind.Smoke, at.X + (R() - 0.5f) * 10, at.Y, (R() - 0.5f) * 1.5f, -0.6f - R(), 4 + R() * 3, _rng.Next(20, 40), new SKColor(60, 60, 66, 130));
        AddFx(FxKind.Flash, at, 1);
        AddFx(FxKind.Ring, at, 1);
    }

    private void AddFx(FxKind kind, SKPoint at, int dir) =>
        _fx.Add(new Fx { Kind = kind, X = at.X, Y = at.Y, Dir = dir });

    private void AddStain(float x, float w, SKColor color)
    {
        // merge into a neighbor so pools grow instead of piling up
        for (int i = 0; i < _stains.Count; i++)
        {
            var s = _stains[i];
            if (s.Color != color || Math.Abs(s.X - x) > s.W / 2 + 2) continue;
            s.W = Math.Min(34, s.W + w * 0.25f);
            s.Age = Math.Min(s.Age, 60);
            _stains[i] = s;
            return;
        }
        if (_stains.Count < 40) _stains.Add(new Stain { X = x, W = w, Color = color });
    }

    private void Shake(float amp, int ticks = 4)
    {
        _shakeAmp = Math.Max(_shakeAmp, amp);
        _shake = Math.Max(_shake, ticks);
    }

    private void Say(string text, int life, SKColor top, SKColor bottom, float size = 4, string? sub = null) =>
        _caption = new Caption { Text = text, Life = life, Top = top, Bottom = bottom, Size = size, Sub = sub };

    private static readonly SKColor Gold = new(255, 236, 130), Orange = new(255, 120, 30),
        Red = new(255, 70, 50), DarkRed = new(170, 10, 20);
    private static readonly SKColor AlienTop = new(214, 255, 120), AlienBottom = new(70, 160, 40);
    private static readonly SKColor PredTop = new(255, 214, 140), PredBottom = new(214, 70, 30);
}

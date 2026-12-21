namespace Avp.Core;

public enum Session { Idle, Work, ShortBreak, LongBreak }

/// <summary>
/// The pomodoro state machine, free of any UI. Call <see cref="Tick"/> about
/// once a second from the UI thread and react to the events.
/// Time comes from a monotonic clock, so DST and clock changes can't stretch
/// a session, and gaps between ticks (the machine slept) don't count.
/// </summary>
public sealed class Pomodoro
{
    /// <summary>A longer silence than this between ticks means "asleep".</summary>
    private static readonly TimeSpan SleepGap = TimeSpan.FromSeconds(30);

    private readonly Settings _settings;
    private readonly Stats _stats;
    private readonly Func<TimeSpan> _clock;
    private readonly Func<DateTime> _today;

    private TimeSpan _endsAt;
    private TimeSpan _frozen;       // time left while paused
    private TimeSpan _lastTick;
    private bool _userPaused, _lockPaused;

    public Pomodoro(Settings settings, Stats stats,
        Func<TimeSpan>? clock = null, Func<DateTime>? today = null)
    {
        _settings = settings;
        _stats = stats;
        _clock = clock ?? (() => TimeSpan.FromMilliseconds(Environment.TickCount64));
        _today = today ?? (() => DateTime.Now);
    }

    public Session Session { get; private set; } = Session.Idle;
    public TimeSpan Length { get; private set; }
    /// <summary>Pomodoros finished since the last long break.</summary>
    public int CompletedInSet { get; private set; }

    public bool IsBreak => Session is Session.ShortBreak or Session.LongBreak;
    public bool IsPaused => _userPaused || _lockPaused;

    public TimeSpan Remaining
    {
        get
        {
            if (Session == Session.Idle) return TimeSpan.Zero;
            var left = IsPaused ? _frozen : _endsAt - _clock();
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    public double Progress => Length > TimeSpan.Zero
        ? Math.Clamp(1 - Remaining / Length, 0, 1) : 0;

    /// <summary>A session began (including Idle, i.e. stopped).</summary>
    public event Action<Session>? Started;
    /// <summary>A session ran its full length (not skipped or stopped);
    /// raised before the next one starts.</summary>
    public event Action<Session>? Completed;
    /// <summary>Paused, resumed or extended.</summary>
    public event Action? TimingChanged;

    public TimeSpan LengthOf(Session s) => TimeSpan.FromMinutes(s switch
    {
        Session.Work => _settings.WorkMinutes,
        Session.LongBreak => _settings.LongBreakMinutes,
        Session.ShortBreak => _settings.BreakMinutes,
        _ => 0,
    });

    public void StartWork(TimeSpan? length = null) => Begin(Session.Work, length);

    /// <summary>Start a break: long if the set is complete, else short.</summary>
    public void StartBreak(TimeSpan? length = null)
    {
        bool isLong = _settings.LongBreakEvery > 0 && CompletedInSet >= _settings.LongBreakEvery;
        if (isLong) CompletedInSet = 0;
        Begin(isLong ? Session.LongBreak : Session.ShortBreak, length);
    }

    public void Stop() => Begin(Session.Idle, TimeSpan.Zero);

    /// <summary>End the current session now. A skipped work session goes to
    /// the break without being counted.</summary>
    public void Skip()
    {
        if (Session == Session.Work) StartBreak();
        else if (IsBreak) AfterBreak();
    }

    public void Extend(TimeSpan by)
    {
        if (Session == Session.Idle) return;
        Length += by;
        if (IsPaused) _frozen += by; else _endsAt += by;
        TimingChanged?.Invoke();
    }

    public void TogglePause() => SetPaused(ref _userPaused, !_userPaused);

    /// <summary>The screen was locked/unlocked. Unlocking never undoes a
    /// pause the user asked for.</summary>
    public void SetLocked(bool locked) => SetPaused(ref _lockPaused, locked);

    private void SetPaused(ref bool flag, bool value)
    {
        if (Session == Session.Idle || flag == value) return;
        bool was = IsPaused;
        var left = Remaining;
        flag = value;
        if (IsPaused == was) return;
        if (IsPaused) _frozen = left;
        else _endsAt = _clock() + _frozen;
        _lastTick = _clock();
        TimingChanged?.Invoke();
    }

    public void Tick()
    {
        var now = _clock();
        var gap = now - _lastTick;
        _lastTick = now;
        if (Session == Session.Idle || IsPaused) return;
        if (gap > SleepGap)
        {
            Log.Write($"slept for {gap}; {Session} extended to match");
            _endsAt += gap;
        }
        if (now < _endsAt) return;

        var done = Session;
        if (done == Session.Work)
        {
            CompletedInSet++;
            _stats.AddPomodoro(_today(), (int)Math.Round(Length.TotalMinutes));
            _stats.Save();
            Completed?.Invoke(done);
            StartBreak();
        }
        else
        {
            Completed?.Invoke(done);
            AfterBreak();
        }
    }

    private void AfterBreak()
    {
        if (_settings.AutoCycle) StartWork(); else Stop();
    }

    private void Begin(Session s, TimeSpan? length)
    {
        Session = s;
        Length = length ?? LengthOf(s);
        _userPaused = _lockPaused = false;
        _lastTick = _clock();
        _endsAt = _lastTick + Length;
        Log.Write($"session: {s} ({Length})");
        Started?.Invoke(s);
    }

    /// <summary>"25:00", or "1:05:00" past the hour.</summary>
    public static string Format(TimeSpan t)
    {
        int s = (int)Math.Ceiling(Math.Max(0, t.TotalSeconds));
        return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60:00}:{s % 60:00}";
    }
}

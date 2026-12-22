namespace Avp.Core;

/// <summary>What the platform app must be able to do.</summary>
public interface IShell
{
    void Notify(string message);
    /// <summary>Show a fight, replacing any current one. Call
    /// <see cref="AppController.FightEnded"/> when it plays to the end.</summary>
    void ShowFight(FightOptionsBase options);
    void StopFight();
    /// <summary>A full-screen app or presentation is in front.</summary>
    bool IsFullScreenBusy { get; }
    /// <summary>State changed: refresh the tray icon, menu and panel.</summary>
    void Refresh();
}

/// <summary>Fight parameters that don't depend on the screen.</summary>
public sealed record FightOptionsBase(TimeSpan Duration, TimeSpan ClockOffset, int AlienWins, int PredatorWins);

/// <summary>
/// Glue between the timer, the fights, the stats and the user — everything
/// the Windows and macOS apps do identically.
/// </summary>
public sealed class AppController
{
    /// <summary>Longer breaks are split into bouts of about this length.</summary>
    private static readonly TimeSpan MaxBout = TimeSpan.FromMinutes(6);
    /// <summary>Less than this is not worth walking in for.</summary>
    private static readonly TimeSpan MinBout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MinRematch = TimeSpan.FromSeconds(45);

    private readonly IShell _shell;
    private bool _demo;
    private bool _fighting;

    public Settings Settings { get; }
    public Stats Stats { get; }
    public Pomodoro Pomodoro { get; }

    public AppController(IShell shell, Settings? settings = null, Stats? stats = null, Func<TimeSpan>? clock = null)
    {
        _shell = shell;
        Settings = settings ?? Settings.Load();
        Stats = stats ?? Stats.Load();
        Pomodoro = new Pomodoro(Settings, Stats, clock);
        Pomodoro.Started += OnStarted;
        Pomodoro.Completed += OnCompleted;
        Pomodoro.TimingChanged += OnTimingChanged;
    }

    public void Tick()
    {
        Pomodoro.Tick();
        _shell.Refresh();
    }

    public void Perform(PanelAction action)
    {
        switch (action)
        {
            case PanelAction.Primary:
                if (Pomodoro.Session == Session.Idle) Pomodoro.StartWork(); else Pomodoro.TogglePause();
                break;
            case PanelAction.Skip: Pomodoro.Skip(); break;
            case PanelAction.Extend: Pomodoro.Extend(TimeSpan.FromMinutes(5)); break;
            case PanelAction.Stop: Pomodoro.Stop(); break;
            case PanelAction.Demo: Demo(); break;
        }
        _shell.Refresh();
    }

    /// <summary>A one-minute fight that leaves the timer and score alone.</summary>
    public void Demo()
    {
        if (Pomodoro.IsBreak) return;
        Show(TimeSpan.FromMinutes(1), TimeSpan.Zero, demo: true);
    }

    /// <summary>The fight played to its end.</summary>
    public void FightEnded(Side winner)
    {
        bool demo = _demo;
        _fighting = false;
        if (demo) return;
        Stats.AddWin(winner);
        Stats.Save();
        // long or extended breaks get another bout
        if (Pomodoro.IsBreak && !Pomodoro.IsPaused && Pomodoro.Remaining >= MinRematch) Fight();
        _shell.Refresh();
    }

    /// <summary>Monitors changed under a running fight: start over there.</summary>
    public void ScreenChanged()
    {
        if (!_fighting) return;
        if (_demo) StopFight(); else Fight();
    }

    private void OnStarted(Session s)
    {
        if (Pomodoro.IsBreak) Fight();
        else if (!_demo || s == Session.Work) StopFight();
        if (s == Session.Work)
            Notify($"The hunt is on - {Minutes(Pomodoro.Length)} of focus.");
        _shell.Refresh();
    }

    private void OnCompleted(Session s)
    {
        if (s == Session.Work)
        {
            int n = Stats.On(DateTime.Now).Pomodoros;
            Notify($"Work session over - the hunt begins. That's {n} today.");
        }
        else if (!Settings.AutoCycle)
            Notify("Break over man, BREAK OVER!... back to work");
    }

    private void Notify(string message)
    {
        if (Settings.Notifications) _shell.Notify(message);
    }

    private void OnTimingChanged()
    {
        if (Pomodoro.IsBreak)
        {
            if (Pomodoro.IsPaused) StopFight();
            else if (!_fighting) Fight();
        }
        _shell.Refresh();
    }

    private void Fight()
    {
        var left = Pomodoro.Remaining;
        if (left < MinBout) { StopFight(); return; }
        if (Settings.QuietInFullScreen && _shell.IsFullScreenBusy)
        {
            Log.Write("full-screen app in front: break without a fight");
            StopFight();
            return;
        }
        var bout = left / Math.Ceiling(left / MaxBout);
        Show(bout, left - bout, demo: false);
    }

    private void Show(TimeSpan length, TimeSpan after, bool demo)
    {
        _demo = demo;
        try
        {
            _shell.ShowFight(new(length, after, Stats.AlienWins, Stats.PredatorWins));
            _fighting = true;
            Log.Write($"fight: {length.TotalSeconds:F0}s{(demo ? " (demo)" : "")}");
        }
        catch (Exception ex)
        {
            // the timer must survive missing art or a graphics failure
            _fighting = false;
            Log.Write($"fight failed to start: {ex}");
        }
    }

    private void StopFight()
    {
        _fighting = _demo = false;
        _shell.StopFight();
    }

    private static string Minutes(TimeSpan t)
    {
        int m = (int)Math.Round(t.TotalMinutes);
        return m == 1 ? "1 minute" : $"{m} minutes";
    }

    public string Tooltip
    {
        get
        {
            var p = Pomodoro;
            if (p.Session == Session.Idle) return "AVP - idle";
            string what = p.Session switch { Session.Work => "work", Session.LongBreak => "long break", _ => "break" };
            return $"AVP - {what} {Pomodoro.Format(p.Remaining)} left{(p.IsPaused ? " (paused)" : "")}";
        }
    }
}

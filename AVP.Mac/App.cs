using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;

namespace AvpMac;

/// <summary>
/// Tray-only Avalonia application: the pomodoro state machine lives here,
/// mirroring the Windows TrayContext.
/// </summary>
public sealed class App : Application
{
    private enum State { Idle, Working, Break }

    private readonly Settings _settings = Settings.Load();
    private TrayIcon? _tray;
    private NativeMenuItem? _startItem, _breakItem, _stopItem;
    private NativeMenuItem? _autoCycleItem;
    private readonly Avalonia.Threading.DispatcherTimer _countdown =
        new() { Interval = TimeSpan.FromSeconds(1) };

    private State _state = State.Idle;
    private DateTime _endsAt;
    private FightWindow? _fight;
    private bool _lockPaused;
    private TimeSpan _pausedRemaining;

    private TimeSpan WorkLength => TimeSpan.FromMinutes(_settings.WorkMinutes);
    private TimeSpan BreakLength => TimeSpan.FromMinutes(_settings.BreakMinutes);

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SoundFx.Enabled = _settings.SoundEffects;
            Music.Enabled = _settings.Music;
            try
            {
                BuildTray();
            }
            catch (Exception ex)
            {
                // a failed tray must not kill the timers/fights
                Log.Write($"tray failed: {ex.Message}");
            }
            _countdown.Tick += (_, _) => OnCountdownTick();

            // `AVP --fight [seconds]` starts a fight immediately;
            // `AVP --work <seconds>` exercises the work->break transition
            var args = desktop.Args ?? Array.Empty<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] is "--fight" or "-f")
                    StartBreak(i + 1 < args.Length && int.TryParse(args[i + 1], out int s)
                        ? TimeSpan.FromSeconds(s) : BreakLength);
                if (args[i] is "--work" && i + 1 < args.Length && int.TryParse(args[i + 1], out int w))
                    StartWork(TimeSpan.FromSeconds(w));
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void BuildTray()
    {
        var menu = new NativeMenu();

        _startItem = Item("", (_, _) => StartWork());
        _breakItem = Item("", (_, _) => StartBreak(BreakLength));
        _stopItem = Item("Stop", (_, _) => StopAll());
        _stopItem.IsEnabled = false;
        menu.Add(_startItem);
        menu.Add(_breakItem);
        menu.Add(Item("Demo fight (1 min)", (_, _) => StartBreak(TimeSpan.FromSeconds(60))));
        menu.Add(_stopItem);
        menu.Add(new NativeMenuItemSeparator());

        menu.Add(DurationMenu("Work length", new[] { 15, 20, 25, 30, 45, 60 },
            () => _settings.WorkMinutes, m => _settings.WorkMinutes = m));
        menu.Add(DurationMenu("Break length", new[] { 3, 5, 10, 15 },
            () => _settings.BreakMinutes, m => _settings.BreakMinutes = m));

        _autoCycleItem = new NativeMenuItem("Auto-restart after break")
        { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = false };
        menu.Add(_autoCycleItem);

        var soundItem = new NativeMenuItem("Sound effects")
        { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = _settings.SoundEffects };
        soundItem.Click += (_, _) =>
        {
            SoundFx.Enabled = soundItem.IsChecked;
            _settings.SoundEffects = soundItem.IsChecked;
            _settings.Save();
        };
        menu.Add(soundItem);

        var musicItem = new NativeMenuItem("Music")
        { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = _settings.Music };
        musicItem.Click += (_, _) =>
        {
            Music.Enabled = musicItem.IsChecked;
            _settings.Music = musicItem.IsChecked;
            _settings.Save();
            if (!musicItem.IsChecked) Music.Stop();
        };
        menu.Add(musicItem);

        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("Exit", (_, _) => ExitApp()));

        _tray = new TrayIcon
        {
            Icon = LoadIcon(),
            ToolTipText = "AVP — idle",
            Menu = menu,
            IsVisible = true,
        };
        UpdateDurationLabels();
    }

    private static NativeMenuItem Item(string text, EventHandler handler)
    {
        var it = new NativeMenuItem(text);
        it.Click += handler;
        return it;
    }

    private NativeMenuItem DurationMenu(string title, int[] choices, Func<int> get, Action<int> set)
    {
        var parent = new NativeMenuItem(title) { Menu = new NativeMenu() };
        foreach (int m in choices)
        {
            var item = new NativeMenuItem($"{m} min")
            { ToggleType = NativeMenuItemToggleType.Radio, IsChecked = get() == m };
            item.Click += (_, _) =>
            {
                set(m);
                _settings.Save();
                foreach (var sib in parent.Menu!.Items.OfType<NativeMenuItem>())
                    sib.IsChecked = sib == item;
                UpdateDurationLabels();
            };
            parent.Menu.Add(item);
        }
        return parent;
    }

    private static WindowIcon LoadIcon()
    {
        string p = Path.Combine(AppContext.BaseDirectory, "assets", "Logo.png");
        return new WindowIcon(p);
    }

    private void UpdateDurationLabels()
    {
        if (_startItem != null) _startItem.Header = $"Start pomodoro ({_settings.WorkMinutes} min)";
        if (_breakItem != null) _breakItem.Header = $"Start break fight now ({_settings.BreakMinutes} min)";
    }

    private void StartWork(TimeSpan? overrideLength = null)
    {
        AbortFight();
        _state = State.Working;
        _endsAt = DateTime.Now + (overrideLength ?? WorkLength);
        _countdown.Start();
        SetEnabled(start: false, stop: true);
        UpdateTooltip();
        Notify.Show($"Pomodoro started — {_settings.WorkMinutes} minutes of focus.");
    }

    private void StartBreak(TimeSpan length)
    {
        AbortFight();
        _state = State.Break;
        _endsAt = DateTime.Now + length;
        _countdown.Start();
        SetEnabled(start: false, stop: true);
        UpdateTooltip();

        try
        {
            _fight = new FightWindow(length);
            _fight.FightFinished += (_, _) => _fight = null;
            _fight.Show();
            Log.Write($"fight shown ({length.TotalSeconds:F0}s)");
        }
        catch (Exception ex)
        {
            Log.Write($"fight failed to start: {ex}");
        }
    }

    private void OnCountdownTick()
    {
        // pause while the screen is locked; the countdown keeps ticking as
        // the poller, but session time stops advancing
        bool locked = ScreenLock.IsLocked();
        if (_lockPaused)
        {
            if (locked) return;
            _lockPaused = false;
            Log.Write($"screen unlocked; resuming {_state} with {_pausedRemaining:mm\\:ss} left");
            if (_state == State.Break && _pausedRemaining > TimeSpan.FromSeconds(10))
                StartBreak(_pausedRemaining);   // restart the fight for what's left
            else
                _endsAt = DateTime.Now + _pausedRemaining;
            return;
        }
        if (locked && _state != State.Idle)
        {
            _lockPaused = true;
            _pausedRemaining = _endsAt - DateTime.Now;
            if (_pausedRemaining < TimeSpan.Zero) _pausedRemaining = TimeSpan.Zero;
            AbortFight();   // nobody is watching; the fight resumes on unlock
            if (_tray != null)
                _tray.ToolTipText = $"AVP — paused (locked), {_pausedRemaining:mm\\:ss} left";
            Log.Write($"screen locked; {_state} paused with {_pausedRemaining:mm\\:ss} left");
            return;
        }

        if (DateTime.Now < _endsAt)
        {
            UpdateTooltip();
            return;
        }
        if (_state == State.Working)
        {
            Log.Write($"work ended; starting break ({_settings.BreakMinutes} min)");
            Notify.Show($"Work session over — the hunt begins. Break: {_settings.BreakMinutes} minutes.");
            StartBreak(BreakLength);
        }
        else if (_state == State.Break)
        {
            AbortFight();
            if (_autoCycleItem?.IsChecked == true)
            {
                StartWork();
            }
            else
            {
                StopAll();
                Notify.Show("Break over man, BREAK OVER!... back to work");
            }
        }
    }

    private void StopAll()
    {
        AbortFight();
        _countdown.Stop();
        _lockPaused = false;
        _state = State.Idle;
        SetEnabled(start: true, stop: false);
        if (_tray != null) _tray.ToolTipText = "AVP — idle";
    }

    private void SetEnabled(bool start, bool stop)
    {
        if (_startItem != null) _startItem.IsEnabled = start;
        if (_stopItem != null) _stopItem.IsEnabled = stop;
    }

    private void AbortFight()
    {
        var f = _fight;
        _fight = null;
        f?.Abort();
    }

    private void UpdateTooltip()
    {
        if (_tray == null) return;
        var left = _endsAt - DateTime.Now;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        string label = _state == State.Working ? "work" : "break";
        _tray.ToolTipText = $"AVP — {label} {left:mm\\:ss} left";
    }

    private void ExitApp()
    {
        AbortFight();
        Music.Stop();
        _countdown.Stop();
        if (_tray != null) _tray.IsVisible = false;
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}

namespace Avp;

/// <summary>
/// System-tray pomodoro: 25-minute work session, then a 5-minute break during
/// which the Alien and Predator fight it out on the taskbar.
/// </summary>
internal sealed class TrayContext : ApplicationContext
{
    private enum State { Idle, Working, Break }

    private readonly Settings _settings = Settings.Load();
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _countdown = new() { Interval = 1000 };
    private readonly ToolStripMenuItem _startItem;
    private readonly ToolStripMenuItem _breakItem;
    private readonly ToolStripMenuItem _stopItem;
    private readonly ToolStripMenuItem _autoCycleItem;

    private State _state = State.Idle;
    private DateTime _endsAt;
    private FightOverlay? _fight;
    private bool _lockPaused;
    private TimeSpan _pausedRemaining;

    private TimeSpan WorkLength => TimeSpan.FromMinutes(_settings.WorkMinutes);
    private TimeSpan BreakLength => TimeSpan.FromMinutes(_settings.BreakMinutes);

    public TrayContext(TimeSpan? immediateFight = null, TimeSpan? testWork = null)
    {
        SoundFx.Enabled = _settings.SoundEffects;
        Music.Enabled = _settings.Music;

        var menu = new ContextMenuStrip();
        _startItem = new ToolStripMenuItem("", null, (_, _) => StartWork());
        _breakItem = new ToolStripMenuItem("", null, (_, _) => StartBreak(BreakLength));
        _stopItem = new ToolStripMenuItem("Stop", null, (_, _) => StopAll()) { Enabled = false };
        _autoCycleItem = new ToolStripMenuItem("Auto-restart after break") { CheckOnClick = true };
        menu.Items.Add(_startItem);
        menu.Items.Add(_breakItem);
        menu.Items.Add(new ToolStripMenuItem("Demo fight (1 min)", null, (_, _) => StartBreak(TimeSpan.FromSeconds(60))));
        menu.Items.Add(_stopItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(DurationMenu("Work length", new[] { 15, 20, 25, 30, 45, 60 },
            () => _settings.WorkMinutes, m => _settings.WorkMinutes = m));
        menu.Items.Add(DurationMenu("Break length", new[] { 3, 5, 10, 15 },
            () => _settings.BreakMinutes, m => _settings.BreakMinutes = m));
        menu.Items.Add(_autoCycleItem);
        var soundItem = new ToolStripMenuItem("Sound effects") { CheckOnClick = true, Checked = _settings.SoundEffects };
        soundItem.CheckedChanged += (_, _) =>
        {
            SoundFx.Enabled = soundItem.Checked;
            _settings.SoundEffects = soundItem.Checked;
            _settings.Save();
        };
        menu.Items.Add(soundItem);
        var musicItem = new ToolStripMenuItem("Music") { CheckOnClick = true, Checked = _settings.Music };
        musicItem.CheckedChanged += (_, _) =>
        {
            Music.Enabled = musicItem.Checked;
            _settings.Music = musicItem.Checked;
            _settings.Save();
            if (!musicItem.Checked) Music.Stop();   // silence mid-fight too
        };
        menu.Items.Add(musicItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => ExitApp()));
        UpdateDurationLabels();

        string icoPath = Path.Combine(AppContext.BaseDirectory, "assets", "avp.ico");
        _tray = new NotifyIcon
        {
            Icon = File.Exists(icoPath) ? new Icon(icoPath) : Sprites.BuildTrayIcon(),
            Text = "AVP — idle",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => { if (_state == State.Idle) StartWork(); };

        _countdown.Tick += (_, _) => OnCountdownTick();
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
        if (immediateFight is { } d) StartBreak(d);
        if (testWork is { } w) StartWork(w);   // diagnostic: short work session
        return;

        ToolStripMenuItem DurationMenu(string title, int[] choices,
            Func<int> get, Action<int> set)
        {
            var parent = new ToolStripMenuItem(title);
            foreach (int m in choices)
            {
                var item = new ToolStripMenuItem($"{m} min") { Checked = get() == m };
                item.Click += (_, _) =>
                {
                    set(m);
                    _settings.Save();
                    foreach (ToolStripMenuItem sib in parent.DropDownItems)
                        sib.Checked = sib == item;
                    UpdateDurationLabels();
                };
                parent.DropDownItems.Add(item);
            }
            return parent;
        }
    }

    private void UpdateDurationLabels()
    {
        _startItem.Text = $"Start pomodoro ({_settings.WorkMinutes} min)";
        _breakItem.Text = $"Start break fight now ({_settings.BreakMinutes} min)";
    }

    private void StartWork(TimeSpan? overrideLength = null)
    {
        AbortFight();
        _state = State.Working;
        _endsAt = DateTime.Now + (overrideLength ?? WorkLength);
        _countdown.Start();
        _startItem.Enabled = false;
        _stopItem.Enabled = true;
        UpdateTooltip();
        _tray.ShowBalloonTip(3000, "AVP",
            $"Pomodoro started — {_settings.WorkMinutes} minutes of focus.", ToolTipIcon.Info);
    }

    private void StartBreak(TimeSpan length)
    {
        AbortFight();
        _state = State.Break;
        _endsAt = DateTime.Now + length;
        _countdown.Start();
        _startItem.Enabled = false;
        _stopItem.Enabled = true;
        UpdateTooltip();

        try
        {
            _fight = new FightOverlay(length);
            _fight.FightFinished += (_, _) => _fight = null;
            _fight.Show();
            Log.Write($"fight shown ({length.TotalSeconds:F0}s)");
        }
        catch (Exception ex)
        {
            Log.Write($"fight failed to start: {ex}");
        }
    }

    private void OnSessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) PauseForLock();
        else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock) ResumeFromLock();
    }

    private void PauseForLock()
    {
        if (_state == State.Idle || _lockPaused) return;
        _lockPaused = true;
        _pausedRemaining = _endsAt - DateTime.Now;
        if (_pausedRemaining < TimeSpan.Zero) _pausedRemaining = TimeSpan.Zero;
        _countdown.Stop();
        AbortFight();   // nobody is watching; the fight resumes on unlock
        _tray.Text = $"AVP — paused (locked), {_pausedRemaining:mm\\:ss} left";
        Log.Write($"screen locked; {_state} paused with {_pausedRemaining:mm\\:ss} left");
    }

    private void ResumeFromLock()
    {
        if (!_lockPaused) return;
        _lockPaused = false;
        Log.Write($"screen unlocked; resuming {_state} with {_pausedRemaining:mm\\:ss} left");
        if (_state == State.Break && _pausedRemaining > TimeSpan.FromSeconds(10))
        {
            StartBreak(_pausedRemaining);   // restart the fight for what's left
        }
        else
        {
            _endsAt = DateTime.Now + _pausedRemaining;
            _countdown.Start();
            UpdateTooltip();
        }
    }

    private void OnCountdownTick()
    {
        if (DateTime.Now < _endsAt)
        {
            UpdateTooltip();
            return;
        }

        if (_state == State.Working)
        {
            Log.Write($"work ended; starting break ({_settings.BreakMinutes} min)");
            // the fight must start even if the notification fails
            try
            {
                _tray.ShowBalloonTip(4000, "AVP",
                    $"Work session over — the hunt begins. Break: {_settings.BreakMinutes} minutes.", ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                Log.Write($"balloon failed: {ex.Message}");
            }
            StartBreak(BreakLength);
        }
        else if (_state == State.Break)
        {
            AbortFight();
            if (_autoCycleItem.Checked)
            {
                StartWork();
            }
            else
            {
                StopAll();
                _tray.ShowBalloonTip(4000, "AVP", "Break over man, BREAK OVER!... back to work", ToolTipIcon.Info);
            }
        }
    }

    private void StopAll()
    {
        AbortFight();
        _countdown.Stop();
        _lockPaused = false;
        _state = State.Idle;
        _startItem.Enabled = true;
        _stopItem.Enabled = false;
        _tray.Text = "AVP — idle";
    }

    private void AbortFight()
    {
        if (_fight is { } f)
        {
            _fight = null;
            f.Abort();
        }
    }

    private void UpdateTooltip()
    {
        var left = _endsAt - DateTime.Now;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        string label = _state == State.Working ? "work" : "break";
        _tray.Text = $"AVP — {label} {left:mm\\:ss} left";
    }

    private void ExitApp()
    {
        // SystemEvents holds a static reference; detach or the context leaks
        Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
        AbortFight();
        SoundFx.CloseAll();
        _countdown.Stop();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }
}

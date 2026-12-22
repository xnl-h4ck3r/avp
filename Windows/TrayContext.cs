using Microsoft.Win32;

namespace Avp;

/// <summary>The tray icon, its menu, and the windows it opens. Behavior
/// lives in <see cref="AppController"/>.</summary>
internal sealed class TrayContext : ApplicationContext, IShell
{
    private readonly NotifyIcon _tray;
    private readonly PanelWindow _panel;
    private readonly WinAudio _audio;
    private readonly SpriteSet _art = new();
    private readonly System.Windows.Forms.Timer _heartbeat = new() { Interval = 500 };
    private readonly RegisteredWaitHandle _openPanelWait;
    private readonly Icon _idleIcon;
    private Icon? _liveIcon;
    private object? _iconState;
    private FightOverlay? _fight;

    private readonly ToolStripMenuItem _start, _breakNow, _pause, _skip, _extend, _stop, _demo;

    public AppController App { get; }
    private Settings Settings => App.Settings;

    public TrayContext(EventWaitHandle openPanel)
    {
        App = new AppController(this);
        _audio = new WinAudio(Settings);

        _start = Item("", () => App.Perform(PanelAction.Primary));
        _breakNow = Item("", () => App.Pomodoro.StartBreak());
        _pause = Item("Pause", () => App.Perform(PanelAction.Primary));
        _skip = Item("Skip to break", () => App.Perform(PanelAction.Skip));
        _extend = Item("Add 5 minutes", () => App.Perform(PanelAction.Extend));
        _stop = Item("Stop", () => App.Perform(PanelAction.Stop));
        _demo = Item("Demo fight (1 min)", () => App.Perform(PanelAction.Demo));
        var menu = BuildMenu();

        _panel = new PanelWindow(new ControlPanel(App.Pomodoro, Settings, App.Stats, _art));
        _panel.Action += a =>
        {
            if (a == PanelAction.Menu) menu.Show(Cursor.Position);
            else App.Perform(a);
        };

        string ico = Path.Combine(AppContext.BaseDirectory, "assets", "avp.ico");
        _idleIcon = File.Exists(ico) ? new Icon(ico, SystemInformation.SmallIconSize) : SystemIcons.Application;
        _tray = new NotifyIcon { Icon = _idleIcon, Text = "AVP", ContextMenuStrip = menu, Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) _panel.Toggle(); };

        _heartbeat.Tick += (_, _) => App.Tick();
        _heartbeat.Start();
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        _openPanelWait = ThreadPool.RegisterWaitForSingleObject(openPanel,
            (_, _) => _panel.BeginInvoke(ShowPanel), null, Timeout.Infinite, executeOnlyOnce: false);
        Refresh();
    }

    public void ShowPanel() => _panel.ShowPanel();

    // ---------- menu ----------

    private static ToolStripMenuItem Item(string text, Action click) => new(text, null, (_, _) => click());

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[]
        {
            _start, _pause, _breakNow, _skip, _extend, _stop, new ToolStripSeparator(), _demo, new ToolStripSeparator(),
            Choice("Work length", [15, 20, 25, 30, 45, 50, 60, 90], m => $"{m} min", () => Settings.WorkMinutes, v => Settings.WorkMinutes = v),
            Choice("Break length", [3, 5, 10, 15], m => $"{m} min", () => Settings.BreakMinutes, v => Settings.BreakMinutes = v),
            Choice("Long break length", [10, 15, 20, 30], m => $"{m} min", () => Settings.LongBreakMinutes, v => Settings.LongBreakMinutes = v),
            Choice("Long break after", [0, 2, 3, 4, 5, 6], n => n == 0 ? "Never" : $"{n} pomodoros", () => Settings.LongBreakEvery, v => Settings.LongBreakEvery = v),
            Check("Auto-restart after break", () => Settings.AutoCycle, v => Settings.AutoCycle = v),
            new ToolStripSeparator(),
            Choice("Fighter size", [FightSize.Small, FightSize.Normal, FightSize.Large], s => s.ToString(), () => Settings.FightSize, v => Settings.FightSize = v),
            Choice("Fight on", [FightScreen.Primary, FightScreen.Cursor], s => s == FightScreen.Primary ? "Main screen" : "Screen with the mouse", () => Settings.FightScreen, v => Settings.FightScreen = v),
            Check("No fights over full-screen apps", () => Settings.QuietInFullScreen, v => Settings.QuietInFullScreen = v),
            Check("Sound effects", () => Settings.SoundEffects, v => Settings.SoundEffects = v),
            Check("Music", () => Settings.Music, v => { Settings.Music = v; if (!v) _audio.StopMusic(); }),
            Check("Show notifications", () => Settings.Notifications, v => Settings.Notifications = v),
            Check("Start with Windows", () => WinShell.StartsWithWindows, v => WinShell.StartsWithWindows = v),
            new ToolStripSeparator(),
            Item("Exit", ExitThread),
        });
        menu.Opening += (_, _) => UpdateMenu();
        return menu;
    }

    private void UpdateMenu()
    {
        var p = App.Pomodoro;
        bool idle = p.Session == Session.Idle;
        _start.Text = $"Start pomodoro ({Settings.WorkMinutes} min)";
        _breakNow.Text = "Start break fight now";
        _pause.Text = p.IsPaused ? "Resume" : "Pause";
        _skip.Text = p.IsBreak ? "Skip the rest of the break" : "Skip to break";
        _start.Visible = _breakNow.Visible = idle;
        _pause.Visible = _skip.Visible = _extend.Visible = _stop.Visible = !idle;
        _demo.Enabled = !p.IsBreak;
    }

    /// <summary>Submenu of alternatives. A value set by hand in
    /// settings.json that isn't on the list is shown too.</summary>
    private ToolStripMenuItem Choice<T>(string title, T[] options, Func<T, string> label, Func<T> get, Action<T> set) where T : notnull
    {
        var parent = new ToolStripMenuItem(title);
        if (!options.Contains(get())) options = options.Append(get()).Order().ToArray();
        foreach (T o in options)
            parent.DropDownItems.Add(new ToolStripMenuItem(label(o), null, (_, _) => { set(o); Settings.Save(); Refresh(); }) { Tag = o });
        parent.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in parent.DropDownItems) i.Checked = i.Tag!.Equals(get());
        };
        return parent;
    }

    private ToolStripMenuItem Check(string title, Func<bool> get, Action<bool> set)
    {
        var item = new ToolStripMenuItem(title) { Checked = get() };
        item.Click += (_, _) => { set(!get()); Settings.Save(); item.Checked = get(); };
        return item;
    }

    // ---------- IShell ----------

    public bool IsFullScreenBusy => WinShell.IsFullScreenBusy;

    public void Notify(string message)
    {
        try { _tray.ShowBalloonTip(4000, "AVP", message, ToolTipIcon.Info); }
        catch (Exception ex) { Log.Write($"notification failed: {ex.Message}"); }
    }

    public void ShowFight(FightOptionsBase options)
    {
        StopFight();
        var fight = new FightOverlay(options, Settings, _art, _audio);
        fight.Ended += winner =>
        {
            if (_fight == fight) _fight = null;
            App.FightEnded(winner);
        };
        _fight = fight;
        fight.Show();
    }

    public void StopFight()
    {
        var f = _fight;
        _fight = null;
        if (f == null) return;
        f.Close();
        _audio.StopMusic();
    }

    public void Refresh()
    {
        if (_tray == null || _panel == null) return;    // still constructing
        string tip = App.Tooltip;
        if (tip == _tray.Text) return;      // nothing visible changed since the last beat
        _tray.Text = tip;
        object state = TrayArt.StateOf(App.Pomodoro);
        if (!state.Equals(_iconState))
        {
            _iconState = state;
            var old = _liveIcon;
            _liveIcon = App.Pomodoro.Session == Session.Idle ? null : DrawIcon();
            _tray.Icon = _liveIcon ?? _idleIcon;
            old?.Dispose();
        }
        _panel.Redraw();
    }

    private Icon DrawIcon()
    {
        using var art = TrayArt.Draw(App.Pomodoro, SystemInformation.SmallIconSize.Width);
        using var bmp = new Bitmap(art.Width, art.Height, art.RowBytes, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, art.GetPixels());
        nint h = bmp.GetHicon();
        using var borrowed = Icon.FromHandle(h);
        var icon = (Icon)borrowed.Clone();      // owns its handle
        WinShell.DestroyIcon(h);
        return icon;
    }

    // ---------- system events ----------

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock) App.Pomodoro.SetLocked(true);
        else if (e.Reason == SessionSwitchReason.SessionUnlock) App.Pomodoro.SetLocked(false);
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => App.ScreenChanged();

    protected override void ExitThreadCore()
    {
        // SystemEvents holds static references; detach or this leaks
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        _openPanelWait.Unregister(null);
        _heartbeat.Stop();
        StopFight();
        _tray.Visible = false;
        _tray.Dispose();
        _panel.Dispose();
        _audio.Dispose();
        _art.Dispose();
        base.ExitThreadCore();
    }
}

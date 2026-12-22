using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace AvpMac;

/// <summary>Menu-bar app: icon, menu and windows. Behavior is shared with
/// Windows through <see cref="AppController"/>.</summary>
public sealed class App : Application, IShell
{
    private readonly DispatcherTimer _heartbeat = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private AppController _app = null!;
    private MacAudio _audio = null!;
    private SpriteSet _art = null!;
    private PanelWindow? _panel;
    private TrayIcon? _tray;
    private WindowIcon? _idleIcon;
    private object? _iconState;
    private FightWindow? _fight;
    private NativeMenuItem? _primary, _breakNow, _skip, _extend, _stop, _demo;

    private Settings Settings => _app.Settings;

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _app = new AppController(this);
            _audio = new MacAudio(Settings);
            _art = new SpriteSet();
            _panel = new PanelWindow(new ControlPanel(_app.Pomodoro, Settings, _app.Stats, _art));
            _panel.Action += _app.Perform;
            try { BuildTray(); }
            catch (Exception ex) { Log.Write($"tray failed: {ex.Message}"); }

            _heartbeat.Tick += (_, _) =>
            {
                _app.Pomodoro.SetLocked(ScreenLock.IsLocked());
                _app.Tick();
            };
            _heartbeat.Start();
            Refresh();

            // --fight [seconds] | --work seconds | --tray, as on Windows
            var args = desktop.Args ?? [];
            int Seconds(string flag) => Array.IndexOf(args, flag) is >= 0 and var i && i + 1 < args.Length
                && int.TryParse(args[i + 1], out int s) ? s : 0;
            if (args.Contains("--fight"))
                _app.Pomodoro.StartBreak(TimeSpan.FromSeconds(Seconds("--fight") is > 0 and var s ? s : 300));
            else if (Seconds("--work") is > 0 and var w) _app.Pomodoro.StartWork(TimeSpan.FromSeconds(w));
            else if (!args.Contains("--tray")) _panel.ShowPanel();
        }
        base.OnFrameworkInitializationCompleted();
    }

    // ---------- menu ----------

    private void BuildTray()
    {
        _primary = Item("", () => _app.Perform(PanelAction.Primary));
        _breakNow = Item("Start break fight now", () => _app.Pomodoro.StartBreak());
        _skip = Item("Skip", () => _app.Perform(PanelAction.Skip));
        _extend = Item("Add 5 minutes", () => _app.Perform(PanelAction.Extend));
        _stop = Item("Stop", () => _app.Perform(PanelAction.Stop));
        _demo = Item("Demo fight (1 min)", () => _app.Perform(PanelAction.Demo));

        var menu = new NativeMenu();
        foreach (var i in new NativeMenuItemBase[]
        {
            Item("Show panel", () => _panel!.ShowPanel()), new NativeMenuItemSeparator(),
            _primary, _breakNow, _skip, _extend, _stop, _demo, new NativeMenuItemSeparator(),
            Choice("Work length", [15, 20, 25, 30, 45, 50, 60, 90], m => $"{m} min", () => Settings.WorkMinutes, v => Settings.WorkMinutes = v),
            Choice("Break length", [3, 5, 10, 15], m => $"{m} min", () => Settings.BreakMinutes, v => Settings.BreakMinutes = v),
            Choice("Long break length", [10, 15, 20, 30], m => $"{m} min", () => Settings.LongBreakMinutes, v => Settings.LongBreakMinutes = v),
            Choice("Long break after", [0, 2, 3, 4, 5, 6], n => n == 0 ? "Never" : $"{n} pomodoros", () => Settings.LongBreakEvery, v => Settings.LongBreakEvery = v),
            Check("Auto-restart after break", () => Settings.AutoCycle, v => Settings.AutoCycle = v),
            new NativeMenuItemSeparator(),
            Choice("Fighter size", [FightSize.Small, FightSize.Normal, FightSize.Large], s => s.ToString(), () => Settings.FightSize, v => Settings.FightSize = v),
            Check("Sound effects", () => Settings.SoundEffects, v => Settings.SoundEffects = v),
            Check("Music", () => Settings.Music, v => { Settings.Music = v; if (!v) _audio.StopMusic(); }),
            Check("Show notifications", () => Settings.Notifications, v => Settings.Notifications = v),
            new NativeMenuItemSeparator(),
            Item("Exit", Exit),
        }) menu.Add(i);

        _idleIcon = new WindowIcon(Path.Combine(AppContext.BaseDirectory, "assets", "Logo.png"));
        _tray = new TrayIcon { Icon = _idleIcon, ToolTipText = "AVP", Menu = menu, IsVisible = true };
    }

    private static NativeMenuItem Item(string text, Action click)
    {
        var it = new NativeMenuItem(text);
        it.Click += (_, _) => click();
        return it;
    }

    private NativeMenuItem Choice<T>(string title, T[] options, Func<T, string> label, Func<T> get, Action<T> set) where T : notnull
    {
        var parent = new NativeMenuItem(title) { Menu = new NativeMenu() };
        if (!options.Contains(get())) options = options.Append(get()).Order().ToArray();
        foreach (T o in options)
        {
            var item = new NativeMenuItem(label(o)) { ToggleType = NativeMenuItemToggleType.Radio, IsChecked = o.Equals(get()) };
            item.Click += (_, _) =>
            {
                set(o);
                Settings.Save();
                foreach (var sib in parent.Menu!.Items.OfType<NativeMenuItem>()) sib.IsChecked = sib == item;
                Refresh();
            };
            parent.Menu.Add(item);
        }
        return parent;
    }

    private NativeMenuItem Check(string title, Func<bool> get, Action<bool> set)
    {
        var item = new NativeMenuItem(title) { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = get() };
        item.Click += (_, _) => { set(!get()); Settings.Save(); item.IsChecked = get(); };
        return item;
    }

    // ---------- IShell ----------

    public bool IsFullScreenBusy => false;      // full-screen apps have their own Space

    public void Notify(string message) => AvpMac.Notify.Show(message);

    public void ShowFight(FightOptionsBase options)
    {
        StopFight();
        var fight = new FightWindow(options, Settings, _art, _audio);
        fight.Ended += winner =>
        {
            if (_fight == fight) _fight = null;
            _app.FightEnded(winner);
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
        if (_panel == null) return;     // still constructing
        _panel.Redraw();
        if (_tray == null) return;
        var p = _app.Pomodoro;
        bool idle = p.Session == Session.Idle;
        _tray.ToolTipText = _app.Tooltip;
        _primary!.Header = idle ? $"Start pomodoro ({Settings.WorkMinutes} min)" : p.IsPaused ? "Resume" : "Pause";
        _breakNow!.IsEnabled = idle;
        _skip!.IsEnabled = _extend!.IsEnabled = _stop!.IsEnabled = !idle;
        _demo!.IsEnabled = !p.IsBreak;

        object state = TrayArt.StateOf(p);
        if (state.Equals(_iconState)) return;
        _iconState = state;
        if (idle) { _tray.Icon = _idleIcon; return; }
        using var art = TrayArt.Draw(p, 44);
        using var png = art.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        using var ms = new MemoryStream(png.ToArray());
        _tray.Icon = new WindowIcon(ms);
    }

    private void Exit()
    {
        _heartbeat.Stop();
        StopFight();
        if (_tray != null) _tray.IsVisible = false;
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}

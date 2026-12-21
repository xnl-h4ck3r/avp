using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace AvpMac;

/// <summary>
/// The stage on macOS: a transparent click-through window across the screen,
/// standing on the Dock. All choreography lives in <see cref="FightScene"/>.
/// </summary>
public sealed class FightWindow : Window
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly FightScene _scene;
    private double _last;

    /// <summary>The fight played to its end.</summary>
    public event Action<Side>? Ended;

    public FightWindow(FightOptionsBase o, Settings settings, SpriteSet art, IFightAudio audio)
    {
        var screen = Screens.Primary ?? Screens.All[0];
        double dpi = screen.Scaling;
        var full = screen.Bounds;

        // whole device pixels per unit keeps the pixel art crisp
        double fit = Math.Min(full.Height / 480.0, full.Width / 560.0);
        double size = settings.FightSize switch { FightSize.Small => 0.6, FightSize.Large => 1.45, _ => 1 };
        int scale = Math.Clamp((int)Math.Round(Math.Floor(fit) * size), 1, Math.Max(1, full.Width / 480));

        _scene = new FightScene(new FightOptions
        {
            Duration = o.Duration, ClockOffset = o.ClockOffset, StageWidth = full.Width / (float)scale,
            AlienWins = o.AlienWins, PredatorWins = o.PredatorWins,
        }, art, audio);

        var view = new SkiaView(c =>
        {
            c.Scale((float)(scale / dpi));
            _scene.Draw(c, scale);
        });

        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Topmost = true;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        Content = view;
        int height = (int)(FightScene.Height * scale);
        Width = full.Width / dpi;
        Height = height / dpi;
        Position = new PixelPoint(full.X, screen.WorkingArea.Bottom - height);
        Log.Write($"overlay: {full.Width}x{height} at {Position}, scale {scale}, dpi {dpi}");

        Opened += (_, _) => { MakeClickThrough(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
        _timer.Tick += (_, _) =>
        {
            double now = _clock.Elapsed.TotalSeconds;
            _scene.Advance(now - _last);
            _last = now;
            if (_scene.Finished)
            {
                Log.Write($"fight over: {_scene.Winner} won");
                Close();
                Ended?.Invoke(_scene.Winner);
            }
            else view.InvalidateVisual();
        };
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
            if (TryGetPlatformHandle() is { Handle: not 0 } h)
                ObjcMsgSendBool(h.Handle, SelRegisterName("setIgnoresMouseEvents:"), true);
        }
        catch (Exception ex)
        {
            Log.Write($"click-through failed: {ex.Message}");    // the overlay eats clicks
        }
    }
}

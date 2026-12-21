using System.Diagnostics;

namespace Avp;

/// <summary>
/// The stage: a click-through window across the full width of the screen,
/// standing on the taskbar. All choreography lives in <see cref="FightScene"/>.
/// </summary>
internal sealed class FightOverlay : LayeredWindow
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };  // ~60 fps
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly FightScene _scene;
    private readonly int _scale;
    private double _last;
    private int _frames;

    /// <summary>The fight played to its end.</summary>
    public event Action<Side>? Ended;

    public FightOverlay(FightOptionsBase o, Settings settings, SpriteSet art, IFightAudio audio)
    {
        var screen = settings.FightScreen == FightScreen.Cursor
            ? Screen.FromPoint(Cursor.Position) : Screen.PrimaryScreen!;
        var full = screen.Bounds;

        // Whole pixels per unit keeps the pixel art crisp; on narrow or
        // portrait screens the width is the limit.
        double fit = Math.Min(full.Height / 480.0, full.Width / 560.0);
        double size = settings.FightSize switch { FightSize.Small => 0.6, FightSize.Large => 1.45, _ => 1 };
        _scale = Math.Clamp((int)Math.Round(Math.Floor(fit) * size), 1, Math.Max(1, full.Width / 480));

        // a taskbar at the bottom is the arena floor, else the screen edge
        int floor = screen.WorkingArea.Bottom;
        int height = Math.Min((int)(FightScene.Height * _scale), floor - full.Top);
        SetCanvas(new Rectangle(full.Left, floor - height, full.Width, height));

        _scene = new FightScene(new FightOptions
        {
            Duration = o.Duration, ClockOffset = o.ClockOffset, StageWidth = full.Width / (float)_scale,
            AlienWins = o.AlienWins, PredatorWins = o.PredatorWins,
        }, art, audio);
        Log.Write($"overlay: {Bounds}, scale {_scale}");
        _timer.Tick += (_, _) => Frame();
    }

    protected override bool ShowWithoutActivation => true;
    protected override int ExtraExStyle => 0x20 /* TRANSPARENT: click-through */ | 0x08000000 /* NOACTIVATE */;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _timer.Start();
    }

    private void Frame()
    {
        double now = _clock.Elapsed.TotalSeconds;
        _scene.Advance(now - _last);
        _last = now;
        _frames++;
        if (_scene.Finished)
        {
            Log.Write($"fight over: {_scene.Winner} won, {_frames / now:F0} fps");
            Close();
            Ended?.Invoke(_scene.Winner);
            return;
        }
        var (l, r) = _scene.ActiveSpan();
        int left = (int)(l * _scale), right = (int)Math.Ceiling(r * _scale);
        Render(Rectangle.FromLTRB(left, 0, right, Height), c =>
        {
            // sit on the floor even if the window had to be cut short
            c.Translate(0, Height - FightScene.Height * _scale);
            c.Scale(_scale);
            _scene.Draw(c, _scale);
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}

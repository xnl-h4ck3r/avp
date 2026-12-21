using SkiaSharp;

namespace Avp.Core;

public enum PanelAction { None, Primary, Skip, Extend, Stop, Demo, Menu, Close }

/// <summary>
/// The pop-up panel behind the tray icon: the countdown, transport buttons,
/// today's numbers and the all-time score. Drawn here for both platforms;
/// hosts show the pixels, forward the pointer and act on <see cref="HitTest"/>.
/// The strip under the clock is the hunt: the two close in on each other as
/// the session runs, and meet when the break — the fight — begins.
/// </summary>
public sealed class ControlPanel
{
    public const int Width = 320, Height = 452;

    private static readonly SKColor Back = new(16, 19, 26), Card = new(26, 31, 41), Edge = new(48, 56, 71),
        Ink = new(236, 240, 246), Muted = new(150, 160, 178), Faint = new(62, 71, 88);

    private readonly Pomodoro _pomodoro;
    private readonly Settings _settings;
    private readonly Stats _stats;
    private readonly SpriteSet _art;
    private readonly List<(SKRect Rect, PanelAction Action)> _hot = new();
    private readonly List<(SKRect Rect, DateTime Day)> _days = new();
    private SKPoint _mouse = new(-1, -1);

    public ControlPanel(Pomodoro pomodoro, Settings settings, Stats stats, SpriteSet art)
    {
        _pomodoro = pomodoro;
        _settings = settings;
        _stats = stats;
        _art = art;
    }

    public PanelAction HitTest(float x, float y)
    {
        foreach (var (r, a) in _hot) if (r.Contains(x, y)) return a;
        return PanelAction.None;
    }

    /// <summary>Track the pointer (negative = left the panel).</summary>
    public void PointerAt(float x, float y) => _mouse = new(x, y);

    public void Draw(SKCanvas c)
    {
        _hot.Clear();
        _days.Clear();
        using var p = new SKPaint { IsAntialias = true };
        var body = SKRect.Create(0.5f, 0.5f, Width - 1, Height - 1);
        p.Color = Back;
        c.DrawRoundRect(body, 12, 12, p);
        p.Color = Edge;
        p.IsStroke = true;
        c.DrawRoundRect(body, 12, 12, p);
        p.IsStroke = false;

        DrawHeader(c, p);
        DrawClock(c, p);
        DrawHunt(c, p);
        DrawButtons(c, p);
        DrawStats(c, p);
        DrawScore(c, p);
    }

    private SKColor Accent => _pomodoro.IsPaused ? TrayArt.Paused
        : _pomodoro.IsBreak ? TrayArt.Break : TrayArt.Work;

    private void DrawHeader(SKCanvas c, SKPaint p)
    {
        const float w = 74;
        p.FilterQuality = SKFilterQuality.Medium;
        p.Color = SKColors.White;
        c.DrawImage(_art.Logo, SKRect.Create(16, 13, w, w * _art.Logo.Height / _art.Logo.Width), p);
        IconButton(c, p, SKRect.Create(Width - 72, 12, 26, 26), PanelAction.Menu);
        IconButton(c, p, SKRect.Create(Width - 40, 12, 26, 26), PanelAction.Close);
    }

    private void IconButton(SKCanvas c, SKPaint p, SKRect r, PanelAction action)
    {
        bool hover = r.Contains(_mouse);
        _hot.Add((r, action));
        if (hover) { p.Color = Card; c.DrawRoundRect(r, 6, 6, p); }
        p.Color = hover ? Ink : Muted;
        p.StrokeWidth = 1.8f;
        p.IsStroke = true;
        p.StrokeCap = SKStrokeCap.Round;
        float x = r.MidX, y = r.MidY;
        if (action == PanelAction.Close)
        {
            c.DrawLine(x - 4, y - 4, x + 4, y + 4, p);
            c.DrawLine(x - 4, y + 4, x + 4, y - 4, p);
        }
        else
            for (int i = -1; i <= 1; i++) c.DrawLine(x - 5, y + i * 4, x + 5, y + i * 4, p);
        p.IsStroke = false;
    }

    private void DrawClock(SKCanvas c, SKPaint p)
    {
        bool idle = _pomodoro.Session == Session.Idle;
        string title = _pomodoro.IsPaused ? "PAUSED" : _pomodoro.Session switch
        {
            Session.Work => "THE HUNT IS ON",
            Session.ShortBreak => "FIGHT BREAK",
            Session.LongBreak => "LONG FIGHT BREAK",
            _ => "READY TO HUNT",
        };
        PixelFont.Draw(c, title, Width / 2f, 58, 1.5f, idle ? Muted : Accent, 0.5f);
        string clock = Pomodoro.Format(idle ? _pomodoro.LengthOf(Session.Work) : _pomodoro.Remaining);
        PixelFont.Draw(c, clock, Width / 2f, 80, clock.Length > 5 ? 5 : 7, idle ? Muted : Ink, 0.5f);

        // one pip per pomodoro until the long break
        int n = _settings.LongBreakEvery;
        if (n <= 1) return;
        float x = Width / 2f - (n - 1) * 8;
        for (int i = 0; i < n; i++)
        {
            bool done = i < _pomodoro.CompletedInSet;
            p.Color = done ? TrayArt.Work : Faint;
            c.DrawCircle(x + i * 16, 146, 4, p);
        }
    }

    private void DrawHunt(SKCanvas c, SKPaint p)
    {
        const float left = 16, right = Width - 16, floor = 214;
        double prog = _pomodoro.Session switch
        {
            Session.Idle => 0,
            Session.Work => _pomodoro.Progress,
            _ => 1,
        };
        p.Color = Faint;
        c.DrawRect(left, floor, right - left, 1.5f, p);
        p.Color = Accent;
        float half = (right - left) / 2 * (float)(_pomodoro.IsBreak ? 1 - _pomodoro.Progress : prog);
        if (_pomodoro.IsBreak) c.DrawRect(Width / 2f - half, floor, half * 2, 1.5f, p);
        else { c.DrawRect(left, floor, half, 1.5f, p); c.DrawRect(right - half, floor, half, 1.5f, p); }

        const float s = 0.5f;       // map units to panel pixels
        float travel = (right - left) / 2 - 62;
        void Hunter(SpriteSet.Character who, int dir, bool dim)
        {
            float moved = travel * (float)prog;
            var f = who.Walk[(int)(moved / 3) % who.Walk.Length];
            float x = dir > 0 ? left + 40 + moved : right - 40 - moved;
            c.Save();
            c.Translate(x, floor);
            c.Scale(dir * s, s);
            using var sp = new SKPaint { FilterQuality = SKFilterQuality.Medium, Color = SKColors.White.WithAlpha((byte)(dim ? 110 : 255)) };
            c.DrawImage(f.Image, SKRect.Create(-f.BodyX, -f.H, f.W, f.H), sp);
            c.Restore();
        }
        bool idle = _pomodoro.Session == Session.Idle || _pomodoro.IsPaused;
        Hunter(_art.Alien, 1, idle);
        Hunter(_art.Predator, -1, idle);
    }

    private void DrawButtons(SKCanvas c, SKPaint p)
    {
        const float y = 228, h = 34;
        if (_pomodoro.Session == Session.Idle)
        {
            Button(c, p, SKRect.Create(16, y, 196, h), "START HUNT", PanelAction.Primary, true);
            Button(c, p, SKRect.Create(220, y, 84, h), "DEMO", PanelAction.Demo, false);
            return;
        }
        Button(c, p, SKRect.Create(16, y, 96, h), _pomodoro.IsPaused ? "RESUME" : "PAUSE", PanelAction.Primary, true);
        Button(c, p, SKRect.Create(118, y, 58, h), "SKIP", PanelAction.Skip, false);
        Button(c, p, SKRect.Create(182, y, 58, h), "+5", PanelAction.Extend, false);
        Button(c, p, SKRect.Create(246, y, 58, h), "STOP", PanelAction.Stop, false);
    }

    private void Button(SKCanvas c, SKPaint p, SKRect r, string text, PanelAction action, bool primary)
    {
        _hot.Add((r, action));
        bool hover = r.Contains(_mouse);
        if (primary) p.Color = hover ? new SKColor(160, 242, 112) : TrayArt.Work;
        else p.Color = hover ? Edge : Card;
        c.DrawRoundRect(r, 7, 7, p);
        PixelFont.Draw(c, text, r.MidX, r.MidY - 5.25f, 1.5f, primary ? Back : Ink, 0.5f);
    }

    private void DrawStats(SKCanvas c, SKPaint p)
    {
        const float y = 276, h = 96;
        p.Color = Card;
        c.DrawRoundRect(16, y, Width - 32, h, 8, 8, p);

        var today = DateTime.Now;
        var day = _stats.On(today);
        int streak = _stats.Streak(today);
        PixelFont.Draw(c, "TODAY", 28, y + 12, 1.2f, Muted);
        PixelFont.Draw(c, day.Pomodoros.ToString(), 28, y + 28, 4, Ink);
        PixelFont.Draw(c, (day.FocusMinutes >= 60 ? $"{day.FocusMinutes / 60}H " : "") + $"{day.FocusMinutes % 60}M FOCUS", 28, y + 64, 1.2f, Muted);
        PixelFont.Draw(c, streak == 1 ? "1 DAY STREAK" : $"{streak} DAY STREAK", 28, y + 78, 1.2f, Muted);

        // the last seven days, today at the right
        const float x0 = 160, slot = 19, bar = 11, foot = y + 76, tall = 42;
        int max = Math.Max(4, Enumerable.Range(0, 7).Max(i => _stats.On(today.AddDays(-i)).Pomodoros));
        DateTime? hovered = null;
        for (int i = 0; i < 7; i++)
        {
            var d = today.Date.AddDays(i - 6);
            int n = _stats.On(d).Pomodoros;
            float x = x0 + i * slot;
            var hit = SKRect.Create(x - (slot - bar) / 2, y + 6, slot, h - 10);
            _days.Add((hit, d));
            bool hover = hit.Contains(_mouse);
            if (hover) hovered = d;
            p.Color = n == 0 ? Faint : hover ? new SKColor(160, 242, 112) : TrayArt.Work;
            float bh = n == 0 ? 1.5f : Math.Max(4, tall * n / max);
            using var path = new SKPath();
            using var rr = new SKRoundRect();
            float r = n == 0 ? 0 : 3;
            rr.SetRectRadii(SKRect.Create(x, foot - bh, bar, bh), [new(r, r), new(r, r), new(0, 0), new(0, 0)]);
            path.AddRoundRect(rr);
            c.DrawPath(path, p);
            PixelFont.Draw(c, "SMTWTFS"[(int)d.DayOfWeek].ToString(), x + bar / 2, foot + 6, 1.2f, i == 6 ? Ink : Muted, 0.5f);
        }
        string caption = hovered is { } hd
            ? $"{"SUNMONTUEWEDTHUFRISAT".Substring((int)hd.DayOfWeek * 3, 3)}: {_stats.On(hd).Pomodoros} HUNTS"
            : "LAST 7 DAYS";
        PixelFont.Draw(c, caption, x0, y + 12, 1.2f, hovered != null ? Ink : Muted);
    }

    private void DrawScore(SKCanvas c, SKPaint p)
    {
        const float y = 382, h = 54;
        p.Color = Card;
        c.DrawRoundRect(16, y, Width - 32, h, 8, 8, p);
        PixelFont.Draw(c, "ALIEN", 28, y + 11, 1.2f, Muted);
        PixelFont.Draw(c, "PREDATOR", Width - 28, y + 11, 1.2f, Muted, 1);
        PixelFont.Draw(c, _stats.AlienWins.ToString(), 28, y + 26, 2.4f, Ink);
        PixelFont.Draw(c, _stats.PredatorWins.ToString(), Width - 28, y + 26, 2.4f, Ink, 1);
        PixelFont.Draw(c, "WINS", Width / 2f, y + 11, 1.2f, Muted, 0.5f);

        int total = _stats.AlienWins + _stats.PredatorWins;
        const float x0 = 96, w = Width - 2 * x0;
        float split = total == 0 ? 0.5f : _stats.AlienWins / (float)total;
        split = Math.Clamp(split, 0.03f, 0.97f);
        p.Color = total == 0 ? Faint : TrayArt.Work;
        c.DrawRect(x0, y + 31, w * split - 1, 6, p);
        p.Color = total == 0 ? Faint : TrayArt.Break;
        c.DrawRect(x0 + w * split + 1, y + 31, w * (1 - split) - 1, 6, p);
    }
}

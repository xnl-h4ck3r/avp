using SkiaSharp;

namespace Avp.Core;

/// <summary>The live tray icon: minutes left over a progress bar, green
/// while working, orange on a break, gray when paused.</summary>
public static class TrayArt
{
    public static readonly SKColor Work = new(126, 224, 74), Break = new(255, 160, 60), Paused = new(168, 176, 190);

    /// <summary>What the icon shows, coarsely: redraw only when it changes.</summary>
    public static (string Text, int Bar, Session Session, bool Paused) StateOf(Pomodoro p) =>
        (Label(p.Remaining), (int)(p.Progress * 12), p.Session, p.IsPaused);

    private static string Label(TimeSpan left)
    {
        if (left.TotalSeconds < 60) return ((int)Math.Ceiling(left.TotalSeconds)).ToString();
        int m = (int)Math.Ceiling(left.TotalMinutes);
        return m > 99 ? "99" : m.ToString();
    }

    public static SKBitmap Draw(Pomodoro p, int size)
    {
        var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var c = new SKCanvas(bmp);
        c.Clear();
        c.Scale(size / 16f);
        var color = p.IsPaused ? Paused : p.IsBreak ? Break : Work;
        using var paint = new SKPaint { Color = new SKColor(14, 17, 23), IsAntialias = true };
        c.DrawRoundRect(0, 0, 16, 16, 3, 3, paint);

        string text = Label(p.Remaining);
        float px = text.Length == 1 ? 1.35f : 1.2f;
        PixelFont.Draw(c, text, 8, 6.6f - px * PixelFont.GlyphHeight / 2, px, p.IsPaused ? Paused : SKColors.White, 0.5f);

        paint.Color = color.WithAlpha(70);
        c.DrawRect(2, 12.2f, 12, 2, paint);
        paint.Color = color;
        c.DrawRect(2, 12.2f, (float)(12 * (1 - p.Progress)), 2, paint);
        return bmp;
    }
}

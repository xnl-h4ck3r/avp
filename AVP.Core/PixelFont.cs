using SkiaSharp;

namespace Avp.Core;

/// <summary>A 5x7 arcade font drawn as rectangles, so text looks the same on
/// every platform without shipping or finding a font. Upper case only;
/// lower case is folded up.</summary>
public static class PixelFont
{
    public const int GlyphHeight = 7;

    // five column bytes per glyph, bit 0 = top row
    private static readonly Dictionary<char, byte[]> Glyphs = new()
    {
        ['0'] = [0x3E, 0x51, 0x49, 0x45, 0x3E], ['1'] = [0x00, 0x42, 0x7F, 0x40, 0x00],
        ['2'] = [0x72, 0x49, 0x49, 0x49, 0x46], ['3'] = [0x21, 0x41, 0x49, 0x4D, 0x33],
        ['4'] = [0x18, 0x14, 0x12, 0x7F, 0x10], ['5'] = [0x27, 0x45, 0x45, 0x45, 0x39],
        ['6'] = [0x3C, 0x4A, 0x49, 0x49, 0x31], ['7'] = [0x41, 0x21, 0x11, 0x09, 0x07],
        ['8'] = [0x36, 0x49, 0x49, 0x49, 0x36], ['9'] = [0x46, 0x49, 0x49, 0x29, 0x1E],
        ['A'] = [0x7C, 0x12, 0x11, 0x12, 0x7C], ['B'] = [0x7F, 0x49, 0x49, 0x49, 0x36],
        ['C'] = [0x3E, 0x41, 0x41, 0x41, 0x22], ['D'] = [0x7F, 0x41, 0x41, 0x41, 0x3E],
        ['E'] = [0x7F, 0x49, 0x49, 0x49, 0x41], ['F'] = [0x7F, 0x09, 0x09, 0x09, 0x01],
        ['G'] = [0x3E, 0x41, 0x41, 0x51, 0x73], ['H'] = [0x7F, 0x08, 0x08, 0x08, 0x7F],
        ['I'] = [0x00, 0x41, 0x7F, 0x41, 0x00], ['J'] = [0x20, 0x40, 0x41, 0x3F, 0x01],
        ['K'] = [0x7F, 0x08, 0x14, 0x22, 0x41], ['L'] = [0x7F, 0x40, 0x40, 0x40, 0x40],
        ['M'] = [0x7F, 0x02, 0x1C, 0x02, 0x7F], ['N'] = [0x7F, 0x04, 0x08, 0x10, 0x7F],
        ['O'] = [0x3E, 0x41, 0x41, 0x41, 0x3E], ['P'] = [0x7F, 0x09, 0x09, 0x09, 0x06],
        ['Q'] = [0x3E, 0x41, 0x51, 0x21, 0x5E], ['R'] = [0x7F, 0x09, 0x19, 0x29, 0x46],
        ['S'] = [0x26, 0x49, 0x49, 0x49, 0x32], ['T'] = [0x01, 0x01, 0x7F, 0x01, 0x01],
        ['U'] = [0x3F, 0x40, 0x40, 0x40, 0x3F], ['V'] = [0x1F, 0x20, 0x40, 0x20, 0x1F],
        ['W'] = [0x3F, 0x40, 0x38, 0x40, 0x3F], ['X'] = [0x63, 0x14, 0x08, 0x14, 0x63],
        ['Y'] = [0x03, 0x04, 0x78, 0x04, 0x03], ['Z'] = [0x61, 0x51, 0x49, 0x45, 0x43],
        [':'] = [0x00, 0x36, 0x36, 0x00, 0x00], ['.'] = [0x00, 0x60, 0x60, 0x00, 0x00],
        ['!'] = [0x00, 0x5F, 0x5F, 0x00, 0x00], ['?'] = [0x02, 0x01, 0x59, 0x09, 0x06],
        ['-'] = [0x08, 0x08, 0x08, 0x08, 0x08], ['+'] = [0x08, 0x08, 0x3E, 0x08, 0x08],
        ['/'] = [0x60, 0x10, 0x08, 0x04, 0x03], ['\''] = [0x00, 0x07, 0x00, 0x00, 0x00],
        [','] = [0x00, 0x50, 0x30, 0x00, 0x00],
    };

    /// <summary>First column and column count of the glyph's ink. Digits keep
    /// a fixed width so clocks don't wobble.</summary>
    private static (int First, int Count) Span(char ch, byte[] g)
    {
        if (char.IsAsciiDigit(ch)) return (0, 5);
        int a = 0, b = 4;
        while (a < 4 && g[a] == 0) a++;
        while (b > a && g[b] == 0) b--;
        return (a, b - a + 1);
    }

    public static float Measure(string text, float px)
    {
        float w = 0;
        foreach (char raw in text)
            w += (Glyphs.TryGetValue(char.ToUpperInvariant(raw), out var g)
                ? Span(char.ToUpperInvariant(raw), g).Count : 3) + 1;
        return Math.Max(0, w - 1) * px;
    }

    /// <summary>Draw with the top-left at (x, y); <paramref name="align"/> 0,
    /// 0.5 or 1 left-, center- or right-aligns on x.</summary>
    public static void Draw(SKCanvas c, string text, float x, float y, float px, SKColor color,
        float align = 0, SKColor? outline = null, SKColor? bottom = null)
    {
        x -= Measure(text, px) * align;
        using var path = new SKPath();
        float cx = x;
        foreach (char raw in text)
        {
            char ch = char.ToUpperInvariant(raw);
            if (!Glyphs.TryGetValue(ch, out var g)) { cx += 4 * px; continue; }
            var (first, count) = Span(ch, g);
            for (int i = 0; i < count; i++)
                for (int row = 0; row < GlyphHeight; row++)
                {
                    if ((g[first + i] >> row & 1) == 0) continue;
                    int run = 1;    // merge vertical runs: fewer seams
                    while (row + run < GlyphHeight && (g[first + i] >> (row + run) & 1) == 1) run++;
                    path.AddRect(SKRect.Create(cx + i * px, y + row * px, px, run * px));
                    row += run;
                }
            cx += (count + 1) * px;
        }

        using var paint = new SKPaint { Color = color };
        if (outline is { } o)
        {
            using var edge = new SKPaint
            {
                Color = o, Style = SKPaintStyle.Stroke, StrokeWidth = px * 2,
                StrokeJoin = SKStrokeJoin.Miter,
            };
            c.DrawPath(path, edge);
        }
        if (bottom is { } b)
            paint.Shader = SKShader.CreateLinearGradient(new(0, y), new(0, y + GlyphHeight * px),
                [color, b], SKShaderTileMode.Clamp);
        c.DrawPath(path, paint);
        paint.Shader?.Dispose();
    }
}

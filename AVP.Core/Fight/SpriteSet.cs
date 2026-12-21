using SkiaSharp;

namespace Avp.Core;

/// <summary>
/// Character art from the PNGs in the assets folder. Everything is measured
/// in "units" (one arcade pixel). Frames differ a lot in width because of
/// the spear and the tail, so each frame carries the X of the fighter's body
/// and is drawn anchored to it — anchoring to the image edge would make the
/// fighters slide about as they animate.
/// Replace the PNGs (same filenames, right-facing) to reskin.
/// </summary>
public sealed class SpriteSet : IDisposable
{
    /// <summary>Pixels per unit in the PNGs (SCALE in tools/extract_frames.py).</summary>
    public const int MapScale = 2;

    public sealed record Frame(SKImage Image, float W, float H, float BodyX, SKPoint Head, SKPoint Mouth);

    public sealed record Character(Frame[] Walk, Frame[] Attack, Frame Guard, Frame Raise,
        Frame Dead, Frame[] Drag);

    public Character Alien { get; }
    public Character Predator { get; }
    public SKImage Logo { get; }
    /// <summary>White radial falloff, tinted at draw time for every glow.</summary>
    public SKImage GlowDot { get; }

    private readonly List<SKImage> _images = new();
    private readonly string _dir;

    public static string DefaultDir => Path.Combine(AppContext.BaseDirectory, "assets");

    public SpriteSet(string? assetDir = null)
    {
        _dir = assetDir ?? DefaultDir;
        var aAtk = Cycle("AlienAttack", 3, true);
        Alien = new(Cycle("AlienWalk", 8, true), aAtk, aAtk[1], aAtk[1],
            Load("AlienDead", true), Cycle("AlienDrag", 2, true));
        Predator = new(Cycle("PredWalk", 8, false), Cycle("PredAttack", 3, false),
            Load("PredFire1", false), Load("PredFire2", false),
            Load("PredDead", false), Cycle("PredDrag", 4, false));
        Logo = Keep(SKImage.FromEncodedData(Path.Combine(_dir, "Logo.png")));
        GlowDot = Keep(MakeGlow());
    }

    private Frame[] Cycle(string name, int n, bool alien) =>
        Enumerable.Range(1, n).Select(i => Load(name + i, alien)).ToArray();

    private Frame Load(string name, bool alien)
    {
        string path = Path.Combine(_dir, name + ".png");
        using var bmp = SKBitmap.Decode(path)
            ?? throw new FileNotFoundException($"missing or unreadable sprite {path}");

        // read the silhouette, one sample per unit
        int w = bmp.Width / MapScale, h = bmp.Height / MapScale;
        bool Solid(int x, int y) => bmp.GetPixel(x * MapScale, y * MapScale).Alpha > 128;
        int top = 0;
        while (top < h - 1 && !Enumerable.Range(0, w).Any(x => Solid(x, top))) top++;

        // body = the columns with real mass; spear, tail and arms are thin
        float sum = 0, n = 0;
        for (int x = 0; x < w; x++)
        {
            int col = 0;
            for (int y = top; y < h; y++) if (Solid(x, y)) col++;
            if (col > (h - top) * 0.33f) { sum += x * col; n += col; }
        }
        float body = n > 0 && !name.EndsWith("Dead") ? sum / n : w / 2f;

        SKPoint head, mouth;
        if (alien)
        {
            int snout = 0;
            for (int y = top; y < Math.Min(h, top + 22); y++)
                for (int x = 0; x < w; x++) if (Solid(x, y)) snout = Math.Max(snout, x);
            head = new(snout - 11, top + 13);
            mouth = new(snout - 4, top + 21);
        }
        else
        {
            // the mask: topmost mass near the body, ignoring a raised spear
            int y0 = Math.Max(top, h - 98);
            float hs = 0, hn = 0;
            for (int y = y0 + 2; y < Math.Min(h, y0 + 14); y++)
                for (int x = (int)Math.Max(0, body - 22); x < Math.Min(w, body + 26); x++)
                    if (Solid(x, y)) { hs += x; hn++; }
            head = new(hn > 0 ? hs / hn + 3 : body, y0 + 10);
            mouth = head;
        }
        return new Frame(Keep(SKImage.FromBitmap(bmp)), bmp.Width / (float)MapScale,
            bmp.Height / (float)MapScale, body, head, mouth);
    }

    private static SKImage MakeGlow()
    {
        using var s = SKSurface.Create(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var p = new SKPaint
        {
            Shader = SKShader.CreateRadialGradient(new(32, 32), 32,
                [SKColors.White, SKColors.White.WithAlpha(110), SKColors.White.WithAlpha(28), SKColors.Transparent],
                [0, 0.3f, 0.65f, 1], SKShaderTileMode.Clamp),
        };
        s.Canvas.Clear();
        s.Canvas.DrawRect(0, 0, 64, 64, p);
        p.Shader.Dispose();
        return s.Snapshot();
    }

    private SKImage Keep(SKImage img)
    {
        _images.Add(img ?? throw new FileNotFoundException("missing artwork in " + _dir));
        return img;
    }

    public void Dispose()
    {
        foreach (var i in _images) i.Dispose();
        _images.Clear();
    }
}

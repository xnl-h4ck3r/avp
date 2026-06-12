using Avalonia.Media.Imaging;
using SkiaSharp;

namespace AvpMac;

/// <summary>
/// Loads the character frames from assets (same PNGs as the Windows build)
/// and pre-generates flipped and white-flash variants via SkiaSharp.
/// All anchors are in map units (2 px per unit in the PNGs) of the
/// right-facing frames, identical to the Windows Sprites class.
/// </summary>
public static class Sprites
{
    public const int MapScale = 2;

    public static readonly Avalonia.Point AlienMouth = new(103, 22);
    public static readonly Avalonia.Point AlienHeadTarget = new(110, 22);
    public static readonly Avalonia.Point PredShoulder = new(20, 22);
    public static readonly Avalonia.Point PredHeadTarget = new(32, 18);
    public static readonly Avalonia.Point AlienGripHand = new(58, 50);

    public sealed record Frame(Bitmap Normal, Bitmap Flip, Bitmap White, Bitmap WhiteFlip)
    {
        public int W => Normal.PixelSize.Width;
        public int H => Normal.PixelSize.Height;
    }

    public sealed record CharacterSprites(
        Frame[] Walk, Frame[] Attack, Frame Dead, Frame[] Drag);

    public static CharacterSprites BuildAlien() => new(
        LoadCycle("AlienWalk", 8), LoadCycle("AlienAttack", 3),
        Load("AlienDead"), LoadCycle("AlienDrag", 2));

    public static CharacterSprites BuildPredator() => new(
        LoadCycle("PredWalk", 8), LoadCycle("PredAttack", 3),
        Load("PredDead"), LoadCycle("PredDrag", 4));

    private static string AssetDir => Path.Combine(AppContext.BaseDirectory, "assets");

    private static Frame[] LoadCycle(string baseName, int count) =>
        Enumerable.Range(1, count).Select(i => Load($"{baseName}{i}")).ToArray();

    private static Frame Load(string name)
    {
        using var sk = SKBitmap.Decode(Path.Combine(AssetDir, name + ".png"))
            ?? throw new FileNotFoundException(name);
        return new Frame(
            ToAvalonia(sk),
            ToAvalonia(Transform(sk, flip: true, white: false)),
            ToAvalonia(Transform(sk, flip: false, white: true)),
            ToAvalonia(Transform(sk, flip: true, white: true)));
    }

    private static SKBitmap Transform(SKBitmap src, bool flip, bool white)
    {
        var dst = new SKBitmap(src.Width, src.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        for (int y = 0; y < src.Height; y++)
        {
            for (int x = 0; x < src.Width; x++)
            {
                var c = src.GetPixel(flip ? src.Width - 1 - x : x, y);
                if (white && c.Alpha > 0)
                {
                    // push channels toward white, like the GDI flash matrix
                    c = new SKColor(
                        (byte)Math.Min(255, c.Red + 204),
                        (byte)Math.Min(255, c.Green + 204),
                        (byte)Math.Min(255, c.Blue + 204), c.Alpha);
                }
                dst.SetPixel(x, y, c);
            }
        }
        return dst;
    }

    private static Bitmap ToAvalonia(SKBitmap sk)
    {
        using var img = SKImage.FromBitmap(sk);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var ms = new MemoryStream(data.ToArray());
        return new Bitmap(ms);
    }
}

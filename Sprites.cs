using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Avp;

/// <summary>
/// Loads the character art from PNGs in the assets folder next to the exe
/// and pre-scales it for the overlay. The PNGs are frames from the Capcom
/// AvP arcade game, extracted by tools/extract_frames.py at
/// <see cref="MapScale"/> pixels per arcade pixel ("map unit"); all anchor
/// coordinates below are in map units of the right-facing frames.
/// Replace the PNGs (same filenames) to reskin the characters.
/// </summary>
internal static class Sprites
{
    /// <summary>Pixels per map unit in the source PNGs (SCALE in extract_frames.py).</summary>
    public const int MapScale = 2;

    // ---------- anchors (map units, right-facing) ----------

    /// <summary>The mouth (teeth row) on the held attack frame
    /// (AlienAttack3, lunging strike) — the inner jaw fires from here.</summary>
    public static readonly Point AlienMouth = new(103, 22);
    /// <summary>Center of the alien's head dome on the walk frames.</summary>
    public static readonly Point AlienHeadTarget = new(110, 22);
    /// <summary>Top of the predator's back shoulder on the walk frames —
    /// the shoulder cannon sits and fires from here.</summary>
    public static readonly Point PredShoulder = new(20, 22);
    /// <summary>Center of the predator's bio-mask on the walk frames.</summary>
    public static readonly Point PredHeadTarget = new(32, 18);
    /// <summary>The trailing hand on the PredDrag frames (arm down behind)
    /// — the dragged body is gripped here.</summary>
    public static readonly Point PredGripHand = new(33, 62);
    /// <summary>The trailing hand on the AlienDrag frames.</summary>
    public static readonly Point AlienGripHand = new(58, 50);

    // ---------- public surface ----------

    public sealed record CharacterSprites(
        Bitmap[] Walk, Bitmap[] WalkFlip,
        Bitmap[] Attack, Bitmap[] AttackFlip,
        Bitmap Dead, Bitmap DeadFlip,
        Bitmap[] Drag, Bitmap[] DragFlip);

    public static CharacterSprites BuildAlien(int scale) => new(
        LoadCycle("AlienWalk", 8, scale), LoadCycle("AlienWalk", 8, scale, flip: true),
        LoadCycle("AlienAttack", 3, scale), LoadCycle("AlienAttack", 3, scale, flip: true),
        Load("AlienDead", scale), Load("AlienDead", scale, flip: true),
        LoadCycle("AlienDrag", 2, scale), LoadCycle("AlienDrag", 2, scale, flip: true));

    public static CharacterSprites BuildPredator(int scale) => new(
        LoadCycle("PredWalk", 8, scale), LoadCycle("PredWalk", 8, scale, flip: true),
        LoadCycle("PredAttack", 3, scale), LoadCycle("PredAttack", 3, scale, flip: true),
        Load("PredDead", scale), Load("PredDead", scale, flip: true),
        LoadCycle("PredDrag", 4, scale), LoadCycle("PredDrag", 4, scale, flip: true));

    private static Bitmap[] LoadCycle(string baseName, int count, int scale, bool flip = false) =>
        Enumerable.Range(1, count).Select(i => Load($"{baseName}{i}", scale, flip)).ToArray();

    private static string AssetDir => Path.Combine(AppContext.BaseDirectory, "assets");

    /// <summary>Load a frame PNG and scale it from MapScale px/unit to
    /// <paramref name="scale"/> px/unit with smooth interpolation.</summary>
    private static Bitmap Load(string name, int scale, bool flip = false)
    {
        using var src = new Bitmap(Path.Combine(AssetDir, name + ".png"));
        int w = Math.Max(1, src.Width * scale / MapScale);
        int h = Math.Max(1, src.Height * scale / MapScale);
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            // Nearest-neighbor keeps alpha hard (0 or 255). Soft bicubic
            // edges would blend with the form's transparency-key color and
            // halo around the sprites.
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(src, new Rectangle(0, 0, w, h));
        }
        if (flip) bmp.RotateFlip(RotateFlipType.RotateNoneFlipX);
        return bmp;
    }

    // ---------- tray icon (tiny, stays hand-pixelled) ----------

    private static readonly Dictionary<char, Color> IconPal = new()
    {
        ['k'] = Color.FromArgb(13, 16, 21),
        ['d'] = Color.FromArgb(36, 44, 55),
        ['h'] = Color.FromArgb(64, 78, 94),
        ['g'] = Color.FromArgb(100, 120, 140),
        ['t'] = Color.FromArgb(225, 225, 212),
        ['r'] = Color.FromArgb(60, 12, 16),
    };

    private static readonly string[] TrayIcon =
    {
        "....kkkkkkkk....",
        "..kkddddddddkk..",
        ".kddhhhhhhhhddk.",
        "kddhgggggggghddk",
        "kdhggggggggghhdk",
        "kdhgggggggggghdk",
        "kddhhggggghhddkk",
        ".kkddhhhhdddkkk.",
        "...kkkdddkkrtk..",
        "......kkk.ktrtk.",
        "...........kkk..",
        "....kdk..kdk....",
        "...kddk..kddk...",
        "...kdk....kdk...",
        "..kdk......kdk..",
        "..kk........kk..",
    };

    public static Icon BuildTrayIcon()
    {
        using var bmp = new Bitmap(16, 16, PixelFormat.Format32bppArgb);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < TrayIcon[y].Length; x++)
                if (IconPal.TryGetValue(TrayIcon[y][x], out var c))
                    bmp.SetPixel(x, y, c);
        nint h = bmp.GetHicon();
        // Clone so the icon owns its handle independent of the bitmap.
        using var tmp = Icon.FromHandle(h);
        var icon = (Icon)tmp.Clone();
        DestroyIcon(h);
        return icon;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint handle);
}

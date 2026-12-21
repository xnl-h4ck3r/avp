using System.Runtime.InteropServices;
using SkiaSharp;

namespace Avp;

/// <summary>
/// A borderless window whose pixels come straight from Skia with real
/// per-pixel transparency (UpdateLayeredWindow). Unlike a TransparencyKey
/// form this allows soft edges, glows and shadows, and Windows only
/// recomposites the part that changed.
/// </summary>
internal abstract unsafe class LayeredWindow : Form
{
    private nint _dc, _bitmap, _oldBitmap;
    private SKSurface? _surface;
    private Size _size;
    private Rectangle _lastInk;
    private bool _presented;

    protected LayeredWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
    }

    /// <summary>Extra WS_EX_* bits for the subclass.</summary>
    protected virtual int ExtraExStyle => 0;

    protected override CreateParams CreateParams
    {
        get
        {
            const int layered = 0x80000, toolWindow = 0x80, topMost = 0x8;
            var cp = base.CreateParams;
            cp.ExStyle |= layered | toolWindow | topMost | ExtraExStyle;
            return cp;
        }
    }

    /// <summary>Place the window and (re)create its canvas, in pixels.</summary>
    protected void SetCanvas(Rectangle bounds)
    {
        Bounds = bounds;
        if (_surface != null && _size == bounds.Size) { _presented = false; return; }
        FreeCanvas();
        _size = bounds.Size;
        _dc = CreateCompatibleDC(0);
        var bi = new BitmapInfo
        {
            Size = 40, Width = _size.Width, Height = -_size.Height, Planes = 1, BitCount = 32,
        };
        _bitmap = CreateDIBSection(_dc, ref bi, 0, out nint bits, 0, 0);
        if (_bitmap == 0) throw new InvalidOperationException($"no canvas for {_size}");
        _oldBitmap = SelectObject(_dc, _bitmap);
        _surface = SKSurface.Create(new SKImageInfo(_size.Width, _size.Height, SKColorType.Bgra8888, SKAlphaType.Premul),
            bits, _size.Width * 4) ?? throw new InvalidOperationException("no Skia surface");
        _lastInk = Rectangle.Empty;
        _presented = false;
    }

    /// <summary>Redraw. <paramref name="ink"/> bounds everything that will be
    /// drawn; whatever the previous frame left outside it is erased.</summary>
    protected void Render(Rectangle ink, Action<SKCanvas> draw)
    {
        if (_surface == null || !IsHandleCreated) return;
        ink.Intersect(new Rectangle(Point.Empty, _size));
        var dirty = _lastInk.IsEmpty ? ink : ink.IsEmpty ? _lastInk : Rectangle.Union(ink, _lastInk);
        _lastInk = ink;
        if (dirty.IsEmpty && _presented) return;

        var c = _surface.Canvas;
        c.Save();
        c.ClipRect(new SKRect(dirty.Left, dirty.Top, dirty.Right, dirty.Bottom));
        c.Clear();
        draw(c);
        c.Restore();
        c.Flush();

        var size = _size;
        var pos = Location;
        var src = Point.Empty;
        var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = 1 };
        var rc = new Rect { Left = dirty.Left, Top = dirty.Top, Right = dirty.Right, Bottom = dirty.Bottom };
        var info = new UpdateInfo
        {
            Size = sizeof(UpdateInfo), SizePtr = &size, SrcDc = _dc, SrcPos = &src, DstPos = &pos,
            Blend = &blend, Flags = 2 /* ULW_ALPHA */, Dirty = _presented ? &rc : null,
        };
        _presented = UpdateLayeredWindowIndirect(Handle, ref info);
    }

    private void FreeCanvas()
    {
        _surface?.Dispose();
        _surface = null;
        if (_dc == 0) return;
        SelectObject(_dc, _oldBitmap);
        DeleteObject(_bitmap);
        DeleteDC(_dc);
        _dc = _bitmap = 0;
    }

    protected override void Dispose(bool disposing)
    {
        FreeCanvas();
        base.Dispose(disposing);
    }

    // ---------- interop ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant, Colors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct UpdateInfo
    {
        public int Size;
        public nint DstDc;
        public Point* DstPos;
        public Size* SizePtr;
        public nint SrcDc;
        public Point* SrcPos;
        public int ColorKey;
        public BlendFunction* Blend;
        public int Flags;
        public Rect* Dirty;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindowIndirect(nint hwnd, ref UpdateInfo info);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, ref BitmapInfo bi, uint usage, out nint bits, nint section, uint offset);
}

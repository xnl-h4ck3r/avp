using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace AvpMac;

/// <summary>
/// A control painted by Skia code. Avalonia renders on another thread, so
/// the frame is recorded on the UI thread, where the fight and the timer
/// live, and only the finished recording crosses over.
/// </summary>
public sealed class SkiaView(Action<SKCanvas> paint) : Control
{
    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width < 1 || bounds.Height < 1) return;
        context.FillRectangle(Brushes.Transparent, bounds);     // so the panel gets the pointer
        using var recorder = new SKPictureRecorder();
        paint(recorder.BeginRecording(new SKRect(0, 0, (float)bounds.Width, (float)bounds.Height)));
        context.Custom(new Playback(recorder.EndRecording(), bounds));
    }

    private sealed class Playback(SKPicture picture, Rect bounds) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => bounds.Contains(p);
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() => picture.Dispose();

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } skia) return;
            using var lease = skia.Lease();
            lease.SkCanvas.DrawPicture(picture);
        }
    }
}

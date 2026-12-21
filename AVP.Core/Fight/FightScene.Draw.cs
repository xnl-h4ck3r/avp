using SkiaSharp;

namespace Avp.Core;

// Rendering. The canvas is in units with (0,0) at the top-left of the stage;
// inside Draw it is shifted so y = 0 is the floor, like the simulation.
public sealed partial class FightScene
{
    private float _a;       // interpolation between the last two ticks, 0..1
    private float _px;      // units per device pixel, for snapping

    /// <summary>Horizontal range that may contain anything, in units, so
    /// hosts can skip the empty rest of a wide screen.</summary>
    public (float Left, float Right) ActiveSpan()
    {
        float l = float.MaxValue, r = float.MinValue;
        void Add(float x, float half) { l = Math.Min(l, x - half); r = Math.Max(r, x + half); }
        foreach (var f in _both)
            if (f.X > -160 && f.X < _w + 160) Add(f.X, 150);
        foreach (var b in _bits) Add(b.X, b.Size * 2 + 8);
        foreach (var s in _shots) Add(s.X, 40);
        foreach (var s in _stains) Add(s.X, s.W);
        if (_caption is { } cap)
            Add(Center, PixelFont.Measure(cap.Text, CaptionSize(cap)) / 2 * CaptionPop + 12);
        if (_hudAlpha > 0 || _tick <= Math.Min(_logoTo, _deadline) + 20) Add(Center, 190);
        return l > r ? (0, 0) : (Math.Max(0, l), Math.Min(_w, r));
    }

    private float Lerp(float a, float b) => a + (b - a) * _a;
    private float Snap(float v) => MathF.Round(v / _px) * _px;

    /// <param name="scale">Device pixels per unit already applied to the canvas.</param>
    public void Draw(SKCanvas c, float scale)
    {
        _a = (float)Math.Clamp(_acc / TickSeconds, 0, 1);
        _px = 1 / scale;
        c.Save();
        c.Translate(0, Height);
        c.Save();
        if (_shake > 0)
        {
            // smooth pseudo-random wobble rather than per-frame noise, which
            // would turn into a blur at 60 fps
            float t = _tick + _a;
            c.Translate(Snap(MathF.Sin(t * 5.1f) * _shakeAmp), Snap(MathF.Cos(t * 7.3f) * _shakeAmp * 0.6f));
        }

        foreach (var s in _stains) DrawStain(c, s);
        foreach (var f in _both) DrawShadow(c, f);
        DrawLogo(c);

        // the fallen lie behind; otherwise whoever is attacking is in front
        bool alienFront = _pred.Down || (!_alien.Down && _alien.Pose is Pose.Attack3 or Pose.Attack2);
        DrawFighter(c, alienFront ? _pred : _alien);
        DrawFighter(c, alienFront ? _alien : _pred);

        if (_jaw > 0) DrawJaw(c);
        if (_pred.Cannon) DrawCannon(c);
        foreach (var s in _shots) DrawShot(c, s);
        foreach (var b in _bits) DrawBit(c, b);
        foreach (var s in _fx) DrawFx(c, s);
        c.Restore();

        if (_hudAlpha > 0) DrawHud(c);
        if (_caption != null) DrawCaption(c, _caption);
        c.Restore();
    }

    // ---------- primitives ----------

    private void Glow(SKCanvas c, float x, float y, float r, SKColor color, float alpha = 1)
    {
        if (alpha <= 0 || r <= 0) return;
        using var tint = SKColorFilter.CreateBlendMode(color.WithAlpha((byte)(color.Alpha * Math.Min(1, alpha))), SKBlendMode.SrcIn);
        using var p = new SKPaint { BlendMode = SKBlendMode.Plus, ColorFilter = tint, FilterQuality = SKFilterQuality.Low };
        c.DrawImage(_art.GlowDot, SKRect.Create(x - r, y - r, 2 * r, 2 * r), p);
    }

    private static void Line(SKCanvas c, SKPoint a, SKPoint b, float w, SKColor color, bool round = true, bool add = false)
    {
        using var p = new SKPaint
        {
            Color = color, StrokeWidth = w, IsStroke = true, IsAntialias = true,
            StrokeCap = round ? SKStrokeCap.Round : SKStrokeCap.Butt,
            BlendMode = add ? SKBlendMode.Plus : SKBlendMode.SrcOver,
        };
        c.DrawLine(a, b, p);
    }

    // ---------- ground ----------

    private static void DrawStain(SKCanvas c, Stain s)
    {
        float fade = Math.Min(1, (Stain.MaxAge - s.Age) / 200f), w = s.W * Math.Min(1, 0.4f + s.Age / 12f);
        using var p = new SKPaint { Color = s.Color.WithAlpha((byte)(70 * fade)), IsAntialias = true };
        c.DrawOval(s.X, -0.8f, w / 2 + 2, 2.2f, p);
        p.Color = s.Color.WithAlpha((byte)(220 * fade));
        c.DrawOval(s.X, -0.6f, w / 2, 1.2f, p);
    }

    private void DrawShadow(SKCanvas c, Fighter f)
    {
        float y = Lerp(f.PrevY, f.Y), x = Lerp(f.PrevX, f.X);
        float k = Math.Max(0.25f, 1 - y / 80) * (1 - 0.8f * f.Cloak);
        float r = (f.Down ? 66 : 38) * (0.7f + 0.3f * k);
        using var p = new SKPaint { Color = SKColors.Black.WithAlpha((byte)(62 * k)), IsAntialias = true };
        c.DrawOval(x, -1.5f, r, 3, p);
        c.DrawOval(x, -1.5f, r * 0.7f, 2, p);
    }

    private void DrawLogo(SKCanvas c)
    {
        float since = _tick + _a - _logoFrom, after = _tick + _a - Math.Min(_logoTo, _deadline);
        float alpha = Math.Min(1, since / 12) * (1 - Math.Clamp(after / 14, 0, 1));
        if (alpha <= 0) return;
        float w = Math.Min(210, _w * 0.5f) * (1 + 0.25f * Math.Clamp(after / 14, 0, 1));
        float h = w * _art.Logo.Height / _art.Logo.Width;
        using var p = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)), FilterQuality = SKFilterQuality.Medium };
        c.DrawImage(_art.Logo, SKRect.Create(Center - w / 2, -Height / 2 - h / 2 - 34, w, h), p);
    }

    // ---------- fighters ----------

    private void DrawFighter(SKCanvas c, Fighter f)
    {
        var fr = f.Frame;
        float x = Lerp(f.PrevX, f.X), y = Lerp(f.PrevY, f.Y);
        float lean = f.Down ? f.Lean : Lerp(f.PrevLean, f.Lean);
        if (f.Flash > 0) x += (f.Flash % 2 * 2 - 1) * 0.8f;     // judder

        c.Save();
        c.Translate(Snap(x), Snap(-y));
        if (lean != 0) c.RotateDegrees(lean);
        if (f.Dir < 0) c.Scale(-1, 1);
        c.Translate(-Snap(fr.BodyX), -fr.H);
        var dest = SKRect.Create(0, 0, fr.W, fr.H);

        if (f.Cloak > 0.01f) DrawCloaked(c, f, fr);
        if (f.Cloak < 0.99f)
        {
            using var p = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * (1 - f.Cloak))) };
            if (f.Flash > 0)
                p.ColorFilter = SKColorFilter.CreateLighting(SKColors.White, new SKColor(120, 120, 120));
            c.DrawImage(fr.Image, dest, p);
            p.ColorFilter?.Dispose();
        }
        c.Restore();
    }

    /// <summary>Active camouflage: a faint rippling outline of slices.</summary>
    private void DrawCloaked(SKCanvas c, Fighter f, SpriteSet.Frame fr)
    {
        using var tint = SKColorFilter.CreateBlendMode(new SKColor(120, 220, 255), SKBlendMode.Modulate);
        using var p = new SKPaint
        {
            ColorFilter = tint, BlendMode = SKBlendMode.Plus,
            Color = SKColors.White.WithAlpha((byte)(46 + 60 * f.Cloak * (1 - f.Cloak) * 4)),
        };
        const float band = 3;
        float t = (_tick + _a) * 0.45f, k = SpriteSet.MapScale;
        for (float y = 0; y < fr.H; y += band)
        {
            float h = Math.Min(band, fr.H - y);
            float dx = MathF.Sin(y * 0.22f + t * 2) * 2.2f + MathF.Sin(y * 0.09f - t) * 1.4f;
            c.DrawImage(fr.Image, SKRect.Create(0, y * k, fr.W * k, h * k), SKRect.Create(dx, y, fr.W, h), p);
        }
    }

    // ---------- props ----------

    private void DrawJaw(SKCanvas c)
    {
        var from = _alien.MouthPos;
        var to = _pred.HeadPos;
        var tip = new SKPoint(from.X + (to.X - from.X) * _jaw, from.Y + (to.Y - from.Y) * _jaw);
        float dx = to.X - from.X, dy = to.Y - from.Y, len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1) return;
        float ux = dx / len, uy = dy / len;

        using var fill = new SKPaint { Color = new SKColor(26, 10, 12), IsAntialias = true };
        c.DrawOval(from.X, from.Y, 3.4f, 2.8f, fill);
        var mid = new SKPoint(from.X + (tip.X - from.X) * 0.55f, from.Y + (tip.Y - from.Y) * 0.55f);
        Line(c, from, mid, 4, new SKColor(30, 36, 46));
        Line(c, from, tip, 2.2f, new SKColor(172, 180, 188));
        for (float s = 0.15f; s < _jaw; s += 0.14f)
        {
            var q = new SKPoint(from.X + dx * s, from.Y + dy * s);
            Line(c, new(q.X - uy * 1.4f, q.Y + ux * 1.4f), new(q.X + uy * 1.4f, q.Y - ux * 1.4f), 0.6f, new SKColor(80, 88, 98), false);
        }
        fill.Color = new SKColor(150, 158, 168);
        c.DrawOval(tip.X, tip.Y, 2.6f, 2.4f, fill);
        float open = 0.9f + 1.6f * _jaw;
        foreach (int side in new[] { -1, 1 })
            Line(c, tip, new(tip.X + ux * 3 - uy * open * side, tip.Y + uy * 3 + ux * open * side), 1, new SKColor(232, 230, 218));
    }

    private void DrawCannon(SKCanvas c)
    {
        var s = _pred.CannonPos;
        var target = _beam >= 0 || _sight >= 0 && _roundLoser == null ? _alien.HeadPos : _alien.ChestPos;
        float ang = MathF.Atan2(target.Y - s.Y, target.X - s.X);
        var m = new SKPoint(s.X + MathF.Cos(ang) * 10, s.Y + MathF.Sin(ang) * 10);
        Line(c, s, m, 5, new SKColor(38, 42, 50), false);
        Line(c, new(s.X, s.Y - 1), new(m.X, m.Y - 1), 2, new SKColor(110, 118, 130), false);

        float t = _tick + _a;
        if (_sight >= 0)
        {
            float age = t - _sight;
            if (age % 4 < 3)
            {
                Line(c, m, target, 0.6f, new SKColor(255, 48, 32, 150), add: true);
                float spread = Math.Max(2, 7 - age * 0.6f);     // the triangle closes in
                for (int i = 0; i < 3; i++)
                {
                    float a = -MathF.PI / 2 + i * MathF.Tau / 3;
                    float x = target.X + MathF.Cos(a) * spread, y = target.Y + MathF.Sin(a) * spread;
                    Glow(c, x, y, 5, new SKColor(255, 40, 30));
                    using var dot = new SKPaint { Color = new SKColor(255, 90, 70), IsAntialias = true };
                    c.DrawCircle(x, y, 1, dot);
                }
            }
            Glow(c, m.X, m.Y, 4 + age * 0.7f, _roundLoser == null ? new SKColor(255, 70, 40) : new SKColor(80, 170, 255), Math.Min(1, age / 10));
        }
        if (_beam >= 0)
        {
            float w = 1 + 0.25f * MathF.Sin(t * 4);
            Line(c, m, target, 14 * w, new SKColor(255, 30, 20, 50), add: true);
            Line(c, m, target, 7 * w, new SKColor(255, 48, 32, 190), add: true);
            Line(c, m, target, 2.4f, new SKColor(255, 236, 224));
            Glow(c, m.X, m.Y, 22 * w, new SKColor(255, 80, 50));
            Glow(c, target.X, target.Y, 34 * w, new SKColor(255, 90, 50));
        }
    }

    private void DrawShot(SKCanvas c, Shot s)
    {
        float x = Lerp(s.PrevX, s.X), y = Lerp(s.PrevY, s.Y);
        using var p = new SKPaint { IsAntialias = true };
        switch (s.Kind)
        {
            case ShotKind.Plasma:
                Glow(c, x, y, 24, new SKColor(40, 130, 255));
                Glow(c, x, y, 12, new SKColor(130, 220, 255));
                p.Color = SKColors.White;
                c.DrawCircle(x, y, 2.6f, p);
                break;
            case ShotKind.Acid:
                Glow(c, x, y, 13, AcidBlood, 0.7f);
                p.Color = AcidBlood;
                c.DrawOval(x, y, 4, 2.8f, p);
                p.Color = new SKColor(240, 255, 170);
                c.DrawCircle(x - 1, y - 0.8f, 1.1f, p);
                break;
            case ShotKind.Disc:
                float spin = (_tick + _a) * 70;
                Glow(c, x, y, 16, new SKColor(255, 70, 40), 0.6f);
                c.Save();
                c.Translate(x, y);
                c.Scale(1, 0.5f);
                c.RotateDegrees(spin);
                p.Color = new SKColor(178, 188, 200);
                for (int i = 0; i < 6; i++)
                {
                    using var blade = new SKPath();
                    blade.MoveTo(2, -2.4f); blade.LineTo(9, 0.6f); blade.LineTo(2, 2.4f); blade.Close();
                    c.DrawPath(blade, p);
                    c.RotateDegrees(60);
                }
                p.Color = new SKColor(70, 76, 86);
                c.DrawCircle(0, 0, 4, p);
                p.Color = new SKColor(255, 90, 50);
                c.DrawCircle(0, 0, 1.8f, p);
                c.Restore();
                break;
        }
    }

    private void DrawBit(SKCanvas c, Bit b)
    {
        float x = b.X - b.Vx * (1 - _a), y = Math.Min(-0.5f, b.Y - b.Vy * (1 - _a));
        float life = b.Life / (float)b.MaxLife;
        switch (b.Kind)
        {
            case BitKind.Ember:
                Glow(c, x, y, b.Size * (0.8f + life), b.Color, life);
                break;
            case BitKind.Smoke:
                using (var p = new SKPaint { Color = b.Color.WithAlpha((byte)(b.Color.Alpha * life)), IsAntialias = true })
                    c.DrawCircle(x, y, b.Size, p);
                break;
            case BitKind.Spark:
                Line(c, new(x, y), new(x - b.Vx * 0.6f, y - b.Vy * 0.6f), b.Size * life + 0.3f, b.Color, add: true);
                break;
            default:
                float sz = b.Life > 6 ? b.Size : b.Size / 2;
                using (var p = new SKPaint { Color = b.Color })
                    c.DrawRect(Snap(x), Snap(y) - sz, sz, sz, p);
                break;
        }
    }

    private void DrawFx(SKCanvas c, Fx s)
    {
        float age = s.Age + _a, k = Math.Clamp(1 - age / (s.MaxAge + 1), 0, 1);
        using var p = new SKPaint { IsAntialias = true };
        switch (s.Kind)
        {
            case FxKind.Flash:
                Glow(c, s.X, s.Y, 46, new SKColor(255, 240, 210), k);
                break;
            case FxKind.Star:
            case FxKind.BigStar:
                bool big = s.Kind == FxKind.BigStar;
                float r = (big ? 20 : 10) * Math.Min(1, age / 1.5f + 0.3f) * (0.4f + 0.6f * k);
                Glow(c, s.X, s.Y, r * 2.2f, new SKColor(255, 170, 50), k * 0.8f);
                float rot = age * 0.2f * s.Dir;
                Star(c, s.X, s.Y, 8, r, rot, big ? new SKColor(255, 150, 40) : new SKColor(255, 205, 40), p);
                Star(c, s.X, s.Y, 8, r * 0.62f, -rot, new SKColor(255, 235, 120), p);
                Star(c, s.X, s.Y, 4, r * 0.32f, rot, SKColors.White, p);
                break;
            case FxKind.Ring:
                float rr = 4 + age * 4;
                p.IsStroke = true;
                p.StrokeWidth = 0.5f + 2 * k;
                p.Color = new SKColor(255, 245, 200, (byte)(210 * k));
                c.DrawOval(s.X, s.Y, rr, rr * 0.7f, p);
                break;
            case FxKind.Dust:
                p.Color = new SKColor(200, 195, 185, (byte)(120 * k));
                for (int i = 0; i < 4; i++)
                    c.DrawCircle(s.X - s.Dir * (2 + age * 1.3f + i * 3) + (i % 2 == 0 ? 1 : -1),
                        s.Y - age * 0.4f - i % 3, 1.6f + i * 0.3f + age * 0.2f, p);
                break;
        }
    }

    private static void Star(SKCanvas c, float x, float y, int spikes, float r, float rot, SKColor color, SKPaint p)
    {
        using var path = new SKPath();
        for (int i = 0; i < spikes * 2; i++)
        {
            float rad = i % 2 == 0 ? r : r * 0.42f, a = rot + MathF.PI * i / spikes;
            var pt = new SKPoint(x + rad * MathF.Cos(a), y + rad * MathF.Sin(a));
            if (i == 0) path.MoveTo(pt); else path.LineTo(pt);
        }
        path.Close();
        p.Color = color;
        c.DrawPath(path, p);
    }

    // ---------- HUD ----------

    private void DrawHud(SKCanvas c)
    {
        using var layer = _hudAlpha < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * _hudAlpha)) } : null;
        if (layer != null) c.SaveLayer(layer); else c.Save();
        c.Translate(Snap(Center), -Height + 4);

        // the round clock is your break: it counts down to the end of it
        string clock = Pomodoro.Format(_opt.ClockOffset + TimeSpan.FromSeconds((_deadline - _tick) * TickSeconds)).TrimStart('0');
        if (clock.StartsWith(':')) clock = "0" + clock;
        PixelFont.Draw(c, clock, 0, 1, 2, SKColors.White, 0.5f, new SKColor(12, 14, 20), new SKColor(190, 200, 215));

        DrawBar(c, _alien, -1, "ALIEN", new SKColor(150, 226, 70), new SKColor(60, 140, 40));
        DrawBar(c, _pred, 1, "PREDATOR", new SKColor(255, 190, 80), new SKColor(214, 84, 30));

        if (_combo >= 3 && _tick - _lastHitTick < 18 && _comboBy != null)
        {
            int side = _comboBy == _alien ? -1 : 1;
            PixelFont.Draw(c, $"{_combo} HITS!", side * 172, 30, 1.6f, Gold, side < 0 ? 0 : 1, new SKColor(12, 14, 20), Orange);
        }
        c.Restore();
    }

    private void DrawBar(SKCanvas c, Fighter f, int side, string name, SKColor hi, SKColor lo)
    {
        const float inner = 26, len = 146, h = 7;
        SKRect Part(float amount) => side < 0
            ? new(-inner - len * amount, 2, -inner, 2 + h) : new(inner, 2, inner + len * amount, 2 + h);

        using var p = new SKPaint { Color = new SKColor(12, 14, 20) };
        var full = Part(1);
        c.DrawRect(SKRect.Inflate(full, 1.6f, 1.6f), p);
        p.Color = new SKColor(200, 206, 216);
        c.DrawRect(SKRect.Inflate(full, 0.8f, 0.8f), p);
        p.Color = new SKColor(48, 14, 18);
        c.DrawRect(full, p);
        p.Color = new SKColor(255, 244, 214);       // damage just taken, draining
        c.DrawRect(Part(f.GhostHp), p);
        bool low = f.Hp < 0.25f && _tick / 4 % 2 == 0;
        using (var g = SKShader.CreateLinearGradient(new(0, 2), new(0, 2 + h), [low ? new SKColor(255, 120, 90) : hi, low ? new SKColor(200, 20, 20) : lo], SKShaderTileMode.Clamp))
        {
            p.Shader = g;
            c.DrawRect(Part(f.Hp), p);
            p.Shader = null;
        }

        PixelFont.Draw(c, name, side * (inner + len), 14, 1.2f, SKColors.White, side < 0 ? 0 : 1, new SKColor(12, 14, 20));
        for (int i = 0; _roundsToWin > 1 && i < _roundsToWin; i++)
        {
            float x = side * (inner + 4 + i * 9);
            p.IsAntialias = true;
            p.Color = new SKColor(12, 14, 20);
            c.DrawCircle(x, 17.5f, 3.8f, p);
            p.Color = i < f.RoundsWon ? Gold : new SKColor(74, 80, 92);
            c.DrawCircle(x, 17.5f, 2.6f, p);
        }
    }

    private const float CaptionPop = 1.7f;

    private float CaptionSize(Caption cap) =>
        Math.Min(cap.Size, (_w - 30) / Math.Max(1, PixelFont.Measure(cap.Text, 1)));

    private void DrawCaption(SKCanvas c, Caption cap)
    {
        float age = cap.Age + _a;
        float pop = age < 4 ? CaptionPop - (CaptionPop - 1) * (age / 4) : 1;      // slams in
        float alpha = Math.Clamp(Math.Min(age / 2, (cap.Life + 1 - age) / 4), 0, 1);
        float size = CaptionSize(cap);
        using var layer = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) };
        if (alpha < 1) c.SaveLayer(layer); else c.Save();
        c.Translate(Snap(Center), -Height + 46);
        c.Scale(pop);
        PixelFont.Draw(c, cap.Text, 0, -size * 3.5f, size, cap.Top, 0.5f, new SKColor(12, 10, 16), cap.Bottom);
        if (cap.Sub != null)
            PixelFont.Draw(c, cap.Sub, 0, size * 3.5f + 5, 1.6f, SKColors.White, 0.5f, new SKColor(12, 10, 16));
        c.Restore();
    }
}

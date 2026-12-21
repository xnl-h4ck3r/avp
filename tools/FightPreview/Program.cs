// FightPreview <outDir> [--seconds 60] [--seed 1] [--width 640] [--scale 2]
//              [--from 0] [--to end] [--step 0.5]
// Writes one PNG per step of the fight between --from and --to.
// FightPreview <outDir> --panel 1     writes the control panel and tray icons.
using System.Globalization;
using Avp.Core;
using SkiaSharp;

double Opt(string name, double fallback)
{
    int i = Array.IndexOf(args, "--" + name);
    return i >= 0 && i + 1 < args.Length ? double.Parse(args[i + 1], CultureInfo.InvariantCulture) : fallback;
}

if (args.Length == 0) { Console.Error.WriteLine("usage: FightPreview <outDir> [--seconds n] [--seed n] ..."); return 1; }
double seconds = Opt("seconds", 60), from = Opt("from", 0), to = Opt("to", seconds), step = Opt("step", 0.5);
int scale = (int)Opt("scale", 2), width = (int)Opt("width", 640);
Directory.CreateDirectory(args[0]);

using var art = new SpriteSet();
if (Opt("panel", 0) > 0) { Panels(); return 0; }
var scene = new FightScene(new FightOptions
{
    Duration = TimeSpan.FromSeconds(seconds), StageWidth = width, Seed = (int)Opt("seed", 1),
    AlienWins = 11, PredatorWins = 9,
}, art, new SilentAudio());

using var surface = SKSurface.Create(new SKImageInfo(width * scale, (int)FightScene.Height * scale, SKColorType.Bgra8888, SKAlphaType.Premul));
surface.Canvas.Scale(scale);
scene.Advance(from);
int n = 0;
for (double t = from; t <= to && !scene.Finished; t += step, scene.Advance(step))
{
    surface.Canvas.Clear(new SKColor(58, 74, 98));      // stand-in desktop
    scene.Draw(surface.Canvas, scale);
    using var img = surface.Snapshot();
    using var png = img.Encode(SKEncodedImageFormat.Png, 90);
    using var file = File.Create(Path.Combine(args[0], $"f{n++:0000}.png"));
    png.SaveTo(file);
}
Console.WriteLine($"{n} frames, winner {scene.Winner}");
return 0;

void Panels()
{
    var settings = new Settings();
    var stats = new Stats { AlienWins = 12, PredatorWins = 9 };
    int[] week = [3, 6, 0, 4, 8, 5, 2];
    for (int i = 0; i < 7; i++)
        for (int k = 0; k < week[i]; k++) stats.AddPomodoro(DateTime.Now.AddDays(i - 6), 25);
    var now = TimeSpan.FromHours(1);
    var pom = new Pomodoro(settings, stats, () => now);
    var panel = new ControlPanel(pom, settings, stats, art);
    Shot("panel-idle");
    pom.StartWork();
    now += TimeSpan.FromMinutes(17.2);
    panel.PointerAt(150, 240);
    Shot("panel-work");
    pom.TogglePause();
    panel.PointerAt(240, 320);
    Shot("panel-paused");
    pom.StartBreak();
    now += TimeSpan.FromMinutes(1.5);
    Shot("panel-break");

    void Shot(string name)
    {
        using var s = SKSurface.Create(new SKImageInfo(ControlPanel.Width * scale + 80, ControlPanel.Height * scale, SKColorType.Bgra8888, SKAlphaType.Premul));
        s.Canvas.Clear(new SKColor(58, 74, 98));
        int y = 10;
        foreach (int size in new[] { 16, 20, 24, 32, 40 })
        {
            using var icon = TrayArt.Draw(pom, size);
            s.Canvas.DrawBitmap(icon, ControlPanel.Width * scale + 20, y);
            y += size + 12;
        }
        s.Canvas.Scale(scale);
        panel.Draw(s.Canvas);
        using var img = s.Snapshot();
        using var png = img.Encode(SKEncodedImageFormat.Png, 90);
        using var file = File.Create(Path.Combine(args[0], name + ".png"));
        png.SaveTo(file);
    }
}

using Avp.Core;
using SkiaSharp;

namespace Avp.Tests;

public class FightTests
{
    static FightTests() => TestData.Isolate();

    private static readonly SpriteSet Art = new();

    private static FightScene Scene(double seconds, int seed, float width = 768, IFightAudio? audio = null) =>
        new(new FightOptions { Duration = TimeSpan.FromSeconds(seconds), StageWidth = width, Seed = seed }, Art, audio ?? new SilentAudio());

    /// <summary>The 1.x bug: the finale overran the break and was cut off.
    /// Now the winner must be off stage before the deadline, every time.</summary>
    [Theory]
    [InlineData(60, 768)]
    [InlineData(180, 768)]
    [InlineData(300, 768)]
    [InlineData(300, 960)]
    [InlineData(300, 1720)]     // ultrawide
    [InlineData(300, 540)]      // portrait
    [InlineData(900, 960)]
    public void The_exit_finishes_inside_the_break(double seconds, float width)
    {
        for (int seed = 0; seed < 60; seed++)
        {
            var s = Scene(seconds, seed, width);
            while (!s.Finished) s.Advance(FightScene.TickSeconds * 1.0001);
            float x = s.Winner == Side.Alien ? s.AlienX : s.PredatorX;
            Assert.True(x < -60 || x > width + 60, $"seed {seed}: {s.Winner} still at {x:F0} of {width}");
            Assert.InRange(s.Tick, s.Deadline * 0.85, s.Deadline);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(12)]
    [InlineData(30)]
    public void Tiny_fights_still_end_on_time(double seconds)
    {
        for (int seed = 0; seed < 40; seed++)
        {
            var s = Scene(seconds, seed);
            s.Advance(seconds + 1);
            Assert.True(s.Finished);
        }
    }

    [Fact]
    public void Both_sides_win_and_music_always_stops()
    {
        var wins = new HashSet<Side>();
        for (int seed = 0; seed < 20; seed++)
        {
            var audio = new CountingAudio();
            var s = Scene(60, seed, audio: audio);
            s.Advance(61);
            wins.Add(s.Winner);
            Assert.Equal((1, 1), (audio.Starts, audio.Stops));
            Assert.All(audio.Played, n => Assert.True(File.Exists(Path.Combine(RepoAssets(), "sfx", n + ".wav")), n));
        }
        Assert.Equal(2, wins.Count);
    }

    [Fact]
    public void Everything_drawn_is_inside_the_active_span()
    {
        const int scale = 1, w = 768, h = (int)FightScene.Height;
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var px = new SKBitmap(surface.PeekPixels().Info);
        for (int seed = 0; seed < 4; seed++)
        {
            var s = Scene(60, seed);
            while (!s.Finished)
            {
                s.Advance(0.21);
                surface.Canvas.Clear();
                s.Draw(surface.Canvas, scale);
                var (l, r) = s.ActiveSpan();
                surface.ReadPixels(px.Info, px.GetPixels(), px.RowBytes, 0, 0);
                for (int x = 0; x < w; x++)
                {
                    if (x >= l - 1 && x <= r + 1) continue;
                    for (int y = 0; y < h; y += 3)
                        Assert.True(px.GetPixel(x, y).Alpha == 0, $"seed {seed} tick {s.Tick}: ink at {x},{y} outside {l:F0}..{r:F0}");
                }
            }
        }
    }

    private static string RepoAssets()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "avp.csproj"))) d = d.Parent;
        return Path.Combine(d?.FullName ?? throw new DirectoryNotFoundException(), "assets");
    }

    private sealed class CountingAudio : IFightAudio
    {
        public int Starts, Stops;
        public readonly HashSet<string> Played = new();
        public void Play(string name) => Played.Add(name);
        public void StartMusic() => Starts++;
        public void KeepMusicPlaying() { }
        public void FadeMusic(float level) { }
        public void StopMusic() => Stops++;
    }
}

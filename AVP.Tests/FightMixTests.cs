using System.Runtime.InteropServices;
using Avp.Core;

namespace Avp.Tests;

public class FightMixTests
{
    private const int Rate = 48000;
    private readonly FightMix _mix = new(Rate);

    private static float[] Constant(float v, double seconds) => Enumerable.Repeat(v, (int)(seconds * Rate) * 2).ToArray();

    private float[] Render(double seconds)
    {
        var all = new List<float>();
        var chunk = new float[960];
        for (int left = (int)(seconds * Rate) * 2; left > 0; left -= chunk.Length)
        {
            if (_mix.Render(chunk, 0, chunk.Length) == 0) break;
            all.AddRange(chunk);
        }
        return all.ToArray();
    }

    private static float BiggestStep(float[] x) => Enumerable.Range(2, x.Length - 2).Max(i => Math.Abs(x[i] - x[i - 2]));

    [Fact]
    public void Music_plays_every_sample_once_in_order()
    {
        int next = 0;
        _mix.SetMusic((b, o, n) => { for (int i = 0; i < n; i++) b[o + i] = next++ % 1000 / 1000f; return n; });
        var x = Render(1);
        for (int i = Rate / 2; i < x.Length; i++)
            Assert.Equal(i % 1000 / 1000f * FightMix.MusicGain, x[i], 4);
    }

    [Fact]
    public void Retriggering_and_fading_never_click()
    {
        _mix.SetMusic((b, o, n) => { Array.Fill(b, 1f, o, n); return n; });
        Render(0.5);
        _mix.SetMusicLevel(0);
        Assert.True(BiggestStep(Render(0.3)) < 0.001f);
        _mix.Play("hit", Constant(0.5f, 1));
        Render(0.2);
        _mix.Play("hit", new float[Rate]);       // silent copy: only the old one's fade is heard
        var x = Render(0.1);
        Assert.True(BiggestStep(x) < 0.01f);
        Assert.Equal(0, x[^1]);
    }

    [Fact]
    public void A_pile_of_loud_effects_stays_below_full_scale()
    {
        for (int i = 0; i < 20; i++) _mix.Play("e" + i, Constant(0.6f, 1));
        Assert.All(Render(0.5), v => Assert.InRange(v, -1f, 1f));
    }

    [Fact]
    public void Finishing_lets_effects_ring_out_then_ends()
    {
        _mix.SetMusic((b, o, n) => { Array.Fill(b, 1f, o, n); return n; });
        Render(0.2);
        _mix.Play("roar", Constant(0.5f, 0.5));
        _mix.Finish();
        double seconds = Render(5).Length / 2.0 / Rate;
        Assert.InRange(seconds, 0.49, 0.55);
        Assert.True(_mix.Ended);
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct Disguise
    {
        [FieldOffset(0)] public byte[] Bytes;
        [FieldOffset(0)] public float[] Floats;
    }

    [Fact]
    public void Leftovers_in_a_reused_NAudio_buffer_are_cleared()
    {
        var d = new Disguise { Bytes = new byte[960 * 4] };
        float[] floats = d.Floats!;     // the same array, seen as floats
        for (int i = 0; i < 960; i++) floats[i] = 0.5f;
        _mix.Render(floats, 0, 960);
        Assert.All(d.Bytes, b => Assert.Equal(0, b));
    }
}

using System.Runtime.InteropServices;
using System.Text;

namespace Avp;

/// <summary>
/// Background fight music (assets/music/fight.mp3) via MCI mpegvideo,
/// which supports per-device volume — played quieter than the sound
/// effects and faded out as the fight ends. Loops if the track is
/// shorter than the fight.
/// </summary>
internal static class Music
{
    public static bool Enabled { get; set; } = true;

    /// <summary>Base volume, 0..1000 MCI scale. Kept under the SFX.</summary>
    private const int BaseVolume = 480;

    private static bool _open;
    private static float _fade = 1f;

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendString(string cmd, StringBuilder? ret, int retLen, nint callback);

    private static string TrackPath => Path.Combine(AppContext.BaseDirectory, "assets", "music", "fight.mp3");

    public static void Start()
    {
        if (!Enabled || !File.Exists(TrackPath)) return;
        Stop();
        if (mciSendString($"open \"{TrackPath}\" type mpegvideo alias fightmusic", null, 0, 0) != 0)
            return;
        _open = true;
        _fade = 1f;
        mciSendString($"setaudio fightmusic volume to {BaseVolume}", null, 0, 0);
        mciSendString("play fightmusic", null, 0, 0);
    }

    /// <summary>Call periodically: restarts the track when it runs out.</summary>
    public static void Tick()
    {
        if (!_open) return;
        var ret = new StringBuilder(32);
        mciSendString("status fightmusic mode", ret, ret.Capacity, 0);
        if (ret.ToString() == "stopped")
            mciSendString("play fightmusic from 0", null, 0, 0);
    }

    /// <summary>Set the fade factor (1 = full, 0 = silent).</summary>
    public static void Fade(float f)
    {
        if (!_open) return;
        f = Math.Clamp(f, 0f, 1f);
        if (Math.Abs(f - _fade) < 0.02f) return;
        _fade = f;
        mciSendString($"setaudio fightmusic volume to {(int)(BaseVolume * f)}", null, 0, 0);
    }

    public static void Stop()
    {
        if (!_open) return;
        mciSendString("close fightmusic", null, 0, 0);
        _open = false;
    }
}

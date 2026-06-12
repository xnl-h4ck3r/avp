using System.Diagnostics;

namespace AvpMac;

/// <summary>
/// Sound playback on macOS via the system `afplay` tool: one process per
/// sound, so everything overlaps naturally. Music gets its own tracked
/// process with a lowered volume (afplay -v, 0..1 scale).
/// </summary>
public static class SoundFx
{
    public static bool Enabled { get; set; } = true;

    private static string Dir => Path.Combine(AppContext.BaseDirectory, "assets", "sfx");

    public static void Play(string name)
    {
        if (!Enabled) return;
        string path = Path.Combine(Dir, name + ".wav");
        if (!File.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo("afplay", $"\"{path}\"")
            { UseShellExecute = false, CreateNoWindow = true });
        }
        catch
        {
            // missing afplay: stay silent rather than crash the fight
        }
    }
}

public static class Music
{
    public static bool Enabled { get; set; } = true;

    private static Process? _proc;
    private static string TrackPath => Path.Combine(
        AppContext.BaseDirectory, "assets", "music", "fight.mp3");

    public static void Start()
    {
        if (!Enabled || !File.Exists(TrackPath)) return;
        Stop();
        try
        {
            // ~0.45 sits under the full-volume effects
            _proc = Process.Start(new ProcessStartInfo("afplay",
                $"-v 0.45 \"{TrackPath}\"")
            { UseShellExecute = false, CreateNoWindow = true });
        }
        catch
        {
            _proc = null;
        }
    }

    /// <summary>Restart the track if it ran out (looping).</summary>
    public static void Tick()
    {
        if (_proc is { HasExited: true }) Start();
    }

    /// <summary>afplay has no live volume control; from half fade we just
    /// stop the track, which roughly matches the wind-down.</summary>
    public static void Fade(float f)
    {
        if (f <= 0.5f) Stop();
    }

    public static void Stop()
    {
        try
        {
            if (_proc is { HasExited: false }) _proc.Kill();
        }
        catch
        {
            // already gone
        }
        _proc = null;
    }
}

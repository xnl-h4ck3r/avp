using System.Diagnostics;

namespace AvpMac;

/// <summary>
/// Fight audio via the system `afplay` tool: one process per sound, so
/// everything overlaps. Music is a tracked process at a lower volume.
/// </summary>
public sealed class MacAudio(Settings settings) : IFightAudio
{
    private Process? _music;

    private static string Assets => Path.Combine(AppContext.BaseDirectory, "assets");

    public void Play(string name)
    {
        if (settings.SoundEffects) AfPlay(Path.Combine(Assets, "sfx", name + ".wav"), 1)?.Dispose();
    }

    public void StartMusic()
    {
        StopMusic();
        if (settings.Music) _music = AfPlay(Path.Combine(Assets, "music", "fight.mp3"), 0.45);
    }

    public void KeepMusicPlaying()
    {
        if (_music is { HasExited: true }) StartMusic();
    }

    /// <summary>afplay has no live volume, so stop halfway through the fade.</summary>
    public void FadeMusic(float level)
    {
        if (level <= 0.5f) StopMusic();
    }

    public void StopMusic()
    {
        try { if (_music is { HasExited: false }) _music.Kill(); }
        catch { /* already gone */ }
        _music?.Dispose();
        _music = null;
    }

    private static Process? AfPlay(string path, double volume)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var psi = new ProcessStartInfo("afplay") { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add(volume.ToString(System.Globalization.CultureInfo.InvariantCulture));
            psi.ArgumentList.Add(path);
            return Process.Start(psi);
        }
        catch
        {
            return null;    // no afplay: stay silent rather than stop the fight
        }
    }
}

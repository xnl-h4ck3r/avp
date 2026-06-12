using System.Runtime.InteropServices;
using System.Text;

namespace Avp;

/// <summary>
/// Playback of the sampled fight sounds in assets/sfx (selected by
/// tools/pick_sounds.py). Uses winmm MCI with one alias per sound, so
/// different sounds overlap freely instead of cancelling each other —
/// retriggering a sound restarts only that sound.
/// </summary>
internal static class SoundFx
{
    public static bool Enabled { get; set; } = true;

    private static readonly HashSet<string> _open = new();
    private static readonly object _lock = new();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendString(string cmd, StringBuilder? ret, int retLen, nint callback);

    private static string Dir => Path.Combine(AppContext.BaseDirectory, "assets", "sfx");

    /// <summary>Open every wav up front so the first hit plays instantly.</summary>
    public static void Preload()
    {
        if (!Directory.Exists(Dir)) return;
        foreach (var f in Directory.GetFiles(Dir, "*.wav"))
            Open(Path.GetFileNameWithoutExtension(f));
    }

    private static bool Open(string name)
    {
        lock (_lock)
        {
            if (_open.Contains(name)) return true;
            string path = Path.Combine(Dir, name + ".wav");
            if (!File.Exists(path)) return false;
            if (mciSendString($"open \"{path}\" type waveaudio alias sfx_{name}", null, 0, 0) != 0)
                return false;
            _open.Add(name);
            return true;
        }
    }

    public static void Play(string name)
    {
        if (!Enabled || !Open(name)) return;
        mciSendString($"seek sfx_{name} to start", null, 0, 0);
        mciSendString($"play sfx_{name}", null, 0, 0);
    }

    public static void CloseAll()
    {
        lock (_lock)
        {
            foreach (var name in _open)
                mciSendString($"close sfx_{name}", null, 0, 0);
            _open.Clear();
        }
    }
}

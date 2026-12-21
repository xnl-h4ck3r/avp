using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

namespace Avp;

/// <summary>
/// Fight audio through winmm MCI. Every sound has its own device, so they
/// overlap; retriggering one restarts only that one. Effects run on their own
/// thread because an MCI call can block for longer than a frame. The music
/// stays on the UI thread: its MCI driver needs a message loop.
/// </summary>
internal sealed class WinAudio : IFightAudio, IDisposable
{
    private const int MusicVolume = 480;    // 0..1000, kept under the effects

    private readonly Settings _settings;
    private readonly BlockingCollection<string> _queue = new();
    private readonly Thread _worker;
    private bool _musicOpen;
    private int _volume;

    private static string Assets => Path.Combine(AppContext.BaseDirectory, "assets");

    public WinAudio(Settings settings)
    {
        _settings = settings;
        _worker = new Thread(PlayQueued) { IsBackground = true, Name = "AVP sound effects" };
        _worker.Start();
    }

    public void Play(string name)
    {
        if (_settings.SoundEffects && !_queue.IsAddingCompleted) _queue.Add(name);
    }

    private void PlayQueued()
    {
        // MCI devices belong to the thread that opened them
        var open = new HashSet<string>();
        foreach (string name in _queue.GetConsumingEnumerable())
        {
            if (!open.Contains(name))
            {
                string path = Path.Combine(Assets, "sfx", name + ".wav");
                if (!File.Exists(path) || !Mci($"open \"{path}\" type waveaudio alias sfx_{name}")) continue;
                open.Add(name);
            }
            Mci($"seek sfx_{name} to start");
            Mci($"play sfx_{name}");
        }
        foreach (string name in open) Mci($"close sfx_{name}");
    }

    public void StartMusic()
    {
        StopMusic();
        string track = Path.Combine(Assets, "music", "fight.mp3");
        if (!_settings.Music || !File.Exists(track)) return;
        if (!Mci($"open \"{track}\" type mpegvideo alias fightmusic")) return;
        _musicOpen = true;
        _volume = -1;
        FadeMusic(1);
        Mci("play fightmusic");
    }

    public void KeepMusicPlaying()
    {
        if (!_musicOpen) return;
        var mode = new StringBuilder(32);
        mciSendString("status fightmusic mode", mode, mode.Capacity, 0);
        if (mode.ToString() == "stopped") Mci("play fightmusic from 0");
    }

    public void FadeMusic(float level)
    {
        int v = (int)(MusicVolume * Math.Clamp(level, 0, 1));
        if (!_musicOpen || Math.Abs(v - _volume) < 8) return;
        _volume = v;
        Mci($"setaudio fightmusic volume to {v}");
    }

    public void StopMusic()
    {
        if (!_musicOpen) return;
        Mci("close fightmusic");
        _musicOpen = false;
    }

    public void Dispose()
    {
        StopMusic();
        _queue.CompleteAdding();
        _worker.Join(500);
    }

    private static bool Mci(string cmd)
    {
        int error = mciSendString(cmd, null, 0, 0);
        if (error != 0) Log.Write($"audio: error {error} from '{cmd}'");
        return error == 0;
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendString(string cmd, StringBuilder? ret, int retLen, nint callback);
}

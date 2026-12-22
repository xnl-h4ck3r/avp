using System.Collections.Concurrent;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Avp;

/// <summary>
/// Fight audio: one WASAPI stream fed by our own <see cref="FightMixer"/>.
/// (The winmm MCI player used before stuttered: its music ran about a
/// quarter slow, in audible pulses.) Devices are opened on a worker thread,
/// since waking Bluetooth headphones can take a while.
/// </summary>
internal sealed class WinAudio : IFightAudio, IDisposable
{
    private static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    private static string Assets => Path.Combine(AppContext.BaseDirectory, "assets");

    private readonly Settings _settings;
    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _worker;
    private volatile bool _musicWanted;

    // worker thread only
    private readonly Dictionary<string, float[]?> _effects = new();
    private WasapiOut? _output;
    private FightMixer? _mixer;
    private MediaFoundationReader? _track;

    public WinAudio(Settings settings)
    {
        _settings = settings;
        _worker = new Thread(Work) { IsBackground = true, Name = "AVP audio" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    // ---------- IFightAudio: called on the UI thread, never blocks ----------

    public void Play(string name)
    {
        if (_settings.SoundEffects) Post(() =>
        {
            if (Effect(name) is { } samples && Open()) _mixer!.Play(name, samples);
        });
    }

    public void StartMusic()
    {
        _musicWanted = _settings.Music;
        if (_musicWanted) Post(EnsureMusic);
    }

    /// <summary>The track loops by itself; this recovers from a lost device,
    /// such as headphones being unplugged.</summary>
    public void KeepMusicPlaying()
    {
        if (_musicWanted) Post(EnsureMusic);
    }

    public void FadeMusic(float level) => Post(() => _mixer?.SetMusicLevel(level));

    public void StopMusic()
    {
        _musicWanted = false;
        Post(() => _mixer?.Finish());   // lets the last effects ring out
    }

    public void Dispose()
    {
        _musicWanted = false;
        Post(Close);
        _work.CompleteAdding();
        _worker.Join(1000);
    }

    // ---------- worker thread ----------

    private void Post(Action job)
    {
        if (!_work.IsAddingCompleted) _work.Add(job);
    }

    private void Work()
    {
        foreach (var job in _work.GetConsumingEnumerable())
        {
            try { job(); }
            catch (Exception ex)
            {
                Log.Write($"audio: {ex.Message}");
                Close();    // the fight goes on in silence until it can reopen
            }
        }
    }

    private bool Open()
    {
        if (_output is { PlaybackState: PlaybackState.Playing } && !_mixer!.Ended) return true;
        Close();
        _mixer = new FightMixer(Format);
        _output = new WasapiOut(AudioClientShareMode.Shared, useEventSync: true, latency: 100);
        _output.PlaybackStopped += (_, e) => { if (e.Exception != null) Log.Write($"audio stopped: {e.Exception.Message}"); };
        _output.Init(_mixer);
        _output.Play();
        return true;
    }

    private void EnsureMusic()
    {
        if (!_musicWanted) return;
        Open();
        if (_mixer!.HasMusic) return;
        string path = Path.Combine(Assets, "music", "fight.mp3");
        if (!File.Exists(path)) { _musicWanted = false; return; }
        _track = new MediaFoundationReader(path, new MediaFoundationReader.MediaFoundationReaderSettings { RequestFloatOutput = true });
        _mixer.SetMusic(Convert(new LoopingTrack(_track).ToSampleProvider()));
    }

    private void Close()
    {
        var (output, track) = (_output, _track);
        (_output, _mixer, _track) = (null, null, null);
        try { output?.Dispose(); } catch (Exception ex) { Log.Write($"audio close: {ex.Message}"); }
        track?.Dispose();   // after the output: its thread reads from the track
    }

    private float[]? Effect(string name)
    {
        if (_effects.TryGetValue(name, out var cached)) return cached;
        string path = Path.Combine(Assets, "sfx", name + ".wav");
        float[]? samples = null;
        if (File.Exists(path))
        {
            using var reader = new WaveFileReader(path);
            var source = Convert(reader.ToSampleProvider());
            var all = new List<float>();
            var chunk = new float[Format.SampleRate];
            for (int n; (n = source.Read(chunk, 0, chunk.Length)) > 0;) all.AddRange(chunk.AsSpan(0, n));
            samples = all.ToArray();
        }
        return _effects[name] = samples;
    }

    private static ISampleProvider Convert(ISampleProvider s)
    {
        if (s.WaveFormat.SampleRate != Format.SampleRate) s = new WdlResamplingSampleProvider(s, Format.SampleRate);
        return s.WaveFormat.Channels == 1 ? new MonoToStereoSampleProvider(s) : s;
    }

    private sealed class LoopingTrack(WaveStream track) : IWaveProvider
    {
        public WaveFormat WaveFormat => track.WaveFormat;

        public int Read(byte[] buffer, int offset, int count)
        {
            int total = 0;
            bool rewound = false;
            while (total < count)
            {
                int n = track.Read(buffer, offset + total, count - total);
                if (n > 0) { total += n; rewound = false; continue; }
                if (rewound) break;     // empty even from the start
                track.Position = 0;
                rewound = true;
            }
            return total;
        }
    }
}

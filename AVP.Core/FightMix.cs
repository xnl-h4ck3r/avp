namespace Avp.Core;

/// <summary>
/// Mixes the fight's effects over its music into interleaved stereo floats.
/// Commands may come from any thread; <see cref="Render"/> runs on the audio
/// thread. Every level change is ramped and the sum is softly limited, so
/// nothing clicks or clips.
/// </summary>
public sealed class FightMix
{
    /// <summary>Fills a buffer with music, returning the samples written.</summary>
    public delegate int MusicSource(float[] buffer, int offset, int count);

    public const float MusicGain = 0.35f, EffectGain = 0.85f;
    private const int MaxVoices = 12;

    private sealed class Voice
    {
        public required string Name;
        public required float[] Samples;
        public int Position;
        public float Level = 1;
        public bool Leaving;
    }

    private readonly object _gate = new();
    private readonly List<Voice> _voices = new();
    private readonly float _voiceRamp, _musicRamp;
    private MusicSource? _music;
    private float[] _musicBuffer = [];
    private float _musicLevel, _musicTarget = 1;
    private bool _finishing;

    public FightMix(int sampleRate)
    {
        _voiceRamp = 1 / (0.012f * sampleRate);     // 12 ms
        _musicRamp = 1 / (0.12f * sampleRate);      // 120 ms
    }

    public bool HasMusic { get { lock (_gate) return _music != null; } }
    /// <summary>Finished, and the last sound has died away.</summary>
    public bool Ended { get; private set; }

    /// <summary>Start an effect. If the same one is still sounding, the old
    /// copy is faded out rather than cut.</summary>
    public void Play(string name, float[] samples)
    {
        lock (_gate)
        {
            foreach (var v in _voices) if (v.Name == name) v.Leaving = true;
            if (_voices.Count >= MaxVoices) _voices.RemoveAt(0);
            _voices.Add(new Voice { Name = name, Samples = samples });
        }
    }

    public void SetMusic(MusicSource source)
    {
        lock (_gate) { _music = source; _musicLevel = 0; _musicTarget = 1; _finishing = false; }
    }

    public void SetMusicLevel(float level)
    {
        lock (_gate) if (!_finishing) _musicTarget = Math.Clamp(level, 0, 1);
    }

    /// <summary>Fade the music out and end once the effects are done.</summary>
    public void Finish()
    {
        lock (_gate) { _finishing = true; _musicTarget = 0; }
    }

    /// <summary>Returns <paramref name="count"/>, or 0 once ended.</summary>
    public int Render(float[] buffer, int offset, int count)
    {
        lock (_gate)
        {
            if (_finishing && _voices.Count == 0 && (_music == null || _musicLevel <= 0)) Ended = true;
            if (Ended) return 0;
            // Not Array.Clear: NAudio passes a byte[] disguised as float[], of
            // which that would clear only a quarter, and old sound would build up.
            for (int i = offset; i < offset + count; i++) buffer[i] = 0;

            if (_music != null)
            {
                if (_musicBuffer.Length < count) _musicBuffer = new float[count];
                int n = _music(_musicBuffer, 0, count);
                for (int i = 0; i < n; i++)
                {
                    if (i % 2 == 0) _musicLevel += Math.Clamp(_musicTarget - _musicLevel, -_musicRamp, _musicRamp);
                    buffer[offset + i] = _musicBuffer[i] * _musicLevel * MusicGain;
                }
                if (n == 0) _music = null;
            }

            for (int k = _voices.Count - 1; k >= 0; k--)
            {
                var v = _voices[k];
                int n = Math.Min(count, v.Samples.Length - v.Position);
                for (int i = 0; i < n && v.Level > 0; i++)
                {
                    if (v.Leaving && i % 2 == 0) v.Level = Math.Max(0, v.Level - _voiceRamp);
                    buffer[offset + i] += v.Samples[v.Position + i] * v.Level * EffectGain;
                }
                v.Position += n;
                if (v.Position >= v.Samples.Length || v.Level <= 0) _voices.RemoveAt(k);
            }

            for (int i = offset; i < offset + count; i++) buffer[i] = SoftLimit(buffer[i]);
            return count;
        }
    }

    /// <summary>Untouched up to 0.8, then bends smoothly towards 1.</summary>
    private static float SoftLimit(float x)
    {
        const float knee = 0.8f;
        float a = Math.Abs(x);
        return a <= knee ? x : Math.Sign(x) * (knee + (1 - knee) * MathF.Tanh((a - knee) / (1 - knee)));
    }
}

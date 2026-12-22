using NAudio.Wave;

namespace Avp;

/// <summary>Feeds <see cref="FightMix"/> to NAudio.</summary>
internal sealed class FightMixer(WaveFormat format) : ISampleProvider
{
    private readonly FightMix _mix = new(format.SampleRate);

    public WaveFormat WaveFormat => format;
    public bool HasMusic => _mix.HasMusic;
    public bool Ended => _mix.Ended;

    public void Play(string name, float[] samples) => _mix.Play(name, samples);
    public void SetMusic(ISampleProvider source) => _mix.SetMusic(source.Read);
    public void SetMusicLevel(float level) => _mix.SetMusicLevel(level);
    public void Finish() => _mix.Finish();
    public int Read(float[] buffer, int offset, int count) => _mix.Render(buffer, offset, count);
}

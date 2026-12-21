namespace Avp.Core;

/// <summary>What the fight needs from the platform's audio.</summary>
public interface IFightAudio
{
    /// <summary>Play assets/sfx/{name}.wav; must not block.</summary>
    void Play(string name);
    void StartMusic();
    /// <summary>Called about once a second: loop the track if it ran out.</summary>
    void KeepMusicPlaying();
    /// <summary>1 = full, 0 = silent.</summary>
    void FadeMusic(float level);
    void StopMusic();
}

public sealed class SilentAudio : IFightAudio
{
    public void Play(string name) { }
    public void StartMusic() { }
    public void KeepMusicPlaying() { }
    public void FadeMusic(float level) { }
    public void StopMusic() { }
}

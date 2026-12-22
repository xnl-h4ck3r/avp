namespace Avp.Core;

public enum FightSize { Small, Normal, Large }
public enum FightScreen { Primary, Cursor }

/// <summary>User preferences, persisted to settings.json. Property names of
/// the 1.x file are kept, so existing preferences carry over.</summary>
public sealed class Settings
{
    public int WorkMinutes { get; set; } = 25;
    public int BreakMinutes { get; set; } = 5;
    public int LongBreakMinutes { get; set; } = 15;
    /// <summary>Every Nth break is a long one; 0 turns long breaks off.</summary>
    public int LongBreakEvery { get; set; } = 4;
    public bool AutoCycle { get; set; }
    public bool SoundEffects { get; set; } = true;
    public bool Music { get; set; } = true;
    public bool Notifications { get; set; } = true;
    public FightSize FightSize { get; set; } = FightSize.Normal;
    public FightScreen FightScreen { get; set; } = FightScreen.Primary;
    /// <summary>Notify instead of fighting over a full-screen app.</summary>
    public bool QuietInFullScreen { get; set; } = true;

    private static string FilePath => Path.Combine(AppData.Dir, "settings.json");

    public static Settings Load() => AppData.Load<Settings>(FilePath).Sanitized();

    public void Save() => AppData.Save(FilePath, this);

    /// <summary>The file is hand-editable, so don't trust its numbers.</summary>
    public Settings Sanitized()
    {
        WorkMinutes = Math.Clamp(WorkMinutes, 1, 240);
        BreakMinutes = Math.Clamp(BreakMinutes, 1, 60);
        LongBreakMinutes = Math.Clamp(LongBreakMinutes, 1, 120);
        LongBreakEvery = Math.Clamp(LongBreakEvery, 0, 12);
        if (!Enum.IsDefined(FightSize)) FightSize = FightSize.Normal;
        if (!Enum.IsDefined(FightScreen)) FightScreen = FightScreen.Primary;
        return this;
    }
}

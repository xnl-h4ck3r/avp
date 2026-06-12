using System.Text.Json;

namespace AvpMac;

/// <summary>
/// User preferences, persisted to ~/Library/Application Support/AVP/settings.json
/// (Environment.SpecialFolder.ApplicationData maps there on macOS).
/// </summary>
public sealed class Settings
{
    public int WorkMinutes { get; set; } = 25;
    public int BreakMinutes { get; set; } = 5;
    public bool SoundEffects { get; set; } = true;
    public bool Music { get; set; } = true;

    private static string PathFor() => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AVP", "settings.json");

    public static Settings Load()
    {
        try
        {
            string p = PathFor();
            if (File.Exists(p))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(p)) ?? new Settings();
        }
        catch
        {
            // corrupted settings fall back to defaults
        }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            string p = PathFor();
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
            File.WriteAllText(p, JsonSerializer.Serialize(this,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // best-effort
        }
    }
}

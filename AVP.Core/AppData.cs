using System.Text.Json;

namespace Avp.Core;

/// <summary>
/// The per-user data folder: %LOCALAPPDATA%\AVP on Windows,
/// ~/Library/Application Support/AVP on macOS. Set AVP_DATA to redirect it
/// (used when testing, so experiments don't touch real stats).
/// </summary>
public static class AppData
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string Dir { get; } =
        Environment.GetEnvironmentVariable("AVP_DATA") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(OperatingSystem.IsWindows()
                ? Environment.SpecialFolder.LocalApplicationData
                : Environment.SpecialFolder.ApplicationData), "AVP");

    /// <summary>Load a JSON file, or a fresh instance if missing/corrupt.
    /// A corrupt file is kept as *.bad rather than silently overwritten.</summary>
    public static T Load<T>(string path) where T : new()
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? new T();
        }
        catch (Exception ex)
        {
            Log.Write($"could not read {Path.GetFileName(path)}: {ex.Message}");
            try { File.Copy(path, path + ".bad", overwrite: true); } catch { /* best effort */ }
        }
        return new T();
    }

    /// <summary>Write via a temp file so a crash can't leave half a file.</summary>
    public static void Save<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Write($"could not save {Path.GetFileName(path)}: {ex.Message}");
        }
    }
}

/// <summary>Tiny diagnostic log (log.txt in the data folder), size-capped.</summary>
public static class Log
{
    private const long MaxBytes = 256 * 1024;
    private static readonly object Gate = new();

    public static void Write(string msg)
    {
        try
        {
            lock (Gate)
            {
                string path = Path.Combine(AppData.Dir, "log.txt");
                Directory.CreateDirectory(AppData.Dir);
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                    File.Move(path, path + ".old", overwrite: true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {msg}{Environment.NewLine}");
            }
        }
        catch
        {
            // logging must never break the app
        }
    }
}

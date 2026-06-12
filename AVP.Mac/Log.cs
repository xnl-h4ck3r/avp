namespace AvpMac;

/// <summary>Tiny diagnostic log: ~/Library/Application Support/AVP/log.txt
/// on macOS (ApplicationData maps there; ~/.config/AVP on Linux).</summary>
public static class Log
{
    private static readonly string PathFor = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AVP", "log.txt");

    public static void Write(string msg)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathFor)!);
            File.AppendAllText(PathFor, $"{DateTime.Now:HH:mm:ss.fff} {msg}\n");
        }
        catch
        {
            // logging must never break the app
        }
    }
}

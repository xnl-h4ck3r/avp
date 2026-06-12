namespace Avp;

/// <summary>Tiny diagnostic log: %LOCALAPPDATA%\AVP\log.txt.</summary>
internal static class Log
{
    private static readonly string PathFor = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AVP", "log.txt");

    public static void Write(string msg)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathFor)!);
            File.AppendAllText(PathFor, $"{DateTime.Now:HH:mm:ss.fff} {msg}\r\n");
        }
        catch
        {
            // logging must never break the app
        }
    }
}

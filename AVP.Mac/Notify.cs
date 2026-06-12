using System.Diagnostics;

namespace AvpMac;

/// <summary>
/// macOS notifications via `osascript display notification` — works from an
/// unsigned bundle, unlike UNUserNotificationCenter which needs signing.
/// </summary>
public static class Notify
{
    public static void Show(string message)
    {
        try
        {
            var psi = new ProcessStartInfo("osascript")
            { UseShellExecute = false, CreateNoWindow = true };
            // ArgumentList handles quoting; strip embedded quotes from the
            // message so it cannot break out of the AppleScript string
            string safe = message.Replace("\"", "'");
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add($"display notification \"{safe}\" with title \"AVP\"");
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            Log.Write($"notification failed: {ex.Message}");
        }
    }
}

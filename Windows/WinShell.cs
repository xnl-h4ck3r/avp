using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Avp;

/// <summary>Small questions for, and requests to, Windows itself.</summary>
internal static class WinShell
{
    /// <summary>A full-screen app, game or presentation is in front.</summary>
    public static bool IsFullScreenBusy =>
        SHQueryUserNotificationState(out int state) == 0 && state is 2 or 3 or 4;

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Launch at sign-in, for this user only.</summary>
    public static bool StartsWithWindows
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("AVP") is string s && s.Contains(Environment.ProcessPath ?? "?", StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("AVP", $"\"{Environment.ProcessPath}\" --tray");
            else k.DeleteValue("AVP", throwOnMissingValue: false);
        }
    }

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(nint handle);
}

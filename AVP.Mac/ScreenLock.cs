using System.Runtime.InteropServices;

namespace AvpMac;

/// <summary>
/// Screen-lock detection on macOS via the CoreGraphics session dictionary
/// (key CGSSessionScreenIsLocked). Returns false on other platforms and on
/// any failure, so the timer simply keeps running if detection breaks.
/// </summary>
public static class ScreenLock
{
    private const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const uint Utf8 = 0x08000100;

    [DllImport(CG)] private static extern nint CGSessionCopyCurrentDictionary();
    [DllImport(CF)] private static extern nint CFDictionaryGetValue(nint dict, nint key);
    [DllImport(CF)] private static extern nint CFStringCreateWithCString(nint alloc, string s, uint enc);
    [DllImport(CF)] private static extern bool CFBooleanGetValue(nint b);
    [DllImport(CF)] private static extern void CFRelease(nint obj);

    public static bool IsLocked()
    {
        if (!OperatingSystem.IsMacOS()) return false;
        nint dict = 0, key = 0;
        try
        {
            dict = CGSessionCopyCurrentDictionary();
            if (dict == 0) return false;
            key = CFStringCreateWithCString(0, "CGSSessionScreenIsLocked", Utf8);
            nint val = CFDictionaryGetValue(dict, key);
            return val != 0 && CFBooleanGetValue(val);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (key != 0) CFRelease(key);
            if (dict != 0) CFRelease(dict);
        }
    }
}

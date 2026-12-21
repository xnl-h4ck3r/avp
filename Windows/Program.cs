namespace Avp;

internal static class Program
{
    /// <summary>
    /// AVP                    start, and open the panel
    /// AVP --tray             start quietly in the tray (used at sign-in)
    /// AVP --fight [seconds]  start a break right away
    /// AVP --work seconds     short work session, to see work turn into a break
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "avp-pomodoro-tray", out bool first);
        using var openPanel = new EventWaitHandle(false, EventResetMode.AutoReset, "avp-pomodoro-open-panel");
        if (!first)
        {
            openPanel.Set();    // the running copy shows itself
            return;
        }

        TimeSpan? Seconds(string flag, TimeSpan? fallback)
        {
            int i = Array.IndexOf(args, flag);
            if (i < 0) return null;
            return i + 1 < args.Length && int.TryParse(args[i + 1], out int s) && s > 0 ? TimeSpan.FromSeconds(s) : fallback;
        }

        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => Log.Write($"unhandled: {e.Exception}");
        using var tray = new TrayContext(openPanel);
        if ((Seconds("--fight", TimeSpan.FromMinutes(5)) ?? Seconds("-f", TimeSpan.FromMinutes(5))) is { } fight)
            tray.App.Pomodoro.StartBreak(fight);
        else if (Seconds("--work", null) is { } work)
            tray.App.Pomodoro.StartWork(work);
        else if (!args.Contains("--tray"))
            tray.ShowPanel();
        Application.Run(tray);
    }
}

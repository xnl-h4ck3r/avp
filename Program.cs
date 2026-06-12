namespace Avp;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "avp-pomodoro-tray", out bool firstInstance);
        if (!firstInstance)
        {
            // a silent exit here looks like "the app is broken" — say why
            MessageBox.Show("AVP is already running — look for the tray icon.\n" +
                "(Exit the running copy first if you want to restart it.)",
                "AVP", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // `AVP --fight [seconds]` starts a fight immediately (handy for
        // testing); `AVP --work <seconds>` runs a short work session to
        // exercise the work->break transition.
        TimeSpan? immediateFight = null, testWork = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is "--fight" or "-f")
            {
                immediateFight = i + 1 < args.Length && int.TryParse(args[i + 1], out int secs)
                    ? TimeSpan.FromSeconds(secs)
                    : TimeSpan.FromMinutes(5);
            }
            if (args[i] is "--work" && i + 1 < args.Length && int.TryParse(args[i + 1], out int w))
                testWork = TimeSpan.FromSeconds(w);
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayContext(immediateFight, testWork));
    }
}

using System.Globalization;

namespace Avp.Core;

/// <summary>Completed pomodoros per day plus the all-time fight tally,
/// persisted to stats.json.</summary>
public sealed class Stats
{
    public sealed class Day
    {
        public int Pomodoros { get; set; }
        public int FocusMinutes { get; set; }
    }

    public Dictionary<string, Day> Days { get; set; } = new();
    public int AlienWins { get; set; }
    public int PredatorWins { get; set; }

    private static string FilePath => Path.Combine(AppData.Dir, "stats.json");
    private static string Key(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static Stats Load()
    {
        var s = AppData.Load<Stats>(FilePath);
        s.Days ??= new();
        return s;
    }

    public void Save() => AppData.Save(FilePath, this);

    public void AddPomodoro(DateTime day, int minutes)
    {
        if (!Days.TryGetValue(Key(day), out var d)) Days[Key(day)] = d = new Day();
        d.Pomodoros++;
        d.FocusMinutes += minutes;
    }

    public void AddWin(Side winner)
    {
        if (winner == Side.Alien) AlienWins++; else PredatorWins++;
    }

    public Day On(DateTime day) => Days.TryGetValue(Key(day), out var d) ? d : new Day();

    /// <summary>Consecutive days with a pomodoro, ending today — or
    /// yesterday, so the streak isn't shown as lost before today's first.</summary>
    public int Streak(DateTime today)
    {
        var d = today.Date;
        if (On(d).Pomodoros == 0) d = d.AddDays(-1);
        int n = 0;
        for (; On(d).Pomodoros > 0; d = d.AddDays(-1)) n++;
        return n;
    }
}

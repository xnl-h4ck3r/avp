using Avp.Core;

namespace Avp.Tests;

public class PomodoroTests
{
    private TimeSpan _now = TimeSpan.FromHours(5);
    private readonly Settings _settings = new() { WorkMinutes = 25, BreakMinutes = 5, LongBreakMinutes = 15, LongBreakEvery = 4 };
    private readonly Stats _stats = new();
    private readonly Pomodoro _p;

    static PomodoroTests() => TestData.Isolate();

    public PomodoroTests() => _p = new Pomodoro(_settings, _stats, () => _now, () => new DateTime(2026, 6, 12));

    private void Run(TimeSpan t)
    {
        for (var end = _now + t; _now < end;) { _now += TimeSpan.FromSeconds(1); _p.Tick(); }
    }

    [Fact]
    public void Work_flows_into_break_then_idle_and_is_counted()
    {
        _p.StartWork();
        Run(TimeSpan.FromMinutes(24.9));
        Assert.Equal(Session.Work, _p.Session);
        Run(TimeSpan.FromSeconds(10));
        Assert.Equal(Session.ShortBreak, _p.Session);
        Assert.Equal(1, _stats.On(new DateTime(2026, 6, 12)).Pomodoros);
        Assert.Equal(25, _stats.On(new DateTime(2026, 6, 12)).FocusMinutes);
        Run(TimeSpan.FromMinutes(5));
        Assert.Equal(Session.Idle, _p.Session);
    }

    [Fact]
    public void Every_fourth_break_is_long_and_auto_cycle_continues()
    {
        _settings.AutoCycle = true;
        var breaks = new List<Session>();
        _p.Started += s => { if (s is Session.ShortBreak or Session.LongBreak) breaks.Add(s); };
        _p.StartWork();
        Run(TimeSpan.FromMinutes(25 * 5 + 5 * 3 + 15 + 1));
        Assert.Equal([Session.ShortBreak, Session.ShortBreak, Session.ShortBreak, Session.LongBreak, Session.ShortBreak], breaks);
    }

    [Fact]
    public void Long_breaks_can_be_turned_off()
    {
        _settings.LongBreakEvery = 0;
        for (int i = 0; i < 6; i++)
        {
            _p.StartWork(TimeSpan.FromSeconds(5));
            Run(TimeSpan.FromSeconds(6));
            Assert.Equal(Session.ShortBreak, _p.Session);
        }
    }

    [Fact]
    public void Pause_freezes_the_countdown()
    {
        _p.StartWork();
        Run(TimeSpan.FromMinutes(10));
        _p.TogglePause();
        Run(TimeSpan.FromHours(2));
        Assert.Equal(15, _p.Remaining.TotalMinutes, 1);
        _p.TogglePause();
        Run(TimeSpan.FromMinutes(1));
        Assert.Equal(14, _p.Remaining.TotalMinutes, 1);
        Assert.Equal(Session.Work, _p.Session);
    }

    [Fact]
    public void Unlocking_does_not_undo_a_manual_pause()
    {
        _p.StartWork();
        _p.TogglePause();
        _p.SetLocked(true);
        _p.SetLocked(false);
        Assert.True(_p.IsPaused);
        _p.TogglePause();
        _p.SetLocked(true);
        Assert.True(_p.IsPaused);
        _p.SetLocked(false);
        Assert.False(_p.IsPaused);
        Assert.Equal(25, _p.Remaining.TotalMinutes, 1);
    }

    [Fact]
    public void Sleeping_through_a_session_does_not_complete_it()
    {
        _p.StartWork();
        Run(TimeSpan.FromMinutes(5));
        _now += TimeSpan.FromHours(8);
        _p.Tick();
        Assert.Equal(Session.Work, _p.Session);
        Assert.Equal(20, _p.Remaining.TotalMinutes, 1);
    }

    [Fact]
    public void Skipped_work_is_not_counted_but_extended_work_is_in_full()
    {
        _p.StartWork();
        _p.Skip();
        Assert.Equal(Session.ShortBreak, _p.Session);
        Assert.Empty(_stats.Days);
        _p.StartWork();
        _p.Extend(TimeSpan.FromMinutes(5));
        Run(TimeSpan.FromMinutes(31));
        Assert.Equal(30, _stats.On(new DateTime(2026, 6, 12)).FocusMinutes);
    }

    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(59.2, "01:00")]
    [InlineData(1500, "25:00")]
    [InlineData(3600, "1:00:00")]   // 1.x showed "00:00" for a 60 min session
    public void Formats_time(double seconds, string expected) =>
        Assert.Equal(expected, Pomodoro.Format(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Streak_survives_until_the_day_is_over()
    {
        var today = new DateTime(2026, 3, 2);
        foreach (int back in new[] { 1, 2, 3, 5 }) _stats.AddPomodoro(today.AddDays(-back), 25);
        Assert.Equal(3, _stats.Streak(today));
        _stats.AddPomodoro(today, 25);
        Assert.Equal(4, _stats.Streak(today));
        Assert.Equal(0, _stats.Streak(today.AddDays(2)));
    }

    [Fact]
    public void Old_and_hand_edited_settings_load_safely()
    {
        Directory.CreateDirectory(AppData.Dir);
        string path = Path.Combine(AppData.Dir, "settings.json");
        File.WriteAllText(path, """{"WorkMinutes": 45, "BreakMinutes": 3, "SoundEffects": false, "Music": true}""");
        var s = Settings.Load();
        Assert.Equal((45, 3, 15, false), (s.WorkMinutes, s.BreakMinutes, s.LongBreakMinutes, s.SoundEffects));
        File.WriteAllText(path, """{"WorkMinutes": -7, "FightSize": 99}""");
        Assert.Equal((1, FightSize.Normal), (Settings.Load().WorkMinutes, Settings.Load().FightSize));
        File.WriteAllText(path, "{ nope");
        Assert.Equal(25, Settings.Load().WorkMinutes);
        Assert.True(File.Exists(path + ".bad"));
    }
}

internal static class TestData
{
    /// <summary>Point AVP_DATA at a throwaway folder before AppData loads.</summary>
    public static void Isolate() => Environment.SetEnvironmentVariable("AVP_DATA",
        Path.Combine(Path.GetTempPath(), "avp-tests-" + Environment.ProcessId));
}

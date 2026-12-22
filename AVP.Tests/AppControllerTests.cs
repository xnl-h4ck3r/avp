using Avp.Core;

namespace Avp.Tests;

public class AppControllerTests : IShell
{
    static AppControllerTests() => TestData.Isolate();

    private TimeSpan _now = TimeSpan.FromHours(1);
    private readonly AppController _app;
    private readonly List<FightOptionsBase> _fights = new();
    private bool _showing;
    private int _notices;

    public AppControllerTests() =>
        _app = new AppController(this, new Settings { WorkMinutes = 1, BreakMinutes = 5 }, new Stats(), () => _now);

    void IShell.Notify(string message) => _notices++;
    void IShell.ShowFight(FightOptionsBase o) { _fights.Add(o); _showing = true; }
    void IShell.StopFight() => _showing = false;
    public bool IsFullScreenBusy { get; set; }
    void IShell.Refresh() { }

    private void Run(double seconds)
    {
        for (double t = 0; t < seconds; t++) { _now += TimeSpan.FromSeconds(1); _app.Tick(); }
    }

    [Fact]
    public void The_break_brings_a_fight_as_long_as_the_break()
    {
        _app.Perform(PanelAction.Primary);
        Assert.Empty(_fights);
        Run(61);
        Assert.True(_showing);
        Assert.Equal(5, _fights.Single().Duration.TotalMinutes, 1);
        Run(301);
        Assert.False(_showing);
    }

    [Fact]
    public void A_long_break_is_split_into_bouts_and_the_clock_covers_it_all()
    {
        _app.Settings.BreakMinutes = 15;
        _app.Pomodoro.StartBreak();
        Assert.Equal((5, 10), (_fights[0].Duration.TotalMinutes, _fights[0].ClockOffset.TotalMinutes));
        Run(297);
        _app.FightEnded(Side.Alien);
        Assert.Equal(2, _fights.Count);
        Assert.Equal(10, (_fights[1].Duration + _fights[1].ClockOffset).TotalMinutes, 0);
        Assert.Equal((1, 0), (_app.Stats.AlienWins, _app.Stats.PredatorWins));
    }

    [Fact]
    public void Pausing_a_break_stops_the_fight_and_resuming_restarts_it()
    {
        _app.Pomodoro.StartBreak();
        Run(60);
        _app.Perform(PanelAction.Primary);
        Assert.False(_showing);
        _app.Perform(PanelAction.Primary);
        Assert.True(_showing);
        Assert.Equal(4, _fights.Last().Duration.TotalMinutes, 1);
    }

    [Fact]
    public void Demo_leaves_the_timer_and_score_alone()
    {
        _app.Settings.WorkMinutes = 25;
        _app.Pomodoro.StartWork();
        Run(30);
        _app.Perform(PanelAction.Demo);
        Assert.True(_showing);
        Assert.Equal(Session.Work, _app.Pomodoro.Session);
        _app.FightEnded(Side.Predator);
        Assert.Equal(0, _app.Stats.PredatorWins);
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 0)]
    public void Notifications_can_be_switched_off(bool on, int expected)
    {
        _app.Settings.Notifications = on;
        _app.Pomodoro.StartWork();      // "the hunt is on"
        Run(61);                        // "work session over"
        Run(301);                       // "break over"
        Assert.Equal(expected, _notices);
    }

    [Fact]
    public void Full_screen_apps_are_left_in_peace()
    {
        IsFullScreenBusy = true;
        _app.Pomodoro.StartBreak();
        Assert.Empty(_fights);
        _app.Settings.QuietInFullScreen = false;
        _app.Pomodoro.StartBreak();
        Assert.Single(_fights);
    }
}

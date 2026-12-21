using System.Runtime.InteropServices;

namespace Avp;

/// <summary>Hosts the <see cref="ControlPanel"/> next to the tray. Closes
/// when it loses focus, like the system flyouts.</summary>
internal sealed class PanelWindow : LayeredWindow
{
    private readonly ControlPanel _panel;
    private float _dpi = 1;
    private long _hiddenAt;

    public event Action<PanelAction>? Action;

    public PanelWindow(ControlPanel panel)
    {
        _panel = panel;
        Text = "AVP";
        KeyPreview = true;
        AccessibleName = "AVP pomodoro timer. Space starts or pauses, Escape closes.";
        _ = Handle;     // so other threads can BeginInvoke before it is shown
    }

    /// <summary>Tray click: open, or close if already open.</summary>
    public void Toggle()
    {
        // the click itself took focus away and closed the panel; don't reopen
        if (Visible || Environment.TickCount64 - _hiddenAt < 250) { HidePanel(); return; }
        ShowPanel();
    }

    public void ShowPanel()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        _dpi = DpiAt(area.Location) / 96f;
        int w = (int)(ControlPanel.Width * _dpi), h = (int)(ControlPanel.Height * _dpi), gap = (int)(12 * _dpi);
        SetCanvas(new Rectangle(area.Right - w - gap, area.Bottom - h - gap, w, h));
        _panel.PointerAt(-1, -1);
        Show();
        Redraw();
        Activate();
        SetForegroundWindow(Handle);
    }

    public void HidePanel()
    {
        if (!Visible) return;
        _hiddenAt = Environment.TickCount64;
        Hide();
    }

    public void Redraw()
    {
        if (Visible)
            Render(new Rectangle(0, 0, Width, Height), c => { c.Scale(_dpi); _panel.Draw(c); });
    }

    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); HidePanel(); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        float x = e.X / _dpi, y = e.Y / _dpi;
        _panel.PointerAt(x, y);
        Cursor = _panel.HitTest(x, y) == PanelAction.None ? Cursors.Default : Cursors.Hand;
        Redraw();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _panel.PointerAt(-1, -1);
        Redraw();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) Do(_panel.HitTest(e.X / _dpi, e.Y / _dpi));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) HidePanel();
        else if (e.KeyCode is Keys.Space or Keys.Enter) Do(PanelAction.Primary);
    }

    private void Do(PanelAction a)
    {
        if (a == PanelAction.None) return;
        if (a == PanelAction.Close) HidePanel(); else Action?.Invoke(a);
        Redraw();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HidePanel(); }    // Alt+F4
        base.OnFormClosing(e);
    }

    private static uint DpiAt(Point p) =>
        GetDpiForMonitor(MonitorFromPoint(p, 2), 0, out uint x, out _) == 0 ? x : 96;

    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point p, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace AvpMac;

/// <summary>Hosts the <see cref="ControlPanel"/> under the menu bar.</summary>
public sealed class PanelWindow : Window
{
    private readonly ControlPanel _panel;
    private readonly SkiaView _view;

    public event Action<PanelAction>? Action;

    public PanelWindow(ControlPanel panel)
    {
        _panel = panel;
        _view = new SkiaView(_panel.Draw);
        Title = "AVP";
        SystemDecorations = SystemDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Topmost = true;
        CanResize = false;
        ShowInTaskbar = false;
        Width = ControlPanel.Width;
        Height = ControlPanel.Height;
        Content = _view;

        Deactivated += (_, _) => Hide();
        PointerMoved += (_, e) =>
        {
            var p = e.GetPosition(_view);
            _panel.PointerAt((float)p.X, (float)p.Y);
            Cursor = new Cursor(_panel.HitTest((float)p.X, (float)p.Y) == PanelAction.None
                ? StandardCursorType.Arrow : StandardCursorType.Hand);
            Redraw();
        };
        PointerExited += (_, _) => { _panel.PointerAt(-1, -1); Redraw(); };
        PointerReleased += (_, e) =>
        {
            var p = e.GetPosition(_view);
            if (e.InitialPressMouseButton == MouseButton.Left) Do(_panel.HitTest((float)p.X, (float)p.Y));
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Hide();
            else if (e.Key is Key.Space or Key.Enter) Do(PanelAction.Primary);
        };
        Closing += (_, e) =>
        {
            if (e.CloseReason == WindowCloseReason.WindowClosing) { e.Cancel = true; Hide(); }
        };
    }

    public void ShowPanel()
    {
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is { } s)
            Position = new PixelPoint(
                s.WorkingArea.Right - (int)((Width + 12) * s.Scaling), s.WorkingArea.Y + (int)(12 * s.Scaling));
        Show();
        Activate();
    }

    public void Redraw() { if (IsVisible) _view.InvalidateVisual(); }

    private void Do(PanelAction a)
    {
        // settings are in the menu-bar menu, which macOS won't let us open
        if (a is PanelAction.Close or PanelAction.Menu) Hide();
        else if (a != PanelAction.None) Action?.Invoke(a);
        Redraw();
    }
}

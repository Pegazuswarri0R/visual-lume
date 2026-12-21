using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Windows;

/// <summary>
/// Compact crystal pill docked directly over an open region of the Windows 11 Taskbar
/// (left corner or next to the system tray). Expands the full Crystal Dock on hover or click
/// without competing for taskbar space or injecting into explorer.exe.
/// </summary>
public partial class DockTaskbarTriggerWindow : Window
{
    private readonly DispatcherTimer _syncTimer;
    private DockConfig _cfg = new();
    private bool _hibernated;
    private bool _expanded;
    private bool _pinned;
    private bool _isMouseOverPill;
    private double _taskbarTopDip;

    public event Action? TriggerHovered;
    public event Action? TriggerClicked;
    public event Action? TriggerRightClicked;

    public bool IsExpanded => _expanded;
    public bool IsPinned => _pinned;
    public double TaskbarTopDip => _taskbarTopDip > 0 ? _taskbarTopDip : SystemParameters.WorkArea.Bottom;

    public DockTaskbarTriggerWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;

        _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _syncTimer.Tick += (_, _) => SyncWithTaskbar();
        _syncTimer.Start();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int ex = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
        ex |= Win32Interop.WS_EX_TOOLWINDOW | Win32Interop.WS_EX_NOACTIVATE;
        Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, ex);

        ApplyConfig(_cfg);
        SyncWithTaskbar();
    }

    public void ApplyConfig(DockConfig cfg)
    {
        _cfg = cfg;
        ApplyVisualStyle();
        UpdateTooltip();
        SyncWithTaskbar();
    }

    public void SetHibernated(bool hibernated)
    {
        _hibernated = hibernated;
        if (hibernated)
        {
            Visibility = Visibility.Hidden;
        }
        else
        {
            SyncWithTaskbar();
        }
    }

    public void SetDockState(bool expanded, bool pinned)
    {
        if (_expanded == expanded && _pinned == pinned) return;
        _expanded = expanded;
        _pinned = pinned;

        ChevronText.Text = expanded ? "▾" : "▴";
        StatusDot.Fill = pinned
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 240, 255))
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(140, 255, 26));
        StatusDot.Opacity = expanded || pinned ? 1.0 : 0.65;

        ApplyVisualStyle();
        UpdateTooltip();
    }

    public Rect GetTriggerRectDip()
    {
        double w = ActualWidth > 0 ? ActualWidth : 74;
        double h = ActualHeight > 0 ? ActualHeight : 40;
        return new Rect(Left, Top, w, h);
    }

    private void UpdateTooltip()
    {
        if (_pinned)
        {
            TriggerPill.ToolTip = "Visual Lume Dock (Fixado) — Clique para recolher • Botão direito abre o Studio";
        }
        else if (_cfg.ExpandOnHover)
        {
            TriggerPill.ToolTip = "Visual Lume Dock — Passe o mouse para expandir • Clique para fixar • Botão direito abre o Studio";
        }
        else
        {
            TriggerPill.ToolTip = "Visual Lume Dock — Clique para abrir/fechar • Botão direito abre o Studio";
        }
    }

    private void ApplyVisualStyle()
    {
        byte baseAlpha = (byte)Math.Clamp((int)(Math.Max(_cfg.GlassOpacity, 0.24) * 255), 55, 235);
        if (_isMouseOverPill || _expanded)
            baseAlpha = (byte)Math.Min(245, baseAlpha + 35);

        var tint = RgbColor.FromHex(_cfg.GlassTintHex, new RgbColor(140, 255, 26));
        bool highlight = _expanded || _isMouseOverPill;

        switch (_cfg.GlassStyle)
        {
            case "clear":
                TriggerPill.Background = new SolidColorBrush(
                    System.Windows.Media.Color.FromArgb(highlight ? (byte)110 : (byte)55, 16, 24, 34));
                TriggerPill.BorderBrush = new SolidColorBrush(
                    highlight
                        ? System.Windows.Media.Color.FromArgb(190, 140, 255, 26)
                        : System.Windows.Media.Color.FromArgb(80, 255, 255, 255));
                TriggerSpecular.Visibility = Visibility.Collapsed;
                break;

            case "crystal":
                TriggerPill.Background = new LinearGradientBrush(
                    System.Windows.Media.Color.FromArgb(baseAlpha, 215, 236, 252),
                    System.Windows.Media.Color.FromArgb((byte)Math.Max(40, baseAlpha - 25), 140, 178, 212),
                    new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
                TriggerPill.BorderBrush = new SolidColorBrush(
                    highlight
                        ? System.Windows.Media.Color.FromArgb(220, 140, 255, 26)
                        : System.Windows.Media.Color.FromArgb(175, 255, 255, 255));
                TriggerSpecular.Visibility = Visibility.Visible;
                break;

            case "tinted":
                TriggerPill.Background = new LinearGradientBrush(
                    System.Windows.Media.Color.FromArgb(baseAlpha, tint.R, tint.G, tint.B),
                    System.Windows.Media.Color.FromArgb((byte)Math.Min(245, baseAlpha + 20), (byte)(tint.R * 0.28), (byte)(tint.G * 0.28), (byte)(tint.B * 0.28)),
                    new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
                TriggerPill.BorderBrush = new SolidColorBrush(
                    highlight
                        ? System.Windows.Media.Color.FromArgb(230, 255, 255, 255)
                        : System.Windows.Media.Color.FromArgb(165, tint.R, tint.G, tint.B));
                TriggerSpecular.Visibility = Visibility.Visible;
                break;

            case "solid":
                TriggerPill.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(238, 12, 17, 24));
                TriggerPill.BorderBrush = new SolidColorBrush(
                    highlight
                        ? System.Windows.Media.Color.FromArgb(215, 140, 255, 26)
                        : System.Windows.Media.Color.FromArgb(100, 148, 163, 184));
                TriggerSpecular.Visibility = Visibility.Collapsed;
                break;

            default: // dark_acrylic
                TriggerPill.Background = new LinearGradientBrush(
                    System.Windows.Media.Color.FromArgb(baseAlpha, 16, 23, 34),
                    System.Windows.Media.Color.FromArgb((byte)Math.Min(245, baseAlpha + 30), 8, 12, 18),
                    new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
                TriggerPill.BorderBrush = new SolidColorBrush(
                    highlight
                        ? System.Windows.Media.Color.FromArgb(220, 140, 255, 26)
                        : System.Windows.Media.Color.FromArgb(135, 255, 255, 255));
                TriggerSpecular.Visibility = Visibility.Visible;
                break;
        }
    }

    public void SyncWithTaskbar()
    {
        if (_hibernated || Win32Interop.IsForegroundFullscreen())
        {
            if (Visibility == Visibility.Visible)
                Visibility = Visibility.Hidden;
            return;
        }

        IntPtr trayHwnd = Win32Interop.FindWindow("Shell_TrayWnd", null);
        if (trayHwnd == IntPtr.Zero || !Win32Interop.IsWindowVisible(trayHwnd) ||
            !Win32Interop.GetWindowRect(trayHwnd, out var tbRect))
        {
            if (Visibility == Visibility.Visible)
                Visibility = Visibility.Hidden;
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        double screenHeightPx = SystemParameters.PrimaryScreenHeight * scaleY;
        // Hide if Windows taskbar is currently auto-hidden below the bottom edge
        if (tbRect.Height < 24 || tbRect.Top >= screenHeightPx - 4)
        {
            if (Visibility == Visibility.Visible)
                Visibility = Visibility.Hidden;
            return;
        }

        double tbLeft = tbRect.Left / scaleX;
        double tbTop = tbRect.Top / scaleY;
        double tbRight = tbRect.Right / scaleX;
        double tbHeight = tbRect.Height / scaleY;
        _taskbarTopDip = tbTop;

        double pillW = ActualWidth > 10 ? ActualWidth : 74;
        double pillH = ActualHeight > 10 ? ActualHeight : 40;
        double offset = Math.Clamp(_cfg.TaskbarOffsetPx, 0, 400);

        double targetLeft;
        if (string.Equals(_cfg.DisplayMode, "taskbar_right", StringComparison.OrdinalIgnoreCase))
        {
            double anchorRight = tbRight - 140;
            IntPtr notifyHwnd = Win32Interop.FindWindowEx(trayHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
            if (notifyHwnd != IntPtr.Zero && Win32Interop.GetWindowRect(notifyHwnd, out var notifyRect) && notifyRect.Left > tbRect.Left)
            {
                anchorRight = (notifyRect.Left / scaleX) - 8;
            }
            targetLeft = anchorRight - pillW - offset;
        }
        else // taskbar_left
        {
            targetLeft = tbLeft + offset;
        }

        targetLeft = Math.Clamp(targetLeft, tbLeft + 2, Math.Max(tbLeft + 2, tbRight - pillW - 2));
        double targetTop = tbTop + (tbHeight - pillH) / 2.0;

        if (Math.Abs(Left - targetLeft) > 0.5) Left = targetLeft;
        if (Math.Abs(Top - targetTop) > 0.5) Top = targetTop;

        if (Visibility != Visibility.Visible)
            Visibility = Visibility.Visible;

        // Re-assert TOPMOST without activating so clicking the Windows taskbar never buries the trigger pill
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            Win32Interop.SetWindowPos(
                hwnd,
                Win32Interop.HWND_TOPMOST,
                0, 0, 0, 0,
                Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
        }
    }

    private void OnPillMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isMouseOverPill = true;
        ApplyVisualStyle();
        if (_cfg.ExpandOnHover)
            TriggerHovered?.Invoke();
    }

    private void OnPillMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isMouseOverPill = false;
        ApplyVisualStyle();
    }

    private void OnPillLeftClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        TriggerClicked?.Invoke();
    }

    private void OnPillRightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        TriggerRightClicked?.Invoke();
    }

    protected override void OnClosed(EventArgs e)
    {
        _syncTimer.Stop();
        base.OnClosed(e);
    }
}

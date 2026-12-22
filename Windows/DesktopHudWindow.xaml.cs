using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Windows;

public partial class DesktopHudWindow : Window
{
    private readonly DispatcherTimer _clockTimer;
    private bool _locked;
    private bool _showStorage = true;

    public event Action<double, double>? PositionDragged;

    public DesktopHudWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyWindowStyles();

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => UpdateClock();
        _clockTimer.Start();
        UpdateClock();
    }

    private void ApplyWindowStyles()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int ex = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
        ex |= Win32Interop.WS_EX_TOOLWINDOW | Win32Interop.WS_EX_NOACTIVATE;
        if (_locked)
            ex |= Win32Interop.WS_EX_TRANSPARENT;
        else
            ex &= ~Win32Interop.WS_EX_TRANSPARENT;

        Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, ex);
        Win32Interop.AttachDesktopBottomPin(this);
    }

    public void ApplyLayout(string position, double opacity, double customX, double customY, bool locked, bool showStorage)
    {
        _locked = locked;
        _showStorage = showStorage;
        Opacity = Math.Clamp(opacity, 0.15, 1.0);
        StorageSection.Visibility = showStorage ? Visibility.Visible : Visibility.Collapsed;
        DragHintText.Text = locked ? "VISUALUMESTATION • 🔒" : "VISUALUMESTATION • ✥";
        Cursor = locked ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeAll;

        if (position == "custom" && customX >= 0 && customY >= 0)
        {
            Left = customX;
            Top = customY;
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            double margin = 16;
            double h = ActualHeight > 20 ? ActualHeight : 340;
            switch (position)
            {
                case "top-left":
                    Left = wa.Left + margin;
                    Top = wa.Top + 38;
                    break;
                case "bottom-left":
                    Left = wa.Left + margin;
                    Top = wa.Bottom - h - margin;
                    break;
                case "bottom-right":
                    Left = wa.Right - Width - margin;
                    Top = wa.Bottom - h - margin;
                    break;
                default:
                    Left = wa.Right - Width - margin;
                    Top = wa.Top + 38;
                    break;
            }
        }

        ApplyWindowStyles();
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        ClockText.Text = now.ToString("HH:mm");
        DateText.Text = now.ToString("ddd, dd MMM");
    }

    public void UpdateHardware(HardwareSnapshot snap)
    {
        Dispatcher.BeginInvoke(() =>
        {
            CpuTempText.Text = snap.CpuTempC > 0 ? $"{snap.CpuTempC:0.0} °C" : "-- °C";
            CpuLoadText.Text = $"Uso: {snap.CpuLoadPercent:0}%";
            CpuPowerText.Text = snap.CpuPowerWatts > 0 ? $"⚡ {snap.CpuPowerWatts:0.0}W" : "-- W";

            GpuTempText.Text = snap.GpuTempC > 0 ? $"{snap.GpuTempC:0.0} °C" : "-- °C";
            GpuLoadText.Text = $"Uso: {snap.GpuLoadPercent:0}%";
            GpuPowerText.Text = snap.GpuPowerWatts > 0 ? $"⚡ {snap.GpuPowerWatts:0.0}W" : "-- W";

            RamText.Text = $"{snap.RamUsedGb:0.0} / {snap.RamTotalGb:0.0} GB ({snap.RamLoadPercent:0}%)";

            if (snap.Fans.Count == 0)
            {
                FansText.Text = snap.GpuFanPercent > 0
                    ? $"GPU Fan: {snap.GpuFanPercent:0}%"
                    : "Zero RPM / Modo Silencioso";
            }
            else
            {
                var lines = snap.Fans.Take(4).Select(f =>
                    f.Rpm > 0
                        ? $"{f.Name}: {f.Rpm:0} RPM{(f.Percent > 0 ? $" ({f.Percent:0}%)" : "")}"
                        : $"{f.Name}: {f.Percent:0}%");
                FansText.Text = string.Join("\n", lines);
            }

            if (_showStorage)
            {
                DrivesPanel.Children.Clear();
                foreach (var d in snap.Drives.Take(4))
                {
                    var row = new StackPanel { Margin = new Thickness(0, 0, 0, 5) };
                    var top = new DockPanel();
                    var left = new TextBlock
                    {
                        Text = $"{d.Name} {d.Label}",
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = System.Windows.Media.Brushes.White
                    };
                    string tempStr = d.TempC.HasValue ? $" • {d.TempC.Value:0}°C" : "";
                    var right = new TextBlock
                    {
                        Text = $"{d.FreeGb:0}GB livres ({d.UsedPercent:0}%){tempStr}",
                        FontSize = 10,
                        Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(180, 195, 212)),
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Right
                    };
                    DockPanel.SetDock(right, Dock.Right);
                    top.Children.Add(right);
                    top.Children.Add(left);
                    row.Children.Add(top);

                    var barBg = new Border
                    {
                        Height = 4,
                        CornerRadius = new CornerRadius(2),
                        Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(35, 255, 255, 255)),
                        Margin = new Thickness(0, 3, 0, 0)
                    };
                    var barFill = new Border
                    {
                        Height = 4,
                        CornerRadius = new CornerRadius(2),
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                        Width = Math.Max(6, 250.0 * Math.Clamp(d.UsedPercent / 100.0, 0.0, 1.0)),
                        Background = d.UsedPercent >= 90
                            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 70, 104))
                            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(56, 189, 248))
                    };
                    barBg.Child = barFill;
                    row.Children.Add(barBg);

                    DrivesPanel.Children.Add(row);
                }
            }

            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) Win32Interop.SendToDesktopBottom(hwnd);
        });
    }

    private void Window_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_locked) return;
        try
        {
            DragMove();
            Win32Interop.SendToDesktopBottom(new WindowInteropHelper(this).Handle);
            PositionDragged?.Invoke(Left, Top);
        }
        catch { }
    }

    protected override void OnClosed(EventArgs e)
    {
        _clockTimer.Stop();
        base.OnClosed(e);
    }
}

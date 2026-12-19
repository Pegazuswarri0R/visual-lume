using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Windows;

public partial class TopBarWindow : Window
{
    private readonly DispatcherTimer _timer;
    public event Action? OpenStudioRequested;
    public event Action? OpenSpotlightRequested;
    public event Action? OpenControlCenterRequested;
    public event Action? OpenStartMenuRequested;

    public TopBarWindow()
    {
        InitializeComponent();
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;

        Loaded += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int ex = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
            ex |= Win32Interop.WS_EX_TOOLWINDOW | Win32Interop.WS_EX_NOACTIVATE;
            Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, ex);
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _timer.Tick += (_, _) => RefreshTopState();
        _timer.Start();
        RefreshTopState();
    }

    public void ApplyCrystalGlass(bool crystal)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            if (crystal)
                Win32Interop.SetAccentBlur(hwnd, Win32Interop.ACCENT_ENABLE_BLURBEHIND, 120, 10, 16, 24);
            else
                Win32Interop.SetAccentBlur(hwnd, Win32Interop.ACCENT_DISABLED, 0, 0, 0, 0);
        }
    }

    private void RefreshTopState()
    {
        ClockText.Text = DateTime.Now.ToString("ddd dd MMM  HH:mm");
        ActiveAppText.Text = Win32Interop.GetForegroundAppTitle();

        bool fullscreen = Win32Interop.IsForegroundFullscreen();
        Visibility = fullscreen ? Visibility.Hidden : Visibility.Visible;
    }

    public void UpdateHardware(HardwareSnapshot snap)
    {
        Dispatcher.BeginInvoke(() =>
        {
            CpuBadge.Text = snap.CpuTempC > 0 ? $"CPU {snap.CpuTempC:0}°C" : $"CPU {snap.CpuLoadPercent:0}%";
            GpuBadge.Text = snap.GpuTempC > 0 ? $"GPU {snap.GpuTempC:0}°C" : $"GPU {snap.GpuLoadPercent:0}%";
            var topFan = snap.Fans.FirstOrDefault(f => f.Rpm > 0);
            FanBadge.Text = topFan != null ? $"FAN {topFan.Rpm:0} RPM" : $"FAN {snap.GpuFanPercent:0}%";
        });
    }

    private void StudioBtn_Click(object sender, RoutedEventArgs e) => OpenStudioRequested?.Invoke();
    private void SpotlightBtn_Click(object sender, RoutedEventArgs e) => OpenSpotlightRequested?.Invoke();
    private void ControlCenterBtn_Click(object sender, RoutedEventArgs e) => OpenControlCenterRequested?.Invoke();
    private void StartMenuBtn_Click(object sender, RoutedEventArgs e) => OpenStartMenuRequested?.Invoke();

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}

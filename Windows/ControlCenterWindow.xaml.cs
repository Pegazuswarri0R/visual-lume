using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VisuaLumeStation.Services;

namespace VisuaLumeStation.Windows;

public partial class ControlCenterWindow : Window
{
    private readonly SystemControlService _control;
    private bool _suppressSliderEvents;
    private List<AudioOutputDeviceInfo> _audioDevices = new();

    public event Action? OpenStudioRequested;

    public ControlCenterWindow(SystemControlService control)
    {
        _control = control;
        _suppressSliderEvents = true;
        InitializeComponent();
        _suppressSliderEvents = false;
    }

    public async void ToggleOpen()
    {
        if (IsVisible)
        {
            Hide();
            return;
        }

        await RefreshStateAsync();

        var wa = SystemParameters.WorkArea;
        UpdateLayout();
        double h = ActualHeight > 50 ? ActualHeight : 540;
        Left = wa.Right - Width - 10;
        Top = Math.Max(wa.Top + 10, wa.Bottom - h - 10);

        Show();
        Activate();
    }

    private async Task RefreshStateAsync()
    {
        ClockSmall.Text = DateTime.Now.ToString("ddd, HH:mm");
        var snap = await _control.GetSnapshotAsync();

        _suppressSliderEvents = true;
        try
        {
            SetTileActive(BtnWifi, snap.WifiOn, snap.WifiSupported ? "📶 Wi-Fi" : "📶 Wi-Fi");
            SetTileActive(BtnBt, snap.BluetoothOn, "ᛒ Bluetooth");
            SetTileActive(BtnDark, snap.IsDarkMode, snap.IsDarkMode ? "🌙 Escuro" : "☀ Claro");
            SetTileActive(BtnDnd, snap.DndOn, "🔕 Foco");
            SetTileActive(BtnPerf, snap.HighPerformanceOn, "⚡ Máximo");

            VolumeSlider.Value = snap.VolumePercent;
            VolumeLbl.Text = snap.IsMuted ? "Mudo" : $"{snap.VolumePercent}%";
            BtnMute.Content = snap.IsMuted || snap.VolumePercent == 0 ? "🔇" : "🔊";

            _audioDevices = snap.AudioDevices;
            AudioOutputCombo.ItemsSource = _audioDevices.Select(d => d.Name).ToList();
            int defIdx = _audioDevices.FindIndex(d => d.IsDefault);
            if (defIdx >= 0) AudioOutputCombo.SelectedIndex = defIdx;

            if (snap.BrightnessPercent >= 0)
            {
                BrightnessCard.Visibility = Visibility.Visible;
                BrightnessSlider.Value = snap.BrightnessPercent;
                BrightnessLbl.Text = $"{snap.BrightnessPercent}%";
            }
            else
            {
                BrightnessCard.Visibility = Visibility.Collapsed;
            }

            MediaTitle.Text = snap.Media.Title;
            MediaArtist.Text = string.IsNullOrWhiteSpace(snap.Media.Artist)
                ? (snap.Media.HasMedia ? snap.Media.SourceApp : "Spotify, YouTube, Reprodutor...")
                : snap.Media.Artist;
            BtnMediaPlayPause.Content = snap.Media.IsPlaying ? "⏸" : "▶";
            AlbumArtImg.Source = snap.Media.AlbumArt;
            MediaFallbackIcon.Visibility = snap.Media.AlbumArt == null ? Visibility.Visible : Visibility.Collapsed;

            BatteryText.Text = snap.BatteryLabel;
        }
        finally
        {
            _suppressSliderEvents = false;
        }
    }

    private static void SetTileActive(System.Windows.Controls.Button btn, bool active, string label)
    {
        btn.Content = label;
        btn.Background = active
            ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(65, 140, 255, 26))
            : new SolidColorBrush(System.Windows.Media.Color.FromArgb(26, 255, 255, 255));
        btn.BorderBrush = active
            ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(165, 140, 255, 26))
            : new SolidColorBrush(System.Windows.Media.Color.FromArgb(42, 255, 255, 255));
    }

    private async void BtnWifi_Click(object sender, RoutedEventArgs e)
    {
        await _control.ToggleRadioAsync(wifi: true);
        await RefreshStateAsync();
    }

    private async void BtnBt_Click(object sender, RoutedEventArgs e)
    {
        await _control.ToggleRadioAsync(wifi: false);
        await RefreshStateAsync();
    }

    private async void BtnDark_Click(object sender, RoutedEventArgs e)
    {
        _control.ToggleDarkMode();
        await RefreshStateAsync();
    }

    private void BtnAirplane_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _control.OpenUri("ms-settings:network-airplanemode");
    }

    private async void BtnDnd_Click(object sender, RoutedEventArgs e)
    {
        _control.ToggleDnd();
        await RefreshStateAsync();
    }

    private void BtnEmoji_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        Task.Delay(120).ContinueWith(_ => _control.OpenEmojiPicker());
    }

    private async void BtnPerf_Click(object sender, RoutedEventArgs e)
    {
        _control.ToggleHighPerformance();
        await RefreshStateAsync();
    }

    private void BtnClip_Click(object sender, RoutedEventArgs e) { Hide(); _control.OpenScreenClip(); }
    private void BtnProject_Click(object sender, RoutedEventArgs e) { Hide(); _control.OpenProject(); }
    private void BtnSuspend_Click(object sender, RoutedEventArgs e) { Hide(); _control.SuspendPc(); }
    private void BtnLock_Click(object sender, RoutedEventArgs e) { Hide(); _control.LockWorkstation(); }

    private void BtnMute_Click(object sender, RoutedEventArgs e)
    {
        _control.ToggleMute();
        _ = RefreshStateAsync();
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSliderEvents || !IsLoaded || _control == null || VolumeLbl == null) return;
        int v = (int)Math.Round(e.NewValue);
        VolumeLbl.Text = $"{v}%";
        _control.SetVolume(v);
    }

    private void AudioOutputCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSliderEvents || !IsLoaded || _control == null) return;
        int idx = AudioOutputCombo.SelectedIndex;
        if (idx >= 0 && idx < _audioDevices.Count)
        {
            _control.SetDefaultAudioDevice(_audioDevices[idx].Id);
        }
    }

    private void BrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSliderEvents || !IsLoaded || _control == null || BrightnessLbl == null) return;
        int v = (int)Math.Round(e.NewValue);
        BrightnessLbl.Text = $"{v}%";
        _control.SetBrightness(v);
    }

    private async void MediaPrev_Click(object sender, RoutedEventArgs e)
    {
        await _control.SendMediaCommandAsync("prev");
        await Task.Delay(250);
        await RefreshStateAsync();
    }

    private async void MediaToggle_Click(object sender, RoutedEventArgs e)
    {
        await _control.SendMediaCommandAsync("toggle");
        await Task.Delay(250);
        await RefreshStateAsync();
    }

    private async void MediaNext_Click(object sender, RoutedEventArgs e)
    {
        await _control.SendMediaCommandAsync("next");
        await Task.Delay(250);
        await RefreshStateAsync();
    }

    private void FooterNotif_Click(object sender, RoutedEventArgs e) { Hide(); _control.OpenWindowsNotifications(); }
    private void FooterPanel_Click(object sender, RoutedEventArgs e) { Hide(); OpenStudioRequested?.Invoke(); }
    private void FooterSettings_Click(object sender, RoutedEventArgs e) { Hide(); _control.OpenUri("ms-settings:"); }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Hide();
    }

    private void Window_Deactivated(object sender, EventArgs e) => Hide();
}

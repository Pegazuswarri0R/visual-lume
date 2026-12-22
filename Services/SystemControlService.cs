using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace VisuaLumeStation.Services;

public sealed class AudioOutputDeviceInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
}

public sealed class NowPlayingInfo
{
    public bool HasMedia { get; set; }
    public string Title { get; set; } = "Nenhuma mídia tocando";
    public string Artist { get; set; } = "";
    public string SourceApp { get; set; } = "";
    public bool IsPlaying { get; set; }
    public BitmapImage? AlbumArt { get; set; }
}

public sealed class SystemControlSnapshot
{
    public int VolumePercent { get; set; }
    public bool IsMuted { get; set; }
    public List<AudioOutputDeviceInfo> AudioDevices { get; set; } = new();
    public int BrightnessPercent { get; set; } = -1; // -1 if unsupported
    public bool IsDarkMode { get; set; }
    public bool WifiSupported { get; set; }
    public bool WifiOn { get; set; }
    public bool BluetoothSupported { get; set; }
    public bool BluetoothOn { get; set; }
    public bool HighPerformanceOn { get; set; }
    public bool DndOn { get; set; }
    public string BatteryLabel { get; set; } = "Energia AC";
    public NowPlayingInfo Media { get; set; } = new();
}

/// <summary>
/// Pure native C# Windows Control Center backend: Core Audio volume &amp; output switcher (NAudio + IPolicyConfig),
/// WMI + DDC/CI monitor brightness, WinRT Wi-Fi/Bluetooth radios, WinRT SMTC Now Playing with album art,
/// Dark Mode toggle, Power Plans, and native desktop key/power actions. Zero PowerShell Bypass!
/// </summary>
public sealed class SystemControlService
{
    private const string HighPerfGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private const string BalancedGuid = "381b4222-f694-41f0-9685-ff5bb260df2e";

    public async Task<SystemControlSnapshot> GetSnapshotAsync()
    {
        var snap = new SystemControlSnapshot
        {
            IsDarkMode = IsDarkModeEnabled(),
            DndOn = IsDndEnabled(),
            BatteryLabel = GetBatteryStatusText(),
            HighPerformanceOn = IsHighPerformanceActive(),
            BrightnessPercent = GetBrightness()
        };

        PopulateAudio(snap);
        await PopulateRadiosAsync(snap);
        snap.Media = await GetNowPlayingAsync();
        return snap;
    }

    // --- AUDIO (Core Audio via NAudio + IPolicyConfig) ---
    private static void PopulateAudio(SystemControlSnapshot snap)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            MMDevice? def = null;
            try { def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); } catch { }

            if (def != null)
            {
                snap.VolumePercent = (int)Math.Round(def.AudioEndpointVolume.MasterVolumeLevelScalar * 100f);
                snap.IsMuted = def.AudioEndpointVolume.Mute;
            }

            foreach (var dev in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                snap.AudioDevices.Add(new AudioOutputDeviceInfo
                {
                    Id = dev.ID,
                    Name = dev.FriendlyName,
                    IsDefault = def != null && dev.ID == def.ID
                });
                dev.Dispose();
            }
            def?.Dispose();
        }
        catch { }
    }

    public void SetVolume(int percent)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            def.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(percent / 100f, 0f, 1f);
            if (percent > 0 && def.AudioEndpointVolume.Mute)
                def.AudioEndpointVolume.Mute = false;
        }
        catch { }
    }

    public void ToggleMute()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            def.AudioEndpointVolume.Mute = !def.AudioEndpointVolume.Mute;
        }
        catch { }
    }

    public void SetDefaultAudioDevice(string deviceId)
    {
        try
        {
            var policyConfig = (IPolicyConfig)new PolicyConfigClient();
            policyConfig.SetDefaultEndpoint(deviceId, ERole.eConsole);
            policyConfig.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            policyConfig.SetDefaultEndpoint(deviceId, ERole.eCommunications);
        }
        catch { }
    }

    // --- BRIGHTNESS (WMI Laptop + DDC/CI External Desktop Monitor) ---
    public int GetBrightness()
    {
        // 1. WMI (Laptop internal screen)
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (ManagementObject obj in searcher.Get())
                return Convert.ToInt32(obj["CurrentBrightness"]);
        }
        catch { }

        // 2. DDC/CI (External desktop monitor via dxva2.dll)
        try
        {
            IntPtr hMon = MonitorFromPoint(new POINT { X = 100, Y = 100 }, 2);
            if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) && count > 0)
            {
                var mons = new PHYSICAL_MONITOR[count];
                if (GetPhysicalMonitorsFromHMONITOR(hMon, count, mons))
                {
                    try
                    {
                        if (GetMonitorBrightness(mons[0].hPhysicalMonitor, out uint min, out uint cur, out uint max) && max > min)
                            return (int)Math.Round((cur - min) * 100.0 / (max - min));
                    }
                    finally { DestroyPhysicalMonitors(count, mons); }
                }
            }
        }
        catch { }

        return -1;
    }

    public void SetBrightness(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        bool set = false;

        // 1. WMI (Laptop)
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            foreach (ManagementObject obj in searcher.Get())
            {
                obj.InvokeMethod("WmiSetBrightness", new object[] { 1u, (byte)percent });
                set = true;
            }
        }
        catch { }

        if (set) return;

        // 2. DDC/CI (External monitor)
        try
        {
            IntPtr hMon = MonitorFromPoint(new POINT { X = 100, Y = 100 }, 2);
            if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) && count > 0)
            {
                var mons = new PHYSICAL_MONITOR[count];
                if (GetPhysicalMonitorsFromHMONITOR(hMon, count, mons))
                {
                    try
                    {
                        if (GetMonitorBrightness(mons[0].hPhysicalMonitor, out uint min, out _, out uint max) && max > min)
                        {
                            uint val = (uint)Math.Round(min + (max - min) * (percent / 100.0));
                            SetMonitorBrightness(mons[0].hPhysicalMonitor, val);
                        }
                    }
                    finally { DestroyPhysicalMonitors(count, mons); }
                }
            }
        }
        catch { }
    }

    // --- RADIOS (WinRT Wi-Fi & Bluetooth) ---
    private static async Task PopulateRadiosAsync(SystemControlSnapshot snap)
    {
        try
        {
            var radios = await global::Windows.Devices.Radios.Radio.GetRadiosAsync();
            foreach (var r in radios)
            {
                if (r.Kind == global::Windows.Devices.Radios.RadioKind.WiFi)
                {
                    snap.WifiSupported = true;
                    snap.WifiOn = r.State == global::Windows.Devices.Radios.RadioState.On;
                }
                else if (r.Kind == global::Windows.Devices.Radios.RadioKind.Bluetooth)
                {
                    snap.BluetoothSupported = true;
                    snap.BluetoothOn = r.State == global::Windows.Devices.Radios.RadioState.On;
                }
            }
        }
        catch { }
    }

    public async Task<bool> ToggleRadioAsync(bool wifi)
    {
        try
        {
            var targetKind = wifi ? global::Windows.Devices.Radios.RadioKind.WiFi : global::Windows.Devices.Radios.RadioKind.Bluetooth;
            var radios = await global::Windows.Devices.Radios.Radio.GetRadiosAsync();
            var radio = radios.FirstOrDefault(r => r.Kind == targetKind);
            if (radio != null)
            {
                var next = radio.State == global::Windows.Devices.Radios.RadioState.On
                    ? global::Windows.Devices.Radios.RadioState.Off
                    : global::Windows.Devices.Radios.RadioState.On;
                await radio.SetStateAsync(next);
                return next == global::Windows.Devices.Radios.RadioState.On;
            }
        }
        catch { }
        OpenUri(wifi ? "ms-settings:network-wifi" : "ms-settings:bluetooth");
        return false;
    }

    // --- NOW PLAYING MEDIA (WinRT SMTC with Album Art!) ---
    public async Task<NowPlayingInfo> GetNowPlayingAsync()
    {
        var info = new NowPlayingInfo();
        try
        {
            var mgr = await global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = mgr?.GetCurrentSession();
            if (session == null) return info;

            var props = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            info.HasMedia = true;
            info.Title = string.IsNullOrWhiteSpace(props?.Title) ? "Mídia ativa" : props.Title;
            info.Artist = props?.Artist ?? "";
            info.SourceApp = session.SourceAppUserModelId ?? "";
            info.IsPlaying = playback?.PlaybackStatus == global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            if (props?.Thumbnail != null)
            {
                try
                {
                    using var ras = await props.Thumbnail.OpenReadAsync();
                    using var netStream = ras.AsStreamForRead();
                    using var ms = new MemoryStream();
                    await netStream.CopyToAsync(ms);
                    ms.Position = 0;
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    info.AlbumArt = bmp;
                }
                catch { }
            }
        }
        catch { }
        return info;
    }

    public async Task SendMediaCommandAsync(string cmd)
    {
        try
        {
            var mgr = await global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = mgr?.GetCurrentSession();
            if (session == null) return;
            switch (cmd)
            {
                case "prev": await session.TrySkipPreviousAsync(); break;
                case "next": await session.TrySkipNextAsync(); break;
                case "toggle": await session.TryTogglePlayPauseAsync(); break;
            }
        }
        catch { }
    }

    // --- DARK MODE / WINDOWS SYSTEM THEME, DND, POWER PLAN, SHORTCUTS & SYSTEM ACTIONS ---
    public static (bool SystemDark, bool AppsDark, string Mode) GetWindowsThemeInfo()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            bool appsDark = key?.GetValue("AppsUseLightTheme") is not int a || a == 0;
            bool sysDark = key?.GetValue("SystemUsesLightTheme") is not int s || s == 0;
            string mode = (sysDark, appsDark) switch
            {
                (true, true) => "dark",
                (false, false) => "light",
                (true, false) => "mixed_dark_shell",
                _ => "mixed_light_shell"
            };
            return (sysDark, appsDark, mode);
        }
        catch
        {
            return (true, true, "dark");
        }
    }

    public static bool IsDarkModeEnabled() => GetWindowsThemeInfo().AppsDark;

    public (bool SystemDark, bool AppsDark, string Mode) SetWindowsThemeMode(string mode)
    {
        (int sysVal, int appsVal) = mode switch
        {
            "light" => (1, 1),
            "mixed_dark_shell" => (0, 1),
            "mixed_light_shell" => (1, 0),
            _ => (0, 0) // dark
        };

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            key.SetValue("SystemUsesLightTheme", sysVal, RegistryValueKind.DWord);
            key.SetValue("AppsUseLightTheme", appsVal, RegistryValueKind.DWord);
            SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "ImmersiveColorSet", 2, 1000, out _);
        }
        catch { }

        return GetWindowsThemeInfo();
    }

    public bool ToggleDarkMode()
    {
        bool nextDark = !IsDarkModeEnabled();
        SetWindowsThemeMode(nextDark ? "dark" : "light");
        return nextDark;
    }

    public static bool IsDndEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings");
            var val = key?.GetValue("NOC_GLOBAL_SETTING_TOASTS_ENABLED");
            return val is int i && i == 0;
        }
        catch { return false; }
    }

    public bool ToggleDnd()
    {
        bool nextDnd = !IsDndEnabled();
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings");
            key.SetValue("NOC_GLOBAL_SETTING_TOASTS_ENABLED", nextDnd ? 0 : 1, RegistryValueKind.DWord);
        }
        catch { }
        return nextDnd;
    }

    public static bool IsHighPerformanceActive()
    {
        try
        {
            var psi = new ProcessStartInfo { FileName = "powercfg", Arguments = "/getactivescheme", RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            string txt = p?.StandardOutput.ReadToEnd() ?? "";
            p?.WaitForExit(800);
            return txt.Contains(HighPerfGuid, StringComparison.OrdinalIgnoreCase) ||
                   txt.Contains("Alto desempenho", StringComparison.OrdinalIgnoreCase) ||
                   txt.Contains("Desempenho máximo", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public bool ToggleHighPerformance()
    {
        bool nextHigh = !IsHighPerformanceActive();
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powercfg",
                Arguments = $"/setactive {(nextHigh ? HighPerfGuid : BalancedGuid)}",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(1000);
        }
        catch { }
        return nextHigh;
    }

    public static string GetBatteryStatusText()
    {
        try
        {
            var ps = System.Windows.Forms.SystemInformation.PowerStatus;
            if (ps.BatteryChargeStatus == System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)
                return "🔌 Energia AC (Desktop)";
            int pct = (int)Math.Round(ps.BatteryLifePercent * 100);
            string plug = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? "⚡ Carregando" : "🔋 Bateria";
            return $"{plug} • {pct}%";
        }
        catch { return "🔌 Energia AC"; }
    }

    public void SendWinCombo(byte vk)
    {
        keybd_event(0x5B, 0, 0, UIntPtr.Zero); // LWIN down
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, 2, UIntPtr.Zero);   // key up
        keybd_event(0x5B, 0, 2, UIntPtr.Zero); // LWIN up
    }

    public void OpenUri(string uri)
    {
        try { Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true }); } catch { }
    }

    public void LockWorkstation() => LockWorkStation();
    public void SuspendPc() => System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false);
    public void OpenScreenClip() => OpenUri("ms-screenclip:");
    public void OpenProject() => SendWinCombo(0x50); // Win + P
    public void OpenEmojiPicker() => SendWinCombo(0xBE); // Win + .
    public void OpenWindowsNotifications() => SendWinCombo(0x4E); // Win + N
    public void OpenTaskView() => SendWinCombo(0x09); // Win + Tab
    public void ShowDesktop() => SendWinCombo(0x44); // Win + D

    // --- Win32 & COM Interop ---
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct PHYSICAL_MONITOR { public IntPtr hPhysicalMonitor; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription; }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, PHYSICAL_MONITOR[] pPhysicalMonitorArray);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);

    private enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        int GetDeviceFormat(string pszDeviceName, bool bDefault, IntPtr ppFormat);
        int ResetDeviceFormat(string pszDeviceName);
        int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        int GetProcessingPeriod(string pszDeviceName, bool bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        int GetShareMode(string pszDeviceName, IntPtr pMode);
        int SetShareMode(string pszDeviceName, IntPtr mode);
        int GetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        int SetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ERole role);
        int SetEndpointVisibility(string pszDeviceName, bool bVisible);
    }
}

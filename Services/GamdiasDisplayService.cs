using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using VisuaLumeStation.Models;

namespace VisuaLumeStation.Services;

public sealed class GamdiasDisplayStatus
{
    public bool Enabled { get; set; }
    public string State { get; set; } = "scanning"; // disabled | yielded_zeus | no_device | waiting_sensor | connected
    public string DeviceName { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public double LastTempC { get; set; }
    public string ActiveSensorLabel { get; set; } = "CPU";
    public bool AlarmFlashing { get; set; }
    public bool ZeusCastRunning { get; set; }
    public bool KeepActiveInGameMode { get; set; } = true;
    public bool IsGameModeActive { get; set; }
    public string StatusMessage { get; set; } = "Procurando painel GAMDIAS via USB HID...";
}

/// <summary>
/// Pure Win32 USB HID bridge for GAMDIAS Digital Display Coolers &amp; Case Panels
/// (CHIONE Digital 1B80:B53C, BOREAS P2-62D 1B80:B53A, ATLAS Digital 1B80:B538, BOREAS M2-51D 1B80:B554).
///
/// Exact same native protocol used in LumeStation OS (LS OS):
/// - Zero external runtime / zero ZEUS CAST required (saves RAM).
/// - Automatically yields whenever `ZEUS CAST.exe` is running (zero conflict).
/// - Automatic reconnect after Windows sleep / USB reset.
/// - Can stay active during Game Mode using ultra-lightweight temperature polling.
/// </summary>
public sealed class GamdiasDisplayService : IDisposable
{
    private readonly record struct SupportedModel(string Token, string DisplayName, string UsbId);

    private static readonly SupportedModel[] SupportedModels =
    [
        new("vid_1b80&pid_b53c", "GAMDIAS CHIONE Digital Display", "1B80:B53C"),
        new("vid_1b80&pid_b53a", "GAMDIAS BOREAS P2-62D", "1B80:B53A"),
        new("vid_1b80&pid_b538", "GAMDIAS ATLAS Digital Display", "1B80:B538"),
        new("vid_1b80&pid_b554", "GAMDIAS BOREAS M2-51D", "1B80:B554")
    ];

    private const int ReportLength = 65; // [0] ReportID (0x00) + 64-byte HID payload
    private const byte Header1 = 0x3A;
    private const byte Header2 = 0xB5;
    private const byte CmdInit = 0xFF;
    private const byte CmdDisplay = 0x01;
    private const byte BlankDigit = 0x20;

    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SP_DEVICE_INTERFACE_DETAIL_DATA
    {
        public int cbSize;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 512)]
        public string DevicePath;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll")]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
        uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
        ref SP_DEVICE_INTERFACE_DETAIL_DATA detailData, int detailDataSize,
        out int requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition,
        uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    private readonly ConfigService _configService;
    private readonly object _lock = new();
    private SafeFileHandle? _handle;
    private FileStream? _stream;
    private SupportedModel? _connectedModel;
    private long _lastProbeTick;
    private long _lastZeusCheckTick;
    private bool _zeusCastRunning;
    private bool _initialized;
    private bool _isGameModeActive;
    private double _lastCpuTempC;
    private double _lastGpuTempC;
    private bool _disposed;

    private GamdiasDisplayStatus _latestStatus = new();
    public GamdiasDisplayStatus LatestStatus
    {
        get { lock (_lock) return CloneStatus(_latestStatus); }
    }

    public event Action<GamdiasDisplayStatus>? StatusChanged;

    public GamdiasDisplayService(ConfigService configService)
    {
        _configService = configService;
        RefreshStatusFromConfig();
    }

    public void SetGameModeState(bool active)
    {
        GamdiasDisplayStatus? toEmit = null;
        lock (_lock)
        {
            _isGameModeActive = active;
            var cfg = _configService.Config.GamdiasDisplay;
            if (active && !cfg.KeepActiveInGameMode)
            {
                DisconnectInternal();
                toEmit = UpdateStatusLocked("disabled", "Pausado durante o Modo Jogo (configuração do usuário).", 0, "CPU", false);
            }
            else
            {
                _latestStatus.IsGameModeActive = active;
                _latestStatus.KeepActiveInGameMode = cfg.KeepActiveInGameMode;
                toEmit = CloneStatus(_latestStatus);
            }
        }
        if (toEmit != null) StatusChanged?.Invoke(toEmit);
    }

    public void ApplyConfigAndProbeNow()
    {
        GamdiasDisplayStatus? toEmit;
        lock (_lock)
        {
            _lastProbeTick = 0;
            _lastZeusCheckTick = 0;
            toEmit = ProcessTemperaturesLocked(_lastCpuTempC, _lastGpuTempC, forceEmit: true);
        }
        if (toEmit != null) StatusChanged?.Invoke(toEmit);
    }

    public void OnHardwareSnapshot(HardwareSnapshot snap)
    {
        OnMinimalTemperatures(snap.CpuTempC, snap.GpuTempC);
    }

    /// <summary>
    /// Ultra-lightweight entry point called every ~1s both in normal mode and during Game Mode
    /// (when KeepActiveInGameMode is enabled).
    /// </summary>
    public void OnMinimalTemperatures(double cpuTempC, double gpuTempC)
    {
        if (_disposed) return;

        GamdiasDisplayStatus? toEmit;
        lock (_lock)
        {
            if (cpuTempC > 1.0 && cpuTempC < 125.0) _lastCpuTempC = cpuTempC;
            if (gpuTempC > 1.0 && gpuTempC < 125.0) _lastGpuTempC = gpuTempC;
            toEmit = ProcessTemperaturesLocked(_lastCpuTempC, _lastGpuTempC, forceEmit: false);
        }

        if (toEmit != null) StatusChanged?.Invoke(toEmit);
    }

    private void RefreshStatusFromConfig()
    {
        lock (_lock)
        {
            var cfg = _configService.Config.GamdiasDisplay;
            if (!cfg.Enabled)
            {
                UpdateStatusLocked("disabled", "Leitor do painel GAMDIAS desativado.", 0, "CPU", false);
            }
            else
            {
                UpdateStatusLocked("scanning", "Procurando painel GAMDIAS via USB HID...", 0, "CPU", false);
            }
        }
    }

    private GamdiasDisplayStatus? ProcessTemperaturesLocked(double cpuTempC, double gpuTempC, bool forceEmit)
    {
        var cfg = _configService.Config.GamdiasDisplay;
        if (!cfg.Enabled)
        {
            bool changed = _stream != null || _latestStatus.State != "disabled";
            DisconnectInternal();
            if (changed || forceEmit)
                return UpdateStatusLocked("disabled", "Leitor do painel GAMDIAS desativado.", 0, "CPU", false);
            return null;
        }

        if (_isGameModeActive && !cfg.KeepActiveInGameMode)
        {
            bool changed = _stream != null || _latestStatus.State != "disabled";
            DisconnectInternal();
            if (changed || forceEmit)
                return UpdateStatusLocked("disabled", "Pausado durante o Modo Jogo.", 0, "CPU", false);
            return null;
        }

        long now = Environment.TickCount64;
        if (now - _lastZeusCheckTick >= 3000)
        {
            _lastZeusCheckTick = now;
            _zeusCastRunning = IsZeusCastRunning();
        }

        if (_zeusCastRunning)
        {
            bool changed = _stream != null || _latestStatus.State != "yielded_zeus";
            DisconnectInternal();
            if (changed || forceEmit)
                return UpdateStatusLocked("yielded_zeus", "ZEUS CAST em execução — Visual Lume cedeu o controle automaticamente (zero conflito).", 0, "CPU", false);
            return null;
        }

        if (_stream == null)
        {
            if (now - _lastProbeTick < 4000 && !forceEmit)
                return null;
            _lastProbeTick = now;
            if (!TryConnectLocked())
            {
                bool changed = _latestStatus.State != "no_device";
                if (changed || forceEmit)
                    return UpdateStatusLocked("no_device", "Nenhum painel GAMDIAS compatível encontrado via USB (CHIONE / BOREAS / ATLAS).", 0, "CPU", false);
                return null;
            }
        }

        var (selectedTemp, sensorLabel) = ResolveSelectedTemp(cfg.SensorSource, cpuTempC, gpuTempC);
        if (selectedTemp < 1.0 || selectedTemp > 125.0)
        {
            bool changed = _latestStatus.State != "waiting_sensor" || _latestStatus.ActiveSensorLabel != sensorLabel;
            if (changed || forceEmit)
            {
                string hint = sensorLabel == "CPU"
                    ? "Painel conectado! Aguardando leitura de CPU (abra como Admin ou ative PawnIO/Afterburner se continuar zerado)."
                    : "Painel conectado! Aguardando leitura do sensor de temperatura...";
                return UpdateStatusLocked("waiting_sensor", hint, 0, sensorLabel, false);
            }
            return null;
        }

        try
        {
            if (!_initialized)
            {
                var initPkt = BuildInitPacket();
                _stream!.Write(initPkt, 0, initPkt.Length);
                _stream.Flush();
                _initialized = true;
                Thread.Sleep(80);
            }

            bool flashing = selectedTemp >= cfg.AlarmTempC;
            var pkt = BuildTemperaturePacket(selectedTemp, flashing);
            _stream!.Write(pkt, 0, pkt.Length);
            _stream.Flush();

            double rounded = Math.Round(selectedTemp, 1);
            bool meaningfulChange =
                forceEmit ||
                _latestStatus.State != "connected" ||
                Math.Abs(_latestStatus.LastTempC - rounded) >= 0.1 ||
                _latestStatus.ActiveSensorLabel != sensorLabel ||
                _latestStatus.AlarmFlashing != flashing ||
                _latestStatus.IsGameModeActive != _isGameModeActive;

            string msg = _isGameModeActive
                ? $"Modo Jogo ativo — enviando {rounded:0.0} °C ({sensorLabel}) direto para o visor sem ZEUS CAST."
                : $"Ativo sem ZEUS CAST — exibindo {rounded:0.0} °C ({sensorLabel}) no painel.";

            var st = UpdateStatusLocked("connected", msg, rounded, sensorLabel, flashing);
            return meaningfulChange ? st : null;
        }
        catch
        {
            DisconnectInternal();
            return UpdateStatusLocked("no_device", "Conexão USB perdida com o painel GAMDIAS — reconectando automaticamente...", 0, sensorLabel, false);
        }
    }

    private static (double TempC, string Label) ResolveSelectedTemp(string source, double cpuTempC, double gpuTempC)
    {
        return source switch
        {
            "gpu" => (gpuTempC, "GPU"),
            "max" => gpuTempC > cpuTempC ? (gpuTempC, "GPU") : (cpuTempC, "CPU"),
            _ => (cpuTempC, "CPU")
        };
    }

    private bool TryConnectLocked()
    {
        DisconnectInternal();
        var found = FindSupportedDevice();
        if (found == null) return false;

        try
        {
            var h = CreateFile(
                found.Value.Path,
                GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                OPEN_EXISTING,
                0,
                IntPtr.Zero);

            if (h.IsInvalid)
            {
                h.Dispose();
                return false;
            }

            _handle = h;
            _stream = new FileStream(_handle, FileAccess.ReadWrite, ReportLength, isAsync: false);
            _connectedModel = found.Value.Model;
            _initialized = false;
            return true;
        }
        catch
        {
            DisconnectInternal();
            return false;
        }
    }

    private static (string Path, SupportedModel Model)? FindSupportedDevice()
    {
        IntPtr info = IntPtr.Zero;
        try
        {
            HidD_GetHidGuid(out Guid hidGuid);
            info = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (info == IntPtr.Zero || info == new IntPtr(-1)) return null;

            var iface = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (uint idx = 0; SetupDiEnumDeviceInterfaces(info, IntPtr.Zero, ref hidGuid, idx, ref iface); idx++)
            {
                var det = new SP_DEVICE_INTERFACE_DETAIL_DATA { cbSize = IntPtr.Size == 8 ? 8 : 6 };
                if (!SetupDiGetDeviceInterfaceDetail(info, ref iface, ref det, Marshal.SizeOf(det), out _, IntPtr.Zero))
                    continue;

                var p = det.DevicePath;
                if (string.IsNullOrWhiteSpace(p)) continue;

                SupportedModel? matchedModel = null;
                foreach (var model in SupportedModels)
                {
                    if (p.Contains(model.Token, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedModel = model;
                        break;
                    }
                }
                if (matchedModel == null) continue;

                // Confirm it exposes the 65-byte Output Report endpoint before opening for write
                using var probe = CreateFile(p, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                if (probe.IsInvalid) continue;
                if (HidD_GetPreparsedData(probe, out IntPtr pp))
                {
                    try
                    {
                        HidP_GetCaps(pp, out var caps);
                        if (caps.OutputReportByteLength == ReportLength)
                            return (p, matchedModel.Value);
                    }
                    finally
                    {
                        HidD_FreePreparsedData(pp);
                    }
                }
            }
        }
        catch { }
        finally
        {
            if (info != IntPtr.Zero && info != new IntPtr(-1))
                SetupDiDestroyDeviceInfoList(info);
        }
        return null;
    }

    private static byte[] BuildInitPacket()
    {
        var pkt = new byte[ReportLength];
        pkt[0] = 0x00;       // Windows HID Report ID
        pkt[1] = Header1;    // 0x3A
        pkt[2] = Header2;    // 0xB5
        pkt[3] = CmdInit;    // 0xFF (RPT_DEVICE_ID_GET)
        pkt[4] = BlankDigit; // 0x20
        pkt[5] = BlankDigit;
        pkt[6] = BlankDigit;
        pkt[7] = BlankDigit;
        pkt[8] = 0x00;       // decimal off
        pkt[9] = 0x01;       // Celsius
        pkt[10] = 0x01;      // CPU icon
        pkt[11] = 0x00;      // Temp mode
        pkt[12] = 0x00;      // Flash off
        pkt[13] = ComputeChecksum(pkt);
        return pkt;
    }

    private static byte[] BuildTemperaturePacket(double tempC, bool flashing)
    {
        int scaled = Math.Clamp((int)Math.Round(tempC * 10.0), 0, 9999);
        byte d1 = (byte)(scaled / 1000);
        byte d2 = (byte)((scaled / 100) % 10);
        byte d3 = (byte)((scaled / 10) % 10);
        byte d4 = (byte)(scaled % 10);

        // Suppress leading zeros (e.g., 58.9 -> [blank, 5, 8, 9])
        if (d1 == 0)
        {
            d1 = BlankDigit;
            if (d2 == 0) d2 = BlankDigit;
        }

        var pkt = new byte[ReportLength];
        pkt[0] = 0x00;       // Windows HID Report ID
        pkt[1] = Header1;    // 0x3A
        pkt[2] = Header2;    // 0xB5
        pkt[3] = CmdDisplay; // 0x01 (RPT_DEVICE_ID)
        pkt[4] = d1;
        pkt[5] = d2;
        pkt[6] = d3;
        pkt[7] = d4;
        pkt[8] = 0x01;       // Decimal point ON (between d3 and d4)
        pkt[9] = 0x01;       // Celsius (°C)
        pkt[10] = 0x01;      // CPU icon ON
        pkt[11] = 0x00;      // Temperature mode
        pkt[12] = (byte)(flashing ? 0x01 : 0x00);
        pkt[13] = ComputeChecksum(pkt);
        return pkt;
    }

    private static byte ComputeChecksum(byte[] pkt)
    {
        int sum = 0;
        for (int i = 0; i < 13; i++) sum += pkt[i];
        return (byte)(sum & 0xFF);
    }

    private static bool IsZeusCastRunning()
    {
        try
        {
            var procs = Process.GetProcessesByName("ZEUS CAST");
            bool any = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            return any;
        }
        catch { return false; }
    }

    private GamdiasDisplayStatus UpdateStatusLocked(
        string state,
        string message,
        double lastTempC,
        string sensorLabel,
        bool flashing)
    {
        var cfg = _configService.Config.GamdiasDisplay;
        _latestStatus = new GamdiasDisplayStatus
        {
            Enabled = cfg.Enabled,
            State = state,
            DeviceName = _connectedModel?.DisplayName ?? string.Empty,
            DeviceId = _connectedModel?.UsbId ?? string.Empty,
            LastTempC = lastTempC,
            ActiveSensorLabel = sensorLabel,
            AlarmFlashing = flashing,
            ZeusCastRunning = _zeusCastRunning,
            KeepActiveInGameMode = cfg.KeepActiveInGameMode,
            IsGameModeActive = _isGameModeActive,
            StatusMessage = message
        };
        return CloneStatus(_latestStatus);
    }

    private static GamdiasDisplayStatus CloneStatus(GamdiasDisplayStatus s) => new()
    {
        Enabled = s.Enabled,
        State = s.State,
        DeviceName = s.DeviceName,
        DeviceId = s.DeviceId,
        LastTempC = s.LastTempC,
        ActiveSensorLabel = s.ActiveSensorLabel,
        AlarmFlashing = s.AlarmFlashing,
        ZeusCastRunning = s.ZeusCastRunning,
        KeepActiveInGameMode = s.KeepActiveInGameMode,
        IsGameModeActive = s.IsGameModeActive,
        StatusMessage = s.StatusMessage
    };

    private void DisconnectInternal()
    {
        _initialized = false;
        _connectedModel = null;
        try { _stream?.Dispose(); } catch { }
        _stream = null;
        try { _handle?.Dispose(); } catch { }
        _handle = null;
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_lock) DisconnectInternal();
    }
}

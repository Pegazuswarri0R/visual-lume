using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using LibreHardwareMonitor.Hardware;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Services;

public sealed class HardwareMonitorService : IDisposable
{
    private Computer? _computer;
    private PerformanceCounter? _cpuCounter;
    private readonly System.Threading.Timer _pollTimer;
    private readonly object _snapLock = new();
    private readonly object _computerLock = new();
    private HardwareSnapshot _latest = new();
    private DateTime _lastNvidiaSmi = DateTime.MinValue;
    private NvidiaSmiData? _cachedNvidiaSmi;
    private volatile bool _hibernated;
    private bool _disposed;

    public void SetHibernated(bool hibernated) => _hibernated = hibernated;

    public event Action<HardwareSnapshot>? SnapshotUpdated;

    public HardwareSnapshot Latest
    {
        get { lock (_snapLock) return _latest; }
    }

    public bool IsAdministrator { get; }

    public HardwareMonitorService()
    {
        IsAdministrator = CheckIsAdministrator();

        // Initialize PerformanceCounter & LibreHardwareMonitor in background so the UI opens instantly
        // even when OpenRGB / PawnIO are simultaneously probing SMBus / Super I/O sensors.
        _ = Task.Run(() =>
        {
            if (_disposed) return;
            try
            {
                var counter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
                _ = counter.NextValue();
                _cpuCounter = counter;
            }
            catch { }

            if (_disposed) return;
            try
            {
                var comp = new Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = true,
                    IsMemoryEnabled = true,
                    IsMotherboardEnabled = true,
                    IsControllerEnabled = true,
                    IsStorageEnabled = true,
                    IsNetworkEnabled = false
                };
                comp.Open();
                lock (_computerLock)
                {
                    if (_disposed)
                    {
                        try { comp.Close(); } catch { }
                    }
                    else
                    {
                        _computer = comp;
                    }
                }
            }
            catch { }
        });

        _pollTimer = new System.Threading.Timer(_ => PollSafe(), null, 350, 1000);
    }

    private static bool CheckIsAdministrator()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    private void PollSafe()
    {
        if (_disposed || _hibernated) return;
        try
        {
            var snap = CollectSnapshot();
            lock (_snapLock) _latest = snap;
            SnapshotUpdated?.Invoke(snap);
        }
        catch { }
    }

    private HardwareSnapshot CollectSnapshot()
    {
        var snap = new HardwareSnapshot
        {
            Timestamp = DateTime.Now,
            IsAdministrator = IsAdministrator,
            UptimeFormatted = FormatUptime(TimeSpan.FromMilliseconds(Environment.TickCount64))
        };

        var backends = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fansByKey = new Dictionary<string, FanReading>(StringComparer.OrdinalIgnoreCase);
        var storageTemps = new List<(string Name, double Temp)>();

        // 1. LibreHardwareMonitorLib (Primary: CPU, GPU, Super I/O Fans, Motherboard, NVMe)
        Computer? comp;
        lock (_computerLock) comp = _computer;
        if (comp != null)
        {
            try
            {
                bool gotLhmData = false;
                foreach (var hw in comp.Hardware)
                {
                    hw.Update();
                    foreach (var sub in hw.SubHardware) sub.Update();

                    if (hw.HardwareType == HardwareType.Cpu)
                    {
                        snap.CpuName = hw.Name;
                        foreach (var s in hw.Sensors)
                        {
                            if (!s.Value.HasValue) continue;
                            float val = s.Value.Value;
                            if (s.SensorType == SensorType.Temperature)
                            {
                                if (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                                    s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                                    s.Name.Contains("Core (Tctl", StringComparison.OrdinalIgnoreCase) ||
                                    snap.CpuTempC <= 0)
                                {
                                    if (val > 0 && val < 125)
                                    {
                                        snap.CpuTempC = Math.Round(val, 1);
                                        gotLhmData = true;
                                    }
                                }
                            }
                            else if (s.SensorType == SensorType.Load && s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase))
                            {
                                snap.CpuLoadPercent = Math.Round(val, 1);
                                gotLhmData = true;
                            }
                            else if (s.SensorType == SensorType.Clock && val > snap.CpuClockMhz && val < 8000)
                            {
                                snap.CpuClockMhz = Math.Round(val, 0);
                            }
                            else if (s.SensorType == SensorType.Power && s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                            {
                                snap.CpuPowerWatts = Math.Round(val, 1);
                            }
                        }
                    }
                    else if (hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
                    {
                        snap.GpuName = hw.Name;
                        foreach (var s in hw.Sensors)
                        {
                            if (!s.Value.HasValue) continue;
                            float val = s.Value.Value;
                            if (s.SensorType == SensorType.Temperature)
                            {
                                if (s.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase))
                                    snap.GpuHotspotTempC = Math.Round(val, 1);
                                else if (s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) || snap.GpuTempC <= 0)
                                {
                                    snap.GpuTempC = Math.Round(val, 1);
                                    gotLhmData = true;
                                }
                            }
                            else if (s.SensorType == SensorType.Load && s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                            {
                                snap.GpuLoadPercent = Math.Round(val, 1);
                                gotLhmData = true;
                            }
                            else if (s.SensorType == SensorType.Clock && s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                            {
                                snap.GpuClockMhz = Math.Round(val, 0);
                            }
                            else if (s.SensorType == SensorType.Power)
                            {
                                snap.GpuPowerWatts = Math.Round(val, 1);
                            }
                            else if (s.SensorType == SensorType.SmallData)
                            {
                                if (s.Name.Contains("Memory Used", StringComparison.OrdinalIgnoreCase))
                                    snap.GpuVramUsedMb = Math.Round(val, 0);
                                else if (s.Name.Contains("Memory Total", StringComparison.OrdinalIgnoreCase))
                                    snap.GpuVramTotalMb = Math.Round(val, 0);
                            }
                            else if (s.SensorType == SensorType.Fan)
                            {
                                if (val > snap.GpuFanRpm) snap.GpuFanRpm = Math.Round(val, 0);
                                string fanLabel = s.Name.StartsWith("GPU", StringComparison.OrdinalIgnoreCase) ? s.Name : $"GPU {s.Name}";
                                AddOrUpdateFan(fansByKey, fanLabel, "GPU", val, null);
                                gotLhmData = true;
                            }
                            else if (s.SensorType == SensorType.Control && s.Name.Contains("Fan", StringComparison.OrdinalIgnoreCase))
                            {
                                if (val > snap.GpuFanPercent) snap.GpuFanPercent = Math.Round(val, 0);
                                string fanLabel = s.Name.StartsWith("GPU", StringComparison.OrdinalIgnoreCase) ? s.Name : $"GPU {s.Name}";
                                AddOrUpdateFan(fansByKey, fanLabel, "GPU", null, val);
                            }
                        }
                    }
                    else if (hw.HardwareType is HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.Cooler)
                    {
                        if (hw.HardwareType == HardwareType.Motherboard) snap.MotherboardName = hw.Name;
                        IEnumerable<ISensor> allSensors = hw.Sensors.Concat(hw.SubHardware.SelectMany(sh => sh.Sensors));
                        foreach (var s in allSensors)
                        {
                            if (!s.Value.HasValue) continue;
                            float val = s.Value.Value;
                            if (s.SensorType == SensorType.Fan && val > 0 && val < 12000)
                            {
                                AddOrUpdateFan(fansByKey, s.Name, "Placa-Mãe", val, null);
                                gotLhmData = true;
                            }
                            else if (s.SensorType == SensorType.Control && s.Name.Contains("Fan", StringComparison.OrdinalIgnoreCase))
                            {
                                AddOrUpdateFan(fansByKey, s.Name, "Placa-Mãe", null, val);
                            }
                            else if (s.SensorType == SensorType.Temperature && val > 10 && val < 110 && snap.MotherboardTempC <= 0)
                            {
                                snap.MotherboardTempC = Math.Round(val, 1);
                            }
                        }
                    }
                    else if (hw.HardwareType == HardwareType.Storage)
                    {
                        foreach (var s in hw.Sensors)
                        {
                            if (s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Value.Value > 5 && s.Value.Value < 110)
                            {
                                storageTemps.Add((hw.Name, Math.Round(s.Value.Value, 1)));
                                break;
                            }
                        }
                    }
                }
                if (gotLhmData) backends.Add("LibreHardwareMonitor");
            }
            catch { }
        }

        // 2. MSI Afterburner Shared Memory (works even WITHOUT Admin! Reads CPU Temp, GPU Temp, Fan RPM/%, Clocks, Power)
        if (TryReadMsiAfterburner(snap, fansByKey))
        {
            backends.Add("MSI Afterburner");
        }

        // 3. NVIDIA nvidia-smi fallback for RTX GPUs
        if (snap.GpuTempC <= 0 || snap.GpuVramTotalMb <= 0)
        {
            var nv = GetNvidiaSmiCached();
            if (nv != null)
            {
                backends.Add("NVIDIA NVML");
                if (string.IsNullOrWhiteSpace(snap.GpuName) || snap.GpuName == "GPU") snap.GpuName = nv.Name;
                if (snap.GpuTempC <= 0) snap.GpuTempC = nv.TempC;
                if (snap.GpuLoadPercent <= 0) snap.GpuLoadPercent = nv.LoadPercent;
                if (snap.GpuFanPercent <= 0) snap.GpuFanPercent = nv.FanPercent;
                if (snap.GpuVramUsedMb <= 0) snap.GpuVramUsedMb = nv.VramUsedMb;
                if (snap.GpuVramTotalMb <= 0) snap.GpuVramTotalMb = nv.VramTotalMb;
                if (snap.GpuPowerWatts <= 0) snap.GpuPowerWatts = nv.PowerWatts;
                AddOrUpdateFan(fansByKey, "GPU Fan", "GPU", null, nv.FanPercent);
            }
        }

        // 4. Native Windows Performance Counters & Memory & Drives
        if (snap.CpuLoadPercent <= 0 && _cpuCounter != null)
        {
            try { snap.CpuLoadPercent = Math.Round(Math.Clamp(_cpuCounter.NextValue(), 0, 100), 1); } catch { }
        }

        var mem = new Win32Interop.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Win32Interop.MEMORYSTATUSEX>() };
        if (Win32Interop.GlobalMemoryStatusEx(ref mem))
        {
            snap.RamTotalGb = Math.Round(mem.ullTotalPhys / (1024.0 * 1024 * 1024), 1);
            double availGb = mem.ullAvailPhys / (1024.0 * 1024 * 1024);
            snap.RamUsedGb = Math.Round(Math.Max(0, snap.RamTotalGb - availGb), 1);
            snap.RamLoadPercent = mem.dwMemoryLoad;
            backends.Add("Windows Native");
        }

        // Drives
        int driveIdx = 0;
        foreach (var d in DriveInfo.GetDrives())
        {
            if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
            double totalGb = Math.Round(d.TotalSize / (1024.0 * 1024 * 1024), 0);
            double freeGb = Math.Round(d.AvailableFreeSpace / (1024.0 * 1024 * 1024), 0);
            double usedPct = totalGb > 0 ? Math.Round(((totalGb - freeGb) / totalGb) * 100.0, 0) : 0;
            double? temp = driveIdx < storageTemps.Count ? storageTemps[driveIdx].Temp : null;
            snap.Drives.Add(new DriveReading
            {
                Name = d.Name.TrimEnd('\\'),
                Label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Disco Local" : d.VolumeLabel,
                TotalGb = totalGb,
                FreeGb = freeGb,
                UsedPercent = usedPct,
                TempC = temp
            });
            driveIdx++;
        }

        // Consolidate fans
        snap.Fans = fansByKey.Values
            .OrderBy(f => f.Source)
            .ThenBy(f => f.Name)
            .ToList();

        snap.ActiveBackends = backends.ToList();
        return snap;
    }

    private static void AddOrUpdateFan(
        Dictionary<string, FanReading> map,
        string name,
        string source,
        double? rpm,
        double? percent)
    {
        var key = $"{source}:{name}";
        if (!map.TryGetValue(key, out var existing))
        {
            existing = new FanReading { Name = name, Source = source };
            map[key] = existing;
        }
        if (rpm.HasValue && rpm.Value > 0) existing.Rpm = Math.Round(rpm.Value, 0);
        if (percent.HasValue && percent.Value >= 0) existing.Percent = Math.Round(percent.Value, 0);
    }

    /// <summary>
    /// Reads MSI Afterburner Shared Memory v2 (MAHMSharedMemory) if MSI Afterburner is running.
    /// Zero kernel drivers required, works even without Admin elevation.
    /// </summary>
    private static bool TryReadMsiAfterburner(HardwareSnapshot snap, Dictionary<string, FanReading> fans)
    {
        try
        {
            using var mmf = MemoryMappedFile.OpenExisting("MAHMSharedMemory", MemoryMappedFileRights.Read);
            using var accessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

            uint signature = accessor.ReadUInt32(0);
            if (signature != 0x4D41484D) return false; // "MAHM"

            uint headerSize = accessor.ReadUInt32(8);
            uint numEntries = accessor.ReadUInt32(12);
            uint entrySize = accessor.ReadUInt32(16);
            if (numEntries == 0 || numEntries > 512 || entrySize < 1300) return false;

            byte[] nameBuf = new byte[260];
            bool foundAny = false;

            for (uint i = 0; i < numEntries; i++)
            {
                long offset = headerSize + (long)i * entrySize;
                accessor.ReadArray(offset, nameBuf, 0, 260);
                string srcName = ReadNullTerminatedAscii(nameBuf);

                // In MAHM_SHARED_MEMORY_ENTRY v2:
                // 0..259: szSrcName (260)
                // 260..519: szSrcUnits (260)
                // 520..779: szLocalizedSrcName (260)
                // 780..1039: szLocalizedSrcUnits (260)
                // 1040..1299: szRecommendedFormat (260)
                // 1300..1303: float data
                float data = accessor.ReadSingle(offset + 1300);
                if (float.IsNaN(data) || float.IsInfinity(data) || data > 1e8f) continue;

                foundAny = true;

                if (srcName.Equals("CPU temperature", StringComparison.OrdinalIgnoreCase) && snap.CpuTempC <= 0 && data > 5 && data < 125)
                    snap.CpuTempC = Math.Round(data, 1);
                else if (srcName.Equals("CPU usage", StringComparison.OrdinalIgnoreCase) && snap.CpuLoadPercent <= 0)
                    snap.CpuLoadPercent = Math.Round(data, 1);
                else if (srcName.Equals("CPU clock", StringComparison.OrdinalIgnoreCase) && snap.CpuClockMhz <= 0)
                    snap.CpuClockMhz = Math.Round(data, 0);
                else if (srcName.Equals("CPU power", StringComparison.OrdinalIgnoreCase) && snap.CpuPowerWatts <= 0)
                    snap.CpuPowerWatts = Math.Round(data, 1);
                else if (srcName.Equals("GPU temperature", StringComparison.OrdinalIgnoreCase) && snap.GpuTempC <= 0 && data > 5 && data < 125)
                    snap.GpuTempC = Math.Round(data, 1);
                else if (srcName.Equals("GPU usage", StringComparison.OrdinalIgnoreCase) && snap.GpuLoadPercent <= 0)
                    snap.GpuLoadPercent = Math.Round(data, 1);
                else if (srcName.Equals("Core clock", StringComparison.OrdinalIgnoreCase) && snap.GpuClockMhz <= 0)
                    snap.GpuClockMhz = Math.Round(data, 0);
                else if (srcName.Equals("Power", StringComparison.OrdinalIgnoreCase) && snap.GpuPowerWatts <= 0)
                    snap.GpuPowerWatts = Math.Round(data, 1);
                else if (srcName.Equals("Memory usage", StringComparison.OrdinalIgnoreCase) && snap.GpuVramUsedMb <= 0)
                    snap.GpuVramUsedMb = Math.Round(data, 0);
                else if (srcName.StartsWith("Fan tachometer", StringComparison.OrdinalIgnoreCase))
                {
                    if (snap.GpuFanRpm <= 0) snap.GpuFanRpm = Math.Round(data, 0);
                    AddOrUpdateFan(fans, srcName, "GPU (Afterburner)", data, null);
                }
                else if (srcName.StartsWith("Fan speed", StringComparison.OrdinalIgnoreCase))
                {
                    if (snap.GpuFanPercent <= 0) snap.GpuFanPercent = Math.Round(data, 0);
                    AddOrUpdateFan(fans, srcName, "GPU (Afterburner)", null, data);
                }
            }

            return foundAny;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadNullTerminatedAscii(byte[] buffer)
    {
        int len = Array.IndexOf(buffer, (byte)0);
        if (len < 0) len = buffer.Length;
        return Encoding.ASCII.GetString(buffer, 0, len).Trim();
    }

    private sealed record NvidiaSmiData(
        string Name, double TempC, double FanPercent, double LoadPercent,
        double VramUsedMb, double VramTotalMb, double PowerWatts);

    private NvidiaSmiData? GetNvidiaSmiCached()
    {
        if ((DateTime.UtcNow - _lastNvidiaSmi).TotalSeconds < 2.0)
            return _cachedNvidiaSmi;

        _lastNvidiaSmi = DateTime.UtcNow;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "nvidia-smi",
                Arguments = "--query-gpu=name,temperature.gpu,fan.speed,utilization.gpu,memory.used,memory.total,power.draw --format=csv,noheader,nounits",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return _cachedNvidiaSmi;
            string line = proc.StandardOutput.ReadLine() ?? string.Empty;
            proc.WaitForExit(1500);
            var parts = line.Split(',').Select(p => p.Trim()).ToArray();
            if (parts.Length >= 7)
            {
                _cachedNvidiaSmi = new NvidiaSmiData(
                    parts[0],
                    ParseDouble(parts[1]),
                    ParseDouble(parts[2]),
                    ParseDouble(parts[3]),
                    ParseDouble(parts[4]),
                    ParseDouble(parts[5]),
                    ParseDouble(parts[6]));
            }
        }
        catch { }

        return _cachedNvidiaSmi;
    }

    private static double ParseDouble(string s)
        => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Round(v, 1) : 0;

    private static string FormatUptime(TimeSpan ts)
    {
        if (ts.Days > 0) return $"{ts.Days}d {ts.Hours}h {ts.Minutes}m";
        return $"{ts.Hours}h {ts.Minutes}m";
    }

    public void Dispose()
    {
        _disposed = true;
        _pollTimer.Dispose();
        _cpuCounter?.Dispose();
        lock (_computerLock)
        {
            try { _computer?.Close(); } catch { }
            _computer = null;
        }
    }
}

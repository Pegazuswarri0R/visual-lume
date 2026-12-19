namespace VisuaLumeStation.Models;

public sealed class FanReading
{
    public string Name { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public double Rpm { get; set; }
    public double Percent { get; set; }
}

public sealed class DriveReading
{
    public string Name { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public double TotalGb { get; set; }
    public double FreeGb { get; set; }
    public double UsedPercent { get; set; }
    public double? TempC { get; set; }
}

public sealed class HardwareSnapshot
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public bool IsAdministrator { get; set; }
    public List<string> ActiveBackends { get; set; } = new();

    // CPU
    public string CpuName { get; set; } = "CPU";
    public double CpuTempC { get; set; }
    public double CpuLoadPercent { get; set; }
    public double CpuClockMhz { get; set; }
    public double CpuPowerWatts { get; set; }

    // GPU
    public string GpuName { get; set; } = "GPU";
    public double GpuTempC { get; set; }
    public double GpuHotspotTempC { get; set; }
    public double GpuLoadPercent { get; set; }
    public double GpuClockMhz { get; set; }
    public double GpuPowerWatts { get; set; }
    public double GpuVramUsedMb { get; set; }
    public double GpuVramTotalMb { get; set; }
    public double GpuFanPercent { get; set; }
    public double GpuFanRpm { get; set; }

    // Motherboard & RAM
    public string MotherboardName { get; set; } = "Placa-Mãe";
    public double MotherboardTempC { get; set; }
    public double RamUsedGb { get; set; }
    public double RamTotalGb { get; set; }
    public double RamLoadPercent { get; set; }

    // Fans & Drives
    public List<FanReading> Fans { get; set; } = new();
    public List<DriveReading> Drives { get; set; } = new();

    // Uptime
    public string UptimeFormatted { get; set; } = "0h 0m";
}

namespace VisuaLumeStation.Models;

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    public static RgbColor FromHex(string? hex, RgbColor fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        hex = hex.Trim().TrimStart('#');
        if (hex.Length == 6 &&
            byte.TryParse(hex[..2], System.Globalization.NumberStyles.HexNumber, null, out var r) &&
            byte.TryParse(hex[2..4], System.Globalization.NumberStyles.HexNumber, null, out var g) &&
            byte.TryParse(hex[4..6], System.Globalization.NumberStyles.HexNumber, null, out var b))
        {
            return new RgbColor(r, g, b);
        }
        return fallback;
    }

    public static RgbColor FromHsv(double h, double s, double v)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        s = Math.Clamp(s, 0.0, 1.0);
        v = Math.Clamp(v, 0.0, 1.0);
        double c = v * s;
        double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        double m = v - c;
        double r = 0, g = 0, b = 0;
        if (h < 60) { r = c; g = x; }
        else if (h < 120) { r = x; g = c; }
        else if (h < 180) { g = c; b = x; }
        else if (h < 240) { g = x; b = c; }
        else if (h < 300) { r = x; b = c; }
        else { r = c; b = x; }
        return new RgbColor(
            (byte)Math.Clamp((r + m) * 255.0, 0, 255),
            (byte)Math.Clamp((g + m) * 255.0, 0, 255),
            (byte)Math.Clamp((b + m) * 255.0, 0, 255));
    }

    public static RgbColor Lerp(RgbColor a, RgbColor b, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return new RgbColor(
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));
    }

    public RgbColor Scale(double factor)
    {
        factor = Math.Clamp(factor, 0.0, 1.0);
        return new RgbColor((byte)(R * factor), (byte)(G * factor), (byte)(B * factor));
    }
}

public sealed class RgbZoneConfig
{
    public bool Enabled { get; set; } = true;
    public bool SyncWithGlobal { get; set; } = true;
    public string EffectId { get; set; } = "cyberpunk_wave";
    public string PrimaryColor { get; set; } = "#00F0FF";
    public string SecondaryColor { get; set; } = "#FF1CF7";
    public double Brightness { get; set; } = 1.0;
    public double Speed { get; set; } = 1.0;
}

public sealed class RgbSavedProfile
{
    public string Name { get; set; } = "Meu Perfil";
    public string GlobalEffectId { get; set; } = "cyberpunk_wave";
    public string PrimaryColor { get; set; } = "#00F0FF";
    public string SecondaryColor { get; set; } = "#FF1CF7";
    public string TertiaryColor { get; set; } = "#7B2FFF";
    public double Brightness { get; set; } = 0.9;
    public double Speed { get; set; } = 1.0;
    public bool ReverseDirection { get; set; } = false;
    public Dictionary<string, RgbZoneConfig> Zones { get; set; } = new();
}

public sealed class RgbConfig
{
    public bool Enabled { get; set; } = true;
    public string GlobalEffectId { get; set; } = "cyberpunk_wave";
    public string PrimaryColor { get; set; } = "#00F0FF";
    public string SecondaryColor { get; set; } = "#FF1CF7";
    public string TertiaryColor { get; set; } = "#7B2FFF";
    public double Brightness { get; set; } = 0.9;
    public double Speed { get; set; } = 1.0;
    public bool ReverseDirection { get; set; } = false;
    public string OpenRgbHost { get; set; } = "127.0.0.1";
    public int OpenRgbPort { get; set; } = 6742;
    public bool AutoConnectOpenRgb { get; set; } = true;
    public bool EnableGigabyteHid { get; set; } = true;

    public Dictionary<string, RgbZoneConfig> Zones { get; set; } = new()
    {
        ["fans"] = new RgbZoneConfig { Enabled = true, SyncWithGlobal = true },
        ["ram"] = new RgbZoneConfig { Enabled = true, SyncWithGlobal = true },
        ["motherboard"] = new RgbZoneConfig { Enabled = true, SyncWithGlobal = true },
        ["gpu"] = new RgbZoneConfig { Enabled = true, SyncWithGlobal = true },
        ["strips"] = new RgbZoneConfig { Enabled = true, SyncWithGlobal = true }
    };

    public List<RgbSavedProfile> SavedProfiles { get; set; } = new();
}

public sealed class RgbHardwareDeviceInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Backend { get; set; } = string.Empty; // OpenRGB | GigabyteHID | GigabyteFusion | DynamicLighting
    public string ZoneCategory { get; set; } = "motherboard"; // fans | ram | motherboard | gpu | strips
    public int LedCount { get; set; }
    public bool Connected { get; set; }
}

public sealed class RgbEffectPresetInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string DefaultPrimary { get; set; } = "#00F0FF";
    public string DefaultSecondary { get; set; } = "#FF1CF7";
    public string DefaultTertiary { get; set; } = "#7B2FFF";
}

public sealed class RgbLiveFrame
{
    public string[] Fans { get; set; } = Array.Empty<string>();
    public string[] Ram { get; set; } = Array.Empty<string>();
    public string[] Motherboard { get; set; } = Array.Empty<string>();
    public string[] Gpu { get; set; } = Array.Empty<string>();
    public string[] Strips { get; set; } = Array.Empty<string>();
    public double AudioLevel { get; set; }
    public bool OpenRgbConnected { get; set; }
    public bool GigabyteHidConnected { get; set; }
    public bool GigabyteFusionDetected { get; set; }
    public List<RgbHardwareDeviceInfo> Devices { get; set; } = new();
}

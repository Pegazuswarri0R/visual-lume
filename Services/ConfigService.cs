using System.IO;
using System.Text.Json;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _lock = new();
    public AppConfig Config { get; private set; }

    public ConfigService()
    {
        Config = LoadInternal();
        ApplyInstallerPreferencesIfPresent();
        if (string.IsNullOrWhiteSpace(Config.OriginalWindowsWallpaper))
        {
            Config.OriginalWindowsWallpaper = Win32Interop.GetCurrentWallpaperPath();
            Save();
        }
    }

    private AppConfig LoadInternal()
    {
        try
        {
            var path = AppConfig.DefaultConfigPath;
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (loaded != null)
                {
                    NormalizeConfig(loaded);
                    return loaded;
                }
            }
        }
        catch { }

        var cfg = new AppConfig();
        NormalizeConfig(cfg);
        return cfg;
    }

    private void ApplyInstallerPreferencesIfPresent()
    {
        try
        {
            var prefPath = AppConfig.InstallPrefsPath;
            if (!File.Exists(prefPath)) return;

            var json = File.ReadAllText(prefPath);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("gameModeEnabled", out var en))
                Config.GameModeEnabled = en.GetBoolean();
            if (root.TryGetProperty("gameModeAction", out var act) && act.GetString() is string a && a is "hibernate" or "exit")
                Config.GameModeAction = a;

            Save();
            File.Delete(prefPath); // Consume installer preference once applied
        }
        catch { }
    }

    private static void NormalizeConfig(AppConfig cfg)
    {
        cfg.Rgb ??= new RgbConfig();
        cfg.Rgb.Zones ??= new Dictionary<string, RgbZoneConfig>();
        foreach (var zone in new[] { "fans", "ram", "motherboard", "gpu", "strips" })
        {
            if (!cfg.Rgb.Zones.ContainsKey(zone))
                cfg.Rgb.Zones[zone] = new RgbZoneConfig { Enabled = true, SyncWithGlobal = true };
        }
        cfg.Rgb.SavedProfiles ??= new List<RgbSavedProfile>();
        cfg.DesktopClock ??= new DesktopClockConfig();
        cfg.Dock ??= new DockConfig();
        cfg.NativeTaskbar ??= new NativeTaskbarConfig();
        cfg.HotCorners ??= new HotCornersConfig();
        cfg.StartMenu ??= new StartMenuConfig();
        cfg.Updates ??= new UpdateConfig();
        if (string.IsNullOrWhiteSpace(cfg.Updates.ReleasesRepo) ||
            cfg.Updates.ReleasesRepo.Equals("LumeStation/VisuaLumeStation", StringComparison.OrdinalIgnoreCase))
        {
            cfg.Updates.ReleasesRepo = "Pegazuswarri0R/visual-lume";
        }
        cfg.Dock.Enabled = cfg.DockEnabled || cfg.Dock.Enabled;
        cfg.DockEnabled = cfg.Dock.Enabled;
        cfg.WeatherLocations ??= new List<WeatherLocationConfig>();
        if (cfg.WeatherLocations.Count > 3)
            cfg.WeatherLocations = cfg.WeatherLocations.Take(3).ToList();
        cfg.CustomGameProcesses ??= new List<string>();
    }

    public void Save()
    {
        lock (_lock)
        {
            try
            {
                var path = AppConfig.DefaultConfigPath;
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var json = JsonSerializer.Serialize(Config, JsonOptions);
                File.WriteAllText(path, json);
            }
            catch { }
        }
    }

    public void Update(Action<AppConfig> mutator)
    {
        lock (_lock)
        {
            mutator(Config);
            NormalizeConfig(Config);
        }
        Save();
    }
}

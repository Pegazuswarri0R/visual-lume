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
        cfg.DesktopGames ??= new DesktopGamesShelfConfig();
        cfg.DesktopShelves ??= new List<DesktopGamesShelfConfig>();
        if (cfg.DesktopShelves.Count == 0)
        {
            if (string.IsNullOrWhiteSpace(cfg.DesktopGames.Id)) cfg.DesktopGames.Id = "games";
            cfg.DesktopShelves.Add(cfg.DesktopGames);
        }

        var seenShelfIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < cfg.DesktopShelves.Count; i++)
        {
            var sh = cfg.DesktopShelves[i];
            if (string.IsNullOrWhiteSpace(sh.Id) || !seenShelfIds.Add(sh.Id))
            {
                sh.Id = i == 0 && seenShelfIds.Add("games") ? "games" : Guid.NewGuid().ToString("N")[..8];
                seenShelfIds.Add(sh.Id);
            }
            sh.Items ??= new List<GameShortcutItem>();
            if (string.IsNullOrWhiteSpace(sh.Title))
                sh.Title = i == 0 ? "JOGOS" : $"PASTA {i + 1}";
            if (string.IsNullOrWhiteSpace(sh.IconGlyph))
                sh.IconGlyph = i == 0 ? "🎮" : "📁";
            if (string.IsNullOrWhiteSpace(sh.AccentHex) || !sh.AccentHex.StartsWith('#'))
                sh.AccentHex = "#8CFF1A";
            sh.Opacity = Math.Clamp(sh.Opacity, 0.15, 1.0);
            sh.TileOpacity = Math.Clamp(sh.TileOpacity, 0.30, 1.0);
            sh.IconSize = Math.Clamp(sh.IconSize, 24, 56);
            sh.Width = Math.Clamp(sh.Width <= 0 ? 320 : sh.Width, 220, 680);
        }
        cfg.DesktopGames = cfg.DesktopShelves[0];
        cfg.DesktopNotes ??= new List<DesktopNoteConfig>();
        var seenNoteIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < cfg.DesktopNotes.Count; i++)
        {
            var n = cfg.DesktopNotes[i];
            if (string.IsNullOrWhiteSpace(n.Id) || !seenNoteIds.Add(n.Id))
            {
                n.Id = Guid.NewGuid().ToString("N")[..8];
                seenNoteIds.Add(n.Id);
            }
            if (string.IsNullOrWhiteSpace(n.Title))
                n.Title = $"NOTA {i + 1}";
            n.Content ??= string.Empty;
            if (string.IsNullOrWhiteSpace(n.AccentHex) || !n.AccentHex.StartsWith('#'))
                n.AccentHex = "#FACC15";
            n.Opacity = Math.Clamp(n.Opacity, 0.15, 0.98);
            n.FontSize = Math.Clamp(n.FontSize <= 0 ? 13 : n.FontSize, 11, 22);
            n.Width = Math.Clamp(n.Width <= 0 ? 300 : n.Width, 210, 680);
            n.Height = Math.Clamp(n.Height <= 0 ? 250 : n.Height, 160, 720);
            if (n.UpdatedAtUtc == default)
                n.UpdatedAtUtc = DateTime.UtcNow;
        }
        cfg.NotesSync ??= new NotesSyncConfig();
        if (cfg.NotesSync.Provider is not ("auto" or "onedrive" or "googledrive" or "custom"))
            cfg.NotesSync.Provider = "auto";
        if (string.IsNullOrWhiteSpace(cfg.NotesSync.SubfolderName))
            cfg.NotesSync.SubfolderName = "Visual Lume Notas";
        cfg.GamdiasDisplay ??= new GamdiasDisplayConfig();
        if (cfg.GamdiasDisplay.SensorSource is not ("cpu" or "gpu" or "max"))
            cfg.GamdiasDisplay.SensorSource = "cpu";
        cfg.GamdiasDisplay.AlarmTempC = Math.Clamp(cfg.GamdiasDisplay.AlarmTempC, 65, 105);
        cfg.Dock ??= new DockConfig();
        cfg.NativeTaskbar ??= new NativeTaskbarConfig();
        cfg.ExplorerGlass ??= new ExplorerGlassConfig();
        cfg.ExplorerGlass.OpacityPercent = Math.Clamp(cfg.ExplorerGlass.OpacityPercent, 0, 100);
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
        if (cfg.Dock.DisplayMode is not ("floating" or "replace_taskbar" or "taskbar_left" or "taskbar_right"))
            cfg.Dock.DisplayMode = "floating";
        cfg.Dock.TaskbarOffsetPx = Math.Clamp(cfg.Dock.TaskbarOffsetPx, 0, 400);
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

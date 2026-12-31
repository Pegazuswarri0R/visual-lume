using System.Text.Json.Serialization;

namespace VisuaLumeStation.Models;

public sealed class WeatherLocationConfig
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}

public sealed class DesktopClockConfig
{
    public bool Enabled { get; set; } = false;
    public bool ShowDay { get; set; } = true;
    public bool ShowDate { get; set; } = true;
    public bool ShowTime { get; set; } = true;
    public bool ShowSeconds { get; set; } = false;
    public string DayFont { get; set; } = "Anurati (Mond)";
    public string DateFont { get; set; } = "Quicksand (Mond)";
    public string CustomFontPath { get; set; } = string.Empty;
    public double Scale { get; set; } = 1.25;
    public int LetterSpacing { get; set; } = 2; // Spaces inserted between weekday characters (Mond style)
    public string TextColor { get; set; } = "#FFFFFF";
    public double Opacity { get; set; } = 0.95;
    public bool Locked { get; set; } = false;
    public string PositionPreset { get; set; } = "center"; // center | top-center | top-left | top-right | bottom-center | custom
    public double CustomX { get; set; } = -1;
    public double CustomY { get; set; } = -1;
}

public sealed class DockConfig
{
    public bool Enabled { get; set; } = false;
    public string DisplayMode { get; set; } = "floating"; // floating | replace_taskbar | taskbar_left | taskbar_right
    public bool ExpandOnHover { get; set; } = true;
    public int TaskbarOffsetPx { get; set; } = 12; // 0 to 400 px horizontal fine-tuning inside taskbar
    public string GlassStyle { get; set; } = "crystal"; // crystal | dark_acrylic | tinted | solid | clear
    public string GlassTintHex { get; set; } = "#8CFF1A";
    public double GlassOpacity { get; set; } = 0.38; // 0.00 to 0.95
    public bool CrystalShimmerEnabled { get; set; } = true;
    public bool MacMagnificationEnabled { get; set; } = true;
    public double MagnificationScale { get; set; } = 1.55; // 1.1 to 2.0
    public double MagnificationRange { get; set; } = 135;  // 60 to 220 px
    public double MagnificationLift { get; set; } = 14;    // 0 to 26 px
    public bool MacBounceEnabled { get; set; } = true;
    public int IconSize { get; set; } = 46; // 34 to 64 px
    public bool ShowWindowsTaskbarPins { get; set; } = true;
    public bool ShowRunningApps { get; set; } = true;
    public bool ShowPinnedShortcuts { get; set; } = true;
    public bool AutoHide { get; set; } = false;
}

public sealed class NativeTaskbarConfig
{
    public bool CrystalEnabled { get; set; } = false;
    public string Mode { get; set; } = "clear"; // clear | crystal | acrylic | tinted
    public string TintHex { get; set; } = "#0A1018";
    public double Opacity { get; set; } = 0.0;
    public bool HideTopBorder { get; set; } = true;
    public bool OpaqueOnMaximized { get; set; } = false;
}

public sealed class ExplorerGlassConfig
{
    public bool Enabled { get; set; } = false;
    public int OpacityPercent { get; set; } = 85; // 0 to 100
    public bool EnableAcrylicBackdrop { get; set; } = true;
}

public sealed class HotCornersConfig
{
    public bool Enabled { get; set; } = false;
    public int DwellMs { get; set; } = 280;
    public string TopLeft { get; set; } = "task_view";       // none | task_view | show_desktop | notifications | control_center | start_menu | spotlight
    public string TopRight { get; set; } = "notifications";
    public string BottomLeft { get; set; } = "show_desktop";
    public string BottomRight { get; set; } = "control_center";
}

public sealed class StartMenuConfig
{
    public bool Enabled { get; set; } = true;
    public string StylePreset { get; set; } = "escuro_elegante"; // vidro_claro | desfocado | escuro_elegante | nitido | bem_escuro
    public double BlurRadius { get; set; } = 22;   // 0 to 45
    public double DarkenAmount { get; set; } = 0.48; // 0.0 to 0.92
    public double VeilAmount { get; set; } = 0.10;   // 0.0 to 0.65 (névoa)
    public string TintColor { get; set; } = "#0A1422";
    public int IconSize { get; set; } = 64;          // 44 to 96
}

public sealed class UpdateConfig
{
    public bool AutoNotify { get; set; } = true; // Checks GitHub releases automatically & notifies on screen; never installs silently.
    public string ReleasesRepo { get; set; } = "Pegazuswarri0R/visual-lume";
    public string LastSeenVersion { get; set; } = "1.11.0";
}

public sealed class GameShortcutItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string DisplayName { get; set; } = string.Empty;
    public string LaunchPath { get; set; } = string.Empty;
    public string OriginalPath { get; set; } = string.Empty;
    public string IconPath { get; set; } = string.Empty;
    public int IconIndex { get; set; } = 0;
}

public sealed class DesktopGamesShelfConfig
{
    public string Id { get; set; } = "games";
    public bool Enabled { get; set; } = false;
    public string Title { get; set; } = "JOGOS";
    public string IconGlyph { get; set; } = "🎮";
    public string AccentHex { get; set; } = "#8CFF1A";
    public double Opacity { get; set; } = 0.78;
    public double TileOpacity { get; set; } = 0.88;
    public int IconSize { get; set; } = 36;
    public double Width { get; set; } = 320;
    public double CustomX { get; set; } = -1;
    public double CustomY { get; set; } = -1;
    public bool Locked { get; set; } = false;
    public bool RemoveOriginalFromDesktop { get; set; } = false;
    public List<GameShortcutItem> Items { get; set; } = new();
}

public sealed class DesktopNoteConfig
{
    public string Id { get; set; } = "note-1";
    public bool Enabled { get; set; } = false;
    public string Title { get; set; } = "ANOTAÇÕES";
    public string Content { get; set; } = string.Empty;
    public string AccentHex { get; set; } = "#FACC15";
    public double Opacity { get; set; } = 0.78;
    public int FontSize { get; set; } = 13;
    public double Width { get; set; } = 300;
    public double Height { get; set; } = 250;
    public double CustomX { get; set; } = -1;
    public double CustomY { get; set; } = -1;
    public bool Locked { get; set; } = false;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class NotesSyncConfig
{
    public bool Enabled { get; set; } = false;
    public string Provider { get; set; } = "auto"; // auto | onedrive | googledrive | custom
    public string CustomFolderPath { get; set; } = string.Empty;
    public string SubfolderName { get; set; } = "Visual Lume Notas";
    public bool AutoSync { get; set; } = true;
    public bool ExportMarkdownFiles { get; set; } = true;
}

public sealed class GamdiasDisplayConfig
{
    public bool Enabled { get; set; } = true;
    public string SensorSource { get; set; } = "cpu"; // cpu | gpu | max
    public int AlarmTempC { get; set; } = 90; // 65 to 105 °C (flashing alert on LCD)
    public bool KeepActiveInGameMode { get; set; } = true;
}

public sealed class AppConfig
{
    public string WallpaperFolder { get; set; } = string.Empty;
    public bool IncludeSubfolders { get; set; } = true;
    public string ActiveWallpaperPath { get; set; } = string.Empty;
    public string ActiveWallpaperType { get; set; } = "none"; // none | image | video
    public bool VideoMuted { get; set; } = true;
    public double VideoVolume { get; set; } = 0.0;
    public double VideoSpeed { get; set; } = 1.0;
    public string VideoFit { get; set; } = "cover"; // cover | contain | fill
    public bool PauseVideoOnFullscreen { get; set; } = true;
    public double WallpaperBrightness { get; set; } = 1.0;
    public double WallpaperSaturation { get; set; } = 1.0;
    public double WallpaperBlur { get; set; } = 0.0;
    public bool SyncLockScreen { get; set; } = false;
    public bool SlideshowEnabled { get; set; } = false;
    public int SlideshowIntervalMinutes { get; set; } = 15;

    // Desktop Shell Modules (100% safe, zero explorer.exe injection)
    public bool TopBarEnabled { get; set; } = false;
    public bool TopBarCrystalGlass { get; set; } = true;
    public bool DockEnabled { get; set; } = false;
    public DockConfig Dock { get; set; } = new();
    public NativeTaskbarConfig NativeTaskbar { get; set; } = new();
    public ExplorerGlassConfig ExplorerGlass { get; set; } = new();
    public HotCornersConfig HotCorners { get; set; } = new();
    public StartMenuConfig StartMenu { get; set; } = new();
    public UpdateConfig Updates { get; set; } = new();
    public bool ControlCenterHotkeyEnabled { get; set; } = true;
    public bool StartMenuHotkeyEnabled { get; set; } = true;
    public bool DesktopHudEnabled { get; set; } = false;
    public bool SpotlightHotkeyEnabled { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool MinimizeToTray { get; set; } = true;
    public double HudOpacity { get; set; } = 0.84;
    public string HudPosition { get; set; } = "top-right";
    public double HudCustomX { get; set; } = -1;
    public double HudCustomY { get; set; } = -1;
    public bool HudLocked { get; set; } = false;
    public bool HudShowStorage { get; set; } = true;

    // Independent Draggable & Resizable Desktop Weather Widget
    public bool DesktopWeatherEnabled { get; set; } = false;
    public double DesktopWeatherOpacity { get; set; } = 0.78;
    public double DesktopWeatherWidth { get; set; } = 305;
    public double DesktopWeatherScale { get; set; } = 1.0;
    public double DesktopWeatherX { get; set; } = -1;
    public double DesktopWeatherY { get; set; } = -1;
    public bool DesktopWeatherLocked { get; set; } = false;

    // Independent Draggable & Resizable Desktop Folders / Shelves (Games, Work, Tools, etc.)
    public DesktopGamesShelfConfig DesktopGames { get; set; } = new();
    public List<DesktopGamesShelfConfig> DesktopShelves { get; set; } = new();

    // Independent Draggable & Resizable Desktop Sticky Notes + Google Drive / OneDrive Sync
    public List<DesktopNoteConfig> DesktopNotes { get; set; } = new();
    public NotesSyncConfig NotesSync { get; set; } = new();

    // Desktop Clock (Mond / Anurati style — Screenshot 2)
    public DesktopClockConfig DesktopClock { get; set; } = new();

    // Weather Monitoring (Opt-in, up to 3 locations)
    public bool WeatherEnabled { get; set; } = false;
    public List<WeatherLocationConfig> WeatherLocations { get; set; } = new();

    // Game Mode Auto-Hibernate / Auto-Stop (configurable during install & in-app)
    public bool GameModeEnabled { get; set; } = true;
    public string GameModeAction { get; set; } = "hibernate"; // hibernate | exit
    public List<string> CustomGameProcesses { get; set; } = new();

    // RGB Lighting Studio
    public RgbConfig Rgb { get; set; } = new();

    // GAMDIAS Digital Display (CHIONE / BOREAS / ATLAS — native USB HID, zero ZEUS CAST)
    public GamdiasDisplayConfig GamdiasDisplay { get; set; } = new();

    // Backup of original Windows wallpaper for 1-click restore
    public string OriginalWindowsWallpaper { get; set; } = string.Empty;

    [JsonIgnore]
    public static bool IsPortableMode =>
        System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, "portable.flag"));

    [JsonIgnore]
    public static string AppDataDirectory => IsPortableMode
        ? System.IO.Path.Combine(AppContext.BaseDirectory, "Data")
        : System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VisuaLumeStation");

    [JsonIgnore]
    public static string DefaultConfigPath =>
        System.IO.Path.Combine(AppDataDirectory, "config.json");

    [JsonIgnore]
    public static string InstallPrefsPath =>
        System.IO.Path.Combine(AppDataDirectory, "install-prefs.json");
}

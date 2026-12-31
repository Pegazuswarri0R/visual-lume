using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;
using VisuaLumeStation.Services;

namespace VisuaLumeStation.Windows;

public partial class MainWindow : Window
{
    private const string UiHostName = "local.visualume.ui";
    private const int HotkeySpotlightId = 0x5150;
    private const int HotkeyControlCenterId = 0x5151;
    private const int HotkeyStartMenuId = 0x5152;
    private const uint VK_A = 0x41;
    private const uint VK_S = 0x53;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly ConfigService _configService;
    private readonly WallpaperService _wallpaperService;
    private readonly WallpaperSearchService _wallpaperSearch;
    private readonly HardwareMonitorService _hardwareMonitor;
    private readonly RgbEffectEngine _rgbEngine;
    private readonly WeatherService _weatherService;
    private readonly GameDetectorService _gameDetector;
    private readonly UpdateService _updateService;
    private readonly SystemShellService _shellService;
    private readonly NativeTaskbarGlassService _nativeTaskbarGlass;
    private readonly SystemControlService _systemControl;
    private readonly NotesCloudSyncService _notesCloudSync;
    private readonly GamdiasDisplayService _gamdiasDisplay;

    private bool _webViewReady;
    private bool _forceClose;
    private HwndSource? _hwndSource;
    private DateTime _lastRgbUiPush = DateTime.MinValue;
    private List<string>? _cachedFonts;

    public event Action? ShellConfigChanged;
    public event Action? ClockConfigChanged;
    public event Action? GamdiasConfigChanged;
    public event Action<bool>? ClockDragModeChanged;
    public event Action? SpotlightHotkeyPressed;
    public event Action? ControlCenterRequested;
    public event Action? StartMenuRequested;
    public event Action? StartMenuVisualChanged;

    public MainWindow(
        ConfigService configService,
        WallpaperService wallpaperService,
        WallpaperSearchService wallpaperSearch,
        HardwareMonitorService hardwareMonitor,
        RgbEffectEngine rgbEngine,
        WeatherService weatherService,
        GameDetectorService gameDetector,
        UpdateService updateService,
        SystemShellService shellService,
        NativeTaskbarGlassService nativeTaskbarGlass,
        SystemControlService systemControl,
        NotesCloudSyncService notesCloudSync,
        GamdiasDisplayService gamdiasDisplay)
    {
        InitializeComponent();
        _configService = configService;
        _wallpaperService = wallpaperService;
        _wallpaperSearch = wallpaperSearch;
        _hardwareMonitor = hardwareMonitor;
        _rgbEngine = rgbEngine;
        _weatherService = weatherService;
        _gameDetector = gameDetector;
        _updateService = updateService;
        _shellService = shellService;
        _nativeTaskbarGlass = nativeTaskbarGlass;
        _systemControl = systemControl;
        _notesCloudSync = notesCloudSync;
        _gamdiasDisplay = gamdiasDisplay;

        Loaded += OnLoaded;
        _hardwareMonitor.SnapshotUpdated += OnHardwareUpdated;
        _rgbEngine.FrameRendered += OnRgbFrameRendered;
        _weatherService.WeatherUpdated += OnWeatherUpdated;
        _wallpaperService.ActiveWallpaperChanged += (_, _) => PushStateToUi();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            Win32Interop.ApplyDarkMica(hwnd);

            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);
            UpdateGlobalHotkeys();

            await InitWebViewAsync();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Erro ao carregar a interface do Visual Lume (WebView2):\n\n{ex.Message}",
                "Visual Lume",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    public void UpdateGlobalHotkeys()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        Win32Interop.UnregisterHotKey(hwnd, HotkeySpotlightId);
        Win32Interop.UnregisterHotKey(hwnd, HotkeyControlCenterId);
        Win32Interop.UnregisterHotKey(hwnd, HotkeyStartMenuId);

        var cfg = _configService.Config;
        if (cfg.SpotlightHotkeyEnabled)
            Win32Interop.RegisterHotKey(hwnd, HotkeySpotlightId, Win32Interop.MOD_ALT, Win32Interop.VK_SPACE);
        if (cfg.ControlCenterHotkeyEnabled)
            Win32Interop.RegisterHotKey(hwnd, HotkeyControlCenterId, Win32Interop.MOD_ALT, VK_A);
        if (cfg.StartMenuHotkeyEnabled)
            Win32Interop.RegisterHotKey(hwnd, HotkeyStartMenuId, Win32Interop.MOD_ALT, VK_S);
    }

    public void RefreshStateFromExternal() => PushStateToUi();

    public void NotifyGameModeStatus(bool hibernated, string gameName)
    {
        SendToUi("gameMode", new { hibernated, gameName });
    }

    public void NotifyUpdateChecked(UpdateCheckResult result)
    {
        SendToUi("updateResult", result);
    }

    public void NotifyUpdateProgress(UpdateProgressInfo progress)
    {
        SendToUi("updateProgress", new
        {
            percent = progress.Percent,
            downloadedBytes = progress.DownloadedBytes,
            totalBytes = progress.TotalBytes,
            stageText = progress.StageText
        });
    }

    public void NotifyUpdateDownloadDone(bool ok, string message, string sha256)
    {
        SendToUi("updateDownloadDone", new { ok, message, sha256 });
        SendToUi("toast", new { message, ok });
    }

    public void NotifyTaskbarStatus(TaskbarGlassStatus status)
    {
        SendToUi("taskbarStatus", status);
    }

    public void NotifyNotesSyncStatus(NotesCloudStatus status)
    {
        SendToUi("notesSyncStatus", status);
    }

    public void NotifyGamdiasStatus(GamdiasDisplayStatus status)
    {
        if (!_webViewReady || !IsVisible) return;
        SendToUi("gamdiasStatus", status);
    }

    public async void CheckUpdatesAndFocus()
    {
        FocusTab("security");
        SendToUi("updateChecking", new { message = "Verificando atualizações no GitHub..." });
        var res = await _updateService.CheckForUpdatesAsync(isAutomatic: false);
        SendToUi("updateResult", res);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == HotkeySpotlightId) { SpotlightHotkeyPressed?.Invoke(); handled = true; }
            else if (id == HotkeyControlCenterId) { ControlCenterRequested?.Invoke(); handled = true; }
            else if (id == HotkeyStartMenuId) { StartMenuRequested?.Invoke(); handled = true; }
        }
        return IntPtr.Zero;
    }

    private async Task InitWebViewAsync()
    {
        var userDataDir = Path.Combine(
            AppConfig.AppDataDirectory,
            "WebView2Studio");

        var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
        await StudioWebView.EnsureCoreWebView2Async(env);

        var core = StudioWebView.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;

        core.NavigationStarting += (_, args) =>
        {
            if (!args.Uri.StartsWith($"https://{UiHostName}/", StringComparison.OrdinalIgnoreCase))
                args.Cancel = true;
        };
        core.NewWindowRequested += (_, args) => args.Handled = true;

        var uiFolder = Path.Combine(AppContext.BaseDirectory, "Assets", "ui");
        core.SetVirtualHostNameToFolderMapping(UiHostName, uiFolder, CoreWebView2HostResourceAccessKind.Allow);

        core.WebMessageReceived += OnWebMessageReceived;
        core.NavigationCompleted += (_, _) =>
        {
            _webViewReady = true;
            PushFullInitToUi();
        };

        core.Navigate($"https://{UiHostName}/index.html");
    }

    private List<string> GetAvailableFontNames()
    {
        if (_cachedFonts != null) return _cachedFonts;
        var list = new List<string>
        {
            "Anurati (Mond)",
            "Quicksand (Mond)",
            "Aquatico (Mond)"
        };
        if (!string.IsNullOrWhiteSpace(_configService.Config.DesktopClock.CustomFontPath) &&
            File.Exists(_configService.Config.DesktopClock.CustomFontPath))
        {
            list.Add("Fonte Personalizada (.ttf/.otf)");
        }

        var sysFonts = Fonts.SystemFontFamilies
            .Select(f => f.Source)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

        list.AddRange(sysFonts);
        _cachedFonts = list;
        return list;
    }

    public void FocusTab(string tabName)
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        if (_webViewReady)
        {
            SendToUi("switchTab", new { tab = tabName });
            SendToUi("gamdiasStatus", _gamdiasDisplay.LatestStatus);
        }
    }

    public void ForceClose()
    {
        _forceClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceClose && _configService.Config.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _hardwareMonitor.SnapshotUpdated -= OnHardwareUpdated;
        _rgbEngine.FrameRendered -= OnRgbFrameRendered;
        _weatherService.WeatherUpdated -= OnWeatherUpdated;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            Win32Interop.UnregisterHotKey(hwnd, HotkeySpotlightId);
            Win32Interop.UnregisterHotKey(hwnd, HotkeyControlCenterId);
            Win32Interop.UnregisterHotKey(hwnd, HotkeyStartMenuId);
        }
        base.OnClosing(e);
    }

    private void OnHardwareUpdated(HardwareSnapshot snap)
    {
        if (!_webViewReady || !IsVisible) return;
        SendToUi("hardware", snap);
    }

    private void OnWeatherUpdated(List<WeatherReading> readings)
    {
        if (!_webViewReady) return;
        SendToUi("weather", readings);
    }

    private void OnRgbFrameRendered(RgbLiveFrame frame)
    {
        if (!_webViewReady || !IsVisible) return;
        var now = DateTime.UtcNow;
        if ((now - _lastRgbUiPush).TotalMilliseconds < 65) return;
        _lastRgbUiPush = now;
        SendToUi("rgbFrame", frame);
    }

    private void PushFullInitToUi()
    {
        var wallpapers = _wallpaperService.ScanUserFolder();
        SendToUi("init", new
        {
            config = _configService.Config,
            wallpapers,
            hardware = _hardwareMonitor.Latest,
            weather = _weatherService.Latest,
            rgbCatalog = RgbEffectEngine.Catalog,
            rgbFrame = _rgbEngine.LatestFrame,
            fonts = GetAvailableFontNames(),
            gameMode = new { hibernated = _gameDetector.IsGameRunning, gameName = _gameDetector.DetectedGameName },
            version = UpdateService.CurrentAppVersion,
            githubUrl = _updateService.GetRepositoryUrl(),
            latestUpdate = _updateService.LatestResult,
            taskbarStatus = _nativeTaskbarGlass.LatestStatus,
            windowsTheme = BuildWindowsThemePayload(),
            notesSyncStatus = _notesCloudSync.LatestStatus,
            gamdiasStatus = _gamdiasDisplay.LatestStatus
        });
    }

    private static object BuildWindowsThemePayload()
    {
        var t = SystemControlService.GetWindowsThemeInfo();
        return new { systemDark = t.SystemDark, appsDark = t.AppsDark, mode = t.Mode };
    }

    private void PushStateToUi()
    {
        if (!_webViewReady) return;
        SendToUi("state", new
        {
            config = _configService.Config,
            wallpapers = _wallpaperService.ScanUserFolder(),
            fonts = GetAvailableFontNames()
        });
    }

    private void SendToUi(string type, object payload)
    {
        if (!_webViewReady) return;
        try
        {
            var json = JsonSerializer.Serialize(new { type, payload }, JsonOptions);
            Dispatcher.BeginInvoke(() =>
            {
                try { StudioWebView.CoreWebView2?.PostWebMessageAsJson(json); } catch { }
            });
        }
        catch { }
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            string action = root.GetProperty("action").GetString() ?? string.Empty;
            JsonElement data = root.TryGetProperty("data", out var d) ? d : default;

            switch (action)
            {
                case "ready":
                    PushFullInitToUi();
                    break;

                case "wallpaper:pickFolder":
                    var chosen = _wallpaperService.PickWallpaperFolder();
                    if (!string.IsNullOrEmpty(chosen))
                        PushStateToUi();
                    break;

                case "wallpaper:rescan":
                    PushStateToUi();
                    break;

                case "wallpaper:openFolder":
                    if (!string.IsNullOrWhiteSpace(_configService.Config.WallpaperFolder))
                        _shellService.OpenFolder(_configService.Config.WallpaperFolder);
                    break;

                case "wallpaper:apply":
                    if (data.TryGetProperty("path", out var pEl) && pEl.GetString() is string path)
                    {
                        bool ok = await _wallpaperService.ApplyWallpaperAsync(path);
                        SendToUi("toast", new { message = ok ? "Papel de parede aplicado!" : "Não foi possível aplicar o arquivo.", ok });
                        PushStateToUi();
                    }
                    break;

                case "wallpaper:stopVideo":
                    _wallpaperService.StopVideoWallpaper();
                    _configService.Update(c => c.ActiveWallpaperType = "none");
                    PushStateToUi();
                    SendToUi("toast", new { message = "Papel de parede animado parado.", ok = true });
                    break;

                case "wallpaper:updateOptions":
                    _configService.Update(c =>
                    {
                        if (data.TryGetProperty("includeSubfolders", out var v)) c.IncludeSubfolders = v.GetBoolean();
                        if (data.TryGetProperty("videoMuted", out v)) c.VideoMuted = v.GetBoolean();
                        if (data.TryGetProperty("videoVolume", out v)) c.VideoVolume = v.GetDouble();
                        if (data.TryGetProperty("videoSpeed", out v)) c.VideoSpeed = v.GetDouble();
                        if (data.TryGetProperty("videoFit", out v)) c.VideoFit = v.GetString() ?? "cover";
                        if (data.TryGetProperty("pauseVideoOnFullscreen", out v)) c.PauseVideoOnFullscreen = v.GetBoolean();
                        if (data.TryGetProperty("wallpaperBrightness", out v)) c.WallpaperBrightness = v.GetDouble();
                        if (data.TryGetProperty("wallpaperSaturation", out v)) c.WallpaperSaturation = v.GetDouble();
                        if (data.TryGetProperty("wallpaperBlur", out v)) c.WallpaperBlur = v.GetDouble();
                        if (data.TryGetProperty("syncLockScreen", out v)) c.SyncLockScreen = v.GetBoolean();
                        if (data.TryGetProperty("slideshowEnabled", out v)) c.SlideshowEnabled = v.GetBoolean();
                        if (data.TryGetProperty("slideshowIntervalMinutes", out v)) c.SlideshowIntervalMinutes = v.GetInt32();
                    });
                    await _wallpaperService.RefreshVideoSettingsAsync();
                    _wallpaperService.ConfigureSlideshowTimer();
                    PushStateToUi();
                    break;

                case "wallpaper:restoreOriginal":
                    _wallpaperService.RestoreOriginalWindowsWallpaper();
                    PushStateToUi();
                    SendToUi("toast", new { message = "Papel de parede original do Windows restaurado.", ok = true });
                    break;

                // Online Wallpaper Search (Static 4K + Motion MP4)
                case "wallpaper:searchOnline":
                    string sq = data.TryGetProperty("query", out var sqEl) ? sqEl.GetString() ?? "cyberpunk" : "cyberpunk";
                    string smode = data.TryGetProperty("mode", out var smEl) ? smEl.GetString() ?? "all" : "all";
                    var results = await _wallpaperSearch.SearchAsync(sq, smode);
                    SendToUi("onlineWallpapers", results);
                    break;

                case "wallpaper:downloadOnline":
                    var onlineItem = JsonSerializer.Deserialize<OnlineWallpaperResult>(data.GetProperty("item").GetRawText(), JsonOptions);
                    bool applyNow = data.TryGetProperty("apply", out var apEl) && apEl.GetBoolean();
                    if (onlineItem != null)
                    {
                        string folder = _configService.Config.WallpaperFolder;
                        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                        {
                            folder = Path.Combine(
                                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                                "VisuaLumeStation-Wallpapers");
                            Directory.CreateDirectory(folder);
                            _configService.Update(c => c.WallpaperFolder = folder);
                        }

                        SendToUi("toast", new { message = $"Baixando '{onlineItem.Title}'...", ok = true });
                        var savedPath = await _wallpaperSearch.DownloadToFolderAsync(onlineItem, folder);
                        if (!string.IsNullOrEmpty(savedPath))
                        {
                            if (applyNow)
                            {
                                await _wallpaperService.ApplyWallpaperAsync(savedPath);
                                SendToUi("toast", new { message = "Baixado e aplicado na área de trabalho!", ok = true });
                            }
                            else
                            {
                                SendToUi("toast", new { message = "Salvo na sua pasta de papéis de parede!", ok = true });
                            }
                            PushStateToUi();
                        }
                        else
                        {
                            SendToUi("toast", new { message = "Falha ao baixar o arquivo. Tente outro resultado.", ok = false });
                        }
                    }
                    break;

                // GAMDIAS Digital Display (CHIONE / BOREAS / ATLAS — native Win32 USB HID, zero ZEUS CAST)
                case "gamdias:update":
                    _configService.Update(c =>
                    {
                        if (data.TryGetProperty("enabled", out var v)) c.GamdiasDisplay.Enabled = v.GetBoolean();
                        if (data.TryGetProperty("sensorSource", out v)) c.GamdiasDisplay.SensorSource = v.GetString() ?? "cpu";
                        if (data.TryGetProperty("alarmTempC", out v)) c.GamdiasDisplay.AlarmTempC = Math.Clamp(v.GetInt32(), 65, 105);
                        if (data.TryGetProperty("keepActiveInGameMode", out v)) c.GamdiasDisplay.KeepActiveInGameMode = v.GetBoolean();
                    });
                    GamdiasConfigChanged?.Invoke();
                    PushStateToUi();
                    break;

                case "gamdias:reconnect":
                {
                    await Task.Run(() => _gamdiasDisplay.ApplyConfigAndProbeNow());
                    var st = _gamdiasDisplay.LatestStatus;
                    SendToUi("gamdiasStatus", st);
                    SendToUi("toast", new
                    {
                        message = st.State switch
                        {
                            "connected" => $"Painel {st.DeviceName} conectado ({st.LastTempC:0.0} °C)!",
                            "waiting_sensor" => $"Painel {st.DeviceName} detectado! Aguardando leitura do sensor.",
                            "yielded_zeus" => "ZEUS CAST está aberto — feche o ZEUS CAST para o Visual Lume assumir o visor.",
                            "disabled" => "Ative o leitor do painel GAMDIAS para conectar.",
                            _ => "Nenhum painel GAMDIAS (CHIONE / BOREAS / ATLAS) encontrado via USB."
                        },
                        ok = st.State is "connected" or "waiting_sensor"
                    });
                    break;
                }

                // Weather (Opt-in, up to 3 locations)
                case "weather:toggle":
                    if (data.TryGetProperty("enabled", out var we))
                    {
                        _configService.Update(c => c.WeatherEnabled = we.GetBoolean());
                        PushStateToUi();
                        _ = _weatherService.RefreshAllAsync();
                    }
                    break;

                case "weather:search":
                    if (data.TryGetProperty("query", out var qEl) && qEl.GetString() is string q)
                    {
                        var found = await _weatherService.SearchCitiesAsync(q);
                        SendToUi("weatherSearch", found);
                    }
                    break;

                case "weather:addLocation":
                    if (_configService.Config.WeatherLocations.Count >= 3)
                    {
                        SendToUi("toast", new { message = "Limite de 3 locais atingido. Remova um para adicionar outro.", ok = false });
                        break;
                    }
                    var loc = JsonSerializer.Deserialize<WeatherLocationConfig>(data.GetRawText(), JsonOptions);
                    if (loc != null && !string.IsNullOrWhiteSpace(loc.Name))
                    {
                        loc.Id = Guid.NewGuid().ToString("N")[..8];
                        _configService.Update(c =>
                        {
                            c.WeatherEnabled = true;
                            c.WeatherLocations.Add(loc);
                        });
                        PushStateToUi();
                        await _weatherService.RefreshAllAsync();
                        SendToUi("toast", new { message = $"Local '{loc.Name}' adicionado ao monitoramento de clima!", ok = true });
                    }
                    break;

                case "weather:removeLocation":
                    if (data.TryGetProperty("id", out var rmId) && rmId.GetString() is string idToRemove)
                    {
                        _configService.Update(c => c.WeatherLocations.RemoveAll(x => x.Id == idToRemove));
                        PushStateToUi();
                        await _weatherService.RefreshAllAsync();
                    }
                    break;

                case "weather:refresh":
                    await _weatherService.RefreshAllAsync();
                    SendToUi("toast", new { message = "Previsão do tempo atualizada!", ok = true });
                    break;

                // Desktop Clock (Mond / Anurati style — directly draggable!)
                case "clock:update":
                    var clk = JsonSerializer.Deserialize<DesktopClockConfig>(data.GetRawText(), JsonOptions);
                    if (clk != null)
                    {
                        _configService.Update(c =>
                        {
                            if (clk.PositionPreset == "custom" && clk.CustomX < 0)
                            {
                                clk.CustomX = c.DesktopClock.CustomX;
                                clk.CustomY = c.DesktopClock.CustomY;
                            }
                            if (string.IsNullOrEmpty(clk.CustomFontPath))
                                clk.CustomFontPath = c.DesktopClock.CustomFontPath;
                            c.DesktopClock = clk;
                        });
                        ClockConfigChanged?.Invoke();
                        PushStateToUi();
                    }
                    break;

                case "clock:dragMode":
                    if (data.TryGetProperty("enabled", out var dm))
                    {
                        bool unlocked = dm.GetBoolean();
                        _configService.Update(c => c.DesktopClock.Locked = !unlocked);
                        ClockDragModeChanged?.Invoke(unlocked);
                        PushStateToUi();
                    }
                    break;

                case "clock:pickFontFile":
                    using (var ofd = new System.Windows.Forms.OpenFileDialog
                    {
                        Title = "Escolher arquivo de fonte (.ttf ou .otf)",
                        Filter = "Fontes (*.ttf;*.otf)|*.ttf;*.otf"
                    })
                    {
                        if (ofd.ShowDialog() == System.Windows.Forms.DialogResult.OK && File.Exists(ofd.FileName))
                        {
                            _cachedFonts = null;
                            _configService.Update(c =>
                            {
                                c.DesktopClock.CustomFontPath = ofd.FileName;
                                c.DesktopClock.DayFont = "Fonte Personalizada (.ttf/.otf)";
                            });
                            ClockConfigChanged?.Invoke();
                            PushStateToUi();
                            SendToUi("toast", new { message = $"Fonte importada: {Path.GetFileName(ofd.FileName)}", ok = true });
                        }
                    }
                    break;

                // RGB Studio
                case "rgb:update":
                    var updatedRgb = JsonSerializer.Deserialize<RgbConfig>(data.GetRawText(), JsonOptions);
                    if (updatedRgb != null)
                    {
                        _configService.Update(c =>
                        {
                            if (updatedRgb.SavedProfiles.Count == 0 && c.Rgb.SavedProfiles.Count > 0 &&
                                !data.TryGetProperty("savedProfiles", out _))
                                updatedRgb.SavedProfiles = c.Rgb.SavedProfiles;
                            c.Rgb = updatedRgb;
                        });
                    }
                    break;

                case "rgb:reconnect":
                    bool connected = await _rgbEngine.ReconnectHardwareAsync();
                    SendToUi("toast", new
                    {
                        message = connected
                            ? "Conectado ao servidor OpenRGB SDK com sucesso!"
                            : "OpenRGB SDK não encontrado em 127.0.0.1:6742. Clique em 'Iniciar OpenRGB (Servidor Automático)'.",
                        ok = connected
                    });
                    break;

                case "rgb:launchOpenRgb":
                {
                    string? exe = FindOpenRgbExePath();
                    if (string.IsNullOrWhiteSpace(exe))
                    {
                        SendToUi("toast", new { message = "OpenRGB não encontrado neste PC. Clique em '⬇ Baixar OpenRGB' para instalar!", ok = false });
                        break;
                    }

                    try
                    {
                        int port = _configService.Config.Rgb.OpenRgbPort > 0 ? _configService.Config.Rgb.OpenRgbPort : 6742;
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = exe,
                            Arguments = $"--server --server-port {port} --startminimized",
                            WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty,
                            UseShellExecute = true
                        });
                        SendToUi("toast", new { message = $"Iniciando OpenRGB (SDK Server porta {port})... conectando automaticamente!", ok = true });

                        await Task.Delay(2600);
                        bool okConn = await _rgbEngine.ReconnectHardwareAsync();
                        if (okConn)
                            SendToUi("toast", new { message = "OpenRGB conectado com sucesso! LEDs sincronizados em 25 FPS.", ok = true });
                    }
                    catch (Exception ex)
                    {
                        SendToUi("toast", new { message = $"Erro ao iniciar OpenRGB: {ex.Message}", ok = false });
                    }
                    break;
                }

                case "rgb:downloadOpenRgb":
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = "https://openrgb.org/",
                            UseShellExecute = true
                        });
                    }
                    catch { }
                    break;

                case "rgb:saveProfile":
                    if (data.TryGetProperty("name", out var nameEl) && !string.IsNullOrWhiteSpace(nameEl.GetString()))
                    {
                        string profName = nameEl.GetString()!.Trim();
                        _configService.Update(c =>
                        {
                            c.Rgb.SavedProfiles.RemoveAll(p => p.Name.Equals(profName, StringComparison.OrdinalIgnoreCase));
                            var cloneZones = c.Rgb.Zones.ToDictionary(
                                kv => kv.Key,
                                kv => new RgbZoneConfig
                                {
                                    Enabled = kv.Value.Enabled,
                                    SyncWithGlobal = kv.Value.SyncWithGlobal,
                                    EffectId = kv.Value.EffectId,
                                    PrimaryColor = kv.Value.PrimaryColor,
                                    SecondaryColor = kv.Value.SecondaryColor,
                                    Brightness = kv.Value.Brightness,
                                    Speed = kv.Value.Speed
                                });
                            c.Rgb.SavedProfiles.Add(new RgbSavedProfile
                            {
                                Name = profName,
                                GlobalEffectId = c.Rgb.GlobalEffectId,
                                PrimaryColor = c.Rgb.PrimaryColor,
                                SecondaryColor = c.Rgb.SecondaryColor,
                                TertiaryColor = c.Rgb.TertiaryColor,
                                Brightness = c.Rgb.Brightness,
                                Speed = c.Rgb.Speed,
                                ReverseDirection = c.Rgb.ReverseDirection,
                                Zones = cloneZones
                            });
                        });
                        PushStateToUi();
                        SendToUi("toast", new { message = $"Perfil RGB '{profName}' salvo!", ok = true });
                    }
                    break;

                case "rgb:loadProfile":
                    if (data.TryGetProperty("name", out var loadEl) && loadEl.GetString() is string loadName)
                    {
                        _configService.Update(c =>
                        {
                            var prof = c.Rgb.SavedProfiles.FirstOrDefault(p => p.Name.Equals(loadName, StringComparison.OrdinalIgnoreCase));
                            if (prof == null) return;
                            c.Rgb.GlobalEffectId = prof.GlobalEffectId;
                            c.Rgb.PrimaryColor = prof.PrimaryColor;
                            c.Rgb.SecondaryColor = prof.SecondaryColor;
                            c.Rgb.TertiaryColor = prof.TertiaryColor;
                            c.Rgb.Brightness = prof.Brightness;
                            c.Rgb.Speed = prof.Speed;
                            c.Rgb.ReverseDirection = prof.ReverseDirection;
                            if (prof.Zones.Count > 0) c.Rgb.Zones = prof.Zones;
                        });
                        PushStateToUi();
                        SendToUi("toast", new { message = $"Perfil '{loadName}' aplicado!", ok = true });
                    }
                    break;

                case "rgb:deleteProfile":
                    if (data.TryGetProperty("name", out var delEl) && delEl.GetString() is string delName)
                    {
                        _configService.Update(c => c.Rgb.SavedProfiles.RemoveAll(p => p.Name.Equals(delName, StringComparison.OrdinalIgnoreCase)));
                        PushStateToUi();
                    }
                    break;

                // Dock Crystal / Mac Animations & Native Taskbar Crystal Glass
                case "dock:update":
                    var dockCfg = JsonSerializer.Deserialize<DockConfig>(data.GetRawText(), JsonOptions);
                    if (dockCfg != null)
                    {
                        _configService.Update(c =>
                        {
                            c.Dock = dockCfg;
                            c.DockEnabled = dockCfg.Enabled;
                        });
                        ShellConfigChanged?.Invoke();
                        PushStateToUi();
                    }
                    break;

                case "taskbar:update":
                    var tbCfg = JsonSerializer.Deserialize<NativeTaskbarConfig>(data.GetRawText(), JsonOptions);
                    if (tbCfg != null)
                    {
                        _configService.Update(c => c.NativeTaskbar = tbCfg);
                        ShellConfigChanged?.Invoke();
                        PushStateToUi();
                    }
                    break;

                // Hot Corners
                case "hotcorners:update":
                    var hcCfg = JsonSerializer.Deserialize<HotCornersConfig>(data.GetRawText(), JsonOptions);
                    if (hcCfg != null)
                    {
                        _configService.Update(c => c.HotCorners = hcCfg);
                        PushStateToUi();
                    }
                    break;

                // Full-screen Start Menu (5 styles + sliders)
                case "startmenu:update":
                    var smCfg = JsonSerializer.Deserialize<StartMenuConfig>(data.GetRawText(), JsonOptions);
                    if (smCfg != null)
                    {
                        _configService.Update(c => c.StartMenu = smCfg);
                        StartMenuVisualChanged?.Invoke();
                        PushStateToUi();
                    }
                    break;

                case "startmenu:applyPreset":
                    if (data.TryGetProperty("preset", out var preEl) && preEl.GetString() is string preset)
                    {
                        _configService.Update(c => StartMenuWindow.ApplyStylePresetValues(c.StartMenu, preset));
                        StartMenuVisualChanged?.Invoke();
                        PushStateToUi();
                    }
                    break;

                case "startmenu:open":
                    StartMenuRequested?.Invoke();
                    break;

                case "controlcenter:open":
                    ControlCenterRequested?.Invoke();
                    break;

                // Safe In-App Updates (explicit user confirmation, zero silent execution)
                case "updates:saveConfig":
                    var uCfg = JsonSerializer.Deserialize<UpdateConfig>(data.GetRawText(), JsonOptions);
                    if (uCfg != null)
                    {
                        _configService.Update(c => c.Updates = uCfg);
                        PushStateToUi();
                    }
                    break;

                case "updates:check":
                    SendToUi("updateChecking", new { message = "Verificando atualizações no GitHub..." });
                    var uRes = await _updateService.CheckForUpdatesAsync(isAutomatic: false);
                    SendToUi("updateResult", uRes);
                    break;

                case "updates:openReleasePage":
                    string rUrl = data.TryGetProperty("url", out var ruEl) ? ruEl.GetString() ?? "" : "";
                    _updateService.OpenReleasePage(rUrl);
                    break;

                case "shell:openGitHub":
                    _updateService.OpenGitHubRepo();
                    break;

                case "updates:download":
                    string dUrl = data.TryGetProperty("downloadUrl", out var duEl) ? duEl.GetString() ?? "" : "";
                    string aName = data.TryGetProperty("assetName", out var anEl) ? anEl.GetString() ?? "" : "";
                    _ = _updateService.DownloadAndRunInstallerAsync(dUrl, aName);
                    break;

                // Windows System Theme (Light / Dark / Mixed)
                case "windowsTheme:set":
                {
                    string mode = data.TryGetProperty("mode", out var mEl) ? (mEl.GetString() ?? "dark") : "dark";
                    _systemControl.SetWindowsThemeMode(mode);
                    PushStateToUi();
                    string label = mode switch
                    {
                        "light" => "Tema Claro aplicado ao Windows!",
                        "mixed_dark_shell" => "Tema Misto (Barra Escura + Apps Claros) aplicado!",
                        _ => "Tema Escuro aplicado ao Windows!"
                    };
                    SendToUi("toast", new { message = label, ok = true });
                    break;
                }

                // File Explorer Transparency (0% to 100% opacity + optional Acrylic backdrop)
                case "explorerGlass:update":
                    _configService.Update(c =>
                    {
                        if (data.TryGetProperty("enabled", out var v)) c.ExplorerGlass.Enabled = v.GetBoolean();
                        if (data.TryGetProperty("opacityPercent", out v)) c.ExplorerGlass.OpacityPercent = Math.Clamp(v.GetInt32(), 0, 100);
                        if (data.TryGetProperty("enableAcrylicBackdrop", out v)) c.ExplorerGlass.EnableAcrylicBackdrop = v.GetBoolean();
                    });
                    ShellConfigChanged?.Invoke();
                    PushStateToUi();
                    break;

                // Desktop Folders / Shelves (Games, Work, Tools, etc.)
                case "shelves:create":
                {
                    string title = data.TryGetProperty("title", out var tEl) ? (tEl.GetString() ?? "").Trim() : "";
                    string glyph = data.TryGetProperty("iconGlyph", out var gEl) ? (gEl.GetString() ?? "").Trim() : "📁";
                    string accent = data.TryGetProperty("accentHex", out var aEl) ? (aEl.GetString() ?? "").Trim() : "#00F0FF";
                    string newId = Guid.NewGuid().ToString("N")[..8];

                    _configService.Update(c =>
                    {
                        var baseShelf = c.DesktopShelves.FirstOrDefault();
                        if (string.IsNullOrWhiteSpace(title))
                            title = $"PASTA {c.DesktopShelves.Count + 1}";
                        c.DesktopShelves.Add(new DesktopGamesShelfConfig
                        {
                            Id = newId,
                            Enabled = true,
                            Title = title,
                            IconGlyph = string.IsNullOrWhiteSpace(glyph) ? "📁" : glyph,
                            AccentHex = string.IsNullOrWhiteSpace(accent) ? "#00F0FF" : accent,
                            Opacity = baseShelf?.Opacity ?? 0.50,
                            TileOpacity = baseShelf?.TileOpacity ?? 0.85,
                            IconSize = baseShelf?.IconSize ?? 34,
                            Width = baseShelf?.Width ?? 305
                        });
                    });
                    ShellConfigChanged?.Invoke();
                    PushStateToUi();
                    SendToUi("shelfSelected", new { id = newId });
                    SendToUi("toast", new { message = $"Pasta \"{title}\" criada no Desktop!", ok = true });
                    break;
                }

                case "shelves:update":
                case "gamesShelf:update":
                    _configService.Update(c =>
                    {
                        string reqId = data.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                        var g = !string.IsNullOrWhiteSpace(reqId)
                            ? c.DesktopShelves.FirstOrDefault(s => s.Id == reqId)
                            : c.DesktopShelves.FirstOrDefault();
                        if (g == null) return;

                        if (data.TryGetProperty("enabled", out var v)) g.Enabled = v.GetBoolean();
                        if (data.TryGetProperty("title", out v)) g.Title = v.GetString() ?? g.Title;
                        if (data.TryGetProperty("iconGlyph", out v)) g.IconGlyph = v.GetString() ?? g.IconGlyph;
                        if (data.TryGetProperty("accentHex", out v)) g.AccentHex = v.GetString() ?? g.AccentHex;
                        if (data.TryGetProperty("opacity", out v)) g.Opacity = v.GetDouble();
                        if (data.TryGetProperty("tileOpacity", out v)) g.TileOpacity = v.GetDouble();
                        if (data.TryGetProperty("iconSize", out v)) g.IconSize = v.GetInt32();
                        if (data.TryGetProperty("width", out v)) g.Width = v.GetDouble();
                        if (data.TryGetProperty("locked", out v)) g.Locked = v.GetBoolean();
                        if (data.TryGetProperty("removeOriginalFromDesktop", out v)) g.RemoveOriginalFromDesktop = v.GetBoolean();
                    });
                    ShellConfigChanged?.Invoke();
                    PushStateToUi();
                    break;

                case "shelves:clear":
                case "gamesShelf:clear":
                    _configService.Update(c =>
                    {
                        string reqId = data.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                        var g = !string.IsNullOrWhiteSpace(reqId)
                            ? c.DesktopShelves.FirstOrDefault(s => s.Id == reqId)
                            : c.DesktopShelves.FirstOrDefault();
                        if (g == null) return;

                        foreach (var item in g.Items)
                            GameShortcutService.CleanupVaultCopy(item);
                        g.Items.Clear();
                    });
                    ShellConfigChanged?.Invoke();
                    PushStateToUi();
                    SendToUi("toast", new { message = "Todos os atalhos foram removidos desta pasta.", ok = true });
                    break;

                case "shelves:delete":
                {
                    string reqId = data.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                    bool deleted = false;
                    _configService.Update(c =>
                    {
                        if (c.DesktopShelves.Count <= 1) return;
                        var g = c.DesktopShelves.FirstOrDefault(s => s.Id == reqId);
                        if (g == null) return;
                        foreach (var item in g.Items)
                            GameShortcutService.CleanupVaultCopy(item);
                        c.DesktopShelves.Remove(g);
                        deleted = true;
                    });
                    ShellConfigChanged?.Invoke();
                    PushStateToUi();
                    if (deleted)
                        SendToUi("toast", new { message = "Pasta removida do Desktop.", ok = true });
                    break;
                }

                // Desktop Sticky Notes + Google Drive / OneDrive Sync
                case "notes:create":
                {
                    string title = data.TryGetProperty("title", out var tEl) ? (tEl.GetString() ?? "").Trim() : "";
                    string content = data.TryGetProperty("content", out var cEl) ? (cEl.GetString() ?? "") : "";
                    string accent = data.TryGetProperty("accentHex", out var aEl) ? (aEl.GetString() ?? "").Trim() : "#FACC15";
                    string newId = Guid.NewGuid().ToString("N")[..8];

                    _configService.Update(c =>
                    {
                        var first = c.DesktopNotes.FirstOrDefault();
                        if (string.IsNullOrWhiteSpace(title))
                            title = $"ANOTAÇÃO {c.DesktopNotes.Count + 1}";
                        c.DesktopNotes.Add(new DesktopNoteConfig
                        {
                            Id = newId,
                            Enabled = true,
                            Title = title,
                            Content = content,
                            AccentHex = string.IsNullOrWhiteSpace(accent) ? "#FACC15" : accent,
                            Opacity = first?.Opacity ?? 0.78,
                            FontSize = first?.FontSize ?? 13,
                            Width = first?.Width ?? 300,
                            Height = first?.Height ?? 250,
                            UpdatedAtUtc = DateTime.UtcNow
                        });
                    });
                    ShellConfigChanged?.Invoke();
                    _notesCloudSync.SchedulePush();
                    PushStateToUi();
                    SendToUi("noteSelected", new { id = newId });
                    SendToUi("toast", new { message = $"Bloco \"{title}\" criado no Desktop!", ok = true });
                    break;
                }

                case "notes:update":
                {
                    string reqId = data.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                    bool contentOrTitleChanged = false;
                    _configService.Update(c =>
                    {
                        var n = !string.IsNullOrWhiteSpace(reqId)
                            ? c.DesktopNotes.FirstOrDefault(x => x.Id == reqId)
                            : c.DesktopNotes.FirstOrDefault();
                        if (n == null) return;

                        if (data.TryGetProperty("enabled", out var v)) n.Enabled = v.GetBoolean();
                        if (data.TryGetProperty("title", out v)) { n.Title = v.GetString() ?? n.Title; contentOrTitleChanged = true; }
                        if (data.TryGetProperty("content", out v)) { n.Content = v.GetString() ?? ""; contentOrTitleChanged = true; }
                        if (data.TryGetProperty("accentHex", out v)) { n.AccentHex = v.GetString() ?? n.AccentHex; contentOrTitleChanged = true; }
                        if (data.TryGetProperty("opacity", out v)) n.Opacity = v.GetDouble();
                        if (data.TryGetProperty("fontSize", out v)) n.FontSize = v.GetInt32();
                        if (data.TryGetProperty("width", out v)) n.Width = v.GetDouble();
                        if (data.TryGetProperty("height", out v)) n.Height = v.GetDouble();
                        if (data.TryGetProperty("locked", out v)) n.Locked = v.GetBoolean();
                        if (contentOrTitleChanged) n.UpdatedAtUtc = DateTime.UtcNow;
                    });
                    ShellConfigChanged?.Invoke();
                    if (contentOrTitleChanged) _notesCloudSync.SchedulePush();
                    PushStateToUi();
                    break;
                }

                case "notes:delete":
                {
                    string reqId = data.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                    bool removed = false;
                    _configService.Update(c =>
                    {
                        var n = c.DesktopNotes.FirstOrDefault(x => x.Id == reqId);
                        if (n != null)
                        {
                            c.DesktopNotes.Remove(n);
                            removed = true;
                        }
                    });
                    ShellConfigChanged?.Invoke();
                    if (removed) _notesCloudSync.SchedulePush();
                    PushStateToUi();
                    if (removed)
                        SendToUi("toast", new { message = "Bloco de anotações excluído.", ok = true });
                    break;
                }

                case "notes:syncConfig":
                {
                    _configService.Update(c =>
                    {
                        if (data.TryGetProperty("enabled", out var v)) c.NotesSync.Enabled = v.GetBoolean();
                        if (data.TryGetProperty("provider", out v)) c.NotesSync.Provider = v.GetString() ?? "auto";
                        if (data.TryGetProperty("subfolderName", out v)) c.NotesSync.SubfolderName = v.GetString() ?? "Visual Lume Notas";
                        if (data.TryGetProperty("autoSync", out v)) c.NotesSync.AutoSync = v.GetBoolean();
                        if (data.TryGetProperty("exportMarkdownFiles", out v)) c.NotesSync.ExportMarkdownFiles = v.GetBoolean();
                        if (data.TryGetProperty("customFolderPath", out v)) c.NotesSync.CustomFolderPath = v.GetString() ?? "";
                    });
                    var st = _notesCloudSync.RefreshStatusAndWatcher(performInitialSync: _configService.Config.NotesSync.Enabled);
                    PushStateToUi();
                    SendToUi("notesSyncStatus", st);
                    break;
                }

                case "notes:syncNow":
                {
                    var res = await Task.Run(() => _notesCloudSync.SyncNow(pushLocalFirst: true));
                    PushStateToUi();
                    SendToUi("notesSyncStatus", res.Status);
                    SendToUi("toast", new { message = res.Message, ok = res.Ok });
                    break;
                }

                case "notes:pickFolder":
                {
                    var chosenNoteFolder = _notesCloudSync.PickCustomSyncFolder();
                    if (!string.IsNullOrEmpty(chosenNoteFolder))
                    {
                        _configService.Update(c =>
                        {
                            c.NotesSync.CustomFolderPath = chosenNoteFolder;
                            c.NotesSync.Provider = "custom";
                            c.NotesSync.Enabled = true;
                        });
                        var res = await Task.Run(() => _notesCloudSync.SyncNow(pushLocalFirst: true));
                        PushStateToUi();
                        SendToUi("notesSyncStatus", res.Status);
                        SendToUi("toast", new { message = res.Message, ok = res.Ok });
                    }
                    break;
                }

                case "notes:openFolder":
                    _notesCloudSync.OpenSyncFolder();
                    break;

                case "notes:downloadGoogleDrive":
                    NotesCloudSyncService.OpenGoogleDriveDownloadPage();
                    SendToUi("toast", new { message = "Abrindo página oficial do Google Drive para Desktop...", ok = true });
                    break;

                // Desktop Shell, Weather Widget, HUD & Game Mode
                case "shell:update":
                    _configService.Update(c =>
                    {
                        if (data.TryGetProperty("topBarEnabled", out var v)) c.TopBarEnabled = v.GetBoolean();
                        if (data.TryGetProperty("topBarCrystalGlass", out v)) c.TopBarCrystalGlass = v.GetBoolean();
                        if (data.TryGetProperty("dockEnabled", out v)) { c.DockEnabled = v.GetBoolean(); c.Dock.Enabled = v.GetBoolean(); }
                        if (data.TryGetProperty("desktopHudEnabled", out v)) c.DesktopHudEnabled = v.GetBoolean();
                        if (data.TryGetProperty("hudOpacity", out v)) c.HudOpacity = v.GetDouble();
                        if (data.TryGetProperty("hudPosition", out v)) c.HudPosition = v.GetString() ?? "top-right";
                        if (data.TryGetProperty("hudLocked", out v)) c.HudLocked = v.GetBoolean();
                        if (data.TryGetProperty("hudShowStorage", out v)) c.HudShowStorage = v.GetBoolean();
                        if (data.TryGetProperty("desktopWeatherEnabled", out v)) c.DesktopWeatherEnabled = v.GetBoolean();
                        if (data.TryGetProperty("desktopWeatherOpacity", out v)) c.DesktopWeatherOpacity = v.GetDouble();
                        if (data.TryGetProperty("desktopWeatherWidth", out v)) c.DesktopWeatherWidth = v.GetDouble();
                        if (data.TryGetProperty("desktopWeatherScale", out v)) c.DesktopWeatherScale = v.GetDouble();
                        if (data.TryGetProperty("desktopWeatherLocked", out v)) c.DesktopWeatherLocked = v.GetBoolean();
                        if (data.TryGetProperty("spotlightHotkeyEnabled", out v)) c.SpotlightHotkeyEnabled = v.GetBoolean();
                        if (data.TryGetProperty("controlCenterHotkeyEnabled", out v)) c.ControlCenterHotkeyEnabled = v.GetBoolean();
                        if (data.TryGetProperty("startMenuHotkeyEnabled", out v)) c.StartMenuHotkeyEnabled = v.GetBoolean();
                        if (data.TryGetProperty("startWithWindows", out v)) c.StartWithWindows = v.GetBoolean();
                        if (data.TryGetProperty("minimizeToTray", out v)) c.MinimizeToTray = v.GetBoolean();
                        if (data.TryGetProperty("gameModeEnabled", out v)) c.GameModeEnabled = v.GetBoolean();
                        if (data.TryGetProperty("gameModeAction", out v)) c.GameModeAction = v.GetString() ?? "hibernate";
                        if (data.TryGetProperty("customGameProcesses", out v) && v.ValueKind == JsonValueKind.Array)
                        {
                            c.CustomGameProcesses = v.EnumerateArray()
                                .Select(x => x.GetString() ?? "")
                                .Where(x => !string.IsNullOrWhiteSpace(x))
                                .ToList();
                        }
                    });
                    _shellService.SetStartWithWindows(_configService.Config.StartWithWindows);
                    UpdateGlobalHotkeys();
                    ShellConfigChanged?.Invoke();
                    PushStateToUi();
                    break;

                case "shell:openSpotlight":
                    SpotlightHotkeyPressed?.Invoke();
                    break;

                case "shell:openCreditUrl":
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = "http://xerifetech.com/",
                            UseShellExecute = true
                        });
                    }
                    catch { }
                    break;

                case "system:restartAdmin":
                    _shellService.RestartAsAdministrator();
                    break;

                case "system:restoreAll":
                    _wallpaperService.RestoreOriginalWindowsWallpaper();
                    _configService.Update(c =>
                    {
                        c.TopBarEnabled = false;
                        c.DockEnabled = false;
                        c.Dock.Enabled = false;
                        c.Dock.DisplayMode = "floating";
                        c.NativeTaskbar.CrystalEnabled = false;
                        c.ExplorerGlass.Enabled = false;
                        c.DesktopHudEnabled = false;
                        c.DesktopWeatherEnabled = false;
                        c.DesktopGames.Enabled = false;
                        foreach (var sh in c.DesktopShelves) sh.Enabled = false;
                        foreach (var nt in c.DesktopNotes) nt.Enabled = false;
                        c.DesktopClock.Enabled = false;
                        c.StartWithWindows = false;
                    });
                    _shellService.SetStartWithWindows(false);
                    ShellConfigChanged?.Invoke();
                    ClockConfigChanged?.Invoke();
                    PushStateToUi();
                    SendToUi("toast", new { message = "Windows restaurado ao estado original!", ok = true });
                    break;
            }
        }
        catch { }
    }

    private static string? FindOpenRgbExePath()
    {
        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenRGB", "OpenRGB.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "OpenRGB", "OpenRGB.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "OpenRGB", "OpenRGB.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenRGB", "OpenRGB.exe"),
            @"C:\OpenRGB\OpenRGB.exe"
        };

        foreach (var c in candidates)
        {
            if (File.Exists(c)) return c;
        }

        // Also check Downloads/OpenRGB* for portable OpenRGB extracts
        try
        {
            string dlDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (Directory.Exists(dlDir))
            {
                foreach (var dir in Directory.EnumerateDirectories(dlDir, "*OpenRGB*"))
                {
                    string p = Path.Combine(dir, "OpenRGB.exe");
                    if (File.Exists(p)) return p;
                }
            }
        }
        catch { }

        return null;
    }
}

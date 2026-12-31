using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using VisuaLumeStation.Services;
using VisuaLumeStation.Windows;

namespace VisuaLumeStation;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private ConfigService? _configService;
    private LocalMediaServer? _mediaServer;
    private HardwareMonitorService? _hardwareMonitor;
    private WallpaperService? _wallpaperService;
    private WallpaperSearchService? _wallpaperSearch;
    private AudioLevelService? _audioLevel;
    private OpenRgbClient? _openRgb;
    private GigabyteRgbBridge? _gigabyteBridge;
    private GamdiasDisplayService? _gamdiasDisplay;
    private RgbEffectEngine? _rgbEngine;
    private WeatherService? _weatherService;
    private GameDetectorService? _gameDetector;
    private NativeTaskbarGlassService? _nativeTaskbarGlass;
    private ExplorerTransparencyService? _explorerTransparency;
    private NotesCloudSyncService? _notesCloudSync;
    private SystemControlService? _systemControl;
    private HotCornersService? _hotCorners;
    private UpdateService? _updateService;
    private SystemShellService? _shellService;

    private MainWindow? _mainWindow;
    private DesktopHudWindow? _hudWindow;
    private DesktopWeatherWindow? _weatherWindow;
    private readonly Dictionary<string, DesktopGamesWindow> _shelfWindows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DesktopNoteWindow> _noteWindows = new(StringComparer.OrdinalIgnoreCase);
    private DesktopClockWindow? _clockWindow;
    private TopBarWindow? _topBarWindow;
    private DockWindow? _dockWindow;
    private SpotlightWindow? _spotlightWindow;
    private ControlCenterWindow? _controlCenterWindow;
    private StartMenuWindow? _startMenuWindow;
    private UpdateToastWindow? _updateToastWindow;
    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private bool _hibernated;
    private string? _lastNotifiedUpdateVersion;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, exArgs) =>
        {
            LogCrash("DispatcherUnhandledException", exArgs.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
        {
            _dockWindow?.RestoreWindowsTaskbarIfHidden();
            _explorerTransparency?.RestoreAllTracked();
            if (exArgs.ExceptionObject is Exception ex)
                LogCrash("AppDomainUnhandledException", ex);
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            _dockWindow?.RestoreWindowsTaskbarIfHidden();
            _explorerTransparency?.RestoreAllTracked();
        };
        SessionEnding += (_, _) =>
        {
            _dockWindow?.RestoreWindowsTaskbarIfHidden();
            _explorerTransparency?.RestoreAllTracked();
        };

        _singleInstanceMutex = new Mutex(true, @"Local\VisuaLumeStation_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "O Visual Lume já está aberto na bandeja do sistema.",
                "Visual Lume",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        try
        {
            StartApplication(e);
        }
        catch (Exception ex)
        {
            LogCrash("StartupException", ex);
            System.Windows.MessageBox.Show(
                $"Erro ao iniciar o Visual Lume:\n\n{ex.Message}\n\nDetalhes gravados em %LOCALAPPDATA%\\VisuaLumeStation\\crash.log",
                "Visual Lume — Erro na Inicialização",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            ExitCleanly();
        }
    }

    private static void LogCrash(string source, Exception ex)
    {
        try
        {
            var dir = Models.AppConfig.AppDataDirectory;
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex}\r\n\r\n");
        }
        catch { }
    }

    private void StartApplication(StartupEventArgs e)
    {

        _configService = new ConfigService();
        _mediaServer = new LocalMediaServer();
        _hardwareMonitor = new HardwareMonitorService();
        _wallpaperService = new WallpaperService(_configService, _mediaServer);
        _wallpaperSearch = new WallpaperSearchService();
        _audioLevel = new AudioLevelService();
        _openRgb = new OpenRgbClient();
        _gigabyteBridge = new GigabyteRgbBridge();
        _gamdiasDisplay = new GamdiasDisplayService(_configService);
        _rgbEngine = new RgbEffectEngine(_configService, _hardwareMonitor, _audioLevel, _openRgb, _gigabyteBridge);
        _weatherService = new WeatherService(_configService);
        _gameDetector = new GameDetectorService(_configService);
        _nativeTaskbarGlass = new NativeTaskbarGlassService(_configService);
        _explorerTransparency = new ExplorerTransparencyService(_configService);
        _notesCloudSync = new NotesCloudSyncService(_configService);
        _systemControl = new SystemControlService();
        _hotCorners = new HotCornersService(_configService);
        _updateService = new UpdateService(_configService);
        _shellService = new SystemShellService();

        _wallpaperService.AmbientColorsUpdated += (c1, c2) => _rgbEngine.UpdateAmbientColors(c1, c2);

        _spotlightWindow = new SpotlightWindow(_shellService);
        _spotlightWindow.StudioCommandRequested += tab => _mainWindow?.FocusTab(tab);

        _controlCenterWindow = new ControlCenterWindow(_systemControl);
        _controlCenterWindow.OpenStudioRequested += () => _mainWindow?.FocusTab("appearance");

        _startMenuWindow = new StartMenuWindow(_configService, _shellService, _systemControl);
        _startMenuWindow.ConfigUpdatedFromMenu += () => _mainWindow?.RefreshStateFromExternal();

        _hotCorners.ActionTriggered += action => Dispatcher.BeginInvoke(() => HandleHotCornerAction(action));

        _mainWindow = new MainWindow(
            _configService, _wallpaperService, _wallpaperSearch, _hardwareMonitor, _rgbEngine,
            _weatherService, _gameDetector, _updateService, _shellService, _nativeTaskbarGlass, _systemControl, _notesCloudSync, _gamdiasDisplay);
        _mainWindow.Icon = LoadBrandWindowIcon();
        _nativeTaskbarGlass.StatusChanged += st => _mainWindow?.NotifyTaskbarStatus(st);
        _gamdiasDisplay.StatusChanged += st => _mainWindow?.NotifyGamdiasStatus(st);
        _notesCloudSync.StatusChanged += st => Dispatcher.BeginInvoke(() =>
        {
            _mainWindow?.NotifyNotesSyncStatus(st);
            foreach (var nw in _noteWindows.Values)
                nw.UpdateCloudIndicator(st.IsActive, st.ActiveProviderLabel);
        });
        _notesCloudSync.NotesUpdatedFromCloud += () => Dispatcher.BeginInvoke(() =>
        {
            SyncShellWindows();
            _mainWindow?.RefreshStateFromExternal();
        });
        _mainWindow.ShellConfigChanged += SyncShellWindows;
        _mainWindow.ClockConfigChanged += SyncClockWindow;
        _mainWindow.GamdiasConfigChanged += () =>
        {
            SyncGamdiasHibernatePolicy();
            _ = Task.Run(() => _gamdiasDisplay?.ApplyConfigAndProbeNow());
        };
        _mainWindow.ClockDragModeChanged += unlocked => _clockWindow?.SetDragMode(unlocked);
        _mainWindow.SpotlightHotkeyPressed += () => _spotlightWindow.OpenFresh();
        _mainWindow.ControlCenterRequested += () => _controlCenterWindow.ToggleOpen();
        _mainWindow.StartMenuRequested += () => _startMenuWindow.ToggleOpen();
        _mainWindow.StartMenuVisualChanged += () => _startMenuWindow.ApplyVisualConfig(_configService.Config.StartMenu);

        SyncGamdiasHibernatePolicy();

        _hardwareMonitor.SnapshotUpdated += snap =>
        {
            _gamdiasDisplay?.OnHardwareSnapshot(snap);
            if (_hibernated) return;
            _hudWindow?.UpdateHardware(snap);
            _topBarWindow?.UpdateHardware(snap);
        };

        _hardwareMonitor.MinimalTemperatureUpdated += (cpuTemp, gpuTemp) =>
        {
            _gamdiasDisplay?.OnMinimalTemperatures(cpuTemp, gpuTemp);
        };

        _weatherService.WeatherUpdated += readings =>
        {
            if (_hibernated) return;
            _weatherWindow?.UpdateWeather(readings);
        };

        _gameDetector.GameStateChanged += OnGameStateChanged;
        _updateService.UpdateChecked += OnUpdateChecked;
        _updateService.DownloadProgressChanged += OnUpdateDownloadProgress;
        _updateService.DownloadFinished += OnUpdateDownloadFinished;
        _updateService.ReadyToExitForUpdate += OnReadyToExitForUpdate;

        SetupTrayIcon();
        SyncShellWindows();
        SyncClockWindow();
        _wallpaperService.RestoreActiveOnStartup();
        _updateService.StartAutoCheck();

        bool startMinimized = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        if (!startMinimized)
        {
            _mainWindow.Show();
        }
    }

    private void OnUpdateChecked(UpdateCheckResult result)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _mainWindow?.NotifyUpdateChecked(result);
            if (!result.UpdateAvailable) return;

            bool shouldPopup = !result.IsAutomatic ||
                               !string.Equals(_lastNotifiedUpdateVersion, result.LatestVersion, StringComparison.OrdinalIgnoreCase);

            if (shouldPopup)
            {
                _lastNotifiedUpdateVersion = result.LatestVersion;
                EnsureUpdateToastWindow();
                _updateToastWindow?.ShowUpdate(result);
            }

            if (_trayIcon != null && (_mainWindow == null || !_mainWindow.IsVisible))
            {
                _trayIcon.ShowBalloonTip(
                    7000,
                    $"Visual Lume v{result.LatestVersion} disponível!",
                    "Nova atualização encontrada no GitHub. Clique aqui para baixar e instalar preservando suas configurações.",
                    System.Windows.Forms.ToolTipIcon.Info);
            }
        });
    }

    private void EnsureUpdateToastWindow()
    {
        if (_updateToastWindow != null) return;
        _updateToastWindow = new UpdateToastWindow();
        _updateToastWindow.InstallNowRequested += info =>
        {
            _ = _updateService?.DownloadAndRunInstallerAsync(info.DownloadUrl, info.AssetName);
        };
        _updateToastWindow.ViewNotesRequested += () => _mainWindow?.FocusTab("security");
    }

    private void OnUpdateDownloadProgress(UpdateProgressInfo progress)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _mainWindow?.NotifyUpdateProgress(progress);
            if (_updateToastWindow != null && _updateToastWindow.IsVisible)
                _updateToastWindow.UpdateDownloadProgress(progress);
        });
    }

    private void OnUpdateDownloadFinished(bool ok, string message, string sha256)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _mainWindow?.NotifyUpdateDownloadDone(ok, message, sha256);
            if (_updateToastWindow != null && _updateToastWindow.IsVisible)
                _updateToastWindow.NotifyDownloadFinished(ok, message);
        });
    }

    private void OnReadyToExitForUpdate()
    {
        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(750);
            ExitCleanly();
        });
    }

    private void OnGameStateChanged(bool gameRunning, string gameName)
    {
        if (_configService == null) return;
        var cfg = _configService.Config;

        Dispatcher.BeginInvoke(() =>
        {
            if (gameRunning && cfg.GameModeEnabled)
            {
                if (cfg.GameModeAction == "exit")
                {
                    ExitCleanly();
                    return;
                }
                SetHibernateState(true, gameName);
            }
            else if (!gameRunning && _hibernated)
            {
                SetHibernateState(false, string.Empty);
            }
        });
    }

    private void SyncGamdiasHibernatePolicy()
    {
        if (_configService == null || _hardwareMonitor == null) return;
        var g = _configService.Config.GamdiasDisplay;
        _hardwareMonitor.SetKeepMinimalTempDuringHibernate(g.Enabled && g.KeepActiveInGameMode);
    }

    private void SetHibernateState(bool hibernate, string gameName)
    {
        _hibernated = hibernate;
        SyncGamdiasHibernatePolicy();
        _gamdiasDisplay?.SetGameModeState(hibernate);
        _wallpaperService?.SetHibernated(hibernate);
        _hardwareMonitor?.SetHibernated(hibernate);
        _rgbEngine?.SetHibernated(hibernate);
        _weatherService?.SetHibernated(hibernate);
        _nativeTaskbarGlass?.SetHibernated(hibernate);
        _explorerTransparency?.SetHibernated(hibernate);
        _hotCorners?.SetHibernated(hibernate);

        if (_topBarWindow != null) _topBarWindow.Visibility = hibernate ? Visibility.Hidden : Visibility.Visible;
        _dockWindow?.SetHibernated(hibernate);
        if (_hudWindow != null) _hudWindow.Visibility = hibernate ? Visibility.Hidden : Visibility.Visible;
        if (_weatherWindow != null) _weatherWindow.Visibility = hibernate ? Visibility.Hidden : Visibility.Visible;
        foreach (var sw in _shelfWindows.Values)
            sw.Visibility = hibernate ? Visibility.Hidden : Visibility.Visible;
        foreach (var nw in _noteWindows.Values)
            nw.Visibility = hibernate ? Visibility.Hidden : Visibility.Visible;
        if (_clockWindow != null) _clockWindow.Visibility = hibernate ? Visibility.Hidden : Visibility.Visible;

        if (_trayIcon != null)
        {
            string txt = hibernate
                ? $"Visual Lume — Hibernado ({gameName})"
                : "Visual Lume — Lume Ecosystem";
            _trayIcon.Text = txt.Length > 63 ? txt[..63] : txt;
        }

        _mainWindow?.NotifyGameModeStatus(hibernate, gameName);
    }

    private void SyncShellWindows()
    {
        if (_configService == null) return;
        var cfg = _configService.Config;

        if (cfg.TopBarEnabled)
        {
            if (_topBarWindow == null)
            {
                _topBarWindow = new TopBarWindow();
                _topBarWindow.OpenStudioRequested += () => _mainWindow?.FocusTab("monitor");
                _topBarWindow.OpenSpotlightRequested += () => _spotlightWindow?.OpenFresh();
                _topBarWindow.OpenControlCenterRequested += () => _controlCenterWindow?.ToggleOpen();
                _topBarWindow.OpenStartMenuRequested += () => _startMenuWindow?.ToggleOpen();
                _topBarWindow.Show();
            }
            _topBarWindow.ApplyCrystalGlass(cfg.TopBarCrystalGlass);
            if (_hibernated) _topBarWindow.Visibility = Visibility.Hidden;
        }
        else if (_topBarWindow != null)
        {
            _topBarWindow.Close();
            _topBarWindow = null;
        }

        if (cfg.Dock.Enabled)
        {
            if (_dockWindow == null)
            {
                _dockWindow = new DockWindow();
                _dockWindow.OpenStudioTabRequested += tab => _mainWindow?.FocusTab(tab);
                _dockWindow.OpenSpotlightRequested += () => _spotlightWindow?.OpenFresh();
                _dockWindow.OpenControlCenterRequested += () => _controlCenterWindow?.ToggleOpen();
                _dockWindow.OpenStartMenuRequested += () => _startMenuWindow?.ToggleOpen();
                _dockWindow.RestoreWindowsTaskbarRequested += () =>
                {
                    _configService.Update(c => c.Dock.DisplayMode = "floating");
                    SyncShellWindows();
                    _mainWindow?.RefreshStateFromExternal();
                };
                _dockWindow.ApplyConfig(cfg.Dock);
                _dockWindow.Show();
            }
            _dockWindow.ApplyConfig(cfg.Dock);
            _dockWindow.SetHibernated(_hibernated);
        }
        else if (_dockWindow != null)
        {
            _dockWindow.Close();
            _dockWindow = null;
        }

        _nativeTaskbarGlass?.ApplyNow();
        _explorerTransparency?.ApplyNow();

        // Desktop Hardware + Storage HUD (draggable!)
        if (cfg.DesktopHudEnabled)
        {
            if (_hudWindow == null)
            {
                _hudWindow = new DesktopHudWindow();
                _hudWindow.PositionDragged += (x, y) =>
                {
                    _configService.Update(c =>
                    {
                        c.HudPosition = "custom";
                        c.HudCustomX = Math.Round(x);
                        c.HudCustomY = Math.Round(y);
                    });
                };
                _hudWindow.Show();
                if (_hardwareMonitor != null) _hudWindow.UpdateHardware(_hardwareMonitor.Latest);
            }
            _hudWindow.ApplyLayout(cfg.HudPosition, cfg.HudOpacity, cfg.HudCustomX, cfg.HudCustomY, cfg.HudLocked, cfg.HudShowStorage);
            if (_hibernated) _hudWindow.Visibility = Visibility.Hidden;
        }
        else if (_hudWindow != null)
        {
            _hudWindow.Close();
            _hudWindow = null;
        }

        // Independent Draggable Desktop Weather Widget
        if (cfg.DesktopWeatherEnabled)
        {
            if (_weatherWindow == null)
            {
                _weatherWindow = new DesktopWeatherWindow();
                _weatherWindow.PositionDragged += (x, y) =>
                {
                    _configService.Update(c =>
                    {
                        c.DesktopWeatherX = Math.Round(x);
                        c.DesktopWeatherY = Math.Round(y);
                    });
                };
                _weatherWindow.WidthResized += w =>
                {
                    _configService.Update(c => c.DesktopWeatherWidth = Math.Round(w));
                };
                _weatherWindow.Show();
                if (_weatherService != null) _weatherWindow.UpdateWeather(_weatherService.Latest);
            }
            _weatherWindow.ApplyLayout(cfg.DesktopWeatherX, cfg.DesktopWeatherY, cfg.DesktopWeatherOpacity, cfg.DesktopWeatherWidth, cfg.DesktopWeatherScale, cfg.DesktopWeatherLocked);
            if (_hibernated) _weatherWindow.Visibility = Visibility.Hidden;
        }
        else if (_weatherWindow != null)
        {
            _weatherWindow.Close();
            _weatherWindow = null;
        }

        // Independent Draggable & Resizable Desktop Folders / Shelves (Games, Work, Tools, etc.)
        var activeShelfIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int idx = 0; idx < cfg.DesktopShelves.Count; idx++)
        {
            var shelf = cfg.DesktopShelves[idx];
            if (!shelf.Enabled) continue;

            activeShelfIds.Add(shelf.Id);
            string shelfId = shelf.Id;

            if (!_shelfWindows.TryGetValue(shelfId, out var shelfWin))
            {
                shelfWin = new DesktopGamesWindow(shelfId);
                shelfWin.PositionDragged += (x, y) =>
                {
                    _configService.Update(c =>
                    {
                        var sh = c.DesktopShelves.FirstOrDefault(s => s.Id == shelfId);
                        if (sh != null) { sh.CustomX = Math.Round(x); sh.CustomY = Math.Round(y); }
                    });
                };
                shelfWin.WidthResized += w =>
                {
                    _configService.Update(c =>
                    {
                        var sh = c.DesktopShelves.FirstOrDefault(s => s.Id == shelfId);
                        if (sh != null) sh.Width = Math.Round(w);
                    });
                    _mainWindow?.RefreshStateFromExternal();
                };
                shelfWin.ShortcutsDropped += dropped =>
                {
                    _configService.Update(c =>
                    {
                        var sh = c.DesktopShelves.FirstOrDefault(s => s.Id == shelfId);
                        if (sh == null) return;
                        foreach (var item in dropped)
                        {
                            bool exists = sh.Items.Any(x =>
                                !string.IsNullOrWhiteSpace(item.OriginalPath) &&
                                x.OriginalPath.Equals(item.OriginalPath, StringComparison.OrdinalIgnoreCase));
                            if (exists)
                                GameShortcutService.CleanupVaultCopy(item);
                            else
                                sh.Items.Add(item);
                        }
                    });
                    SyncShellWindows();
                    _mainWindow?.RefreshStateFromExternal();
                };
                shelfWin.ShortcutRenamed += (itemId, newName) =>
                {
                    _configService.Update(c =>
                    {
                        var sh = c.DesktopShelves.FirstOrDefault(s => s.Id == shelfId);
                        var found = sh?.Items.FirstOrDefault(x => x.Id == itemId);
                        if (found != null) found.DisplayName = newName;
                    });
                    SyncShellWindows();
                    _mainWindow?.RefreshStateFromExternal();
                };
                shelfWin.ShortcutRemoved += itemId =>
                {
                    _configService.Update(c =>
                    {
                        var sh = c.DesktopShelves.FirstOrDefault(s => s.Id == shelfId);
                        var found = sh?.Items.FirstOrDefault(x => x.Id == itemId);
                        if (sh != null && found != null)
                        {
                            GameShortcutService.CleanupVaultCopy(found);
                            sh.Items.Remove(found);
                        }
                    });
                    SyncShellWindows();
                    _mainWindow?.RefreshStateFromExternal();
                };
                shelfWin.ShortcutMoved += (itemId, delta) =>
                {
                    _configService.Update(c =>
                    {
                        var sh = c.DesktopShelves.FirstOrDefault(s => s.Id == shelfId);
                        if (sh == null) return;
                        int i = sh.Items.FindIndex(x => x.Id == itemId);
                        int target = i + delta;
                        if (i >= 0 && target >= 0 && target < sh.Items.Count)
                        {
                            (sh.Items[i], sh.Items[target]) = (sh.Items[target], sh.Items[i]);
                        }
                    });
                    SyncShellWindows();
                    _mainWindow?.RefreshStateFromExternal();
                };
                shelfWin.ShelfRenamed += newTitle =>
                {
                    _configService.Update(c =>
                    {
                        var sh = c.DesktopShelves.FirstOrDefault(s => s.Id == shelfId);
                        if (sh != null) sh.Title = newTitle;
                    });
                    SyncShellWindows();
                    _mainWindow?.RefreshStateFromExternal();
                };
                shelfWin.ToggleLockRequested += () =>
                {
                    _configService.Update(c =>
                    {
                        var sh = c.DesktopShelves.FirstOrDefault(s => s.Id == shelfId);
                        if (sh != null) sh.Locked = !sh.Locked;
                    });
                    SyncShellWindows();
                    _mainWindow?.RefreshStateFromExternal();
                };
                shelfWin.NewShelfRequested += () =>
                {
                    _configService.Update(c =>
                    {
                        int n = c.DesktopShelves.Count + 1;
                        var first = c.DesktopShelves.FirstOrDefault();
                        c.DesktopShelves.Add(new Models.DesktopGamesShelfConfig
                        {
                            Id = Guid.NewGuid().ToString("N")[..8],
                            Enabled = true,
                            Title = $"PROGRAMAS {n}",
                            IconGlyph = "📁",
                            AccentHex = "#00F0FF",
                            Opacity = first?.Opacity ?? 0.50,
                            TileOpacity = first?.TileOpacity ?? 0.85,
                            IconSize = first?.IconSize ?? 34,
                            Width = first?.Width ?? 305
                        });
                    });
                    SyncShellWindows();
                    _mainWindow?.RefreshStateFromExternal();
                };
                shelfWin.ConfigureShelfRequested += () => _mainWindow?.FocusTab("widgets");

                _shelfWindows[shelfId] = shelfWin;
                shelfWin.Show();
            }

            shelfWin.ApplyConfig(shelf, idx);
            if (_hibernated) shelfWin.Visibility = Visibility.Hidden;
        }

        foreach (var staleId in _shelfWindows.Keys.Where(k => !activeShelfIds.Contains(k)).ToList())
        {
            _shelfWindows[staleId].Close();
            _shelfWindows.Remove(staleId);
        }

        // Sync Desktop Sticky Notes windows
        var activeNoteIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool cloudActive = _notesCloudSync?.LatestStatus.IsActive ?? false;
        string cloudLabel = _notesCloudSync?.LatestStatus.ActiveProviderLabel ?? "Nuvem";

        for (int nIdx = 0; nIdx < cfg.DesktopNotes.Count; nIdx++)
        {
            var note = cfg.DesktopNotes[nIdx];
            if (!note.Enabled) continue;

            string noteId = note.Id;
            activeNoteIds.Add(noteId);

            if (!_noteWindows.TryGetValue(noteId, out var noteWin))
            {
                noteWin = new DesktopNoteWindow();
                noteWin.ContentChangedDebounced += newText =>
                {
                    _configService.Update(c =>
                    {
                        var found = c.DesktopNotes.FirstOrDefault(x => x.Id == noteId);
                        if (found != null)
                        {
                            found.Content = newText;
                            found.UpdatedAtUtc = DateTime.UtcNow;
                        }
                    });
                    _notesCloudSync?.SchedulePush();
                    _mainWindow?.RefreshStateFromExternal();
                };
                noteWin.PositionDragged += (x, y) =>
                {
                    _configService.Update(c =>
                    {
                        var found = c.DesktopNotes.FirstOrDefault(x => x.Id == noteId);
                        if (found != null)
                        {
                            found.CustomX = Math.Round(x);
                            found.CustomY = Math.Round(y);
                        }
                    });
                };
                noteWin.SizeChangedByUser += (w, h) =>
                {
                    _configService.Update(c =>
                    {
                        var found = c.DesktopNotes.FirstOrDefault(x => x.Id == noteId);
                        if (found != null)
                        {
                            found.Width = Math.Round(w);
                            found.Height = Math.Round(h);
                        }
                    });
                    _mainWindow?.RefreshStateFromExternal();
                };
                noteWin.NoteRenamed += newTitle =>
                {
                    _configService.Update(c =>
                    {
                        var found = c.DesktopNotes.FirstOrDefault(x => x.Id == noteId);
                        if (found != null)
                        {
                            found.Title = newTitle;
                            found.UpdatedAtUtc = DateTime.UtcNow;
                        }
                    });
                    SyncShellWindows();
                    _notesCloudSync?.SchedulePush();
                    _mainWindow?.RefreshStateFromExternal();
                };
                noteWin.ToggleLockRequested += () =>
                {
                    _configService.Update(c =>
                    {
                        var found = c.DesktopNotes.FirstOrDefault(x => x.Id == noteId);
                        if (found != null) found.Locked = !found.Locked;
                    });
                    SyncShellWindows();
                    _mainWindow?.RefreshStateFromExternal();
                };
                noteWin.NewNoteRequested += () =>
                {
                    _configService.Update(c =>
                    {
                        int num = c.DesktopNotes.Count + 1;
                        c.DesktopNotes.Add(new Models.DesktopNoteConfig
                        {
                            Id = Guid.NewGuid().ToString("N")[..8],
                            Enabled = true,
                            Title = $"ANOTAÇÃO {num}",
                            Content = string.Empty,
                            AccentHex = "#FACC15",
                            UpdatedAtUtc = DateTime.UtcNow
                        });
                    });
                    SyncShellWindows();
                    _notesCloudSync?.SchedulePush();
                    _mainWindow?.RefreshStateFromExternal();
                };
                noteWin.SyncNowRequested += () => _ = Task.Run(() => _notesCloudSync?.SyncNow(pushLocalFirst: true));
                noteWin.ConfigureNotesRequested += () => _mainWindow?.FocusTab("widgets");
                noteWin.HideNoteRequested += () =>
                {
                    _configService.Update(c =>
                    {
                        var found = c.DesktopNotes.FirstOrDefault(x => x.Id == noteId);
                        if (found != null) found.Enabled = false;
                    });
                    SyncShellWindows();
                    _mainWindow?.RefreshStateFromExternal();
                };

                _noteWindows[noteId] = noteWin;
                noteWin.Show();
            }

            noteWin.ApplyConfig(note, nIdx, cloudActive, cloudLabel);
            if (_hibernated) noteWin.Visibility = Visibility.Hidden;
        }

        foreach (var staleNoteId in _noteWindows.Keys.Where(k => !activeNoteIds.Contains(k)).ToList())
        {
            _noteWindows[staleNoteId].Close();
            _noteWindows.Remove(staleNoteId);
        }
    }

    private void SyncClockWindow()
    {
        if (_configService == null) return;
        var clk = _configService.Config.DesktopClock;

        if (clk.Enabled)
        {
            if (_clockWindow == null)
            {
                _clockWindow = new DesktopClockWindow();
                _clockWindow.PositionDragged += (x, y) =>
                {
                    _configService.Update(c =>
                    {
                        c.DesktopClock.PositionPreset = "custom";
                        c.DesktopClock.CustomX = Math.Round(x);
                        c.DesktopClock.CustomY = Math.Round(y);
                    });
                };
                _clockWindow.Show();
            }
            _clockWindow.ApplyConfig(clk);
            if (_hibernated) _clockWindow.Visibility = Visibility.Hidden;
        }
        else if (_clockWindow != null)
        {
            _clockWindow.Close();
            _clockWindow = null;
        }
    }

    private void SetupTrayIcon()
    {
        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = LoadBrandTrayIcon(),
            Text = "Visual Lume — Lume Ecosystem",
            Visible = true
        };

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Abrir Visual Lume", null, (_, _) => _mainWindow?.FocusTab("home"));
        menu.Items.Add("Central de Controle (Alt + A)", null, (_, _) => _controlCenterWindow?.ToggleOpen());
        menu.Items.Add("Menu Iniciar Tela Cheia (Alt + S)", null, (_, _) => _startMenuWindow?.ToggleOpen());
        menu.Items.Add("Spotlight (Alt + Espaço)", null, (_, _) => _spotlightWindow?.OpenFresh());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Monitoramento do PC & Clima", null, (_, _) => _mainWindow?.FocusTab("monitor"));
        menu.Items.Add("Controle RGB (Fans, RAM, Placa)", null, (_, _) => _mainWindow?.FocusTab("rgb"));
        menu.Items.Add("Alternar Hibernação (Modo Jogo)", null, (_, _) => SetHibernateState(!_hibernated, "Manual"));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Verificar Atualizações", null, (_, _) => _mainWindow?.CheckUpdatesAndFocus());
        menu.Items.Add("Abrir Projeto no GitHub", null, (_, _) => _updateService?.OpenGitHubRepo());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Restaurar Papel de Parede Original", null, (_, _) => _wallpaperService?.RestoreOriginalWindowsWallpaper());
        menu.Items.Add("Sair do Visual Lume", null, (_, _) => ExitCleanly());

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => _mainWindow?.FocusTab("home");
        _trayIcon.BalloonTipClicked += (_, _) => _mainWindow?.FocusTab("security");
    }

    private static Icon LoadBrandTrayIcon()
    {
        try
        {
            var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "brand", "visualume.ico");
            if (File.Exists(icoPath)) return new Icon(icoPath);
        }
        catch { }
        return SystemIcons.Application;
    }

    private static BitmapImage? LoadBrandWindowIcon()
    {
        try
        {
            var pngPath = Path.Combine(AppContext.BaseDirectory, "Assets", "brand", "visualume-256.png");
            if (File.Exists(pngPath))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(pngPath, UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                return bmp;
            }
        }
        catch { }
        return null;
    }

    private void HandleHotCornerAction(string action)
    {
        switch (action)
        {
            case "task_view": _systemControl?.OpenTaskView(); break;
            case "show_desktop": _systemControl?.ShowDesktop(); break;
            case "notifications": _systemControl?.OpenWindowsNotifications(); break;
            case "control_center": _controlCenterWindow?.ToggleOpen(); break;
            case "start_menu": _startMenuWindow?.ToggleOpen(); break;
            case "spotlight": _spotlightWindow?.OpenFresh(); break;
        }
    }

    private void ExitCleanly()
    {
        _trayIcon?.Dispose();
        _trayIcon = null;
        _topBarWindow?.Close();
        _dockWindow?.RestoreWindowsTaskbarIfHidden();
        _dockWindow?.Close();
        _hudWindow?.Close();
        _weatherWindow?.Close();
        foreach (var sw in _shelfWindows.Values.ToList()) sw.Close();
        _shelfWindows.Clear();
        foreach (var nw in _noteWindows.Values.ToList()) nw.Close();
        _noteWindows.Clear();
        _clockWindow?.Close();
        _spotlightWindow?.Close();
        _controlCenterWindow?.Close();
        _startMenuWindow?.Close();
        _updateToastWindow?.Close();
        _mainWindow?.ForceClose();

        _gameDetector?.Dispose();
        _hotCorners?.Dispose();
        _nativeTaskbarGlass?.Dispose();
        _explorerTransparency?.Dispose();
        _notesCloudSync?.Dispose();
        _updateService?.Dispose();
        _weatherService?.Dispose();
        _wallpaperSearch?.Dispose();
        _rgbEngine?.Dispose();
        _openRgb?.Dispose();
        _gigabyteBridge?.Dispose();
        _gamdiasDisplay?.Dispose();
        _audioLevel?.Dispose();
        _wallpaperService?.Dispose();
        _hardwareMonitor?.Dispose();
        _mediaServer?.Dispose();
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;
        Shutdown();
    }
}

using System.Diagnostics;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Services;

/// <summary>
/// Lightweight, anti-cheat safe Game Detector (zero hooks, zero injection).
/// Detects running games via known game installation paths, custom user list, or exclusive/borderless fullscreen,
/// triggering automatic hibernation or app exit according to user preference.
/// </summary>
public sealed class GameDetectorService : IDisposable
{
    private static readonly string[] GamePathMarkers =
    {
        @"\steamapps\common\",
        @"\epic games\",
        @"\xboxgames\",
        @"\gog galaxy\games\",
        @"\ubisoft game launcher\games\",
        @"\ea games\",
        @"\origin games\",
        @"\riot games\",
        @"\battle.net\",
        @"\rockstar games\",
        @"\windowsapps\"
    };

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "visualumestation", "chrome", "msedge", "firefox", "opera", "brave",
        "code", "devenv", "windowsterminal", "powershell", "pwsh", "cmd", "vlc", "mpv",
        "spotify", "discord", "obs64", "taskmgr", "applicationframehost", "searchhost",
        "shellexperiencehost", "startmenuexperiencehost", "lockapp", "openrgb"
    };

    private readonly ConfigService _configService;
    private readonly System.Threading.Timer _timer;
    private bool _isGameRunning;
    private string _detectedGameName = string.Empty;
    private int _clearStreak;
    private bool _disposed;

    public bool IsGameRunning => _isGameRunning;
    public string DetectedGameName => _detectedGameName;

    public event Action<bool, string>? GameStateChanged;

    public GameDetectorService(ConfigService configService)
    {
        _configService = configService;
        _timer = new System.Threading.Timer(_ => CheckSafe(), null, 3000, 2000);
    }

    private void CheckSafe()
    {
        if (_disposed) return;
        try
        {
            var cfg = _configService.Config;
            if (!cfg.GameModeEnabled)
            {
                if (_isGameRunning)
                {
                    _isGameRunning = false;
                    _detectedGameName = string.Empty;
                    GameStateChanged?.Invoke(false, string.Empty);
                }
                return;
            }

            bool found = TryDetectActiveGame(cfg.CustomGameProcesses, out string gameName);

            if (found)
            {
                _clearStreak = 0;
                if (!_isGameRunning || _detectedGameName != gameName)
                {
                    _isGameRunning = true;
                    _detectedGameName = gameName;
                    GameStateChanged?.Invoke(true, gameName);
                }
            }
            else if (_isGameRunning)
            {
                // Require 2 consecutive clear polls (~4s) to avoid flapping during Alt+Tab
                _clearStreak++;
                if (_clearStreak >= 2)
                {
                    _isGameRunning = false;
                    _detectedGameName = string.Empty;
                    _clearStreak = 0;
                    GameStateChanged?.Invoke(false, string.Empty);
                }
            }
        }
        catch { }
    }

    private static bool TryDetectActiveGame(List<string> customExes, out string gameName)
    {
        gameName = string.Empty;

        // 1. Check user's custom game process list (even if minimized/windowed)
        if (customExes.Count > 0)
        {
            var customSet = new HashSet<string>(
                customExes.Select(x => x.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase))
                          .Where(x => !string.IsNullOrEmpty(x)),
                StringComparer.OrdinalIgnoreCase);

            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (customSet.Contains(proc.ProcessName))
                    {
                        gameName = proc.ProcessName;
                        return true;
                    }
                }
                catch { }
                finally { proc.Dispose(); }
            }
        }

        // 2. Check foreground window process
        IntPtr fg = Win32Interop.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;

        Win32Interop.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == 0) return false;

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            string procName = proc.ProcessName;
            if (IgnoredProcesses.Contains(procName)) return false;

            string? exePath = null;
            try { exePath = proc.MainModule?.FileName; } catch { }

            if (!string.IsNullOrEmpty(exePath))
            {
                foreach (var marker in GamePathMarkers)
                {
                    if (exePath.Contains(marker, StringComparison.OrdinalIgnoreCase))
                    {
                        gameName = procName;
                        return true;
                    }
                }
            }

            // 3. Fullscreen non-ignored app heuristic (e.g. standalone/emulator/recomp games)
            if (Win32Interop.IsForegroundFullscreen())
            {
                gameName = procName;
                return true;
            }
        }
        catch { }

        return false;
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
    }
}

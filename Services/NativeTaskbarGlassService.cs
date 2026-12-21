using System.IO;
using System.IO.Pipes;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Services;

public sealed record TaskbarGlassStatus(
    bool Active,
    bool XamlTapConnected,
    int MatchedBars,
    string Mode,
    string StatusText);

/// <summary>
/// Applies true 100% transparency, frosted crystal glass, acrylic, or translucent tint
/// to the native Windows 11 Taskbar (Shell_TrayWnd &amp; Shell_SecondaryTrayWnd).
/// Combines Windows' official XAML Diagnostics API (InitializeXamlDiagnosticsEx) to strip
/// Windows 11 22H2–26H2's opaque XAML BackgroundFill &amp; 1px BackgroundStroke with DWM
/// SetWindowCompositionAttribute. Strictly opt-in, 100% reversible in 1 click, and auto-restores
/// on disable, Game Mode hibernation, or app exit/crash.
/// </summary>
public sealed class NativeTaskbarGlassService : IDisposable
{
    private const string PipeName = "VisuaLumeTaskbarHost_v1";
    private const string TapVersionFolder = "v1.6.0-host";
    private static Guid TapClsid = new("E2C6B8A5-5F9C-4D7E-8A56-AC8D3E4F5B68");

    private readonly ConfigService _configService;
    private readonly System.Threading.Timer _reapplyTimer;
    private readonly object _pipeLock = new();

    private NamedPipeClientStream? _pipeClient;
    private StreamReader? _pipeReader;
    private StreamWriter? _pipeWriter;
    private uint _attachedExplorerPid;
    private DateTime _lastAttachAttemptUtc = DateTime.MinValue;
    private bool _tapConnected;
    private int _matchedFills;
    private bool _lastAppliedTapFill;
    private bool _lastAppliedTapStroke;

    private volatile bool _hibernated;
    private bool _disposed;

    public TaskbarGlassStatus LatestStatus { get; private set; } = new(false, false, 0, "clear", "Desativado (Barra padrão do Windows)");
    public event Action<TaskbarGlassStatus>? StatusChanged;

    public NativeTaskbarGlassService(ConfigService configService)
    {
        _configService = configService;
        // Re-apply every 650ms because Windows resets taskbar DWM accent on focus/theme/explorer events
        _reapplyTimer = new System.Threading.Timer(_ => ApplyTick(), null, 500, 650);
    }

    public void SetHibernated(bool hibernated)
    {
        _hibernated = hibernated;
        if (hibernated) RestoreNative();
        else ApplyNow();
    }

    public void ApplyNow()
    {
        var cfg = _configService.Config.NativeTaskbar;
        if (!cfg.CrystalEnabled || _hibernated)
        {
            RestoreNative();
            return;
        }
        ApplyToAllTaskbars(cfg, forceTapSync: true);
    }

    private void ApplyTick()
    {
        if (_disposed || _hibernated) return;
        var cfg = _configService.Config.NativeTaskbar;
        if (!cfg.CrystalEnabled) return;
        ApplyToAllTaskbars(cfg, forceTapSync: false);
    }

    private void ApplyToAllTaskbars(NativeTaskbarConfig cfg, bool forceTapSync)
    {
        try
        {
            if (cfg.OpaqueOnMaximized && Win32Interop.HasVisibleMaximizedWindow())
            {
                ApplyDwmRestore();
                SendTapCommandIfConnected("RESTORE");
                UpdateStatus(new TaskbarGlassStatus(
                    Active: true,
                    XamlTapConnected: _tapConnected,
                    MatchedBars: _matchedFills,
                    Mode: cfg.Mode,
                    StatusText: "Pausado automaticamente (janela maximizada ativa)"));
                return;
            }

            IntPtr mainBar = Win32Interop.FindWindow("Shell_TrayWnd", null);
            if (mainBar == IntPtr.Zero) return;

            Win32Interop.GetWindowThreadProcessId(mainBar, out uint explorerPid);

            // 1. Ensure Windows 11 XAML Diagnostics TAP is attached (strips XAML BackgroundFill & 1px border)
            EnsureTapAttachedAndSync(explorerPid, hideFill: true, hideStroke: cfg.HideTopBorder, forceTapSync);

            // 2. Apply DWM Composition Attribute to primary & all secondary taskbars
            var col = RgbColor.FromHex(cfg.TintHex, new RgbColor(10, 16, 24));
            double clampedOpacity = Math.Clamp(cfg.Opacity, 0.0, 0.90);

            int state;
            byte alpha;
            byte r = col.R, g = col.G, b = col.B;

            switch (cfg.Mode)
            {
                case "clear":
                    state = Win32Interop.ACCENT_ENABLE_TRANSPARENTGRADIENT;
                    if (clampedOpacity <= 0.021)
                    {
                        alpha = 0;
                        r = 0;
                        g = 0;
                        b = 0;
                    }
                    else
                    {
                        alpha = (byte)Math.Clamp((int)Math.Round(clampedOpacity * 255), 1, 230);
                    }
                    break;

                case "tinted":
                    state = Win32Interop.ACCENT_ENABLE_TRANSPARENTGRADIENT;
                    alpha = (byte)Math.Clamp((int)Math.Round(clampedOpacity * 255), 0, 240);
                    if (alpha == 0) { r = 0; g = 0; b = 0; }
                    break;

                case "acrylic":
                    state = Win32Interop.ACCENT_ENABLE_ACRYLICBLURBEHIND;
                    alpha = (byte)Math.Clamp((int)Math.Round(clampedOpacity * 255), 1, 235);
                    break;

                default: // crystal frosted glass blur
                    state = Win32Interop.ACCENT_ENABLE_BLURBEHIND;
                    alpha = (byte)Math.Clamp((int)Math.Round(clampedOpacity * 255), 0, 230);
                    break;
            }

            Win32Interop.SetAccentBlur(mainBar, state, alpha, r, g, b);

            IntPtr sec = IntPtr.Zero;
            while ((sec = Win32Interop.FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                Win32Interop.SetAccentBlur(sec, state, alpha, r, g, b);
            }

            string modeLabel = cfg.Mode switch
            {
                "clear" when alpha == 0 => "100% Transparente",
                "clear" => $"Transparente ({Math.Round(clampedOpacity * 100)}%)",
                "acrylic" => $"Acrílico ({Math.Round(clampedOpacity * 100)}%)",
                "tinted" => $"Colorido ({Math.Round(clampedOpacity * 100)}%)",
                _ => $"Vidro Cristal ({Math.Round(clampedOpacity * 100)}%)"
            };

            string statusText = _tapConnected
                ? $"Motor Win11 XAML ativo • {modeLabel}" + (cfg.HideTopBorder ? " • Sem linha 1px" : "")
                : $"Modo DWM ativo • {modeLabel}";

            UpdateStatus(new TaskbarGlassStatus(true, _tapConnected, _matchedFills, cfg.Mode, statusText));
        }
        catch { }
    }

    private void EnsureTapAttachedAndSync(uint explorerPid, bool hideFill, bool hideStroke, bool forceSync)
    {
        if (explorerPid == 0) return;

        lock (_pipeLock)
        {
            if (_attachedExplorerPid != 0 && _attachedExplorerPid != explorerPid)
            {
                DisconnectPipeLocked();
            }

            if (_pipeClient == null || !_pipeClient.IsConnected)
            {
                // First try connecting to an already-loaded TAP inside explorer.exe
                if (!TryConnectPipeLocked(timeoutMs: 120))
                {
                    // Throttle InitializeXamlDiagnosticsEx attach retries (every 4s)
                    if ((DateTime.UtcNow - _lastAttachAttemptUtc).TotalSeconds < 4)
                        return;

                    _lastAttachAttemptUtc = DateTime.UtcNow;
                    if (TryAttachXamlTap(explorerPid))
                    {
                        // Give TAP a brief moment to start its named pipe server
                        for (int attempt = 0; attempt < 6; attempt++)
                        {
                            Thread.Sleep(120);
                            if (TryConnectPipeLocked(timeoutMs: 200))
                                break;
                        }
                    }
                }

                if (_pipeClient != null && _pipeClient.IsConnected)
                {
                    _attachedExplorerPid = explorerPid;
                    _tapConnected = true;
                    forceSync = true;
                }
            }

            if (_pipeClient != null && _pipeClient.IsConnected &&
                (forceSync || _lastAppliedTapFill != hideFill || _lastAppliedTapStroke != hideStroke))
            {
                string cmd = $"APPLY|fill={(hideFill ? 1 : 0)}|stroke={(hideStroke ? 1 : 0)}";
                if (SendPipeCommandLocked(cmd, out string resp))
                {
                    _lastAppliedTapFill = hideFill;
                    _lastAppliedTapStroke = hideStroke;
                    ParseTapResponse(resp);
                }
            }
        }
    }

    private bool TryAttachXamlTap(uint explorerPid)
    {
        try
        {
            string? stagedDll = StageTapFiles();
            if (string.IsNullOrEmpty(stagedDll) || !File.Exists(stagedDll))
                return false;

            for (int i = 1; i <= 16; i++)
            {
                string endpoint = $"VisualDiagConnection{i}";
                Guid clsid = TapClsid;
                int hr = Win32Interop.InitializeXamlDiagnosticsEx(
                    endpoint,
                    explorerPid,
                    string.Empty,
                    stagedDll,
                    ref clsid,
                    null);

                if (hr == 0)
                    return true;
            }
        }
        catch { }

        return false;
    }

    private static string? StageTapFiles()
    {
        try
        {
            string sourceDir = Path.Combine(AppContext.BaseDirectory, "TaskbarTap");
            string comHostSrc = Path.Combine(sourceDir, "VisuaLumeTaskbarHost.comhost.dll");
            if (!File.Exists(comHostSrc))
                return null;

            string targetDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VisuaLumeStation",
                "tap",
                TapVersionFolder);
            Directory.CreateDirectory(targetDir);

            string[] files =
            {
                "VisuaLumeTaskbarHost.comhost.dll",
                "VisuaLumeTaskbarHost.dll",
                "VisuaLumeTaskbarHost.runtimeconfig.json",
                "VisuaLumeTaskbarHost.deps.json"
            };

            foreach (string f in files)
            {
                string src = Path.Combine(sourceDir, f);
                string dst = Path.Combine(targetDir, f);
                if (!File.Exists(src)) continue;

                try
                {
                    // Skip copy if target is already identical or locked by explorer.exe
                    if (!File.Exists(dst) || new FileInfo(dst).Length != new FileInfo(src).Length)
                        File.Copy(src, dst, overwrite: true);
                }
                catch { }
            }

            string targetComHost = Path.Combine(targetDir, "VisuaLumeTaskbarHost.comhost.dll");
            return File.Exists(targetComHost) ? targetComHost : null;
        }
        catch
        {
            return null;
        }
    }

    private bool TryConnectPipeLocked(int timeoutMs)
    {
        try
        {
            DisconnectPipeLocked();
            var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.None);
            client.Connect(timeoutMs);
            _pipeClient = client;
            _pipeReader = new StreamReader(client);
            _pipeWriter = new StreamWriter(client) { AutoFlush = true };
            _tapConnected = true;
            return true;
        }
        catch
        {
            DisconnectPipeLocked();
            return false;
        }
    }

    private bool SendPipeCommandLocked(string command, out string response)
    {
        response = string.Empty;
        try
        {
            if (_pipeClient == null || !_pipeClient.IsConnected || _pipeWriter == null || _pipeReader == null)
                return false;

            _pipeWriter.WriteLine(command);
            response = _pipeReader.ReadLine() ?? string.Empty;
            return !string.IsNullOrEmpty(response);
        }
        catch
        {
            DisconnectPipeLocked();
            return false;
        }
    }

    private void SendTapCommandIfConnected(string command)
    {
        lock (_pipeLock)
        {
            if (_pipeClient != null && _pipeClient.IsConnected)
            {
                if (SendPipeCommandLocked(command, out string resp))
                {
                    if (command == "RESTORE")
                    {
                        _lastAppliedTapFill = false;
                        _lastAppliedTapStroke = false;
                    }
                    ParseTapResponse(resp);
                }
            }
        }
    }

    private void ParseTapResponse(string resp)
    {
        foreach (var part in resp.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("fills=", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(part["fills=".Length..], out int f))
            {
                _matchedFills = f;
            }
        }
    }

    private void DisconnectPipeLocked()
    {
        _tapConnected = false;
        _lastAppliedTapFill = false;
        _lastAppliedTapStroke = false;
        try { _pipeWriter?.Dispose(); } catch { }
        try { _pipeReader?.Dispose(); } catch { }
        try { _pipeClient?.Dispose(); } catch { }
        _pipeWriter = null;
        _pipeReader = null;
        _pipeClient = null;
    }

    public void RestoreNative()
    {
        try
        {
            SendTapCommandIfConnected("RESTORE");
            ApplyDwmRestore();
            UpdateStatus(new TaskbarGlassStatus(
                false,
                _tapConnected,
                _matchedFills,
                _configService.Config.NativeTaskbar.Mode,
                _hibernated ? "Hibernado (Modo Jogo ativo)" : "Desativado (Barra padrão do Windows)"));
        }
        catch { }
    }

    private static void ApplyDwmRestore()
    {
        try
        {
            IntPtr mainBar = Win32Interop.FindWindow("Shell_TrayWnd", null);
            if (mainBar != IntPtr.Zero)
                Win32Interop.SetAccentBlur(mainBar, Win32Interop.ACCENT_DISABLED, 0, 0, 0, 0);

            IntPtr sec = IntPtr.Zero;
            while ((sec = Win32Interop.FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                Win32Interop.SetAccentBlur(sec, Win32Interop.ACCENT_DISABLED, 0, 0, 0, 0);
            }
        }
        catch { }
    }

    private void UpdateStatus(TaskbarGlassStatus next)
    {
        if (LatestStatus == next) return;
        LatestStatus = next;
        try { StatusChanged?.Invoke(next); } catch { }
    }

    public void Dispose()
    {
        _disposed = true;
        _reapplyTimer.Dispose();
        RestoreNative();
        lock (_pipeLock)
        {
            DisconnectPipeLocked();
        }
    }
}

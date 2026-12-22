using System.Text;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Services;

/// <summary>
/// Safely applies customizable opacity (0% to 100%) and optional Windows 11 DWM Acrylic backdrop
/// to all open Windows File Explorer (CabinetWClass) windows using native Win32/DWM APIs.
/// Zero explorer.exe DLL injection and 100% reversible on disable, Game Mode hibernate, or exit.
/// </summary>
public sealed class ExplorerTransparencyService : IDisposable
{
    private readonly ConfigService _configService;
    private readonly System.Threading.Timer _timer;
    private readonly HashSet<IntPtr> _modifiedHwnds = new();
    private readonly object _sync = new();
    private bool _hibernated;
    private bool _disposed;

    public ExplorerTransparencyService(ConfigService configService)
    {
        _configService = configService;
        _timer = new System.Threading.Timer(_ => ApplyTick(), null, TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(550));
    }

    public void SetHibernated(bool hibernated)
    {
        _hibernated = hibernated;
        if (hibernated)
            RestoreAllTracked();
        else
            ApplyNow();
    }

    public void ApplyNow()
    {
        ApplyTick();
    }

    private void ApplyTick()
    {
        if (_disposed) return;

        lock (_sync)
        {
            var cfg = _configService.Config.ExplorerGlass;
            if (_hibernated || !cfg.Enabled)
            {
                if (_modifiedHwnds.Count > 0)
                    RestoreAllTrackedInternal();
                return;
            }

            int pct = Math.Clamp(cfg.OpacityPercent, 0, 100);
            byte alpha = (byte)Math.Clamp((int)Math.Round(pct * 2.55), 0, 255);
            bool useBackdrop = cfg.EnableAcrylicBackdrop;

            var alive = new HashSet<IntPtr>();
            Win32Interop.EnumWindows((hwnd, _) =>
            {
                if (!Win32Interop.IsWindowVisible(hwnd)) return true;

                var cls = new StringBuilder(64);
                Win32Interop.GetClassName(hwnd, cls, cls.Capacity);
                if (!cls.ToString().Equals("CabinetWClass", StringComparison.Ordinal))
                    return true;

                alive.Add(hwnd);
                ApplyToExplorerWindow(hwnd, alpha, useBackdrop);
                _modifiedHwnds.Add(hwnd);
                return true;
            }, IntPtr.Zero);

            _modifiedHwnds.RemoveWhere(h => !Win32Interop.IsWindow(h));
        }
    }

    private static void ApplyToExplorerWindow(IntPtr hwnd, byte alpha, bool useBackdrop)
    {
        try
        {
            int ex = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
            if ((ex & Win32Interop.WS_EX_LAYERED) == 0)
            {
                Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, ex | Win32Interop.WS_EX_LAYERED);
            }

            Win32Interop.SetLayeredWindowAttributes(hwnd, 0, alpha, Win32Interop.LWA_ALPHA);

            if (useBackdrop)
            {
                int backdrop = Win32Interop.DWMSBT_TRANSIENTWINDOW; // Windows 11 Acrylic backdrop
                Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
            }
            else
            {
                int backdrop = 0; // DWMSBT_AUTO
                Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
            }
        }
        catch { }
    }

    public void RestoreAllTracked()
    {
        lock (_sync)
        {
            RestoreAllTrackedInternal();
        }
    }

    private void RestoreAllTrackedInternal()
    {
        // Also scan any currently visible CabinetWClass windows just in case
        Win32Interop.EnumWindows((hwnd, _) =>
        {
            var cls = new StringBuilder(64);
            Win32Interop.GetClassName(hwnd, cls, cls.Capacity);
            if (cls.ToString().Equals("CabinetWClass", StringComparison.Ordinal))
                _modifiedHwnds.Add(hwnd);
            return true;
        }, IntPtr.Zero);

        foreach (var hwnd in _modifiedHwnds)
        {
            try
            {
                if (!Win32Interop.IsWindow(hwnd)) continue;
                int ex = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
                if ((ex & Win32Interop.WS_EX_LAYERED) != 0)
                {
                    Win32Interop.SetLayeredWindowAttributes(hwnd, 0, 255, Win32Interop.LWA_ALPHA);
                    Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, ex & ~Win32Interop.WS_EX_LAYERED);
                }

                int autoBackdrop = 0;
                Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_SYSTEMBACKDROP_TYPE, ref autoBackdrop, sizeof(int));
            }
            catch { }
        }

        _modifiedHwnds.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Dispose();
        RestoreAllTracked();
    }
}

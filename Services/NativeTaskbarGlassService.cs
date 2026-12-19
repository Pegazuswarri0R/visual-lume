using VisuaLumeStation.Models;
using VisuaLumeStation.Native;

namespace VisuaLumeStation.Services;

/// <summary>
/// Safely applies Crystal / Acrylic / Transparent glass effect directly to the native Windows 11 Taskbar
/// (Shell_TrayWnd &amp; Shell_SecondaryTrayWnd) via SetWindowCompositionAttribute — ZERO DLL injection into explorer.exe!
/// Fully reversible with 1 click and automatically pauses during Game Mode hibernation.
/// </summary>
public sealed class NativeTaskbarGlassService : IDisposable
{
    private readonly ConfigService _configService;
    private readonly System.Threading.Timer _reapplyTimer;
    private volatile bool _hibernated;
    private bool _disposed;

    public NativeTaskbarGlassService(ConfigService configService)
    {
        _configService = configService;
        // Re-apply every 800ms when enabled because Windows resets taskbar accent on focus/theme events
        _reapplyTimer = new System.Threading.Timer(_ => ApplyTick(), null, 500, 800);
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
        ApplyToAllTaskbars(cfg);
    }

    private void ApplyTick()
    {
        if (_disposed || _hibernated) return;
        var cfg = _configService.Config.NativeTaskbar;
        if (!cfg.CrystalEnabled) return;
        ApplyToAllTaskbars(cfg);
    }

    private static void ApplyToAllTaskbars(NativeTaskbarConfig cfg)
    {
        try
        {
            var col = RgbColor.FromHex(cfg.TintHex, new RgbColor(12, 18, 28));
            byte alpha = (byte)Math.Clamp((int)(cfg.Opacity * 255), 1, 230);

            int state = cfg.Mode switch
            {
                "clear" => Win32Interop.ACCENT_ENABLE_TRANSPARENTGRADIENT,
                "acrylic" => Win32Interop.ACCENT_ENABLE_ACRYLICBLURBEHIND,
                _ => Win32Interop.ACCENT_ENABLE_BLURBEHIND // crystal frosted glass (lightest & cleanest on Win11!)
            };

            IntPtr mainBar = Win32Interop.FindWindow("Shell_TrayWnd", null);
            if (mainBar != IntPtr.Zero)
                Win32Interop.SetAccentBlur(mainBar, state, alpha, col.R, col.G, col.B);

            IntPtr sec = IntPtr.Zero;
            while ((sec = Win32Interop.FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                Win32Interop.SetAccentBlur(sec, state, alpha, col.R, col.G, col.B);
            }
        }
        catch { }
    }

    public void RestoreNative()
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

    public void Dispose()
    {
        _disposed = true;
        _reapplyTimer.Dispose();
        RestoreNative();
    }
}

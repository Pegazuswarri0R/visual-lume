using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace VisuaLumeStation.Services;

public sealed class TaskbarPinnedApp
{
    public string Name { get; init; } = string.Empty;
    public string LaunchTarget { get; init; } = string.Empty;
    public bool IsAppsFolder { get; init; }
    public string TargetExeName { get; init; } = string.Empty;
    public string Aumid { get; init; } = string.Empty;
    public ImageSource? Icon { get; init; }
    public bool IsExplorer =>
        TargetExeName.Equals("explorer", StringComparison.OrdinalIgnoreCase) ||
        Aumid.Contains("Windows.Explorer", StringComparison.OrdinalIgnoreCase) ||
        Name.Contains("Explorador de Arquivos", StringComparison.OrdinalIgnoreCase) ||
        Name.Equals("File Explorer", StringComparison.OrdinalIgnoreCase);
    public bool IsVisualLume =>
        TargetExeName.Equals("VisuaLumeStation", StringComparison.OrdinalIgnoreCase) ||
        Name.Contains("Visual Lume", StringComparison.OrdinalIgnoreCase) ||
        Name.Contains("VisuaLume", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Reads the user's real pinned Windows 10/11 Taskbar apps in their exact taskbar order
/// (both Win32 .lnk shortcuts and UWP/Microsoft Store/AppsFolder apps) via HKCU Taskband\Favorites
/// and extracts high-DPI transparent icons via IShellItemImageFactory.
/// </summary>
public static class WindowsTaskbarPinsService
{
    private const string TaskbandRegPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband";
    private const string AppsFolderPrefix = "::{4234d49b-0245-4df3-b780-3893943456e1}\\";

    private static readonly Guid IID_IShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    private static readonly Guid CLSID_ShellLink = new("00021401-0000-0000-C000-000000000046");

    private static int _lastChangesStamp = int.MinValue;
    private static List<TaskbarPinnedApp> _cachedPins = new();

    public static List<TaskbarPinnedApp> GetPinnedApps(bool forceReload = false)
    {
        int currentStamp = ReadFavoritesChangesStamp();
        if (!forceReload && _cachedPins.Count > 0 && currentStamp == _lastChangesStamp)
            return _cachedPins;

        var result = new List<TaskbarPinnedApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Primary source: Taskband\Favorites (preserves exact taskbar order + includes UWP/Store/Explorer apps)
        foreach (var pidl in ReadTaskbandPidls())
        {
            var app = ResolveFromPidl(pidl);
            if (app != null && seen.Add(NormalizeKey(app)))
                result.Add(app);
        }

        // 2. Fallback / supplement: User Pinned\TaskBar\*.lnk
        try
        {
            string pinnedDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");

            if (Directory.Exists(pinnedDir))
            {
                foreach (var lnk in Directory.EnumerateFiles(pinnedDir, "*.lnk"))
                {
                    var app = ResolveFromPath(lnk);
                    if (app != null && seen.Add(NormalizeKey(app)))
                        result.Add(app);
                }
            }
        }
        catch { }

        _cachedPins = result;
        _lastChangesStamp = currentStamp;
        return result;
    }

    public static void Launch(TaskbarPinnedApp app)
    {
        try
        {
            if (app.IsAppsFolder)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = app.LaunchTarget,
                    UseShellExecute = true
                });
            }
            else if (!string.IsNullOrWhiteSpace(app.LaunchTarget))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = app.LaunchTarget,
                    UseShellExecute = true
                });
            }
        }
        catch { }
    }

    private static string NormalizeKey(TaskbarPinnedApp app)
    {
        if (!string.IsNullOrWhiteSpace(app.Aumid)) return "aumid:" + app.Aumid;
        if (!string.IsNullOrWhiteSpace(app.TargetExeName)) return "exe:" + app.TargetExeName;
        if (!string.IsNullOrWhiteSpace(app.LaunchTarget)) return "path:" + app.LaunchTarget;
        return "name:" + app.Name;
    }

    private static int ReadFavoritesChangesStamp()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(TaskbandRegPath);
            if (key?.GetValue("FavoritesChanges") is int val) return val;
        }
        catch { }
        return -1;
    }

    private static List<byte[]> ReadTaskbandPidls()
    {
        var pidls = new List<byte[]>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(TaskbandRegPath);
            if (key?.GetValue("Favorites") is not byte[] data || data.Length < 6)
                return pidls;

            int pos = 0;
            while (pos < data.Length)
            {
                byte tag = data[pos];
                if (tag == 0xFF) break;
                pos++;
                if (pos + 4 > data.Length) break;

                int len = BitConverter.ToInt32(data, pos);
                pos += 4;
                if (len <= 0 || pos + len > data.Length) break;

                if (tag == 0x00)
                {
                    var buf = new byte[len];
                    Buffer.BlockCopy(data, pos, buf, 0, len);
                    pidls.Add(buf);
                }

                pos += len;
            }
        }
        catch { }
        return pidls;
    }

    private static TaskbarPinnedApp? ResolveFromPidl(byte[] pidlBytes)
    {
        IntPtr pidlPtr = Marshal.AllocCoTaskMem(pidlBytes.Length);
        IShellItem? item = null;
        try
        {
            Marshal.Copy(pidlBytes, 0, pidlPtr, pidlBytes.Length);
            Guid iid = IID_IShellItem;
            int hr = SHCreateItemFromIDList(pidlPtr, ref iid, out item);
            if (hr != 0 || item == null) return null;

            return ExtractFromShellItem(item);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (item != null) Marshal.ReleaseComObject(item);
            Marshal.FreeCoTaskMem(pidlPtr);
        }
    }

    private static TaskbarPinnedApp? ResolveFromPath(string filePath)
    {
        IShellItem? item = null;
        try
        {
            Guid iid = IID_IShellItem;
            int hr = SHCreateItemFromParsingName(filePath, IntPtr.Zero, ref iid, out item);
            if (hr != 0 || item == null) return null;

            return ExtractFromShellItem(item, fallbackPath: filePath);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (item != null) Marshal.ReleaseComObject(item);
        }
    }

    private static TaskbarPinnedApp? ExtractFromShellItem(IShellItem item, string? fallbackPath = null)
    {
        string displayName = GetDisplayNameSafe(item, SIGDN.SIGDN_NORMALDISPLAY);
        string parsingName = GetDisplayNameSafe(item, SIGDN.SIGDN_DESKTOPABSOLUTEPARSING);
        if (string.IsNullOrWhiteSpace(parsingName))
            parsingName = GetDisplayNameSafe(item, SIGDN.SIGDN_FILESYSPATH);
        if (string.IsNullOrWhiteSpace(parsingName))
            parsingName = fallbackPath ?? string.Empty;

        if (string.IsNullOrWhiteSpace(displayName) && !string.IsNullOrWhiteSpace(parsingName))
            displayName = Path.GetFileNameWithoutExtension(parsingName);

        if (string.IsNullOrWhiteSpace(displayName) && string.IsNullOrWhiteSpace(parsingName))
            return null;

        bool isAppsFolder = false;
        string launchTarget = parsingName;
        string aumid = string.Empty;
        string targetExeName = string.Empty;

        if (parsingName.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            isAppsFolder = true;
            aumid = parsingName[AppsFolderPrefix.Length..];
            launchTarget = "shell:AppsFolder\\" + aumid;
            targetExeName = GuessExeFromAumid(aumid);
        }
        else if (parsingName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(parsingName))
        {
            string resolved = ResolveLnkTargetPath(parsingName);
            if (!string.IsNullOrWhiteSpace(resolved))
                targetExeName = Path.GetFileNameWithoutExtension(resolved);
        }
        else if (parsingName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            targetExeName = Path.GetFileNameWithoutExtension(parsingName);
        }

        ImageSource? icon = ExtractShellItemIcon(item, 64);

        return new TaskbarPinnedApp
        {
            Name = displayName,
            LaunchTarget = launchTarget,
            IsAppsFolder = isAppsFolder,
            Aumid = aumid,
            TargetExeName = targetExeName,
            Icon = icon
        };
    }

    private static string GuessExeFromAumid(string aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return string.Empty;
        if (aumid.Contains("Windows.Explorer", StringComparison.OrdinalIgnoreCase)) return "explorer";
        if (aumid.Contains("WindowsTerminal", StringComparison.OrdinalIgnoreCase)) return "WindowsTerminal";
        if (aumid.Contains("WindowsStore", StringComparison.OrdinalIgnoreCase)) return "WinStore.App";
        if (aumid.Contains("MSEdge", StringComparison.OrdinalIgnoreCase)) return "msedge";
        if (aumid.Contains("Chrome", StringComparison.OrdinalIgnoreCase)) return "chrome";

        if (aumid.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return Path.GetFileNameWithoutExtension(aumid);

        int lastSlash = aumid.LastIndexOf('\\');
        if (lastSlash >= 0 && lastSlash + 1 < aumid.Length)
        {
            string tail = aumid[(lastSlash + 1)..];
            if (tail.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return Path.GetFileNameWithoutExtension(tail);
        }
        return string.Empty;
    }

    private static string ResolveLnkTargetPath(string lnkPath)
    {
        object? linkObj = null;
        try
        {
            var type = Type.GetTypeFromCLSID(CLSID_ShellLink);
            if (type == null) return string.Empty;
            linkObj = Activator.CreateInstance(type);
            if (linkObj is not IPersistFile persist || linkObj is not IShellLinkW link)
                return string.Empty;

            persist.Load(lnkPath, 0);
            var sb = new StringBuilder(520);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            return sb.ToString();
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (linkObj != null) Marshal.ReleaseComObject(linkObj);
        }
    }

    private static string GetDisplayNameSafe(IShellItem item, SIGDN sigdn)
    {
        IntPtr psz = IntPtr.Zero;
        try
        {
            if (item.GetDisplayName(sigdn, out psz) == 0 && psz != IntPtr.Zero)
                return Marshal.PtrToStringUni(psz) ?? string.Empty;
        }
        catch { }
        finally
        {
            if (psz != IntPtr.Zero) Marshal.FreeCoTaskMem(psz);
        }
        return string.Empty;
    }

    private static ImageSource? ExtractShellItemIcon(IShellItem item, int size)
    {
        if (item is not IShellItemImageFactory factory) return null;

        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            var sz = new SIZE { cx = size, cy = size };
            int hr = factory.GetImage(sz, SIIGBF.SIIGBF_ICONONLY | SIIGBF.SIIGBF_BIGGERSIZEOK, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
                hr = factory.GetImage(sz, SIIGBF.SIIGBF_RESIZETOFIT | SIIGBF.SIIGBF_BIGGERSIZEOK, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
                return null;

            return HBitmapToTransparentBitmapSource(hBitmap);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
        }
    }

    private static BitmapSource? HBitmapToTransparentBitmapSource(IntPtr hBitmap)
    {
        if (GetObject(hBitmap, Marshal.SizeOf<BITMAP>(), out BITMAP bm) == 0)
            return null;

        int w = bm.bmWidth;
        int h = Math.Abs(bm.bmHeight);
        if (w <= 0 || h <= 0) return null;

        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0 // BI_RGB
            }
        };

        byte[] pixels = new byte[w * h * 4];
        IntPtr hdc = GetDC(IntPtr.Zero);
        try
        {
            int lines = GetDIBits(hdc, hBitmap, 0, (uint)h, pixels, ref bmi, 0);
            if (lines == 0) return null;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, hdc);
        }

        bool hasAlpha = false;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
            {
                hasAlpha = true;
                break;
            }
        }

        if (!hasAlpha)
        {
            for (int i = 3; i < pixels.Length; i += 4)
                pixels[i] = 255;
        }

        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
        bmp.Freeze();
        return bmp;
    }

    public static ImageSource? ExtractIconFromPath(string path, int size = 64)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        IShellItem? item = null;
        try
        {
            Guid iid = IID_IShellItem;
            int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item);
            if (hr != 0 || item == null) return null;
            return ExtractShellItemIcon(item, size);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (item != null) Marshal.ReleaseComObject(item);
        }
    }

    // --- Shell COM & GDI Interop ---
    private enum SIGDN : uint
    {
        SIGDN_NORMALDISPLAY = 0x00000000,
        SIGDN_DESKTOPABSOLUTEPARSING = 0x80028000,
        SIGDN_FILESYSPATH = 0x80058000
    }

    [Flags]
    private enum SIIGBF : uint
    {
        SIIGBF_RESIZETOFIT = 0x00,
        SIIGBF_BIGGERSIZEOK = 0x01,
        SIIGBF_ICONONLY = 0x04
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx; public int cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        [PreserveSig] int GetDisplayName(SIGDN sigdnName, out IntPtr ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
    }

    [DllImport("shell32.dll", PreserveSig = true)]
    private static extern int SHCreateItemFromIDList(IntPtr pidl, ref Guid riid, out IShellItem ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItem ppv);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr hgdiobj, int cbBuffer, out BITMAP lpvObject);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, byte[] lpvBits, ref BITMAPINFO lpbi, uint uUsage);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
}

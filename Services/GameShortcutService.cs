using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VisuaLumeStation.Models;

namespace VisuaLumeStation.Services;

/// <summary>
/// Imports, caches icons for, and launches game shortcuts (.lnk, .url from Steam/Epic, .exe, etc.)
/// dropped into the Desktop Games Shelf widget.
/// </summary>
public static class GameShortcutService
{
    private static string ShortcutsVaultDir => Path.Combine(
        AppConfig.AppDataDirectory,
        "game-shortcuts");

    public static GameShortcutItem? ImportDroppedFile(string sourcePath, bool moveFromDesktopToRecycleBin)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) return null;
        bool isFile = File.Exists(sourcePath);
        bool isDir = Directory.Exists(sourcePath);
        if (!isFile && !isDir) return null;

        string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        string displayName = isDir
            ? new DirectoryInfo(sourcePath).Name
            : Path.GetFileNameWithoutExtension(sourcePath);

        if (string.IsNullOrWhiteSpace(displayName))
            displayName = Path.GetFileName(sourcePath);

        string id = Guid.NewGuid().ToString("N")[..10];
        string launchPath = sourcePath;
        string iconPath = sourcePath;
        int iconIndex = 0;

        try
        {
            Directory.CreateDirectory(ShortcutsVaultDir);

            if (ext is ".lnk" or ".url")
            {
                // Preserve a local copy inside %LOCALAPPDATA% so the shortcut still works
                // even if the user later cleans up or moves the original desktop shortcut.
                string vaultCopy = Path.Combine(ShortcutsVaultDir, $"{id}{ext}");
                File.Copy(sourcePath, vaultCopy, overwrite: true);
                launchPath = vaultCopy;
                iconPath = vaultCopy;

                if (ext == ".url")
                {
                    var (urlIcon, urlIdx) = ParseUrlIconMetadata(sourcePath);
                    if (!string.IsNullOrWhiteSpace(urlIcon) && File.Exists(urlIcon))
                    {
                        iconPath = urlIcon;
                        iconIndex = urlIdx;
                    }
                }

                if (moveFromDesktopToRecycleBin && IsInsideDesktopFolder(sourcePath))
                {
                    TrySendToRecycleBin(sourcePath);
                }
            }
        }
        catch { }

        return new GameShortcutItem
        {
            Id = id,
            DisplayName = displayName.Trim(),
            LaunchPath = launchPath,
            OriginalPath = sourcePath,
            IconPath = iconPath,
            IconIndex = iconIndex
        };
    }

    public static void Launch(GameShortcutItem item)
    {
        try
        {
            string target = File.Exists(item.LaunchPath) || Directory.Exists(item.LaunchPath)
                ? item.LaunchPath
                : item.OriginalPath;

            if (string.IsNullOrWhiteSpace(target)) return;

            string ext = Path.GetExtension(target).ToLowerInvariant();
            if (ext == ".url" && File.Exists(target))
            {
                string? url = ParseUrlTarget(target);
                if (!string.IsNullOrWhiteSpace(url))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = url,
                        UseShellExecute = true
                    });
                    return;
                }
            }

            string? workDir = File.Exists(target) ? Path.GetDirectoryName(target) : null;
            Process.Start(new ProcessStartInfo
            {
                FileName = target,
                WorkingDirectory = workDir ?? string.Empty,
                UseShellExecute = true
            });
        }
        catch { }
    }

    public static void OpenLocation(GameShortcutItem item)
    {
        try
        {
            string target = File.Exists(item.OriginalPath) || Directory.Exists(item.OriginalPath)
                ? item.OriginalPath
                : item.LaunchPath;

            if (string.IsNullOrWhiteSpace(target)) return;

            if (Directory.Exists(target))
            {
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{target}\"", UseShellExecute = true });
            }
            else if (File.Exists(target))
            {
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"/select,\"{target}\"", UseShellExecute = true });
            }
        }
        catch { }
    }

    public static void CleanupVaultCopy(GameShortcutItem item)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(item.LaunchPath) &&
                item.LaunchPath.StartsWith(ShortcutsVaultDir, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(item.LaunchPath))
            {
                File.Delete(item.LaunchPath);
            }
        }
        catch { }
    }

    public static ImageSource? LoadTransparentIcon(GameShortcutItem item, int size = 64)
    {
        // 1. If we have an explicit .ico / .exe / .dll icon from a .url (Steam/Epic), try direct extraction first
        if (!string.IsNullOrWhiteSpace(item.IconPath) && File.Exists(item.IconPath))
        {
            string ext = Path.GetExtension(item.IconPath).ToLowerInvariant();
            if (ext == ".ico")
            {
                var icoBmp = LoadIcoFile(item.IconPath, size);
                if (icoBmp != null) return icoBmp;
            }

            if (item.IconIndex != 0 || ext is ".exe" or ".dll" or ".ico")
            {
                var extracted = ExtractIconByIndex(item.IconPath, item.IconIndex, size);
                if (extracted != null) return extracted;
            }

            var shellBmp = WindowsTaskbarPinsService.ExtractIconFromPath(item.IconPath, size);
            if (shellBmp != null) return shellBmp;
        }

        // 2. Try LaunchPath via IShellItemImageFactory (transparent alpha preserved)
        if (!string.IsNullOrWhiteSpace(item.LaunchPath) && (File.Exists(item.LaunchPath) || Directory.Exists(item.LaunchPath)))
        {
            var shellBmp = WindowsTaskbarPinsService.ExtractIconFromPath(item.LaunchPath, size);
            if (shellBmp != null) return shellBmp;
        }

        // 3. Fallback to OriginalPath
        if (!string.IsNullOrWhiteSpace(item.OriginalPath) && (File.Exists(item.OriginalPath) || Directory.Exists(item.OriginalPath)))
        {
            var shellBmp = WindowsTaskbarPinsService.ExtractIconFromPath(item.OriginalPath, size);
            if (shellBmp != null) return shellBmp;
        }

        return null;
    }

    private static (string IconFile, int IconIndex) ParseUrlIconMetadata(string urlFilePath)
    {
        string iconFile = string.Empty;
        int iconIndex = 0;
        try
        {
            foreach (var rawLine in File.ReadAllLines(urlFilePath))
            {
                var line = rawLine.Trim();
                if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                {
                    iconFile = Environment.ExpandEnvironmentVariables(line["IconFile=".Length..].Trim().Trim('"'));
                }
                else if (line.StartsWith("IconIndex=", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(line["IconIndex=".Length..].Trim(), out iconIndex);
                }
            }
        }
        catch { }
        return (iconFile, iconIndex);
    }

    private static string? ParseUrlTarget(string urlFilePath)
    {
        try
        {
            foreach (var rawLine in File.ReadAllLines(urlFilePath))
            {
                var line = rawLine.Trim();
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                    return line["URL=".Length..].Trim();
            }
        }
        catch { }
        return null;
    }

    private static ImageSource? LoadIcoFile(string icoPath, int size)
    {
        try
        {
            using var stream = File.OpenRead(icoPath);
            var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var best = decoder.Frames
                .OrderByDescending(f => f.PixelWidth >= size ? 1 : 0)
                .ThenBy(f => Math.Abs(f.PixelWidth - size))
                .FirstOrDefault();
            if (best != null)
            {
                best.Freeze();
                return best;
            }
        }
        catch { }
        return null;
    }

    private static ImageSource? ExtractIconByIndex(string filePath, int iconIndex, int size)
    {
        IntPtr[] large = new IntPtr[1];
        try
        {
            uint count = ExtractIconEx(filePath, iconIndex, large, null, 1);
            if (count == 0 || large[0] == IntPtr.Zero) return null;

            var src = Imaging.CreateBitmapSourceFromHIcon(
                large[0],
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(size, size));
            src.Freeze();
            return src;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (large[0] != IntPtr.Zero) DestroyIcon(large[0]);
        }
    }

    private static bool IsInsideDesktopFolder(string filePath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (string.IsNullOrWhiteSpace(dir)) return false;

            string userDesktop = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            string commonDesktop = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));

            return dir.Equals(userDesktop, StringComparison.OrdinalIgnoreCase) ||
                   dir.Equals(commonDesktop, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static void TrySendToRecycleBin(string path)
    {
        try
        {
            var op = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = path + "\0\0",
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI
            };
            SHFileOperation(ref op);
        }
        catch { }
    }

    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, uint nIcons);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
}

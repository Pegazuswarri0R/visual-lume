using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Threading;
using VisuaLumeStation.Models;
using VisuaLumeStation.Native;
using VisuaLumeStation.Windows;

namespace VisuaLumeStation.Services;

public sealed class WallpaperService : IDisposable
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp"
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".webm", ".mkv", ".mov"
    };

    private readonly ConfigService _configService;
    private readonly LocalMediaServer _mediaServer;
    private readonly DispatcherTimer _slideshowTimer;
    private readonly DispatcherTimer _fullscreenTimer;
    private DesktopWallpaperWindow? _videoWindow;
    private List<WallpaperItem> _cachedItems = new();
    private bool _videoPausedByFullscreen;
    private bool _hibernated;

    public event Action<RgbColor, RgbColor>? AmbientColorsUpdated;
    public event Action<string, string>? ActiveWallpaperChanged;

    public WallpaperService(ConfigService configService, LocalMediaServer mediaServer)
    {
        _configService = configService;
        _mediaServer = mediaServer;

        _slideshowTimer = new DispatcherTimer();
        _slideshowTimer.Tick += (_, _) => NextSlideshowItem();
        ConfigureSlideshowTimer();

        _fullscreenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _fullscreenTimer.Tick += (_, _) => CheckFullscreenAutoPause();
        _fullscreenTimer.Start();
    }

    public List<WallpaperItem> ScanUserFolder()
    {
        var cfg = _configService.Config;
        var list = new List<WallpaperItem>();

        if (string.IsNullOrWhiteSpace(cfg.WallpaperFolder) || !Directory.Exists(cfg.WallpaperFolder))
        {
            _cachedItems = list;
            return list;
        }

        var option = cfg.IncludeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(cfg.WallpaperFolder, "*.*", option);
        }
        catch
        {
            files = Array.Empty<string>();
        }

        var registerList = new List<(string Id, string FullPath)>();

        foreach (var file in files)
        {
            var ext = Path.GetExtension(file);
            bool isImg = ImageExtensions.Contains(ext);
            bool isVid = VideoExtensions.Contains(ext);
            if (!isImg && !isVid) continue;

            try
            {
                var info = new FileInfo(file);
                var rel = Path.GetRelativePath(cfg.WallpaperFolder, file).Replace('\\', '/');
                var id = ComputeShortId(file);
                registerList.Add((id, file));

                list.Add(new WallpaperItem
                {
                    Id = id,
                    Name = Path.GetFileNameWithoutExtension(file),
                    FullPath = file,
                    RelativePath = rel,
                    Url = _mediaServer.GetMediaUrl(id),
                    ThumbUrl = _mediaServer.GetThumbUrl(id),
                    Type = isVid ? "video" : "image",
                    Extension = ext.TrimStart('.').ToUpperInvariant(),
                    SizeBytes = info.Length,
                    SizeFormatted = FormatSize(info.Length),
                    LastModified = info.LastWriteTime
                });
            }
            catch { }
        }

        _mediaServer.RegisterFiles(registerList);

        list.Sort((a, b) =>
        {
            int t = string.Compare(b.Type, a.Type, StringComparison.Ordinal);
            if (t != 0) return t;
            return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        _cachedItems = list;
        return list;
    }

    public string? PickWallpaperFolder()
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Escolha a pasta com os seus papéis de parede (imagens ou vídeos .mp4)",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };

        var current = _configService.Config.WallpaperFolder;
        if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current))
            dialog.SelectedPath = current;

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            _configService.Update(c => c.WallpaperFolder = dialog.SelectedPath);
            return dialog.SelectedPath;
        }
        return null;
    }

    public async Task<bool> ApplyWallpaperAsync(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
            return false;

        var ext = Path.GetExtension(fullPath);
        if (VideoExtensions.Contains(ext))
            return await ApplyVideoWallpaperAsync(fullPath);

        if (ImageExtensions.Contains(ext))
            return await ApplyStaticWallpaperAsync(fullPath);

        return false;
    }

    private async Task<bool> ApplyStaticWallpaperAsync(string fullPath)
    {
        StopVideoWallpaper();

        bool ok = Win32Interop.SetStaticWallpaper(fullPath);
        if (ok)
        {
            _configService.Update(c =>
            {
                c.ActiveWallpaperPath = fullPath;
                c.ActiveWallpaperType = "image";
            });

            if (_configService.Config.SyncLockScreen)
                await TrySetLockScreenAsync(fullPath);

            ExtractStaticImageAmbientColors(fullPath);
            ActiveWallpaperChanged?.Invoke(fullPath, "image");
        }
        return ok;
    }

    private async Task<bool> ApplyVideoWallpaperAsync(string fullPath)
    {
        var cfg = _configService.Config;
        var id = ComputeShortId(fullPath);
        string videoUrl = _mediaServer.RegisterSingle(id, fullPath);

        await System.Windows.Application.Current.Dispatcher.InvokeAsync(async () =>
        {
            if (_videoWindow == null)
            {
                _videoWindow = new DesktopWallpaperWindow();
                _videoWindow.AmbientColorDetected += (c1, c2) => AmbientColorsUpdated?.Invoke(c1, c2);
                _videoWindow.Show();
                _videoWindow.AttachToDesktop();
            }

            await _videoWindow.LoadVideoAsync(videoUrl, cfg);
        });

        _configService.Update(c =>
        {
            c.ActiveWallpaperPath = fullPath;
            c.ActiveWallpaperType = "video";
        });

        ActiveWallpaperChanged?.Invoke(fullPath, "video");
        return true;
    }

    public async Task RefreshVideoSettingsAsync()
    {
        if (_videoWindow == null) return;
        await _videoWindow.ApplyPlaybackSettingsAsync(_configService.Config);
    }

    public void SetHibernated(bool hibernated)
    {
        _hibernated = hibernated;
        if (_videoWindow != null)
        {
            _ = _videoWindow.SetPausedAsync(hibernated);
        }
        if (hibernated)
            _slideshowTimer.Stop();
        else
            ConfigureSlideshowTimer();
    }

    public void StopVideoWallpaper()
    {
        if (_videoWindow == null) return;
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            try { _videoWindow?.Close(); } catch { }
            _videoWindow = null;
        });
        _videoPausedByFullscreen = false;
    }

    public void RestoreActiveOnStartup()
    {
        var cfg = _configService.Config;
        if (cfg.ActiveWallpaperType == "video" && !string.IsNullOrWhiteSpace(cfg.ActiveWallpaperPath) && File.Exists(cfg.ActiveWallpaperPath))
        {
            _ = ApplyVideoWallpaperAsync(cfg.ActiveWallpaperPath);
        }
    }

    public bool RestoreOriginalWindowsWallpaper()
    {
        StopVideoWallpaper();
        var orig = _configService.Config.OriginalWindowsWallpaper;
        bool ok = false;
        if (!string.IsNullOrWhiteSpace(orig) && File.Exists(orig))
            ok = Win32Interop.SetStaticWallpaper(orig);

        _configService.Update(c =>
        {
            c.ActiveWallpaperPath = orig;
            c.ActiveWallpaperType = "none";
            c.SlideshowEnabled = false;
        });
        ConfigureSlideshowTimer();
        ActiveWallpaperChanged?.Invoke(orig, "none");
        return ok;
    }

    public void ConfigureSlideshowTimer()
    {
        var cfg = _configService.Config;
        _slideshowTimer.Stop();
        if (!_hibernated && cfg.SlideshowEnabled && cfg.SlideshowIntervalMinutes >= 1)
        {
            _slideshowTimer.Interval = TimeSpan.FromMinutes(Math.Clamp(cfg.SlideshowIntervalMinutes, 1, 1440));
            _slideshowTimer.Start();
        }
    }

    private void NextSlideshowItem()
    {
        if (_hibernated) return;
        if (_cachedItems.Count == 0) ScanUserFolder();
        if (_cachedItems.Count == 0) return;

        int currentIdx = _cachedItems.FindIndex(x =>
            string.Equals(x.FullPath, _configService.Config.ActiveWallpaperPath, StringComparison.OrdinalIgnoreCase));
        int nextIdx = (currentIdx + 1) % _cachedItems.Count;
        _ = ApplyWallpaperAsync(_cachedItems[nextIdx].FullPath);
    }

    private void CheckFullscreenAutoPause()
    {
        if (_hibernated || _videoWindow == null || !_configService.Config.PauseVideoOnFullscreen) return;

        bool isFs = Win32Interop.IsForegroundFullscreen();
        if (isFs && !_videoPausedByFullscreen)
        {
            _videoPausedByFullscreen = true;
            _ = _videoWindow.SetPausedAsync(true);
        }
        else if (!isFs && _videoPausedByFullscreen)
        {
            _videoPausedByFullscreen = false;
            _ = _videoWindow.SetPausedAsync(false);
        }
    }

    private void ExtractStaticImageAmbientColors(string imagePath)
    {
        Task.Run(() =>
        {
            try
            {
                using var bmp = new System.Drawing.Bitmap(imagePath);
                using var small = new System.Drawing.Bitmap(bmp, new System.Drawing.Size(24, 14));
                long r1 = 0, g1 = 0, b1 = 0, c1 = 0;
                long r2 = 0, g2 = 0, b2 = 0, c2 = 0;

                for (int y = 0; y < small.Height; y++)
                {
                    for (int x = 0; x < small.Width; x++)
                    {
                        var px = small.GetPixel(x, y);
                        if (x < small.Width / 2) { r1 += px.R; g1 += px.G; b1 += px.B; c1++; }
                        else { r2 += px.R; g2 += px.G; b2 += px.B; c2++; }
                    }
                }

                if (c1 > 0 && c2 > 0)
                {
                    AmbientColorsUpdated?.Invoke(
                        new RgbColor((byte)(r1 / c1), (byte)(g1 / c1), (byte)(b1 / c1)),
                        new RgbColor((byte)(r2 / c2), (byte)(g2 / c2), (byte)(b2 / c2)));
                }
            }
            catch { }
        });
    }

    private static async Task TrySetLockScreenAsync(string imagePath)
    {
        try
        {
            var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(imagePath);
            await global::Windows.System.UserProfile.LockScreen.SetImageFileAsync(file);
        }
        catch { }
    }

    private static string ComputeShortId(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToLowerInvariant()));
        return Convert.ToHexString(hash)[..12].ToLowerInvariant();
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024 * 1024):0.0} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / (1024.0 * 1024):0.0} MB";
        if (bytes >= 1024L) return $"{bytes / 1024.0:0} KB";
        return $"{bytes} B";
    }

    public void Dispose()
    {
        _slideshowTimer.Stop();
        _fullscreenTimer.Stop();
        StopVideoWallpaper();
    }
}

using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace VisuaLumeStation.Services;

/// <summary>
/// Loopback-only (127.0.0.1) zero-admin local HTTP server for wallpaper previews,
/// Shell thumbnails (MP4/MKV/JPG/PNG/WebP), and HTTP 206 Partial Content video streaming.
/// Only serves opaque file IDs registered from the user's chosen wallpaper folder.
/// </summary>
public sealed class LocalMediaServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, string> _filesById = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte[]> _thumbCache = new(StringComparer.OrdinalIgnoreCase);

    public int Port { get; }
    public string BaseUrl => $"http://127.0.0.1:{Port}";

    public LocalMediaServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    public void RegisterFiles(IEnumerable<(string Id, string FullPath)> entries)
    {
        _filesById.Clear();
        foreach (var (id, path) in entries)
        {
            _filesById[id] = path;
        }
    }

    public string RegisterSingle(string id, string fullPath)
    {
        _filesById[id] = fullPath;
        return $"{BaseUrl}/media/{id}";
    }

    public string GetMediaUrl(string id) => $"{BaseUrl}/media/{id}";
    public string GetThumbUrl(string id) => $"{BaseUrl}/thumb/{id}";

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(50, ct).ContinueWith(_ => { });
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                using var stream = client.GetStream();
                stream.ReadTimeout = 5000;
                stream.WriteTimeout = 10000;

                var headerBytes = new byte[4096];
                int totalRead = 0;
                while (totalRead < headerBytes.Length)
                {
                    int r = await stream.ReadAsync(headerBytes.AsMemory(totalRead, headerBytes.Length - totalRead), ct);
                    if (r <= 0) return;
                    totalRead += r;
                    if (ContainsDoubleCrlf(headerBytes, totalRead)) break;
                }

                string reqText = Encoding.ASCII.GetString(headerBytes, 0, totalRead);
                var lines = reqText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0) return;

                var reqParts = lines[0].Split(' ');
                if (reqParts.Length < 2) return;
                string method = reqParts[0].ToUpperInvariant();
                if (method is not ("GET" or "HEAD"))
                {
                    await WriteStatusAsync(stream, "405 Method Not Allowed", ct);
                    return;
                }

                string rawPath = reqParts[1].Split('?')[0];
                string? rangeHeader = null;
                for (int i = 1; i < lines.Length; i++)
                {
                    if (lines[i].StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                    {
                        rangeHeader = lines[i][6..].Trim();
                        break;
                    }
                }

                if (rawPath.StartsWith("/thumb/", StringComparison.OrdinalIgnoreCase))
                {
                    string id = Uri.UnescapeDataString(rawPath[7..]);
                    await ServeThumbnailAsync(stream, id, method == "HEAD", ct);
                }
                else if (rawPath.StartsWith("/media/", StringComparison.OrdinalIgnoreCase))
                {
                    string id = Uri.UnescapeDataString(rawPath[7..]);
                    await ServeMediaFileAsync(stream, id, rangeHeader, method == "HEAD", ct);
                }
                else
                {
                    await WriteStatusAsync(stream, "404 Not Found", ct);
                }
            }
            catch
            {
                // Client disconnected mid-stream (normal during video seeking)
            }
        }
    }

    private async Task ServeThumbnailAsync(NetworkStream stream, string id, bool headOnly, CancellationToken ct)
    {
        if (!_filesById.TryGetValue(id, out var fullPath) || !File.Exists(fullPath))
        {
            await WriteStatusAsync(stream, "404 Not Found", ct);
            return;
        }

        byte[]? jpeg = _thumbCache.GetOrAdd(id, _ => ExtractThumbnailJpeg(fullPath));
        if (jpeg == null || jpeg.Length == 0)
        {
            // Fallback: serve original image bytes directly if it's an image
            var ext = Path.GetExtension(fullPath).ToLowerInvariant();
            if (ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp")
            {
                await ServeMediaFileAsync(stream, id, null, headOnly, ct);
                return;
            }
            await WriteStatusAsync(stream, "404 Not Found", ct);
            return;
        }

        var hdr = $"HTTP/1.1 200 OK\r\n" +
                  $"Content-Type: image/jpeg\r\n" +
                  $"Content-Length: {jpeg.Length}\r\n" +
                  $"Cache-Control: public, max-age=3600\r\n" +
                  $"Access-Control-Allow-Origin: *\r\n" +
                  $"Connection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(hdr), ct);
        if (!headOnly)
            await stream.WriteAsync(jpeg, ct);
    }

    private async Task ServeMediaFileAsync(NetworkStream stream, string id, string? rangeHeader, bool headOnly, CancellationToken ct)
    {
        if (!_filesById.TryGetValue(id, out var fullPath) || !File.Exists(fullPath))
        {
            await WriteStatusAsync(stream, "404 Not Found", ct);
            return;
        }

        var fi = new FileInfo(fullPath);
        long fileLen = fi.Length;
        string contentType = GetMimeType(fi.Extension);

        long start = 0;
        long end = fileLen - 1;
        bool isPartial = false;

        if (!string.IsNullOrEmpty(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            var rangeSpec = rangeHeader[6..].Split(',')[0].Trim();
            var dashIdx = rangeSpec.IndexOf('-');
            if (dashIdx >= 0)
            {
                string startStr = rangeSpec[..dashIdx].Trim();
                string endStr = rangeSpec[(dashIdx + 1)..].Trim();

                if (string.IsNullOrEmpty(startStr) && long.TryParse(endStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out long suffix))
                {
                    start = Math.Max(0, fileLen - suffix);
                    end = fileLen - 1;
                    isPartial = true;
                }
                else if (long.TryParse(startStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out long s))
                {
                    start = Math.Clamp(s, 0, Math.Max(0, fileLen - 1));
                    if (!string.IsNullOrEmpty(endStr) && long.TryParse(endStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out long e))
                        end = Math.Clamp(e, start, fileLen - 1);
                    else
                        end = fileLen - 1;
                    isPartial = true;
                }
            }
        }

        long contentLen = Math.Max(0, end - start + 1);
        var sb = new StringBuilder();
        sb.Append(isPartial ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
        sb.Append($"Content-Type: {contentType}\r\n");
        sb.Append("Accept-Ranges: bytes\r\n");
        if (isPartial) sb.Append($"Content-Range: bytes {start}-{end}/{fileLen}\r\n");
        sb.Append($"Content-Length: {contentLen}\r\n");
        sb.Append("Access-Control-Allow-Origin: *\r\n");
        sb.Append("Connection: close\r\n\r\n");

        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct);
        if (headOnly || contentLen == 0) return;

        await using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, useAsync: true);
        fs.Seek(start, SeekOrigin.Begin);
        var buf = new byte[65536];
        long remaining = contentLen;
        while (remaining > 0 && !ct.IsCancellationRequested)
        {
            int toRead = (int)Math.Min(buf.Length, remaining);
            int read = await fs.ReadAsync(buf.AsMemory(0, toRead), ct);
            if (read <= 0) break;
            await stream.WriteAsync(buf.AsMemory(0, read), ct);
            remaining -= read;
        }
    }

    private static async Task WriteStatusAsync(NetworkStream stream, string status, CancellationToken ct)
    {
        var bytes = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(bytes, ct);
    }

    private static bool ContainsDoubleCrlf(byte[] buf, int len)
    {
        for (int i = 0; i <= len - 4; i++)
        {
            if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10)
                return true;
        }
        return false;
    }

    private static string GetMimeType(string ext) => ext.ToLowerInvariant() switch
    {
        ".mp4" => "video/mp4",
        ".webm" => "video/webm",
        ".mkv" => "video/x-matroska",
        ".mov" => "video/quicktime",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        _ => "application/octet-stream"
    };

    /// <summary>
    /// Uses native Windows Shell (IShellItemImageFactory) to extract real video/image thumbnails
    /// on an STA thread — works for .mp4, .mkv, .webm, .jpg, .png, .webp without Admin!
    /// </summary>
    private static byte[] ExtractThumbnailJpeg(string fullPath)
    {
        byte[] result = Array.Empty<byte>();
        var done = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                result = ExtractShellThumbOnSta(fullPath, 400, 225);
            }
            catch
            {
                result = Array.Empty<byte>();
            }
            finally
            {
                done.Set();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        done.Wait(3500);

        if (result.Length > 0) return result;

        // GDI+ fallback for standard images
        try
        {
            var ext = Path.GetExtension(fullPath).ToLowerInvariant();
            if (ext is ".jpg" or ".jpeg" or ".png" or ".bmp")
            {
                using var src = Image.FromFile(fullPath);
                int w = 400;
                int h = Math.Max(1, (int)(src.Height * (400.0 / Math.Max(1, src.Width))));
                using var thumb = new Bitmap(w, h);
                using var g = Graphics.FromImage(thumb);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(src, 0, 0, w, h);
                using var ms = new MemoryStream();
                thumb.Save(ms, ImageFormat.Jpeg);
                return ms.ToArray();
            }
        }
        catch { }

        return Array.Empty<byte>();
    }

    private static byte[] ExtractShellThumbOnSta(string fullPath, int width, int height)
    {
        Guid shellItemGuid = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        int hr = SHCreateItemFromParsingName(fullPath, IntPtr.Zero, ref shellItemGuid, out var shellItem);
        if (hr != 0 || shellItem == null) return Array.Empty<byte>();

        try
        {
            var factory = (IShellItemImageFactory)shellItem;
            var size = new SIZE { cx = width, cy = height };
            // SIIGBF_THUMBNAILONLY | SIIGBF_BIGGERSIZEOK = 0x09 (falls back to 0x00 if needed)
            hr = factory.GetImage(size, 0x09, out IntPtr hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
                hr = factory.GetImage(size, 0x00, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero) return Array.Empty<byte>();

            try
            {
                using var bmp = Image.FromHbitmap(hBitmap);
                using var ms = new MemoryStream();
                bmp.Save(ms, ImageFormat.Jpeg);
                return ms.ToArray();
            }
            finally
            {
                DeleteObject(hBitmap);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(shellItem);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx; public int cy; }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, uint flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out object ppv);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        _cts.Dispose();
    }
}

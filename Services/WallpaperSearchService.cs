using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VisuaLumeStation.Services;

public sealed class OnlineWallpaperResult
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Type { get; set; } = "image"; // image | video
    public string Source { get; set; } = string.Empty; // MotionBGs | Wallhaven 4K | Mixkit MP4
    public string Resolution { get; set; } = string.Empty;
    public string ThumbUrl { get; set; } = string.Empty;
    public string PreviewUrl { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string FallbackDownloadUrl { get; set; } = string.Empty;
    public string FileExtension { get; set; } = ".jpg";
}

/// <summary>
/// Strictly user-initiated online search &amp; download engine for static 4K wallpapers (Wallhaven API)
/// and animated 4K/HD .MP4 live wallpapers (MotionBGs.com + Mixkit Free HD Videos).
/// Zero background requests, zero tracking.
/// </summary>
public sealed class WallpaperSearchService : IDisposable
{
    private static readonly Dictionary<string, string> PtToEnMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chuva"] = "rain", ["espaco"] = "space", ["espaço"] = "space", ["natureza"] = "nature",
        ["cidade"] = "city", ["oceano"] = "ocean", ["mar"] = "ocean", ["fogo"] = "fire",
        ["floresta"] = "forest", ["noite"] = "night", ["galaxia"] = "galaxy", ["galáxia"] = "galaxy",
        ["montanha"] = "mountain", ["abstrato"] = "abstract", ["carro"] = "car", ["carros"] = "car",
        ["futurista"] = "futuristic", ["tecnologia"] = "technology", ["praia"] = "beach",
        ["neve"] = "snow", ["universo"] = "universe", ["estrelas"] = "stars", ["nuvens"] = "clouds",
        ["agua"] = "water", ["água"] = "water", ["cachoeira"] = "waterfall", ["paisagem"] = "landscape",
        ["escuro"] = "dark", ["jogos"] = "gaming", ["gamer"] = "gaming", ["foguete"] = "space",
        ["aurora"] = "aurora", ["por do sol"] = "sunset", ["pôr do sol"] = "sunset",
        ["flores"] = "flowers", ["dragao"] = "dragon", ["dragão"] = "dragon", ["lobo"] = "wolf",
        ["guerreiro"] = "warrior", ["espada"] = "sword", ["moto"] = "motorcycle",
        ["fantasia"] = "fantasy", ["paisagens"] = "landscape"
    };

    private static readonly Dictionary<string, string> ThemeFallbackMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["kratos"] = "gaming", ["god"] = "fire", ["samurai"] = "neon", ["ninja"] = "dark",
        ["lofi"] = "night", ["minecraft"] = "forest", ["fallout"] = "futuristic",
        ["starfield"] = "space", ["pokemon"] = "neon", ["pikachu"] = "lightning",
        ["naruto"] = "anime", ["goku"] = "fire", ["dragonball"] = "fire",
        ["zelda"] = "fantasy", ["elden"] = "dark", ["witcher"] = "forest",
        ["spiderman"] = "city", ["batman"] = "night", ["valorant"] = "gaming",
        ["gta"] = "city", ["forza"] = "car", ["drift"] = "car"
    };

    private static readonly Regex MotionBgsCardRegex = new(
        @"<a\b[^>]*title=""([^""]+)""[^>]*href=(?:""(/[^""]+)""|(/[^\s>]+))[^>]*>(?:(?!</a>)[\s\S])*?/media/(\d+)/([^\s""'>]+?)\.jpg(?:(?!</a>)[\s\S])*?(?:<span\s+class=(?:""ttl""|ttl)>([^<]+)</span>)?(?:(?!</a>)[\s\S])*?(?:<span\s+class=(?:""frm""|frm)>([^<]*)</span>)?(?:(?!</a>)[\s\S])*?</a>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly HttpClient _http;
    private readonly HttpClient _downloadHttp;

    public WallpaperSearchService()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(18) };
        ConfigureHeaders(_http);

        var dlHandler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All
        };
        _downloadHttp = new HttpClient(dlHandler) { Timeout = TimeSpan.FromMinutes(5) };
        ConfigureHeaders(_downloadHttp);
    }

    private static void ConfigureHeaders(HttpClient client)
    {
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "Accept",
            "text/html,application/xhtml+xml,application/xml;q=0.9,application/json,*/*;q=0.8");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9,pt-BR;q=0.8");
    }

    public async Task<List<OnlineWallpaperResult>> SearchAsync(string query, string mode)
    {
        query = string.IsNullOrWhiteSpace(query) ? "cyberpunk" : query.Trim();
        string normalizedQuery = TranslateCommonPt(query);

        if (mode == "motionbgs")
            return await SearchMotionBgsAsync(normalizedQuery, query);

        if (mode == "video")
        {
            var mbTask = SearchMotionBgsAsync(normalizedQuery, query);
            var mxTask = SearchMixkitVideosAsync(normalizedQuery, query);
            await Task.WhenAll(mbTask, mxTask);
            return InterleaveResults(mbTask.Result, mxTask.Result, 30);
        }

        if (mode == "image")
            return await SearchWallhavenStaticAsync(normalizedQuery);

        // Mode "all": MotionBGs 4K/HD .MP4 + Wallhaven 4K + Mixkit .MP4
        var motionTask = SearchMotionBgsAsync(normalizedQuery, query);
        var imgTask = SearchWallhavenStaticAsync(normalizedQuery);
        var mixTask = SearchMixkitVideosAsync(normalizedQuery, query);
        await Task.WhenAll(motionTask, imgTask, mixTask);

        return InterleaveResults(motionTask.Result, imgTask.Result, mixTask.Result, 36);
    }

    private static List<OnlineWallpaperResult> InterleaveResults(
        List<OnlineWallpaperResult> primary,
        List<OnlineWallpaperResult> secondary,
        int limit)
    {
        var combined = new List<OnlineWallpaperResult>();
        int max = Math.Max(primary.Count, secondary.Count);
        for (int i = 0; i < max && combined.Count < limit; i++)
        {
            if (i < primary.Count) combined.Add(primary[i]);
            if (combined.Count < limit && i < secondary.Count) combined.Add(secondary[i]);
        }
        return combined;
    }

    private static List<OnlineWallpaperResult> InterleaveResults(
        List<OnlineWallpaperResult> a,
        List<OnlineWallpaperResult> b,
        List<OnlineWallpaperResult> c,
        int limit)
    {
        var combined = new List<OnlineWallpaperResult>();
        int max = Math.Max(a.Count, Math.Max(b.Count, c.Count));
        for (int i = 0; i < max && combined.Count < limit; i++)
        {
            if (i < a.Count) combined.Add(a[i]);
            if (combined.Count < limit && i < b.Count) combined.Add(b[i]);
            if (combined.Count < limit && i < c.Count) combined.Add(c[i]);
        }
        return combined;
    }

    /// <summary>
    /// Searches live 4K/1080p MP4 wallpapers directly on https://motionbgs.com/.
    /// </summary>
    private async Task<List<OnlineWallpaperResult>> SearchMotionBgsAsync(string normalizedQuery, string displayQuery)
    {
        string slug = Regex.Replace(normalizedQuery.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        if (string.IsNullOrEmpty(slug)) slug = "cyberpunk";

        var candidateUrls = new List<string>
        {
            $"https://motionbgs.com/search?q={Uri.EscapeDataString(normalizedQuery)}",
            $"https://motionbgs.com/tag:{Uri.EscapeDataString(slug)}/"
        };

        if (!string.Equals(displayQuery, normalizedQuery, StringComparison.OrdinalIgnoreCase))
            candidateUrls.Insert(1, $"https://motionbgs.com/search?q={Uri.EscapeDataString(displayQuery)}");

        var tokens = slug.Split('-', StringSplitOptions.RemoveEmptyEntries);
        foreach (var tok in tokens)
        {
            if (ThemeFallbackMap.TryGetValue(tok, out var mapped))
                candidateUrls.Add($"https://motionbgs.com/tag:{mapped}/");
        }
        if (tokens.Length > 1)
            candidateUrls.Add($"https://motionbgs.com/search?q={Uri.EscapeDataString(tokens[0])}");

        foreach (var url in candidateUrls.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string html = await FetchHtmlAsync(url);
            if (string.IsNullOrEmpty(html)) continue;

            var parsed = ParseMotionBgsResults(html);
            if (parsed.Count > 0)
                return parsed;
        }

        return new List<OnlineWallpaperResult>();
    }

    private static List<OnlineWallpaperResult> ParseMotionBgsResults(string html)
    {
        var list = new List<OnlineWallpaperResult>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match m in MotionBgsCardRegex.Matches(html))
        {
            string mediaId = m.Groups[4].Value.Trim();
            string fileBase = m.Groups[5].Value.Trim();
            if (string.IsNullOrEmpty(mediaId) || string.IsNullOrEmpty(fileBase)) continue;
            if (!seen.Add(mediaId)) continue;

            string rawTitle = m.Groups[6].Success && !string.IsNullOrWhiteSpace(m.Groups[6].Value)
                ? WebUtility.HtmlDecode(m.Groups[6].Value).Trim()
                : WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            rawTitle = Regex.Replace(rawTitle, @"\s+live\s+wallpaper$", "", RegexOptions.IgnoreCase).Trim();
            if (string.IsNullOrWhiteSpace(rawTitle)) rawTitle = $"MotionBGs #{mediaId}";

            string frmBadge = m.Groups[7].Success ? WebUtility.HtmlDecode(m.Groups[7].Value).Trim() : string.Empty;
            bool is4k = frmBadge.Contains("4K", StringComparison.OrdinalIgnoreCase) ||
                        fileBase.Contains("3840x2160", StringComparison.OrdinalIgnoreCase);

            string cleanSlug = Regex.Replace(fileBase, @"\.\d+x\d+$", "", RegexOptions.IgnoreCase);
            string thumbUrl = $"https://motionbgs.com/i/c/546x308/media/{mediaId}/{fileBase}.jpg";
            string previewUrl = $"https://motionbgs.com/media/{mediaId}/{cleanSlug}.960x540.mp4";
            string hdUrl = $"https://motionbgs.com/dl/hd/{mediaId}/";
            string downloadUrl = is4k ? $"https://motionbgs.com/dl/4k/{mediaId}/" : hdUrl;
            string fallbackUrl = is4k ? hdUrl : previewUrl;

            list.Add(new OnlineWallpaperResult
            {
                Id = $"mb-{mediaId}",
                Title = rawTitle,
                Type = "video",
                Source = "MotionBGs",
                Resolution = is4k ? "4K MP4" : "1080p MP4",
                ThumbUrl = thumbUrl,
                PreviewUrl = previewUrl,
                DownloadUrl = downloadUrl,
                FallbackDownloadUrl = fallbackUrl,
                FileExtension = ".mp4"
            });

            if (list.Count >= 24) break;
        }

        return list;
    }

    private async Task<List<OnlineWallpaperResult>> SearchWallhavenStaticAsync(string query)
    {
        var list = new List<OnlineWallpaperResult>();
        try
        {
            string url = $"https://wallhaven.cc/api/v1/search?q={Uri.EscapeDataString(query)}&purity=100&sorting=relevance&atleast=1920x1080";
            using var resp = await _http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return list;

            using var stream = await resp.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            if (!doc.RootElement.TryGetProperty("data", out var data)) return list;

            foreach (var item in data.EnumerateArray().Take(18))
            {
                string id = item.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                string path = item.TryGetProperty("path", out var pEl) ? pEl.GetString() ?? "" : "";
                string res = item.TryGetProperty("resolution", out var rEl) ? rEl.GetString() ?? "HD" : "HD";
                string thumb = "";
                if (item.TryGetProperty("thumbs", out var thEl))
                {
                    if (thEl.TryGetProperty("large", out var lg)) thumb = lg.GetString() ?? "";
                    else if (thEl.TryGetProperty("small", out var sm)) thumb = sm.GetString() ?? "";
                }

                if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(thumb)) continue;
                string ext = Path.GetExtension(new Uri(path).AbsolutePath);
                if (string.IsNullOrEmpty(ext)) ext = ".jpg";

                list.Add(new OnlineWallpaperResult
                {
                    Id = $"wh-{id}",
                    Title = $"{query} ({res})",
                    Type = "image",
                    Source = "Wallhaven 4K",
                    Resolution = res,
                    ThumbUrl = thumb,
                    PreviewUrl = thumb,
                    DownloadUrl = path,
                    FileExtension = ext
                });
            }
        }
        catch { }
        return list;
    }

    private async Task<List<OnlineWallpaperResult>> SearchMixkitVideosAsync(string normalizedQuery, string displayQuery)
    {
        string slug = Regex.Replace(normalizedQuery.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        if (string.IsNullOrEmpty(slug)) slug = "cyberpunk";

        var candidateUrls = new List<string>
        {
            $"https://mixkit.co/free-stock-video/{Uri.EscapeDataString(slug)}/",
            $"https://mixkit.co/free-stock-video/discover/{Uri.EscapeDataString(slug)}/"
        };

        var tokens = slug.Split('-', StringSplitOptions.RemoveEmptyEntries);
        foreach (var tok in tokens)
        {
            if (ThemeFallbackMap.TryGetValue(tok, out var mapped))
                candidateUrls.Add($"https://mixkit.co/free-stock-video/{mapped}/");
        }
        if (tokens.Length > 1)
            candidateUrls.Add($"https://mixkit.co/free-stock-video/{Uri.EscapeDataString(tokens[0])}/");

        candidateUrls.Add($"https://mixkit.co/free-stock-video/?q={Uri.EscapeDataString(normalizedQuery)}");

        foreach (var url in candidateUrls.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string html = await FetchHtmlAsync(url);
            if (string.IsNullOrEmpty(html)) continue;

            var parsed = ParseMixkitVideos(html, displayQuery);
            if (parsed.Count > 0)
                return parsed;
        }

        return new List<OnlineWallpaperResult>();
    }

    private static List<OnlineWallpaperResult> ParseMixkitVideos(string html, string displayQuery)
    {
        var list = new List<OnlineWallpaperResult>();
        var idMatches = Regex.Matches(html, @"https://assets\.mixkit\.co/videos/(\d+)/\1-(?:1080|720|360)\.mp4");
        var seen = new HashSet<string>();

        var titleByVideoId = new Dictionary<string, string>();
        var cardMatches = Regex.Matches(
            html,
            @"videos/(\d+)/\1-[^""']+\.mp4[\s\S]{0,600}?(?:item-grid-card__title[^>]*>|alt="")([^""<]{3,80})",
            RegexOptions.IgnoreCase);
        foreach (Match cm in cardMatches)
        {
            string id = cm.Groups[1].Value;
            string rawTitle = WebUtility.HtmlDecode(cm.Groups[2].Value).Trim();
            if (!string.IsNullOrWhiteSpace(rawTitle) && !titleByVideoId.ContainsKey(id))
                titleByVideoId[id] = rawTitle;
        }

        string labelPrefix = string.IsNullOrWhiteSpace(displayQuery)
            ? "Motion"
            : char.ToUpperInvariant(displayQuery[0]) + displayQuery[1..];

        foreach (Match m in idMatches)
        {
            string vidId = m.Groups[1].Value;
            if (!seen.Add(vidId)) continue;

            bool has1080 = html.Contains($"/videos/{vidId}/{vidId}-1080.mp4", StringComparison.OrdinalIgnoreCase);
            string hdUrl = has1080
                ? $"https://assets.mixkit.co/videos/{vidId}/{vidId}-1080.mp4"
                : $"https://assets.mixkit.co/videos/{vidId}/{vidId}-720.mp4";
            string fallback720 = $"https://assets.mixkit.co/videos/{vidId}/{vidId}-720.mp4";
            string preview360 = $"https://assets.mixkit.co/videos/{vidId}/{vidId}-360.mp4";
            string thumb = $"https://assets.mixkit.co/videos/{vidId}/{vidId}-thumb-720-0.jpg";

            string title = titleByVideoId.TryGetValue(vidId, out var t) ? t : $"{labelPrefix} Live #{vidId}";

            list.Add(new OnlineWallpaperResult
            {
                Id = $"mx-{vidId}",
                Title = title,
                Type = "video",
                Source = "Mixkit MP4",
                Resolution = has1080 ? "1080p MP4" : "720p MP4",
                ThumbUrl = thumb,
                PreviewUrl = preview360,
                DownloadUrl = hdUrl,
                FallbackDownloadUrl = fallback720,
                FileExtension = ".mp4"
            });

            if (list.Count >= 18) break;
        }

        return list;
    }

    private async Task<string> FetchHtmlAsync(string url)
    {
        try
        {
            using var resp = await _http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return string.Empty;
            return await resp.Content.ReadAsStringAsync();
        }
        catch
        {
            return string.Empty;
        }
    }

    public async Task<string?> DownloadToFolderAsync(OnlineWallpaperResult item, string targetFolder)
    {
        if (string.IsNullOrWhiteSpace(targetFolder)) return null;
        Directory.CreateDirectory(targetFolder);

        if (!IsAllowedDownloadHost(item.DownloadUrl)) return null;

        string safeName = Regex.Replace(item.Title, @"[^a-zA-Z0-9\-_ ]+", "").Trim();
        safeName = Regex.Replace(safeName, @"\s+", "-");
        if (safeName.Length > 64) safeName = safeName[..64].TrimEnd('-');
        if (string.IsNullOrWhiteSpace(safeName)) safeName = item.Id;

        string ext = item.FileExtension.StartsWith('.') ? item.FileExtension : "." + item.FileExtension;
        string destPath = Path.Combine(targetFolder, $"{safeName}-{item.Id}{ext}");

        try
        {
            if (await TryDownloadFileAsync(item.DownloadUrl, destPath))
                return destPath;

            if (!string.IsNullOrEmpty(item.FallbackDownloadUrl) &&
                IsAllowedDownloadHost(item.FallbackDownloadUrl) &&
                await TryDownloadFileAsync(item.FallbackDownloadUrl, destPath))
            {
                return destPath;
            }

            try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
            return null;
        }
        catch
        {
            try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
            return null;
        }
    }

    private async Task<bool> TryDownloadFileAsync(string url, string destPath)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            uri.Host.EndsWith("motionbgs.com", StringComparison.OrdinalIgnoreCase))
        {
            req.Headers.Referrer = new Uri("https://motionbgs.com/");
        }

        using var resp = await _downloadHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        if (!resp.IsSuccessStatusCode) return false;

        string? ct = resp.Content.Headers.ContentType?.MediaType;
        if (!string.IsNullOrEmpty(ct) && ct.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
            return false;

        await using var stream = await resp.Content.ReadAsStreamAsync();
        await using var fs = File.Create(destPath);
        await stream.CopyToAsync(fs);
        return new FileInfo(destPath).Length > 10_000;
    }

    private static bool IsAllowedDownloadHost(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps) return false;
        return uri.Host.Equals("w.wallhaven.cc", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.Equals("assets.mixkit.co", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.Equals("motionbgs.com", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.Equals("www.motionbgs.com", StringComparison.OrdinalIgnoreCase);
    }

    private static string TranslateCommonPt(string q)
    {
        if (PtToEnMap.TryGetValue(q, out var exact)) return exact;
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                     .Select(w => PtToEnMap.TryGetValue(w, out var en) ? en : w);
        return string.Join(" ", words);
    }

    public void Dispose()
    {
        _http.Dispose();
        _downloadHttp.Dispose();
    }
}

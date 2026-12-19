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
    public string Source { get; set; } = string.Empty; // Wallhaven 4K | Mixkit MP4
    public string Resolution { get; set; } = string.Empty;
    public string ThumbUrl { get; set; } = string.Empty;
    public string PreviewUrl { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string FallbackDownloadUrl { get; set; } = string.Empty;
    public string FileExtension { get; set; } = ".jpg";
}

/// <summary>
/// Strictly user-initiated online search &amp; download engine for both static 4K wallpapers (Wallhaven API)
/// and animated .MP4 wallpapers (Mixkit Free HD Videos with multi-stage query &amp; fallback engine).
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
        ["guerreiro"] = "warrior", ["espada"] = "sword", ["moto"] = "motorcycle"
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

    private readonly HttpClient _http;

    public WallpaperSearchService()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(18) };
        _http.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        _http.DefaultRequestHeaders.TryAddWithoutValidation(
            "Accept",
            "text/html,application/xhtml+xml,application/xml;q=0.9,application/json,*/*;q=0.8");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9,pt-BR;q=0.8");
    }

    public async Task<List<OnlineWallpaperResult>> SearchAsync(string query, string mode)
    {
        query = string.IsNullOrWhiteSpace(query) ? "cyberpunk" : query.Trim();
        string normalizedQuery = TranslateCommonPt(query);

        if (mode == "video")
            return await SearchMixkitVideosAsync(normalizedQuery, query);
        if (mode == "image")
            return await SearchWallhavenStaticAsync(normalizedQuery);

        var imgTask = SearchWallhavenStaticAsync(normalizedQuery);
        var vidTask = SearchMixkitVideosAsync(normalizedQuery, query);
        await Task.WhenAll(imgTask, vidTask);

        var combined = new List<OnlineWallpaperResult>();
        var vids = vidTask.Result;
        var imgs = imgTask.Result;
        int max = Math.Max(vids.Count, imgs.Count);
        for (int i = 0; i < max; i++)
        {
            if (i < vids.Count) combined.Add(vids[i]);
            if (i < imgs.Count) combined.Add(imgs[i]);
        }
        return combined;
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

        // Build prioritized list of Mixkit URLs until we get actual video matches (> 0)
        var candidateUrls = new List<string>
        {
            $"https://mixkit.co/free-stock-video/{Uri.EscapeDataString(slug)}/",
            $"https://mixkit.co/free-stock-video/discover/{Uri.EscapeDataString(slug)}/"
        };

        // Semantic theme fallback for game/character queries
        var tokens = slug.Split('-', StringSplitOptions.RemoveEmptyEntries);
        foreach (var tok in tokens)
        {
            if (ThemeFallbackMap.TryGetValue(tok, out var mapped))
                candidateUrls.Add($"https://mixkit.co/free-stock-video/{mapped}/");
        }
        if (tokens.Length > 1)
            candidateUrls.Add($"https://mixkit.co/free-stock-video/{Uri.EscapeDataString(tokens[0])}/");

        // Universal query fallback (always returns HD videos)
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

        // Extract nearby card titles if present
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
        if (string.IsNullOrWhiteSpace(safeName)) safeName = item.Id;

        string ext = item.FileExtension.StartsWith('.') ? item.FileExtension : "." + item.FileExtension;
        string destPath = Path.Combine(targetFolder, $"{safeName}-{item.Id}{ext}");

        try
        {
            using var resp = await _http.GetAsync(item.DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode && !string.IsNullOrEmpty(item.FallbackDownloadUrl) && IsAllowedDownloadHost(item.FallbackDownloadUrl))
            {
                using var fbResp = await _http.GetAsync(item.FallbackDownloadUrl, HttpCompletionOption.ResponseHeadersRead);
                fbResp.EnsureSuccessStatusCode();
                await using var fbStream = await fbResp.Content.ReadAsStreamAsync();
                await using var fs2 = File.Create(destPath);
                await fbStream.CopyToAsync(fs2);
                return destPath;
            }

            resp.EnsureSuccessStatusCode();
            await using var stream = await resp.Content.ReadAsStreamAsync();
            await using var fs = File.Create(destPath);
            await stream.CopyToAsync(fs);
            return destPath;
        }
        catch
        {
            try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
            return null;
        }
    }

    private static bool IsAllowedDownloadHost(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps) return false;
        return uri.Host.Equals("w.wallhaven.cc", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.Equals("assets.mixkit.co", StringComparison.OrdinalIgnoreCase);
    }

    private static string TranslateCommonPt(string q)
    {
        if (PtToEnMap.TryGetValue(q, out var exact)) return exact;
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                     .Select(w => PtToEnMap.TryGetValue(w, out var en) ? en : w);
        return string.Join(" ", words);
    }

    public void Dispose() => _http.Dispose();
}

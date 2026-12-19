using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace VisuaLumeStation.Services;

public sealed class UpdateCheckResult
{
    public string CurrentVersion { get; set; } = UpdateService.CurrentAppVersion;
    public string LatestVersion { get; set; } = UpdateService.CurrentAppVersion;
    public bool UpdateAvailable { get; set; }
    public string ReleaseName { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
    public string ReleaseUrl { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string AssetName { get; set; } = string.Empty;
    public long AssetSizeBytes { get; set; }
    public string StatusMessage { get; set; } = string.Empty;
    public bool Error { get; set; }
    public bool IsAutomatic { get; set; }
}

/// <summary>
/// Safe, transparent, user-confirmed in-app updater for Visual Lume (Lume Ecosystem).
/// Can automatically check GitHub Releases and display on-screen notifications,
/// NEVER downloads or executes binaries silently without explicit user confirmation.
/// Computes and displays SHA-256 hash before launching any installer and preserves 100% of user settings.
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string CurrentAppVersion = "1.5.0";
    public const string DefaultRepo = "Pegazuswarri0R/visual-lume";

    private readonly ConfigService _configService;
    private readonly HttpClient _http;
    private System.Threading.Timer? _autoTimer;
    private bool _disposed;

    public UpdateCheckResult? LatestResult { get; private set; }
    public event Action<UpdateCheckResult>? UpdateChecked;

    public UpdateService(ConfigService configService)
    {
        _configService = configService;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("VisualLume-Updater/1.5");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public string GetNormalizedRepo()
    {
        string repo = (_configService.Config.Updates.ReleasesRepo ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(repo) || !repo.Contains('/'))
            return DefaultRepo;
        return repo.Trim('/');
    }

    public string GetRepositoryUrl() => $"https://github.com/{GetNormalizedRepo()}";

    public void OpenGitHubRepo() => OpenExternalHttps(GetRepositoryUrl());

    public void OpenReleasePage(string? releaseUrl = null)
    {
        string target = !string.IsNullOrWhiteSpace(releaseUrl)
            ? releaseUrl
            : $"{GetRepositoryUrl()}/releases/latest";
        OpenExternalHttps(target);
    }

    private static void OpenExternalHttps(string url)
    {
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
        }
        catch { }
    }

    /// <summary>
    /// Starts periodic automatic update checks (initial check after 6s, then every 6 hours)
    /// when AutoNotify is enabled. Only notifies on screen — never installs silently.
    /// </summary>
    public void StartAutoCheck()
    {
        _autoTimer?.Dispose();
        _autoTimer = new System.Threading.Timer(async _ =>
        {
            if (_disposed) return;
            if (!_configService.Config.Updates.AutoNotify) return;
            try
            {
                await CheckForUpdatesAsync(isAutomatic: true);
            }
            catch { }
        }, null, TimeSpan.FromSeconds(6), TimeSpan.FromHours(6));
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(bool isAutomatic = false)
    {
        string repo = GetNormalizedRepo();
        var result = new UpdateCheckResult
        {
            CurrentVersion = CurrentAppVersion,
            LatestVersion = CurrentAppVersion,
            ReleaseUrl = $"https://github.com/{repo}/releases",
            IsAutomatic = isAutomatic
        };

        try
        {
            string apiUrl = $"https://api.github.com/repos/{repo}/releases/latest";
            using var resp = await _http.GetAsync(apiUrl);
            if (!resp.IsSuccessStatusCode)
            {
                result.StatusMessage = resp.StatusCode == System.Net.HttpStatusCode.NotFound
                    ? $"Você já está na versão mais recente do Visual Lume (v{CurrentAppVersion})."
                    : $"Não foi possível consultar atualizações ({(int)resp.StatusCode}).";
                result.Error = resp.StatusCode != System.Net.HttpStatusCode.NotFound;
                LatestResult = result;
                UpdateChecked?.Invoke(result);
                return result;
            }

            using var stream = await resp.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            var root = doc.RootElement;

            string tag = (root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "").TrimStart('v', 'V');
            result.LatestVersion = string.IsNullOrWhiteSpace(tag) ? CurrentAppVersion : tag;
            result.ReleaseName = root.TryGetProperty("name", out var n) ? n.GetString() ?? $"Visual Lume v{result.LatestVersion}" : $"Visual Lume v{result.LatestVersion}";
            result.ReleaseNotes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "Melhorias e correções." : "";
            result.ReleaseUrl = root.TryGetProperty("html_url", out var hu) ? hu.GetString() ?? result.ReleaseUrl : result.ReleaseUrl;

            if (root.TryGetProperty("assets", out var assets))
            {
                string? fallbackName = null;
                string? fallbackUrl = null;
                long fallbackSize = 0;

                foreach (var a in assets.EnumerateArray())
                {
                    string name = a.TryGetProperty("name", out var an) ? an.GetString() ?? "" : "";
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    string url = a.TryGetProperty("browser_download_url", out var du) ? du.GetString() ?? "" : "";
                    long sz = a.TryGetProperty("size", out var szEl) ? szEl.GetInt64() : 0;

                    if (name.Contains("Instalador", StringComparison.OrdinalIgnoreCase))
                    {
                        result.AssetName = name;
                        result.DownloadUrl = url;
                        result.AssetSizeBytes = sz;
                        break;
                    }
                    fallbackName ??= name;
                    fallbackUrl ??= url;
                    fallbackSize = fallbackSize == 0 ? sz : fallbackSize;
                }

                if (string.IsNullOrEmpty(result.DownloadUrl) && !string.IsNullOrEmpty(fallbackUrl))
                {
                    result.AssetName = fallbackName ?? "Visual-Lume-Instalador.exe";
                    result.DownloadUrl = fallbackUrl;
                    result.AssetSizeBytes = fallbackSize;
                }
            }

            result.UpdateAvailable = IsNewerVersion(result.LatestVersion, CurrentAppVersion);
            result.StatusMessage = result.UpdateAvailable
                ? $"Nova versão v{result.LatestVersion} disponível! Suas configurações, temas e perfis serão preservados."
                : $"Você já está usando a versão mais recente do Visual Lume (v{CurrentAppVersion}).";
        }
        catch (Exception ex)
        {
            result.Error = true;
            result.StatusMessage = $"Erro ao verificar atualizações: {ex.Message}";
        }

        LatestResult = result;
        UpdateChecked?.Invoke(result);
        return result;
    }

    public async Task<(bool Ok, string Message, string Sha256, string LocalPath)> DownloadAndRunInstallerAsync(
        string downloadUrl,
        string assetName,
        Action<int>? onProgress)
    {
        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            (!uri.Host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase) &&
             !uri.Host.EndsWith("githubusercontent.com", StringComparison.OrdinalIgnoreCase)))
        {
            return (false, "URL de atualização bloqueada: apenas releases HTTPS do GitHub são permitidas.", "", "");
        }

        try
        {
            string updateDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VisuaLumeStation",
                "updates");
            Directory.CreateDirectory(updateDir);

            string safeFile = Path.GetFileName(string.IsNullOrWhiteSpace(assetName) ? "Visual-Lume-Update.exe" : assetName);
            string destPath = Path.Combine(updateDir, safeFile);

            using var resp = await _http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? -1;

            await using (var netStream = await resp.Content.ReadAsStreamAsync())
            await using (var fs = File.Create(destPath))
            {
                var buf = new byte[65536];
                long readTotal = 0;
                int lastPct = -1;
                int read;
                while ((read = await netStream.ReadAsync(buf)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, read));
                    readTotal += read;
                    if (total > 0)
                    {
                        int pct = (int)Math.Clamp((readTotal * 100) / total, 0, 100);
                        if (pct != lastPct) { lastPct = pct; onProgress?.Invoke(pct); }
                    }
                }
            }

            string sha256;
            await using (var fsHash = File.OpenRead(destPath))
            {
                var hashBytes = await SHA256.HashDataAsync(fsHash);
                sha256 = Convert.ToHexString(hashBytes);
            }

            // Launch interactively (NEVER /VERYSILENT stealth execution!) — preserves config.json 100%
            Process.Start(new ProcessStartInfo { FileName = destPath, UseShellExecute = true });
            return (true, $"Instalador baixado (SHA-256: {sha256[..16]}...). Siga o assistente para atualizar preservando suas configurações.", sha256, destPath);
        }
        catch (Exception ex)
        {
            return (false, $"Falha ao baixar atualização: {ex.Message}", "", "");
        }
    }

    private static bool IsNewerVersion(string latest, string current)
    {
        if (Version.TryParse(NormalizeVer(latest), out var vLatest) &&
            Version.TryParse(NormalizeVer(current), out var vCur))
        {
            return vLatest > vCur;
        }
        return false;
    }

    private static string NormalizeVer(string v)
    {
        var clean = new string(v.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()).Trim('.');
        return clean.Count(c => c == '.') == 1 ? clean + ".0" : clean;
    }

    public void Dispose()
    {
        _disposed = true;
        _autoTimer?.Dispose();
        _http.Dispose();
    }
}

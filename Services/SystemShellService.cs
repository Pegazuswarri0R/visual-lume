using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VisuaLumeStation.Services;

public sealed class InstalledAppEntry
{
    public string Name { get; set; } = string.Empty;
    public string ShortcutPath { get; set; } = string.Empty;
    public string Category { get; set; } = "Utilitários";
}

public sealed class SpotlightResult
{
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string ActionType { get; set; } = string.Empty; // app | file | setting | copy | web | command
    public string Target { get; set; } = string.Empty;
    public bool CanRevealInFolder { get; set; }
}

/// <summary>
/// Desktop shell helper: Start Menu app index, Spotlight search (apps, local files, Windows settings,
/// calculator, unit + on-demand currency conversions, web search), Ctrl+Enter reveal-in-folder,
/// and opt-in startup management. Zero PowerShell Bypass.
/// </summary>
public sealed class SystemShellService
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupValueName = "VisuaLumeStation";

    private List<InstalledAppEntry> _apps = new();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private readonly Dictionary<string, (double Rate, DateTime FetchedAt)> _currencyCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly (string Title, string Keywords, string Uri)[] SettingsShortcuts =
    {
        ("Configurações do Windows", "config settings sistema", "ms-settings:"),
        ("Tela e Resolução", "monitor tela display video brilho hdr", "ms-settings:display"),
        ("Som e Dispositivos de Áudio", "som audio volume microfone fone", "ms-settings:sound"),
        ("Bluetooth e Dispositivos", "bluetooth fone mouse teclado controle", "ms-settings:bluetooth"),
        ("Wi-Fi e Rede", "wifi rede internet ethernet", "ms-settings:network"),
        ("Personalização e Cores", "tema cores modo escuro barra", "ms-settings:personalization"),
        ("Energia e Desempenho", "energia bateria suspender desempenho", "ms-settings:powersleep"),
        ("Aplicativos Instalados", "apps desinstalar programas", "ms-settings:appsfeatures"),
        ("Inicialização do Windows", "startup iniciar boot", "ms-settings:startupapps"),
        ("Armazenamento e Discos", "disco espaco limpeza storage", "ms-settings:storagesense"),
        ("Windows Update", "atualizacao update", "ms-settings:windowsupdate")
    };

    public SystemShellService()
    {
        RefreshAppIndex();
    }

    public List<InstalledAppEntry> GetInstalledApps() => _apps.ToList();

    public void RefreshAppIndex()
    {
        Task.Run(() =>
        {
            var found = new Dictionary<string, InstalledAppEntry>(StringComparer.OrdinalIgnoreCase);
            var dirs = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu)
            };

            foreach (var dir in dirs)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                try
                {
                    foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                    {
                        var name = Path.GetFileNameWithoutExtension(lnk);
                        if (name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("Desinstalar", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("Readme", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("Help", StringComparison.OrdinalIgnoreCase))
                            continue;

                        found.TryAdd(name, new InstalledAppEntry
                        {
                            Name = name,
                            ShortcutPath = lnk,
                            Category = CategorizeApp(name, lnk)
                        });
                    }
                }
                catch { }
            }

            _apps = found.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        });
    }

    private static string CategorizeApp(string name, string path)
    {
        string s = (name + " " + path).ToLowerInvariant();
        if (s.Contains("steam") || s.Contains("epic") || s.Contains("xbox") || s.Contains("ubisoft") ||
            s.Contains("play") || s.Contains("game") || s.Contains("jogo") || s.Contains("lume") || s.Contains("riot") || s.Contains("nvidia"))
            return "Jogos";
        if (s.Contains("chrome") || s.Contains("edge") || s.Contains("firefox") || s.Contains("opera") ||
            s.Contains("brave") || s.Contains("discord") || s.Contains("whatsapp") || s.Contains("telegram") || s.Contains("teams"))
            return "Internet & Conversas";
        if (s.Contains("code") || s.Contains("studio") || s.Contains("git") || s.Contains("python") ||
            s.Contains("node") || s.Contains("terminal") || s.Contains("powershell") || s.Contains("docker"))
            return "Programação & IA";
        if (s.Contains("spotify") || s.Contains("vlc") || s.Contains("obs") || s.Contains("photoshop") ||
            s.Contains("gimp") || s.Contains("premiere") || s.Contains("audacity") || s.Contains("media") || s.Contains("foto"))
            return "Mídia & Criação";
        if (s.Contains("word") || s.Contains("excel") || s.Contains("powerpoint") || s.Contains("office") ||
            s.Contains("libre") || s.Contains("notepad") || s.Contains("pdf") || s.Contains("onenote"))
            return "Escritório";
        if (s.Contains("windows") || s.Contains("painel") || s.Contains("prompt") || s.Contains("gerenciador") || s.Contains("ferramenta"))
            return "Sistema";
        return "Utilitários";
    }

    public async Task<List<SpotlightResult>> SearchSpotlightAsync(string query, CancellationToken ct = default)
    {
        var results = new List<SpotlightResult>();
        if (string.IsNullOrWhiteSpace(query)) return results;
        query = query.Trim();

        // 1. Safe recursive-descent math calculator (e.g. 12*7+3)
        if (TryEvaluateMath(query, out double mathResult))
        {
            string formatted = mathResult.ToString("0.######", CultureInfo.InvariantCulture);
            results.Add(new SpotlightResult
            {
                Title = $"= {formatted}",
                Subtitle = $"Calculadora ({query}) — Enter para copiar",
                Category = "Calculadora",
                ActionType = "copy",
                Target = formatted
            });
        }

        // 2. Offline unit conversions (10 km em milhas, 30 c em f, etc.)
        if (TryConvertUnit(query, out string convResult, out string convDesc))
        {
            results.Add(new SpotlightResult
            {
                Title = convResult,
                Subtitle = $"{convDesc} — Enter para copiar",
                Category = "Conversão",
                ActionType = "copy",
                Target = convResult
            });
        }

        // 3. On-demand currency conversion (e.g. "50 usd", "100 eur", "200 usd em brl")
        var curr = await TryConvertCurrencyAsync(query, ct);
        if (curr != null) results.Add(curr);

        // 4. Built-in Visual Lume quick commands
        if (query.Contains("rgb", StringComparison.OrdinalIgnoreCase) || query.Contains("luz", StringComparison.OrdinalIgnoreCase))
            results.Add(new SpotlightResult { Title = "Estúdio RGB — Visual Lume", Subtitle = "Controlar luzes dos fans, memórias e placa-mãe", Category = "Visual Lume", ActionType = "command", Target = "tab:rgb" });
        if (query.Contains("temp", StringComparison.OrdinalIgnoreCase) || query.Contains("monitor", StringComparison.OrdinalIgnoreCase) || query.Contains("clima", StringComparison.OrdinalIgnoreCase))
            results.Add(new SpotlightResult { Title = "Monitoramento & Clima — Visual Lume", Subtitle = "Temperaturas, consumo (W), Fans e Clima", Category = "Visual Lume", ActionType = "command", Target = "tab:monitor" });
        if (query.Contains("wall", StringComparison.OrdinalIgnoreCase) || query.Contains("papel", StringComparison.OrdinalIgnoreCase) || query.Contains("mp4", StringComparison.OrdinalIgnoreCase))
            results.Add(new SpotlightResult { Title = "Papéis de Parede & .MP4 — Visual Lume", Subtitle = "Pasta local e busca online 4K / .MP4", Category = "Visual Lume", ActionType = "command", Target = "tab:wallpapers" });
        if (query.Contains("atualiz", StringComparison.OrdinalIgnoreCase) || query.Contains("update", StringComparison.OrdinalIgnoreCase))
            results.Add(new SpotlightResult { Title = "Verificar Atualizações — Visual Lume", Subtitle = "Checar novas versões no GitHub (Lume Ecosystem)", Category = "Visual Lume", ActionType = "command", Target = "tab:security" });
        if (query.Contains("github", StringComparison.OrdinalIgnoreCase) || query.Contains("lume", StringComparison.OrdinalIgnoreCase))
            results.Add(new SpotlightResult { Title = "Página Oficial no GitHub — Visual Lume", Subtitle = "https://github.com/Pegazuswarri0R/visual-lume", Category = "GitHub", ActionType = "web", Target = "https://github.com/Pegazuswarri0R/visual-lume" });

        // 5. Installed Apps
        foreach (var app in _apps)
        {
            if (app.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new SpotlightResult
                {
                    Title = app.Name,
                    Subtitle = $"Aplicativo • {app.Category} (Ctrl+Enter: abrir pasta)",
                    Category = "Apps",
                    ActionType = "app",
                    Target = app.ShortcutPath,
                    CanRevealInFolder = true
                });
                if (results.Count >= 8) break;
            }
        }

        // 6. Local Files Search (Desktop, Documents, Downloads, Pictures, Videos)
        if (query.Length >= 2 && !ct.IsCancellationRequested)
        {
            var files = await Task.Run(() => SearchLocalFiles(query, 6, ct), ct);
            results.AddRange(files);
        }

        // 7. Windows Settings
        foreach (var s in SettingsShortcuts)
        {
            if (s.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                s.Keywords.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new SpotlightResult
                {
                    Title = s.Title,
                    Subtitle = "Configurações do Windows",
                    Category = "Sistema",
                    ActionType = "setting",
                    Target = s.Uri
                });
                if (results.Count >= 14) break;
            }
        }

        // 8. Web Search option (strictly user-initiated on Enter!)
        results.Add(new SpotlightResult
        {
            Title = $"Pesquisar \"{query}\" na Web",
            Subtitle = "Abrir busca no navegador padrão",
            Category = "Web",
            ActionType = "web",
            Target = $"https://www.google.com/search?q={Uri.EscapeDataString(query)}"
        });

        return results;
    }

    private static List<SpotlightResult> SearchLocalFiles(string query, int limit, CancellationToken ct)
    {
        var found = new List<SpotlightResult>();
        var folders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in folders)
        {
            if (ct.IsCancellationRequested || found.Count >= limit) break;
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            try
            {
                // Fast top-level + 1 level deep scan so Spotlight stays instantaneous
                foreach (var file in Directory.EnumerateFiles(root, "*", new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = true,
                    MaxRecursionDepth = 2
                }))
                {
                    if (ct.IsCancellationRequested || found.Count >= limit) break;
                    string fname = Path.GetFileName(file);
                    if (!fname.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(file)) continue;

                    found.Add(new SpotlightResult
                    {
                        Title = fname,
                        Subtitle = $"{Path.GetDirectoryName(file)}  (Ctrl+Enter: mostrar na pasta)",
                        Category = "Arquivo",
                        ActionType = "file",
                        Target = file,
                        CanRevealInFolder = true
                    });
                }
            }
            catch { }
        }

        return found;
    }

    private async Task<SpotlightResult?> TryConvertCurrencyAsync(string input, CancellationToken ct)
    {
        var m = Regex.Match(
            input,
            @"^\s*(\d+(?:[.,]\d+)?)\s*(usd|eur|gbp|btc|eth|jpy|ars|cad|chf|brl)(?:\s+(?:em|para|to|in)\s+(brl|usd|eur))?\s*$",
            RegexOptions.IgnoreCase);
        if (!m.Success) return null;

        if (!double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double amount))
            return null;

        string from = m.Groups[2].Value.ToUpperInvariant();
        string to = m.Groups[3].Success ? m.Groups[3].Value.ToUpperInvariant() : (from == "BRL" ? "USD" : "BRL");
        if (from == to) return null;

        string pair = $"{from}-{to}";
        double? rate = await GetCurrencyRateAsync(pair, ct);
        if (!rate.HasValue) return null;

        double converted = amount * rate.Value;
        string fmt = to == "BRL"
            ? $"R$ {converted:N2}"
            : $"{converted:N2} {to}";

        return new SpotlightResult
        {
            Title = fmt,
            Subtitle = $"{amount:0.##} {from} → {to} (cotação: {rate.Value:0.####}) — Enter para copiar",
            Category = "Moeda",
            ActionType = "copy",
            Target = fmt
        };
    }

    private async Task<double?> GetCurrencyRateAsync(string pair, CancellationToken ct)
    {
        if (_currencyCache.TryGetValue(pair, out var cached) && (DateTime.UtcNow - cached.FetchedAt).TotalMinutes < 15)
            return cached.Rate;

        try
        {
            using var resp = await _http.GetAsync($"https://economia.awesomeapi.com.br/json/last/{pair}", ct);
            if (!resp.IsSuccessStatusCode) return null;
            using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            string key = pair.Replace("-", "");
            if (doc.RootElement.TryGetProperty(key, out var obj) && obj.TryGetProperty("bid", out var bidEl))
            {
                if (double.TryParse(bidEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
                {
                    _currencyCache[pair] = (val, DateTime.UtcNow);
                    return val;
                }
            }
        }
        catch { }
        return null;
    }

    public void ExecuteTarget(string actionType, string target, bool revealInFolder = false)
    {
        try
        {
            if (revealInFolder && (actionType is "file" or "app") && File.Exists(target))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{target}\"",
                    UseShellExecute = true
                });
                return;
            }

            if (actionType == "copy")
            {
                System.Windows.Clipboard.SetText(target);
                return;
            }
            if ((actionType is "app" or "file") && File.Exists(target))
            {
                Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
            }
            else if (actionType == "setting" && target.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
            }
            else if (actionType == "web" && target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
            }
        }
        catch { }
    }

    public void LaunchAppAsAdmin(string path)
    {
        try
        {
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true, Verb = "runas" });
        }
        catch { }
    }

    public void SetStartWithWindows(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key == null) return;
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe))
                    key.SetValue(StartupValueName, $"\"{exe}\" --tray");
            }
            else
            {
                key.DeleteValue(StartupValueName, throwOnMissingValue: false);
            }
        }
        catch { }
    }

    public void RestartAsAdministrator()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = true, Verb = "runas" });
            System.Windows.Application.Current.Shutdown();
        }
        catch { }
    }

    public void OpenFolder(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{path}\"", UseShellExecute = true });
        }
        catch { }
    }

    private static bool TryConvertUnit(string input, out string result, out string desc)
    {
        result = string.Empty;
        desc = string.Empty;
        var m = Regex.Match(
            input,
            @"^\s*(-?\d+(?:[.,]\d+)?)\s*(km|quilometros?|mi|milhas?|m|metros?|cm|c|celsius|f|fahrenheit|kg|quilos?|lb|libras?|gb|mb|tb)\s+(?:em|para|to|in)\s+(km|quilometros?|mi|milhas?|m|metros?|cm|c|celsius|f|fahrenheit|kg|quilos?|lb|libras?|gb|mb|tb)\s*$",
            RegexOptions.IgnoreCase);
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
            return false;

        string from = NormalizeUnit(m.Groups[2].Value);
        string to = NormalizeUnit(m.Groups[3].Value);
        double? conv = (from, to) switch
        {
            ("km", "mi") => val * 0.621371,
            ("mi", "km") => val / 0.621371,
            ("m", "cm") => val * 100.0,
            ("cm", "m") => val / 100.0,
            ("km", "m") => val * 1000.0,
            ("m", "km") => val / 1000.0,
            ("c", "f") => val * 9.0 / 5.0 + 32.0,
            ("f", "c") => (val - 32.0) * 5.0 / 9.0,
            ("kg", "lb") => val * 2.20462,
            ("lb", "kg") => val / 2.20462,
            ("gb", "mb") => val * 1024.0,
            ("mb", "gb") => val / 1024.0,
            ("tb", "gb") => val * 1024.0,
            ("gb", "tb") => val / 1024.0,
            _ => null
        };
        if (!conv.HasValue) return false;
        result = $"{conv.Value:0.##} {to.ToUpperInvariant()}";
        desc = $"{val} {from.ToUpperInvariant()} → {to.ToUpperInvariant()}";
        return true;
    }

    private static string NormalizeUnit(string u) => u.ToLowerInvariant() switch
    {
        "quilometro" or "quilometros" => "km",
        "milha" or "milhas" => "mi",
        "metro" or "metros" => "m",
        "celsius" => "c",
        "fahrenheit" => "f",
        "quilo" or "quilos" => "kg",
        "libra" or "libras" => "lb",
        _ => u.ToLowerInvariant()
    };

    private static bool TryEvaluateMath(string expr, out double value)
    {
        value = 0;
        if (!Regex.IsMatch(expr, @"^[\d\s\+\-\*/\(\)\.,]+$") || !Regex.IsMatch(expr, @"[\+\-\*/]"))
            return false;
        try
        {
            var s = expr.Replace(',', '.').Replace(" ", "");
            int pos = 0;
            value = ParseAddSub(s, ref pos);
            return pos == s.Length && !double.IsNaN(value) && !double.IsInfinity(value);
        }
        catch { return false; }
    }

    private static double ParseAddSub(string s, ref int p)
    {
        double v = ParseMulDiv(s, ref p);
        while (p < s.Length && (s[p] == '+' || s[p] == '-'))
        {
            char op = s[p++];
            double r = ParseMulDiv(s, ref p);
            v = op == '+' ? v + r : v - r;
        }
        return v;
    }

    private static double ParseMulDiv(string s, ref int p)
    {
        double v = ParseFactor(s, ref p);
        while (p < s.Length && (s[p] == '*' || s[p] == '/'))
        {
            char op = s[p++];
            double r = ParseFactor(s, ref p);
            v = op == '*' ? v * r : v / r;
        }
        return v;
    }

    private static double ParseFactor(string s, ref int p)
    {
        if (p < s.Length && s[p] == '-') { p++; return -ParseFactor(s, ref p); }
        if (p < s.Length && s[p] == '(')
        {
            p++;
            double inner = ParseAddSub(s, ref p);
            if (p < s.Length && s[p] == ')') p++;
            return inner;
        }
        int start = p;
        while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '.')) p++;
        return double.Parse(s[start..p], CultureInfo.InvariantCulture);
    }
}

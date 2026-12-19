using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using VisuaLumeStation.Models;

namespace VisuaLumeStation.Services;

public sealed class WeatherSearchItem
{
    public string Name { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}

public sealed class WeatherReading
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;
    public double TempC { get; set; }
    public double FeelsLikeC { get; set; }
    public double MinTempC { get; set; }
    public double MaxTempC { get; set; }
    public int Humidity { get; set; }
    public double WindKmh { get; set; }
    public string Condition { get; set; } = string.Empty;
    public string Icon { get; set; } = "🌤";
    public string UpdatedAt { get; set; } = string.Empty;
    public bool Error { get; set; }
}

/// <summary>
/// Strictly opt-in weather monitor for up to 3 user-selected locations via Open-Meteo (free, no API key).
/// Zero requests are ever made unless WeatherEnabled is true and locations exist (or user explicitly searches).
/// </summary>
public sealed class WeatherService : IDisposable
{
    private readonly ConfigService _configService;
    private readonly HttpClient _http;
    private readonly System.Threading.Timer _refreshTimer;
    private List<WeatherReading> _latest = new();
    private bool _hibernated;
    private bool _disposed;

    public event Action<List<WeatherReading>>? WeatherUpdated;

    public List<WeatherReading> Latest => _latest;

    public WeatherService(ConfigService configService)
    {
        _configService = configService;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("VisuaLumeStation/1.1");

        // Refresh every 15 minutes (only runs if WeatherEnabled & locations exist)
        _refreshTimer = new System.Threading.Timer(_ => _ = RefreshAllAsync(), null, TimeSpan.FromSeconds(3), TimeSpan.FromMinutes(15));
    }

    public void SetHibernated(bool hibernated)
    {
        _hibernated = hibernated;
    }

    public async Task<List<WeatherSearchItem>> SearchCitiesAsync(string query)
    {
        var list = new List<WeatherSearchItem>();
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2) return list;

        try
        {
            string url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(query.Trim())}&count=6&language=pt&format=json";
            using var resp = await _http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return list;
            using var stream = await resp.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            if (!doc.RootElement.TryGetProperty("results", out var results)) return list;

            foreach (var item in results.EnumerateArray())
            {
                list.Add(new WeatherSearchItem
                {
                    Name = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                    Region = item.TryGetProperty("admin1", out var r) ? r.GetString() ?? "" : "",
                    Country = item.TryGetProperty("country", out var c) ? c.GetString() ?? "" : "",
                    Latitude = item.TryGetProperty("latitude", out var lat) ? lat.GetDouble() : 0,
                    Longitude = item.TryGetProperty("longitude", out var lon) ? lon.GetDouble() : 0
                });
            }
        }
        catch { }
        return list;
    }

    public async Task<List<WeatherReading>> RefreshAllAsync()
    {
        if (_disposed || _hibernated) return _latest;

        var cfg = _configService.Config;
        if (!cfg.WeatherEnabled || cfg.WeatherLocations.Count == 0)
        {
            _latest = new List<WeatherReading>();
            WeatherUpdated?.Invoke(_latest);
            return _latest;
        }

        var tasks = cfg.WeatherLocations.Take(3).Select(FetchSingleAsync);
        var results = (await Task.WhenAll(tasks)).ToList();
        _latest = results;
        WeatherUpdated?.Invoke(_latest);
        return _latest;
    }

    private async Task<WeatherReading> FetchSingleAsync(WeatherLocationConfig loc)
    {
        var reading = new WeatherReading
        {
            Id = loc.Id,
            Name = loc.Name,
            Region = loc.Region,
            Country = loc.Country,
            UpdatedAt = DateTime.Now.ToString("HH:mm")
        };

        try
        {
            string lat = loc.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
            string lon = loc.Longitude.ToString("0.####", CultureInfo.InvariantCulture);
            string url = $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}" +
                         "&current=temperature_2m,relative_humidity_2m,apparent_temperature,weather_code,wind_speed_10m,is_day" +
                         "&daily=temperature_2m_max,temperature_2m_min&forecast_days=1&timezone=auto";

            using var resp = await _http.GetAsync(url);
            resp.EnsureSuccessStatusCode();
            using var stream = await resp.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            var root = doc.RootElement;

            if (root.TryGetProperty("current", out var cur))
            {
                reading.TempC = cur.TryGetProperty("temperature_2m", out var t) ? Math.Round(t.GetDouble(), 1) : 0;
                reading.FeelsLikeC = cur.TryGetProperty("apparent_temperature", out var fl) ? Math.Round(fl.GetDouble(), 1) : reading.TempC;
                reading.Humidity = cur.TryGetProperty("relative_humidity_2m", out var h) ? h.GetInt32() : 0;
                reading.WindKmh = cur.TryGetProperty("wind_speed_10m", out var w) ? Math.Round(w.GetDouble(), 0) : 0;
                int code = cur.TryGetProperty("weather_code", out var wc) ? wc.GetInt32() : 0;
                bool isDay = !cur.TryGetProperty("is_day", out var d) || d.GetInt32() == 1;
                (reading.Icon, reading.Condition) = DecodeWmo(code, isDay);
            }

            if (root.TryGetProperty("daily", out var daily))
            {
                if (daily.TryGetProperty("temperature_2m_max", out var mx) && mx.GetArrayLength() > 0)
                    reading.MaxTempC = Math.Round(mx[0].GetDouble(), 0);
                if (daily.TryGetProperty("temperature_2m_min", out var mn) && mn.GetArrayLength() > 0)
                    reading.MinTempC = Math.Round(mn[0].GetDouble(), 0);
            }
        }
        catch
        {
            reading.Error = true;
            reading.Condition = "Sem conexão";
            reading.Icon = "⚠";
        }

        return reading;
    }

    private static (string Icon, string Label) DecodeWmo(int code, bool isDay) => code switch
    {
        0 => (isDay ? "☀️" : "🌙", "Céu limpo"),
        1 => (isDay ? "🌤" : "🌙", "Poucas nuvens"),
        2 => ("⛅", "Parcialmente nublado"),
        3 => ("☁️", "Nublado"),
        45 or 48 => ("🌫", "Neblina"),
        51 or 53 or 55 => ("🌦", "Garoa"),
        61 or 63 or 65 => ("🌧", "Chuva"),
        66 or 67 => ("🌧", "Chuva congelante"),
        71 or 73 or 75 or 77 => ("❄️", "Neve"),
        80 or 81 or 82 => ("🌦", "Pancadas de chuva"),
        95 => ("⛈", "Tempestade"),
        96 or 99 => ("⛈", "Tempestade com granizo"),
        _ => ("🌤", "Variável")
    };

    public void Dispose()
    {
        _disposed = true;
        _refreshTimer.Dispose();
        _http.Dispose();
    }
}

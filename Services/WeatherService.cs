using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace Velora.Services;

public sealed record WeatherSnapshot(
    string City,
    double TempC,
    double FeelsLikeC,
    int Humidity,
    double WindKmh,
    int WeatherCode,
    string ConditionPt,
    string IconGlyph,
    bool IsDay,
    DateTime UpdatedAt);

public sealed class WeatherService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    public WeatherSnapshot? Current { get; private set; }
    public event Action<WeatherSnapshot>? Updated;

    public async Task RefreshAsync(string? customCity)
    {
        try
        {
            double lat = -23.5505, lon = -46.6333;
            string city = "São Paulo";

            if (!string.IsNullOrWhiteSpace(customCity))
            {
                var geoUrl = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(customCity.Trim())}&count=1&language=pt&format=json";
                var geoJson = await Http.GetStringAsync(geoUrl);
                using var doc = JsonDocument.Parse(geoJson);
                if (doc.RootElement.TryGetProperty("results", out var res) && res.GetArrayLength() > 0)
                {
                    var r0 = res[0];
                    lat = r0.GetProperty("latitude").GetDouble();
                    lon = r0.GetProperty("longitude").GetDouble();
                    city = r0.GetProperty("name").GetString() ?? customCity.Trim();
                }
            }
            else
            {
                try
                {
                    var ipJson = await Http.GetStringAsync("https://ipwho.is/");
                    using var ipDoc = JsonDocument.Parse(ipJson);
                    if (ipDoc.RootElement.TryGetProperty("success", out var ok) && ok.GetBoolean())
                    {
                        lat = ipDoc.RootElement.GetProperty("latitude").GetDouble();
                        lon = ipDoc.RootElement.GetProperty("longitude").GetDouble();
                        city = ipDoc.RootElement.GetProperty("city").GetString() ?? city;
                    }
                }
                catch { }
            }

            string latS = lat.ToString("0.####", CultureInfo.InvariantCulture);
            string lonS = lon.ToString("0.####", CultureInfo.InvariantCulture);
            string url = $"https://api.open-meteo.com/v1/forecast?latitude={latS}&longitude={lonS}&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,weather_code,is_day&timezone=auto";
            var json = await Http.GetStringAsync(url);
            using var wdoc = JsonDocument.Parse(json);
            var cur = wdoc.RootElement.GetProperty("current");

            double temp = cur.GetProperty("temperature_2m").GetDouble();
            double feels = cur.GetProperty("apparent_temperature").GetDouble();
            int hum = cur.GetProperty("relative_humidity_2m").GetInt32();
            double wind = cur.GetProperty("wind_speed_10m").GetDouble();
            int code = cur.GetProperty("weather_code").GetInt32();
            bool isDay = cur.GetProperty("is_day").GetInt32() == 1;

            var (desc, icon) = MapWmo(code, isDay);
            Current = new WeatherSnapshot(city, temp, feels, hum, wind, code, desc, icon, isDay, DateTime.Now);
            Updated?.Invoke(Current);
        }
        catch
        {
            if (Current == null)
            {
                bool isDay = DateTime.Now.Hour is >= 6 and < 18;
                Current = new WeatherSnapshot(
                    string.IsNullOrWhiteSpace(customCity) ? "Local" : customCity,
                    22, 22, 58, 9, 1, "Sem conexão", isDay ? "⛅" : "🌙", isDay, DateTime.Now);
                Updated?.Invoke(Current);
            }
        }
    }

    private static (string desc, string icon) MapWmo(int code, bool isDay) => code switch
    {
        0 => ("Céu limpo", isDay ? "☀" : "🌙"),
        1 => ("Poucas nuvens", isDay ? "🌤" : "🌙"),
        2 => ("Parcialmente nublado", "⛅"),
        3 => ("Nublado", "☁"),
        45 or 48 => ("Neblina", "🌫"),
        51 or 53 or 55 => ("Garoa", "🌦"),
        61 or 63 or 65 => ("Chuva", "🌧"),
        71 or 73 or 75 => ("Neve", "❄"),
        80 or 81 or 82 => ("Pancadas de chuva", "🌧"),
        95 or 96 or 99 => ("Tempestade", "⛈"),
        _ => ("Clima ameno", isDay ? "🌤" : "🌙")
    };
}

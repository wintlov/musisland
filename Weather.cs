using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace Musisland;

/// <summary>
/// Погода з Open-Meteo (без ключа, дані CC BY 4.0). Надсилається лише назва міста, яку ввела людина, та його координати.
/// </summary>
public static class Weather
{
    public enum Kind { Clear, Cloudy, Fog, Rain, Snow, Storm }
    public record Hour(DateTime Time, double Temp, int Code, bool Day, int RainChance);
    /// <summary>Час усюди місцевий для міста.</summary>
    public record Report(string City, double Temp, double Feels, double Wind, int Code, bool Day, Hour[] Hours);

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static (string Query, string Name, double Lat, double Lon)? _place; // місто шукаємо один раз за запуск

    /// <returns>null — такого міста немає. Немає мережі — виняток.</returns>
    public static async Task<Report?> LoadAsync(string city)
    {
        if (_place?.Query != city)
        {
            var found = ParsePlace(await Http.GetStringAsync($"https://geocoding-api.open-meteo.com/v1/search?count=1&language=uk&format=json&name={Uri.EscapeDataString(city)}"));
            if (found is not { } f) return null;
            _place = (city, f.Name, f.Lat, f.Lon);
        }
        var p = _place!.Value;
        return Parse(p.Name, await Http.GetStringAsync(FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={p.Lat:0.##}&longitude={p.Lon:0.##}")
            + "&current=temperature_2m,apparent_temperature,weather_code,is_day,wind_speed_10m&hourly=temperature_2m,weather_code,precipitation_probability,is_day&forecast_hours=7&timezone=auto&wind_speed_unit=ms"));
    }

    public static (string Name, double Lat, double Lon)? ParsePlace(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var r) || r.GetArrayLength() == 0) return null;
        return (r[0].GetProperty("name").GetString()!, r[0].GetProperty("latitude").GetDouble(), r[0].GetProperty("longitude").GetDouble());
    }

    public static Report Parse(string city, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var now = doc.RootElement.GetProperty("current");
        var h = doc.RootElement.GetProperty("hourly");
        var times = h.GetProperty("time");
        // Окремого значення може не бути (null) — тоді 0
        static double Num(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : 0;
        double At(string name, int i) => Num(h.GetProperty(name)[i]);
        var hours = Enumerable.Range(0, times.GetArrayLength()).Select(i => new Hour(
            DateTime.Parse(times[i].GetString()!, CultureInfo.InvariantCulture), At("temperature_2m", i), (int)At("weather_code", i), At("is_day", i) == 1, (int)At("precipitation_probability", i)));
        return new Report(city, Num(now.GetProperty("temperature_2m")), Num(now.GetProperty("apparent_temperature")), Num(now.GetProperty("wind_speed_10m")),
            (int)Num(now.GetProperty("weather_code")), Num(now.GetProperty("is_day")) == 1, hours.Skip(1).ToArray()); // перша — поточна година
    }

    // Коди погоди WMO
    public static Kind KindOf(int code) => code switch
    {
        0 or 1 => Kind.Clear,
        45 or 48 => Kind.Fog,
        >= 71 and <= 77 or 85 or 86 => Kind.Snow,
        >= 95 => Kind.Storm,
        >= 51 => Kind.Rain,
        _ => Kind.Cloudy,
    };

    public static string Text(int code) => code switch
    {
        0 => "Ясно", 1 => "Майже ясно", 2 => "Мінлива хмарність", 3 => "Хмарно", 45 or 48 => "Туман",
        >= 51 and <= 57 => "Мряка", 65 or 82 => "Сильний дощ", 80 or 81 => "Злива",
        75 or 86 => "Сильний сніг", >= 71 and <= 77 or 85 => "Сніг", >= 95 => "Гроза", >= 61 and <= 67 => "Дощ", _ => "Хмарно",
    };

    /// <summary>«+4°», «−3°», «0°».</summary>
    public static string Degrees(double t) => Math.Round(t) switch { > 0 and var x => $"+{x:0}°", < 0 and var x => $"−{-x:0}°", _ => "0°" };
}

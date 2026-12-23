using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace Musisland;

/// <summary>Офіційний курс гривні з відкритого API Національного банку (без ключа). Про людину не надсилається нічого.</summary>
public static class Rates
{
    public record Rate(string Code, DateTime Date, double[] Days)
    {
        public double Now => Days[^1];
        public double Change => Days.Length > 1 ? Days[^1] - Days[^2] : 0;
    }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static Task<Rate[]> LoadAsync(DateTime today) => Task.WhenAll(new[] { "USD", "EUR", "PLN" }.Select(async code =>
        Parse(code, await Http.GetStringAsync($"https://bank.gov.ua/NBU_Exchange/exchange_site?start={today.AddDays(-30):yyyyMMdd}&end={today:yyyyMMdd}&valcode={code.ToLowerInvariant()}&sort=exchangedate&order=asc&json"))));

    public static Rate Parse(string code, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var days = doc.RootElement.EnumerateArray()
            .Select(e => (Date: DateTime.ParseExact(e.GetProperty("exchangedate").GetString()!, "dd.MM.yyyy", CultureInfo.InvariantCulture), Value: e.GetProperty("rate_per_unit").GetDouble()))
            .OrderBy(d => d.Date).ToArray();
        if (days.Length == 0) throw new FormatException("порожня відповідь НБУ");
        return new Rate(code, days[^1].Date, [.. days.Select(d => d.Value)]);
    }
}

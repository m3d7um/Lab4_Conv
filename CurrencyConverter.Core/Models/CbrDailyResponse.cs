using System.Text.Json.Serialization;

namespace CurrencyConverter.Core.Models;

// Модель ответа daily_json.js / архивного daily_json.js.
public sealed class CbrDailyResponse
{
    [JsonPropertyName("Date")]
    public DateTimeOffset Date { get; set; }

    [JsonPropertyName("PreviousDate")]
    public DateTimeOffset PreviousDate { get; set; }

    [JsonPropertyName("PreviousURL")]
    public string PreviousUrl { get; set; } = string.Empty;

    [JsonPropertyName("Timestamp")]
    public DateTimeOffset Timestamp { get; set; }

    [JsonPropertyName("Valute")]
    public Dictionary<string, CbrCurrency> Valute { get; set; } = new();
}

public sealed class CbrCurrency
{
    [JsonPropertyName("ID")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("NumCode")]
    public string NumericCode { get; set; } = string.Empty;

    [JsonPropertyName("CharCode")]
    public string CharCode { get; set; } = string.Empty;

    [JsonPropertyName("Nominal")]
    public int Nominal { get; set; }

    [JsonPropertyName("Name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("Value")]
    public decimal Value { get; set; }

    [JsonPropertyName("Previous")]
    public decimal Previous { get; set; }
}

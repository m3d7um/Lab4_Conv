using System.Text.Json.Serialization;

namespace CurrencyConverter.Core.Models;

public sealed class CurrencyRateDto
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Nominal { get; set; } = 1;
    public decimal Value { get; set; }

    // Стоимость одной единицы валюты в рублях.
    [JsonIgnore]
    public decimal RatePerUnit => Nominal <= 0 ? 0m : Value / Nominal;

    [JsonIgnore]
    public string DisplayName => $"{Name} ({Code})";
}

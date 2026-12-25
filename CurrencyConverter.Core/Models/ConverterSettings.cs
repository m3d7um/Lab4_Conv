namespace CurrencyConverter.Core.Models;

// Последнее состояние формы хранится локально на устройстве.
public sealed class ConverterSettings
{
    public DateOnly SelectedDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public string AmountFrom { get; set; } = "1";
    public string AmountTo { get; set; } = "1";
    public string FromCurrencyCode { get; set; } = "USD";
    public string ToCurrencyCode { get; set; } = "RUB";
    public bool TargetWasLastEdited { get; set; }
    public CurrencyRatesDto? CachedRates { get; set; }
}

namespace CurrencyConverter.Core.Models;

public sealed class CurrencyRatesDto
{
    public DateOnly RequestedDate { get; set; }
    public DateOnly RateDate { get; set; }
    public List<CurrencyRateDto> Rates { get; set; } = [];
}

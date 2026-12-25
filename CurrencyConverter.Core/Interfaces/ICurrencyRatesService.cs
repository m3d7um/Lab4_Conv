using CurrencyConverter.Core.Models;

namespace CurrencyConverter.Core.Interfaces;

public interface ICurrencyRatesService
{
    Task<CurrencyRatesDto> GetRatesAsync(
        DateOnly date,
        CancellationToken cancellationToken = default);
}

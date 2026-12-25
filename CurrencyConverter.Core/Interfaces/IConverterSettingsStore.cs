using CurrencyConverter.Core.Models;

namespace CurrencyConverter.Core.Interfaces;

public interface IConverterSettingsStore
{
    ConverterSettings? Load();
    void Save(ConverterSettings settings);
}

using System.Text.Json;
using CurrencyConverter.Core.Interfaces;
using CurrencyConverter.Core.Models;
using Microsoft.Maui.Storage;

namespace CurrencyConverter.App.Services;

public sealed class PreferencesConverterSettingsStore : IConverterSettingsStore
{
    private const string SettingsKey = "currency-converter-state-v1";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public ConverterSettings? Load()
    {
        var json = Preferences.Default.Get(SettingsKey, string.Empty);
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            return JsonSerializer.Deserialize<ConverterSettings>(json, JsonOptions);
        }
        catch (JsonException)
        {
            // Повреждённые или устаревшие настройки не должны мешать запуску приложения.
            Preferences.Default.Remove(SettingsKey);
            return null;
        }
    }

    public void Save(ConverterSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        Preferences.Default.Set(SettingsKey, json);
    }
}

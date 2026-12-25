using CurrencyConverter.App.Services;
using CurrencyConverter.App.Views;
using CurrencyConverter.Core.Interfaces;
using CurrencyConverter.Core.ViewModels;
using Microsoft.Extensions.Logging;

namespace CurrencyConverter.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>();

        builder.Services.AddSingleton(sp => new HttpClient
        {
            BaseAddress = new Uri(AppSettings.ApiBaseUrl),
            Timeout = TimeSpan.FromSeconds(45)
        });
        builder.Services.AddSingleton<ICurrencyRatesService, CurrencyApiService>();
        builder.Services.AddSingleton<IConverterSettingsStore, PreferencesConverterSettingsStore>();
        builder.Services.AddSingleton<ConverterViewModel>();
        builder.Services.AddSingleton<ApiProcessService>();
        builder.Services.AddSingleton<MainPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif
        return builder.Build();
    }
}

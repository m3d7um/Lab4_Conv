using System.Net;
using CurrencyConverter.Api.Services;
using CurrencyConverter.Core.Interfaces;

var builder = WebApplication.CreateBuilder(args);

// Сервер доступен локально на Windows и из Android-эмулятора через 10.0.2.2.
builder.WebHost.UseUrls("http://0.0.0.0:5070");
builder.Services.AddMemoryCache();

builder.Services.AddHttpClient("cbr", client =>
{
    client.BaseAddress = new Uri("https://www.cbr-xml-daily.ru/");
    // Тайм-ауты контролируются в CbrCurrencyRatesService отдельно для каждой попытки.
    client.Timeout = Timeout.InfiniteTimeSpan;
    client.DefaultRequestHeaders.UserAgent.ParseAdd("CurrencyConverter-Lab4/1.1");
    client.DefaultRequestVersion = HttpVersion.Version11;
    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;
})
.ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(6),
    PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
});

// Singleton: кеш, блокировки и ограничение частоты запросов общие для всех API-запросов.
builder.Services.AddSingleton<ICurrencyRatesService>(services =>
    new CbrCurrencyRatesService(
        services.GetRequiredService<IHttpClientFactory>().CreateClient("cbr"),
        services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
        services.GetRequiredService<ILogger<CbrCurrencyRatesService>>()));

builder.Services.AddControllers();

var app = builder.Build();
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.Run();

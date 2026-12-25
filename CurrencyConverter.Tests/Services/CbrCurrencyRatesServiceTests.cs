using System.Net;
using System.Text;
using System.Text.Json;
using CurrencyConverter.Api.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace CurrencyConverter.Tests.Services;

public sealed class CbrCurrencyRatesServiceTests
{
    private sealed class CallbackHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _callback;

        public CallbackHandler(
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback)
        {
            _callback = callback;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => _callback(request, cancellationToken);
    }

    private static (CbrCurrencyRatesService Service, HttpClient Client, MemoryCache Cache) CreateService(
        HttpMessageHandler handler)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://www.cbr-xml-daily.ru/"),
            Timeout = Timeout.InfiniteTimeSpan
        };
        var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new CbrCurrencyRatesService(
            client,
            cache,
            NullLogger<CbrCurrencyRatesService>.Instance);

        return (service, client, cache);
    }

    private static HttpResponseMessage JsonResponse(DateOnly rateDate)
    {
        var timestamp = new DateTimeOffset(
            rateDate.ToDateTime(new TimeOnly(11, 30)),
            TimeSpan.FromHours(3));

        var payload = new
        {
            Date = timestamp,
            PreviousDate = timestamp.AddDays(-1),
            PreviousURL = "//www.cbr-xml-daily.ru/archive/previous/daily_json.js",
            Timestamp = timestamp,
            Valute = new Dictionary<string, object>
            {
                ["USD"] = new
                {
                    ID = "R01235",
                    NumCode = "840",
                    CharCode = "USD",
                    Nominal = 1,
                    Name = "Доллар США",
                    Value = 82.0458m,
                    Previous = 81.9m
                }
            }
        };

        var json = JsonSerializer.Serialize(payload);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    [Fact]
    public async Task FutureDate_UsesLatestPublishedDailyFile()
    {
        var tomorrow = DateOnly.FromDateTime(DateTime.Today).AddDays(1);
        var requestedUrls = new List<string>();
        var handler = new CallbackHandler((request, _) =>
        {
            requestedUrls.Add(request.RequestUri!.ToString());
            return Task.FromResult(JsonResponse(tomorrow));
        });
        var (service, client, cache) = CreateService(handler);

        try
        {
            var result = await service.GetRatesAsync(tomorrow);

            Assert.Equal(tomorrow, result.RequestedDate);
            Assert.Equal(tomorrow, result.RateDate);
            Assert.Contains(result.Rates, rate => rate.Code == "USD");
            Assert.Single(requestedUrls);
            Assert.EndsWith("/daily_json.js", requestedUrls[0]);
        }
        finally
        {
            client.Dispose();
            cache.Dispose();
        }
    }

    [Fact]
    public async Task HistoricalDate_UsesNearestPreviousPublishedDate()
    {
        var requestedDate = DateOnly.FromDateTime(DateTime.Today).AddDays(-3);
        var previousRateDate = requestedDate.AddDays(-1);
        var handler = new CallbackHandler((request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.Contains($"/{requestedDate:yyyy}/{requestedDate:MM}/{requestedDate:dd}/", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            if (path.Contains($"/{previousRateDate:yyyy}/{previousRateDate:MM}/{previousRateDate:dd}/", StringComparison.Ordinal))
                return Task.FromResult(JsonResponse(previousRateDate));

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        var (service, client, cache) = CreateService(handler);

        try
        {
            var result = await service.GetRatesAsync(requestedDate);

            Assert.Equal(requestedDate, result.RequestedDate);
            Assert.Equal(previousRateDate, result.RateDate);
        }
        finally
        {
            client.Dispose();
            cache.Dispose();
        }
    }

    [Fact]
    public async Task UpstreamTaskCanceled_IsRetriedAndConvertedToHttpRequestException()
    {
        var calls = 0;
        var handler = new CallbackHandler((_, _) =>
        {
            calls++;
            return Task.FromException<HttpResponseMessage>(new TaskCanceledException("Simulated upstream timeout"));
        });
        var (service, client, cache) = CreateService(handler);

        try
        {
            var exception = await Assert.ThrowsAsync<HttpRequestException>(
                () => service.GetRatesAsync(DateOnly.FromDateTime(DateTime.Today)));

            Assert.Contains("cbr-xml-daily.ru", exception.Message);
            Assert.Equal(4, calls); // две попытки daily_json.js и две попытки архивного URL
        }
        finally
        {
            client.Dispose();
            cache.Dispose();
        }
    }

    [Fact]
    public async Task CallerCancellation_IsNotTreatedAsUpstreamTimeout()
    {
        var handler = new CallbackHandler((_, cancellationToken) =>
            Task.FromCanceled<HttpResponseMessage>(cancellationToken));
        var (service, client, cache) = CreateService(handler);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => service.GetRatesAsync(DateOnly.FromDateTime(DateTime.Today), cancellation.Token));
        }
        finally
        {
            client.Dispose();
            cache.Dispose();
        }
    }
}

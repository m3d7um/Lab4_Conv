using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using CurrencyConverter.Core.Interfaces;
using CurrencyConverter.Core.Models;
using Microsoft.Extensions.Caching.Memory;

namespace CurrencyConverter.Api.Services;

/// <summary>
/// Получает курсы только на сервере, кеширует успешные ответы и ищет
/// ближайшую предыдущую дату, если на выбранную дату публикации нет.
/// </summary>
public sealed class CbrCurrencyRatesService : ICurrencyRatesService
{
    private static readonly DateOnly FirstAvailableDate = new(1998, 1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan MinimumRequestInterval = TimeSpan.FromMilliseconds(300);
    private const int MaxRequestAttempts = 2;
    private const int MaxArchiveLookbackDays = 31;

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<CbrCurrencyRatesService> _logger;
    private readonly ConcurrentDictionary<DateOnly, SemaphoreSlim> _dateLocks = new();
    private readonly SemaphoreSlim _requestThrottle = new(1, 1);
    private DateTimeOffset _lastCbrRequest = DateTimeOffset.MinValue;

    public CbrCurrencyRatesService(
        HttpClient httpClient,
        IMemoryCache cache,
        ILogger<CbrCurrencyRatesService> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public async Task<CurrencyRatesDto> GetRatesAsync(
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);

        if (date > today.AddDays(30))
        {
            throw new ArgumentOutOfRangeException(
                nameof(date),
                "Можно запросить курс не более чем на 30 дней вперёд.");
        }

        if (date < FirstAvailableDate)
        {
            throw new ArgumentOutOfRangeException(
                nameof(date),
                "Архив курсов доступен начиная с 01.01.1998.");
        }

        var cacheKey = $"currency-rates:{date:yyyyMMdd}";
        if (_cache.TryGetValue(cacheKey, out CurrencyRatesDto? cached) && cached is not null)
            return cached;

        var dateLock = _dateLocks.GetOrAdd(date, _ => new SemaphoreSlim(1, 1));
        await dateLock.WaitAsync(cancellationToken);

        try
        {
            if (_cache.TryGetValue(cacheKey, out cached) && cached is not null)
                return cached;

            CurrencyRatesDto? result = null;
            HttpRequestException? latestFileError = null;

            // В daily_json.js может уже находиться курс на следующий день,
            // опубликованный вечером. Используем его для сегодняшней и будущих дат.
            if (date >= today)
            {
                try
                {
                    result = await TryReadRatesAsync("daily_json.js", date, cancellationToken);
                }
                catch (HttpRequestException exception)
                {
                    // Если основной файл временно недоступен, пробуем точный архивный URL.
                    // Тайм-аут не считаем отсутствием курса: это проблема соединения.
                    latestFileError = exception;
                    _logger.LogWarning(exception, "Не удалось получить daily_json.js. Пробуем архив выбранной даты.");
                }
            }

            HttpRequestException? archiveError = null;
            if (result is null)
            {
                for (var candidate = date;
                     candidate >= FirstAvailableDate && date.DayNumber - candidate.DayNumber <= MaxArchiveLookbackDays;
                     candidate = candidate.AddDays(-1))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var archiveUrl = $"archive/{candidate:yyyy}/{candidate:MM}/{candidate:dd}/daily_json.js";

                    try
                    {
                        result = await TryReadRatesAsync(archiveUrl, date, cancellationToken);
                    }
                    catch (HttpRequestException exception)
                    {
                        archiveError = exception;
                        _logger.LogWarning(exception, "Не удалось получить архив курсов за {Date}.", candidate);
                        break;
                    }

                    if (result is not null)
                        break;
                }
            }

            if (result is null)
            {
                if (archiveError is not null)
                    throw archiveError;

                if (latestFileError is not null)
                    throw latestFileError;

                throw new InvalidOperationException(
                    $"Не удалось найти опубликованный курс за {date:dd.MM.yyyy} и предыдущие {MaxArchiveLookbackDays} дней.");
            }

            // Исторические даты неизменны, а сегодняшние и будущие могут обновиться
            // после вечерней публикации ЦБ, поэтому для них используем короткий кеш.
            var cacheDuration = date >= today
                ? TimeSpan.FromMinutes(3)
                : TimeSpan.FromDays(30);

            _cache.Set(cacheKey, result, cacheDuration);
            return result;
        }
        finally
        {
            dateLock.Release();
        }
    }

    private async Task<CurrencyRatesDto?> TryReadRatesAsync(
        string relativeUrl,
        DateOnly requestedDate,
        CancellationToken cancellationToken)
    {
        var negativeCacheKey = $"cbr-missing:{relativeUrl}";
        if (_cache.TryGetValue(negativeCacheKey, out bool wasMissing) && wasMissing)
            return null;

        await _requestThrottle.WaitAsync(cancellationToken);
        try
        {
            var wait = MinimumRequestInterval - (DateTimeOffset.UtcNow - _lastCbrRequest);
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, cancellationToken);

            using var response = await SendWithRetryAsync(relativeUrl, cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                // Для выбранного дня повторно проверим адрес через минуту: курс мог
                // быть опубликован только что. Старые даты больше не меняются.
                var missLifetime = requestedDate >= DateOnly.FromDateTime(DateTime.Today)
                    ? TimeSpan.FromMinutes(1)
                    : TimeSpan.FromDays(30);
                _cache.Set(negativeCacheKey, true, missLifetime);
                _logger.LogDebug("ЦБ пока не опубликовал курс по адресу {Url}.", relativeUrl);
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                var status = response.StatusCode;
                var details = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new HttpRequestException(
                    $"Источник курсов вернул HTTP {(int)status} ({status}). {TrimDetails(details)}",
                    null,
                    status);
            }

            CbrDailyResponse? data;
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                data = await JsonSerializer.DeserializeAsync<CbrDailyResponse>(
                    stream,
                    JsonOptions,
                    cancellationToken);
            }
            catch (JsonException exception)
            {
                throw new HttpRequestException(
                    "Источник курсов вернул данные в неожиданном формате.", exception);
            }

            if (data?.Valute is null || data.Valute.Count == 0)
                return null;

            var rateDate = DateOnly.FromDateTime(data.Date.DateTime);
            if (rateDate > requestedDate)
            {
                _logger.LogDebug(
                    "Источник вернул курс на {RateDate}, который позже выбранной даты {RequestedDate}.",
                    rateDate,
                    requestedDate);
                return null;
            }

            var rates = new List<CurrencyRateDto>
            {
                new()
                {
                    Code = "RUB",
                    Name = "Российский рубль",
                    Nominal = 1,
                    Value = 1
                }
            };

            rates.AddRange(data.Valute.Values
                .Where(currency => currency.Nominal > 0 && !string.IsNullOrWhiteSpace(currency.CharCode))
                .Select(currency => new CurrencyRateDto
                {
                    Code = currency.CharCode,
                    Name = currency.Name,
                    Nominal = currency.Nominal,
                    Value = currency.Value
                }));

            _logger.LogInformation(
                "Получены курсы на {RateDate} для запроса {RequestedDate}. Валют: {Count}.",
                rateDate,
                requestedDate,
                rates.Count);

            return new CurrencyRatesDto
            {
                RequestedDate = requestedDate,
                RateDate = rateDate,
                Rates = rates
            };
        }
        finally
        {
            _requestThrottle.Release();
        }
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(
        string relativeUrl,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxRequestAttempts; attempt++)
        {
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(RequestTimeout);

            HttpResponseMessage response;
            try
            {
                // Вариант GetAsync по умолчанию дожидается загрузки тела ответа,
                // поэтому наш тайм-аут охватывает не только заголовки, но и JSON целиком.
                response = await _httpClient.GetAsync(relativeUrl, timeoutSource.Token);
                _lastCbrRequest = DateTimeOffset.UtcNow;
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                _lastCbrRequest = DateTimeOffset.UtcNow;
                if (attempt < MaxRequestAttempts)
                {
                    _logger.LogWarning(
                        "Тайм-аут при запросе {Url}, попытка {Attempt} из {TotalAttempts}.",
                        relativeUrl,
                        attempt,
                        MaxRequestAttempts);
                    await Task.Delay(RetryDelay, cancellationToken);
                    continue;
                }

                throw new HttpRequestException(
                    $"Сайт cbr-xml-daily.ru не ответил за {RequestTimeout.TotalSeconds:0} секунд. Проверьте подключение к интернету и повторите обновление.",
                    exception);
            }
            catch (HttpRequestException exception)
            {
                _lastCbrRequest = DateTimeOffset.UtcNow;
                if (attempt < MaxRequestAttempts)
                {
                    _logger.LogWarning(
                        exception,
                        "Ошибка соединения при запросе {Url}, попытка {Attempt} из {TotalAttempts}.",
                        relativeUrl,
                        attempt,
                        MaxRequestAttempts);
                    await Task.Delay(RetryDelay, cancellationToken);
                    continue;
                }

                throw new HttpRequestException(
                    $"Не удалось подключиться к сайту cbr-xml-daily.ru: {exception.Message}",
                    exception,
                    exception.StatusCode);
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
            {
                var status = response.StatusCode;
                response.Dispose();

                if (attempt < MaxRequestAttempts)
                {
                    await Task.Delay(RetryDelay, cancellationToken);
                    continue;
                }

                throw new HttpRequestException(
                    $"Сайт cbr-xml-daily.ru временно недоступен (HTTP {(int)status}). Попробуйте позже.",
                    null,
                    status);
            }

            return response;
        }

        throw new HttpRequestException("Не удалось получить ответ от cbr-xml-daily.ru.");
    }

    private static string TrimDetails(string value)
    {
        var normalized = value.Trim();
        return normalized.Length <= 250 ? normalized : normalized[..250];
    }
}

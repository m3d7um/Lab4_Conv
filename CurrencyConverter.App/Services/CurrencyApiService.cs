using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CurrencyConverter.Core.Interfaces;
using CurrencyConverter.Core.Models;

namespace CurrencyConverter.App.Services;

public sealed class CurrencyApiService : ICurrencyRatesService
{
    private readonly HttpClient _httpClient;

    public CurrencyApiService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<CurrencyRatesDto> GetRatesAsync(
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        var url = $"api/rates?date={date:yyyy-MM-dd}";
        HttpResponseMessage response;

        try
        {
            response = await _httpClient.GetAsync(url, cancellationToken);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException(
                "Локальный сервер не ответил вовремя. Убедитесь, что CurrencyConverter.Api запущен, и повторите обновление.",
                exception);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                var message = ReadApiMessage(body);

                if (response.StatusCode == HttpStatusCode.NotFound ||
                    response.StatusCode == HttpStatusCode.BadRequest)
                {
                    throw new InvalidOperationException(
                        message ?? "Сервер не смог найти курс для выбранной даты.");
                }

                throw new HttpRequestException(
                    message ?? $"Локальный сервер вернул ошибку HTTP {(int)response.StatusCode}.",
                    null,
                    response.StatusCode);
            }

            var result = await response.Content.ReadFromJsonAsync<CurrencyRatesDto>(
                cancellationToken: cancellationToken);

            return result ?? throw new InvalidOperationException("Сервер вернул пустой ответ.");
        }
    }

    private static string? ReadApiMessage(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("message", out var message)
                ? message.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

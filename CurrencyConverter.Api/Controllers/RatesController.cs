using CurrencyConverter.Core.Interfaces;
using CurrencyConverter.Core.Models;
using Microsoft.AspNetCore.Mvc;

namespace CurrencyConverter.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class RatesController : ControllerBase
{
    private readonly ICurrencyRatesService _ratesService;
    private readonly ILogger<RatesController> _logger;

    public RatesController(
        ICurrencyRatesService ratesService,
        ILogger<RatesController> logger)
    {
        _ratesService = ratesService;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<CurrencyRatesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<CurrencyRatesDto>> GetRates(
        [FromQuery] DateOnly? date,
        CancellationToken cancellationToken)
    {
        var requestedDate = date ?? DateOnly.FromDateTime(DateTime.Today);

        try
        {
            var rates = await _ratesService.GetRatesAsync(requestedDate, cancellationToken);
            return Ok(rates);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
        catch (InvalidOperationException exception)
        {
            return NotFound(new { message = exception.Message });
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning(exception, "Источник курсов недоступен для даты {Date}.", requestedDate);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = exception.Message,
                requestedDate
            });
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Истёк тайм-аут обработки запроса курсов на {Date}.", requestedDate);
            return StatusCode(StatusCodes.Status504GatewayTimeout, new
            {
                message = "Истекло время ожидания ответа от источника курсов. Попробуйте обновить данные позже.",
                requestedDate
            });
        }
        catch (OperationCanceledException)
        {

            _logger.LogDebug("Запрос курсов на {Date} отменён клиентом.", requestedDate);
            return StatusCode(499, new { message = "Запрос отменён клиентом." });
        }
    }
}

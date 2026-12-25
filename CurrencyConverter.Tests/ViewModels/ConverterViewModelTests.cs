using System.Globalization;
using CurrencyConverter.Core.Interfaces;
using CurrencyConverter.Core.Models;
using CurrencyConverter.Core.ViewModels;

namespace CurrencyConverter.Tests.ViewModels;

public sealed class ConverterViewModelTests
{
    private static CurrencyRatesDto CreateRates(DateOnly requestedDate, DateOnly? rateDate = null) => new()
    {
        RequestedDate = requestedDate,
        RateDate = rateDate ?? requestedDate,
        Rates =
        [
            new CurrencyRateDto { Code = "USD", Name = "Доллар США", Nominal = 1, Value = 90m },
            new CurrencyRateDto { Code = "EUR", Name = "Евро", Nominal = 1, Value = 100m },
            new CurrencyRateDto { Code = "GBP", Name = "Фунт стерлингов Соединённого Королевства", Nominal = 1, Value = 115m },
            new CurrencyRateDto { Code = "RUB", Name = "Российский рубль", Nominal = 1, Value = 1m }
        ]
    };

    private sealed class FakeSettingsStore : IConverterSettingsStore
    {
        public ConverterSettings? State { get; private set; }
        public ConverterSettings? Load() => State;
        public void Save(ConverterSettings settings) => State = settings;
    }

    private sealed class FakeRatesService : ICurrencyRatesService
    {
        public List<DateOnly> RequestedDates { get; } = [];
        public DateOnly? ReturnedRateDate { get; set; }
        public Exception? ExceptionToThrow { get; set; }

        public Task<CurrencyRatesDto> GetRatesAsync(DateOnly date, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestedDates.Add(date);
            if (ExceptionToThrow is not null)
                throw ExceptionToThrow;

            return Task.FromResult(CreateRates(date, ReturnedRateDate ?? date));
        }
    }

    private readonly FakeRatesService _service = new();
    private readonly FakeSettingsStore _settingsStore = new();
    private ConverterViewModel CreateViewModel() => new(_service, _settingsStore);

    private static decimal ReadAmount(string text)
    {
        if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value))
            return value;
        return decimal.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task LoadRates_SelectsDefaultCurrenciesAndCalculatesInitialAmount()
    {
        var viewModel = CreateViewModel();

        await viewModel.LoadRatesCommand.ExecuteAsync(null);

        Assert.Equal("USD", viewModel.FromCurrency?.Code);
        Assert.Equal("RUB", viewModel.ToCurrency?.Code);
        Assert.Equal(90m, ReadAmount(viewModel.AmountTo));
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task EditingSourceAmount_RecalculatesTargetAmount()
    {
        var viewModel = CreateViewModel();
        await viewModel.LoadRatesCommand.ExecuteAsync(null);

        viewModel.AmountFrom = "2";

        Assert.Equal(180m, ReadAmount(viewModel.AmountTo));
    }

    [Fact]
    public async Task EditingTargetAmount_RecalculatesSourceAmount()
    {
        var viewModel = CreateViewModel();
        await viewModel.LoadRatesCommand.ExecuteAsync(null);

        viewModel.AmountTo = "180";

        Assert.Equal(2m, ReadAmount(viewModel.AmountFrom));
    }

    [Fact]
    public async Task EditingAmount_AcceptsCommaAsDecimalSeparator()
    {
        var viewModel = CreateViewModel();
        await viewModel.LoadRatesCommand.ExecuteAsync(null);

        viewModel.AmountFrom = "1,5";

        Assert.Equal(135m, ReadAmount(viewModel.AmountTo));
    }

    [Fact]
    public async Task ChangingSourceCurrency_RecalculatesTargetAmount()
    {
        var viewModel = CreateViewModel();
        await viewModel.LoadRatesCommand.ExecuteAsync(null);

        viewModel.FromCurrency = viewModel.Currencies.Single(rate => rate.Code == "EUR");

        Assert.Equal(100m, ReadAmount(viewModel.AmountTo));
    }

    [Fact]
    public async Task ChangingTargetCurrency_RecalculatesTargetAmount()
    {
        var viewModel = CreateViewModel();
        await viewModel.LoadRatesCommand.ExecuteAsync(null);

        viewModel.ToCurrency = viewModel.Currencies.Single(rate => rate.Code == "EUR");

        Assert.Equal(0.9m, ReadAmount(viewModel.AmountTo));
    }

    [Fact]
    public async Task ChangingSelectedDate_RequestsRatesForThatDate()
    {
        var viewModel = CreateViewModel();
        await viewModel.LoadRatesCommand.ExecuteAsync(null);
        var selectedDate = DateTime.Today.AddDays(-6);

        viewModel.SelectedDate = selectedDate;

        Assert.Equal(DateOnly.FromDateTime(selectedDate), _service.RequestedDates[^1]);
    }

    [Fact]
    public async Task SelectingTomorrow_IsAllowedAndRequestsRatesForThatDate()
    {
        var viewModel = CreateViewModel();
        await viewModel.LoadRatesCommand.ExecuteAsync(null);

        var tomorrow = DateTime.Today.AddDays(1);
        Assert.True(viewModel.MaximumDate.Date >= tomorrow.Date);

        viewModel.SelectedDate = tomorrow;

        Assert.Equal(DateOnly.FromDateTime(tomorrow), _service.RequestedDates[^1]);
    }

    [Fact]
    public async Task MissingRateOnSelectedDate_ShowsActualPreviousDate()
    {
        var selectedDate = DateOnly.FromDateTime(DateTime.Today);
        _service.ReturnedRateDate = selectedDate.AddDays(-1);
        var viewModel = CreateViewModel();

        await viewModel.LoadRatesCommand.ExecuteAsync(null);

        Assert.Contains(selectedDate.ToString("dd.MM.yyyy"), viewModel.StatusMessage);
        Assert.Contains(selectedDate.AddDays(-1).ToString("dd.MM.yyyy"), viewModel.StatusMessage);
        Assert.Contains("предыдущий курс", viewModel.StatusMessage);
    }

    [Fact]
    public async Task ServiceFailure_ShowsErrorAndStopsLoadingIndicator()
    {
        _service.ExceptionToThrow = new HttpRequestException("Сервер недоступен");
        var viewModel = CreateViewModel();

        await viewModel.LoadRatesCommand.ExecuteAsync(null);

        Assert.Contains("Не удалось загрузить курсы", viewModel.StatusMessage);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task State_IsSavedAndRestoredAfterViewModelRecreation()
    {
        var viewModel = CreateViewModel();
        await viewModel.LoadRatesCommand.ExecuteAsync(null);

        var rememberedDate = DateTime.Today.AddDays(-3);
        viewModel.SelectedDate = rememberedDate;
        viewModel.AmountFrom = "2,5";
        viewModel.FromCurrency = viewModel.Currencies.Single(rate => rate.Code == "EUR");

        Assert.NotNull(_settingsStore.State);
        Assert.Equal(DateOnly.FromDateTime(rememberedDate), _settingsStore.State!.SelectedDate);
        Assert.Equal("2,5", _settingsStore.State.AmountFrom);
        Assert.Equal("EUR", _settingsStore.State.FromCurrencyCode);
        Assert.NotNull(_settingsStore.State.CachedRates);

        var restored = new ConverterViewModel(new FakeRatesService(), _settingsStore);

        Assert.Equal(rememberedDate.Date, restored.SelectedDate.Date);
        Assert.Equal("2,5", restored.AmountFrom);
        Assert.Equal("EUR", restored.FromCurrency?.Code);
        Assert.Equal("RUB", restored.ToCurrency?.Code);
        Assert.Contains(restored.Currencies, rate => rate.Code == "EUR");
        Assert.Equal(_settingsStore.State.AmountTo, restored.AmountTo);
    }

    [Fact]
    public async Task InvalidAmount_DoesNotOverwriteOtherField()
    {
        var viewModel = CreateViewModel();
        await viewModel.LoadRatesCommand.ExecuteAsync(null);
        var oldTarget = viewModel.AmountTo;

        viewModel.AmountFrom = "не число";

        Assert.Equal(oldTarget, viewModel.AmountTo);
    }
}

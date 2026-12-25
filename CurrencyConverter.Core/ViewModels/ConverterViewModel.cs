using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CurrencyConverter.Core.Interfaces;
using CurrencyConverter.Core.Models;

namespace CurrencyConverter.Core.ViewModels;

public partial class ConverterViewModel : ObservableObject
{
    private enum EditedAmount { Source, Target }

    private readonly ICurrencyRatesService _ratesService;
    private readonly IConverterSettingsStore _settingsStore;
    private CancellationTokenSource? _loadCancellation;
    private long _loadVersion;
    private bool _updatingAmounts;
    private bool _restoringSettings;
    private bool _isInitialized;
    private EditedAmount _lastEditedAmount = EditedAmount.Source;
    private CurrencyRatesDto? _cachedRates;
    private string _preferredFromCurrencyCode = "USD";
    private string _preferredToCurrencyCode = "RUB";

    [ObservableProperty]
    private ObservableCollection<CurrencyRateDto> currencies = new();

    [ObservableProperty]
    private CurrencyRateDto? fromCurrency;

    [ObservableProperty]
    private CurrencyRateDto? toCurrency;

    [ObservableProperty]
    private string amountFrom = "1";

    [ObservableProperty]
    private string amountTo = "1";

    [ObservableProperty]
    private DateTime selectedDate = DateTime.Today;

    [ObservableProperty]
    private DateTime minimumDate = new(1998, 1, 1);

    [ObservableProperty]
    // Allow selecting upcoming dates because the Central Bank may publish tomorrow's rate in advance.
    private DateTime maximumDate = DateTime.Today.AddDays(30);

    [ObservableProperty]
    private string statusMessage = "Выберите дату и загрузите курсы валют.";

    [ObservableProperty]
    private bool isBusy;

    public bool CanRefreshRates => !IsBusy;

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanRefreshRates));

    public ConverterViewModel(ICurrencyRatesService ratesService, IConverterSettingsStore settingsStore)
    {
        _ratesService = ratesService;
        _settingsStore = settingsStore;

        var saved = _settingsStore.Load();
        if (saved is not null)
        {
            _restoringSettings = true;
            SelectedDate = ClampSelectedDate(saved.SelectedDate.ToDateTime(TimeOnly.MinValue));
            AmountFrom = saved.AmountFrom ?? "1";
            AmountTo = saved.AmountTo ?? "1";
            _preferredFromCurrencyCode = string.IsNullOrWhiteSpace(saved.FromCurrencyCode) ? "USD" : saved.FromCurrencyCode;
            _preferredToCurrencyCode = string.IsNullOrWhiteSpace(saved.ToCurrencyCode) ? "RUB" : saved.ToCurrencyCode;
            _lastEditedAmount = saved.TargetWasLastEdited ? EditedAmount.Target : EditedAmount.Source;
            _cachedRates = saved.CachedRates;

            if (_cachedRates is not null && _cachedRates.RequestedDate == DateOnly.FromDateTime(SelectedDate))
            {
                ApplyRates(_cachedRates);
                StatusMessage = $"Сохранённые курсы на {_cachedRates.RateDate:dd.MM.yyyy}. Проверяем обновления...";
                RecalculateFromLastEditedAmount();
            }
            _restoringSettings = false;
        }

        _isInitialized = true;
    }

    [RelayCommand]
    private async Task LoadRatesAsync()
    {
        var version = Interlocked.Increment(ref _loadVersion);
        var requestedDate = DateOnly.FromDateTime(SelectedDate);
        var currentCancellation = new CancellationTokenSource();
        var previousCancellation = Interlocked.Exchange(ref _loadCancellation, currentCancellation);
        previousCancellation?.Cancel();

        IsBusy = true;
        StatusMessage = _cachedRates?.RequestedDate == requestedDate
            ? "Обновляем сохранённые курсы..."
            : "Загружаем курсы валют...";

        try
        {
            var result = await _ratesService.GetRatesAsync(requestedDate, currentCancellation.Token);
            if (currentCancellation.IsCancellationRequested || version != Volatile.Read(ref _loadVersion))
                return;

            _cachedRates = result;
            ApplyRates(result);

            StatusMessage = result.RateDate < result.RequestedDate
                ? $"На {result.RequestedDate:dd.MM.yyyy} курс не опубликован. Показан ближайший предыдущий курс: {result.RateDate:dd.MM.yyyy}."
                : $"Курсы на {result.RateDate:dd.MM.yyyy}.";

            RecalculateFromLastEditedAmount();
            SaveSettings();
        }
        catch (OperationCanceledException) when (currentCancellation.IsCancellationRequested)
        {
            // Запрос отменён, потому что пользователь выбрал другую дату.
        }
        catch (Exception exception)
        {
            if (version == Volatile.Read(ref _loadVersion))
                StatusMessage = _cachedRates?.RequestedDate == requestedDate
                    ? $"Не удалось обновить курсы. Показаны сохранённые данные: {exception.Message}"
                    : $"Не удалось загрузить курсы: {exception.Message}";
        }
        finally
        {
            if (version == Volatile.Read(ref _loadVersion))
            {
                IsBusy = false;
                Interlocked.CompareExchange(ref _loadCancellation, null, currentCancellation);
            }

            currentCancellation.Dispose();
        }
    }

    private void ApplyRates(CurrencyRatesDto result)
    {
        var oldFromCode = FromCurrency?.Code ?? _preferredFromCurrencyCode;
        var oldToCode = ToCurrency?.Code ?? _preferredToCurrencyCode;

        Currencies = new ObservableCollection<CurrencyRateDto>(
            result.Rates
                .Where(rate => rate.Nominal > 0 && rate.RatePerUnit > 0)
                .OrderBy(rate => rate.Code == "RUB" ? 0 : 1)
                .ThenBy(rate => rate.Name, StringComparer.CurrentCulture));

        FromCurrency = Currencies.FirstOrDefault(rate => rate.Code == oldFromCode)
            ?? Currencies.FirstOrDefault(rate => rate.Code == "USD")
            ?? Currencies.FirstOrDefault();

        ToCurrency = Currencies.FirstOrDefault(rate => rate.Code == oldToCode)
            ?? Currencies.FirstOrDefault(rate => rate.Code == "RUB")
            ?? Currencies.FirstOrDefault(rate => rate.Code != FromCurrency?.Code);

        if (FromCurrency is null || ToCurrency is null)
            throw new InvalidOperationException("Сервер не вернул достаточное количество валют.");

        _preferredFromCurrencyCode = FromCurrency.Code;
        _preferredToCurrencyCode = ToCurrency.Code;
    }

    partial void OnSelectedDateChanged(DateTime value)
    {
        if (!_isInitialized || _restoringSettings)
            return;

        if (value.Date < MinimumDate.Date)
        {
            SelectedDate = MinimumDate;
            return;
        }

        if (value.Date > MaximumDate.Date)
        {
            SelectedDate = MaximumDate;
            return;
        }

        SaveSettings();
        _ = LoadRatesCommand.ExecuteAsync(null);
    }

    partial void OnAmountFromChanged(string value)
    {
        if (_updatingAmounts || _restoringSettings)
            return;

        _lastEditedAmount = EditedAmount.Source;
        RecalculateFromLastEditedAmount();
        SaveSettings();
    }

    partial void OnAmountToChanged(string value)
    {
        if (_updatingAmounts || _restoringSettings)
            return;

        _lastEditedAmount = EditedAmount.Target;
        RecalculateFromLastEditedAmount();
        SaveSettings();
    }

    partial void OnFromCurrencyChanged(CurrencyRateDto? value)
    {
        if (_updatingAmounts || _restoringSettings)
            return;

        if (value is not null) _preferredFromCurrencyCode = value.Code;
        RecalculateFromLastEditedAmount();
        SaveSettings();
    }

    partial void OnToCurrencyChanged(CurrencyRateDto? value)
    {
        if (_updatingAmounts || _restoringSettings)
            return;

        if (value is not null) _preferredToCurrencyCode = value.Code;
        RecalculateFromLastEditedAmount();
        SaveSettings();
    }

    private void RecalculateFromLastEditedAmount()
    {
        if (FromCurrency is null || ToCurrency is null ||
            FromCurrency.RatePerUnit <= 0 || ToCurrency.RatePerUnit <= 0)
            return;

        var sourceText = _lastEditedAmount == EditedAmount.Source ? AmountFrom : AmountTo;
        if (!TryParseAmount(sourceText, out var amount))
            return;

        var converted = _lastEditedAmount == EditedAmount.Source
            ? amount * FromCurrency.RatePerUnit / ToCurrency.RatePerUnit
            : amount * ToCurrency.RatePerUnit / FromCurrency.RatePerUnit;

        _updatingAmounts = true;
        try
        {
            if (_lastEditedAmount == EditedAmount.Source)
                AmountTo = FormatAmount(converted);
            else
                AmountFrom = FormatAmount(converted);
        }
        finally
        {
            _updatingAmounts = false;
        }
    }

    private void SaveSettings()
    {
        if (!_isInitialized || _restoringSettings)
            return;

        _settingsStore.Save(new ConverterSettings
        {
            SelectedDate = DateOnly.FromDateTime(SelectedDate),
            AmountFrom = AmountFrom,
            AmountTo = AmountTo,
            FromCurrencyCode = FromCurrency?.Code ?? _preferredFromCurrencyCode,
            ToCurrencyCode = ToCurrency?.Code ?? _preferredToCurrencyCode,
            TargetWasLastEdited = _lastEditedAmount == EditedAmount.Target,
            CachedRates = _cachedRates
        });
    }

    private DateTime ClampSelectedDate(DateTime date)
    {
        var selected = date.Date;
        if (selected < MinimumDate.Date) return MinimumDate.Date;
        if (selected > MaximumDate.Date) return MaximumDate.Date;
        return selected;
    }

    private static bool TryParseAmount(string text, out decimal amount)
    {
        // Ввод с точкой или запятой трактуется как десятичный независимо от культуры ОС.
        var normalized = text.Trim()
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("\u00A0", string.Empty, StringComparison.Ordinal)
            .Replace("\u202F", string.Empty, StringComparison.Ordinal);

        var lastComma = normalized.LastIndexOf(',');
        var lastDot = normalized.LastIndexOf('.');
        if (lastComma >= 0 && lastDot >= 0)
        {
            if (lastComma > lastDot)
                normalized = normalized.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.');
            else
                normalized = normalized.Replace(",", string.Empty, StringComparison.Ordinal);
        }
        else
        {
            normalized = normalized.Replace(',', '.');
        }

        return decimal.TryParse(normalized,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out amount);
    }

    private static string FormatAmount(decimal value) =>
        value.ToString("0.##########", CultureInfo.CurrentCulture);
}

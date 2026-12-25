namespace CurrencyConverter.App;

internal static class AppSettings
{
#if ANDROID
    // Android Emulator: 10.0.2.2 — специальный адрес хост-компьютера.
    // Для физического телефона замените его на LAN-IP компьютера, где запущен API.
    public const string ApiBaseUrl = "http://10.0.2.2:5070/";
#else
    public const string ApiBaseUrl = "http://127.0.0.1:5070/";
#endif
}

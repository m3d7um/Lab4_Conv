#if WINDOWS
using System.Diagnostics;
#endif
using CurrencyConverter.App;

namespace CurrencyConverter.App.Services;

public sealed class ApiProcessService : IDisposable
{
    private readonly HttpClient _healthClient = new()
    {
        BaseAddress = new Uri(AppSettings.ApiBaseUrl),
        Timeout = TimeSpan.FromSeconds(2)
    };
#if WINDOWS
    private Process? _apiProcess;
#endif
    private bool _disposed;

    public ApiProcessService()
    {
#if WINDOWS
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
#endif
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
#if WINDOWS
        StartBundledWindowsApi();
#endif
        // При запуске из Visual Studio API можно стартовать отдельным проектом.
        // В Android API работает на компьютере-разработчике, адрес задан в AppSettings.
        for (var attempt = 0; attempt < 30; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var response = await _healthClient.GetAsync("health", cancellationToken);
                if (response.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
                // Сервер ещё запускается.
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Тайм-аут отдельной проверки готовности.
            }

            await Task.Delay(500, cancellationToken);
        }

        throw new TimeoutException(
            "Сервер курсов не отвечает. Запустите проект CurrencyConverter.Api и повторите попытку.");
    }

#if WINDOWS
    private void StartBundledWindowsApi()
    {
        if (_apiProcess is { HasExited: false })
            return;

        var apiPath = Path.Combine(AppContext.BaseDirectory, "Api", "CurrencyConverter.Api.exe");
        if (!File.Exists(apiPath))
            return; // Локальный запуск из IDE: API запускается отдельным startup-проектом.

        var startInfo = new ProcessStartInfo
        {
            FileName = apiPath,
            WorkingDirectory = Path.GetDirectoryName(apiPath)!,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        _apiProcess = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Не удалось запустить локальный API-сервер.");
    }
#endif

#if WINDOWS
    private void OnProcessExit(object? sender, EventArgs e) => StopApi();

    private void StopApi()
    {
        try
        {
            if (_apiProcess is { HasExited: false })
            {
                _apiProcess.Kill(entireProcessTree: true);
                _apiProcess.WaitForExit(3000);
            }
        }
        catch (InvalidOperationException)
        {
            // Процесс уже завершился.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // ОС уже завершает дочерний процесс.
        }
        finally
        {
            _apiProcess?.Dispose();
            _apiProcess = null;
        }
    }
#endif

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
#if WINDOWS
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        StopApi();
#endif
        _healthClient.Dispose();
    }
}

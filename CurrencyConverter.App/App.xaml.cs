using CurrencyConverter.App.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace CurrencyConverter.App;

public partial class App : Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        InitializeComponent();
        _services = services;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        // Resolve MainPage only after InitializeComponent() has loaded
        // Application.Resources from App.xaml.
        var mainPage = _services.GetRequiredService<MainPage>();
        return new Window(mainPage);
    }
}

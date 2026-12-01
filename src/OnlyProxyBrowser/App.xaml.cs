using Microsoft.Extensions.DependencyInjection;
using OnlyProxyBrowser.Views;

namespace OnlyProxyBrowser;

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
        var startup = _services.GetRequiredService<StartupPage>();
        return new Window(new NavigationPage(startup));
    }
}

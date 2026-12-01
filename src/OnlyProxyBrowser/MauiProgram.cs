using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls.Hosting;
using Microsoft.Maui.Hosting;
using OnlyProxyBrowser.Core.Networking;
using OnlyProxyBrowser.Services;
using OnlyProxyBrowser.Views;

namespace OnlyProxyBrowser;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>();

        builder.Services.AddSingleton<ProxyBridge>();
        builder.Services.AddSingleton<ProxyTunnelProbe>();
        builder.Services.AddSingleton<IBrowserProxyConfigurator, BrowserProxyConfigurator>();
        builder.Services.AddSingleton<BrowserSessionService>();
        builder.Services.AddSingleton<IProxyProfileStore, SecureProxyProfileStore>();
        builder.Services.AddTransient<StartupPage>();
        builder.Services.AddTransient<SetupPage>();
        builder.Services.AddTransient<BrowserPage>();

        return builder.Build();
    }
}

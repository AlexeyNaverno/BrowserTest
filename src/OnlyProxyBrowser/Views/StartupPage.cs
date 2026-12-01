using Microsoft.Extensions.DependencyInjection;
using OnlyProxyBrowser.Core.Models;
using OnlyProxyBrowser.Core.Networking;
using OnlyProxyBrowser.Services;

namespace OnlyProxyBrowser.Views;

/// <summary>
/// A local-only gate. It contains no WebView and never restores a URL before the proxy is verified.
/// </summary>
public sealed class StartupPage : ContentPage
{
    private readonly IProxyProfileStore _profileStore;
    private readonly BrowserSessionService _session;
    private readonly IServiceProvider _services;
    private bool _started;

    public StartupPage(IProxyProfileStore profileStore, BrowserSessionService session, IServiceProvider services)
    {
        _profileStore = profileStore;
        _session = session;
        _services = services;
        Title = "OnlyProxyBrowser";
        BackgroundColor = Color.FromArgb("#0B1220");
        Content = new VerticalStackLayout
        {
            Padding = new Thickness(24),
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new ActivityIndicator { IsRunning = true, Color = Color.FromArgb("#38BDF8") },
                new Label
                {
                    Text = "Проверяем сохранённый прокси. До проверки страницы не открываются.",
                    TextColor = Colors.White,
                    HorizontalTextAlignment = TextAlignment.Center
                }
            }
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_started)
            return;
        _started = true;

        ProxyProfile? profile = null;
        try
        {
            profile = await _profileStore.LoadAsync();
            if (profile is null)
            {
                ShowSetup(null, null);
                return;
            }

            await _session.StartAsync(profile);
            SetRoot(new BrowserPage(_session, _profileStore));
        }
        catch (ProxySessionStartException exception)
        {
            await _session.StopAsync();
            ShowSetup(profile, exception.Message);
        }
        catch (Exception)
        {
            await _session.StopAsync();
            ShowSetup(profile, "Не удалось безопасно прочитать настройки. Просмотр заблокирован.");
        }
    }

    private void ShowSetup(ProxyProfile? profile, string? message)
    {
        var page = _services.GetRequiredService<SetupPage>();
        page.Initialize(profile, message);
        SetRoot(page);
    }

    private static void SetRoot(Page page)
    {
        var window = Application.Current?.Windows.FirstOrDefault();
        if (window is not null)
            window.Page = new NavigationPage(page);
    }
}

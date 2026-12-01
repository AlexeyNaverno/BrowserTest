using OnlyProxyBrowser.Core.Models;
using OnlyProxyBrowser.Core.Networking;
using OnlyProxyBrowser.Services;

namespace OnlyProxyBrowser.Views;

public sealed class SetupPage : ContentPage
{
    private readonly IProxyProfileStore _profileStore;
    private readonly BrowserSessionService _session;
    private readonly Picker _kindPicker;
    private readonly Entry _hostEntry;
    private readonly Entry _portEntry;
    private readonly Entry _usernameEntry;
    private readonly Entry _passwordEntry;
    private readonly Label _statusLabel;
    private readonly Button _connectButton;
    private ProxyProfile? _initialProfile;
    private string? _initialMessage;

    public SetupPage(IProxyProfileStore profileStore, BrowserSessionService session)
    {
        _profileStore = profileStore;
        _session = session;
        Title = "Прокси";
        BackgroundColor = Color.FromArgb("#0B1220");

        _kindPicker = new Picker
        {
            Title = "Тип прокси",
            TextColor = Colors.White,
            TitleColor = Color.FromArgb("#94A3B8")
        };
        _kindPicker.Items.Add("HTTP proxy");
        _kindPicker.Items.Add("HTTPS proxy (TLS)");
        _kindPicker.Items.Add("SOCKS5");
        _kindPicker.SelectedIndex = 0;

        _hostEntry = CreateEntry("Хост или IP-адрес");
        _portEntry = CreateEntry("Порт");
        _portEntry.Keyboard = Keyboard.Numeric;
        _usernameEntry = CreateEntry("Логин (необязательно)");
        _passwordEntry = CreateEntry("Пароль (необязательно)");
        _passwordEntry.IsPassword = true;
        _statusLabel = new Label
        {
            TextColor = Color.FromArgb("#FCA5A5"),
            FontSize = 14
        };
        _connectButton = new Button
        {
            Text = "Проверить соединение и открыть",
            BackgroundColor = Color.FromArgb("#0284C7"),
            TextColor = Colors.White,
            CornerRadius = 10
        };
        _connectButton.Clicked += OnConnectClicked;

        var showPasswordButton = new Button
        {
            Text = "Показать/скрыть пароль",
            BackgroundColor = Colors.Transparent,
            TextColor = Color.FromArgb("#7DD3FC"),
            HorizontalOptions = LayoutOptions.Start
        };
        showPasswordButton.Clicked += (_, _) => _passwordEntry.IsPassword = !_passwordEntry.IsPassword;

        var fields = new VerticalStackLayout
        {
            Spacing = 12,
            Children =
            {
                new Label
                {
                    Text = "Настройте обязательный proxy",
                    FontSize = 24,
                    FontAttributes = FontAttributes.Bold,
                    TextColor = Colors.White
                },
                new Label
                {
                    Text = "Без работающего прокси вкладки не создаются. Системные настройки сети не меняются.",
                    TextColor = Color.FromArgb("#CBD5E1")
                },
                _kindPicker,
                _hostEntry,
                _portEntry,
                _usernameEntry,
                _passwordEntry,
                showPasswordButton,
                new Label
                {
                    Text = "HTTPS-proxy требует действительный сертификат. HTTP Basic не шифрует учётные данные; SOCKS5 принимает ASCII-логин/пароль до 255 знаков.",
                    TextColor = Color.FromArgb("#94A3B8"),
                    FontSize = 13
                },
                new Label
                {
                    Text = "В 0.0.1 JavaScript и загрузки выключены до прохождения сетевых тестов.",
                    TextColor = Color.FromArgb("#94A3B8"),
                    FontSize = 13
                },
                _statusLabel,
                _connectButton
            }
        };

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(22, 24),
                VerticalOptions = LayoutOptions.Center,
                Children = { fields }
            }
        };
    }

    public void Initialize(ProxyProfile? profile, string? message)
    {
        _initialProfile = profile;
        _initialMessage = message;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        ApplyInitialState();
    }

    private void ApplyInitialState()
    {
        if (_initialProfile is not null)
        {
            _kindPicker.SelectedIndex = _initialProfile.Kind switch
            {
                ProxyKind.Http => 0,
                ProxyKind.Https => 1,
                ProxyKind.Socks5 => 2,
                _ => 0
            };
            _hostEntry.Text = _initialProfile.Host;
            _portEntry.Text = _initialProfile.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _usernameEntry.Text = _initialProfile.Username;
            _passwordEntry.Text = _initialProfile.Password;
        }

        if (!string.IsNullOrWhiteSpace(_initialMessage))
            _statusLabel.Text = _initialMessage;

        _initialProfile = null;
        _initialMessage = null;
    }

    private async void OnConnectClicked(object? sender, EventArgs e)
    {
        if (_connectButton.IsEnabled is false)
            return;

        var scheme = _kindPicker.SelectedIndex switch
        {
            1 => "https",
            2 => "socks5",
            _ => "http"
        };
        if (!ProxyProfile.TryCreate(
                scheme,
                _hostEntry.Text,
                _portEntry.Text,
                _usernameEntry.Text,
                _passwordEntry.Text,
                out var profile,
                out var errors))
        {
            _statusLabel.Text = string.Join(Environment.NewLine, errors);
            return;
        }

        _connectButton.IsEnabled = false;
        _statusLabel.TextColor = Color.FromArgb("#7DD3FC");
        _statusLabel.Text = "Проверяем прокси и устанавливаем закрытый маршрут…";
        var sessionStarted = false;
        try
        {
            await _session.StartAsync(profile!);
            sessionStarted = true;
            await _profileStore.SaveAsync(profile!);

            var browser = new BrowserPage(_session, _profileStore);
            var window = Application.Current?.Windows.FirstOrDefault();
            if (window is null)
                throw new InvalidOperationException("Application window is not available.");
            window.Page = new NavigationPage(browser);
        }
        catch (ProxySessionStartException exception)
        {
            _statusLabel.TextColor = Color.FromArgb("#FCA5A5");
            _statusLabel.Text = exception.Message;
        }
        catch (Exception)
        {
            if (sessionStarted)
                await _session.StopAsync();
            _statusLabel.TextColor = Color.FromArgb("#FCA5A5");
            _statusLabel.Text = "Не удалось сохранить профиль в безопасном хранилище. Просмотр не запущен.";
        }
        finally
        {
            _connectButton.IsEnabled = true;
        }
    }

    private static Entry CreateEntry(string placeholder) => new()
    {
        Placeholder = placeholder,
        TextColor = Colors.White,
        PlaceholderColor = Color.FromArgb("#94A3B8"),
        BackgroundColor = Color.FromArgb("#172033"),
        ClearButtonVisibility = ClearButtonVisibility.WhileEditing
    };
}

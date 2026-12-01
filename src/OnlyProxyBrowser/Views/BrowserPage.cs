using Microsoft.Maui.Handlers;
using OnlyProxyBrowser.Core.Navigation;
using OnlyProxyBrowser.Core.Networking;
using OnlyProxyBrowser.Services;

namespace OnlyProxyBrowser.Views;

public sealed class BrowserPage : ContentPage
{
    private readonly BrowserSessionService _session;
    private readonly IProxyProfileStore _profileStore;
    private readonly List<BrowserTab> _tabs = [];
    private readonly Grid _webViewHost = new();
    private readonly Picker _tabPicker = new() { Title = "Вкладки" };
    private readonly Entry _addressEntry = new()
    {
        Placeholder = "https://example.com или поисковый запрос",
        Keyboard = Keyboard.Url,
        ReturnType = ReturnType.Go,
        ClearButtonVisibility = ClearButtonVisibility.WhileEditing
    };
    private readonly Label _statusLabel = new() { FontSize = 12 };
    private readonly Label _proxyLabel = new() { FontSize = 12 };
    private readonly Button _backButton = new() { Text = "←", WidthRequest = 42 };
    private readonly Button _forwardButton = new() { Text = "→", WidthRequest = 42 };
    private int _nextTabNumber;
    private bool _updatingPicker;

    public BrowserPage(BrowserSessionService session, IProxyProfileStore profileStore)
    {
        if (!session.IsReady)
            throw new InvalidOperationException("Browser views are unavailable until the proxy session is ready.");

        _session = session;
        _profileStore = profileStore;
        Title = "OnlyProxyBrowser";
        BackgroundColor = Color.FromArgb("#0B1220");
        BuildLayout();
        AddTab();
    }

    private void BuildLayout()
    {
        _addressEntry.Completed += async (_, _) => await NavigateCurrentAsync();
        _backButton.Clicked += (_, _) => CurrentTab?.View.GoBack();
        _forwardButton.Clicked += (_, _) => CurrentTab?.View.GoForward();
        _tabPicker.SelectedIndexChanged += (_, _) =>
        {
            if (!_updatingPicker && _tabPicker.SelectedIndex >= 0)
                SelectTab(_tabPicker.SelectedIndex);
        };

        var goButton = new Button { Text = "Открыть", WidthRequest = 88 };
        goButton.Clicked += async (_, _) => await NavigateCurrentAsync();
        var reloadButton = new Button { Text = "↻", WidthRequest = 42 };
        reloadButton.Clicked += (_, _) => CurrentTab?.View.Reload();
        var newTabButton = new Button { Text = "+", WidthRequest = 42 };
        newTabButton.Clicked += (_, _) => AddTab();
        var closeTabButton = new Button { Text = "×", WidthRequest = 42 };
        closeTabButton.Clicked += (_, _) => CloseCurrentTab();
        var changeProxyButton = new Button { Text = "Прокси", WidthRequest = 90 };
        changeProxyButton.Clicked += OnChangeProxyClicked;

        var topBar = new HorizontalStackLayout
        {
            Padding = new Thickness(8, 4),
            Spacing = 4,
            Children =
            {
                _backButton, _forwardButton, reloadButton, _tabPicker,
                newTabButton, closeTabButton, changeProxyButton
            }
        };
        var addressRow = new Grid
        {
            Padding = new Thickness(8, 2),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        addressRow.Children.Add(_addressEntry);
        addressRow.Children.Add(goButton);
        Grid.SetColumn(goButton, 1);

        var statusRow = new VerticalStackLayout
        {
            Padding = new Thickness(10, 2),
            Spacing = 2,
            Children = { _proxyLabel, _statusLabel }
        };
        _proxyLabel.Text = _session.ActiveProfile?.ToString() ?? "Прокси: не подключён";
        _proxyLabel.TextColor = Color.FromArgb("#7DD3FC");
        _statusLabel.Text = "JavaScript выключен. Все вкладки используют обязательный proxy.";
        _statusLabel.TextColor = Color.FromArgb("#CBD5E1");

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star)
            }
        };
        root.Children.Add(topBar);
        root.Children.Add(addressRow);
        root.Children.Add(statusRow);
        root.Children.Add(_webViewHost);
        Grid.SetRow(addressRow, 1);
        Grid.SetRow(statusRow, 2);
        Grid.SetRow(_webViewHost, 3);
        Content = root;
    }

    private BrowserTab? CurrentTab => _tabs.FirstOrDefault(tab => tab.IsSelected);

    private void AddTab()
    {
        if (_tabs.Count >= 8)
        {
            _statusLabel.Text = "Достигнут лимит: 8 вкладок.";
            return;
        }

        var webView = new WebView
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            IsVisible = false
        };
        var tab = new BrowserTab(++_nextTabNumber, webView);
        webView.Navigating += (_, args) =>
        {
            if (!BrowserUrlPolicy.IsAllowedWebUri(args.Url))
            {
                args.Cancel = true;
                _statusLabel.Text = "Заблокирована навигация вне HTTP/HTTPS.";
            }
        };
        webView.Navigated += (_, args) => OnNavigated(tab, args);
        webView.HandlerChanged += OnWebViewHandlerChanged;

        _tabs.Add(tab);
        _webViewHost.Children.Add(webView);
        _updatingPicker = true;
        _tabPicker.Items.Add($"Вкладка {tab.Number}");
        _tabPicker.SelectedIndex = _tabs.Count - 1;
        _updatingPicker = false;
        SelectTab(_tabs.Count - 1);
    }

    private void SelectTab(int index)
    {
        if (index < 0 || index >= _tabs.Count)
            return;

        for (var tabIndex = 0; tabIndex < _tabs.Count; tabIndex++)
        {
            var selected = tabIndex == index;
            _tabs[tabIndex].IsSelected = selected;
            _tabs[tabIndex].View.IsVisible = selected;
        }

        var current = _tabs[index];
        _addressEntry.Text = current.LastUrl;
        _backButton.IsEnabled = current.View.CanGoBack;
        _forwardButton.IsEnabled = current.View.CanGoForward;
        _updatingPicker = true;
        _tabPicker.SelectedIndex = index;
        _updatingPicker = false;
    }

    private void CloseCurrentTab()
    {
        if (_tabs.Count <= 1)
        {
            _statusLabel.Text = "Нельзя закрыть последнюю вкладку.";
            return;
        }

        var index = _tabs.FindIndex(tab => tab.IsSelected);
        if (index < 0)
            return;

        var tab = _tabs[index];
        tab.View.HandlerChanged -= OnWebViewHandlerChanged;
        _webViewHost.Children.Remove(tab.View);
        _tabs.RemoveAt(index);
        _updatingPicker = true;
        _tabPicker.Items.RemoveAt(index);
        _updatingPicker = false;
        SelectTab(Math.Min(index, _tabs.Count - 1));
    }

    private async Task NavigateCurrentAsync()
    {
        var tab = CurrentTab;
        if (tab is null)
            return;

        if (!BrowserUrlPolicy.TryResolveInput(_addressEntry.Text, out var uri, out var error))
        {
            _statusLabel.Text = error;
            return;
        }

        tab.LastUrl = uri!.AbsoluteUri;
        _addressEntry.Text = tab.LastUrl;
        _statusLabel.Text = "Загрузка через настроенный proxy…";
        if (tab.IsReady)
            tab.View.Source = new UrlWebViewSource { Url = uri.AbsoluteUri };
        else
            tab.PendingUri = uri;

        await Task.CompletedTask;
    }

    private void OnNavigated(BrowserTab tab, WebNavigatedEventArgs args)
    {
        tab.LastUrl = args.Url ?? tab.LastUrl;
        if (!tab.IsSelected)
            return;

        _addressEntry.Text = tab.LastUrl;
        _backButton.IsEnabled = tab.View.CanGoBack;
        _forwardButton.IsEnabled = tab.View.CanGoForward;
        _statusLabel.Text = args.Result == WebNavigationResult.Success
            ? "Страница загружена через proxy."
            : "Загрузка не удалась; прямой маршрут не используется.";
    }

    private async void OnWebViewHandlerChanged(object? sender, EventArgs e)
    {
        if (sender is not WebView webView || webView.Handler is not WebViewHandler handler)
            return;

        var tab = _tabs.FirstOrDefault(candidate => ReferenceEquals(candidate.View, webView));
        if (tab is null || tab.IsPreparing || tab.IsReady)
            return;
        tab.IsPreparing = true;

        try
        {
#if ANDROID
            var native = handler.PlatformView;
            native.Settings.JavaScriptEnabled = false;
            native.Settings.JavaScriptCanOpenWindowsAutomatically = false;
            native.Settings.SetSupportMultipleWindows(false);
            native.Settings.AllowFileAccess = false;
            native.Settings.AllowContentAccess = false;
            native.Settings.AllowFileAccessFromFileURLs = false;
            native.Settings.AllowUniversalAccessFromFileURLs = false;
            native.SetDownloadListener(new Platforms.Android.RejectDownloadListener());
#elif WINDOWS
            var native = handler.PlatformView;
            await native.EnsureCoreWebView2Async();
            var core = native.CoreWebView2 ?? throw new InvalidOperationException("WebView2 did not initialize.");
            core.Settings.IsScriptEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsWebMessageEnabled = false;
            core.NavigationStarting += (_, args) =>
            {
                if (!BrowserUrlPolicy.IsAllowedWebUri(args.Uri))
                    args.Cancel = true;
            };
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.DownloadStarting += (_, args) => args.Cancel = true;
#endif
            tab.IsReady = true;
            if (tab.PendingUri is not null)
            {
                tab.LastUrl = tab.PendingUri.AbsoluteUri;
                webView.Source = new UrlWebViewSource { Url = tab.PendingUri.AbsoluteUri };
                tab.PendingUri = null;
            }
        }
        catch (Exception)
        {
            tab.IsPreparing = false;
            tab.IsReady = false;
            if (tab.IsSelected)
                _statusLabel.Text = "Не удалось безопасно запустить WebView. Страница не открыта.";
        }
    }

    private async void OnChangeProxyClicked(object? sender, EventArgs e)
    {
        var accepted = await DisplayAlertAsync(
            "Сменить прокси",
            "Приложение удалит сохранённый профиль и закроется. После повторного запуска можно ввести новый proxy.",
            "Удалить и закрыть",
            "Отмена");
        if (!accepted)
            return;

        try
        {
            await _profileStore.RemoveAsync();
            await _session.StopAsync();
            await DisplayAlertAsync("Профиль удалён", "Запустите OnlyProxyBrowser снова, чтобы настроить новый proxy.", "ОК");
            Application.Current?.Quit();
        }
        catch (Exception)
        {
            _statusLabel.Text = "Не удалось удалить профиль из безопасного хранилища.";
        }
    }

    private sealed class BrowserTab(int number, WebView view)
    {
        public int Number { get; } = number;
        public WebView View { get; } = view;
        public bool IsSelected { get; set; }
        public bool IsPreparing { get; set; }
        public bool IsReady { get; set; }
        public string LastUrl { get; set; } = string.Empty;
        public Uri? PendingUri { get; set; }
    }
}

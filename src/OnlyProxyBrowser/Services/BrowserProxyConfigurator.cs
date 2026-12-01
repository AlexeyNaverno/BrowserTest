using OnlyProxyBrowser.Core.Networking;

namespace OnlyProxyBrowser.Services;

public sealed class BrowserProxyConfigurator : IBrowserProxyConfigurator
{
    public Task ApplyAsync(Uri localProxyUri, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!localProxyUri.IsAbsoluteUri ||
            !localProxyUri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
            !localProxyUri.Host.Equals("127.0.0.1", StringComparison.Ordinal) ||
            localProxyUri.Port is < 1 or > 65535 ||
            !string.IsNullOrEmpty(localProxyUri.UserInfo))
            throw new InvalidOperationException("Invalid local proxy endpoint.");

#if ANDROID
        return AndroidProxyOverride.ApplyAsync(localProxyUri, cancellationToken);
#elif WINDOWS
        var proxy = localProxyUri.GetLeftPart(UriPartial.Authority);
        var arguments = $"--proxy-server={proxy} --proxy-bypass-list=<-loopback> --disable-quic";
        var userDataDirectory = Path.Combine(FileSystem.AppDataDirectory, "WebView2Profile");
        Directory.CreateDirectory(userDataDirectory);

        // Set these before any WebView2 is constructed. The setup/startup pages contain no WebView,
        // and the browser page is created only after BrowserSessionService returns successfully.
        Environment.SetEnvironmentVariable(
            "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
            arguments,
            EnvironmentVariableTarget.Process);
        Environment.SetEnvironmentVariable(
            "WEBVIEW2_USER_DATA_FOLDER",
            userDataDirectory,
            EnvironmentVariableTarget.Process);
        return Task.CompletedTask;
#else
        throw new PlatformNotSupportedException("Only Android and Windows browser routing is supported.");
#endif
    }
}

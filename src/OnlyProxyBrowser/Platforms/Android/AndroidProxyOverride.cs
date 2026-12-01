#if ANDROID
using AndroidX.WebKit;
using Java.Lang;
using Java.Util.Concurrent;

namespace OnlyProxyBrowser.Services;

internal static class AndroidProxyOverride
{
    public static async Task ApplyAsync(Uri localProxyUri, CancellationToken cancellationToken)
    {
        if (!WebViewFeature.IsFeatureSupported(WebViewFeature.ProxyOverride))
            throw new PlatformNotSupportedException("This Android System WebView does not support proxy override.");

        var proxy = localProxyUri.GetLeftPart(UriPartial.Authority);
        var config = new ProxyConfig.Builder()!
            .AddProxyRule(proxy)!
            .RemoveImplicitRules()!
            .Build()!;

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ProxyController.Instance!.SetProxyOverride(
            config,
            new InlineExecutor(),
            new CompletionRunnable(() => completion.TrySetResult()));

        await completion.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
    }

    private sealed class InlineExecutor : Java.Lang.Object, IExecutor
    {
        public void Execute(IRunnable? command) => command?.Run();
    }

    private sealed class CompletionRunnable(Action callback) : Java.Lang.Object, IRunnable
    {
        public void Run() => callback();
    }
}
#endif

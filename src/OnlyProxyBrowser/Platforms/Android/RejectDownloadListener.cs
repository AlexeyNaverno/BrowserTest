#if ANDROID
using Android.Webkit;

namespace OnlyProxyBrowser.Platforms.Android;

/// <summary>Downloads stay blocked in 0.0.1; never hand the URL to Android's system downloader.</summary>
internal sealed class RejectDownloadListener : Java.Lang.Object, IDownloadListener
{
    public void OnDownloadStart(
        string? url,
        string? userAgent,
        string? contentDisposition,
        string? mimeType,
        long contentLength)
    {
        // Intentionally empty: no DownloadManager, external app, or direct URL handoff.
    }
}
#endif

using System.Net;
using OnlyProxyBrowser.Core.Models;
using Titanium.Web.Proxy;
using Titanium.Web.Proxy.Models;

namespace OnlyProxyBrowser.Core.Networking;

/// <summary>
/// In-process, loopback-only HTTP proxy. Its only egress route is an app-local relay that dials
/// the one explicitly configured HTTP, HTTPS or SOCKS5 upstream. TLS to HTTPS sites is passed
/// through as CONNECT and is never decrypted by this bridge.
/// </summary>
public sealed class ProxyBridge : IAsyncDisposable
{
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private ProxyServer? _server;
    private UpstreamProxyRelay? _upstreamRelay;

    public Uri? LocalProxyUri { get; private set; }
    public bool IsRunning => _server?.ProxyRunning == true;

    public async Task StartAsync(ProxyProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_server is not null)
                throw new ProxyBridgeException();

            UpstreamProxyRelay? relay = null;
            try
            {
                // Always keep Titanium's network dial pinned to a private loopback relay. Apart from
                // adding TLS for HTTPS proxies, this avoids the library's same-host proxy shortcut
                // ever making a direct socket connection to a site that resembles the upstream host.
                var upstreamRelay = new UpstreamProxyRelay(
                    profile.Host,
                    profile.Port,
                    useTls: profile.Kind == ProxyKind.Https);
                relay = upstreamRelay;
                await upstreamRelay.StartAsync(cancellationToken).ConfigureAwait(false);

                for (var attempt = 0; attempt < 3; attempt++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var server = new ProxyServer(
                        userTrustRootCertificate: false,
                        machineTrustRootCertificate: false,
                        trustRootCertificateAsAdmin: false);

                    try
                    {
                        var upstream = CreateUpstream(profile, upstreamRelay.LocalPort);
                        var endpoint = new ExplicitProxyEndPoint(IPAddress.Loopback, 0, decryptSsl: false);
                        endpoint.BeforeTunnelConnectRequest += (_, connectArgs) =>
                        {
                            // Titanium otherwise sends an optimistic CONNECT 200 before it opens the
                            // upstream tunnel. Preconnect so a successful response means the selected
                            // upstream accepted this route; an outage must fail before the browser starts
                            // a tunnel that cannot reach its destination.
                            connectArgs.EstablishServerConnectionBeforeResponse = true;
                            return Task.CompletedTask;
                        };

                        // Keep every outbound request on the one user-selected upstream. In particular,
                        // do not enable auto-detect/WPAD or the library's system-proxy integration.
                        server.ForwardToUpstreamGateway = false;
                        server.UpstreamProxyConfigurationScript = null;
                        server.NetworkFailureRetryAttempts = 0;
                        server.UpStreamHttpProxy = upstream;
                        server.UpStreamHttpsProxy = upstream;

                        // Crucially pass false: Titanium.Web.Proxy's default Start() may clear a stale
                        // operating-system proxy configuration. This app must never change OS settings.
                        server.AddEndPoint(endpoint);
                        server.Start(changeSystemProxySettings: false);

                        if (!server.ProxyRunning)
                            throw new InvalidOperationException("The local listener did not start.");

                        if (endpoint.Port is < 1 or > 65535)
                            throw new InvalidOperationException("The local listener did not receive a valid port.");

                        var localProxyUri = new Uri($"http://127.0.0.1:{endpoint.Port}", UriKind.Absolute);
                        _server = server;
                        _upstreamRelay = upstreamRelay;
                        LocalProxyUri = localProxyUri;
                        relay = null; // Ownership transfers to the running bridge.
                        return;
                    }
                    catch (OperationCanceledException)
                    {
                        server.Dispose();
                        throw;
                    }
                    catch (Exception)
                    {
                        server.Dispose();
                        if (attempt == 2)
                            throw;
                    }
                }

                throw new ProxyBridgeException();
            }
            catch (OperationCanceledException)
            {
                if (relay is not null)
                    await relay.DisposeAsync().ConfigureAwait(false);
                throw;
            }
            catch (Exception)
            {
                if (relay is not null)
                    await relay.DisposeAsync().ConfigureAwait(false);
                throw new ProxyBridgeException();
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var server = _server;
            var relay = _upstreamRelay;
            _server = null;
            _upstreamRelay = null;
            LocalProxyUri = null;

            try
            {
                if (server is not null)
                {
                    try
                    {
                        server.Stop();
                    }
                    finally
                    {
                        server.Dispose();
                    }
                }
            }
            finally
            {
                if (relay is not null)
                    await relay.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _lifecycleGate.Dispose();
    }

    private static ExternalProxy CreateUpstream(ProxyProfile profile, int relayPort)
    {
        var upstream = new ExternalProxy(IPAddress.Loopback.ToString(), relayPort)
        {
            ProxyType = profile.Kind == ProxyKind.Socks5 ? ExternalProxyType.Socks5 : ExternalProxyType.Http,
            ProxyDnsRequests = profile.Kind == ProxyKind.Socks5,
            BypassLocalhost = false
        };

        if (profile.HasCredentials)
        {
            upstream.UserName = profile.Username;
            upstream.Password = profile.Password;
        }

        return upstream;
    }
}

public sealed class ProxyBridgeException : Exception
{
    public ProxyBridgeException() : base("Не удалось запустить локальный proxy bridge.")
    {
    }
}

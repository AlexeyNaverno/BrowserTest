using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

namespace OnlyProxyBrowser.Core.Networking;

/// <summary>
/// A loopback-only byte relay that dials exactly one configured upstream proxy endpoint.
/// For HTTPS proxy profiles it wraps the outbound side in certificate-validated TLS; HTTP and
/// SOCKS5 proxy handshakes otherwise pass through unchanged. It never parses requests or dials origins.
/// </summary>
internal sealed class UpstreamProxyRelay : IAsyncDisposable
{
    private const int CopyBufferSize = 64 * 1024;
    private static readonly TimeSpan UpstreamHandshakeTimeout = TimeSpan.FromSeconds(20);

    private readonly string _upstreamHost;
    private readonly int _upstreamPort;
    private readonly bool _useTls;
    private readonly RemoteCertificateValidationCallback? _certificateValidationCallback;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<long, Task> _connections = new();
    private TcpListener? _listener;
    private Task? _acceptLoop;
    private long _nextConnectionId;
    private int _disposed;

    public UpstreamProxyRelay(
        string upstreamHost,
        int upstreamPort,
        bool useTls,
        RemoteCertificateValidationCallback? certificateValidationCallback = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(upstreamHost);
        if (upstreamPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(upstreamPort));

        _upstreamHost = upstreamHost;
        _upstreamPort = upstreamPort;
        _useTls = useTls;
        // Only the internal test assembly injects a callback; application construction leaves it null,
        // which preserves SslStream's normal certificate-chain and hostname validation.
        _certificateValidationCallback = certificateValidationCallback;
    }

    public int LocalPort { get; private set; }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (_listener is not null)
            throw new InvalidOperationException("The upstream proxy relay has already been started.");

        var listener = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            listener.Start(64);
            _listener = listener;
            LocalPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            _acceptLoop = AcceptLoopAsync(listener, _stop.Token);
            return Task.CompletedTask;
        }
        catch
        {
            listener.Stop();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _stop.Cancel();
        _listener?.Stop();

        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown.
            }
            catch (ObjectDisposedException)
            {
                // Normal shutdown after stopping the listener.
            }
        }

        var connections = _connections.Values.ToArray();
        if (connections.Length > 0)
            await Task.WhenAll(connections).ConfigureAwait(false);

        _listener = null;
        LocalPort = 0;
        _stop.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            client.NoDelay = true;
            var id = Interlocked.Increment(ref _nextConnectionId);
            var task = RelaySafelyAsync(client, cancellationToken);
            _connections.TryAdd(id, task);
            _ = RemoveWhenCompleteAsync(id, task);
        }
    }

    private async Task RelaySafelyAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                using var setupTimeout = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    CancellationToken.None);
                setupTimeout.CancelAfter(UpstreamHandshakeTimeout);

                using var upstreamClient = new TcpClient();
                await upstreamClient.ConnectAsync(_upstreamHost, _upstreamPort, setupTimeout.Token).ConfigureAwait(false);
                upstreamClient.NoDelay = true;

                SslStream? secureStream = null;
                try
                {
                    var upstreamStream = (Stream)upstreamClient.GetStream();
                    if (_useTls)
                    {
                        secureStream = new SslStream(
                            upstreamClient.GetStream(),
                            leaveInnerStreamOpen: false,
                            userCertificateValidationCallback: _certificateValidationCallback);
                        var options = new SslClientAuthenticationOptions
                        {
                            TargetHost = _upstreamHost,
                            EnabledSslProtocols = SslProtocols.None
                        };
                        await secureStream.AuthenticateAsClientAsync(options, setupTimeout.Token).ConfigureAwait(false);
                        upstreamStream = secureStream;
                    }

                    using var relayCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken,
                        CancellationToken.None);
                    var clientStream = client.GetStream();
                    var clientToProxy = clientStream.CopyToAsync(upstreamStream, CopyBufferSize, relayCancellation.Token);
                    var proxyToClient = upstreamStream.CopyToAsync(clientStream, CopyBufferSize, relayCancellation.Token);

                    await Task.WhenAny(clientToProxy, proxyToClient).ConfigureAwait(false);
                    relayCancellation.Cancel();
                    try
                    {
                        await Task.WhenAll(clientToProxy, proxyToClient).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (relayCancellation.IsCancellationRequested)
                    {
                        // One side closed or the bridge is shutting down; close the paired connection.
                    }
                    catch (IOException)
                    {
                        // A peer closed the tunnel.
                    }
                    catch (SocketException)
                    {
                        // A peer closed the tunnel.
                    }
                }
                finally
                {
                    if (secureStream is not null)
                        await secureStream.DisposeAsync().ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Normal bridge shutdown.
            }
            catch (Exception)
            {
                // Fail closed without logging proxy credentials, request data, or remote responses.
            }
        }
    }

    private async Task RemoveWhenCompleteAsync(long id, Task connection)
    {
        try
        {
            await connection.ConfigureAwait(false);
        }
        finally
        {
            _connections.TryRemove(id, out _);
        }
    }
}

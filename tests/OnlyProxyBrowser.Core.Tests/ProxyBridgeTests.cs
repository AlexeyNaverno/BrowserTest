using System.Net;
using System.Net.Sockets;
using System.Text;
using OnlyProxyBrowser.Core.Models;
using OnlyProxyBrowser.Core.Networking;
using Xunit;

namespace OnlyProxyBrowser.Core.Tests;

public sealed class ProxyBridgeTests
{
    [Fact]
    public async Task HttpUpstreamCarriesCredentialsWhenDestinationMatchesUpstreamAddress()
    {
        await using var fakeProxy = new FakeHttpProxy();
        var upstreamRequest = fakeProxy.ServeOneAsync();
        Assert.True(ProxyProfile.TryCreate(
            "http", "127.0.0.1", fakeProxy.Port.ToString(), "alice", "secret", out var profile, out _));

        await using var bridge = new ProxyBridge();
        await bridge.StartAsync(profile!);
        using var browser = new TcpClient();
        await browser.ConnectAsync(IPAddress.Loopback, bridge.LocalProxyUri!.Port);

        var request = $"GET http://127.0.0.1:{fakeProxy.Port}/proxy-target HTTP/1.1\r\n" +
                      $"Host: 127.0.0.1:{fakeProxy.Port}\r\n" +
                      "Connection: close\r\n\r\n";
        await browser.GetStream().WriteAsync(Encoding.ASCII.GetBytes(request));

        var received = await upstreamRequest.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(
            received.StartsWith($"GET http://127.0.0.1:{fakeProxy.Port}/proxy-target HTTP/1.1", StringComparison.Ordinal),
            $"Expected an absolute-form request through the upstream proxy, got: {received}");
        Assert.Contains(
            "Proxy-Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("alice:secret")),
            received,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConnectProbeUsesTheConfiguredUpstreamAndCredentials()
    {
        await using var fakeProxy = new FakeHttpProxy();
        var upstreamRequest = fakeProxy.ServeOneAsync();
        Assert.True(ProxyProfile.TryCreate(
            "http", "127.0.0.1", fakeProxy.Port.ToString(), "alice", "secret", out var profile, out _));

        await using var bridge = new ProxyBridge();
        await bridge.StartAsync(profile!);
        await new ProxyTunnelProbe().VerifyAsync(bridge.LocalProxyUri!);

        var received = await upstreamRequest.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(received.StartsWith("CONNECT example.com:443 HTTP/1.1", StringComparison.Ordinal));
        Assert.Contains(
            "Proxy-Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("alice:secret")),
            received,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Socks5UsesRfc1929CredentialsAndRemoteDestinationDns()
    {
        await using var fakeProxy = new FakeSocks5Proxy();
        var upstreamTask = fakeProxy.ServeOneAsync();
        Assert.True(ProxyProfile.TryCreate(
            "socks5", "127.0.0.1", fakeProxy.Port.ToString(), "alice", "secret", out var profile, out _));

        await using var bridge = new ProxyBridge();
        await bridge.StartAsync(profile!);
        await new ProxyTunnelProbe().VerifyAsync(bridge.LocalProxyUri!);

        var captured = await upstreamTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("alice", captured.Username);
        Assert.Equal("secret", captured.Password);
        Assert.Equal("example.com", captured.TargetHost);
        Assert.Equal(443, captured.TargetPort);
    }

    [Fact]
    public async Task UnreachableUpstreamDoesNotFallBackToAnOriginSocket()
    {
        var origin = new TcpListener(IPAddress.Loopback, 0);
        origin.Start();
        try
        {
            var originPort = ((IPEndPoint)origin.LocalEndpoint).Port;
            var unavailableProxyPort = FindClosedPort();
            Assert.True(ProxyProfile.TryCreate(
                "http", "127.0.0.1", unavailableProxyPort.ToString(), "", "", out var profile, out _));

            await using var bridge = new ProxyBridge();
            await bridge.StartAsync(profile!);

            using var acceptTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var possibleDirectConnection = origin.AcceptTcpClientAsync(acceptTimeout.Token).AsTask();
            using var browser = new TcpClient();
            await browser.ConnectAsync(IPAddress.Loopback, bridge.LocalProxyUri!.Port);
            var request = $"GET http://127.0.0.1:{originPort}/must-not-be-direct HTTP/1.1\r\n" +
                          $"Host: 127.0.0.1:{originPort}\r\n" +
                          "Connection: close\r\n\r\n";
            await browser.GetStream().WriteAsync(Encoding.ASCII.GetBytes(request));

            try
            {
                using var accepted = await possibleDirectConnection;
                Assert.True(false, "The origin accepted a direct connection while the proxy was unreachable.");
            }
            catch (OperationCanceledException)
            {
                // No direct TCP connection reached the origin during the observation window.
            }
        }
        finally
        {
            origin.Stop();
        }
    }

    private static int FindClosedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    private sealed class FakeSocks5Proxy : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _shutdown = new();

        public FakeSocks5Proxy()
        {
            _listener.Start(8);
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        }

        public int Port { get; }

        public async Task<Socks5Capture> ServeOneAsync()
        {
            using var client = await _listener.AcceptTcpClientAsync(_shutdown.Token).ConfigureAwait(false);
            var stream = client.GetStream();

            var greeting = new byte[2];
            await stream.ReadExactlyAsync(greeting.AsMemory(), _shutdown.Token).ConfigureAwait(false);
            Assert.Equal((byte)5, greeting[0]);
            var methods = new byte[greeting[1]];
            await stream.ReadExactlyAsync(methods.AsMemory(), _shutdown.Token).ConfigureAwait(false);
            Assert.Contains((byte)2, methods);
            await stream.WriteAsync(new byte[] { 5, 2 }, _shutdown.Token).ConfigureAwait(false);

            var authHeader = new byte[2];
            await stream.ReadExactlyAsync(authHeader.AsMemory(), _shutdown.Token).ConfigureAwait(false);
            Assert.Equal((byte)1, authHeader[0]);
            var usernameBytes = new byte[authHeader[1]];
            await stream.ReadExactlyAsync(usernameBytes.AsMemory(), _shutdown.Token).ConfigureAwait(false);
            var passwordLength = new byte[1];
            await stream.ReadExactlyAsync(passwordLength.AsMemory(), _shutdown.Token).ConfigureAwait(false);
            var passwordBytes = new byte[passwordLength[0]];
            await stream.ReadExactlyAsync(passwordBytes.AsMemory(), _shutdown.Token).ConfigureAwait(false);
            await stream.WriteAsync(new byte[] { 1, 0 }, _shutdown.Token).ConfigureAwait(false);

            var requestHeader = new byte[4];
            await stream.ReadExactlyAsync(requestHeader.AsMemory(), _shutdown.Token).ConfigureAwait(false);
            Assert.Equal((byte)5, requestHeader[0]);
            Assert.Equal((byte)1, requestHeader[1]);
            Assert.Equal((byte)0, requestHeader[2]);

            string targetHost;
            switch (requestHeader[3])
            {
                case 1:
                {
                    var address = new byte[4];
                    await stream.ReadExactlyAsync(address.AsMemory(), _shutdown.Token).ConfigureAwait(false);
                    targetHost = new IPAddress(address).ToString();
                    break;
                }
                case 3:
                {
                    var length = new byte[1];
                    await stream.ReadExactlyAsync(length.AsMemory(), _shutdown.Token).ConfigureAwait(false);
                    var domain = new byte[length[0]];
                    await stream.ReadExactlyAsync(domain.AsMemory(), _shutdown.Token).ConfigureAwait(false);
                    targetHost = Encoding.ASCII.GetString(domain);
                    break;
                }
                case 4:
                {
                    var address = new byte[16];
                    await stream.ReadExactlyAsync(address.AsMemory(), _shutdown.Token).ConfigureAwait(false);
                    targetHost = new IPAddress(address).ToString();
                    break;
                }
                default:
                    throw new InvalidDataException("Unexpected SOCKS5 address type.");
            }

            var portBytes = new byte[2];
            await stream.ReadExactlyAsync(portBytes.AsMemory(), _shutdown.Token).ConfigureAwait(false);
            var targetPort = (portBytes[0] << 8) | portBytes[1];
            await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 0 }, _shutdown.Token)
                .ConfigureAwait(false);
            await stream.FlushAsync(_shutdown.Token).ConfigureAwait(false);

            using var closeTimeout = CancellationTokenSource.CreateLinkedTokenSource(
                _shutdown.Token,
                CancellationToken.None);
            closeTimeout.CancelAfter(TimeSpan.FromSeconds(5));
            var oneByte = new byte[1];
            try
            {
                while (await stream.ReadAsync(oneByte.AsMemory(), closeTimeout.Token).ConfigureAwait(false) > 0)
                {
                    // The probe sends no tunneled payload; wait for it to close the CONNECT tunnel.
                }
            }
            catch (OperationCanceledException) when (closeTimeout.IsCancellationRequested)
            {
                // Bound the mock server lifetime if the client does not close cleanly.
            }

            return new Socks5Capture(
                Encoding.ASCII.GetString(usernameBytes),
                Encoding.ASCII.GetString(passwordBytes),
                targetHost,
                targetPort);
        }

        public ValueTask DisposeAsync()
        {
            _shutdown.Cancel();
            _listener.Stop();
            _shutdown.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed record Socks5Capture(string Username, string Password, string TargetHost, int TargetPort);

    private sealed class FakeHttpProxy : IAsyncDisposable
    {
        private const int MaximumHeaderBytes = 16 * 1024;
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _shutdown = new();

        public FakeHttpProxy()
        {
            _listener.Start(8);
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        }

        public int Port { get; }

        public async Task<string> ServeOneAsync()
        {
            using var client = await _listener.AcceptTcpClientAsync(_shutdown.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();
            var request = await ReadHeaderAsync(stream, _shutdown.Token).ConfigureAwait(false);
            var status = request.StartsWith("CONNECT ", StringComparison.Ordinal)
                ? "HTTP/1.1 200 Connection Established\r\n\r\n"
                : "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(status), _shutdown.Token).ConfigureAwait(false);
            await stream.FlushAsync(_shutdown.Token).ConfigureAwait(false);
            return request;
        }

        public ValueTask DisposeAsync()
        {
            _shutdown.Cancel();
            _listener.Stop();
            _shutdown.Dispose();
            return ValueTask.CompletedTask;
        }

        private static async Task<string> ReadHeaderAsync(Stream stream, CancellationToken cancellationToken)
        {
            using var buffer = new MemoryStream();
            var oneByte = new byte[1];
            while (buffer.Length < MaximumHeaderBytes)
            {
                var count = await stream.ReadAsync(oneByte.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (count == 0)
                    break;

                buffer.WriteByte(oneByte[0]);
                var bytes = buffer.GetBuffer();
                var length = (int)buffer.Length;
                if (length >= 4 &&
                    bytes[length - 4] == 13 && bytes[length - 3] == 10 &&
                    bytes[length - 2] == 13 && bytes[length - 1] == 10)
                    return Encoding.ASCII.GetString(bytes, 0, length);
            }

            throw new InvalidDataException("The upstream proxy request header was not complete.");
        }
    }
}

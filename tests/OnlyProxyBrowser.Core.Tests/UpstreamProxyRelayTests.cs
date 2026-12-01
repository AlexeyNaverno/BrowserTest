using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using OnlyProxyBrowser.Core.Networking;
using Xunit;

namespace OnlyProxyBrowser.Core.Tests;

public sealed class UpstreamProxyRelayTests
{
    [Fact]
    public async Task PlainRelayForwardsBytesWithoutChangingTheProxyProtocol()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var upstreamPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            var payload = Encoding.ASCII.GetBytes("GET http://example.test/ HTTP/1.1\r\nHost: example.test\r\n\r\n");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var echoTask = EchoPlainOnceAsync(listener, payload, timeout.Token);

            await using var relay = new UpstreamProxyRelay("127.0.0.1", upstreamPort, useTls: false);
            await relay.StartAsync(timeout.Token);
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, relay.LocalPort, timeout.Token);
            var stream = client.GetStream();
            await stream.WriteAsync(payload.AsMemory(), timeout.Token);
            var echoed = new byte[payload.Length];
            await stream.ReadExactlyAsync(echoed.AsMemory(), timeout.Token);

            Assert.Equal(payload, echoed);
            Assert.Equal(Encoding.ASCII.GetString(payload), await echoTask);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task HttpsRelayWrapsProxyBytesInTls()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var certificate = CreateLoopbackServerCertificate();
        try
        {
            var upstreamPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            var payload = Encoding.ASCII.GetBytes("CONNECT example.test:443 HTTP/1.1\r\nHost: example.test:443\r\n\r\n");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var echoTask = EchoTlsOnceAsync(listener, certificate, payload, timeout.Token);

            await using var relay = new UpstreamProxyRelay(
                "127.0.0.1",
                upstreamPort,
                useTls: true,
                certificateValidationCallback: (_, remoteCertificate, _, _) => remoteCertificate is not null);
            await relay.StartAsync(timeout.Token);
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, relay.LocalPort, timeout.Token);
            var stream = client.GetStream();
            await stream.WriteAsync(payload.AsMemory(), timeout.Token);
            var echoed = new byte[payload.Length];
            await stream.ReadExactlyAsync(echoed.AsMemory(), timeout.Token);

            Assert.Equal(payload, echoed);
            Assert.Equal(Encoding.ASCII.GetString(payload), await echoTask);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task UntrustedHttpsProxyCertificateDoesNotOpenTheRelay()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var certificate = CreateLoopbackServerCertificate();
        try
        {
            var upstreamPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var observedPayload = ObserveTlsPayloadAsync(listener, certificate, timeout.Token);

            // Production construction supplies no validation callback, so the self-signed certificate
            // must be rejected by the platform's normal trust and hostname checks.
            await using var relay = new UpstreamProxyRelay("127.0.0.1", upstreamPort, useTls: true);
            await relay.StartAsync(timeout.Token);
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, relay.LocalPort, timeout.Token);
            var stream = client.GetStream();
            try
            {
                await stream.WriteAsync(Encoding.ASCII.GetBytes("must-not-reach-proxy"), timeout.Token);
            }
            catch (IOException)
            {
                // The relay may close the local socket as soon as TLS validation fails.
            }

            Assert.False(await observedPayload.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task<string> EchoPlainOnceAsync(
        TcpListener listener,
        byte[] expected,
        CancellationToken cancellationToken)
    {
        using var client = await listener.AcceptTcpClientAsync(cancellationToken);
        var stream = client.GetStream();
        var received = new byte[expected.Length];
        await stream.ReadExactlyAsync(received.AsMemory(), cancellationToken);
        await stream.WriteAsync(received.AsMemory(), cancellationToken);
        return Encoding.ASCII.GetString(received);
    }

    private static async Task<string> EchoTlsOnceAsync(
        TcpListener listener,
        X509Certificate2 certificate,
        byte[] expected,
        CancellationToken cancellationToken)
    {
        using var client = await listener.AcceptTcpClientAsync(cancellationToken);
        await using var stream = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
        await stream.AuthenticateAsServerAsync(
            new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                EnabledSslProtocols = SslProtocols.None
            },
            cancellationToken);
        var received = new byte[expected.Length];
        await stream.ReadExactlyAsync(received.AsMemory(), cancellationToken);
        await stream.WriteAsync(received.AsMemory(), cancellationToken);
        await stream.FlushAsync(cancellationToken);
        return Encoding.ASCII.GetString(received);
    }

    private static async Task<bool> ObserveTlsPayloadAsync(
        TcpListener listener,
        X509Certificate2 certificate,
        CancellationToken cancellationToken)
    {
        using var client = await listener.AcceptTcpClientAsync(cancellationToken);
        await using var stream = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
        try
        {
            await stream.AuthenticateAsServerAsync(
                new SslServerAuthenticationOptions
                {
                    ServerCertificate = certificate,
                    EnabledSslProtocols = SslProtocols.None
                },
                cancellationToken);
            var oneByte = new byte[1];
            return await stream.ReadAsync(oneByte.AsMemory(), cancellationToken) > 0;
        }
        catch (AuthenticationException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static X509Certificate2 CreateLoopbackServerCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256);
        var subjectAlternativeNames = new SubjectAlternativeNameBuilder();
        subjectAlternativeNames.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(subjectAlternativeNames.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        var enhancedKeyUsage = new OidCollection
        {
            new("1.3.6.1.5.5.7.3.1")
        };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(enhancedKeyUsage, critical: false));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
    }
}

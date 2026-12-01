using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OnlyProxyBrowser.Core.Networking;

/// <summary>
/// Checks the configured route by requesting a CONNECT tunnel through the local bridge.
/// It never makes an origin connection itself.
/// </summary>
public sealed class ProxyTunnelProbe
{
    private const int MaximumResponseHeaderBytes = 16 * 1024;
    private static readonly byte[] HeaderTerminator = "\r\n\r\n"u8.ToArray();

    public async Task VerifyAsync(Uri localProxyUri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(localProxyUri);
        if (!localProxyUri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
            !localProxyUri.Host.Equals("127.0.0.1", StringComparison.Ordinal) ||
            localProxyUri.Port is < 1 or > 65535 ||
            !string.IsNullOrEmpty(localProxyUri.UserInfo))
            throw new ProxyTunnelProbeException();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        using var client = new TcpClient(AddressFamily.InterNetwork);

        try
        {
            await client.ConnectAsync(IPAddress.Loopback, localProxyUri.Port, linked.Token).ConfigureAwait(false);
            await using var stream = client.GetStream();
            var request = Encoding.ASCII.GetBytes(
                "CONNECT example.com:443 HTTP/1.1\r\n" +
                "Host: example.com:443\r\n" +
                "Proxy-Connection: keep-alive\r\n\r\n");
            await stream.WriteAsync(request, linked.Token).ConfigureAwait(false);
            await stream.FlushAsync(linked.Token).ConfigureAwait(false);

            var header = await ReadHeaderAsync(stream, linked.Token).ConfigureAwait(false);
            var firstLine = header.Split("\r\n", 2, StringSplitOptions.None)[0];
            var parts = firstLine.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !int.TryParse(parts[1], out var statusCode) || statusCode != 200)
                throw new ProxyTunnelProbeException();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ProxyTunnelProbeException();
        }
        catch (ProxyTunnelProbeException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new ProxyTunnelProbeException();
        }
    }

    private static async Task<string> ReadHeaderAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        using var response = new MemoryStream();
        var buffer = new byte[1024];
        while (response.Length < MaximumResponseHeaderBytes)
        {
            var remaining = MaximumResponseHeaderBytes - (int)response.Length;
            var count = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), cancellationToken)
                .ConfigureAwait(false);
            if (count == 0)
                break;

            response.Write(buffer, 0, count);
            var bytes = response.GetBuffer();
            if (ContainsHeaderTerminator(bytes, (int)response.Length))
                return Encoding.ASCII.GetString(bytes, 0, (int)response.Length);
        }

        throw new ProxyTunnelProbeException();
    }

    private static bool ContainsHeaderTerminator(byte[] bytes, int length)
    {
        for (var index = 0; index <= length - HeaderTerminator.Length; index++)
        {
            if (bytes[index] == 13 && bytes[index + 1] == 10 &&
                bytes[index + 2] == 13 && bytes[index + 3] == 10)
                return true;
        }

        return false;
    }
}

public sealed class ProxyTunnelProbeException : Exception
{
    public ProxyTunnelProbeException() : base("Прокси не открыл проверочный HTTPS-туннель.")
    {
    }
}

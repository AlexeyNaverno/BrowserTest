using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace OnlyProxyBrowser.Core.Models;

public enum ProxyKind
{
    Http,
    Https,
    Socks5
}

/// <summary>
/// A validated upstream profile. Its string representation is always redacted.
/// </summary>
public sealed class ProxyProfile
{
    private ProxyProfile(ProxyKind kind, string host, int port, string username, string password)
    {
        Kind = kind;
        Host = host;
        Port = port;
        Username = username;
        Password = password;
    }

    public ProxyKind Kind { get; }
    public string Host { get; }
    public int Port { get; }
    public string Username { get; }
    public string Password { get; }
    public bool HasCredentials => Username.Length > 0;
    public string Scheme => Kind switch
    {
        ProxyKind.Http => "http",
        ProxyKind.Https => "https",
        ProxyKind.Socks5 => "socks5",
        _ => throw new ArgumentOutOfRangeException(nameof(Kind))
    };

    /// <summary>Safe for status UI; never includes user credentials.</summary>
    public string RedactedEndpoint
    {
        get
        {
            var host = Host.Contains(':') ? $"[{Host}]" : Host;
            return $"{Scheme}://{host}:{Port}";
        }
    }

    public override string ToString() => $"{RedactedEndpoint} (credentials: {(HasCredentials ? "set" : "none")})";

    public static bool TryCreate(
        string? kindText,
        string? hostText,
        string? portText,
        string? usernameText,
        string? passwordText,
        out ProxyProfile? profile,
        out IReadOnlyList<string> errors)
    {
        profile = null;
        var messages = new List<string>();
        var kindValue = (kindText ?? string.Empty).Trim().ToLowerInvariant();
        var kindValid = kindValue switch
        {
            "http" => true,
            "https" => true,
            "socks5" => true,
            _ => false
        };
        var kind = kindValue switch
        {
            "https" => ProxyKind.Https,
            "socks5" => ProxyKind.Socks5,
            _ => ProxyKind.Http
        };
        if (!kindValid)
            messages.Add("Выберите HTTP, HTTPS или SOCKS5.");

        var hostValid = TryNormalizeHost(hostText, out var host);
        if (!hostValid)
            messages.Add("Введите корректное имя хоста, IPv4 или IPv6 без схемы и порта.");

        var portValid = int.TryParse(
            (portText ?? string.Empty).Trim(),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var port) && port is >= 1 and <= 65535;
        if (!portValid)
            messages.Add("Порт должен быть целым числом от 1 до 65535.");

        var username = usernameText ?? string.Empty;
        var password = passwordText ?? string.Empty;
        var credentialsValid = username.Length <= 256 && password.Length <= 1024 &&
                               !ContainsControlCharacters(username) && !ContainsControlCharacters(password);
        if (kind == ProxyKind.Socks5 && username.Length > 0)
            credentialsValid &= username.Length <= 255 && password.Length <= 255 &&
                                username.All(char.IsAscii) && password.All(char.IsAscii);
        if (!credentialsValid)
        {
            messages.Add(kind == ProxyKind.Socks5
                ? "Для SOCKS5 логин и пароль должны быть ASCII-символами длиной не более 255 знаков."
                : "Логин или пароль слишком длинный либо содержит недопустимые символы.");
        }
        if ((kind is ProxyKind.Http or ProxyKind.Https) && username.Contains(':'))
            messages.Add("Логин HTTP-proxy не должен содержать двоеточие.");
        if ((username.Length == 0) != (password.Length == 0))
            messages.Add("Укажите и логин, и пароль либо оставьте оба поля пустыми.");

        errors = messages.AsReadOnly();
        if (messages.Count > 0)
            return false;

        profile = new ProxyProfile(kind, host, port, username, password);
        return true;
    }

    private static bool TryNormalizeHost(string? raw, out string host)
    {
        host = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var candidate = raw.Trim();
        if (candidate.Any(char.IsWhiteSpace) || ContainsControlCharacters(candidate) ||
            candidate.Contains("://", StringComparison.Ordinal) ||
            candidate.IndexOfAny(['/', '\\', '@', '?', '#', '%']) >= 0)
            return false;

        var startsBracket = candidate.StartsWith("[", StringComparison.Ordinal);
        var endsBracket = candidate.EndsWith("]", StringComparison.Ordinal);
        if (startsBracket || endsBracket)
        {
            if (!startsBracket || !endsBracket || candidate.Length < 3)
                return false;
            candidate = candidate[1..^1];
        }

        if (candidate.Contains(':'))
        {
            if (!IPAddress.TryParse(candidate, out var ipv6) || ipv6.AddressFamily != AddressFamily.InterNetworkV6)
                return false;
            host = ipv6.ToString().ToLowerInvariant();
            return true;
        }

        if (IPAddress.TryParse(candidate, out var address))
        {
            if (address.AddressFamily != AddressFamily.InterNetwork || !IsCanonicalIpv4(candidate))
                return false;
            host = address.ToString();
            return true;
        }

        // Reject WHATWG/.NET shorthand IPv4 forms instead of interpreting them as DNS labels.
        if (candidate.All(character => char.IsAsciiDigit(character) || character == '.'))
            return false;

        candidate = candidate.TrimEnd('.');
        if (candidate.Length == 0)
            return false;

        try
        {
            var ascii = new IdnMapping().GetAscii(candidate).ToLowerInvariant();
            if (ascii.Length is 0 or > 253)
                return false;

            foreach (var label in ascii.Split('.'))
            {
                if (label.Length is 0 or > 63 ||
                    !char.IsAsciiLetterOrDigit(label[0]) ||
                    !char.IsAsciiLetterOrDigit(label[^1]) ||
                    label.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
                    return false;
            }

            host = ascii;
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool IsCanonicalIpv4(string host)
    {
        var octets = host.Split('.');
        if (octets.Length != 4)
            return false;

        foreach (var octet in octets)
        {
            if (octet.Length is 0 or > 3 ||
                (octet.Length > 1 && octet[0] == '0') ||
                !byte.TryParse(octet, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                return false;
        }

        return true;
    }

    private static bool ContainsControlCharacters(string value) => value.Any(char.IsControl);
}

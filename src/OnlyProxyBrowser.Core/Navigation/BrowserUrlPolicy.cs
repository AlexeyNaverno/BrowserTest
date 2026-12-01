namespace OnlyProxyBrowser.Core.Navigation;

/// <summary>
/// Only web URLs are allowed into the browser engine. Search text is converted to HTTPS.
/// </summary>
public static class BrowserUrlPolicy
{
    private const string SearchEndpoint = "https://html.duckduckgo.com/html/?q=";

    public static bool TryResolveInput(string? input, out Uri? uri, out string error)
    {
        uri = null;
        error = string.Empty;
        var text = input?.Trim();
        if (string.IsNullOrWhiteSpace(text) || text.Any(char.IsControl))
        {
            error = "Введите адрес сайта или поисковый запрос.";
            return false;
        }

        if (LooksLikeSearch(text))
        {
            uri = new Uri(SearchEndpoint + Uri.EscapeDataString(text), UriKind.Absolute);
            return true;
        }

        var candidate = HasExplicitScheme(text) ? text : $"https://{text}";
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var parsed) || !IsAllowedWebUri(parsed))
        {
            error = "Разрешены только адреса http:// и https:// без имени пользователя или пароля.";
            return false;
        }

        uri = parsed;
        return true;
    }

    public static bool IsAllowedWebUri(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && IsAllowedWebUri(uri);

    public static bool IsAllowedWebUri(Uri uri) =>
        uri.IsAbsoluteUri &&
        (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
         uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) &&
        uri.Host.Length > 0 &&
        string.IsNullOrEmpty(uri.UserInfo);

    private static bool LooksLikeSearch(string text)
    {
        if (text.Contains(' '))
            return true;

        // A scheme-like prefix must not be reinterpreted as a search query.
        return text.StartsWith("//", StringComparison.Ordinal);
    }

    private static bool HasExplicitScheme(string text)
    {
        var colon = text.IndexOf(':');
        if (colon <= 0)
            return false;

        var slash = text.IndexOfAny(['/', '?', '#']);
        if (slash >= 0 && slash < colon)
            return false;

        var prefix = text[..colon];
        if (prefix.Equals("http", StringComparison.OrdinalIgnoreCase) ||
            prefix.Equals("https", StringComparison.OrdinalIgnoreCase))
            return true;

        // A host:port input is a web URL, not a URI with an application-specific scheme.
        if (prefix.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '[' or ']') &&
            text[(colon + 1)..].TakeWhile(char.IsAsciiDigit).Any())
            return false;

        return true;
    }
}

using OnlyProxyBrowser.Core.Navigation;
using Xunit;

namespace OnlyProxyBrowser.Core.Tests;

public sealed class BrowserUrlPolicyTests
{
    [Theory]
    [InlineData("https://example.com/path", "https://example.com/path")]
    [InlineData("http://127.0.0.1:8080/", "http://127.0.0.1:8080/")]
    [InlineData("example.com:8443/path", "https://example.com:8443/path")]
    public void AcceptsWebUrlsAndAddsHttpsWhenSchemeIsMissing(string input, string expected)
    {
        Assert.True(BrowserUrlPolicy.TryResolveInput(input, out var uri, out _));
        Assert.Equal(expected, uri!.AbsoluteUri);
    }

    [Fact]
    public void ConvertsSearchTextToEncodedHttpsSearch()
    {
        Assert.True(BrowserUrlPolicy.TryResolveInput("proxy test", out var uri, out _));
        Assert.Equal("https", uri!.Scheme);
        Assert.Contains("proxy%20test", uri.AbsoluteUri, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("intent://open")]
    [InlineData("mailto:test@example.com")]
    [InlineData("ftp://example.com/file")]
    [InlineData("https://alice:secret@example.com/")]
    public void RejectsExternalSchemesAndUserInfo(string input)
    {
        Assert.False(BrowserUrlPolicy.TryResolveInput(input, out _, out _));
    }

    [Fact]
    public void RejectsNonWebRedirectTargets()
    {
        Assert.False(BrowserUrlPolicy.IsAllowedWebUri("file:///tmp/file"));
        Assert.False(BrowserUrlPolicy.IsAllowedWebUri("javascript:alert(1)"));
        Assert.False(BrowserUrlPolicy.IsAllowedWebUri("https://user:pass@example.com"));
        Assert.True(BrowserUrlPolicy.IsAllowedWebUri("https://example.com/"));
    }
}

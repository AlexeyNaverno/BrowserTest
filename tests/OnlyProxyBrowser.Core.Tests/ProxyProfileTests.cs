using OnlyProxyBrowser.Core.Models;
using Xunit;

namespace OnlyProxyBrowser.Core.Tests;

public sealed class ProxyProfileTests
{
    [Fact]
    public void AcceptsHttpCredentialsAndRedactsThemFromDisplayText()
    {
        Assert.True(ProxyProfile.TryCreate("HTTP", "proxy.example.com", "8080", "alice", "secret", out var profile, out var errors));
        Assert.Empty(errors);
        Assert.NotNull(profile);
        Assert.Equal("http://proxy.example.com:8080", profile!.RedactedEndpoint);
        Assert.DoesNotContain("alice", profile.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("secret", profile.ToString(), StringComparison.Ordinal);
        Assert.True(profile.HasCredentials);
    }

    [Fact]
    public void AcceptsHttpsProxyCredentialsAndKeepsTheSchemeDistinct()
    {
        Assert.True(ProxyProfile.TryCreate("HTTPS", "secure-proxy.example", "8443", "alice", "secret", out var profile, out _));
        Assert.NotNull(profile);
        Assert.Equal("https://secure-proxy.example:8443", profile!.RedactedEndpoint);
        Assert.Equal(ProxyKind.Https, profile.Kind);
    }

    [Fact]
    public void AcceptsSocks5Ipv6AndUnauthenticatedProfiles()
    {
        Assert.True(ProxyProfile.TryCreate("socks5", "[2001:DB8::1]", "1080", "", "", out var profile, out _));
        Assert.NotNull(profile);
        Assert.Equal("socks5://[2001:db8::1]:1080", profile!.RedactedEndpoint);
        Assert.False(profile.HasCredentials);
    }

    [Fact]
    public void Socks5CredentialsFollowRfc1929AsciiLengthLimits()
    {
        Assert.True(ProxyProfile.TryCreate("socks5", "proxy.example", "1080", "user", "pass", out _, out _));
        Assert.True(ProxyProfile.TryCreate("socks5", "proxy.example", "1080", new string('u', 255), new string('p', 255), out _, out _));
        Assert.False(ProxyProfile.TryCreate("socks5", "proxy.example", "1080", "юзер", "pass", out _, out _));
        Assert.False(ProxyProfile.TryCreate("socks5", "proxy.example", "1080", "u", new string('p', 256), out _, out _));
    }

    [Theory]
    [InlineData("socks4")]
    [InlineData("direct")]
    public void RejectsUnsupportedUpstreamTypes(string type)
    {
        Assert.False(ProxyProfile.TryCreate(type, "proxy.example", "8080", "", "", out _, out var errors));
        Assert.Contains(errors, error => error.Contains("HTTP", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("proxy.example:8080")]
    [InlineData("http://proxy.example")]
    [InlineData("alice:secret@proxy.example")]
    [InlineData("127.1")]
    [InlineData("bad host")]
    [InlineData("proxy.example/path")]
    public void RejectsNonBareProxyHosts(string host)
    {
        Assert.False(ProxyProfile.TryCreate("http", host, "8080", "", "", out _, out _));
    }

    [Fact]
    public void RequiresBothCredentialsOrNeitherAndRejectsControlCharacters()
    {
        Assert.False(ProxyProfile.TryCreate("http", "proxy.example", "80", "alice", "", out _, out _));
        Assert.False(ProxyProfile.TryCreate("http", "proxy.example", "80", "", "secret", out _, out _));
        Assert.False(ProxyProfile.TryCreate("http", "proxy.example", "80", "alice\r\nX: y", "secret", out _, out _));
        Assert.False(ProxyProfile.TryCreate("http", "proxy.example", "80", "alice:admin", "secret", out _, out _));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("1.5")]
    [InlineData("abc")]
    public void RejectsInvalidPorts(string port)
    {
        Assert.False(ProxyProfile.TryCreate("http", "proxy.example", port, "", "", out _, out _));
    }
}

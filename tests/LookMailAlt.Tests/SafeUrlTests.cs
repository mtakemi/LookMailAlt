using Xunit;

namespace LookMailAlt.Tests;

public class SafeUrlTests
{
    [Theory]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ms-settings:")]
    [InlineData("search-ms:query=x")]
    [InlineData("www.example.com")]
    [InlineData("https://exa mple.com")]
    [InlineData("")]
    [InlineData(null)]
    public void NotOpenable(string? url) => Assert.Null(SafeUrl.TryParse(url));

    [Fact]
    public void Https_ShowsHost_NoWarnings()
    {
        var u = SafeUrl.TryParse(" https://www.example.com/path?q=1 ")!;
        Assert.Equal("https://www.example.com/path?q=1", u.Url);
        Assert.Equal("www.example.com", u.Target);
        Assert.Equal("https://www.example.com/path?q=1", u.CopyText);
        Assert.False(u.IsMailto);
        Assert.Empty(u.Warnings);
    }

    [Fact]
    public void Http_Warns()
    {
        var u = SafeUrl.TryParse("http://example.com/")!;
        Assert.True(u.IsPlainHttp);
        Assert.Single(u.Warnings);
    }

    [Fact]
    public void UserInfo_RealHostIsAfterAt()
    {
        var u = SafeUrl.TryParse("https://www.bank.example@evil.example/login")!;
        Assert.True(u.HasUserInfo);
        Assert.Equal("evil.example", u.Target);
        Assert.NotEmpty(u.Warnings);
    }

    [Fact]
    public void LookAlikeHost_ShowsPunycode()
    {
        // "pаypal.com" の 2 文字目はキリル文字の а (U+0430)
        var u = SafeUrl.TryParse("https://p\u0430ypal.com/")!;
        Assert.True(u.HasInternationalHost);
        Assert.StartsWith("xn--", u.AsciiHost);
        Assert.Equal("p\u0430ypal.com", u.Target);
        Assert.NotEmpty(u.Warnings);
    }

    [Fact]
    public void PunycodeHost_IsAlsoFlagged()
    {
        var u = SafeUrl.TryParse("https://xn--pypal-4ve.com/")!;
        Assert.True(u.HasInternationalHost);
        Assert.Equal("p\u0430ypal.com", u.Target);
    }

    [Fact]
    public void Mailto_CopiesAddressOnly()
    {
        var u = SafeUrl.TryParse("mailto:someone@example.com?subject=hi&body=x")!;
        Assert.True(u.IsMailto);
        Assert.Equal("someone@example.com", u.Target);
        Assert.Equal("someone@example.com", u.CopyText);
    }

    [Fact]
    public void LongUrl_IsShortenedForDisplay()
    {
        var u = SafeUrl.TryParse("https://example.com/" + new string('a', 1000))!;
        Assert.Equal(SafeUrl.MaxShownChars + 1, u.ShownUrl.Length);
        Assert.Equal(1020, u.CopyText.Length); // コピーは全体
    }
}

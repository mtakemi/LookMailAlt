using Xunit;

namespace LookMailAlt.Tests;

public class AppVersionTests
{
    [Theory]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData("1.2.3-beta.1", "1.2.3-beta.1")]
    [InlineData("1.2.3+3d3c42e5aac5ba805825da76410c181273ba90b1", "1.2.3")]
    [InlineData("1.2.3-beta.1+3d3c42e5", "1.2.3-beta.1")]
    public void FromInformational_DropsCommitHash(string info, string expected)
        => Assert.Equal(expected, AppVersion.FromInformational(info));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("+abc")]
    public void FromInformational_EmptyIsNull(string? info)
        => Assert.Null(AppVersion.FromInformational(info));

    [Fact]
    public void Display_UsesInformationalVersion()
    {
        // テストアセンブリ自身 (Version 未指定 = 1.0.0)
        var asm = typeof(AppVersionTests).Assembly;
        Assert.Equal("1.0.0", AppVersion.Display(asm));
    }
}

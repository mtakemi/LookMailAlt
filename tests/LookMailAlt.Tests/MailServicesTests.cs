using Xunit;

namespace LookMailAlt.Tests;

/// <summary>アカウント設定の「サーバ」で選べるメールサービス</summary>
public class MailServicesTests
{
    private static MailService Get(string id) => MailServices.All.Single(s => s.Id == id);

    [Fact]
    public void IdsAreUnique_AndEveryServiceHasAHost()
    {
        Assert.Equal(MailServices.All.Count, MailServices.All.Select(s => s.Id).Distinct().Count());
        Assert.All(MailServices.All, s => Assert.True(s.Supports(MailProtocol.Imap) || s.Supports(MailProtocol.Pop3)));
    }

    [Theory]
    [InlineData(MailProtocol.Imap, "imap.gmail.com", 993)]
    [InlineData(MailProtocol.Pop3, "pop.gmail.com", 995)]
    public void ApplyTo_SetsHostPortSecurityAndAuth(MailProtocol p, string host, int port)
    {
        var a = new Account { Protocol = p, Host = "old", Port = 110, Security = SecurityMode.None, Auth = AuthMethod.Microsoft };
        Assert.True(Get("gmail").ApplyTo(a));
        Assert.Equal(host, a.Host);
        Assert.Equal(port, a.Port);
        Assert.Equal(SecurityMode.SslOnConnect, a.Security);
        Assert.Equal(AuthMethod.Password, a.Auth);
    }

    [Fact]
    public void Microsoft_UsesMicrosoftSignIn()
    {
        var a = new Account { Protocol = MailProtocol.Imap };
        Assert.True(MailServices.Microsoft.ApplyTo(a));
        Assert.Equal("outlook.office365.com", a.Host);
        Assert.Equal(AuthMethod.Microsoft, a.Auth);
        Assert.Same(MailServices.Microsoft, MailServices.Detect(a));
    }

    [Fact]
    public void ApplyTo_UnsupportedProtocol_ChangesNothing()
    {
        var a = new Account { Protocol = MailProtocol.Pop3, Host = "keep" };
        Assert.False(Get("icloud").ApplyTo(a)); // iCloud は IMAP のみ
        Assert.Equal("keep", a.Host);
    }

    [Fact]
    public void Detect_MatchesOnlyExactSettings()
    {
        var a = new Account { Protocol = MailProtocol.Pop3, Host = "POP.GMAIL.COM", Port = 995, Security = SecurityMode.SslOnConnect };
        Assert.Equal("gmail", MailServices.Detect(a)?.Id); // ホスト名の大文字小文字は区別しない

        Assert.Null(MailServices.Detect(new Account { Protocol = MailProtocol.Pop3, Host = "pop.gmail.com", Port = 110, Security = SecurityMode.None }));
        Assert.Null(MailServices.Detect(new Account { Protocol = MailProtocol.Imap, Host = "pop.gmail.com", Port = 993, Security = SecurityMode.SslOnConnect }));
        // Outlook のサーバでもパスワード認証なら手動設定扱い
        Assert.Null(MailServices.Detect(new Account { Protocol = MailProtocol.Imap, Host = "outlook.office365.com", Port = 993, Security = SecurityMode.SslOnConnect }));
        Assert.Null(MailServices.Detect(new Account { Host = "mail.example.com" }));
    }

    [Theory]
    [InlineData("outlook.office365.com", true)]
    [InlineData("OUTLOOK.OFFICE365.COM", true)]
    [InlineData(" outlook.office.com. ", true)]
    [InlineData("outlook.office365.com.evil.example", false)]
    [InlineData("evil-outlook.office365.com", false)]
    [InlineData("imap.gmail.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsMicrosoftHost_ExactMatchOnly(string? host, bool expected)
        => Assert.Equal(expected, MailServices.IsMicrosoftHost(host));
}

using System.Text.Json;
using Xunit;

namespace LookMailAlt.Tests;

public class ColorUtilTests
{
    [Theory]
    [InlineData("#12AB34", 0x12, 0xAB, 0x34)]
    [InlineData("12ab34", 0x12, 0xAB, 0x34)]
    [InlineData("  #FFFFFF ", 0xFF, 0xFF, 0xFF)]
    public void Parse_Valid(string s, int r, int g, int b) => Assert.Equal(Color.FromArgb(r, g, b), ColorUtil.Parse(s, Color.Empty));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#123")]
    [InlineData("#GGGGGG")]
    [InlineData("red")]
    public void Parse_Invalid_ReturnsFallback(string? s) => Assert.Equal(Color.Blue, ColorUtil.Parse(s, Color.Blue));

    [Fact]
    public void ToHex_RoundTrips() => Assert.Equal("#0A0B0C", ColorUtil.ToHex(ColorUtil.Parse("#0a0b0c", Color.Empty)));

    [Theory]
    [InlineData(0x000000FF, "#FF0000")] // COLORREF は 0x00BBGGRR
    [InlineData(0x0000FF00, "#00FF00")]
    [InlineData(0x00FF0000, "#0000FF")]
    [InlineData(0x00123456, "#563412")]
    [InlineData(65535, "#FFFF00")]
    public void FromColorRef(int v, string expected) => Assert.Equal(expected, ColorUtil.FromColorRef(v));
}

public class SettingsModelTests
{
    [Theory]
    [InlineData(MailProtocol.Pop3, SecurityMode.SslOnConnect, 995)]
    [InlineData(MailProtocol.Pop3, SecurityMode.StartTls, 110)]
    [InlineData(MailProtocol.Pop3, SecurityMode.None, 110)]
    [InlineData(MailProtocol.Pop3, SecurityMode.Auto, 110)]
    [InlineData(MailProtocol.Imap, SecurityMode.SslOnConnect, 993)]
    [InlineData(MailProtocol.Imap, SecurityMode.StartTls, 143)]
    [InlineData(MailProtocol.Imap, SecurityMode.None, 143)]
    public void DefaultPort(MailProtocol p, SecurityMode s, int port) => Assert.Equal(port, Account.DefaultPort(p, s));

    [Fact]
    public void DisplayName_FallsBackToUserAtHost()
    {
        Assert.Equal("user@pop.example.com", new Account { User = "user", Host = "pop.example.com" }.DisplayName);
        Assert.Equal("Work", new Account { Name = "Work", User = "user", Host = "h" }.DisplayName);
        Assert.Equal("u@h", new Account { Name = "  ", User = "u", Host = "h" }.DisplayName);
    }

    [Theory]
    [InlineData(0x0007, true)]  // Ctrl+Shift+Alt
    [InlineData(0x0002, true)]  // Ctrl
    [InlineData(0x0001, true)]  // Alt
    [InlineData(0x0006, true)]  // Ctrl+Shift
    [InlineData(0x0004, false)] // Shift だけ: 記号の入力を奪うので無効
    [InlineData(0x0000, false)] // すべてオフ = 無効
    public void DisplayHotKeyModifiers_NeedCtrlOrAlt(int mods, bool usable)
        => Assert.Equal(usable, AppSettings.IsUsableDisplayModifiers(mods));

    [Fact]
    public void DisplayHotKeyModifiers_RoundTripsThroughClone()
    {
        var s = new AppSettings { DisplayHotKeyModifiers = 0x0003 };
        Assert.Equal(0x0003, s.Clone().DisplayHotKeyModifiers);
    }

    [Fact]
    public void Defaults_MatchDesign()
    {
        var a = new Account();
        Assert.Equal(10, a.IntervalMinutes);
        Assert.Equal(200, a.MaxMessages);
        Assert.Equal("INBOX", a.Folder);
        Assert.False(a.BaselineDone);
        Assert.False(a.AcceptInvalidCertificate);

        var s = new AppSettings();
        Assert.Equal("", s.Display);
        Assert.Equal(0x0002 | 0x0004 | 0x0001, s.HotKeyModifiers); // Ctrl+Shift+Alt
        Assert.Equal(0x4D, s.HotKeyKey);                    // M
        Assert.Equal(0x0002 | 0x0004 | 0x0001, s.DisplayHotKeyModifiers); // Ctrl+Shift+Alt + 1〜9
        Assert.Equal(10, s.AutoCloseSeconds);
        Assert.True(s.AutoClose);
        Assert.Equal(PopupPosition.BottomRight, s.Position);

        var f = new MailFilter();
        Assert.Equal("#FF0000", f.Color);
        Assert.Equal("#FFD0DC", f.BackColor);
    }

    [Fact]
    public void FilterDescribe()
    {
        var f = new MailFilter { Field = FilterField.Header, HeaderName = "X-Spam", Pattern = "yes", Negate = true, UseRegex = true, Action = FilterAction.Silent };
        Assert.Equal("ヘッダ[X-Spam] に \"yes\" がない時 (正規表現) → 非表示扱い", f.Describe());
        var g = new MailFilter { Field = FilterField.Subject, Pattern = "spam", Action = FilterAction.Hide };
        Assert.Equal("件名 に \"spam\" がある時 → SPAM扱い", g.Describe());
    }

    [Fact]
    public void Json_EnumsAreStrings_AndRoundTrip()
    {
        var s = new AppSettings { Position = PopupPosition.TopLeft, Display = @"\\.\DISPLAY1" };
        s.Accounts.Add(new Account { Name = "n", Protocol = MailProtocol.Imap, Security = SecurityMode.StartTls, Host = "imap.example.com", Auth = AuthMethod.Microsoft });
        s.Filters.Add(new MailFilter { Pattern = "日本語", Action = FilterAction.Color, BackColor = "" });

        var json = JsonSerializer.Serialize(s, Store.JsonOptions);
        Assert.Contains("\"Imap\"", json);
        Assert.Contains("\"StartTls\"", json);
        Assert.Contains("\"Auth\": \"Microsoft\"", json);
        Assert.Contains("\"TopLeft\"", json);
        Assert.Contains("日本語", json); // エスケープせずに保存 (人が読める)
        Assert.DoesNotContain("DisplayName", json);

        var back = JsonSerializer.Deserialize<AppSettings>(json, Store.JsonOptions)!;
        Assert.Equal(PopupPosition.TopLeft, back.Position);
        Assert.Equal(@"\\.\DISPLAY1", back.Display);
        Assert.Equal(MailProtocol.Imap, back.Accounts[0].Protocol);
        Assert.Equal(SecurityMode.StartTls, back.Accounts[0].Security);
        Assert.Equal(AuthMethod.Microsoft, back.Accounts[0].Auth);
        Assert.Equal("", back.Filters[0].BackColor);
    }

    [Fact]
    public void Json_MissingFields_UseDefaults()
    {
        var back = JsonSerializer.Deserialize<AppSettings>("{\"Accounts\":[{\"Host\":\"h\"}]}", Store.JsonOptions)!;
        Assert.Equal(200, back.Accounts[0].MaxMessages);
        Assert.Equal(AuthMethod.Password, back.Accounts[0].Auth); // 認証方法を追加する前の設定はパスワード
        Assert.Equal(MailProtocol.Imap, back.Accounts[0].Protocol); // 新規の既定は IMAP / SSL/TLS 993
        Assert.Equal(993, back.Accounts[0].Port);
        Assert.Equal(SecurityMode.SslOnConnect, back.Accounts[0].Security);
        Assert.Equal(10, back.AutoCloseSeconds);
    }

    [Fact]
    public void Clone_IsDeepCopy()
    {
        var s = new AppSettings();
        s.Accounts.Add(new Account { Name = "a" });
        var c = s.Clone();
        c.Accounts[0].Name = "changed";
        c.Accounts.Add(new Account());
        c.Colors.Background = "#123456";
        Assert.Equal("a", s.Accounts[0].Name);
        Assert.Single(s.Accounts);
        Assert.Equal("#000000", s.Colors.Background);
    }

    [Fact]
    public void Secret_EmptyAndInvalid_ReturnEmpty()
    {
        Assert.Equal("", Secret.Protect(""));
        Assert.Equal("", Secret.Unprotect(""));
        Assert.Equal("", Secret.Unprotect("not-base64!!"));
    }
}

public class StoreTests
{
    [Fact]
    public void MigrateOldNames_MovesPreRenameFiles()
    {
        var dir = TestSetup.TempDir();
        File.WriteAllText(Path.Combine(dir, "LookMail.settings.json"), "{}");
        File.WriteAllText(Path.Combine(dir, "LookMail.state.json"), "[]");
        File.WriteAllText(Path.Combine(dir, "LookMail.log"), "log");
        File.WriteAllText(Path.Combine(dir, "LookMail.ini"), "[LookMail]");

        Store.MigrateOldNames(dir);

        Assert.True(File.Exists(Path.Combine(dir, "LookMailAlt.settings.json")));
        Assert.True(File.Exists(Path.Combine(dir, "LookMailAlt.state.json")));
        Assert.True(File.Exists(Path.Combine(dir, "LookMailAlt.log")));
        Assert.False(File.Exists(Path.Combine(dir, "LookMail.settings.json")));
        Assert.True(File.Exists(Path.Combine(dir, "LookMail.ini"))); // LookMail 本体のファイルには触らない
        Directory.Delete(dir, true);
    }

    [Fact]
    public void MigrateOldNames_DoesNothingWhenNewSettingsExist()
    {
        var dir = TestSetup.TempDir();
        File.WriteAllText(Path.Combine(dir, "LookMail.settings.json"), "old");
        File.WriteAllText(Path.Combine(dir, "LookMailAlt.settings.json"), "new");

        Store.MigrateOldNames(dir);

        Assert.Equal("new", File.ReadAllText(Path.Combine(dir, "LookMailAlt.settings.json")));
        Assert.True(File.Exists(Path.Combine(dir, "LookMail.settings.json")));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void MigrateOldNames_NoOldFiles_IsNoop()
    {
        var dir = TestSetup.TempDir();
        Store.MigrateOldNames(dir);
        Assert.Empty(Directory.GetFiles(dir));
        Directory.Delete(dir, true);
    }
}

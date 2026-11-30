using Xunit;

namespace LookMailAlt.Tests;

/// <summary>
/// 言語の切り替え。L は static なので、他のテスト (日本語の文言を確かめている) と同時に走らないよう
/// コレクションを分けて並列実行を止める。
/// </summary>
[CollectionDefinition(nameof(LanguageCollection), DisableParallelization = true)]
public class LanguageCollection;

[Collection(nameof(LanguageCollection))]
public class LangTests : IDisposable
{
    public void Dispose() => L.Apply(L.Japanese); // 他のテストのために既定 (日本語) に戻す

    [Fact]
    public void DefaultIsJapanese()
    {
        Assert.Equal(L.Japanese, new AppSettings().Language);
        L.Apply(new AppSettings().Language);
        Assert.False(L.English);
        Assert.Equal("日本語", L.T("日本語", "English"));
    }

    [Theory]
    [InlineData("en", true)]
    [InlineData("EN", true)]
    [InlineData("ja", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("fr", false)]
    public void Apply(string? language, bool english)
    {
        L.Apply(language);
        Assert.Equal(english, L.English);
        Assert.Equal(english ? "English" : "日本語", L.T("日本語", "English"));
    }

    [Fact]
    public void Date_UsesLanguageCulture()
    {
        var d = new DateTime(2024, 1, 1); // 月曜日
        L.Apply("en");
        Assert.Equal("2024/01/01 (Mon)", L.Date(d, "yyyy/MM/dd (ddd)"));
        L.Apply("ja");
        Assert.Equal("2024/01/01 (月)", L.Date(d, "yyyy/MM/dd (ddd)"));
    }

    [Fact]
    public void English_FilterDescribe()
    {
        L.Apply("en");
        var f = new MailFilter { Field = FilterField.Header, HeaderName = "X-Spam", Pattern = "yes", Negate = true, UseRegex = true, Action = FilterAction.Silent };
        Assert.Equal("Header[X-Spam] does not contain \"yes\" (regex) → Silent", f.Describe());
        var g = new MailFilter { Field = FilterField.Subject, Pattern = "spam", Action = FilterAction.Hide };
        Assert.Equal("Subject contains \"spam\" → Treat as spam", g.Describe());
    }

    [Fact]
    public void English_ErrorMessages()
    {
        L.Apply("en");
        Assert.Equal("Timed out", MailChecker.Describe(new TimeoutException()));
        Assert.StartsWith("Authentication failed", MailChecker.Describe(new MailKit.Security.AuthenticationException()));
        Assert.Contains("without sending the password", new MailChecker.InsecureConnectionException(oauth: false).Message);
    }

    [Fact]
    public void English_HtmlTextBulletsAndNote()
    {
        L.Apply("en");
        Assert.Equal("• A", HtmlText.ToText("<ul><li>A</li></ul>"));
        Assert.EndsWith(HtmlText.TruncatedNote, HtmlText.ToText(new string('a', HtmlText.MaxHtmlChars + 1)));
        Assert.StartsWith("(The message is too large", HtmlText.TruncatedNote);
    }

    [Fact]
    public void English_IniImportLog()
    {
        L.Apply("en");
        var path = Path.Combine(TestSetup.TempDir(), "LookMail.ini");
        File.WriteAllText(path, "[SERVER1]\r\nPOP3=pop.example.com\r\nUSER=u\r\n", System.Text.Encoding.GetEncoding(932));
        var log = IniImporter.Import(path, new AppSettings());
        Assert.Contains("- Account", log);
        Assert.Contains("passwords cannot be imported", log);
    }

    [Fact]
    public void Json_LanguageRoundTrip()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new AppSettings { Language = "en" }, Store.JsonOptions);
        Assert.Contains("\"Language\": \"en\"", json);
        // 言語の項目が無い古い設定ファイルは日本語
        Assert.Equal(L.Japanese, System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}", Store.JsonOptions)!.Language);
    }
}

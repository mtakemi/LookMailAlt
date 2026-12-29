using System.Text;
using System.Text.Json;
using Xunit;

namespace LookMailAlt.Tests;

public class MailItemTests
{
    private static string B64(string s) => "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s)) + "?=";

    [Fact]
    public void ShortId_IsStablePerMail_AndDiffersByUidAndAccount()
    {
        // 「エディタで表示」のファイル名に使う: 件名が同じでも別のメールなら変わる
        static string Id(string acc, string uid) => new MailItem { AccountId = acc, Uid = uid, Subject = "same" }.ShortId;
        Assert.Matches("^[0-9A-F]{8}$", Id("a", "1:2/<x>"));
        Assert.Equal(Id("a", "1"), Id("a", "1"));
        Assert.NotEqual(Id("a", "1"), Id("a", "2"));
        Assert.NotEqual(Id("a", "1"), Id("b", "1"));
    }

    [Fact]
    public void FromHeaders_ParsesBasicFields()
    {
        var h = TestSetup.Headers(
            "From: Taro Yamada <taro@example.com>\r\n" +
            "To: Hanako <hanako@example.com>, bob@example.com\r\n" +
            "Subject: Hello\r\n" +
            "Date: Mon, 01 Jan 2024 10:20:30 +0900\r\n" +
            "Message-ID: <1@example.com>");
        var m = MailItem.FromHeaders("acc", "uid1", h, 1234);

        Assert.Equal("acc", m.AccountId);
        Assert.Equal("uid1", m.Uid);
        Assert.Equal(1234, m.Size);
        Assert.Equal("Taro Yamada", m.FromName);
        Assert.Equal("taro@example.com", m.FromAddress);
        Assert.Equal("Hanako <hanako@example.com>, bob@example.com", m.To);
        Assert.Equal("Hello", m.Subject);
        Assert.Equal(new DateTimeOffset(2024, 1, 1, 10, 20, 30, TimeSpan.FromHours(9)), m.Date);
        Assert.False(m.HasAttachment);
        Assert.False(m.HighPriority);
    }

    [Fact]
    public void FromHeaders_DecodesEncodedWordsAndUnfolds()
    {
        var h = TestSetup.Headers(
            $"From: {B64("山田太郎")} <taro@example.com>\r\n" +
            $"Subject: {B64("テスト件名")}\r\n {B64("の続き")}");
        var m = MailItem.FromHeaders("a", "u", h, 0);
        Assert.Equal("山田太郎", m.FromName);
        Assert.Equal("テスト件名の続き", m.Subject);
        Assert.DoesNotContain("\n", m.Subject);
    }

    [Fact]
    public void FromHeaders_UnparsableFrom_KeepsRawText()
    {
        var h = TestSetup.Headers("From: not an address\r\nSubject: x");
        var m = MailItem.FromHeaders("a", "u", h, 0);
        Assert.Equal("", m.FromAddress);
        Assert.False(string.IsNullOrEmpty(m.FromName));
    }

    [Fact]
    public void FromHeaders_MissingHeaders_AreEmpty()
    {
        var m = MailItem.FromHeaders("a", "u", TestSetup.Headers("X-Dummy: 1"), 0);
        Assert.Equal("", m.FromName);
        Assert.Equal("", m.FromAddress);
        Assert.Equal("", m.To);
        Assert.Equal("", m.Subject);
        Assert.Equal(default, m.Date);
    }

    [Theory]
    [InlineData("Content-Type: multipart/mixed; boundary=\"b\"", true)]
    [InlineData("Content-Type: Multipart/Mixed; boundary=\"b\"", true)]
    [InlineData("Content-Type: multipart/alternative; boundary=\"b\"", false)]
    [InlineData("Content-Type: text/plain", false)]
    [InlineData("Content-Type: text/html; charset=utf-8", false)]
    [InlineData("Content-Type: multipart/related; boundary=\"b\"", false)]
    // 本文そのものがファイル
    [InlineData("Content-Type: application/pdf; name=\"a.pdf\"", true)]
    [InlineData("Content-Type: image/jpeg", true)]
    [InlineData("Content-Type: text/plain\r\nContent-Disposition: attachment; filename=\"a.txt\"", true)]
    // 署名・暗号化は添付扱いしない
    [InlineData("Content-Type: application/pkcs7-mime; smime-type=enveloped-data; name=smime.p7m", false)]
    [InlineData("Content-Type: multipart/signed; protocol=\"application/pkcs7-signature\"; boundary=\"b\"", false)]
    [InlineData("", false)]
    [InlineData("Content-Type: ???", false)]
    public void FromHeaders_AttachmentFromContentType(string header, bool expected)
    {
        var m = MailItem.FromHeaders("a", "u", TestSetup.Headers(header), 0);
        Assert.Equal(expected, m.HasAttachment);
    }

    [Theory]
    [InlineData("X-Priority: 1 (Highest)", true)]
    [InlineData("X-Priority: 2", true)]
    [InlineData("X-Priority: 3 (Normal)", false)]
    [InlineData("Importance: High", true)]
    [InlineData("Importance: normal", false)]
    public void FromHeaders_Priority(string header, bool expected)
    {
        var m = MailItem.FromHeaders("a", "u", TestSetup.Headers(header), 0);
        Assert.Equal(expected, m.HighPriority);
    }

    [Fact]
    public void FromHeaders_DropsBulkyHeadersAndTruncatesLongValues()
    {
        var longValue = new string('x', 500);
        var h = TestSetup.Headers(
            "Received: from a by b\r\n" +
            "DKIM-Signature: v=1; a=rsa-sha256\r\n" +
            "X-MS-Exchange-Organization: y\r\n" +
            "List-Id: <news.example.com>\r\n" +
            $"X-Long: {longValue}");
        var m = MailItem.FromHeaders("a", "u", h, 0);

        Assert.DoesNotContain(m.Headers, x => x.Name == "Received");
        Assert.DoesNotContain(m.Headers, x => x.Name.StartsWith("DKIM-"));
        Assert.DoesNotContain(m.Headers, x => x.Name.StartsWith("X-MS-"));
        Assert.Contains(m.Headers, x => x.Name == "List-Id");
        Assert.Equal(300, m.Headers.Single(x => x.Name == "X-Long").Value.Length);
    }

    [Theory]
    [InlineData("Received", true)]
    [InlineData("received", true)]
    [InlineData("X-Received", true)]
    [InlineData("ARC-Seal", true)]
    [InlineData("Authentication-Results", true)]
    [InlineData("X-Google-Smtp-Source", true)]
    [InlineData("Subject", false)]
    [InlineData("List-Id", false)]
    [InlineData("X-Spam-Flag", false)]
    public void IsBulkyHeader(string name, bool expected) => Assert.Equal(expected, MailItem.IsBulkyHeader(name));

    [Fact]
    public void FromDisplay_TrimAndFull()
    {
        var named = new MailItem { FromName = "Taro", FromAddress = "taro@example.com" };
        var bare = new MailItem { FromName = "", FromAddress = "taro@example.com" };
        Assert.Equal("Taro", named.FromDisplay(true));
        Assert.Equal("\"Taro\" <taro@example.com>", named.FromDisplay(false));
        Assert.Equal("taro@example.com", bare.FromDisplay(true));
        Assert.Equal("taro@example.com", bare.FromDisplay(false));
    }

    [Fact]
    public void Key_CombinesAccountAndUid()
    {
        var a = new MailItem { AccountId = "a1", Uid = "u" };
        var b = new MailItem { AccountId = "a", Uid = "1u" };
        Assert.NotEqual(a.Key, b.Key);
    }

    [Fact]
    public void Json_RuntimeOnlyFieldsAreNotSaved()
    {
        var m = new MailItem { Uid = "u", IsNew = true, Hidden = true, FilterColor = Color.Red, IsRead = true, Trashed = true };
        var json = JsonSerializer.Serialize(m, Store.JsonOptions);
        Assert.DoesNotContain("IsNew", json);
        Assert.DoesNotContain("Hidden", json);
        Assert.DoesNotContain("FilterColor", json);
        Assert.DoesNotContain("\"Key\"", json);
        var back = JsonSerializer.Deserialize<MailItem>(json, Store.JsonOptions)!;
        Assert.True(back.IsRead);
        Assert.True(back.Trashed);
        Assert.False(back.IsNew);
    }
}

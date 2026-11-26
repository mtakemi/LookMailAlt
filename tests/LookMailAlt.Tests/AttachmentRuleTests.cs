using System.Text;
using MimeKit;
using Xunit;

namespace LookMailAlt.Tests;

public class AttachmentRuleTests
{
    private static MimeMessage Parse(string raw)
    {
        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(raw.Replace("\r\n", "\n").Replace("\n", "\r\n")));
        return MimeMessage.Load(ms);
    }

    /// <summary>サーバから取るヘッダ (TOP n 0) と同じく、先頭のヘッダ部分だけを読む (MimeMessage.Headers は Content-* を本文側に移すので使えない)</summary>
    private static HeaderList HeaderSection(string raw) =>
        TestSetup.Headers(raw.Replace("\r\n", "\n").Split("\n\n")[0].Replace("\n", "\r\n"));

    private static IEnumerable<string> Names(MimeMessage msg) =>
        AttachmentRule.Find(msg).Select(e => e is MimePart p ? p.FileName ?? "" : e is MessagePart ? "(message)" : "?");

    [Fact]
    public void PlainText_NoAttachments()
    {
        var msg = Parse("Subject: a\nContent-Type: text/plain\n\nHello\n");
        Assert.Empty(AttachmentRule.Find(msg));
    }

    [Fact]
    public void MultipartMixed_WithAttachmentDisposition()
    {
        var msg = Parse("""
            Content-Type: multipart/mixed; boundary="b"

            --b
            Content-Type: text/plain

            body
            --b
            Content-Type: application/pdf; name="a.pdf"
            Content-Disposition: attachment; filename="a.pdf"
            Content-Transfer-Encoding: base64

            JVBERg==
            --b--
            """);
        Assert.Equal(new[] { "a.pdf" }, Names(msg));
    }

    [Fact]
    public void AppleMailStyle_InlineFileInsideAlternative()
    {
        // multipart/alternative の中の multipart/mixed に、inline 指定のファイルがある (ヘッダだけでは分からない形)
        var raw = """
            Content-Type: multipart/alternative; boundary="a"

            --a
            Content-Type: text/plain

            body
            --a
            Content-Type: multipart/mixed; boundary="m"

            --m
            Content-Type: text/html

            <p>body</p>
            --m
            Content-Type: application/pdf; name="doc.pdf"
            Content-Disposition: inline; filename="doc.pdf"
            Content-Transfer-Encoding: base64

            JVBERg==
            --m--
            --a--
            """;
        var msg = Parse(raw);
        Assert.False(AttachmentRule.FromHeaders(HeaderSection(raw)));
        Assert.Equal(new[] { "doc.pdf" }, Names(msg));
    }

    [Fact]
    public void FileWithoutDisposition_ButWithName()
    {
        var msg = Parse("""
            Content-Type: multipart/mixed; boundary="b"

            --b
            Content-Type: text/plain

            body
            --b
            Content-Type: application/zip; name="x.zip"
            Content-Transfer-Encoding: base64

            UEsDBA==
            --b--
            """);
        Assert.Equal(new[] { "x.zip" }, Names(msg));
    }

    [Fact]
    public void InlineImagesInRelated_AreNotAttachments()
    {
        // HTML に埋め込まれたロゴなど
        var msg = Parse("""
            Content-Type: multipart/related; boundary="r"

            --r
            Content-Type: text/html

            <img src="cid:logo">
            --r
            Content-Type: image/png; name="logo.png"
            Content-Disposition: inline; filename="logo.png"
            Content-ID: <logo>
            Content-Transfer-Encoding: base64

            iVBORw==
            --r--
            """);
        Assert.Empty(AttachmentRule.Find(msg));
    }

    [Fact]
    public void AttachmentDispositionInsideRelated_IsAttachment()
    {
        var msg = Parse("""
            Content-Type: multipart/related; boundary="r"

            --r
            Content-Type: text/html

            <p>x</p>
            --r
            Content-Type: application/pdf; name="a.pdf"
            Content-Disposition: attachment; filename="a.pdf"
            Content-Transfer-Encoding: base64

            JVBERg==
            --r--
            """);
        Assert.Equal(new[] { "a.pdf" }, Names(msg));
    }

    [Fact]
    public void SignedMail_AttachmentInside_SignatureExcluded()
    {
        var raw = """
            Content-Type: multipart/signed; protocol="application/pkcs7-signature"; micalg=sha-256; boundary="s"

            --s
            Content-Type: multipart/mixed; boundary="m"

            --m
            Content-Type: text/plain

            body
            --m
            Content-Type: application/pdf; name="a.pdf"
            Content-Disposition: attachment; filename="a.pdf"
            Content-Transfer-Encoding: base64

            JVBERg==
            --m--
            --s
            Content-Type: application/pkcs7-signature; name="smime.p7s"
            Content-Disposition: attachment; filename="smime.p7s"
            Content-Transfer-Encoding: base64

            MIAG
            --s--
            """;
        var msg = Parse(raw);
        Assert.False(AttachmentRule.FromHeaders(HeaderSection(raw)));
        Assert.Equal(new[] { "a.pdf" }, Names(msg));
    }

    [Fact]
    public void SignedMail_NoAttachment()
    {
        var msg = Parse("""
            Content-Type: multipart/signed; protocol="application/pkcs7-signature"; micalg=sha-256; boundary="s"

            --s
            Content-Type: text/plain

            body
            --s
            Content-Type: application/pkcs7-signature; name="smime.p7s"
            Content-Disposition: attachment; filename="smime.p7s"
            Content-Transfer-Encoding: base64

            MIAG
            --s--
            """);
        Assert.Empty(AttachmentRule.Find(msg));
    }

    [Fact]
    public void ForwardedMessage_IsAttachment()
    {
        var msg = Parse("""
            Content-Type: multipart/mixed; boundary="b"

            --b
            Content-Type: text/plain

            see below
            --b
            Content-Type: message/rfc822

            Subject: inner
            Content-Type: text/plain

            inner body
            --b--
            """);
        Assert.Equal(new[] { "(message)" }, Names(msg));
    }

    [Fact]
    public void MixedWithoutFiles_NoAttachments()
    {
        // メーリングリストのフッタなどで multipart/mixed だが添付ファイルは無い (ヘッダの推定は「あり」、本文取得後に「なし」に正す)
        var raw = """
            Content-Type: multipart/mixed; boundary="b"

            --b
            Content-Type: text/plain

            body
            --b
            Content-Type: text/plain

            -- list footer
            --b--
            """;
        var msg = Parse(raw);
        Assert.True(AttachmentRule.FromHeaders(HeaderSection(raw)));
        Assert.Empty(AttachmentRule.Find(msg));
    }

    [Fact]
    public void RelatedImageMarkedAttachment_WithContentId_IsEmbedded()
    {
        // 配信システムが cid: 参照の画像に attachment を付けている
        var msg = Parse("""
            Content-Type: multipart/related; boundary="r"

            --r
            Content-Type: text/html

            <img src="cid:logo@x">
            --r
            Content-Type: image/png; name="logo.png"
            Content-Disposition: attachment; filename="logo.png"
            Content-ID: <logo@x>
            Content-Transfer-Encoding: base64

            iVBORw==
            --r--
            """);
        Assert.Empty(AttachmentRule.Find(msg));
    }

    [Fact]
    public void CidReferencedImageInMixed_IsEmbedded_UnreferencedImageIsAttachment()
    {
        // multipart/related を使わずに mixed に埋め込み画像を入れる送信元。HTML から参照されていない画像は添付
        var msg = Parse("""
            Content-Type: multipart/mixed; boundary="m"

            --m
            Content-Type: text/html

            <p><img src='CID:Banner%40x'></p>
            --m
            Content-Type: image/png; name="banner.png"
            Content-Disposition: inline; filename="banner.png"
            Content-ID: <banner@x>
            Content-Transfer-Encoding: base64

            iVBORw==
            --m
            Content-Type: image/jpeg; name="photo.jpg"
            Content-Disposition: attachment; filename="photo.jpg"
            Content-ID: <f_abc>
            Content-Transfer-Encoding: base64

            /9j/
            --m--
            """);
        Assert.Equal(new[] { "photo.jpg" }, Names(msg));
    }

    [Theory]
    [InlineData("<img src=\"cid:a@b\">", "a@b")]
    [InlineData("<img src='cid:a%40b'>", "a@b")]
    [InlineData("<td style=\"background:url(cid:bg1)\">", "bg1")]
    public void CidReferences_Parses(string html, string expected)
        => Assert.Contains(expected, AttachmentRule.CidReferences(html));

    [Fact]
    public void CidReferences_Empty()
    {
        Assert.Empty(AttachmentRule.CidReferences(null));
        Assert.Empty(AttachmentRule.CidReferences("<p>no images</p>"));
    }
}

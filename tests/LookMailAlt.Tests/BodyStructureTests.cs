using MailKit;
using MimeKit;
using Xunit;

namespace LookMailAlt.Tests;

/// <summary>IMAP の BODYSTRUCTURE (MailKit の BodyPart) での添付判定</summary>
public class BodyStructureTests
{
    private static BodyPartText Text(string subtype = "plain") => new() { ContentType = new ContentType("text", subtype) };

    private static BodyPartBasic File(string media, string sub, string name, string? disposition)
    {
        var ct = new ContentType(media, sub) { Name = name };
        var part = new BodyPartBasic { ContentType = ct };
        if (disposition != null) part.ContentDisposition = new ContentDisposition(disposition) { FileName = name };
        return part;
    }

    private static BodyPartMultipart Multi(string subtype, params BodyPart[] parts)
    {
        var mp = new BodyPartMultipart { ContentType = new ContentType("multipart", subtype) };
        foreach (var p in parts) mp.BodyParts.Add(p);
        return mp;
    }

    private static BodyPartBasic Pdf => File("application", "pdf", "a.pdf", "attachment");
    private static BodyPartBasic Signature => File("application", "pkcs7-signature", "smime.p7s", "attachment");

    private static bool Has(BodyPart body) => AttachmentRule.FromBodyStructure(body);

    [Fact]
    public void PlainText_No() => Assert.False(Has(Text()));

    [Fact]
    public void TextAndHtml_No() => Assert.False(Has(Multi("alternative", Text(), Text("html"))));

    [Fact]
    public void MixedWithAttachment_Yes() => Assert.True(Has(Multi("mixed", Text(), Pdf)));

    [Fact]
    public void MixedWithoutFiles_No() => Assert.False(Has(Multi("mixed", Text(), Text())));

    [Fact]
    public void AppleMailStyle_InlineFileInsideAlternative_Yes() =>
        Assert.True(Has(Multi("alternative", Text(), Multi("mixed", Text("html"), File("application", "pdf", "doc.pdf", "inline")))));

    [Fact]
    public void FileWithoutDisposition_Yes() => Assert.True(Has(Multi("mixed", Text(), File("application", "zip", "x.zip", null))));

    [Fact]
    public void InlineImageInRelated_No() => Assert.False(Has(Multi("related", Text("html"), File("image", "png", "logo.png", "inline"))));

    [Fact]
    public void AttachmentInsideRelated_Yes() => Assert.True(Has(Multi("related", Text("html"), Pdf)));

    [Fact]
    public void Signed_OnlySignature_No() => Assert.False(Has(Multi("signed", Text(), Signature)));

    [Fact]
    public void Signed_WithAttachment_Yes() => Assert.True(Has(Multi("signed", Multi("mixed", Text(), Pdf), Signature)));

    [Fact]
    public void Encrypted_No() => Assert.False(Has(Multi("encrypted", File("application", "pgp-encrypted", "", null), File("application", "octet-stream", "encrypted.asc", "inline"))));

    [Fact]
    public void ForwardedMessage_Yes() => Assert.True(Has(Multi("mixed", Text(), new BodyPartMessage { ContentType = new ContentType("message", "rfc822") })));

    [Fact]
    public void SinglePartFile_Yes() => Assert.True(Has(Pdf));

    [Fact]
    public void RelatedImageWithContentId_MarkedAttachment_No()
    {
        // 配信システムが cid: 参照の画像に attachment を付けている
        var img = File("image", "png", "logo.png", "attachment");
        img.ContentId = "<logo@x>";
        Assert.False(Has(Multi("related", Text("html"), img)));
    }

    [Fact]
    public void GmailStyle_ImageAttachmentWithContentIdInMixed_Yes()
    {
        // Gmail で普通に添付した画像 (Content-ID は付くが multipart/mixed の中)
        var img = File("image", "jpeg", "photo.jpg", "attachment");
        img.ContentId = "<f_abc>";
        Assert.True(Has(Multi("mixed", Multi("alternative", Text(), Text("html")), img)));
    }
}

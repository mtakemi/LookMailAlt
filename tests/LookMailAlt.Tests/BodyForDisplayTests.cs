using Xunit;

namespace LookMailAlt.Tests;

// 注釈の文言は言語で変わるので、言語を切り替えるテストと並列に動かさない
[Collection(nameof(LanguageCollection))]
public class BodyForDisplayTests
{
    [Fact]
    public void TextPart_NoNote()
    {
        var s = HtmlText.BodyForDisplay("Hello\nWorld", "<p>Hello</p>");
        Assert.Equal("Hello\r\nWorld", s);
        Assert.DoesNotContain(HtmlText.ConvertedNote, s);
    }

    [Fact]
    public void HtmlOnly_StartsWithNote()
    {
        var s = HtmlText.BodyForDisplay(null, "<p>Body</p>");
        Assert.Equal(HtmlText.ConvertedNote + "\r\n\r\nBody", s);
        Assert.StartsWith("(HTML メールをテキストに変換して表示しています)", s);
    }

    [Fact]
    public void BlankTextPart_UsesHtmlWithNote()
    {
        var s = HtmlText.BodyForDisplay("  \r\n", "<p>Body</p>");
        Assert.StartsWith(HtmlText.ConvertedNote, s);
        Assert.EndsWith("Body", s);
    }

    [Fact]
    public void NoBody_Empty()
    {
        Assert.Equal("", HtmlText.BodyForDisplay(null, null));
    }

    [Fact]
    public void English_Note()
    {
        L.Apply("en");
        try
        {
            Assert.StartsWith("(This HTML message is shown converted to plain text.)", HtmlText.BodyForDisplay(null, "<p>x</p>"));
        }
        finally { L.Apply("ja"); }
    }
}

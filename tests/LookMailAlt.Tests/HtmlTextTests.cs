using System.Diagnostics;
using System.Text;
using Xunit;

namespace LookMailAlt.Tests;

public class HtmlTextTests
{
    [Fact]
    public void RemovesScriptStyleAndHead()
    {
        var s = HtmlText.ToText("<html><head><title>T</title></head><style>p{color:red}</style><script>alert(1)</script><p>Body</p></html>");
        Assert.Equal("Body", s);
    }

    [Fact]
    public void Anchor_WithHttpHref_AppendsUrl()
    {
        Assert.Equal("Click ( https://example.com/a )", HtmlText.ToText("<a href=\"https://example.com/a\">Click</a>"));
    }

    [Fact]
    public void Anchor_LabelAlreadyContainsUrl_NotDuplicated()
    {
        Assert.Equal("https://example.com", HtmlText.ToText("<a href='https://example.com'>https://example.com</a>"));
    }

    [Fact]
    public void Anchor_NonHttp_ShowsLabelOnly()
    {
        Assert.Equal("Mail me", HtmlText.ToText("<a href=\"mailto:a@example.com\">Mail <b>me</b></a>"));
    }

    [Fact]
    public void LineBreaksAndListItems()
    {
        var s = HtmlText.ToText("Line1<br>Line2<br/>Line3<p>Para</p><ul><li>A</li><li>B</li></ul>");
        Assert.Equal("Line1\nLine2\nLine3Para\n・A\n・B", s);
    }

    [Fact]
    public void DecodesEntities()
    {
        Assert.Equal("a & b < c > d \"e\"", HtmlText.ToText("a &amp; b &lt; c &gt; d &quot;e&quot;"));
    }

    [Fact]
    public void CollapsesManyBlankLinesAndTrailingSpaces()
    {
        var s = HtmlText.ToText("A   <br><br><br><br><br>B");
        Assert.Equal("A\n\nB", s);
    }

    [Fact]
    public void TagsAreCaseInsensitive()
    {
        Assert.Equal("X", HtmlText.ToText("<SCRIPT>bad()</SCRIPT><P>X</P>"));
    }

    [Fact]
    public void LargeInput_IsTruncatedWithNote()
    {
        var html = new string('a', HtmlText.MaxHtmlChars + 10);
        var s = HtmlText.ToText(html);
        Assert.EndsWith(HtmlText.TruncatedNote, s);
        Assert.StartsWith(new string('a', 100), s);
        Assert.True(s.Length < HtmlText.MaxHtmlChars + 200);
    }

    [Fact]
    public void MaliciousInput_CompletesQuickly()
    {
        // 閉じタグの無い <a> / <script> を大量に並べる (バックトラック型の正規表現だと極端に遅くなる入力)
        var sb = new StringBuilder();
        for (int i = 0; i < 20000; i++) sb.Append("<a href=\"http://x\"><script>");
        var sw = Stopwatch.StartNew();
        HtmlText.ToText(sb.ToString());
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"took {sw.Elapsed}");
    }

    [Fact]
    public void StripTagsSimple_RemovesTagsOnly()
    {
        Assert.Equal("ab > c", HtmlText.StripTagsSimple("<x>a</x>b > c<y"));
    }
}

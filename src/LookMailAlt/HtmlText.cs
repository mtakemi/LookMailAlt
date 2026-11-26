using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace LookMailAlt;

/// <summary>
/// HTML メールのテキスト化 (プレビュー用)。GUI に依存しないのでテストからも使う。
/// 悪意のある HTML (閉じタグの無い &lt;a&gt; / &lt;script&gt; の大量の繰り返し等) で
/// 正規表現が長時間かかり UI が固まらないよう、NonBacktracking (入力長に対して線形時間) + タイムアウト + 入力サイズ上限。
/// バックトラック型の正規表現 (.*? + 後方参照など) に戻さないこと。
/// </summary>
public static class HtmlText
{
    public const int MaxHtmlChars = 1_000_000;
    public static string TruncatedNote => L.T("(本文が大きいため途中までを表示しています)", "(The message is too large; only the first part is shown.)");
    public static string ListBullet => L.T("・", "• ");
    public static string ConvertedNote => L.T("(HTML メールをテキストに変換して表示しています)", "(This HTML message is shown converted to plain text.)");

    /// <summary>
    /// プレビュー・エディタ表示用の本文。テキストパートがあればそれを、無ければ HTML をテキスト化し、先頭に <see cref="ConvertedNote"/> を付ける。
    /// 改行は RichTextBox / メモ帳用に CRLF に統一する。
    /// </summary>
    public static string BodyForDisplay(string? textBody, string? htmlBody)
    {
        string text;
        if (!string.IsNullOrWhiteSpace(textBody)) text = textBody;
        else if (htmlBody != null) text = ConvertedNote + "\n\n" + ToText(htmlBody);
        else text = "";
        return text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n").TrimEnd();
    }

    private static readonly TimeSpan HtmlTimeout = TimeSpan.FromSeconds(2);
    private const RegexOptions HtmlOpts = RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex ReDropBlocks = new(@"<script\b[^>]*>.*?</script\s*>|<style\b[^>]*>.*?</style\s*>|<head\b[^>]*>.*?</head\s*>", HtmlOpts | RegexOptions.Singleline, HtmlTimeout);
    private static readonly Regex ReAnchor = new(@"<a\s[^>]*href\s*=\s*[""']([^""']+)[""'][^>]*>(.*?)</a\s*>", HtmlOpts | RegexOptions.Singleline, HtmlTimeout);
    private static readonly Regex ReLineBreak = new(@"<br\s*/?>|</(p|div|tr|li|h[1-6]|table)\s*>", HtmlOpts, HtmlTimeout);
    private static readonly Regex ReListItem = new(@"<li\b[^<>]*>", HtmlOpts, HtmlTimeout);
    private static readonly Regex ReTag = new(@"<[^<>]+>", HtmlOpts, HtmlTimeout);
    private static readonly Regex ReTrailingSpace = new(@"[ \t 　]+\n", HtmlOpts, HtmlTimeout);
    private static readonly Regex ReManyNewlines = new(@"\n{3,}", HtmlOpts, HtmlTimeout);

    public static string ToText(string html)
    {
        var truncated = html.Length > MaxHtmlChars;
        if (truncated) html = html[..MaxHtmlChars];
        string s;
        try
        {
            s = ReDropBlocks.Replace(html, "");
            s = ReAnchor.Replace(s, m =>
            {
                var href = m.Groups[1].Value;
                var label = ReTag.Replace(m.Groups[2].Value, "");
                return href.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !label.Contains(href) ? $"{label} ( {href} )" : label;
            });
            s = ReLineBreak.Replace(s, "\n");
            s = ReListItem.Replace(s, ListBullet);
            s = ReTag.Replace(s, "");
            s = WebUtility.HtmlDecode(s);
            s = ReTrailingSpace.Replace(s, "\n");
            s = ReManyNewlines.Replace(s, "\n\n");
        }
        catch (RegexMatchTimeoutException)
        {
            // 念のための保険: 正規表現を使わずにタグだけ取り除く
            s = WebUtility.HtmlDecode(StripTagsSimple(html));
        }
        s = s.Trim();
        return truncated ? s + "\r\n\r\n" + TruncatedNote : s;
    }

    public static string StripTagsSimple(string html)
    {
        var sb = new StringBuilder(html.Length);
        var inTag = false;
        foreach (var c in html)
        {
            if (c == '<') inTag = true;
            else if (c == '>' && inTag) inTag = false;
            else if (!inTag) sb.Append(c);
        }
        return sb.ToString();
    }
}

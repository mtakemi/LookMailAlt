using System.Globalization;
using System.Text.RegularExpressions;

namespace LookMailAlt;

/// <summary>
/// プレビューの URL をクリックした時の確認ダイアログ用の判定 (GUI に依存しない。テストあり)。
/// 開けるのは http / https / mailto だけ。接続先のホスト名を見せ、見た目と違う可能性のある URL には注意を付ける。
/// </summary>
public sealed class SafeUrl
{
    private static readonly Regex Openable = new(@"^(https?://|mailto:)\S+$", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200));

    /// <summary>確認ダイアログに出す URL の最大文字数 (長すぎる URL で画面が埋まらないように)</summary>
    public const int MaxShownChars = 300;

    public string Url { get; }
    public bool IsMailto { get; }
    /// <summary>接続先 (http/https はホスト名、mailto はメールアドレス)</summary>
    public string Target { get; } = "";
    /// <summary>国際化ドメインの ASCII 表記 (xn--...)。ASCII だけのホストなら ""</summary>
    public string AsciiHost { get; } = "";
    /// <summary>ホスト名に英数字以外 (国際化ドメイン) を含む: 見た目の似た偽のドメインの可能性</summary>
    public bool HasInternationalHost { get; }
    /// <summary>https://見せたい名前@本当の接続先/ の形 (ユーザー情報付き): 接続先を偽装している可能性</summary>
    public bool HasUserInfo { get; }
    /// <summary>暗号化されない http</summary>
    public bool IsPlainHttp { get; }

    private SafeUrl(string url)
    {
        Url = url;
        if (url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            IsMailto = true;
            var addr = url["mailto:".Length..];
            var q = addr.IndexOf('?');
            Target = Uri.UnescapeDataString(q >= 0 ? addr[..q] : addr);
            return;
        }
        var uri = new Uri(url);
        IsPlainHttp = uri.Scheme == Uri.UriSchemeHttp;
        HasUserInfo = uri.UserInfo.Length > 0;
        var host = uri.Host;
        string ascii, unicode;
        try
        {
            var idn = new IdnMapping();
            ascii = idn.GetAscii(host);
            unicode = idn.GetUnicode(ascii);
        }
        catch (ArgumentException) { ascii = host; unicode = host; }
        Target = unicode;
        HasInternationalHost = ascii.Split('.').Any(l => l.StartsWith("xn--", StringComparison.OrdinalIgnoreCase));
        if (HasInternationalHost) AsciiHost = ascii;
    }

    /// <summary>開いてよい形式 (http / https / mailto) なら解析結果、それ以外は null</summary>
    public static SafeUrl? TryParse(string? url)
    {
        url = url?.Trim();
        if (string.IsNullOrEmpty(url) || !Openable.IsMatch(url)) return null;
        if (url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) return new SafeUrl(url);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return null;
        return new SafeUrl(url);
    }

    /// <summary>「URL をコピー」でコピーする文字列 (mailto はメールアドレスだけ)</summary>
    public string CopyText => IsMailto ? Target : Url;

    /// <summary>確認ダイアログに出す URL (長いものは省略)</summary>
    public string ShownUrl => Url.Length > MaxShownChars ? Url[..MaxShownChars] + "…" : Url;

    /// <summary>注意書き (無ければ空)</summary>
    public IReadOnlyList<string> Warnings
    {
        get
        {
            var w = new List<string>();
            if (HasInternationalHost)
                w.Add(L.T($"接続先に英数字以外の文字が含まれています ({AsciiHost})。よく似た偽のドメインの可能性があります。",
                    $"The host contains non-ASCII characters ({AsciiHost}). It may be a look-alike fake domain."));
            if (HasUserInfo)
                w.Add(L.T("URL に「@」の前の部分があります。実際の接続先は上の「接続先」です。",
                    "The URL has a part before \"@\". The actual destination is the host shown above."));
            if (IsPlainHttp)
                w.Add(L.T("暗号化されない http の URL です。", "This is an unencrypted http URL."));
            return w;
        }
    }
}

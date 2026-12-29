using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MimeKit;
using MimeKit.Utils;

namespace LookMailAlt;

public sealed class HeaderEntry
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
}

public sealed class MailItem
{
    public string AccountId { get; set; } = "";
    public string Uid { get; set; } = "";
    public string FromName { get; set; } = "";
    public string FromAddress { get; set; } = "";
    public string To { get; set; } = "";
    public string Subject { get; set; } = "";
    public DateTimeOffset Date { get; set; }
    public long Size { get; set; }
    public bool HasAttachment { get; set; }
    public bool HighPriority { get; set; }
    public List<HeaderEntry> Headers { get; set; } = new();

    public bool IsRead { get; set; }
    /// <summary>ユーザーが一覧から削除した (サーバには残る)</summary>
    public bool Trashed { get; set; }

    // 実行時のみ
    [JsonIgnore] public bool IsNew { get; set; }
    [JsonIgnore] public bool Hidden { get; set; }
    [JsonIgnore] public Color? FilterColor { get; set; }
    [JsonIgnore] public Color? FilterBackColor { get; set; }

    [JsonIgnore] public string Key => AccountId + "\u0001" + Uid;

    /// <summary>メールごとに決まる短い識別子 (16 進 8 文字)。件名が同じメールの一時ファイル名を分けるため</summary>
    [JsonIgnore] public string ShortId => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Key)), 0, 4);

    public string FromDisplay(bool trim)
    {
        if (!trim) return string.IsNullOrEmpty(FromName) ? FromAddress : $"\"{FromName}\" <{FromAddress}>";
        return string.IsNullOrWhiteSpace(FromName) ? FromAddress : FromName;
    }

    public static MailItem FromHeaders(string accountId, string uid, HeaderList headers, long size)
    {
        var item = new MailItem { AccountId = accountId, Uid = uid, Size = size };

        if (TryAddresses(headers, HeaderId.From, out var from) && from.Mailboxes.FirstOrDefault() is { } mb)
        {
            item.FromName = mb.Name ?? "";
            item.FromAddress = mb.Address ?? "";
        }
        else item.FromName = headers[HeaderId.From] ?? "";

        item.To = TryAddresses(headers, HeaderId.To, out var to)
            ? string.Join(", ", to.Mailboxes.Select(m => string.IsNullOrEmpty(m.Name) ? m.Address : $"{m.Name} <{m.Address}>"))
            : headers[HeaderId.To] ?? "";

        item.Subject = (headers[HeaderId.Subject] ?? "").Replace("\r", "").Replace("\n", "").Trim();
        if (DateUtils.TryParse(headers[HeaderId.Date] ?? "", out DateTimeOffset date)) item.Date = date;

        item.HasAttachment = AttachmentRule.FromHeaders(headers);
        var prio = (headers["X-Priority"] ?? "").Trim();
        var imp = headers[HeaderId.Importance] ?? "";
        item.HighPriority = prio.StartsWith('1') || prio.StartsWith('2') || imp.Contains("high", StringComparison.OrdinalIgnoreCase);

        // フィルタ用にヘッダを保存するが、経路・署名系の大きなヘッダは捨てる (state.json の肥大化防止)
        foreach (var h in headers)
        {
            if (IsBulkyHeader(h.Field)) continue;
            var v = h.Value ?? "";
            if (v.Length > 300) v = v[..300];
            item.Headers.Add(new HeaderEntry { Name = h.Field, Value = v });
        }
        return item;
    }

    private static readonly string[] BulkyPrefixes =
    {
        "Received", "X-Received", "DKIM-", "ARC-", "Authentication-Results", "X-Google-", "X-Gm-", "X-MS-", "X-Microsoft-",
        "X-Forefront-", "X-Proofpoint-", "Received-SPF", "X-SES-", "Feedback-ID", "X-Mailgun-", "X-Exchange-", "X-Mimecast-",
    };

    public static bool IsBulkyHeader(string name) =>
        BulkyPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    private static bool TryAddresses(HeaderList headers, HeaderId id, out InternetAddressList list)
    {
        list = new InternetAddressList();
        var idx = headers.IndexOf(id);
        if (idx < 0) return false;
        var raw = headers[idx].RawValue;
        return InternetAddressList.TryParse(ParserOptions.Default, raw, 0, raw.Length, out list) && list.Count > 0;
    }
}

/// <summary>チェックで見つかったメールを、新着にするか既読扱いにするかの判定</summary>
public static class NewMailRule
{
    /// <summary>
    /// 既読扱い (新着通知しない) で一覧に加えるか。
    /// - 一覧にそのアカウントのメールが既にある: 通常のチェック。見つかったメールは新着
    /// - 初回チェック (BaselineDone == false): その時点でサーバにあるメールはすべて既読扱い
    /// - 一覧にそのアカウントのメールが無い (一覧を保存しない設定での再起動後など): 前回チェックした時刻より新しい日付のメールだけ新着。
    ///   前回の時刻が分からなければすべて既読扱い
    /// </summary>
    public static bool StartsAsRead(MailItem item, bool accountHasItems, bool baselineDone, DateTimeOffset? lastCheckedUtc)
    {
        if (accountHasItems) return false;
        if (!baselineDone || lastCheckedUtc == null) return true;
        return item.Date <= lastCheckedUtc.Value;
    }
}

/// <summary>
/// 添付ファイルの判定。
/// 定期チェックではヘッダしか取らない (本文を取得しない方針) ので <see cref="FromHeaders"/> は推定。
/// プレビューで本文を取得したら <see cref="Find"/> の結果で一覧の添付マークを正す。
/// </summary>
public static class AttachmentRule
{
    /// <summary>
    /// ヘッダだけでの推定。multipart/mixed、Content-Disposition: attachment、本文そのものがファイル (application/pdf など) なら添付あり。
    /// multipart/alternative の中に添付がある (Apple Mail など)・署名付き (multipart/signed) などはヘッダでは分からない。
    /// </summary>
    public static bool FromHeaders(HeaderList headers)
    {
        var ctRaw = headers[HeaderId.ContentType];
        var cdRaw = headers[HeaderId.ContentDisposition];
        if (!string.IsNullOrWhiteSpace(cdRaw) && ContentDisposition.TryParse(cdRaw, out var cd) && cd.IsAttachment) return true;
        if (string.IsNullOrWhiteSpace(ctRaw) || !ContentType.TryParse(ctRaw, out var ct)) return false;
        if (ct.IsMimeType("multipart", "mixed")) return true;
        if (IsSecurityPart(ct)) return false;
        // 本文そのものがファイル (スキャナや一部のメーラーが送る、本文なしの 1 パートのメール)
        return ct.MediaType.ToLowerInvariant() is "application" or "image" or "audio" or "video";
    }

    /// <summary>
    /// 本文を取得した後の判定 (プレビューの添付一覧にも使う)。
    /// MimeMessage.Attachments は Content-Disposition: attachment のものだけなので、
    /// inline でもファイル名があるもの (Apple Mail の添付など) と、転送されたメール (message/rfc822) も含める。
    /// HTML に埋め込まれた画像と、署名・暗号化のパートは含めない。埋め込み画像とみなすのは
    /// (1) multipart/related の中で Content-ID があるか attachment 指定でないもの、
    /// (2) HTML 本文から cid: で参照されているもの (multipart/related を使わない送信元や、attachment 指定の埋め込み画像)。
    /// (2) は取得済みの本文 (プレビュー時) から調べるだけで、そのために本文を取得することはない。
    /// </summary>
    public static List<MimeEntity> Find(MimeMessage msg)
    {
        var list = new List<MimeEntity>();
        if (msg.Body != null) Walk(msg.Body, insideRelated: false, CidReferences(msg.HtmlBody), list);
        return list;
    }

    private static void Walk(MimeEntity entity, bool insideRelated, HashSet<string> cids, List<MimeEntity> list)
    {
        switch (entity)
        {
            case Multipart mp:
                if (mp.ContentType.IsMimeType("multipart", "encrypted")) return; // 復号できないので中は見ない
                var related = insideRelated || mp.ContentType.IsMimeType("multipart", "related");
                foreach (var child in mp) Walk(child, related, cids, list);
                break;
            case MessagePart:
                list.Add(entity);
                break;
            case MimePart part:
                if (IsSecurityPart(part.ContentType)) return;
                if (!string.IsNullOrWhiteSpace(part.ContentId) && cids.Contains(part.ContentId.Trim('<', '>', ' '))) return;
                if (IsAttachmentPart(part.ContentDisposition, part.FileName, part.ContentId, insideRelated)) list.Add(part);
                break;
        }
    }

    /// <summary>
    /// 1 パートが添付か (BODYSTRUCTURE と本文取得後で共通)。
    /// multipart/related の中は Content-ID があれば attachment 指定でも埋め込み画像扱い
    /// (配信システムが cid: で参照する画像に attachment を付けることがある)。Content-ID も attachment 指定も無ければファイル名があっても埋め込み扱い。
    /// </summary>
    private static bool IsAttachmentPart(ContentDisposition? disposition, string? fileName, string? contentId, bool insideRelated)
    {
        if (insideRelated)
            return string.IsNullOrWhiteSpace(contentId) && disposition?.IsAttachment == true;
        return disposition?.IsAttachment == true || !string.IsNullOrWhiteSpace(fileName);
    }

    private static readonly Regex ReCid = new(@"cid:([^""'\s<>()]+)",
        RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>HTML 本文で cid: 参照されている Content-ID (小文字・大文字は区別しない)</summary>
    public static HashSet<string> CidReferences(string? html)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(html)) return set;
        if (html.Length > HtmlText.MaxHtmlChars) html = html[..HtmlText.MaxHtmlChars];
        try
        {
            foreach (Match m in ReCid.Matches(html))
            {
                var id = m.Groups[1].Value;
                try { id = Uri.UnescapeDataString(id); } catch (UriFormatException) { }
                set.Add(id.Trim('<', '>', ' '));
            }
        }
        catch (RegexMatchTimeoutException) { }
        return set;
    }

    /// <summary>
    /// IMAP の BODYSTRUCTURE (本文を含まない構造情報) での判定。<see cref="Find"/> と同じ規則
    /// (ただし HTML 本文は見られないので、multipart/related の外で cid: 参照されている画像は区別できない。プレビュー時に正す)。
    /// 定期チェックで取得するので、IMAP はプレビューを開く前から正確に分かる (POP3 にはこの手段が無い)。
    /// </summary>
    public static bool FromBodyStructure(MailKit.BodyPart body)
    {
        return Walk(body, insideRelated: false);

        static bool Walk(MailKit.BodyPart part, bool insideRelated)
        {
            switch (part)
            {
                case MailKit.BodyPartMultipart mp:
                    if (mp.ContentType.IsMimeType("multipart", "encrypted")) return false;
                    var related = insideRelated || mp.ContentType.IsMimeType("multipart", "related");
                    return mp.BodyParts.Any(child => Walk(child, related));
                case MailKit.BodyPartMessage:
                    return true;
                case MailKit.BodyPartBasic basic:
                    if (IsSecurityPart(basic.ContentType)) return false;
                    return IsAttachmentPart(basic.ContentDisposition, basic.FileName, basic.ContentId, insideRelated);
                default:
                    return false;
            }
        }
    }

    /// <summary>S/MIME・PGP の署名や暗号化のパート (smime.p7s など。添付として扱わない)</summary>
    private static bool IsSecurityPart(ContentType ct) =>
        ct.IsMimeType("application", "pkcs7-signature") || ct.IsMimeType("application", "x-pkcs7-signature")
        || ct.IsMimeType("application", "pkcs7-mime") || ct.IsMimeType("application", "x-pkcs7-mime")
        || ct.IsMimeType("application", "pgp-signature") || ct.IsMimeType("application", "pgp-encrypted");
}

/// <summary>一覧に残す件数の上限 (アカウントごとに MaxMessages 件)</summary>
public static class ListLimit
{
    /// <summary>
    /// チェック結果を取り込んだ後、そのアカウントのメールを max 件以下に減らす。消した件数を返す。
    /// 消すのは今回のチェックでサーバの対象範囲 (新しい方から max 件) に無かったメールだけで、日付の古いものから。
    /// サーバ同期がオフの時、サーバで削除されたメールは上限に余裕がある間は残る
    /// (以前はサーバ同期オフだと常駐中に一覧が上限を超えて増え続けた)。
    /// </summary>
    public static int Trim(List<MailItem> items, string accountId, int max, IReadOnlySet<string> serverUids)
    {
        max = Math.Max(1, max);
        var mine = items.Where(i => i.AccountId == accountId).ToList();
        var excess = mine.Count - max;
        if (excess <= 0) return 0;
        var remove = mine.Where(i => !serverUids.Contains(i.Uid))
            .OrderBy(i => i.Date)
            .Take(excess)
            .ToHashSet(ReferenceEqualityComparer.Instance);
        return items.RemoveAll(remove.Contains);
    }

    /// <summary>設定に無い (削除された) アカウントのメールを消す。消した件数を返す。</summary>
    public static int RemoveOrphans(List<MailItem> items, IReadOnlySet<string> accountIds) =>
        items.RemoveAll(i => !accountIds.Contains(i.AccountId));
}

/// <summary>フィルタ適用</summary>
public static class FilterEngine
{
    private static readonly Dictionary<string, Regex?> Cache = new();

    /// <summary>この回数だけ時間切れになった正規表現は、ResetTimeouts まで判定しない (全件の判定で画面が長く固まるのを防ぐ)</summary>
    internal const int MaxTimeouts = 5;
    private static readonly Dictionary<string, int> Timeouts = new();

    /// <summary>時間切れで止めた正規表現をもう一度使えるようにする (設定を適用した時)</summary>
    public static void ResetTimeouts()
    {
        lock (Timeouts) Timeouts.Clear();
    }

    /// <summary>
    /// フィルタを適用する。正規表現が時間切れで判定できなかったフィルタは「ある時」「ない時」とも発動させない
    /// (「ない時」で不一致として扱うと、許可リストに載せた相手のメールまで隠してしまうため)。
    /// </summary>
    public static void Apply(IEnumerable<MailFilter> filters, MailItem item)
    {
        item.Hidden = false;
        item.FilterColor = null;
        item.FilterBackColor = null;
        var active = filters.Where(f => f.Enabled && !string.IsNullOrEmpty(f.Pattern)).ToList();

        // 「ある時」: それぞれ独立に判定 (色は上にあるものが優先)
        foreach (var f in active.Where(f => !f.Negate))
            if (Matches(f, item) == true) Act(f, item);

        // 「ない時」(ホワイトリスト): LookMail は複数登録すると先頭しか効かなかったので、
        // 同じ動作のものをまとめ「どれにも一致しない時だけ」発動させる (= 登録した全員を許可)
        foreach (var group in active.Where(f => f.Negate).GroupBy(f => f.Action))
            if (group.All(f => Matches(f, item) == false)) Act(group.First(), item);
    }

    private static void Act(MailFilter f, MailItem item)
    {
        switch (f.Action)
        {
            case FilterAction.Hide: item.Hidden = true; item.IsNew = false; break;
            case FilterAction.Color:
                // 色は上にあるフィルタが優先 (文字色と背景色は同じフィルタのものを使う)
                if (item.FilterColor == null)
                {
                    item.FilterColor = ColorUtil.Parse(f.Color, Color.Red);
                    item.FilterBackColor = string.IsNullOrWhiteSpace(f.BackColor) ? null : ColorUtil.Parse(f.BackColor, Color.Pink);
                }
                break;
            case FilterAction.Silent: item.IsNew = false; break;
        }
    }

    /// <summary>一致するか。正規表現が時間切れで判定できなければ null</summary>
    private static bool? Matches(MailFilter f, MailItem item)
    {
        IEnumerable<string> targets = f.Field switch
        {
            FilterField.Subject => new[] { item.Subject },
            FilterField.From => new[] { item.FromName, item.FromAddress, item.FromDisplay(false) },
            FilterField.To => new[] { item.To },
            FilterField.Header => item.Headers.Where(h => h.Name.Equals(f.HeaderName.Trim(), StringComparison.OrdinalIgnoreCase)).Select(h => h.Value),
            _ => item.Headers.Select(h => h.Name + ": " + h.Value),
        };

        if (!f.UseRegex)
            return targets.Any(t => t.Contains(f.Pattern, StringComparison.OrdinalIgnoreCase));

        var re = GetRegex(f.Pattern);
        if (re == null) return false;
        lock (Timeouts)
            if (Timeouts.GetValueOrDefault(f.Pattern) >= MaxTimeouts) return null;
        try { return targets.Any(t => re.IsMatch(t)); }
        catch (RegexMatchTimeoutException)
        {
            int n;
            lock (Timeouts) n = Timeouts[f.Pattern] = Timeouts.GetValueOrDefault(f.Pattern) + 1;
            Log.Write($"filter regex timed out ({n}/{MaxTimeouts}): {f.Pattern}");
            return null;
        }
    }

    /// <summary>"/pattern/flags" (LookMail の BREGEXP 形式) と素の正規表現の両方を受け付ける。</summary>
    public static Regex? GetRegex(string pattern)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(pattern, out var cached)) return cached;
            Regex? re = null;
            try
            {
                var p = pattern;
                var opts = RegexOptions.CultureInvariant;
                var m = Regex.Match(pattern, @"^/(.*)/([a-z]*)$", RegexOptions.Singleline);
                if (m.Success)
                {
                    p = m.Groups[1].Value;
                    if (m.Groups[2].Value.Contains('i')) opts |= RegexOptions.IgnoreCase;
                    if (m.Groups[2].Value.Contains('m')) opts |= RegexOptions.Multiline;
                    if (m.Groups[2].Value.Contains('s')) opts |= RegexOptions.Singleline;
                }
                else opts |= RegexOptions.IgnoreCase;
                re = new Regex(p, opts, TimeSpan.FromMilliseconds(200));
            }
            catch (ArgumentException) { }
            Cache[pattern] = re;
            return re;
        }
    }
}

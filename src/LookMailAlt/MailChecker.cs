using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Search;
using MailKit.Security;
using MimeKit;

namespace LookMailAlt;

public sealed class CheckResult
{
    /// <summary>サーバ上に現存する UID (同期用)</summary>
    public HashSet<string> ServerUids { get; } = new();
    /// <summary>未取得だったメッセージ</summary>
    public List<MailItem> NewItems { get; } = new();
}

/// <summary>POP3 / IMAP 通信。1 回の呼び出しごとに接続・切断する。</summary>
public static class MailChecker
{
    public static async Task<CheckResult> CheckAsync(Account a, ISet<string> knownUids, int timeoutSec, CancellationToken ct)
    {
        return a.Protocol == MailProtocol.Imap
            ? await CheckImapAsync(a, knownUids, timeoutSec, ct)
            : await CheckPop3Async(a, knownUids, timeoutSec, ct);
    }

    public static async Task<MimeMessage> FetchMessageAsync(Account a, string uid, int timeoutSec, CancellationToken ct)
    {
        if (a.Protocol == MailProtocol.Imap)
        {
            using var client = await ConnectImapAsync(a, timeoutSec, ct);
            var folder = await OpenFolderAsync(client, a, ct);
            var (validity, id) = ParseImapUid(uid);
            if (validity != folder.UidValidity) throw new InvalidOperationException(L.T(
                "フォルダが再構成されたため取得できません (UIDVALIDITY 変更)。",
                "The folder was rebuilt on the server, so the message cannot be retrieved (UIDVALIDITY changed)."));
            var msg = await folder.GetMessageAsync(new UniqueId(id), ct);
            await client.DisconnectAsync(true, ct);
            return msg;
        }
        else
        {
            using var client = await ConnectPop3Async(a, timeoutSec, ct);
            var index = await FindPop3IndexAsync(client, uid, ct);
            if (index < 0) throw new InvalidOperationException(L.T("メッセージはサーバから削除されています。", "The message has been deleted from the server."));
            var msg = await client.GetMessageAsync(index, ct);
            await client.DisconnectAsync(true, ct);
            return msg;
        }
    }

    /// <summary>接続テスト。メッセージ数を返す。</summary>
    public static async Task<int> TestAsync(Account a, int timeoutSec, CancellationToken ct)
    {
        if (a.Protocol == MailProtocol.Imap)
        {
            using var client = await ConnectImapAsync(a, timeoutSec, ct);
            var folder = await OpenFolderAsync(client, a, ct);
            var n = folder.Count;
            await client.DisconnectAsync(true, ct);
            return n;
        }
        else
        {
            using var client = await ConnectPop3Async(a, timeoutSec, ct);
            var n = client.Count;
            await client.DisconnectAsync(true, ct);
            return n;
        }
    }

    // ---------------- POP3 ----------------

    private static async Task<Pop3Client> ConnectPop3Async(Account a, int timeoutSec, CancellationToken ct)
    {
        var client = new Pop3Client { Timeout = timeoutSec * 1000 };
        try
        {
            EnsureTrustedOAuthHost(a);
            if (AllowsInvalidCertificate(a)) client.ServerCertificateValidationCallback = (_, _, _, _) => true;
            await client.ConnectAsync(a.Host, a.Port, ToOptions(a.Security), ct);
            EnsureSecure(a, client.IsSecure);
            if (!a.UseApop) client.AuthenticationMechanisms.Remove("APOP");
            if (a.Auth == AuthMethod.Microsoft) await client.AuthenticateAsync(await OAuthAsync(a, ct), ct);
            else await client.AuthenticateAsync(a.User, Secret.Unprotect(a.ProtectedPassword), ct);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task<IList<string>?> GetPop3UidsAsync(Pop3Client client, CancellationToken ct)
    {
        if (client.Count == 0) return new List<string>();
        try { return await client.GetMessageUidsAsync(ct); }
        catch (NotSupportedException) { return null; }
        catch (Pop3CommandException) { return null; }
    }

    private static async Task<CheckResult> CheckPop3Async(Account a, ISet<string> known, int timeoutSec, CancellationToken ct)
    {
        var result = new CheckResult();
        using var client = await ConnectPop3Async(a, timeoutSec, ct);
        var count = client.Count;
        if (count > 0)
        {
            var uids = await GetPop3UidsAsync(client, ct);
            var sizes = await client.GetMessageSizesAsync(ct);
            // 一覧に出すのは新しい方から MaxMessages 件だけ (POP3 は番号の大きい方が新しい)。
            // サーバにメールを溜めている場合に全件のヘッダを取りに行かないため
            var start = Math.Max(0, count - Math.Max(1, a.MaxMessages));
            for (int i = start; i < count; i++)
            {
                ct.ThrowIfCancellationRequested();
                string uid;
                HeaderList? headers = null;
                if (uids != null) uid = uids[i];
                else
                {
                    // UIDL 非対応: ヘッダを取って X-UIDL / Message-ID で識別
                    headers = await GetPop3HeadersAsync(client, i, ct);
                    uid = headers["X-UIDL"] ?? headers[HeaderId.MessageId] ?? $"{headers[HeaderId.Date]}|{headers[HeaderId.From]}|{sizes[i]}";
                }
                result.ServerUids.Add(uid);
                if (known.Contains(uid)) continue;
                headers ??= await GetPop3HeadersAsync(client, i, ct);
                result.NewItems.Add(MailItem.FromHeaders(a.Id, uid, headers, sizes[i]));
            }
        }
        await client.DisconnectAsync(true, ct);
        return result;
    }

    /// <summary>
    /// TOP n 0 のヘッダ。Pop3Client.GetMessageHeadersAsync は Content-Type などの Content-* を除いて返す
    /// (MimeKit がメッセージとして解析し、本文側に移す) ので、生データからヘッダを読む (添付マークの推定に Content-Type が要る)。
    /// </summary>
    private static async Task<HeaderList> GetPop3HeadersAsync(Pop3Client client, int index, CancellationToken ct)
    {
        using var stream = await client.GetStreamAsync(index, headersOnly: true, ct);
        return await HeaderList.LoadAsync(stream, ct);
    }

    private static async Task<int> FindPop3IndexAsync(Pop3Client client, string uid, CancellationToken ct)
    {
        if (client.Count == 0) return -1;
        var uids = await GetPop3UidsAsync(client, ct);
        if (uids != null) return uids.IndexOf(uid);
        var sizes = await client.GetMessageSizesAsync(ct);
        for (int i = 0; i < client.Count; i++)
        {
            var h = await client.GetMessageHeadersAsync(i, ct);
            var id = h["X-UIDL"] ?? h[HeaderId.MessageId] ?? $"{h[HeaderId.Date]}|{h[HeaderId.From]}|{sizes[i]}";
            if (id == uid) return i;
        }
        return -1;
    }

    // ---------------- IMAP ----------------

    private static async Task<ImapClient> ConnectImapAsync(Account a, int timeoutSec, CancellationToken ct)
    {
        var client = new ImapClient { Timeout = timeoutSec * 1000 };
        try
        {
            EnsureTrustedOAuthHost(a);
            if (AllowsInvalidCertificate(a)) client.ServerCertificateValidationCallback = (_, _, _, _) => true;
            await client.ConnectAsync(a.Host, a.Port, ToOptions(a.Security), ct);
            EnsureSecure(a, client.IsSecure);
            if (a.Auth == AuthMethod.Microsoft) await client.AuthenticateAsync(await OAuthAsync(a, ct), ct);
            else await client.AuthenticateAsync(a.User, Secret.Unprotect(a.ProtectedPassword), ct);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task<IMailFolder> OpenFolderAsync(ImapClient client, Account a, CancellationToken ct)
    {
        var name = string.IsNullOrWhiteSpace(a.Folder) ? "INBOX" : a.Folder.Trim();
        var folder = name.Equals("INBOX", StringComparison.OrdinalIgnoreCase) ? client.Inbox : await client.GetFolderAsync(name, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        return folder;
    }

    private static string ImapUid(uint validity, UniqueId id) => $"{validity}:{id.Id}";

    private static (uint validity, uint id) ParseImapUid(string s)
    {
        var p = s.Split(':');
        return (uint.Parse(p[0]), uint.Parse(p[1]));
    }

    private static async Task<CheckResult> CheckImapAsync(Account a, ISet<string> known, int timeoutSec, CancellationToken ct)
    {
        var result = new CheckResult();
        using var client = await ConnectImapAsync(a, timeoutSec, ct);
        var folder = await OpenFolderAsync(client, a, ct);
        if (folder.Count > 0)
        {
            var all = await folder.SearchAsync(SearchQuery.All, ct);
            var max = Math.Max(1, a.MaxMessages);
            var recent = all.Skip(Math.Max(0, all.Count - max)).ToList();
            foreach (var id in recent) result.ServerUids.Add(ImapUid(folder.UidValidity, id));

            var newIds = recent.Where(id => !known.Contains(ImapUid(folder.UidValidity, id))).ToList();
            if (newIds.Count > 0)
            {
                // BODYSTRUCTURE は本文を含まない構造情報 (添付マークの判定用)。取得しても既読にはならない
                var items = MessageSummaryItems.UniqueId | MessageSummaryItems.Size | MessageSummaryItems.Flags | MessageSummaryItems.Headers
                    | MessageSummaryItems.BodyStructure;
                var summaries = await folder.FetchAsync(newIds, items, ct);
                foreach (var s in summaries)
                {
                    var item = MailItem.FromHeaders(a.Id, ImapUid(folder.UidValidity, s.UniqueId), s.Headers ?? new HeaderList(), s.Size ?? 0);
                    if (s.Body != null) item.HasAttachment = AttachmentRule.FromBodyStructure(s.Body);
                    // 他のクライアントで既読のものは既読扱い (新着通知しない)
                    if (s.Flags is { } flags && flags.HasFlag(MessageFlags.Seen)) item.IsRead = true;
                    result.NewItems.Add(item);
                }
            }
        }
        await client.DisconnectAsync(true, ct);
        return result;
    }

    /// <summary>
    /// 「自動」はサーバが STARTTLS に対応していないと黙って平文になるので、その場合は認証せずに中止する
    /// (パスワードを平文で送らない)。平文で良い場合は明示的に「なし」を選んでもらう。
    /// </summary>
    internal static void EnsureSecure(Account a, bool isSecure)
    {
        if (isSecure) return;
        // Microsoft のサインイン (OAuth2) はアクセストークンを平文で送らない。「なし」でも中止する
        if (a.Auth == AuthMethod.Microsoft) throw new InsecureConnectionException(oauth: true);
        if (a.Security == SecurityMode.Auto) throw new InsecureConnectionException(oauth: false);
    }

    public sealed class InsecureConnectionException(bool oauth)
        : Exception(oauth
            ? L.T("暗号化 (SSL/TLS・STARTTLS) できなかったため、サインイン情報を送らずに中止しました。Microsoft のサインインでは暗号化が必要です。",
                "Could not encrypt the connection (SSL/TLS or STARTTLS), so the check was stopped without sending the sign-in token. Microsoft sign-in requires encryption.")
            : L.T(
            "暗号化 (SSL/TLS・STARTTLS) できなかったため、パスワードを送らずに中止しました。暗号化なしで良い場合は、アカウント設定の暗号化を「なし」にしてください。",
            "Could not encrypt the connection (SSL/TLS or STARTTLS), so the check was stopped without sending the password. If an unencrypted connection is acceptable, set Encryption to \"None\" in the account settings."));

    /// <summary>
    /// 「証明書エラーを無視する」を使ってよいか。手動設定のパスワード認証 (自宅サーバ等) だけ。
    /// Microsoft のサインインと、サーバの一覧から選んだサービス (どれも正規の証明書) では無視しない
    /// (中間者にトークン・パスワードを渡さないため)。
    /// </summary>
    public static bool AllowsInvalidCertificate(Account a) =>
        a.AcceptInvalidCertificate && a.Auth == AuthMethod.Password && MailServices.Detect(a) == null;

    /// <summary>
    /// Microsoft のサインインのトークンは Microsoft のサーバ (<see cref="MailServices.MicrosoftHosts"/>) にだけ送る。
    /// ほかのホストに送ると、受け取った側がそのトークンで Outlook のメールボックスを読み書きできてしまうため、接続する前に中止する。
    /// </summary>
    internal static void EnsureTrustedOAuthHost(Account a)
    {
        if (a.Auth == AuthMethod.Microsoft && !MailServices.IsMicrosoftHost(a.Host))
            throw new UntrustedHostException(a.Host);
    }

    public sealed class UntrustedHostException(string host)
        : Exception(L.T($"Microsoft のサインインは Microsoft のサーバ ({MailServices.MicrosoftHost}) でしか使えません (サーバ: {host})。",
            $"Microsoft sign-in can only be used with Microsoft's server ({MailServices.MicrosoftHost}) (server: {host})."));

    /// <summary>
    /// Microsoft のサインイン (OAuth2) のアクセストークンを返す処理。GUI 側 (MicrosoftAuth) が起動時に設定する。
    /// 定期チェックから呼ばれるので、画面を出さずに (キャッシュ・リフレッシュトークンで) 取得できない時は SignInRequiredException を投げること。
    /// </summary>
    public static Func<Account, CancellationToken, Task<string>>? OAuthTokenProvider { get; set; }

    private static async Task<SaslMechanismOAuth2> OAuthAsync(Account a, CancellationToken ct)
    {
        EnsureTrustedOAuthHost(a); // 接続前にも確かめているが、トークンを取る直前にもう一度
        var provider = OAuthTokenProvider ?? throw new SignInRequiredException();
        var token = await provider(a, ct);
        return new SaslMechanismOAuth2(a.User, token);
    }

    public sealed class SignInRequiredException(string? detail = null)
        : Exception(L.T("Microsoft へのサインインが必要です。アカウント設定で「サインイン」を押してください。",
            "Microsoft sign-in is required. Open the account settings and press \"Sign in\".") + (string.IsNullOrEmpty(detail) ? "" : $" ({detail})"));

    private static SecureSocketOptions ToOptions(SecurityMode m) => m switch
    {
        SecurityMode.None => SecureSocketOptions.None,
        SecurityMode.SslOnConnect => SecureSocketOptions.SslOnConnect,
        SecurityMode.StartTls => SecureSocketOptions.StartTls,
        _ => SecureSocketOptions.Auto,
    };

    public static string Describe(Exception ex, Account? a = null) => ex switch
    {
        InsecureConnectionException or SignInRequiredException or UntrustedHostException => ex.Message,
        AuthenticationException when a?.Auth == AuthMethod.Microsoft => L.T(
            "認証に失敗しました (サインインしたアカウントとユーザが同じか、Outlook の設定で POP/IMAP が有効か確認してください)",
            "Authentication failed (check that the user matches the signed-in account and that POP/IMAP is enabled in Outlook settings)"),
        AuthenticationException => L.T("認証に失敗しました (ユーザ名/パスワード/APOP 設定を確認してください)",
            "Authentication failed (check the user name, password and APOP setting)"),
        SslHandshakeException => L.T("SSL/TLS の接続に失敗しました (暗号化方式・ポート・証明書を確認してください)",
            "SSL/TLS connection failed (check the encryption, port and certificate)"),
        System.Net.Sockets.SocketException se => L.T($"サーバに接続できません ({se.SocketErrorCode})", $"Cannot connect to the server ({se.SocketErrorCode})"),
        TimeoutException => L.T("タイムアウトしました", "Timed out"),
        OperationCanceledException => L.T("キャンセルされました", "Canceled"),
        _ => ex.Message,
    };
}

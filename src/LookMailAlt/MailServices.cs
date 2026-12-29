namespace LookMailAlt;

/// <summary>
/// アカウント設定の「サーバ」で選べる主なメールサービス。選ぶとホスト名・ポート・暗号化・認証方法を決める (手動では変えられない)。
/// どれを選んだかは保存せず、アカウントの設定値から <see cref="MailServices.Detect"/> で判定する。
/// </summary>
public sealed class MailService
{
    public required string Id { get; init; }
    public required string NameJa { get; init; }
    public required string NameEn { get; init; }
    public string? ImapHost { get; init; }
    public string? Pop3Host { get; init; }
    public AuthMethod Auth { get; init; } = AuthMethod.Password;
    public string NoteJa { get; init; } = "";
    public string NoteEn { get; init; } = "";

    public string Name => L.T(NameJa, NameEn);
    public string Note => L.T(NoteJa, NoteEn);

    public string? HostFor(MailProtocol p) => p == MailProtocol.Imap ? ImapHost : Pop3Host;
    public bool Supports(MailProtocol p) => HostFor(p) != null;

    /// <summary>どのサービスも SSL/TLS (993 / 995)</summary>
    public const SecurityMode Security = SecurityMode.SslOnConnect;

    /// <summary>このサービスの接続先をアカウントに入れる。プロトコルに対応していなければ false (何も変えない)</summary>
    public bool ApplyTo(Account a)
    {
        if (HostFor(a.Protocol) is not { } host) return false;
        a.Host = host;
        a.Security = Security;
        a.Port = Account.DefaultPort(a.Protocol, Security);
        a.Auth = Auth;
        return true;
    }

    public bool Matches(Account a) =>
        HostFor(a.Protocol) is { } host && host.Equals(a.Host.Trim(), StringComparison.OrdinalIgnoreCase)
        && a.Security == Security && a.Port == Account.DefaultPort(a.Protocol, Security) && a.Auth == Auth;
}

public static class MailServices
{
    public static IReadOnlyList<MailService> All { get; } = new[]
    {
        new MailService
        {
            Id = "gmail", NameJa = "Gmail (アプリ パスワード)", NameEn = "Gmail (app password)",
            ImapHost = GmailImapHost, Pop3Host = GmailPop3Host,
            NoteJa = "パスワードは Google アカウントの「アプリ パスワード」(2 段階認証が必要)。POP は Gmail の設定で有効にします。",
            NoteEn = "Use a Google \"app password\" (requires 2-Step Verification). Enable POP in Gmail settings to use POP3.",
        },
        new MailService
        {
            Id = "gmail-oauth", NameJa = "Gmail (Google でサインイン)", NameEn = "Gmail (Google sign-in)",
            ImapHost = GmailImapHost, Pop3Host = GmailPop3Host, Auth = AuthMethod.Google,
            NoteJa = "Google Cloud で作ったクライアント ID とシークレットを入力し、「サインイン...」を押します (手順は docs/gmail-oauth.md)。",
            NoteEn = "Enter the client ID and secret you created in Google Cloud, then press \"Sign in...\" (see docs/gmail-oauth.md).",
        },
        new MailService
        {
            Id = "microsoft", NameJa = "Outlook.com / Microsoft 365", NameEn = "Outlook.com / Microsoft 365",
            ImapHost = MicrosoftHost, Pop3Host = MicrosoftHost, Auth = AuthMethod.Microsoft,
            NoteJa = "「サインイン...」でブラウザからサインインします。POP は Outlook.com の設定で有効にします。",
            NoteEn = "Press \"Sign in...\" to sign in with your browser. Enable POP in Outlook.com settings to use POP3.",
        },
        new MailService
        {
            Id = "yahoojp", NameJa = "Yahoo!メール (Yahoo! JAPAN)", NameEn = "Yahoo! JAPAN Mail",
            ImapHost = "imap.mail.yahoo.co.jp", Pop3Host = "pop.mail.yahoo.co.jp",
            NoteJa = "Yahoo!メールの設定で IMAP / POP によるアクセスを有効にします。",
            NoteEn = "Enable IMAP / POP access in Yahoo! JAPAN Mail settings.",
        },
        new MailService
        {
            Id = "icloud", NameJa = "iCloud メール", NameEn = "iCloud Mail",
            ImapHost = "imap.mail.me.com",
            NoteJa = "パスワードは Apple アカウントの「App 用パスワード」。IMAP のみ (POP は使えません)。",
            NoteEn = "Use an Apple app-specific password. IMAP only (POP is not available).",
        },
        new MailService
        {
            Id = "yahoo", NameJa = "Yahoo Mail (海外)", NameEn = "Yahoo Mail",
            ImapHost = "imap.mail.yahoo.com", Pop3Host = "pop.mail.yahoo.com",
            NoteJa = "パスワードは Yahoo のアカウント設定で作る「アプリ パスワード」。",
            NoteEn = "Use an app password generated in your Yahoo account security settings.",
        },
    };

    /// <summary>Outlook.com / Microsoft 365 の POP / IMAP サーバ</summary>
    public const string MicrosoftHost = "outlook.office365.com";

    /// <summary>Microsoft のサインインのトークンを送ってよいホスト (Exchange Online の POP / IMAP)</summary>
    public static IReadOnlyList<string> MicrosoftHosts { get; } = new[] { MicrosoftHost, "outlook.office.com" };

    public const string GmailImapHost = "imap.gmail.com";
    public const string GmailPop3Host = "pop.gmail.com";

    /// <summary>Google のサインインのトークンを送ってよいホスト</summary>
    public static IReadOnlyList<string> GoogleHosts { get; } = new[] { GmailImapHost, GmailPop3Host };

    public static bool IsMicrosoftHost(string? host) => Contains(MicrosoftHosts, host);
    public static bool IsGoogleHost(string? host) => Contains(GoogleHosts, host);

    /// <summary>この認証方法の情報を送ってよいホストか (サインインはそのサービスのサーバだけ、パスワードは制限なし)</summary>
    public static bool IsTrustedHost(AuthMethod auth, string? host) => auth switch
    {
        AuthMethod.Password => true,
        AuthMethod.Microsoft => IsMicrosoftHost(host),
        AuthMethod.Google => IsGoogleHost(host),
        _ => false,
    };

    private static bool Contains(IReadOnlyList<string> hosts, string? host) =>
        host != null && hosts.Contains(host.Trim().TrimEnd('.'), StringComparer.OrdinalIgnoreCase);

    public static MailService Microsoft => All.First(s => s.Id == "microsoft");
    public static MailService Google => All.First(s => s.Id == "gmail-oauth");

    /// <summary>アカウントの接続先がどのサービスの設定と同じか (どれでもなければ null = 手動設定)</summary>
    public static MailService? Detect(Account a) => All.FirstOrDefault(s => s.Matches(a));
}

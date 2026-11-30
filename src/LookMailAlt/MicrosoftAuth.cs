using Microsoft.Identity.Client;

namespace LookMailAlt;

/// <summary>
/// Outlook.com / Microsoft 365 のサインイン (OAuth2)。MSAL を使い、サインインは既定のブラウザで行う
/// (http://localhost のループバックで認可コードを受け取る。PKCE は MSAL が行う)。
/// 取得したトークン (リフレッシュトークンを含む) は DPAPI (CurrentUser) で暗号化して LookMailAlt.msal.bin に保存する。
/// 定期チェックでは画面を出さず、キャッシュとリフレッシュトークンだけでアクセストークンを取る。
/// </summary>
internal static class MicrosoftAuth
{
    // Entra ID に登録したアプリ (公開クライアント。クライアント ID は秘密情報ではない)。
    // サポートするアカウントの種類: すべての Microsoft アカウント (職場・学校 + 個人) → authority は common
    private const string ClientId = "e83a67a4-a994-4f1e-926f-e8f358dc8c95";
    private const string RedirectUri = "http://localhost";

    /// <summary>Exchange Online の IMAP / POP (offline_access・openid・profile は MSAL が自動で付ける)。両方取っておけばプロトコルを変えてもサインインし直さなくて良い</summary>
    private static readonly string[] Scopes =
    {
        "https://outlook.office.com/IMAP.AccessAsUser.All",
        "https://outlook.office.com/POP.AccessAsUser.All",
    };

    /// <summary>Outlook.com / Microsoft 365 の POP / IMAP サーバ</summary>
    public const string Host = MailServices.MicrosoftHost;

    private static readonly byte[] CacheEntropy = "LookMailAlt.msal"u8.ToArray();
    private static readonly object CacheFileLock = new();
    private static readonly Lazy<IPublicClientApplication> App = new(Create);

    private static string CachePath => Path.Combine(Store.DataDir, "LookMailAlt.msal.bin");

    /// <summary>MailChecker から使えるようにする (起動時に 1 回)</summary>
    public static void Install() => MailChecker.OAuthTokenProvider = GetTokenAsync;

    private static IPublicClientApplication Create()
    {
        var app = PublicClientApplicationBuilder.Create(ClientId)
            .WithAuthority(AzureCloudInstance.AzurePublic, AadAuthorityAudience.AzureAdAndPersonalMicrosoftAccount)
            .WithRedirectUri(RedirectUri)
            .WithClientName("LookMailAlt")
            .WithClientVersion(AppVersion.Display(typeof(MicrosoftAuth).Assembly))
            .Build();
        app.UserTokenCache.SetBeforeAccess(args =>
        {
            lock (CacheFileLock)
            {
                byte[]? plain = null;
                try
                {
                    if (!File.Exists(CachePath)) return;
                    plain = System.Security.Cryptography.ProtectedData.Unprotect(File.ReadAllBytes(CachePath), CacheEntropy,
                        System.Security.Cryptography.DataProtectionScope.CurrentUser);
                    args.TokenCache.DeserializeMsalV3(plain);
                }
                catch (Exception ex) { Log.Write("token cache read failed: " + ex.Message); }
                finally { if (plain != null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(plain); }
            }
        });
        app.UserTokenCache.SetAfterAccess(args =>
        {
            if (!args.HasStateChanged) return;
            lock (CacheFileLock)
            {
                byte[]? plain = null;
                try
                {
                    plain = args.TokenCache.SerializeMsalV3();
                    var data = System.Security.Cryptography.ProtectedData.Protect(plain, CacheEntropy,
                        System.Security.Cryptography.DataProtectionScope.CurrentUser);
                    var tmp = CachePath + ".tmp";
                    File.WriteAllBytes(tmp, data);
                    File.Move(tmp, CachePath, overwrite: true);
                }
                catch (Exception ex) { Log.Write("token cache write failed: " + ex.Message); }
                finally { if (plain != null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(plain); }
            }
        });
        return app;
    }

    private static async Task<IAccount?> FindAsync(string user)
    {
        var accounts = await App.Value.GetAccountsAsync();
        return accounts.FirstOrDefault(x => string.Equals(x.Username, user.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static async Task<bool> IsSignedInAsync(string user)
    {
        try { return await FindAsync(user) != null; }
        catch (Exception ex) { Log.Write("token cache lookup failed: " + ex.Message); return false; }
    }

    /// <summary>画面を出さずにアクセストークンを取る。サインインし直しが必要なら SignInRequiredException</summary>
    public static async Task<string> GetTokenAsync(Account a, CancellationToken ct)
    {
        var account = await FindAsync(a.User) ?? throw new MailChecker.SignInRequiredException();
        try
        {
            var r = await App.Value.AcquireTokenSilent(Scopes, account).ExecuteAsync(ct);
            return r.AccessToken;
        }
        catch (MsalUiRequiredException ex) { throw new MailChecker.SignInRequiredException(ex.ErrorCode); }
    }

    /// <summary>既定のブラウザでサインインする。サインインしたアカウントのユーザ名 (メールアドレス) を返す</summary>
    public static async Task<string> SignInAsync(string loginHint, CancellationToken ct)
    {
        var b = App.Value.AcquireTokenInteractive(Scopes)
            .WithPrompt(Prompt.SelectAccount)
            .WithSystemWebViewOptions(new SystemWebViewOptions
            {
                HtmlMessageSuccess = "<html><head><meta charset=\"utf-8\"><title>LookMailAlt</title></head><body style=\"font-family:sans-serif\">"
                    + "<p>" + System.Net.WebUtility.HtmlEncode(L.T("サインインしました。このページを閉じて LookMailAlt に戻ってください。",
                        "Signed in. Close this page and return to LookMailAlt.")) + "</p></body></html>",
            });
        if (!string.IsNullOrWhiteSpace(loginHint)) b = b.WithLoginHint(loginHint.Trim());
        var r = await b.ExecuteAsync(ct);
        return r.Account.Username;
    }

    /// <summary>保存したトークンを消す (このユーザを使うアカウントが無くなった時)</summary>
    public static async Task SignOutAsync(string user)
    {
        try
        {
            if (await FindAsync(user) is { } account) await App.Value.RemoveAsync(account);
        }
        catch (Exception ex) { Log.Write("sign-out failed: " + ex.Message); }
    }

    public static string Describe(Exception ex) => ex switch
    {
        OperationCanceledException => L.T("サインインを中止しました", "Sign-in canceled"),
        MsalClientException { ErrorCode: "authentication_canceled" } => L.T("サインインを中止しました", "Sign-in canceled"),
        MsalServiceException se => L.T("サインインに失敗しました: ", "Sign-in failed: ") + se.ErrorCode + " " + FirstLine(se.Message),
        _ => L.T("サインインに失敗しました: ", "Sign-in failed: ") + FirstLine(ex.Message),
    };

    private static string FirstLine(string s) => s.Split('\n')[0].Trim();
}

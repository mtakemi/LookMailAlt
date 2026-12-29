using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LookMailAlt;

/// <summary>サインインの結果。どちらも平文なので、保存する前に Secret.Protect で暗号化すること</summary>
public sealed record GoogleSignInResult(string Email, string RefreshToken);

/// <summary>Google が返したエラー (error コードと説明)。トークンや secret は含まない</summary>
public sealed class GoogleAuthException(string code, string? description = null)
    : Exception(string.IsNullOrWhiteSpace(description) ? code : $"{code}: {description}")
{
    public string Code { get; } = code;
}

/// <summary>
/// Gmail のサインイン (OAuth2)。既定のブラウザ + PKCE + ループバック (http://127.0.0.1:空きポート/)。
/// クライアント ID / secret はアプリに埋め込まず、利用者が Google Cloud で作った「デスクトップ アプリ」のものをアカウントごとに使う。
/// Google の文書では secret は任意とあるが、実際はデスクトップ アプリでも無いと "client_secret is missing" で断られるので必須 (設定画面で確かめる)。
/// リフレッシュトークンはアカウントの設定に DPAPI で暗号化して持ち (Account.ProtectedOAuthRefreshToken)、アクセストークンはメモリだけに持つ。
/// GUI に依存しない (テストにリンクしている)。
/// </summary>
public sealed class GoogleAuth
{
    /// <summary>IMAP / POP3 (XOAUTH2) に使えるスコープはこれだけ (読み取り専用は無い)</summary>
    public const string MailScope = "https://mail.google.com/";
    // openid email: サインインしたアカウントのメールアドレスを受け取るため
    private const string Scopes = MailScope + " openid email";
    private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const int MaxRequestBytes = 16 * 1024;

    public static GoogleAuth Default { get; } = new();

    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset Expires)> _access = new();

    /// <param name="handler">テスト用の差し替え</param>
    public GoogleAuth(HttpMessageHandler? handler = null)
    {
        // リダイレクトは追わない (secret やトークンを別のホストへ送り直さない)
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
    }

    // ---------------- 定期チェック用 ----------------

    /// <summary>画面を出さずにアクセストークンを取る。サインインし直しが必要なら SignInRequiredException</summary>
    public Task<string> GetTokenAsync(Account a, CancellationToken ct) =>
        GetAccessTokenAsync(a.OAuthClientId, Secret.Unprotect(a.ProtectedOAuthClientSecret), Secret.Unprotect(a.ProtectedOAuthRefreshToken), ct);

    internal async Task<string> GetAccessTokenAsync(string clientId, string clientSecret, string refreshToken, CancellationToken ct)
    {
        if (clientId.Length == 0 || refreshToken.Length == 0)
            throw new MailChecker.SignInRequiredException(auth: AuthMethod.Google);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clientId + "\n" + refreshToken)));
        if (_access.TryGetValue(key, out var cached) && cached.Expires > DateTimeOffset.UtcNow) return cached.Token;
        try
        {
            using var json = await PostAsync(new()
            {
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["refresh_token"] = refreshToken,
                ["grant_type"] = "refresh_token",
            }, ct);
            var token = Required(json, "access_token");
            var seconds = json.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var n) ? n : 0;
            _access[key] = (token, DateTimeOffset.UtcNow.AddSeconds(seconds - 60)); // 期限ぎりぎりのものは使わない
            return token;
        }
        catch (GoogleAuthException ex) when (ex.Code == "invalid_grant")
        {
            // 取り消し・期限切れ (公開ステータスが「テスト」だと 7 日)・パスワード変更など
            _access.TryRemove(key, out _);
            throw new MailChecker.SignInRequiredException(ex.Code, AuthMethod.Google);
        }
    }

    // ---------------- サインイン ----------------

    /// <summary>既定のブラウザでサインインする</summary>
    /// <param name="openBrowser">URL を開く処理</param>
    public async Task<GoogleSignInResult> SignInAsync(string clientId, string clientSecret, string loginHint, Action<string> openBrowser, CancellationToken ct)
    {
        var verifier = RandomText();
        var state = RandomText();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var listener = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
        listener.Start();
        var redirectUri = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        string code;
        try
        {
            var waiting = WaitForCodeAsync(listener, state, stop.Token);
            openBrowser(BuildAuthUrl(clientId, redirectUri, state, Challenge(verifier), loginHint));
            code = await waiting;
        }
        finally { stop.Cancel(); }

        using var json = await PostAsync(new()
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = redirectUri,
            ["grant_type"] = "authorization_code",
        }, ct);

        // サインインは成功しても、メールの権限が付いていないことがあるので確かめる (実機で 1 回発生。やり直すと「追加アクセス」の画面が出て成功した)
        var granted = Optional(json, "scope")?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (!granted.Contains(MailScope))
        {
            Log.Write("google granted scopes: " + string.Join(" ", granted)); // 原因を調べるため (秘密の情報ではない)
            throw new GoogleAuthException("scope", L.T("メールへのアクセスが許可されていません。もう一度「サインイン...」を押し、Google の画面で Gmail へのアクセスを許可してください",
                "Access to mail was not granted. Press \"Sign in...\" again and allow access to Gmail on the Google screen"));
        }
        return new GoogleSignInResult(EmailFromIdToken(Required(json, "id_token")), Required(json, "refresh_token"));
    }

    internal static string BuildAuthUrl(string clientId, string redirectUri, string state, string challenge, string loginHint)
    {
        var q = new List<(string Key, string Value)>
        {
            ("client_id", clientId),
            ("redirect_uri", redirectUri),
            ("response_type", "code"),
            ("scope", Scopes),
            ("state", state),
            ("code_challenge", challenge),
            ("code_challenge_method", "S256"),
            ("access_type", "offline"),
            ("prompt", "consent"), // 2 回目以降のサインインでもリフレッシュトークンを受け取るため
        };
        if (!string.IsNullOrWhiteSpace(loginHint)) q.Add(("login_hint", loginHint.Trim()));
        return AuthEndpoint + "?" + string.Join("&", q.Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value)));
    }

    internal static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static string RandomText() => Base64Url(RandomNumberGenerator.GetBytes(32));

    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// ID トークンからメールアドレスを取り出す。Google のトークンエンドポイントから TLS で直接受け取ったものなので署名は検証しない
    /// (ユーザ欄に入れるだけで、認証の判断には使わない)。
    /// </summary>
    internal static string EmailFromIdToken(string idToken)
    {
        try
        {
            var payload = idToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var json = JsonDocument.Parse(Convert.FromBase64String(payload));
            return Required(json, "email");
        }
        catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or JsonException)
        {
            throw new GoogleAuthException("invalid_id_token");
        }
    }

    // ---------------- ループバック ----------------

    /// <summary>
    /// ブラウザが戻ってくるのを待って認可コードを返す。ブラウザは何も送らない接続を先に張ることがあるので、接続ごとに並行して処理する。
    /// state が違うもの (ほかのページやアプリからの要求) は無視して待ち続ける。
    /// </summary>
    private static async Task<string> WaitForCodeAsync(TcpListener listener, string state, CancellationToken ct)
    {
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reg = ct.Register(() => result.TrySetCanceled(ct));
        _ = AcceptAsync();
        return await result.Task;

        async Task AcceptAsync()
        {
            try
            {
                while (true) _ = HandleAsync(await listener.AcceptTcpClientAsync(ct));
            }
            catch (Exception ex) { result.TrySetException(ex); } // 終了時はすでに結果が入っているので無視される
        }

        async Task HandleAsync(TcpClient client)
        {
            try
            {
                using var _ = client;
                var stream = client.GetStream();
                var target = await ReadTargetAsync(stream, ct);
                var q = ParseCallback(target);
                if (q == null || !q.TryGetValue("state", out var s) || !FixedEquals(s, state))
                {
                    await RespondAsync(stream, "404 Not Found", "Not found", ct);
                    return;
                }
                if (q.TryGetValue("code", out var code) && code.Length > 0)
                {
                    await TryRespondAsync(stream, L.T("Google の画面での操作は終わりました。このページを閉じて、LookMailAlt で結果を確認してください。",
                        "You are done in the browser. Close this page and check the result in LookMailAlt."));
                    result.TrySetResult(code);
                }
                else
                {
                    await TryRespondAsync(stream, L.T("サインインできませんでした。このページを閉じて LookMailAlt に戻ってください。",
                        "Sign-in failed. Close this page and return to LookMailAlt."));
                    result.TrySetException(new GoogleAuthException(q.GetValueOrDefault("error", "no_code")));
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        }

        // ブラウザ側が先に切断していても、受け取ったコードは使う
        async Task TryRespondAsync(NetworkStream stream, string message)
        {
            try { await RespondAsync(stream, "200 OK", message, ct); }
            catch (Exception ex) when (ex is IOException or SocketException) { }
        }
    }

    private static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    /// <summary>HTTP 要求をヘッダの終わりまで読み、"GET &lt;target&gt; HTTP/1.1" の target を返す (それ以外は null)</summary>
    private static async Task<string?> ReadTargetAsync(NetworkStream stream, CancellationToken ct)
    {
        var buf = new byte[MaxRequestBytes];
        var len = 0;
        while (len < buf.Length)
        {
            var n = await stream.ReadAsync(buf.AsMemory(len), ct);
            if (n == 0) return null;
            len += n;
            if (buf.AsSpan(0, len).IndexOf("\r\n\r\n"u8) < 0) continue;
            var line = Encoding.ASCII.GetString(buf, 0, buf.AsSpan(0, len).IndexOf("\r\n"u8)).Split(' ');
            return line.Length == 3 && line[0] == "GET" ? line[1] : null;
        }
        return null;
    }

    /// <summary>"/?code=...&amp;state=..." を分解する。ほかのパス (favicon など) は null</summary>
    internal static Dictionary<string, string>? ParseCallback(string? target)
    {
        if (target == null || !target.StartsWith("/?", StringComparison.Ordinal)) return null;
        var q = new Dictionary<string, string>();
        foreach (var part in target[2..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            q.TryAdd(WebUtility.UrlDecode(kv[0]), kv.Length > 1 ? WebUtility.UrlDecode(kv[1]) : "");
        }
        return q;
    }

    private static async Task RespondAsync(NetworkStream stream, string status, string message, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes("<!doctype html><html><head><meta charset=\"utf-8\"><title>LookMailAlt</title></head><body style=\"font-family:sans-serif\"><p>"
            + WebUtility.HtmlEncode(message) + "</p></body></html>");
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\n"
            + "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, ct);
        await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
    }

    // ---------------- トークンエンドポイント ----------------

    private async Task<JsonDocument> PostAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        try
        {
            using var content = new FormUrlEncodedContent(form.Where(p => p.Value.Length > 0));
            using var res = await _http.PostAsync(TokenEndpoint, content, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            JsonDocument json;
            try { json = JsonDocument.Parse(text); }
            catch (JsonException) { throw new GoogleAuthException("HTTP " + (int)res.StatusCode); }
            if (res.IsSuccessStatusCode && json.RootElement.ValueKind == JsonValueKind.Object) return json;
            using (json)
                throw new GoogleAuthException(Optional(json, "error") ?? "HTTP " + (int)res.StatusCode, Optional(json, "error_description"));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException(); }
    }

    private static string? Optional(JsonDocument json, string name) =>
        json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    private static string Required(JsonDocument json, string name) =>
        Optional(json, name) is { Length: > 0 } v ? v : throw new GoogleAuthException("missing " + name);

    /// <summary>Google のエラーの説明 (サインインと定期チェックの両方で使う)</summary>
    public static string Describe(Exception ex) => ex switch
    {
        OperationCanceledException or GoogleAuthException { Code: "access_denied" } => L.T("サインインを中止しました", "Sign-in canceled"),
        GoogleAuthException { Code: "invalid_client" or "unauthorized_client" } => L.T(
            "Google のクライアント ID またはクライアント シークレットが正しくありません。", "The Google client ID or client secret is incorrect."),
        // 説明は "client_secret is missing."
        GoogleAuthException { Code: "invalid_request" } when ex.Message.Contains("client_secret") => L.T(
            "クライアント シークレットを入力してください。", "Enter the client secret."),
        GoogleAuthException { Code: "scope" } => ex.Message["scope: ".Length..],
        TimeoutException => L.T("タイムアウトしました", "Timed out"),
        _ => L.T("Google のサインインに失敗しました: ", "Google sign-in failed: ") + ex.Message,
    };
}

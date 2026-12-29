using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

namespace LookMailAlt.Tests;

/// <summary>Gmail のサインイン (OAuth2)。Google のサーバの代わりに FakeGoogle、ブラウザの代わりに HttpClient を使う</summary>
public class GoogleAuthTests
{
    private const string Mail = "https://mail.google.com/";

    private sealed class FakeGoogle(Func<Dictionary<string, string>, (HttpStatusCode, string)> reply) : HttpMessageHandler
    {
        public List<Dictionary<string, string>> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://oauth2.googleapis.com/token", request.RequestUri!.AbsoluteUri);
            var form = GoogleAuth.ParseCallback("/?" + await request.Content!.ReadAsStringAsync(ct))!;
            Requests.Add(form);
            var (status, body) = reply(form);
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    private static CancellationToken Ct => new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;

    private static string IdToken(string json) =>
        "h." + Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".s";

    private static string TokenJson(string scope) =>
        $$"""{"access_token":"at","expires_in":3599,"refresh_token":"rt","scope":"{{scope}}","id_token":"{{IdToken("""{"email":"me@gmail.com"}""")}}"}""";

    private static Dictionary<string, string> Query(string url) => GoogleAuth.ParseCallback("/" + new Uri(url).Query)!;

    [Fact]
    public async Task SignIn_ExchangesCode_WithPkce()
    {
        var google = new FakeGoogle(_ => (HttpStatusCode.OK, TokenJson("openid " + Mail)));
        Dictionary<string, string>? auth = null;
        Task? browser = null;
        var r = await new GoogleAuth(google).SignInAsync("cid", "sec", "me@gmail.com", url =>
        {
            Assert.StartsWith("https://accounts.google.com/", url);
            auth = Query(url);
            browser = Browse(auth["redirect_uri"], auth["state"]);
        }, Ct);
        await browser!;

        Assert.Equal(new GoogleSignInResult("me@gmail.com", "rt"), r);
        Assert.Contains(Mail, auth!["scope"].Split(' '));
        Assert.Equal("me@gmail.com", auth["login_hint"]);
        Assert.DoesNotContain("sec", auth.Values); // secret はブラウザに渡さない
        var req = Assert.Single(google.Requests);
        Assert.Equal("the code+/", req["code"]);
        Assert.Equal("sec", req["client_secret"]);
        Assert.Equal(auth["redirect_uri"], req["redirect_uri"]);
        Assert.Equal("S256", auth["code_challenge_method"]);
        Assert.Equal(auth["code_challenge"], GoogleAuth.Challenge(req["code_verifier"]));

        static async Task Browse(string redirect, string state)
        {
            // 何も送らない接続 (ブラウザの先行接続)・別のパス・state 違いがあっても、本物を待ち続ける
            using var idle = new TcpClient();
            await idle.ConnectAsync(IPAddress.Loopback, new Uri(redirect).Port);
            using var http = new HttpClient();
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(redirect + "favicon.ico")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(redirect + "?state=wrong&code=evil")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(redirect + "?error=access_denied")).StatusCode);
            var ok = await http.GetAsync($"{redirect}?state={state}&code={Uri.EscapeDataString("the code+/")}");
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.DoesNotContain("the code", await ok.Content.ReadAsStringAsync());
        }
    }

    private static Task<GoogleSignInResult> SignIn(FakeGoogle google, string query)
    {
        return new GoogleAuth(google).SignInAsync("cid", "sec", "", url =>
        {
            var q = Query(url);
            Assert.False(q.ContainsKey("login_hint"));
            _ = Task.Run(async () =>
            {
                using var http = new HttpClient();
                await http.GetAsync($"{q["redirect_uri"]}?state={q["state"]}&{query}");
            });
        }, Ct);
    }

    [Fact]
    public async Task SignIn_Denied_DoesNotRequestToken()
    {
        var google = new FakeGoogle(_ => throw new InvalidOperationException());
        var ex = await Assert.ThrowsAsync<GoogleAuthException>(() => SignIn(google, "error=access_denied"));
        Assert.Equal("access_denied", ex.Code);
        Assert.Equal("サインインを中止しました", GoogleAuth.Describe(ex));
        Assert.Empty(google.Requests);
    }

    [Fact]
    public async Task SignIn_WithoutMailPermission_Fails()
    {
        var ex = await Assert.ThrowsAsync<GoogleAuthException>(
            () => SignIn(new FakeGoogle(_ => (HttpStatusCode.OK, TokenJson("openid email"))), "code=c"));
        Assert.StartsWith("メールへのアクセスが許可されていません", GoogleAuth.Describe(ex));
    }

    [Fact]
    public async Task SignIn_Canceled()
    {
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new GoogleAuth(new FakeGoogle(_ => default)).SignInAsync("cid", "sec", "", _ => cts.Cancel(), cts.Token));
    }

    [Fact]
    public async Task AccessToken_IsCachedPerRefreshToken_UntilExpiry()
    {
        var n = 0;
        var expires = 3600;
        var google = new FakeGoogle(_ => (HttpStatusCode.OK, $$"""{"access_token":"at{{++n}}","expires_in":{{expires}}}"""));
        var auth = new GoogleAuth(google);
        Assert.Equal("at1", await auth.GetAccessTokenAsync("cid", "sec", "rt", Ct));
        Assert.Equal("at1", await auth.GetAccessTokenAsync("cid", "sec", "rt", Ct));
        Assert.Equal("refresh_token", Assert.Single(google.Requests)["grant_type"]);

        expires = 30; // 残り 1 分未満のものは使い回さない
        Assert.Equal("at2", await auth.GetAccessTokenAsync("cid", "sec", "other", Ct));
        Assert.Equal("at3", await auth.GetAccessTokenAsync("cid", "sec", "other", Ct));
    }

    [Fact]
    public async Task MissingClientSecret_IsExplained()
    {
        var google = new FakeGoogle(_ => (HttpStatusCode.BadRequest, """{"error":"invalid_request","error_description":"client_secret is missing."}"""));
        var ex = await Assert.ThrowsAsync<GoogleAuthException>(() => new GoogleAuth(google).GetAccessTokenAsync("cid", "", "rt", Ct));
        Assert.Equal("クライアント シークレットを入力してください。", GoogleAuth.Describe(ex));
    }

    [Fact]
    public async Task Refresh_Errors()
    {
        GoogleAuth Fail(HttpStatusCode s, string body) => new(new FakeGoogle(_ => (s, body)));

        // 取り消し・期限切れだけがサインインし直し。それ以外 (一時的な障害など) は区別する
        var ex = await Assert.ThrowsAsync<MailChecker.SignInRequiredException>(
            () => Fail(HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""").GetAccessTokenAsync("cid", "sec", "rt", Ct));
        Assert.StartsWith("Google へのサインインが必要です", ex.Message);

        var client = await Assert.ThrowsAsync<GoogleAuthException>(
            () => Fail(HttpStatusCode.Unauthorized, """{"error":"invalid_client","error_description":"x"}""").GetAccessTokenAsync("cid", "sec", "rt", Ct));
        Assert.Contains("クライアント シークレットが正しくありません", MailChecker.Describe(client));

        var down = await Assert.ThrowsAsync<GoogleAuthException>(
            () => Fail(HttpStatusCode.ServiceUnavailable, "<html>").GetAccessTokenAsync("cid", "sec", "rt", Ct));
        Assert.Equal("HTTP 503", down.Code);

        await Assert.ThrowsAsync<MailChecker.SignInRequiredException>(() => GoogleAuth.Default.GetTokenAsync(new Account { Auth = AuthMethod.Google }, Ct));
    }

    [Fact]
    public void Challenge_Rfc7636Example() =>
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", GoogleAuth.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));

    [Theory]
    [InlineData("")]
    [InlineData("a.!!.b")]
    [InlineData("a.e30.b")] // {}
    public void EmailFromIdToken_Invalid(string token) =>
        Assert.Throws<GoogleAuthException>(() => GoogleAuth.EmailFromIdToken(token));

    [Fact]
    public void Google_IsLimitedToGmail_AndRequiresTls()
    {
        var a = new Account { Protocol = MailProtocol.Imap, AcceptInvalidCertificate = true };
        Assert.True(MailServices.Google.ApplyTo(a));
        Assert.Equal(("imap.gmail.com", 993, AuthMethod.Google), (a.Host, a.Port, a.Auth));
        Assert.Same(MailServices.Google, MailServices.Detect(a));
        MailChecker.EnsureTrustedOAuthHost(a);
        Assert.False(MailChecker.AllowsInvalidCertificate(a));
        Assert.Throws<MailChecker.InsecureConnectionException>(() => MailChecker.EnsureSecure(a, isSecure: false));

        // 同じサーバでもパスワード認証なら、これまでどおりアプリ パスワードの方
        a.Auth = AuthMethod.Password;
        Assert.Equal("gmail", MailServices.Detect(a)?.Id);

        foreach (var host in new[] { "outlook.office365.com", "imap.gmail.com.evil.example", "" })
            Assert.Throws<MailChecker.UntrustedHostException>(() => MailChecker.EnsureTrustedOAuthHost(new Account { Auth = AuthMethod.Google, Host = host }));
        // Microsoft のトークンも Gmail には送らない
        Assert.Throws<MailChecker.UntrustedHostException>(() => MailChecker.EnsureTrustedOAuthHost(new Account { Auth = AuthMethod.Microsoft, Host = "imap.gmail.com" }));
    }
}

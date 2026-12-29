using Xunit;

namespace LookMailAlt.Tests;

/// <summary>POP3 のチェック / 本文取得を、テスト用の POP3 サーバ (FakePop3Server) に対して確かめる。</summary>
public class MailCheckerPop3Tests
{
    private const int Timeout = 10;

    private static Account AccountFor(FakePop3Server server, SecurityMode security = SecurityMode.None, int max = 200) => new()
    {
        Name = "test",
        Host = "127.0.0.1",
        Port = server.Port,
        Protocol = MailProtocol.Pop3,
        Security = security,
        User = "user",
        ProtectedPassword = "", // DPAPI は Linux で使えないので空 (サーバは何でも通す)
        MaxMessages = max,
    };

    private static CancellationToken Ct => new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;

    [Fact]
    public async Task Check_ReturnsHeadersOfNewMails()
    {
        using var server = new FakePop3Server().WithMessages(3);
        var result = await MailChecker.CheckAsync(AccountFor(server), new HashSet<string>(), Timeout, Ct);

        Assert.Equal(new[] { "uid1", "uid2", "uid3" }, result.ServerUids.OrderBy(x => x));
        Assert.Equal(3, result.NewItems.Count);
        var m = result.NewItems.Single(x => x.Uid == "uid2");
        Assert.Equal("Subject 2", m.Subject);
        Assert.Equal("s2@example.com", m.FromAddress);
        Assert.Equal(server.Messages[1].Size, m.Size);
        Assert.False(m.IsRead);
    }

    [Fact]
    public async Task Check_AttachmentMarkFromHeaders()
    {
        // TOP n 0 のヘッダ (MIME-Version + multipart/mixed) から添付ありと推定する
        using var server = new FakePop3Server();
        server.Messages.Add(new FakePop3Server.Message("a1",
            "Message-ID: <a1@test>\r\nFrom: a <a@example.com>\r\nSubject: pdf\r\nDate: Mon, 01 Jan 2024 10:00:00 +0900\r\n" +
            "MIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=\"b\"\r\n\r\n" +
            "--b\r\nContent-Type: text/plain\r\n\r\nbody\r\n--b\r\nContent-Type: application/pdf; name=\"a.pdf\"\r\n" +
            "Content-Disposition: attachment; filename=\"a.pdf\"\r\n\r\nJVBERg==\r\n--b--\r\n"));
        var result = await MailChecker.CheckAsync(AccountFor(server), new HashSet<string>(), Timeout, Ct);
        Assert.True(result.NewItems.Single().HasAttachment);
    }

    [Fact]
    public async Task Check_NeverModifiesServer_AndNeverFetchesBody()
    {
        using var server = new FakePop3Server().WithMessages(3);
        await MailChecker.CheckAsync(AccountFor(server), new HashSet<string>(), Timeout, Ct);

        var names = server.CommandNames.ToList();
        Assert.DoesNotContain("DELE", names);
        Assert.DoesNotContain("RSET", names);
        Assert.DoesNotContain("RETR", names); // 定期チェックで本文は取らない
        Assert.Contains("TOP", names);
        Assert.All(server.Commands.Where(c => c.StartsWith("TOP", StringComparison.OrdinalIgnoreCase)),
            c => Assert.EndsWith(" 0", c)); // ヘッダのみ (本文 0 行)
        Assert.Contains("QUIT", names);
    }

    [Fact]
    public async Task Check_OnlyNewestMaxMessages()
    {
        using var server = new FakePop3Server().WithMessages(5);
        var result = await MailChecker.CheckAsync(AccountFor(server, max: 2), new HashSet<string>(), Timeout, Ct);

        Assert.Equal(new[] { "uid4", "uid5" }, result.ServerUids.OrderBy(x => x));
        Assert.Equal(new[] { "uid4", "uid5" }, result.NewItems.Select(x => x.Uid).OrderBy(x => x));
        var tops = server.Commands.Where(c => c.StartsWith("TOP", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(new[] { "TOP 4 0", "TOP 5 0" }, tops.OrderBy(x => x));
    }

    [Fact]
    public async Task Check_SkipsKnownUids()
    {
        using var server = new FakePop3Server().WithMessages(3);
        var result = await MailChecker.CheckAsync(AccountFor(server), new HashSet<string> { "uid1", "uid3" }, Timeout, Ct);

        Assert.Equal(3, result.ServerUids.Count);
        Assert.Equal("uid2", Assert.Single(result.NewItems).Uid);
        Assert.Equal("TOP 2 0", Assert.Single(server.Commands, c => c.StartsWith("TOP", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Check_EmptyMailbox()
    {
        using var server = new FakePop3Server();
        var result = await MailChecker.CheckAsync(AccountFor(server), new HashSet<string>(), Timeout, Ct);
        Assert.Empty(result.ServerUids);
        Assert.Empty(result.NewItems);
    }

    [Fact]
    public async Task Check_WithoutUidl_UsesMessageId()
    {
        using var server = new FakePop3Server { SupportUidl = false }.WithMessages(2);
        var result = await MailChecker.CheckAsync(AccountFor(server), new HashSet<string>(), Timeout, Ct);
        Assert.Equal(new[] { "uid1@test", "uid2@test" },
            result.ServerUids.Select(x => x.Trim().Trim('<', '>')).OrderBy(x => x));
        Assert.DoesNotContain("DELE", server.CommandNames);
    }

    [Fact]
    public async Task Auto_OnPlaintextServer_AbortsBeforeSendingPassword()
    {
        using var server = new FakePop3Server().WithMessages(1);
        var ex = await Assert.ThrowsAsync<MailChecker.InsecureConnectionException>(
            () => MailChecker.CheckAsync(AccountFor(server, SecurityMode.Auto), new HashSet<string>(), Timeout, Ct));

        Assert.Contains("パスワードを送らずに中止", ex.Message);
        Assert.Equal(ex.Message, MailChecker.Describe(ex));
        Assert.DoesNotContain("USER", server.CommandNames);
        Assert.DoesNotContain("PASS", server.CommandNames);
        Assert.DoesNotContain("APOP", server.CommandNames);
    }

    // OAuthTokenProvider は static なので、触るテストはこのクラス (並列実行されない) にまとめる

    [Theory]
    [InlineData(SecurityMode.None)]
    [InlineData(SecurityMode.SslOnConnect)]
    public async Task MicrosoftSignIn_OtherHost_AbortsBeforeConnecting(SecurityMode security)
    {
        // Microsoft のサーバ以外にはトークンを送らない (受け取った側が Outlook のメールボックスを使えてしまう)
        using var server = new FakePop3Server().WithMessages(1);
        var a = AccountFor(server, security);
        a.Auth = AuthMethod.Microsoft;
        var calls = 0;
        var saved = MailChecker.OAuthTokenProvider;
        MailChecker.OAuthTokenProvider = (_, _) => { calls++; return Task.FromResult("token"); };
        try
        {
            var ex = await Assert.ThrowsAsync<MailChecker.UntrustedHostException>(
                () => MailChecker.CheckAsync(a, new HashSet<string>(), Timeout, Ct));
            Assert.Equal(ex.Message, MailChecker.Describe(ex));
            await Assert.ThrowsAsync<MailChecker.UntrustedHostException>(() => MailChecker.TestAsync(a, Timeout, Ct));
            await Assert.ThrowsAsync<MailChecker.UntrustedHostException>(() => MailChecker.FetchMessageAsync(a, "uid1", Timeout, Ct));
        }
        finally { MailChecker.OAuthTokenProvider = saved; }

        Assert.Equal(0, calls);
        Assert.Empty(server.Commands); // 接続後のコマンドを 1 つも送っていない
    }

    [Theory]
    [InlineData(SecurityMode.None)]
    [InlineData(SecurityMode.Auto)]
    [InlineData(SecurityMode.StartTls)]
    public void MicrosoftSignIn_RequiresEncryption_EvenWhenNone(SecurityMode security)
    {
        var a = new Account { Auth = AuthMethod.Microsoft, Host = "outlook.office365.com", Security = security };
        var ex = Assert.Throws<MailChecker.InsecureConnectionException>(() => MailChecker.EnsureSecure(a, isSecure: false));
        Assert.Contains("サインイン情報を送らずに中止", ex.Message);
        MailChecker.EnsureSecure(a, isSecure: true); // 暗号化されていれば通る
    }

    [Fact]
    public void Password_None_AllowsPlaintext_AutoDoesNot()
    {
        MailChecker.EnsureSecure(new Account { Security = SecurityMode.None }, isSecure: false);
        Assert.Throws<MailChecker.InsecureConnectionException>(() => MailChecker.EnsureSecure(new Account { Security = SecurityMode.Auto }, isSecure: false));
    }

    [Fact]
    public void InvalidCertificate_OnlyForManualPasswordAccounts()
    {
        var home = new Account { Host = "prime.lan", Protocol = MailProtocol.Pop3, Port = 995, Security = SecurityMode.SslOnConnect, AcceptInvalidCertificate = true };
        Assert.True(MailChecker.AllowsInvalidCertificate(home));
        Assert.False(MailChecker.AllowsInvalidCertificate(new Account { Host = "prime.lan", AcceptInvalidCertificate = false }));

        // Microsoft のサインインでは無視しない
        var ms = new Account { Host = "outlook.office365.com", Auth = AuthMethod.Microsoft, AcceptInvalidCertificate = true };
        Assert.False(MailChecker.AllowsInvalidCertificate(ms));

        // 一覧から選べるサービス (Gmail など) でも無視しない
        var gmail = new Account { Protocol = MailProtocol.Imap, AcceptInvalidCertificate = true };
        MailServices.All.Single(s => s.Id == "gmail").ApplyTo(gmail);
        Assert.False(MailChecker.AllowsInvalidCertificate(gmail));
    }

    [Fact]
    public void SignInRequired_Describe()
    {
        var ex = new MailChecker.SignInRequiredException("invalid_grant");
        Assert.StartsWith("Microsoft へのサインインが必要です", ex.Message);
        Assert.EndsWith("(invalid_grant)", ex.Message);
        Assert.Equal(ex.Message, MailChecker.Describe(ex));
        var a = new Account { Auth = AuthMethod.Microsoft };
        Assert.Contains("POP/IMAP が有効か", MailChecker.Describe(new MailKit.Security.AuthenticationException(), a));
    }

    [Fact]
    public async Task Fetch_RetrievesBodyOfRequestedMail_WithoutModifyingServer()
    {
        using var server = new FakePop3Server().WithMessages(3);
        var msg = await MailChecker.FetchMessageAsync(AccountFor(server), "uid2", Timeout, Ct);

        Assert.Equal("Subject 2", msg.Subject);
        Assert.Contains("Body 2", msg.TextBody);
        Assert.Contains(".line starting with dot", msg.TextBody); // ドットスタッフィングが戻る
        Assert.Contains("RETR 2", server.Commands);
        Assert.DoesNotContain("DELE", server.CommandNames);
    }

    [Fact]
    public async Task Fetch_DeletedOnServer_Throws()
    {
        using var server = new FakePop3Server().WithMessages(1);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => MailChecker.FetchMessageAsync(AccountFor(server), "gone", Timeout, Ct));
        Assert.DoesNotContain("RETR", server.CommandNames);
    }

    [Theory]
    [InlineData(2, int.MaxValue)]
    [InlineData(int.MaxValue, 2)]
    public async Task Check_ShortUidlOrListResponse_ThrowsClearError(int uidlLimit, int listLimit)
    {
        using var server = new FakePop3Server { UidlLimit = uidlLimit, ListLimit = listLimit }.WithMessages(3);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => MailChecker.CheckAsync(AccountFor(server), new HashSet<string>(), Timeout, Ct));
        Assert.StartsWith("サーバの応答が正しくありません (メール 3 件", ex.Message);
        Assert.Equal(ex.Message, MailChecker.Describe(ex));
    }

    [Fact]
    public void ParseImapUid_Valid() => Assert.Equal((12u, 4294967295u), MailChecker.ParseImapUid("12:4294967295"));

    [Theory]
    [InlineData("")]
    [InlineData("12")]
    [InlineData("12:")]
    [InlineData(":3")]
    [InlineData("a:b")]
    [InlineData("1:2:3")]
    [InlineData("1:-2")]
    [InlineData("1:0")]
    [InlineData("1:4294967296")]
    public async Task ParseImapUid_Broken_ThrowsClearErrorBeforeConnecting(string uid)
    {
        // 接続前に判定するので、つながらないサーバでも識別子のエラーになる
        var a = new Account { Host = "127.0.0.1", Port = 1, Protocol = MailProtocol.Imap, Security = SecurityMode.None };
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => MailChecker.FetchMessageAsync(a, uid, Timeout, Ct));
        Assert.StartsWith("メールの識別子が正しくない", ex.Message);
    }

    [Fact]
    public async Task Test_ReturnsMessageCount()
    {
        using var server = new FakePop3Server().WithMessages(4);
        Assert.Equal(4, await MailChecker.TestAsync(AccountFor(server), Timeout, Ct));
    }

    [Fact]
    public void Describe_KnownExceptions()
    {
        Assert.Equal("タイムアウトしました", MailChecker.Describe(new TimeoutException()));
        Assert.Equal("キャンセルされました", MailChecker.Describe(new OperationCanceledException()));
        Assert.StartsWith("認証に失敗しました", MailChecker.Describe(new MailKit.Security.AuthenticationException()));
        Assert.StartsWith("サーバに接続できません", MailChecker.Describe(new System.Net.Sockets.SocketException(10061)));
        Assert.Equal("other", MailChecker.Describe(new Exception("other")));
    }
}

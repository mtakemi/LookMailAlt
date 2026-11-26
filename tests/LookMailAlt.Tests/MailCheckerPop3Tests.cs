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

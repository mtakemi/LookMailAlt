using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace LookMailAlt.Tests;

/// <summary>
/// テスト用の最小限の POP3 サーバ (平文、127.0.0.1)。受け取ったコマンドを記録するので、
/// 「サーバのメールを変更しない (DELE を送らない)」「チェックではヘッダしか取らない」ことを確かめられる。
/// </summary>
public sealed class FakePop3Server : IDisposable
{
    public sealed record Message(string Uid, string Raw)
    {
        public int Size => Encoding.UTF8.GetByteCount(Raw);
        public string HeaderPart => Raw[..(Raw.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 2)];
    }

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();
    public List<Message> Messages { get; } = new();
    public bool SupportUidl { get; set; } = true;
    /// <summary>UIDL / LIST の一覧で返す件数の上限 (件数の足りない異常な応答の再現用)</summary>
    public int UidlLimit { get; set; } = int.MaxValue;
    public int ListLimit { get; set; } = int.MaxValue;
    /// <summary>受け取ったコマンド (PASS の値は伏せる)</summary>
    public ConcurrentQueue<string> Commands { get; } = new();
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public FakePop3Server()
    {
        _listener.Start();
        _ = AcceptLoop();
    }

    public static string MakeMessage(int i, string uid) =>
        $"Message-ID: <{uid}@test>\r\n" +
        $"From: Sender {i} <s{i}@example.com>\r\n" +
        "To: me@example.com\r\n" +
        $"Subject: Subject {i}\r\n" +
        $"Date: Mon, 01 Jan 2024 10:{i:00}:00 +0900\r\n" +
        "Content-Type: text/plain; charset=us-ascii\r\n" +
        "\r\n" +
        $"Body {i}\r\n" +
        ".line starting with dot\r\n";

    public FakePop3Server WithMessages(int count)
    {
        for (int i = 1; i <= count; i++) Messages.Add(new Message("uid" + i, MakeMessage(i, "uid" + i)));
        return this;
    }

    public IEnumerable<string> CommandNames => Commands.Select(c => c.Split(' ')[0].ToUpperInvariant());

    private async Task AcceptLoop()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                _ = Task.Run(() => Serve(client));
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (SocketException) { }
    }

    private async Task Serve(TcpClient client)
    {
        using var _ = client;
        var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.Latin1);
        async Task Send(string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            await stream.WriteAsync(bytes);
            await stream.FlushAsync();
        }
        async Task SendMulti(string first, IEnumerable<string> lines)
        {
            var sb = new StringBuilder(first + "\r\n");
            foreach (var l in lines) sb.Append(l.StartsWith('.') ? "." + l : l).Append("\r\n");
            sb.Append(".\r\n");
            await Send(sb.ToString());
        }
        static IEnumerable<string> Lines(string s) => s.Split("\r\n").SkipLast(1);
        Message? Get(string arg) => int.TryParse(arg, out var n) && n >= 1 && n <= Messages.Count ? Messages[n - 1] : null;

        try
        {
            await Send("+OK fake pop3 ready\r\n");
            while (await reader.ReadLineAsync() is { } line)
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var cmd = parts.Length > 0 ? parts[0].ToUpperInvariant() : "";
                Commands.Enqueue(cmd == "PASS" ? "PASS ***" : line);
                var arg = parts.Length > 1 ? parts[1] : "";
                switch (cmd)
                {
                    case "CAPA":
                        var caps = new List<string> { "USER", "TOP" };
                        if (SupportUidl) caps.Add("UIDL");
                        await SendMulti("+OK capability list follows", caps);
                        break;
                    case "USER":
                    case "PASS":
                    case "NOOP":
                        await Send("+OK\r\n");
                        break;
                    case "STAT":
                        await Send($"+OK {Messages.Count} {Messages.Sum(m => m.Size)}\r\n");
                        break;
                    case "UIDL" when !SupportUidl:
                        await Send("-ERR not supported\r\n");
                        break;
                    case "UIDL" when arg == "":
                        await SendMulti("+OK", Messages.Select((m, i) => $"{i + 1} {m.Uid}").Take(UidlLimit));
                        break;
                    case "UIDL":
                        await Send(Get(arg) is { } um ? $"+OK {arg} {um.Uid}\r\n" : "-ERR no such message\r\n");
                        break;
                    case "LIST" when arg == "":
                        await SendMulti("+OK", Messages.Select((m, i) => $"{i + 1} {m.Size}").Take(ListLimit));
                        break;
                    case "LIST":
                        await Send(Get(arg) is { } lm ? $"+OK {arg} {lm.Size}\r\n" : "-ERR no such message\r\n");
                        break;
                    case "TOP":
                        if (Get(arg) is { } tm) await SendMulti("+OK", Lines(tm.HeaderPart).Append(""));
                        else await Send("-ERR no such message\r\n");
                        break;
                    case "RETR":
                        if (Get(arg) is { } rm) await SendMulti("+OK", Lines(rm.Raw));
                        else await Send("-ERR no such message\r\n");
                        break;
                    case "QUIT":
                        await Send("+OK bye\r\n");
                        return;
                    default:
                        await Send("-ERR unknown command\r\n");
                        break;
                }
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
    }
}

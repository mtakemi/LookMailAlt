using System.Text;

namespace LookMailAlt;

internal static class Program
{
    /// <summary>再起動用の起動オプション: 前のプロセスが終わる (多重起動防止の Mutex が空く) のを待ってから常駐する</summary>
    public const string RestartArg = "--restart";
    private static readonly TimeSpan RestartWait = TimeSpan.FromSeconds(15);

    [STAThread]
    private static void Main()
    {
        var args = Environment.GetCommandLineArgs();
        var restart = args.Contains(RestartArg, StringComparer.OrdinalIgnoreCase);
        using var mutex = new Mutex(false, @"Local\LookMailAlt.SingleInstance");
        bool owned;
        try { owned = mutex.WaitOne(restart ? RestartWait : TimeSpan.Zero); }
        catch (AbandonedMutexException) { owned = true; } // 前のプロセスが解放せずに終わった (= もう居ない)
        if (!owned)
        {
            // 再起動待ちで前のプロセスが終わらなかった時は、二重に常駐しないよう何もしない
            if (restart) return;
            // 既に常駐している: メッセージを出す代わりに、常駐側に一覧 (--settings なら設定画面) を開いてもらう
            var settings = args.Contains("--settings", StringComparer.OrdinalIgnoreCase);
            Native.SignalRunningInstance(settings ? 1 : 0);
            return;
        }
        try { Run(); }
        finally { mutex.ReleaseMutex(); }
    }

    private static void Run()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // 宣言なしの 8bit ヘッダ (生 Shift_JIS 等) のフォールバック
        MimeKit.ParserOptions.Default.CharsetEncoding = Encoding.GetEncoding(932);

        // Windows 11 の表示崩れ対策: モニタごとの DPI に追従させる
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Log.Write("UI exception: " + e.Exception);
            MessageBox.Show(e.Exception.Message, L.T("LookMailAlt エラー", "LookMailAlt error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        };

        Application.Run(new TrayApp());
    }
}

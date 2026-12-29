using System.Diagnostics;
using System.Media;
using System.Net.NetworkInformation;
using MimeKit;

namespace LookMailAlt;

/// <summary>タスクトレイ常駐とメールチェックのスケジューリング。</summary>
internal sealed class TrayApp : ApplicationContext
{
    public AppSettings Settings { get; private set; }
    public List<MailItem> Items { get; }

    private readonly NotifyIcon _tray;
    private readonly ListForm _list;
    private readonly HotKeyWindow _hotKey = new();
    private readonly System.Windows.Forms.Timer _scheduler = new() { Interval = 10_000 };
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 400 };
    private readonly System.Windows.Forms.Timer _clickTimer = new() { Interval = SystemInformation.DoubleClickTime };
    private readonly Dictionary<string, DateTime> _lastCheck = new();
    private readonly HashSet<string> _running = new();
    private readonly Dictionary<string, string> _errors = new();
    private readonly Dictionary<string, MimeMessage> _bodyCache = new();
    private readonly Queue<string> _bodyCacheOrder = new();
    private readonly CancellationTokenSource _cts = new();
    private SettingsForm? _settingsForm;
    private bool _animPhase;

    public event EventHandler? ItemsChanged;
    public event EventHandler? StatusChanged;

    public TrayApp()
    {
        Settings = Store.LoadSettings();
        L.Apply(Settings.Language); // 画面を作る前に言語を決める (変更は再起動で反映)
        Log.Enabled = Settings.EnableLog;
        MailChecker.OAuthTokenProvider = (a, ct) => a.Auth == AuthMethod.Google
            ? GoogleAuth.Default.GetTokenAsync(a, ct) : MicrosoftAuth.GetTokenAsync(a, ct);
        // 一覧を保存しない設定 (既定) では、起動時は空から始めてサーバから取り直す
        Items = Settings.SaveMailState ? Store.LoadState() : new();
        PruneState();
        ListForm.CleanEditorTemp();
        foreach (var i in Items) FilterEngine.Apply(Settings.Filters, i);

        _list = new ListForm(this);

        var menu = new ContextMenuStrip();
        // 並びは LookMail と同じ
        menu.Items.Add(L.T("LookMailAlt について(&A)...", "&About LookMailAlt..."), null, (_, _) => ShowAbout());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("一覧表示／非表示(&L)", "Show/hide &list"), null, (_, _) => ToggleList(fromTray: true)).Font = new Font(menu.Font, FontStyle.Bold);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("メーラー起動(&M)", "Start &mail client"), null, (_, _) => LaunchMailer());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("設定(&S)...", "&Settings..."), null, (_, _) => OpenSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("今すぐチェック(&C)", "&Check now"), null, (_, _) => CheckAll());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("終了(&X)", "E&xit"), null, (_, _) => ExitApp());

        _tray = new NotifyIcon { ContextMenuStrip = menu, Text = "LookMailAlt", Visible = true };
        // LookMail と同じく ダブルクリック = 今すぐチェック。シングルクリックは一覧の表示/非表示
        // (ダブルクリックと区別するため、ダブルクリック時間だけ待ってから処理)
        _clickTimer.Tick += (_, _) => { _clickTimer.Stop(); ToggleList(fromTray: true); };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) { _clickTimer.Stop(); _clickTimer.Start(); } };
        _tray.MouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) { _clickTimer.Stop(); CheckAll(); _list.ShowList(true); } };

        _hotKey.Pressed += (_, _) => ToggleList(fromTray: false);
        _hotKey.DigitPressed += (_, n) => ShowOnDisplay(n);
        _hotKey.ActivateRequested += (_, req) => { if (req == 1) OpenSettings(); else _list.ShowList(true); };
        RegisterHotKey(showError: false);

        _scheduler.Tick += (_, _) => RunDueChecks();
        _anim.Tick += (_, _) => { _animPhase = !_animPhase; UpdateTray(); };

        var now = DateTime.Now;
        foreach (var a in Settings.Accounts)
            _lastCheck[a.Id] = Settings.CheckOnStartup ? DateTime.MinValue : now;

        UpdateTray();
        _scheduler.Start();

        if (Settings.Accounts.Count == 0)
        {
            // 初回起動: 設定画面を開く (元ソフトと同じ流れ)
            var t = new System.Windows.Forms.Timer { Interval = 300 };
            t.Tick += (_, _) => { t.Dispose(); OpenSettings(); };
            t.Start();
        }
        else if (Environment.GetCommandLineArgs().Contains("--settings", StringComparer.OrdinalIgnoreCase))
        {
            // 動作確認用: 起動直後に設定画面を開く
            var t = new System.Windows.Forms.Timer { Interval = 300 };
            t.Tick += (_, _) => { t.Dispose(); OpenSettings(); };
            t.Start();
        }
        else if (Environment.GetCommandLineArgs().Contains("--show", StringComparer.OrdinalIgnoreCase))
        {
            // 動作確認用: 起動直後に一覧を新着ポップアップと同じ方法 (非アクティブ) で表示
            var t = new System.Windows.Forms.Timer { Interval = 1500 };
            t.Tick += (_, _) => { t.Dispose(); _list.ShowList(activate: false); };
            t.Start();
        }
        else if (Settings.CheckOnStartup)
        {
            var t = new System.Windows.Forms.Timer { Interval = 2000 };
            t.Tick += (_, _) => { t.Dispose(); RunDueChecks(); };
            t.Start();
        }
    }

    // ---------------- 公開 API (ListForm / SettingsForm から使う) ----------------

    public IEnumerable<MailItem> VisibleItems
    {
        get
        {
            var ids = Settings.Accounts.Select(a => a.Id).ToHashSet();
            return Items.Where(i => !i.Trashed && !i.Hidden && ids.Contains(i.AccountId));
        }
    }

    public Account? FindAccount(string id) => Settings.Accounts.FirstOrDefault(a => a.Id == id);

    public bool IsChecking => _running.Count > 0;

    public string StatusText
    {
        get
        {
            if (IsChecking)
                return L.T("チェック中: ", "Checking: ") + string.Join(", ", _running.Select(id => FindAccount(id)?.DisplayName ?? "?"));
            if (_errors.Count > 0)
                return L.T("エラー: ", "Error: ") + string.Join(" / ", _errors.Select(e => $"{FindAccount(e.Key)?.DisplayName}: {e.Value}"));
            var last = _lastCheck.Values.Where(v => v != DateTime.MinValue).DefaultIfEmpty().Max();
            return last == default ? "" : L.T($"最終チェック {last:HH:mm:ss}", $"Last checked {last:HH:mm:ss}");
        }
    }

    public void CheckAll()
    {
        foreach (var a in Settings.Accounts.Where(a => a.Enabled)) _ = CheckAccountAsync(a, manual: true);
    }

    public void ShowList(bool activate) => _list.ShowList(activate);

    /// <summary>設定の「適用」時: 新しい設定で一覧を出し直して見た目を確認できるようにする</summary>
    public void ShowListForCheck() => _list.ShowAgain(activate: false);

    public void ToggleList(bool fromTray)
    {
        // トレイをクリックした時点でフォーカスはタスクバーに移るので、トレイからは「表示中なら閉じる」
        // 一覧にフォーカスがある状態でトレイをクリックすると、先にフォーカス喪失で閉じるので、そのまま閉じた扱いにする
        if (fromTray && Environment.TickCount64 - _list.LastDeactivateHide < SystemInformation.DoubleClickTime + 500) { ClearNew(); return; }
        var hide = fromTray ? _list.IsShown : _list.IsShown && _list.ContainsFocus;
        if (hide)
        {
            _list.HideList();
            ClearNew();
        }
        else _list.ShowList(true);
    }

    /// <summary>ユーザーが一覧を見たので「新着」状態を解除する。</summary>
    public void ClearNew()
    {
        var changed = false;
        foreach (var i in Items.Where(i => i.IsNew)) { i.IsNew = false; changed = true; }
        if (changed) { UpdateTray(); ItemsChanged?.Invoke(this, EventArgs.Empty); }
    }

    public void MarkRead(IEnumerable<MailItem> items, bool read)
    {
        foreach (var i in items) { i.IsRead = read; if (read) i.IsNew = false; }
        SaveState();
        UpdateTray();
    }

    /// <summary>本文を取得して分かった添付の有無を一覧に反映する。変わったら true</summary>
    public bool SetHasAttachment(MailItem item, bool has)
    {
        if (item.HasAttachment == has) return false;
        item.HasAttachment = has;
        SaveState();
        return true;
    }

    public void Trash(IEnumerable<MailItem> items)
    {
        foreach (var i in items) { i.Trashed = true; i.IsNew = false; }
        SaveState();
        UpdateTray();
        ItemsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<MimeMessage> GetMessageAsync(MailItem item)
    {
        if (_bodyCache.TryGetValue(item.Key, out var cached)) return cached;
        var a = FindAccount(item.AccountId) ?? throw new InvalidOperationException(L.T("アカウントが見つかりません。", "The account was not found."));
        var msg = await MailChecker.FetchMessageAsync(a, item.Uid, Settings.TimeoutSeconds, _cts.Token);
        _bodyCache[item.Key] = msg;
        _bodyCacheOrder.Enqueue(item.Key);
        while (_bodyCacheOrder.Count > 50) _bodyCache.Remove(_bodyCacheOrder.Dequeue());
        return msg;
    }

    /// <summary>
    /// 修飾キー + 数字で指定したディスプレイ (設定の「表示ディスプレイ」と同じ形式。モニタのデバイスパスで覚えるので、
    /// 入力切替で \\.\DISPLAYn の番号が振り直されても同じモニタに出る)。設定の「表示ディスプレイ」より優先する。
    /// 保存しない: 設定を変更する (ApplySettings) か再起動するまで有効。
    /// </summary>
    public string? DisplayOverride { get; private set; }

    /// <summary>修飾キー + n: n 番目のディスプレイ (設定画面の「ディスプレイ n」と同じ番号 = 左から n 番目) に一覧を出す</summary>
    private void ShowOnDisplay(int n)
    {
        var monitors = Displays.Current();
        if (n < 1 || n > monitors.Count) return;
        DisplayOverride = DisplayRule.ToSetting(monitors[n - 1], monitors);
        Log.Write($"display override: {n} ({DisplayOverride})");
        _list.ShowAgain(activate: true);
    }

    public void ApplySettings(AppSettings s)
    {
        DisplayOverride = null;
        // 設定画面は開いた時点のコピーを編集するので、その後のチェックで進んだ時刻を引き継ぐ
        foreach (var a in s.Accounts)
        {
            if (FindAccount(a.Id)?.LastCheckedUtc is { } t && (a.LastCheckedUtc == null || t > a.LastCheckedUtc)) a.LastCheckedUtc = t;
        }
        // Microsoft のサインインを使うアカウントを消した・パスワードに戻した: 保存したトークンも消す
        var msUsers = new Func<AppSettings, IEnumerable<string>>(x => x.Accounts.Where(a => a.Auth == AuthMethod.Microsoft).Select(a => a.User.Trim().ToLowerInvariant()));
        foreach (var user in msUsers(Settings).Except(msUsers(s)).ToList()) _ = MicrosoftAuth.SignOutAsync(user);
        var wasSaving = Settings.SaveMailState;
        Settings = s;
        // 削除したアカウントのメールは一覧 (保存する設定なら state.json) からも消す
        if (RemoveOrphanItems() > 0 && wasSaving) SaveState();
        // 一覧の保存を切り替えた: オンなら今の一覧をすぐ保存、オフなら保存済みの一覧 (メールのヘッダを含む) を消す
        if (s.SaveMailState && !wasSaving) Store.SaveState(Items);
        else if (!s.SaveMailState && wasSaving) Store.DeleteState();
        Log.Enabled = s.EnableLog;
        Store.SaveSettings(s);
        foreach (var a in s.Accounts) _lastCheck.TryAdd(a.Id, DateTime.MinValue);
        foreach (var gone in _errors.Keys.Where(k => FindAccount(k) == null).ToList()) _errors.Remove(gone);
        FilterEngine.ResetTimeouts();
        foreach (var i in Items) FilterEngine.Apply(s.Filters, i);
        RegisterHotKey(showError: true);
        _list.ApplySettings();
        UpdateTray();
        ItemsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SaveWindowState() => Store.SaveSettings(Settings);

    public void OpenSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.Activate();
            return;
        }
        _hotKey.Unregister();
        _settingsForm = new SettingsForm(this);
        _settingsForm.FormClosed += (_, _) => { _settingsForm = null; RegisterHotKey(showError: false); };
        _settingsForm.Show();
        _settingsForm.Activate();
    }

    public void LaunchMailer()
    {
        var path = Settings.MailerPath;
        try
        {
            if (string.IsNullOrWhiteSpace(path))
                Process.Start(new ProcessStartInfo("mailto:") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) ?? "" });
        }
        catch (Exception ex)
        {
            MessageBox.Show(L.T("メーラーを起動できませんでした。\n", "Could not start the mail client.\n") + ex.Message, "LookMailAlt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public static void ShowAbout()
    {
        var v = AppVersion.Display(typeof(TrayApp).Assembly);
        MessageBox.Show(L.T(
                $"LookMailAlt {v}\n\nWindows 11 向けメールチェッカー\nPOP3 / APOP / IMAP / SSL・TLS 対応\n\n設定ファイル: {Store.SettingsPath}",
                $"LookMailAlt {v}\n\nMail checker for Windows 11\nPOP3 / APOP / IMAP / SSL/TLS\n\nSettings file: {Store.SettingsPath}"),
            L.T("バージョン情報", "About"), MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private int RemoveOrphanItems() => ListLimit.RemoveOrphans(Items, Settings.Accounts.Select(a => a.Id).ToHashSet());

    /// <summary>
    /// 保存済みの一覧を アカウントごとに新しい方から MaxMessages 件に絞り、大きなヘッダを捨てる。
    /// (以前のビルドで全件のヘッダを保存してしまった state.json を軽くするため)
    /// </summary>
    private void PruneState()
    {
        var before = Items.Count;
        RemoveOrphanItems(); // 以前のバージョンでは、削除したアカウントのメールが残っていた
        var keep = new HashSet<MailItem>(ReferenceEqualityComparer.Instance);
        foreach (var g in Items.GroupBy(i => i.AccountId))
        {
            var max = FindAccount(g.Key)?.MaxMessages ?? 200;
            foreach (var i in g.OrderByDescending(i => i.Date).Take(Math.Max(1, max))) keep.Add(i);
        }
        Items.RemoveAll(i => !keep.Contains(i));
        foreach (var i in Items)
        {
            i.Headers.RemoveAll(h => MailItem.IsBulkyHeader(h.Name));
            foreach (var h in i.Headers.Where(h => h.Value.Length > 300)) h.Value = h.Value[..300];
        }
        if (before != Items.Count) Log.Write($"state pruned: {before} -> {Items.Count}");
        SaveState();
    }

    /// <summary>一覧を保存する設定の時だけ state.json に書く (既定はメモリだけ)</summary>
    private void SaveState()
    {
        if (Settings.SaveMailState) Store.SaveState(Items);
    }

    // ---------------- チェック ----------------

    private void RunDueChecks()
    {
        if (Settings.SkipWhenOffline && !NetworkInterface.GetIsNetworkAvailable()) return;
        var now = DateTime.Now;
        foreach (var a in Settings.Accounts.Where(a => a.Enabled))
        {
            var last = _lastCheck.GetValueOrDefault(a.Id, DateTime.MinValue);
            if (now - last >= TimeSpan.FromMinutes(Math.Max(1, a.IntervalMinutes))) _ = CheckAccountAsync(a, manual: false);
        }
    }

    private async Task CheckAccountAsync(Account a, bool manual)
    {
        if (!_running.Add(a.Id)) return;
        _lastCheck[a.Id] = DateTime.Now;
        var startedUtc = DateTimeOffset.UtcNow;
        OnStatusChanged();
        try
        {
            var known = Items.Where(i => i.AccountId == a.Id).Select(i => i.Uid).ToHashSet();
            var result = await MailChecker.CheckAsync(a, known, Settings.TimeoutSeconds, _cts.Token);
            // 通信中に設定でアカウントが削除された: 結果を取り込まない (下のエラーも残さない)
            if (FindAccount(a.Id) == null) return;
            _errors.Remove(a.Id);
            Merge(a, result, startedUtc);
        }
        catch (Exception ex) when (!_cts.IsCancellationRequested)
        {
            if (FindAccount(a.Id) == null) return;
            var msg = MailChecker.Describe(ex, a);
            _errors[a.Id] = msg;
            Log.Write($"[{a.DisplayName}] check failed: {ex}");
            if (manual) _tray.ShowBalloonTip(5000, "LookMailAlt - " + a.DisplayName, msg, ToolTipIcon.Warning);
        }
        catch (OperationCanceledException) { }
        finally
        {
            _running.Remove(a.Id);
            OnStatusChanged();
        }
    }

    private void Merge(Account a, CheckResult result, DateTimeOffset startedUtc)
    {
        var changed = false;
        if (Settings.ServerSync)
        {
            var removed = Items.RemoveAll(i => i.AccountId == a.Id && !result.ServerUids.Contains(i.Uid));
            changed |= removed > 0;
        }

        // 初回チェックや、一覧を保存しない設定での再起動後: 既にサーバにあったメールは新着通知しない (NewMailRule)
        var cur = FindAccount(a.Id) ?? a;
        var hasItems = Items.Any(i => i.AccountId == a.Id);
        var baselineDone = cur.BaselineDone;
        var lastChecked = cur.LastCheckedUtc;
        // 前回チェックの時刻は終了時に設定と一緒に保存する (チェックのたびに設定ファイルを書かない)
        cur.LastCheckedUtc = startedUtc;
        if (!cur.BaselineDone) { cur.BaselineDone = true; Store.SaveSettings(Settings); }

        var notify = new List<MailItem>();
        foreach (var item in result.NewItems)
        {
            if (NewMailRule.StartsAsRead(item, hasItems, baselineDone, lastChecked)) item.IsRead = true;
            item.IsNew = !item.IsRead;
            FilterEngine.Apply(Settings.Filters, item);
            Items.Add(item);
            changed = true;
            if (item.IsNew && !item.Hidden) notify.Add(item);
        }
        // サーバ同期がオフでも、一覧はアカウントごとに MaxMessages 件まで (対象範囲外になった古いメールから消す)
        var trimmed = ListLimit.Trim(Items, a.Id, cur.MaxMessages, result.ServerUids);
        changed |= trimmed > 0;
        Log.Write($"[{a.DisplayName}] checked={result.ServerUids.Count} new={result.NewItems.Count} notify={notify.Count} trimmed={trimmed}");

        if (changed)
        {
            SaveState();
            ItemsChanged?.Invoke(this, EventArgs.Empty);
        }
        if (notify.Count > 0)
        {
            if (Settings.PlaySound && File.Exists(Settings.SoundFile))
            {
                try { using var p = new SoundPlayer(Settings.SoundFile); p.Play(); } catch { }
            }
            // フォーカスを奪わずに表示
            _list.ShowList(activate: false);
        }
    }

    private void OnStatusChanged()
    {
        if (IsChecking && !_anim.Enabled) _anim.Start();
        if (!IsChecking) _anim.Stop();
        UpdateTray();
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateTray()
    {
        var visible = VisibleItems.ToList();
        var newCount = visible.Count(i => i.IsNew);
        var unread = visible.Count(i => !i.IsRead);

        var state = IsChecking ? (_animPhase ? TrayState.Checking1 : TrayState.Checking2)
            : newCount > 0 ? TrayState.NewMail
            : _errors.Count > 0 ? TrayState.Error
            : TrayState.Idle;
        _tray.Icon = IconFactory.Get(state, SystemInformation.SmallIconSize.Width);

        string tip;
        if (_errors.Count > 0 && !IsChecking)
            tip = L.T("LookMailAlt - 受信エラー\n", "LookMailAlt - receive error\n") + string.Join("\n", _errors.Select(e => $"{FindAccount(e.Key)?.DisplayName}: {e.Value}"));
        else
            tip = L.T($"LookMailAlt - 新着 {newCount} / 未読 {unread} / 全 {visible.Count}", $"LookMailAlt - new {newCount} / unread {unread} / total {visible.Count}");
        _tray.Text = tip.Length > 127 ? tip[..127] : tip;
    }

    private void RegisterHotKey(bool showError)
    {
        if (!_hotKey.Register(Settings.HotKeyModifiers, Settings.HotKeyKey, Settings.DisplayHotKeyModifiers) && showError)
            MessageBox.Show(L.T($"ホットキー {HotKeyWindow.Format(Settings.HotKeyModifiers, Settings.HotKeyKey)} を登録できませんでした。他のアプリが使用中の可能性があります。",
                    $"Could not register the hotkey {HotKeyWindow.Format(Settings.HotKeyModifiers, Settings.HotKeyKey)}. Another app may be using it."),
                "LookMailAlt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    /// <summary>
    /// 再起動 (言語の変更など、起動時にしか反映しない設定のため)。
    /// 新しいプロセスを --restart 付きで先に起動し、こちらが終了して多重起動防止の Mutex が空くのを待ってもらう。
    /// </summary>
    public void Restart()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            psi.ArgumentList.Add(Program.RestartArg);
            System.Diagnostics.Process.Start(psi);
        }
        catch (Exception ex)
        {
            MessageBox.Show(L.T("再起動できませんでした。手動で起動し直してください。\n", "Could not restart. Please start LookMailAlt again manually.\n") + ex.Message,
                "LookMailAlt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        ExitApp();
    }

    private void ExitApp()
    {
        _cts.Cancel();
        _list.SaveLayout();
        Store.SaveSettings(Settings);
        SaveState();
        ListForm.CleanEditorTemp();
        _tray.Visible = false;
        _tray.Dispose();
        _hotKey.Dispose();
        ExitThread();
    }
}

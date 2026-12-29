using Microsoft.Win32;

namespace LookMailAlt;

internal sealed class SettingsForm : Form
{
    private readonly TrayApp _app;
    private AppSettings _s;

    // アカウント / フィルタ
    private readonly ListView _accList = MakeList((L.T("表示名", "Name"), 120), (L.T("種類", "Type"), 70), (L.T("サーバ", "Server"), 170),
        (L.T("ユーザ", "User"), 120), (L.T("間隔", "Interval"), 56));
    private readonly ListView _filterList = MakeList((L.T("有効", "On"), 44), (L.T("内容", "Rule"), 470));

    // 表示
    private readonly ComboBox _scheme = Ui.Combo();
    private readonly ColorButton _cBg = new(Color.Black), _cFrom = new(Color.Black), _cSubject = new(Color.Black), _cDate = new(Color.Black),
        _cSel = new(Color.Black), _cPre = new(Color.Black), _cPreBg = new(Color.Black);
    private readonly Button _listFont = new() { AutoSize = true }, _previewFont = new() { AutoSize = true };
    private readonly ComboBox _position = Ui.Combo(L.T("右下", "Bottom right"), L.T("左下", "Bottom left"), L.T("右上", "Top right"),
        L.T("左上", "Top left"), L.T("画面中央", "Center"), L.T("最後の位置", "Last position"));
    private readonly ComboBox _display = Ui.Combo();
    private readonly List<string> _displayValues = new();
    private readonly ComboBox _effect = Ui.Combo(L.T("なし", "None"), L.T("フェイド", "Fade"), L.T("スライド", "Slide"), L.T("ロール", "Roll"));
    private readonly ComboBox _direction = Ui.Combo(L.T("左右", "Horizontal"), L.T("上下", "Vertical"));
    private readonly NumericUpDown _animMs = Ui.Number(50, 3000, 400);
    private readonly CheckBox _gridH = new() { Text = L.T("横線", "Horizontal lines"), AutoSize = true };
    private readonly CheckBox _gridV = new() { Text = L.T("縦線", "Vertical lines"), AutoSize = true };
    private readonly NumericUpDown _previewHeight = Ui.Number(60, 2000, 200);
    private readonly CheckBox _autoClose = new() { Text = L.T("自動で一覧を閉じる (マウスが上にある時・操作中は閉じない)",
        "Close the list automatically (not while the mouse is over it or it is in use)"), AutoSize = true };
    private readonly NumericUpDown _autoSec = Ui.Number(2, 600, 10);
    private readonly CheckBox _header = new() { Text = L.T("一覧の見出しを表示する", "Show column headers"), AutoSize = true };
    private readonly CheckBox _trimFrom = new() { Text = L.T("From からアドレスを除いて表示する", "Show From without the address"), AutoSize = true };
    private readonly CheckBox _preview = new() { Text = L.T("プレビューモード (ダブルクリックでプレビューを広げる。オフならエディタで表示)",
        "Preview mode (double-click opens the preview; when off, opens in the editor)"), AutoSize = true };
    private readonly CheckBox _tooltip = new() { Text = L.T("一覧でツールチップを表示", "Show tooltips in the list"), AutoSize = true };
    private List<(string Name, string[] Colors)> _schemes = new();
    private (string name, float size) _lf, _pf;

    // その他
    private readonly ComboBox _language = Ui.Combo("日本語", "English");
    private readonly TextBox _editor = new(), _mailer = new(), _sound = new();
    private readonly CheckBox _playSound = new() { Text = L.T("新着時にサウンドを鳴らす", "Play a sound on new mail"), AutoSize = true };
    private readonly HotKeyBox _hotkey = new(0, 0);
    // ディスプレイ指定 (修飾キー + 1〜9) の修飾キー
    private readonly CheckBox _dispCtrl = new() { Text = "Ctrl", AutoSize = true };
    private readonly CheckBox _dispShift = new() { Text = "Shift", AutoSize = true };
    private readonly CheckBox _dispAlt = new() { Text = "Alt", AutoSize = true };
    private readonly CheckBox _checkOnStart = new() { Text = L.T("起動時にチェックする", "Check on startup"), AutoSize = true };
    private readonly CheckBox _runAtLogin = new() { Text = L.T("Windows のサインイン時に起動する", "Start when I sign in to Windows"), AutoSize = true };
    private readonly CheckBox _saveState = new() { Text = L.T("メール一覧 (既読・ゴミ箱の状態) をファイルに保存する", "Save the mail list (read / trash state) to a file"), AutoSize = true };
    private readonly CheckBox _sync = new() { Text = L.T("サーバ同期 (サーバで削除されたメールを一覧から消す)",
        "Sync with server (remove mail deleted on the server from the list)"), AutoSize = true };
    private readonly CheckBox _offline = new() { Text = L.T("ネットワーク未接続時はチェックしない", "Do not check when offline"), AutoSize = true };
    private readonly NumericUpDown _timeout = Ui.Number(5, 600, 60);
    private readonly CheckBox _log = new() { Text = L.T("ログを出力する (LookMailAlt.log)", "Write a log (LookMailAlt.log)"), AutoSize = true };

    private TabPage? _displayTab, _listTab;

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public SettingsForm(TrayApp app)
    {
        _app = app;
        _s = app.Settings.Clone();
        SuspendLayout();

        Text = L.T("LookMailAlt の設定", "LookMailAlt Settings");
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = SystemFonts.MessageBoxFont ?? Font;
        Icon = IconFactory.Get(TrayState.Idle, 32);
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(L.English ? 700 : 660, 700);
        MinimumSize = new Size(560, 520);
        MaximizeBox = MinimizeBox = false;

        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 4) };
        tabs.TabPages.Add(AccountsPage());
        tabs.TabPages.Add(_displayTab = DisplayPage());
        tabs.TabPages.Add(_listTab = ListPage());
        tabs.TabPages.Add(FilterPage());
        tabs.TabPages.Add(OtherPage());

        var ok = new Button { Text = "OK", AutoSize = true, MinimumSize = new Size(86, 0) };
        var cancel = new Button { Text = L.T("キャンセル", "Cancel"), AutoSize = true, MinimumSize = new Size(86, 0) };
        var apply = new Button { Text = L.T("適用(&A)", "&Apply"), AutoSize = true, MinimumSize = new Size(86, 0) };
        ok.Click += (_, _) => { if (ApplyNow()) Close(); };
        cancel.Click += (_, _) => Close();
        apply.Click += (_, _) =>
        {
            if (!ApplyNow()) return;
            // 見た目の設定は、確認のため一覧を新着ポップアップと同じ方法 (非アクティブ) で出し直す
            if (tabs.SelectedTab == _displayTab || tabs.SelectedTab == _listTab) _app.ShowListForCheck();
        };
        AcceptButton = ok;
        CancelButton = cancel;
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
        buttons.Controls.AddRange(new Control[] { apply, cancel, ok });

        Controls.Add(tabs);
        Controls.Add(buttons);
        ResumeLayout(false);
        PerformLayout();
        LoadValues();
    }

    private static ListView MakeList(params (string, int)[] cols)
    {
        var l = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, Dock = DockStyle.Fill };
        foreach (var (t, w) in cols) l.Columns.Add(t, w);
        return l;
    }

    private static TabPage Page(string title, Control content)
    {
        var p = new TabPage(title) { Padding = new Padding(6), UseVisualStyleBackColor = true, AutoScroll = true };
        p.Controls.Add(content);
        return p;
    }

    private static Control ListWithButtons(ListView list, params Button[] buttons)
    {
        var side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Right, AutoSize = true, Padding = new Padding(6, 0, 0, 0), WrapContents = false };
        foreach (var b in buttons) { b.Width = 130; b.AutoSize = false; b.Height = 30; side.Controls.Add(b); }
        var host = new Panel { Dock = DockStyle.Fill };
        host.Controls.Add(list);
        host.Controls.Add(side);
        return host;
    }

    // ---------------------------------------------------------------- アカウント

    private TabPage AccountsPage()
    {
        _accList.DoubleClick += (_, _) => EditAccount();
        var content = ListWithButtons(_accList,
            Ui.Button(L.T("追加(&N)...", "&New..."), (_, _) => AddAccount()),
            Ui.Button(L.T("編集(&E)...", "&Edit..."), (_, _) => EditAccount()),
            Ui.Button(L.T("削除(&D)", "&Delete"), (_, _) => DeleteAccount()),
            Ui.Button(L.T("上へ", "Up"), (_, _) => MoveAccount(-1)),
            Ui.Button(L.T("下へ", "Down"), (_, _) => MoveAccount(1)),
            Ui.Button(L.T("LookMail の INI 取り込み(&I)...", "&Import LookMail INI..."), (_, _) => ImportIni()));
        var note = new Label
        {
            Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 6, 0, 0),
            Text = L.T("パスワードは Windows のユーザー単位で暗号化 (DPAPI) して保存します。\nGmail 等は「アプリ パスワード」が必要な場合があります。",
                "Passwords are encrypted per Windows user (DPAPI) before saving.\nGmail and similar services may require an \"app password\"."),
        };
        var host = new Panel { Dock = DockStyle.Fill };
        host.Controls.Add(content);
        host.Controls.Add(note);
        return Page(L.T("アカウント", "Accounts"), host);
    }

    private void RefreshAccounts()
    {
        _accList.BeginUpdate();
        _accList.Items.Clear();
        foreach (var a in _s.Accounts)
        {
            var sec = a.Security switch { SecurityMode.SslOnConnect => "SSL", SecurityMode.StartTls => "STARTTLS", SecurityMode.Auto => L.T("自動", "Auto"), _ => "" };
            var it = new ListViewItem(new[]
            {
                a.DisplayName, a.Protocol.ToString().ToUpperInvariant() + (sec.Length > 0 ? "/" + sec : ""),
                $"{a.Host}:{a.Port}", a.User, L.T(a.IntervalMinutes + "分", a.IntervalMinutes + " min"),
            }) { Tag = a, ForeColor = a.Enabled ? SystemColors.WindowText : SystemColors.GrayText };
            if (a.Auth == AuthMethod.Password && string.IsNullOrEmpty(a.ProtectedPassword)) it.SubItems[3].Text += L.T(" (パスワード未設定)", " (no password)");
            if (a.Auth == AuthMethod.Google && string.IsNullOrEmpty(a.ProtectedOAuthRefreshToken)) it.SubItems[3].Text += L.T(" (未サインイン)", " (not signed in)");
            _accList.Items.Add(it);
        }
        _accList.EndUpdate();
    }

    private void AddAccount()
    {
        if (_s.Accounts.Count >= 20) { MessageBox.Show(this, L.T("アカウントは 20 個までです。", "You can add up to 20 accounts."), "LookMailAlt"); return; }
        var a = new Account();
        using var d = new AccountDialog(a, _s.TimeoutSeconds, _s.Accounts);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        _s.Accounts.Add(a);
        RefreshAccounts();
    }

    private void EditAccount()
    {
        if (_accList.SelectedItems.Count == 0 || _accList.SelectedItems[0].Tag is not Account a) return;
        var copy = System.Text.Json.JsonSerializer.Deserialize<Account>(System.Text.Json.JsonSerializer.Serialize(a, Store.JsonOptions), Store.JsonOptions)!;
        using var d = new AccountDialog(copy, _s.TimeoutSeconds, _s.Accounts);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        _s.Accounts[_s.Accounts.IndexOf(a)] = copy;
        RefreshAccounts();
    }

    private void DeleteAccount()
    {
        if (_accList.SelectedItems.Count == 0 || _accList.SelectedItems[0].Tag is not Account a) return;
        if (MessageBox.Show(this, L.T($"アカウント「{a.DisplayName}」を削除しますか？\n(サーバ上のメールには影響しません)",
                    $"Delete the account \"{a.DisplayName}\"?\n(Mail on the server is not affected.)"), "LookMailAlt",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        _s.Accounts.Remove(a);
        RefreshAccounts();
    }

    private void MoveAccount(int delta)
    {
        if (_accList.SelectedItems.Count == 0 || _accList.SelectedItems[0].Tag is not Account a) return;
        var i = _s.Accounts.IndexOf(a);
        var j = i + delta;
        if (j < 0 || j >= _s.Accounts.Count) return;
        (_s.Accounts[i], _s.Accounts[j]) = (_s.Accounts[j], _s.Accounts[i]);
        RefreshAccounts();
        _accList.Items[j].Selected = true;
    }

    private void ImportIni()
    {
        using var d = new OpenFileDialog
        {
            Filter = L.T("LookMail.ini|LookMail.ini|INI ファイル (*.ini)|*.ini", "LookMail.ini|LookMail.ini|INI files (*.ini)|*.ini"),
            Title = L.T("LookMail の設定ファイルを選択", "Select the LookMail settings file"),
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            CollectValues();
            var summary = IniImporter.Import(d.FileName, _s);
            LoadValues();
            MessageBox.Show(this, summary.Length > 0 ? summary : L.T("取り込める設定がありませんでした。", "There were no settings to import."),
                L.T("LookMail の INI 取り込み結果", "LookMail INI import result"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L.T("取り込みに失敗しました。\n", "Import failed.\n") + ex.Message, "LookMailAlt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ---------------------------------------------------------------- 表示

    private TabPage DisplayPage()
    {
        var g = Ui.Grid(4);
        g.ColumnStyles.Clear();
        for (int i = 0; i < 4; i++) g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _scheme.SelectedIndexChanged += (_, _) =>
        {
            if (_scheme.SelectedIndex <= 0) return;
            var c = _schemes[_scheme.SelectedIndex - 1].Colors;
            _cBg.Value = ColorUtil.Parse(c[0], _cBg.Value);
            _cFrom.Value = ColorUtil.Parse(c[1], _cFrom.Value);
            _cSubject.Value = ColorUtil.Parse(c[2], _cSubject.Value);
            _cDate.Value = ColorUtil.Parse(c[3], _cDate.Value);
            _cSel.Value = ColorUtil.Parse(c[4], _cSel.Value);
            _cPreBg.Value = _cBg.Value;
            _cPre.Value = _cSubject.Value;
        };
        AddPair(g, L.T("配色パターン:", "Color scheme:"), _scheme, 3);
        AddPair(g, L.T("From 文字色:", "From text:"), _cFrom); AddPair(g, L.T("背景:", "Background:"), _cBg);
        AddPair(g, L.T("Subject 文字色:", "Subject text:"), _cSubject); AddPair(g, L.T("選択:", "Selection:"), _cSel);
        AddPair(g, L.T("Date 文字色:", "Date text:"), _cDate); AddPair(g, "", new Label());
        AddPair(g, L.T("プレビュー文字色:", "Preview text:"), _cPre); AddPair(g, L.T("プレビュー背景:", "Preview background:"), _cPreBg);

        _listFont.Click += (_, _) => PickFont(ref _lf, _listFont);
        _previewFont.Click += (_, _) => PickFont(ref _pf, _previewFont);
        AddPair(g, L.T("一覧フォント:", "List font:"), _listFont, 3);
        AddPair(g, "", _trimFrom, 3);
        AddPair(g, L.T("プレビューフォント:", "Preview font:"), _previewFont, 3);
        AddPair(g, "", new Label { Text = L.T("未読は太字、★ = 新着、! = 重要", "Unread is bold, ★ = new, ! = important"), AutoSize = true, ForeColor = SystemColors.GrayText }, 3);
        return Page(L.T("表示属性", "Appearance"), g);
    }

    private TabPage ListPage()
    {
        var g = Ui.Grid(4);
        g.ColumnStyles.Clear();
        for (int i = 0; i < 4; i++) g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        AddPair(g, L.T("表示ディスプレイ:", "Display:"), _display, 3);
        AddPair(g, L.T("表示位置:", "Position:"), _position, 3);
        AddPair(g, L.T("表示方法:", "Animation:"), _effect, 3);
        AddPair(g, L.T("表示方向:", "Direction:"), _direction, 3);
        AddPair(g, L.T("描画時(msec):", "Duration (ms):"), _animMs, 3);
        AddPair(g, L.T("グリッド表示:", "Grid lines:"), Ui.Flow(_gridH, _gridV), 3);
        AddPair(g, "", _header, 3);
        AddPair(g, "", Ui.Flow(_autoClose), 3);
        AddPair(g, L.T("表示時間(秒):", "Show for (sec):"), _autoSec, 3);
        AddPair(g, "", _preview, 3);
        AddPair(g, L.T("プレビューの高さ:", "Preview height:"), _previewHeight, 3);
        AddPair(g, "", _tooltip, 3);
        return Page(L.T("メッセージ一覧", "Message list"), g);
    }

    /// <summary>表示ディスプレイの選択肢: 自動 / メイン / 接続中の各ディスプレイ (+ 未接続の保存値)</summary>
    private void LoadDisplays()
    {
        _display.Items.Clear();
        _displayValues.Clear();
        void Add(string value, string text) { _displayValues.Add(value); _display.Items.Add(text); }
        Add("", L.T("自動 (新着=メイン、操作時=マウス位置)", "Auto (new mail = main, otherwise = mouse position)"));
        Add("primary", L.T("メインディスプレイ", "Main display"));
        // 番号は左から順 (Windows の番号は入力切替などで振り直されるので使わない)。値はモニタのデバイスパス + メインから見た方向
        var monitors = Displays.Current();
        for (int i = 0; i < monitors.Count; i++)
        {
            var m = monitors[i];
            var label = Displays.Label(m);
            Add(DisplayRule.ToSetting(m, monitors), L.T($"ディスプレイ {i + 1}: {label}{(m.Primary ? " (メイン)" : "")}",
                $"Display {i + 1}: {label}{(m.Primary ? " (main)" : "")}"));
        }
        var saved = _s.Display ?? "";
        int idx;
        if (saved == DisplayRule.Auto || saved == DisplayRule.Primary) idx = _displayValues.IndexOf(saved);
        else
        {
            // 保存値に当たるモニタを選ぶ (以前の形式 \\.\DISPLAYn の値も、保存し直すと新しい形式になる)
            var hit = DisplayRule.Resolve(saved, monitors);
            idx = hit == null ? -1 : 2 + monitors.IndexOf(hit);
        }
        if (idx < 0)
        {
            // 今は接続されていないディスプレイ: 選択を保持する (表示時は自動扱い)
            var name = DisplayRule.SavedName(saved);
            if (name.Length == 0) name = L.T("ディスプレイ", "Display");
            Add(saved, L.T($"{name} (未接続 → 自動)", $"{name} (not connected → auto)"));
            idx = _displayValues.Count - 1;
        }
        _display.SelectedIndex = idx;
        using var g = _display.CreateGraphics();
        _display.DropDownWidth = Math.Max(_display.Width,
            _display.Items.Cast<string>().Max(t => TextRenderer.MeasureText(g, t, _display.Font).Width) + SystemInformation.VerticalScrollBarWidth + 8);
    }

    private static void AddPair(TableLayoutPanel g, string label, Control c, int span = 1)
    {
        // 2 ペア/行 のレイアウト: 現在の行の空き列を探す
        var row = Math.Max(0, g.RowCount - 1);
        var used = g.Controls.Cast<Control>().Where(x => g.GetRow(x) == row).Sum(x => g.GetColumnSpan(x));
        if (g.RowCount == 0 || used + 1 + span > g.ColumnCount)
        {
            row = g.RowCount++;
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            used = 0;
        }
        var col = used;
        g.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 6, 3) }, col, row);
        c.Margin = new Padding(3);
        if (c is ComboBox) c.Width = 260;
        g.Controls.Add(c, col + 1, row);
        g.SetColumnSpan(c, span);
    }

    private void PickFont(ref (string name, float size) f, Button b)
    {
        using var d = new FontDialog { ShowEffects = false, FontMustExist = true };
        try { d.Font = new Font(f.name, f.size); } catch { }
        if (d.ShowDialog(this) != DialogResult.OK) return;
        f = (d.Font.Name, d.Font.SizeInPoints);
        b.Text = $"{f.name}, {f.size:0.#}pt";
    }

    // ---------------------------------------------------------------- フィルタ

    private TabPage FilterPage()
    {
        _filterList.CheckBoxes = true;
        _filterList.ItemChecked += (_, e) => { if (e.Item.Tag is MailFilter f) f.Enabled = e.Item.Checked; };
        _filterList.DoubleClick += (_, _) => EditFilter();
        var content = ListWithButtons(_filterList,
            Ui.Button(L.T("追加(&N)...", "&New..."), (_, _) =>
            {
                var f = new MailFilter();
                using var d = new FilterDialog(f);
                if (d.ShowDialog(this) == DialogResult.OK) { _s.Filters.Add(f); RefreshFilters(); }
            }),
            Ui.Button(L.T("編集(&E)...", "&Edit..."), (_, _) => EditFilter()),
            Ui.Button(L.T("削除(&D)", "&Delete"), (_, _) =>
            {
                if (_filterList.SelectedItems.Count > 0 && _filterList.SelectedItems[0].Tag is MailFilter f) { _s.Filters.Remove(f); RefreshFilters(); }
            }),
            Ui.Button(L.T("上へ", "Up"), (_, _) => MoveFilter(-1)),
            Ui.Button(L.T("下へ", "Down"), (_, _) => MoveFilter(1)));
        var note = new Label
        {
            Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 6, 0, 0),
            Text = L.T("色付けは上にあるフィルタが優先されます。正規表現は .NET 形式 (LookMail で使っていた BREGEXP.DLL は不要)。",
                "For highlighting, filters higher in the list take priority. Regular expressions use .NET syntax (BREGEXP.DLL used by LookMail is not needed)."),
        };
        var host = new Panel { Dock = DockStyle.Fill };
        host.Controls.Add(content);
        host.Controls.Add(note);
        return Page(L.T("フィルタ", "Filters"), host);
    }

    private void RefreshFilters()
    {
        _filterList.BeginUpdate();
        _filterList.Items.Clear();
        foreach (var f in _s.Filters)
            _filterList.Items.Add(new ListViewItem(new[] { "", f.Describe() }) { Tag = f, Checked = f.Enabled });
        _filterList.EndUpdate();
    }

    private void EditFilter()
    {
        if (_filterList.SelectedItems.Count == 0 || _filterList.SelectedItems[0].Tag is not MailFilter f) return;
        using var d = new FilterDialog(f);
        if (d.ShowDialog(this) == DialogResult.OK) RefreshFilters();
    }

    private void MoveFilter(int delta)
    {
        if (_filterList.SelectedItems.Count == 0 || _filterList.SelectedItems[0].Tag is not MailFilter f) return;
        var i = _s.Filters.IndexOf(f);
        var j = i + delta;
        if (j < 0 || j >= _s.Filters.Count) return;
        (_s.Filters[i], _s.Filters[j]) = (_s.Filters[j], _s.Filters[i]);
        RefreshFilters();
        _filterList.Items[j].Selected = true;
    }

    // ---------------------------------------------------------------- その他

    private TabPage OtherPage()
    {
        var g = Ui.Grid();
        var exeFilter = L.T("実行ファイル (*.exe)|*.exe|すべて (*.*)|*.*", "Programs (*.exe)|*.exe|All files (*.*)|*.*");
        // 言語の見出しは両方の言語で書く (読めない言語になっていても戻せるように)
        Ui.Row(g, "言語 / Language:", _language);
        Ui.Row(g, "", new Label { Text = L.T("言語の変更は再起動で反映されます (OK / 適用の後に再起動するか確認します)。",
            "A language change takes effect after a restart (you will be asked after OK / Apply)."),
            AutoSize = true, ForeColor = SystemColors.GrayText });
        Ui.Row(g, L.T("エディタ:", "Editor:"), Ui.PathPicker(_editor, exeFilter));
        Ui.Row(g, L.T("メーラー:", "Mail client:"), Ui.PathPicker(_mailer, exeFilter));
        Ui.Row(g, "", _playSound);
        Ui.Row(g, L.T("サウンド:", "Sound:"), Ui.PathPicker(_sound, L.T("WAV ファイル (*.wav)|*.wav", "WAV files (*.wav)|*.wav")));
        Ui.Row(g, "", Ui.Button(L.T("サウンドを試す", "Test sound"), (_, _) =>
        {
            try { using var p = new System.Media.SoundPlayer(_sound.Text); p.Play(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "LookMailAlt"); }
        }));
        _hotkey.Width = 220;
        Ui.Row(g, L.T("ホットキー (一覧表示):", "Hotkey (show list):"), _hotkey);
        Ui.Row(g, "", new Label { Text = L.T("欄をクリックしてキーを押す。Backspace で解除。", "Click the box and press the keys. Backspace clears it."),
            AutoSize = true, ForeColor = SystemColors.GrayText });
        var dispMods = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        dispMods.Controls.AddRange([_dispCtrl, _dispShift, _dispAlt, new Label { Text = "+ 1 ~ 9", AutoSize = true, Padding = new Padding(0, 4, 0, 0) }]);
        Ui.Row(g, L.T("ホットキー (表示ディスプレイ):", "Hotkey (choose display):"), dispMods);
        Ui.Row(g, "", new Label { Text = L.T("数字 = 「表示ディスプレイ」の番号 (左から順)。設定の変更か再起動まで、一覧をそのディスプレイに出す。\nCtrl か Alt を含める (含まない時は無効)。",
            "Digit = number in \"Display\". Shows the list on that display until settings change or restart.\nMust include Ctrl or Alt (otherwise disabled)."),
            AutoSize = true, ForeColor = SystemColors.GrayText });
        Ui.Row(g, "", _checkOnStart);
        Ui.Row(g, "", _runAtLogin);
        Ui.Row(g, "", _saveState);
        Ui.Row(g, "", new Label { Text = L.T("オフ (既定): メモリだけに持つ。再起動すると既読・ゴミ箱は元に戻り、一覧はサーバから取り直す。\nオンからオフにすると、保存済みの一覧ファイル (LookMailAlt.state.json) を削除する。",
            "Off (default): kept in memory only. After a restart, read / trash state is reset and the list is fetched again.\nTurning it off deletes the saved list file (LookMailAlt.state.json)."),
            AutoSize = true, ForeColor = SystemColors.GrayText });
        Ui.Row(g, "", _sync);
        Ui.Row(g, "", _offline);
        Ui.Row(g, L.T("通信タイムアウト(秒):", "Timeout (sec):"), _timeout);
        Ui.Row(g, "", _log);
        var link = new LinkLabel { Text = L.T("設定フォルダを開く: ", "Open settings folder: ") + Store.DataDir, AutoSize = true };
        link.LinkClicked += (_, _) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Store.DataDir) { UseShellExecute = true });
        Ui.Row(g, "", link);
        var iconNote = new Label
        {
            Text = L.T("idle.ico (通常) / new.ico (新着) / error.ico (受信エラー) / check1.ico・check2.ico (チェック中)\nを置くと差し替え。無いものは標準のまま。LookMailAlt の再起動で反映。",
                "Put idle.ico (normal) / new.ico (new mail) / error.ico (error) / check1.ico, check2.ico (checking)\nthere to replace the icons. Missing ones stay default. Takes effect after restarting LookMailAlt."),
            AutoSize = true, ForeColor = SystemColors.GrayText,
        };
        Ui.Row(g, L.T("トレイアイコン:", "Tray icons:"), Ui.Button(L.T("アイコンフォルダを開く", "Open icon folder"), (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(IconFactory.PrimaryIconDir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(IconFactory.PrimaryIconDir) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "LookMailAlt"); }
        }));
        Ui.Row(g, "", iconNote);
        return Page(L.T("その他", "Other"), g);
    }

    // ---------------------------------------------------------------- 値の入出力

    private void LoadValues()
    {
        RefreshAccounts();
        RefreshFilters();

        _schemes = IniImporter.LoadColorList();
        _scheme.Items.Clear();
        _scheme.Items.Add(L.T("(選択すると下の色に反映)", "(select to apply to the colors below)"));
        foreach (var sc in _schemes) _scheme.Items.Add(sc.Name);
        _scheme.SelectedIndex = 0;

        var c = _s.Colors;
        _cBg.Value = ColorUtil.Parse(c.Background, Color.Black);
        _cFrom.Value = ColorUtil.Parse(c.From, Color.Yellow);
        _cSubject.Value = ColorUtil.Parse(c.Subject, Color.White);
        _cDate.Value = ColorUtil.Parse(c.Date, Color.LightGreen);
        _cSel.Value = ColorUtil.Parse(c.Selection, Color.Gray);
        _cPre.Value = ColorUtil.Parse(c.PreviewText, Color.White);
        _cPreBg.Value = ColorUtil.Parse(c.PreviewBackground, Color.Black);
        _lf = (_s.FontName, _s.FontSize);
        _pf = (_s.PreviewFontName, _s.PreviewFontSize);
        _listFont.Text = $"{_lf.name}, {_lf.size:0.#}pt";
        _previewFont.Text = $"{_pf.name}, {_pf.size:0.#}pt";
        LoadDisplays();
        _position.SelectedIndex = (int)_s.Position;
        _effect.SelectedIndex = (int)_s.Effect;
        _direction.SelectedIndex = (int)_s.Direction;
        _animMs.Value = Math.Clamp(_s.AnimationMs, 50, 3000);
        _gridH.Checked = _s.GridHorizontal;
        _gridV.Checked = _s.GridVertical;
        _previewHeight.Value = Math.Clamp(_s.PreviewHeight, 60, 2000);
        _autoClose.Checked = _s.AutoClose;
        _autoSec.Value = Math.Clamp(_s.AutoCloseSeconds, 2, 600);
        _header.Checked = _s.ShowColumnHeader;
        _trimFrom.Checked = _s.TrimFrom;
        _preview.Checked = _s.ShowPreview;
        _tooltip.Checked = _s.ShowTooltips;

        _language.SelectedIndex = string.Equals(_s.Language, L.EnglishCode, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        _editor.Text = _s.EditorPath;
        _mailer.Text = _s.MailerPath;
        _playSound.Checked = _s.PlaySound;
        _sound.Text = _s.SoundFile;
        _hotkey.Set(_s.HotKeyModifiers, _s.HotKeyKey);
        _dispCtrl.Checked = (_s.DisplayHotKeyModifiers & 0x0002) != 0;
        _dispShift.Checked = (_s.DisplayHotKeyModifiers & 0x0004) != 0;
        _dispAlt.Checked = (_s.DisplayHotKeyModifiers & 0x0001) != 0;
        _checkOnStart.Checked = _s.CheckOnStartup;
        _saveState.Checked = _s.SaveMailState;
        _sync.Checked = _s.ServerSync;
        _offline.Checked = _s.SkipWhenOffline;
        _timeout.Value = Math.Clamp(_s.TimeoutSeconds, 5, 600);
        _log.Checked = _s.EnableLog;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        _runAtLogin.Checked = key?.GetValue("LookMailAlt") is string;
    }

    private void CollectValues()
    {
        var c = _s.Colors;
        c.Background = _cBg.Hex; c.From = _cFrom.Hex; c.Subject = _cSubject.Hex; c.Date = _cDate.Hex;
        c.Selection = _cSel.Hex; c.PreviewText = _cPre.Hex; c.PreviewBackground = _cPreBg.Hex;
        (_s.FontName, _s.FontSize) = _lf;
        (_s.PreviewFontName, _s.PreviewFontSize) = _pf;
        _s.Display = _display.SelectedIndex >= 0 ? _displayValues[_display.SelectedIndex] : "";
        _s.Position = (PopupPosition)_position.SelectedIndex;
        _s.Effect = (ShowEffect)_effect.SelectedIndex;
        _s.Direction = (ShowDirection)_direction.SelectedIndex;
        _s.AnimationMs = (int)_animMs.Value;
        _s.GridHorizontal = _gridH.Checked;
        _s.GridVertical = _gridV.Checked;
        _s.PreviewHeight = (int)_previewHeight.Value;
        _s.AutoClose = _autoClose.Checked;
        _s.AutoCloseSeconds = (int)_autoSec.Value;
        _s.ShowColumnHeader = _header.Checked;
        _s.TrimFrom = _trimFrom.Checked;
        _s.ShowPreview = _preview.Checked;
        _s.ShowTooltips = _tooltip.Checked;

        _s.Language = _language.SelectedIndex == 1 ? L.EnglishCode : L.Japanese;
        _s.EditorPath = _editor.Text.Trim();
        _s.MailerPath = _mailer.Text.Trim();
        _s.PlaySound = _playSound.Checked;
        _s.SoundFile = _sound.Text.Trim();
        _s.HotKeyModifiers = _hotkey.Modifiers2;
        _s.HotKeyKey = _hotkey.Key;
        _s.DisplayHotKeyModifiers = (_dispCtrl.Checked ? 0x0002 : 0) | (_dispShift.Checked ? 0x0004 : 0) | (_dispAlt.Checked ? 0x0001 : 0);
        _s.CheckOnStartup = _checkOnStart.Checked;
        _s.SaveMailState = _saveState.Checked;
        _s.ServerSync = _sync.Checked;
        _s.SkipWhenOffline = _offline.Checked;
        _s.TimeoutSeconds = (int)_timeout.Value;
        _s.EnableLog = _log.Checked;
    }

    private bool ApplyNow()
    {
        CollectValues();
        // ウィンドウ位置などは一覧側で更新されている最新値を引き継ぐ
        var cur = _app.Settings;
        _s.WindowWidth = cur.WindowWidth; _s.WindowHeight = cur.WindowHeight;
        _s.WindowX = cur.WindowX; _s.WindowY = cur.WindowY;
        _s.ColumnWidths = cur.ColumnWidths;
        _s.SortColumn = cur.SortColumn; _s.SortAscending = cur.SortAscending;

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (_runAtLogin.Checked) key.SetValue("LookMailAlt", $"\"{Environment.ProcessPath}\"");
            else if (key.GetValue("LookMailAlt") != null) key.DeleteValue("LookMailAlt");
        }
        catch (Exception ex) { Log.Write("run key: " + ex.Message); }

        _app.ApplySettings(_s.Clone());

        // 判定は「いま表示中の言語」と「設定の言語」の比較 (保存済みの設定との比較ではない)。
        // 前回「いいえ」で再起動しなかった場合も再度確認し、元の言語に戻した場合は確認しない
        var en = _s.Language == L.EnglishCode;
        if (en != L.English)
        {
            // 新しい言語で表示する (この時点の画面はまだ前の言語)
            if (MessageBox.Show(this,
                    en ? "The language will change after LookMailAlt restarts.\nRestart now?"
                       : "言語は LookMailAlt を再起動すると切り替わります。\n今すぐ再起動しますか？",
                    "LookMailAlt", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                // 設定は保存済み (ApplySettings)。画面を閉じてから再起動する
                Close();
                _app.Restart();
                return false; // 呼び出し側で Close / 一覧の出し直しをさせない
            }
        }
        return true;
    }
}

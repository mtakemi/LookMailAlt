namespace LookMailAlt;

/// <summary>コードでフォームを組むための小物。</summary>
internal static class Ui
{
    public static TableLayoutPanel Grid(int columns = 2)
    {
        var g = new TableLayoutPanel
        {
            ColumnCount = columns,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            Padding = new Padding(8),
        };
        g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 1; i < columns; i++) g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / (columns - 1)));
        return g;
    }

    public static T Row<T>(TableLayoutPanel g, string label, T control) where T : Control
    {
        var r = g.RowCount++;
        g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        if (label.Length > 0)
            g.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 8, 3) }, 0, r);
        control.Margin = new Padding(3);
        if (control is TextBox or ComboBox)
        {
            control.Dock = DockStyle.Fill;
            control.MinimumSize = new Size(260, 0);
        }
        g.Controls.Add(control, label.Length > 0 ? 1 : 0, r);
        if (label.Length == 0) g.SetColumnSpan(control, g.ColumnCount);
        return control;
    }

    public static FlowLayoutPanel Flow(params Control[] controls)
    {
        var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0) };
        foreach (var c in controls) { c.Margin = new Padding(0, 0, 6, 0); f.Controls.Add(c); }
        return f;
    }

    public static Button Button(string text, EventHandler onClick)
    {
        var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(80, 0) };
        b.Click += onClick;
        return b;
    }

    public static NumericUpDown Number(int min, int max, int value) =>
        new() { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), Width = 80, MinimumSize = new Size(80, 0) };

    public static ComboBox Combo(params string[] items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        c.Items.AddRange(items);
        return c;
    }

    public static Control PathPicker(TextBox box, string filter)
    {
        box.Width = 320;
        var b = new Button { Text = L.T("参照...", "Browse..."), AutoSize = true };
        b.Click += (_, _) =>
        {
            using var d = new OpenFileDialog { Filter = filter, FileName = box.Text };
            try { if (File.Exists(box.Text)) d.InitialDirectory = Path.GetDirectoryName(box.Text); } catch { }
            if (d.ShowDialog() == DialogResult.OK) box.Text = d.FileName;
        };
        var p = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
        p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        p.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        box.Dock = DockStyle.Fill;
        p.Controls.Add(box, 0, 0);
        p.Controls.Add(b, 1, 0);
        return p;
    }

    /// <summary>
    /// SuspendLayout 中に AutoScaleDimensions を設定し、呼び出し側の最後の ResumeLayout で
    /// 96dpi 基準のサイズを現在の DPI に自動スケールさせる (デザイナ生成コードと同じ流れ)。
    /// </summary>
    public static void SetupDialog(Form f, string title)
    {
        f.SuspendLayout();
        f.Text = title;
        f.AutoScaleMode = AutoScaleMode.Dpi;
        f.AutoScaleDimensions = new SizeF(96f, 96f);
        f.Font = SystemFonts.MessageBoxFont ?? f.Font;
        f.FormBorderStyle = FormBorderStyle.FixedDialog;
        f.MaximizeBox = f.MinimizeBox = false;
        f.ShowInTaskbar = false;
        f.StartPosition = FormStartPosition.CenterParent;
        f.Icon = IconFactory.Get(TrayState.Idle, 32);
    }

    /// <summary>
    /// 中身を配置して DPI スケール後の推奨サイズからクライアントサイズを決める。
    /// (Form.AutoSize + Dock + Percent 列 だと幅の計算が循環して潰れるため使わない)
    /// </summary>
    public static void FinishDialog(Form f, TableLayoutPanel grid, Control buttons)
    {
        grid.Dock = DockStyle.Fill;
        buttons.Dock = DockStyle.Bottom;
        f.Controls.Add(grid);
        f.Controls.Add(buttons);
        f.ResumeLayout(false);
        var gp = grid.GetPreferredSize(Size.Empty);
        var bp = buttons.GetPreferredSize(Size.Empty);
        f.ClientSize = new Size(Math.Max(gp.Width, bp.Width), gp.Height + bp.Height);
        f.PerformLayout();
    }

    public static FlowLayoutPanel OkCancel(Form f, Func<bool>? validate = null)
    {
        var ok = new Button { Text = "OK", AutoSize = true, MinimumSize = new Size(80, 0) };
        var cancel = new Button { Text = L.T("キャンセル", "Cancel"), AutoSize = true, MinimumSize = new Size(80, 0), DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => { if (validate == null || validate()) { f.DialogResult = DialogResult.OK; f.Close(); } };
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
        p.Controls.Add(cancel);
        p.Controls.Add(ok);
        return p;
    }
}

/// <summary>
/// プレビューの URL をクリックした時の確認ダイアログ: 開く / URL をコピー (既定) / キャンセル。
/// URL と接続先は大きめの文字で表示する (TaskDialog は文字の大きさを変えられないので自前のフォーム)。
/// </summary>
internal sealed class UrlDialog : Form
{
    public enum Choice { Cancel, Open, Copy }
    public Choice Result { get; private set; } = Choice.Cancel;

    private const int ContentWidth = 540; // 96dpi 換算
    private readonly TextBox _host;
    private readonly Label _destLabel;

    public UrlDialog(SafeUrl u)
    {
        Ui.SetupDialog(this, "LookMailAlt");
        var big = new Font(Font.FontFamily, Font.SizeInPoints * 1.3f);
        var bigBold = new Font(big, FontStyle.Bold);
        var hostFont = new Font(Font.FontFamily, Font.SizeInPoints * 1.7f, FontStyle.Bold); // 接続先のホスト名は一番目立たせる
        Disposed += (_, _) => { big.Dispose(); bigBold.Dispose(); hostFont.Dispose(); };

        var g = Ui.Grid(1);
        g.Padding = new Padding(12, 10, 12, 4);
        Label Text(string s, Font? font = null, Color? color = null, int top = 3) => new()
        {
            Text = s, AutoSize = true, MaximumSize = new Size(ContentWidth, 0),
            Font = font ?? Font, ForeColor = color ?? SystemColors.ControlText, Margin = new Padding(3, top, 3, 3),
        };

        g.Controls.Add(Text(u.IsMailto ? L.T("メーラーでこのアドレスを開きますか？", "Open this address in the mail client?")
                                       : L.T("このリンクを開きますか？", "Open this link?"), bigBold));
        g.Controls.Add(Text(L.T("心当たりのある送信者からのメールか、接続先が正しいかを確かめてから開いてください。",
            "Make sure you know the sender and the destination is correct before opening it.")));

        // URL: 長い URL も折り返して全体を見られるよう、読み取り専用の TextBox (選択してコピーもできる)
        var url = new TextBox
        {
            Text = u.ShownUrl, ReadOnly = true, Multiline = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle, BackColor = SystemColors.Window, Font = big,
            Width = ContentWidth, Height = 92, Margin = new Padding(3, 10, 3, 3), TabStop = false,
        };
        g.Controls.Add(url);

        var dest = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 8, 0, 0) };
        var destLabel = Text(u.IsMailto ? L.T("宛先:", "To:") : L.T("接続先:", "Destination:"), big);
        destLabel.Anchor = AnchorStyles.Left | AnchorStyles.Bottom; // 大きいホスト名と下端をそろえる
        destLabel.Margin = new Padding(3, 3, 3, 6);
        dest.Controls.Add(destLabel);
        // ホスト名: Label はスペースでしか改行せず、長いホスト名 (末尾に本当のドメインがあるフィッシング等) が切れるので、
        // 単語の途中でも折り返す読み取り専用の TextBox にする。高さは表示前 (OnLoad) に行数から決める
        _host = new TextBox
        {
            Text = u.Target, ReadOnly = true, Multiline = true, WordWrap = true, BorderStyle = BorderStyle.None,
            BackColor = SystemColors.Control, Font = hostFont, TabStop = false,
            Width = ContentWidth - 110, Height = 30, Margin = new Padding(3, 3, 3, 3),
        };
        _destLabel = destLabel;
        dest.Controls.Add(_host);
        g.Controls.Add(dest);

        foreach (var w in u.Warnings) g.Controls.Add(Text("⚠ " + w, null, Color.FromArgb(0xB0, 0x40, 0x00), 6));

        var open = Ui.Button(u.IsMailto ? L.T("メーラーで開く(&O)", "&Open in mail client") : L.T("開く(&O)", "&Open"), (_, _) => Finish(Choice.Open));
        var copy = Ui.Button(u.IsMailto ? L.T("アドレスをコピー(&C)", "&Copy address") : L.T("URL をコピー(&C)", "&Copy URL"), (_, _) => Finish(Choice.Copy));
        var cancel = Ui.Button(L.T("キャンセル", "Cancel"), (_, _) => Finish(Choice.Cancel));
        AcceptButton = copy; // Enter では開かない
        CancelButton = cancel;
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8) };
        buttons.Controls.AddRange([cancel, copy, open]);
        // 最初のフォーカスもコピーに (フォーカスのあるボタンが Enter で押されるため)。
        // 表示前に ActiveControl を設定すると「非表示のコントロールをアクティブにできません」になるので Shown で行う
        Shown += (_, _) => { Activate(); copy.Focus(); };

        Ui.FinishDialog(this, g, buttons);
    }

    /// <summary>
    /// 表示前 (ハンドル作成済み・DPI スケール済み): ホスト名の折り返し行数に合わせて欄とダイアログの高さを決める。
    /// </summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        int lineHeight;
        using (var gr = _host.CreateGraphics())
            lineHeight = TextRenderer.MeasureText(gr, "Ag", _host.Font, Size.Empty, TextFormatFlags.NoPadding).Height;
        var lines = _host.TextLength == 0 ? 1 : _host.GetLineFromCharIndex(_host.TextLength - 1) + 1;
        var newHeight = lines * lineHeight + 4;
        var delta = newHeight - _host.Height;
        _host.Height = newHeight;
        if (lines > 1)
        {
            // 複数行の時は「接続先:」を 1 行目にそろえる
            _destLabel.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            _destLabel.Margin = new Padding(_destLabel.Margin.Left, Math.Max(0, (lineHeight - _destLabel.Height) / 2) + 3, _destLabel.Margin.Right, 3);
        }
        if (delta != 0) ClientSize = new Size(ClientSize.Width, ClientSize.Height + delta);
    }

    /// <summary>一覧は最前面 (WS_EX_TOPMOST) なので、ダイアログも最前面にしないと一覧の後ろに隠れることがある</summary>
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOPMOST;
            return cp;
        }
    }

    private void Finish(Choice c)
    {
        Result = c;
        DialogResult = c == Choice.Cancel ? DialogResult.Cancel : DialogResult.OK;
        Close();
    }
}

/// <summary>色を表示・選択するボタン。</summary>
internal sealed class ColorButton : Button
{
    private Color _color;
    public event EventHandler? ColorChanged;

    public ColorButton(Color c)
    {
        Width = 78; // "#FFD0DC" のように幅の広い文字でも切れないように
        Height = 24;
        FlatStyle = FlatStyle.Flat;
        Value = c;
        Click += (_, _) =>
        {
            using var d = new ColorDialog { Color = _color, FullOpen = true, AnyColor = true };
            if (d.ShowDialog(FindForm()) == DialogResult.OK) { Value = d.Color; ColorChanged?.Invoke(this, EventArgs.Empty); }
        };
    }

    public Color Value
    {
        get => _color;
        set { _color = value; BackColor = value; Text = ColorUtil.ToHex(value); ForeColor = value.R * 0.299 + value.G * 0.587 + value.B * 0.114 > 140 ? Color.Black : Color.White; }
    }

    public string Hex => ColorUtil.ToHex(_color);
}

/// <summary>キー入力でホットキーを指定する TextBox。</summary>
internal sealed class HotKeyBox : TextBox
{
    public int Modifiers2 { get; private set; }
    public int Key { get; private set; }

    public HotKeyBox(int modifiers, int key)
    {
        ReadOnly = true;
        BackColor = SystemColors.Window;
        ShortcutsEnabled = false;
        Set(modifiers, key);
    }

    public void Set(int modifiers, int key)
    {
        Modifiers2 = modifiers;
        Key = key;
        Text = HotKeyWindow.Format(modifiers, key);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var k = keyData & Keys.KeyCode;
        if (k is Keys.Back or Keys.Delete && (keyData & Keys.Modifiers) == 0) { Set(0, 0); return true; }
        if (k is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin or Keys.Tab) return base.ProcessCmdKey(ref msg, keyData);
        int mods = 0;
        if (keyData.HasFlag(Keys.Control)) mods |= 0x0002;
        if (keyData.HasFlag(Keys.Shift)) mods |= 0x0004;
        if (keyData.HasFlag(Keys.Alt)) mods |= 0x0001;
        if (mods == 0 && k is not (>= Keys.F1 and <= Keys.F24)) return true; // 修飾キーなしは F キーのみ許可
        Set(mods, (int)k);
        return true;
    }
}

// ============================================================ アカウント

internal sealed class AccountDialog : Form
{
    public Account Result { get; }

    private readonly TextBox _name = new(), _host = new(), _user = new(), _pass = new() { UseSystemPasswordChar = true }, _folder = new();
    private readonly CheckBox _enabled = new() { Text = L.T("このアカウントをチェックする", "Check this account"), AutoSize = true };
    private readonly CheckBox _apop = new() { Text = L.T("APOP を使う", "Use APOP"), AutoSize = true };
    private readonly CheckBox _insecure = new() { Text = L.T("証明書エラーを無視する (自宅サーバ等)", "Ignore certificate errors (e.g. home server)"), AutoSize = true };
    private readonly ComboBox _proto = Ui.Combo("POP3", "IMAP");
    // 0 = 手動設定、1 以降 = MailServices.All の順
    private readonly ComboBox _service = Ui.Combo(new[] { L.T("手動設定", "Manual") }.Concat(MailServices.All.Select(s => s.Name)).ToArray());
    private readonly Label _serviceNote = new() { AutoSize = true, MaximumSize = new Size(360, 0), ForeColor = SystemColors.GrayText };
    // enum AuthMethod の順 (Password, Microsoft, Google)
    private readonly ComboBox _auth = Ui.Combo(L.T("パスワード", "Password"), L.T("Microsoft でサインイン (Outlook.com / Microsoft 365)", "Microsoft sign-in (Outlook.com / Microsoft 365)"),
        L.T("Google でサインイン (Gmail)", "Google sign-in (Gmail)"));
    // Google のサインイン用 (利用者が Google Cloud で作ったもの)
    private readonly TextBox _clientId = new(), _clientSecret = new() { UseSystemPasswordChar = true };
    private string _protectedClientSecret, _googleToken, _googleTokenClient, _googleTokenUser;
    private AuthMethod _signInAuth;
    private readonly Button _signIn;
    private readonly Label _signInStatus = new() { AutoSize = true, MaximumSize = new Size(240, 0), Anchor = AnchorStyles.Left };
    private CancellationTokenSource? _signInCts;
    private readonly ComboBox _sec = Ui.Combo(L.T("なし (平文)", "None (plain text)"), "SSL/TLS", "STARTTLS", L.T("自動 (暗号化できなければ中止)", "Auto (stop if not encrypted)"));
    private readonly NumericUpDown _port, _interval, _max;
    private readonly ColorButton _color;
    private readonly Label _testResult = new() { AutoSize = true, MaximumSize = new Size(420, 0) };
    private bool _loading;

    /// <param name="others">設定済みのアカウント (Google のクライアント ID を使い回すため)</param>
    public AccountDialog(Account src, int timeoutSec, IEnumerable<Account> others)
    {
        Result = src;
        Ui.SetupDialog(this, L.T("アカウント設定", "Account Settings"));
        _port = Ui.Number(1, 65535, src.Port);
        _interval = Ui.Number(1, 1440, src.IntervalMinutes);
        _max = Ui.Number(10, 5000, src.MaxMessages);
        _color = new ColorButton(ColorUtil.Parse(src.Color, Color.Lime));
        _signIn = Ui.Button(L.T("サインイン...", "Sign in..."), async (_, _) => await SignInAsync());

        var g = Ui.Grid();
        Ui.Row(g, "", _enabled);
        Ui.Row(g, L.T("表示名:", "Name:"), _name);
        Ui.Row(g, L.T("サーバ:", "Server:"), _service);
        Ui.Row(g, "", _serviceNote);
        Ui.Row(g, L.T("プロトコル:", "Protocol:"), _proto);
        Ui.Row(g, L.T("ホスト名:", "Host name:"), _host);
        Ui.Row(g, L.T("暗号化:", "Encryption:"), _sec);
        Ui.Row(g, L.T("ポート:", "Port:"), _port);
        Ui.Row(g, L.T("認証:", "Authentication:"), _auth);
        Ui.Row(g, L.T("ユーザ:", "User:"), _user);
        Ui.Row(g, L.T("パスワード:", "Password:"), _pass);
        Ui.Row(g, L.T("クライアント ID (Google):", "Client ID (Google):"), _clientId);
        Ui.Row(g, L.T("シークレット (Google):", "Client secret (Google):"), _clientSecret);
        Ui.Row(g, "", Ui.Flow(_signIn, _signInStatus));
        Ui.Row(g, "", _apop);
        Ui.Row(g, "", _insecure);
        Ui.Row(g, L.T("チェック間隔(分):", "Check every (min):"), _interval);
        Ui.Row(g, L.T("フォルダ (IMAP):", "Folder (IMAP):"), _folder);
        Ui.Row(g, L.T("一覧の最大件数:", "Max messages in list:"), _max);
        Ui.Row(g, L.T("メールボックス色:", "Mailbox color:"), _color);
        var test = Ui.Button(L.T("接続テスト", "Test connection"), async (_, _) => await TestAsync(timeoutSec));
        Ui.Row(g, "", Ui.Flow(test, _testResult));
        g.Width = 480;
        _host.Width = 300;
        _auth.Width = 340;
        _service.Width = 300;

        _loading = true;
        _enabled.Checked = src.Enabled;
        _name.Text = src.Name;
        _proto.SelectedIndex = (int)src.Protocol;
        _host.Text = src.Host;
        _sec.SelectedIndex = (int)src.Security;
        _user.Text = src.User;
        _auth.SelectedIndex = (int)src.Auth;
        _pass.PlaceholderText = string.IsNullOrEmpty(src.ProtectedPassword) ? "" : L.T("(変更しない場合は空欄)", "(leave blank to keep)");
        // クライアント ID は 1 つを複数の Gmail アカウントで使えるので、未入力ならほかのアカウントのものを入れておく
        var client = src.OAuthClientId.Length > 0 ? src : others.FirstOrDefault(x => x.Auth == AuthMethod.Google && x.OAuthClientId.Length > 0) ?? src;
        _clientId.Text = client.OAuthClientId;
        _protectedClientSecret = client.ProtectedOAuthClientSecret;
        _clientSecret.PlaceholderText = _protectedClientSecret.Length == 0 ? L.T("(必須)", "(required)") : L.T("(変更しない場合は空欄)", "(leave blank to keep)");
        (_googleToken, _googleTokenClient, _googleTokenUser) = (src.ProtectedOAuthRefreshToken, src.OAuthClientId, src.User);
        _apop.Checked = src.UseApop;
        _insecure.Checked = src.AcceptInvalidCertificate;
        _folder.Text = src.Folder;
        _service.SelectedIndex = MailServices.Detect(src) is { } detected ? ServiceIndex(detected) : 0;
        _loading = false;
        UpdateEnabled();

        _service.SelectedIndexChanged += (_, _) => { ApplyService(); UpdateEnabled(); _ = ShowSignInStatusAsync(); };
        _proto.SelectedIndexChanged += (_, _) =>
        {
            // サービスを選んでいる時はそのプロトコルのサーバに切り替える (iCloud の POP3 など対応していなければ手動設定へ)
            if (SelectedService is { } s && !s.Supports((MailProtocol)_proto.SelectedIndex)) _service.SelectedIndex = 0;
            else if (SelectedService != null) ApplyService();
            else AutoPort();
            UpdateEnabled();
        };
        _auth.SelectedIndexChanged += (_, _) => { AutoOAuth(); UpdateEnabled(); _ = ShowSignInStatusAsync(); };
        _user.TextChanged += (_, _) => { if (SelectedAuth == AuthMethod.Google) _ = ShowSignInStatusAsync(); };
        _clientId.TextChanged += (_, _) => { if (SelectedAuth == AuthMethod.Google) _ = ShowSignInStatusAsync(); };
        FormClosed += (_, _) => _signInCts?.Cancel();
        _ = ShowSignInStatusAsync();
        _sec.SelectedIndexChanged += (_, _) => AutoPort();

        var buttons = Ui.OkCancel(this, Validate2);
        Ui.FinishDialog(this, g, buttons);
        // 長いメッセージで行が高くなったら、下のボタンが欠けないようにダイアログを広げる
        void Grow(object? s, EventArgs e) =>
            ClientSize = new Size(ClientSize.Width, Math.Max(ClientSize.Height, g.GetPreferredSize(Size.Empty).Height + buttons.Height));
        _signInStatus.SizeChanged += Grow;
        _testResult.SizeChanged += Grow;
    }

    private MailService? SelectedService => _service.SelectedIndex > 0 ? MailServices.All[_service.SelectedIndex - 1] : null;

    private static int ServiceIndex(MailService s) => MailServices.All.ToList().IndexOf(s) + 1;

    /// <summary>選んだサービスのホスト名・ポート・暗号化・認証を入れる (手動設定に戻した時は今の値を残す)</summary>
    private void ApplyService()
    {
        if (_loading || SelectedService is not { } s) return;
        if (!s.Supports((MailProtocol)_proto.SelectedIndex)) _proto.SelectedIndex = (int)MailProtocol.Imap; // POP 非対応なら IMAP に
        var tmp = new Account { Protocol = (MailProtocol)_proto.SelectedIndex };
        s.ApplyTo(tmp);
        _loading = true;
        _host.Text = tmp.Host;
        _sec.SelectedIndex = (int)tmp.Security;
        _port.Value = tmp.Port;
        _auth.SelectedIndex = (int)tmp.Auth;
        _loading = false;
    }

    private void AutoPort()
    {
        if (_loading || SelectedService != null) return;
        var known = new[] { 110, 995, 143, 993 };
        if (known.Contains((int)_port.Value))
            _port.Value = Account.DefaultPort((MailProtocol)_proto.SelectedIndex, (SecurityMode)_sec.SelectedIndex);
    }

    private void UpdateEnabled()
    {
        var imap = _proto.SelectedIndex == 1;
        var oauth = SelectedAuth != AuthMethod.Password;
        // サービスを選んでいる時はホスト名・暗号化・ポート・認証を固定 (変えたい時は「手動設定」)
        var manual = SelectedService == null;
        _host.Enabled = _sec.Enabled = _port.Enabled = _auth.Enabled = manual;
        _serviceNote.Text = SelectedService?.Note ?? L.T("ホスト名・暗号化・ポートを入力してください。", "Enter the host name, encryption and port.");
        _apop.Enabled = !imap && !oauth;
        // 証明書エラーの無視は手動設定のパスワード認証だけ (MailChecker.AllowsInvalidCertificate と同じ条件)
        _insecure.Enabled = manual && !oauth;
        _pass.Enabled = !oauth;
        _clientId.Enabled = _clientSecret.Enabled = SelectedAuth == AuthMethod.Google;
        _signIn.Enabled = oauth;
        _signInStatus.Visible = oauth;
        if (_signInCts != null && SelectedAuth != _signInAuth) _signInCts.Cancel(); // サインイン中に認証方法を変えた
        _folder.Enabled = imap;
    }

    private AuthMethod SelectedAuth => (AuthMethod)_auth.SelectedIndex;

    /// <summary>手動設定でサインイン (OAuth2) を選んだら暗号化を SSL/TLS に。ホスト名が空ならそのサービスを選ぶ</summary>
    private void AutoOAuth()
    {
        if (_loading || SelectedService != null || SelectedAuth == AuthMethod.Password) return;
        if (_host.Text.Trim().Length == 0)
        {
            _service.SelectedIndex = ServiceIndex(SelectedAuth == AuthMethod.Google ? MailServices.Google : MailServices.Microsoft);
            return;
        }
        if ((SecurityMode)_sec.SelectedIndex is SecurityMode.None or SecurityMode.Auto) _sec.SelectedIndex = (int)SecurityMode.SslOnConnect;
    }

    /// <summary>
    /// 持っている Google のリフレッシュトークンが、今の入力 (クライアント ID・ユーザ) のものか。
    /// トークンはクライアント ID とアカウントの組に対して発行されるので、どちらかを変えたらサインインし直し
    /// </summary>
    private bool HasGoogleToken => _googleToken.Length > 0 && _googleTokenClient == _clientId.Text.Trim()
        && _googleTokenUser.Equals(_user.Text.Trim(), StringComparison.OrdinalIgnoreCase);

    private async Task ShowSignInStatusAsync()
    {
        var auth = SelectedAuth;
        if (auth == AuthMethod.Password || _signInCts != null) return;
        var user = _user.Text.Trim();
        var signedIn = auth == AuthMethod.Google ? HasGoogleToken : user.Length > 0 && await MicrosoftAuth.IsSignedInAsync(user);
        if (_signInCts != null || IsDisposed || SelectedAuth != auth) return;
        _signInStatus.ForeColor = signedIn ? Color.Green : SystemColors.ControlText;
        _signInStatus.Text = signedIn ? L.T("サインイン済み", "Signed in") : L.T("未サインイン", "Not signed in");
    }

    private async Task SignInAsync()
    {
        // サインイン中にもう一度押したら中止 (ブラウザを閉じただけでは終わらないため)
        if (_signInCts != null) { _signInCts.Cancel(); return; }
        var auth = SelectedAuth;
        var clientId = _clientId.Text.Trim();
        var clientSecret = _clientSecret.Text.Length > 0 ? _clientSecret.Text.Trim() : Secret.Unprotect(_protectedClientSecret);
        if (auth == AuthMethod.Google && (clientId.Length == 0 || clientSecret.Length == 0))
        {
            _signInStatus.ForeColor = Color.Firebrick;
            _signInStatus.Text = clientId.Length == 0 ? L.T("クライアント ID を入力してください", "Enter the client ID")
                : L.T("クライアント シークレットを入力してください", "Enter the client secret");
            return;
        }
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        _signInCts = cts;
        _signInAuth = auth;
        var text = _signIn.Text;
        _signIn.Text = L.T("中止", "Cancel");
        _signInStatus.ForeColor = SystemColors.ControlText;
        _signInStatus.Text = L.T("ブラウザでサインインしてください...", "Sign in using your browser...");
        try
        {
            string user;
            if (auth == AuthMethod.Google)
            {
                var r = await GoogleAuth.Default.SignInAsync(clientId, clientSecret, _user.Text,
                    url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }), cts.Token);
                // 設定に入るのは OK を押した時 (Store)。キャンセルすれば残らない
                (_googleToken, _googleTokenClient, _googleTokenUser) = (Secret.Protect(r.RefreshToken), clientId, r.Email);
                user = r.Email;
            }
            else user = await MicrosoftAuth.SignInAsync(_user.Text, cts.Token);
            if (IsDisposed) return;
            _user.Text = user;
            _signInStatus.ForeColor = Color.Green;
            _signInStatus.Text = L.T("サインインしました: ", "Signed in: ") + user;
        }
        catch (Exception ex)
        {
            Log.Write("sign-in failed: " + ex);
            if (IsDisposed) return;
            _signInStatus.ForeColor = Color.Firebrick;
            _signInStatus.Text = auth == AuthMethod.Google ? GoogleAuth.Describe(ex) : MicrosoftAuth.Describe(ex);
        }
        finally
        {
            _signInCts = null;
            if (!IsDisposed)
            {
                _signIn.Text = text;
                if (SelectedAuth != auth) _ = ShowSignInStatusAsync(); // 途中で認証方法を変えた
            }
        }
    }

    private void Store(Account a)
    {
        // 接続先のメールボックスが変わったら、初回チェックからやり直す (既存メールを新着扱いしない)
        if (a.Protocol != (MailProtocol)_proto.SelectedIndex || !a.Host.Equals(_host.Text.Trim(), StringComparison.OrdinalIgnoreCase)
            || a.User != _user.Text.Trim() || (a.Protocol == MailProtocol.Imap && a.Folder != (string.IsNullOrWhiteSpace(_folder.Text) ? "INBOX" : _folder.Text.Trim())))
            a.BaselineDone = false;
        a.Enabled = _enabled.Checked;
        a.Name = _name.Text.Trim();
        a.Protocol = (MailProtocol)_proto.SelectedIndex;
        a.Host = _host.Text.Trim();
        a.Security = (SecurityMode)_sec.SelectedIndex;
        a.Port = (int)_port.Value;
        a.User = _user.Text.Trim();
        a.Auth = (AuthMethod)_auth.SelectedIndex;
        if (_pass.Text.Length > 0) a.ProtectedPassword = Secret.Protect(_pass.Text);
        if (a.Auth == AuthMethod.Google)
        {
            a.OAuthClientId = _clientId.Text.Trim();
            a.ProtectedOAuthClientSecret = _clientSecret.Text.Length > 0 ? Secret.Protect(_clientSecret.Text.Trim()) : _protectedClientSecret;
        }
        // Google のサインインをやめた・ユーザやクライアント ID を変えた: トークンは残さない
        a.ProtectedOAuthRefreshToken = a.Auth == AuthMethod.Google && HasGoogleToken ? _googleToken : "";
        a.UseApop = _apop.Checked;
        a.AcceptInvalidCertificate = _insecure.Checked;
        a.IntervalMinutes = (int)_interval.Value;
        a.Folder = string.IsNullOrWhiteSpace(_folder.Text) ? "INBOX" : _folder.Text.Trim();
        a.MaxMessages = (int)_max.Value;
        a.Color = _color.Hex;
    }

    private bool Validate2()
    {
        if (_host.Text.Trim().Length == 0 || _user.Text.Trim().Length == 0)
        {
            MessageBox.Show(this, L.T("サーバとユーザを入力してください。", "Enter the server and user."), "LookMailAlt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        if (!MailServices.IsTrustedHost(SelectedAuth, _host.Text))
        {
            MessageBox.Show(this, new MailChecker.UntrustedHostException(_host.Text.Trim(), SelectedAuth).Message, "LookMailAlt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        Store(Result);
        return true;
    }

    private async Task TestAsync(int timeoutSec)
    {
        var tmp = new Account { ProtectedPassword = Result.ProtectedPassword };
        Store(tmp);
        _testResult.ForeColor = SystemColors.ControlText;
        _testResult.Text = L.T("接続中...", "Connecting...");
        UseWaitCursor = true;
        try
        {
            var n = await MailChecker.TestAsync(tmp, Math.Min(timeoutSec, 30), CancellationToken.None);
            _testResult.ForeColor = Color.Green;
            _testResult.Text = L.T($"成功: {n} 通のメッセージがあります", $"Success: {n} message(s) on the server");
        }
        catch (Exception ex)
        {
            _testResult.ForeColor = Color.Firebrick;
            _testResult.Text = L.T("失敗: ", "Failed: ") + MailChecker.Describe(ex, tmp);
        }
        finally { UseWaitCursor = false; }
    }
}

// ============================================================ フィルタ

internal sealed class FilterDialog : Form
{
    public MailFilter Result { get; }
    private readonly CheckBox _enabled = new() { Text = L.T("有効", "Enabled"), AutoSize = true };
    private readonly ComboBox _field = Ui.Combo(L.T("件名", "Subject"), L.T("差出人", "From"), L.T("宛先", "To"), L.T("ヘッダ指定", "Specific header"), L.T("全ヘッダ", "All headers"));
    private readonly TextBox _header = new(), _pattern = new();
    private readonly CheckBox _regex = new() { Text = L.T("正規表現 (/pattern/i 形式も可)", "Regular expression (/pattern/i also accepted)"), AutoSize = true };
    private readonly RadioButton _contains = new() { Text = L.T("ある時", "Contains"), AutoSize = true }, _notContains = new() { Text = L.T("ない時 (ホワイトリスト)", "Does not contain (allow list)"), AutoSize = true };
    // enum FilterAction の順 (Hide, Color, Silent) に合わせる
    private readonly ComboBox _action = Ui.Combo(L.T("SPAM扱い (通知せず一覧にも出さない)", "Treat as spam (no notification, not in the list)"), L.T("特殊色表示", "Highlight"), L.T("非表示扱い (通知しないが一覧には出す)", "Silent (no notification, but shown in the list)"));
    private readonly ColorButton _color, _backColor;
    private readonly CheckBox _useBack = new() { Text = L.T("行の背景色:", "Row background:"), AutoSize = true, Anchor = AnchorStyles.Left };

    public FilterDialog(MailFilter src)
    {
        Result = src;
        Ui.SetupDialog(this, L.T("フィルタ設定", "Filter Settings"));
        _color = new ColorButton(ColorUtil.Parse(src.Color, Color.Red));
        _backColor = new ColorButton(ColorUtil.Parse(string.IsNullOrWhiteSpace(src.BackColor) ? "#FFD0DC" : src.BackColor, Color.Pink));
        _useBack.Checked = !string.IsNullOrWhiteSpace(src.BackColor);
        var g = Ui.Grid();
        Ui.Row(g, "", _enabled);
        Ui.Row(g, L.T("対象:", "Field:"), _field);
        Ui.Row(g, L.T("ヘッダ名:", "Header name:"), _header);
        Ui.Row(g, L.T("文字列:", "Text:"), _pattern);
        Ui.Row(g, "", _regex);
        Ui.Row(g, L.T("条件:", "Condition:"), Ui.Flow(_contains, _notContains));
        Ui.Row(g, L.T("動作:", "Action:"), _action);
        Ui.Row(g, L.T("文字色:", "Text color:"), Ui.Flow(_color, _useBack, _backColor));
        _useBack.Margin = new Padding(12, 5, 4, 0);
        g.Width = 460;

        _enabled.Checked = src.Enabled;
        _field.SelectedIndex = (int)src.Field;
        _header.Text = src.HeaderName;
        _pattern.Text = src.Pattern;
        _regex.Checked = src.UseRegex;
        _contains.Checked = !src.Negate;
        _notContains.Checked = src.Negate;
        _action.SelectedIndex = (int)src.Action;
        void Upd()
        {
            _header.Enabled = _field.SelectedIndex == 3;
            _color.Enabled = _useBack.Enabled = _action.SelectedIndex == 1;
            _backColor.Enabled = _useBack.Enabled && _useBack.Checked;
        }
        _field.SelectedIndexChanged += (_, _) => Upd();
        _action.SelectedIndexChanged += (_, _) => Upd();
        _useBack.CheckedChanged += (_, _) => Upd();
        Upd();

        Ui.FinishDialog(this, g, Ui.OkCancel(this, () =>
        {
            if (_pattern.Text.Length == 0) { MessageBox.Show(this, L.T("文字列を入力してください。", "Enter the text."), "LookMailAlt"); return false; }
            if (_field.SelectedIndex == 3 && _header.Text.Trim().Length == 0) { MessageBox.Show(this, L.T("ヘッダ名を入力してください。", "Enter the header name."), "LookMailAlt"); return false; }
            if (_regex.Checked && FilterEngine.GetRegex(_pattern.Text) == null) { MessageBox.Show(this, L.T("正規表現が正しくありません。", "The regular expression is not valid."), "LookMailAlt"); return false; }
            Result.Enabled = _enabled.Checked;
            Result.Field = (FilterField)_field.SelectedIndex;
            Result.HeaderName = _header.Text.Trim();
            Result.Pattern = _pattern.Text;
            Result.UseRegex = _regex.Checked;
            Result.Negate = _notContains.Checked;
            Result.Action = (FilterAction)_action.SelectedIndex;
            Result.Color = _color.Hex;
            Result.BackColor = _useBack.Checked ? _backColor.Hex : "";
            return true;
        }));
    }
}

using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;

namespace LookMailAlt;

/// <summary>
/// メール一覧 + プレビュー。
/// LookMail の Windows 11 での不具合 (表示位置ずれ・開き方の異常) への対策:
///  - 位置はタスクバーを除いたモニタの作業領域 (WorkingArea) と、そのモニタの DPI から計算する
///  - 画面外にはみ出さないよう必ずクランプする
///  - 新着ポップアップは WS_EX_TOPMOST + ShowWithoutActivation でフォーカスを奪わない
///  - AnimateWindow は使わず、Opacity によるフェードのみ (レイヤードウィンドウとして安定)
/// </summary>
internal sealed class ListForm : Form
{
    private readonly TrayApp _app;
    private readonly MailListView _list = new();
    private readonly SplitContainer _split = new();
    private readonly TextBox _headerBox = new();
    private readonly FlowLayoutPanel _attachPanel = new();
    private readonly RichTextBox _body = new();
    private readonly ContextMenuStrip _listMenu = new();
    private readonly ContextMenuStrip _bodyMenu = new();
    private readonly System.Windows.Forms.Timer _closeTimer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer _previewDelay = new() { Interval = 120 };

    private bool _noActivate;
    private bool _userInteracted;
    private int _remainingMs;
    private bool _menuOpen;
    private int _previewVersion;
    private MailItem? _previewItem;
    private MimeMessage? _previewMessage;
    private bool _layoutLoaded;

    // LookMail と同じ列構成: ! / MailBox / From / Subject / Received / 添付 / ゴミ箱 (クリックで一覧から削除)
    internal const int ColAttach = 5, ColTrash = 6;
    private static readonly string[] ColumnTitles = { "!", "MailBox", "From", "Subject", "Received", "", "" };
    private static readonly int[] DefaultWidths = { 22, 110, 150, 270, 120, 24, 24 };

    public ListForm(TrayApp app)
    {
        _app = app;
        SuspendLayout();
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        // LookMail と同じくタイトルバー・ツールバー・ステータスバーの無いシンプルな一覧 (枠でサイズ変更のみ可)
        Text = "";
        ControlBox = false;
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        MinimumSize = new Size(320, 160);
        Icon = IconFactory.Get(TrayState.Idle, 32);

        BuildList();
        BuildPreview();

        _split.Dock = DockStyle.Fill;
        _split.Orientation = Orientation.Horizontal;
        _split.FixedPanel = FixedPanel.Panel2;
        _split.SplitterWidth = 5;
        _split.Panel1.Controls.Add(_list);

        Controls.Add(_split);

        _closeTimer.Tick += CloseTimer_Tick;
        // ContextMenuStrip.Visible は未表示でも true を返す場合があるのでイベントで追跡する
        foreach (var m in new[] { _listMenu, _bodyMenu })
        {
            m.Opened += (_, _) => _menuOpen = true;
            m.Closed += (_, _) => _menuOpen = false;
        }
        _animTimer.Tick += AnimTimer_Tick;
        _previewDelay.Tick += async (_, _) =>
        {
            _previewDelay.Stop();
            if (_list.SelectedItems.Count == 0) return;
            OpenPreview();
            await LoadPreviewAsync();
        };

        _app.ItemsChanged += (_, _) => { if (Visible) RefreshItems(); };

        Activated += (_, _) => { _userInteracted = true; _remainingMs = AutoCloseMs; };
        // 一度フォーカスを持った一覧は、フォーカスが他のアプリに移ったら閉じる
        // (自分のダイアログ・設定画面・メニューに移った場合は閉じない)
        Deactivate += (_, _) => BeginInvoke(() =>
        {
            if (!Visible || _animHiding || ContainsFocus || _menuOpen || Native.ForegroundIsOwnProcess()) return;
            LastDeactivateHide = Environment.TickCount64;
            _deactivateHiding = true;
            HideList();
        });
        ResizeEnd += (_, _) => SaveLayout();

        ResumeLayout(false);
        PerformLayout();
        // 列幅は DPI を考慮して明示設定するので、自動スケールの後に適用する
        ApplySettings();
    }

    // ------------------------------------------------------------------ 表示制御

    protected override bool ShowWithoutActivation => _noActivate;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    public bool IsShown => Visible && !_animHiding;

    /// <summary>フォーカス喪失で閉じた時刻 (トレイのクリックで閉じた直後に再表示しないため)</summary>
    public long LastDeactivateHide { get; private set; }
    /// <summary>フォーカス喪失で閉じている途中 (マウスが上にあっても自動クローズ側で引き戻さない)</summary>
    private bool _deactivateHiding;

    private int AutoCloseMs => Math.Max(2, _app.Settings.AutoCloseSeconds) * 1000;

    public void ShowList(bool activate)
    {
        _remainingMs = AutoCloseMs;
        _deactivateHiding = false;
        if (!Visible)
        {
            _userInteracted = false;
            // 最初は一覧だけ。プレビューはユーザーがメールを選択した時に開く
            _split.Panel2Collapsed = true;
            _previewGrewUp = false;
            ClearPreview();
            RefreshItems();
            SelectFirstNew();
            var bounds = ComputeBounds(activate);
            _noActivate = !activate;
            Bounds = bounds;
            _animTarget = bounds;
            _animEffect = _app.Settings.Effect;
            _animP = _animEffect == ShowEffect.None ? 1.0 : 0.0;
            ApplyFrame();
            Show();
            // 作成時と異なる DPI のモニタに出した場合、WM_DPICHANGED でサイズが変わるので再設定
            if (Size != bounds.Size) { Size = bounds.Size; ApplyFrame(); }
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            StartAnim(hiding: false);
        }
        else
        {
            RefreshItems();
            if (!activate) SelectFirstNew();
            if (_animHiding) StartAnim(hiding: false); // 閉じかけていたら戻す
        }

        if (activate)
        {
            _noActivate = false;
            Activate();
            Native.SetForegroundWindow(Handle);
            _list.Focus();
        }
        _closeTimer.Start();
    }

    /// <summary>
    /// 設定の確認用: 表示中ならいったん即座に閉じてから、新着ポップアップと同じ方法 (非アクティブ・アニメーションあり) で出し直す。
    /// 表示ディスプレイ・位置・表示方法・配色などの変更をその場で確認できる。
    /// </summary>
    /// <summary>
    /// 表示中なら閉じてから、位置を計算し直して出し直す。
    /// 設定の「適用」(非アクティブ = 新着ポップアップと同じ方法) と、修飾キー + 数字でのディスプレイ指定 (アクティブ) で使う。
    /// </summary>
    public void ShowAgain(bool activate)
    {
        if (Visible)
        {
            if (!_animTimer.Enabled) { SaveLayout(); _animTarget = Bounds; }
            FinishHide();
        }
        ShowList(activate);
    }

    public void HideList()
    {
        if (!Visible || (_animHiding && _animTimer.Enabled)) return;
        if (!_animTimer.Enabled)
        {
            SaveLayout();
            _animTarget = Bounds;
            _animEffect = _app.Settings.Effect;
        }
        if (_animEffect == ShowEffect.None) { FinishHide(); return; }
        StartAnim(hiding: true);
    }

    private void FinishHide()
    {
        HideTip();
        _animTimer.Stop();
        _animHiding = false;
        _closeTimer.Stop();
        Hide();
        // 次回表示のために元に戻す
        Opacity = 1.0;
        SetRegion(null);
        Location = _animTarget.Location;
        if (_userInteracted) _app.ClearNew();
    }

    // ------------------------------------------------------------------ 表示アニメーション
    // LookMail は AnimateWindow で「スライド/ロール/フェイド」を行っていたが、Windows 10/11 では
    // 一覧が出ない・位置がおかしくなる原因になるため使わない。
    // 代わりに ウィンドウ位置 + ウィンドウリージョン(クリップ) / Opacity をタイマーで動かす。

    private readonly System.Windows.Forms.Timer _animTimer = new() { Interval = 15 };
    private readonly Stopwatch _animClock = new();
    private double AnimMs => Math.Clamp(_app.Settings.AnimationMs, 50, 3000);
    private double _animP = 1.0;          // 0 = 非表示, 1 = 完全表示
    private bool _animHiding;
    private ShowEffect _animEffect;
    private Rectangle _animTarget;

    private void StartAnim(bool hiding)
    {
        _animHiding = hiding;
        if (_animEffect == ShowEffect.None) { _animP = hiding ? 0 : 1; ApplyFrame(); if (hiding) FinishHide(); return; }
        _animClock.Restart();
        _animTimer.Start();
    }

    private void AnimTimer_Tick(object? sender, EventArgs e)
    {
        var dt = _animClock.Elapsed.TotalMilliseconds;
        _animClock.Restart();
        _animP = Math.Clamp(_animP + (_animHiding ? -dt : dt) / AnimMs, 0, 1);
        ApplyFrame();
        if (_animHiding && _animP <= 0) FinishHide();
        else if (!_animHiding && _animP >= 1) _animTimer.Stop();
    }

    private enum Edge { Top, Bottom, Left, Right }

    /// <summary>
    /// どの画面端から出すか。表示方向が「上下」なら、画面の下半分にあるウィンドウは下から・上半分は上から。
    /// 「左右」なら右半分は右から・左半分は左から。
    /// </summary>
    private Edge AnimEdge
    {
        get
        {
            var wa = Screen.FromRectangle(_animTarget).WorkingArea;
            var c = new Point(_animTarget.Left + _animTarget.Width / 2, _animTarget.Top + _animTarget.Height / 2);
            return _app.Settings.Direction == ShowDirection.Horizontal
                ? (c.X >= wa.Left + wa.Width / 2 ? Edge.Right : Edge.Left)
                : (c.Y >= wa.Top + wa.Height / 2 ? Edge.Bottom : Edge.Top);
        }
    }

    private void ApplyFrame()
    {
        var p = _animP;
        var eased = 1 - Math.Pow(1 - p, 3);
        var t = _animTarget;
        int w = t.Width, h = t.Height;

        if (p >= 1)
        {
            Opacity = 1.0;
            SetRegion(null);
            if (Location != t.Location) Location = t.Location;
            return;
        }
        if (_animEffect == ShowEffect.Fade)
        {
            Opacity = Math.Max(0.01, eased);
            return;
        }

        var edge = AnimEdge;
        var vertical = edge is Edge.Top or Edge.Bottom;
        var v = Math.Max(1, (int)Math.Round((vertical ? h : w) * eased)); // 見えている幅/高さ

        if (_animEffect == ShowEffect.Slide)
        {
            // ウィンドウごと画面端から滑り込む (はみ出し部分はリージョンでクリップ)
            var (loc, rgn) = edge switch
            {
                Edge.Bottom => (new Point(t.X, t.Y + h - v), new Rectangle(0, 0, w, v)),
                Edge.Top => (new Point(t.X, t.Y - (h - v)), new Rectangle(0, h - v, w, v)),
                Edge.Right => (new Point(t.X + w - v, t.Y), new Rectangle(0, 0, v, h)),
                _ => (new Point(t.X - (w - v), t.Y), new Rectangle(w - v, 0, v, h)),
            };
            Location = loc;
            SetRegion(rgn);
        }
        else
        {
            // ロール: 位置は固定で、端から巻き出すように見える範囲を広げる
            if (Location != t.Location) Location = t.Location;
            SetRegion(edge switch
            {
                Edge.Bottom => new Rectangle(0, h - v, w, v),
                Edge.Top => new Rectangle(0, 0, w, v),
                Edge.Right => new Rectangle(w - v, 0, v, h),
                _ => new Rectangle(0, 0, v, h),
            });
        }
    }

    private void SetRegion(Rectangle? r)
    {
        var old = Region;
        Region = r is { } rect ? new Region(rect) : null;
        old?.Dispose();
    }

    private void CloseTimer_Tick(object? sender, EventArgs e)
    {
        if (!Visible || !_app.Settings.AutoClose || _deactivateHiding) return;
        var hovering = (_animTimer.Enabled ? _animTarget : Bounds).Contains(Cursor.Position);
        if (ContainsFocus || hovering || _menuOpen)
        {
            _remainingMs = AutoCloseMs;
            if (_animHiding && _animTimer.Enabled) StartAnim(hiding: false);
            return;
        }
        _remainingMs -= _closeTimer.Interval;
        if (_remainingMs <= 0 && !_animHiding) HideList();
    }

    /// <summary>モニタの作業領域と DPI から表示位置・サイズを決める。</summary>
    private Rectangle ComputeBounds(bool activate)
    {
        var s = _app.Settings;
        // 修飾キー + 数字で指定したディスプレイ (設定変更・再起動まで) を設定より優先する
        var chosen = (_app.DisplayOverride is { } o ? ChosenScreen(o) : null) ?? ChosenScreen(s.Display);
        // 自動: ユーザー操作時はマウスのあるモニタ、新着ポップアップ時はプライマリ (通知領域のあるモニタ)
        var screen = chosen ?? (activate ? Screen.FromPoint(Cursor.Position) : (Screen.PrimaryScreen ?? Screen.AllScreens[0]));

        // 「最後の位置」: 保存位置が今あるディスプレイ上 (ディスプレイ指定時はそのディスプレイ上) の時だけ使う。だめなら右下
        var useSaved = false;
        if (s.Position == PopupPosition.Remember && s.WindowX != int.MinValue)
        {
            var saved = new Point(s.WindowX, s.WindowY);
            var target = Screen.AllScreens.FirstOrDefault(sc => sc.WorkingArea.Contains(saved));
            if (target != null && (chosen == null || target.DeviceName == chosen.DeviceName)) { screen = target; useSaved = true; }
        }

        var wa = screen.WorkingArea;
        var scale = Native.ScaleOf(screen);
        var w = Math.Min((int)(Math.Max(320, s.WindowWidth) * scale), wa.Width);
        var h = Math.Min((int)(Math.Max(160, s.WindowHeight) * scale), wa.Height);
        var m = (int)(8 * scale);

        Point p = s.Position switch
        {
            PopupPosition.BottomLeft => new Point(wa.Left + m, wa.Bottom - h - m),
            PopupPosition.TopRight => new Point(wa.Right - w - m, wa.Top + m),
            PopupPosition.TopLeft => new Point(wa.Left + m, wa.Top + m),
            PopupPosition.Center => new Point(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2),
            PopupPosition.Remember when useSaved => new Point(s.WindowX, s.WindowY),
            _ => new Point(wa.Right - w - m, wa.Bottom - h - m),
        };

        // はみ出し防止
        p.X = Math.Clamp(p.X, wa.Left, Math.Max(wa.Left, wa.Right - w));
        p.Y = Math.Clamp(p.Y, wa.Top, Math.Max(wa.Top, wa.Bottom - h));
        return new Rectangle(p, new Size(w, h));
    }

    /// <summary>設定で指定されたディスプレイ。自動、または接続されていない場合は null</summary>
    public static Screen? ChosenScreen(string display)
    {
        if (string.IsNullOrEmpty(display)) return null;
        if (display == "primary") return Screen.PrimaryScreen;
        return Screen.AllScreens.FirstOrDefault(sc => sc.DeviceName.Equals(display, StringComparison.OrdinalIgnoreCase));
    }

    private float CurrentScale => DeviceDpi / 96f;

    public void SaveLayout()
    {
        if (!IsHandleCreated || WindowState != FormWindowState.Normal || !_layoutLoaded) return;
        var s = _app.Settings;
        var sc = CurrentScale;
        // WindowHeight は「一覧だけ」の高さ。プレビューを開いている時はその分を除いて保存する
        var previewPart = _split.Panel2Collapsed ? 0 : _split.Panel2.Height + _split.SplitterWidth;
        s.WindowWidth = (int)(Width / sc);
        s.WindowHeight = (int)((Height - previewPart) / sc);
        s.WindowX = Left;
        s.WindowY = _previewGrewUp ? Top + previewPart : Top;
        if (previewPart > 0) s.PreviewHeight = (int)(_split.Panel2.Height / sc);
        s.ColumnWidths = _list.Columns.Cast<ColumnHeader>().Select(c => (int)(c.Width / sc)).ToList();
        _app.SaveWindowState();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            if (!_animTimer.Enabled) { SaveLayout(); _animTarget = Bounds; }
            FinishHide();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyColumnWidths();
        ApplySplitter();
    }

    // ------------------------------------------------------------------ 設定反映

    public void ApplySettings()
    {
        var s = _app.Settings;
        var c = s.Colors;
        Font listFont;
        try { listFont = new Font(s.FontName, s.FontSize); } catch { listFont = new Font(SystemFonts.MessageBoxFont!.FontFamily, s.FontSize); }
        _list.Font = listFont;
        _list.BackColor = ColorUtil.Parse(c.Background, Color.Black);
        _list.SelectionColor = ColorUtil.Parse(c.Selection, Color.Gray);
        _list.HeaderStyle = s.ShowColumnHeader ? ColumnHeaderStyle.Clickable : ColumnHeaderStyle.None;
        // ListView 標準のツールチップ (ShowItemToolTips) はオーナードロー + 非アクティブ表示の一覧では出ないので、自前で出す
        _list.ShowItemToolTips = false;
        if (!s.ShowTooltips) HideTip();
        _list.GridHorizontal = s.GridHorizontal;
        _list.GridVertical = s.GridVertical;
        _list.Invalidate();

        Font pf;
        try { pf = new Font(string.IsNullOrWhiteSpace(s.PreviewFontName) ? s.FontName : s.PreviewFontName, s.PreviewFontSize); }
        catch { pf = new Font(FontFamily.GenericMonospace, s.PreviewFontSize); }
        _body.Font = pf;
        _headerBox.Font = new Font(pf.FontFamily, pf.Size);
        var pbg = ColorUtil.Parse(c.PreviewBackground, Color.Black);
        var pfg = ColorUtil.Parse(c.PreviewText, Color.White);
        _body.BackColor = _headerBox.BackColor = _attachPanel.BackColor = _split.Panel2.BackColor = pbg;
        _body.ForeColor = _headerBox.ForeColor = pfg;

        if (!s.ShowPreview) ClosePreview();
        UpdateSortMark();
        ApplyColumnWidths();
        ApplySplitter();
        _layoutLoaded = true;
        RefreshItems();
    }

    private void ApplyColumnWidths()
    {
        var sc = CurrentScale;
        var ws = _app.Settings.ColumnWidths;
        if (ws.Count != ColumnTitles.Length) ws = new List<int>(); // 列構成が変わった古い設定は既定幅に戻す
        for (int i = 0; i < _list.Columns.Count; i++)
        {
            var w = i < ws.Count && ws[i] > 0 ? ws[i] : DefaultWidths[i];
            _list.Columns[i].Width = (int)(w * sc);
        }
    }

    private void ApplySplitter()
    {
        if (_split.Panel2Collapsed || _split.Height <= 0) return;
        var h = (int)(Math.Max(60, _app.Settings.PreviewHeight) * CurrentScale);
        var dist = _split.Height - h - _split.SplitterWidth;
        dist = Math.Clamp(dist, 40, Math.Max(40, _split.Height - 40));
        try { _split.SplitterDistance = dist; } catch { }
    }

    // ------------------------------------------------------------------ 一覧

    private void BuildList()
    {
        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.HideSelection = false;
        _list.MultiSelect = true;
        _list.BorderStyle = BorderStyle.None;
        foreach (var t in ColumnTitles) _list.Columns.Add(t);
        _list.ItemTextProvider = GetCellText;
        _list.ItemColorProvider = GetItemColor;

        _list.ColumnClick += (_, e) =>
        {
            if (e.Column == ColTrash) return;
            var s = _app.Settings;
            if (s.SortColumn == e.Column) s.SortAscending = !s.SortAscending;
            else { s.SortColumn = e.Column; s.SortAscending = e.Column != 4; }
            UpdateSortMark();
            RefreshItems();
        };
        // プレビューを開くのはダブルクリック (LookMail と同じ) / Enter だけ。クリックでの選択では開かない。
        // 既にプレビューを開いている時は、選択を変えるとそのメールの内容に切り替える
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressSelect || _split.Panel2Collapsed) return;
            _previewDelay.Stop();
            _previewDelay.Start();
        };
        // プレビューモードがオフの時はダブルクリックでエディタ表示 (エディタは右クリックメニュー / Ctrl+E でも可)
        _list.DoubleClick += (_, _) =>
        {
            _previewDelay.Stop();
            if (!_app.Settings.ShowPreview) { OpenInEditor(); return; }
            OpenPreview();
            _ = LoadPreviewAsync();
        };
        _list.TrashClicked += (_, m) => TrashOne(m);
        _tipTimer.Tick += (_, _) => { _tipTimer.Stop(); ShowTip(); };
        _list.MouseMove += (_, e) => TrackTip(e.Location);
        _list.MouseLeave += (_, _) => HideTip();
        _list.MouseDown += (_, _) => HideTip();
        _list.MouseWheel += (_, _) => HideTip();
        _list.KeyDown += List_KeyDown;
        _list.ColumnWidthChanged += (_, _) => { if (Visible) SaveLayoutDeferred(); };

        // 選択中のメールに対する項目 (選択が無い時は無効にする)
        var needsSelection = new List<ToolStripItem>
        {
            _listMenu.Items.Add(L.T("プレビュー表示(&P)\tEnter", "&Preview\tEnter"), null, (_, _) => TogglePreview()),
            _listMenu.Items.Add(L.T("エディタで表示(&E)\tCtrl+E", "Open in &editor\tCtrl+E"), null, (_, _) => OpenInEditor()),
        };
        _listMenu.Items.Add(new ToolStripSeparator());
        needsSelection.Add(_listMenu.Items.Add(L.T("既読にする(&R)", "Mark as &read"), null, (_, _) => SetRead(true)));
        needsSelection.Add(_listMenu.Items.Add(L.T("未読にする(&U)", "Mark as &unread"), null, (_, _) => SetRead(false)));
        needsSelection.Add(_listMenu.Items.Add(L.T("一覧から削除(&D)\tDel", "Remove from list (&D)\tDel"), null, (_, _) => TrashSelected()));
        _listMenu.Items.Add(new ToolStripSeparator());
        needsSelection.Add(_listMenu.Items.Add(L.T("この差出人を表示しない(&F)", "Hide mail from this sender (&F)"), null, (_, _) => AddFromFilter()));
        _listMenu.Items.Add(new ToolStripSeparator());
        _listMenu.Items.Add(L.T("メーラー起動(&M)", "Start &mail client"), null, (_, _) => _app.LaunchMailer());
        _listMenu.Items.Add(L.T("今すぐチェック(&C)\tF5", "&Check now\tF5"), null, (_, _) => _app.CheckAll());
        _listMenu.Items.Add(L.T("設定(&S)...", "&Settings..."), null, (_, _) => _app.OpenSettings());
        _listMenu.Opening += (_, e) =>
        {
            var has = _list.SelectedItems.Count > 0;
            foreach (var mi in needsSelection) mi.Enabled = has;
        };
        _list.ContextMenuStrip = _listMenu;
    }

    // ------------------------------------------------------------------ ツールチップ (自前)
    // ToolTip.Show(text, control, point) は追跡型のツールチップなので、一覧が非アクティブ (新着ポップアップ) でも表示できる

    private readonly ToolTip _tip = new() { ShowAlways = true, UseAnimation = false, UseFading = false };
    private readonly System.Windows.Forms.Timer _tipTimer = new() { Interval = 600 };
    private ListViewItem? _tipItem;
    private int _tipColumn = -1;
    private Point _tipPoint;
    private bool _tipShown;

    private void TrackTip(Point p)
    {
        if (!_app.Settings.ShowTooltips) return;
        var hit = _list.HitTest(p);
        var col = hit.Item != null && hit.SubItem != null ? hit.Item.SubItems.IndexOf(hit.SubItem) : -1;
        // ゴミ箱列は列ごとに説明が違うので、列が変わった時も出し直す
        var colKey = col == ColTrash ? ColTrash : 0;
        if (ReferenceEquals(hit.Item, _tipItem) && colKey == _tipColumn) return;
        HideTip();
        _tipItem = hit.Item;
        _tipColumn = colKey;
        _tipPoint = p;
        if (_tipItem != null) _tipTimer.Start();
    }

    private void ShowTip()
    {
        if (_tipItem?.Tag is not MailItem m || !_list.IsHandleCreated || !Visible) return;
        var text = _tipColumn == ColTrash
            ? L.T("一覧から削除 (サーバのメールは削除しません)", "Remove from the list (mail on the server is not deleted)")
            : $"{m.FromDisplay(false)}\n{(string.IsNullOrEmpty(m.Subject) ? NoSubject : m.Subject)}\n{L.Date(m.Date.LocalDateTime, "yyyy/MM/dd (ddd) HH:mm")}"
              + (m.HasAttachment ? L.T("\n添付あり", "\nHas attachments") : "") + (m.HighPriority ? L.T("\n重要", "\nImportant") : "");
        var offset = (int)(20 * CurrentScale);
        // ToolTip.Show は「ウィンドウがアクティブか」を確認し、非アクティブだと何も出さない。
        // ただし渡したコントロールが SW_SHOWNOACTIVATE で表示されるもの (= ShowWithoutActivation の Form) なら確認を省くので、
        // 一覧 (ListView) ではなくフォーム自身に対して出す
        var pt = PointToClient(_list.PointToScreen(new Point(_tipPoint.X + offset / 2, _tipPoint.Y + offset)));
        _tip.Show(text, this, pt.X, pt.Y, 8000);
        _tipShown = true;
    }

    private void HideTip()
    {
        _tipTimer.Stop();
        _tipItem = null;
        _tipColumn = -1;
        if (_tipShown && IsHandleCreated) _tip.Hide(this);
        _tipShown = false;
    }

    /// <summary>LookMail と同じく、並べ替えている列の見出しに向きを出す (▽ = 降順, △ = 昇順)</summary>
    private void UpdateSortMark()
    {
        var s = _app.Settings;
        for (int i = 0; i < _list.Columns.Count; i++)
            _list.Columns[i].Text = ColumnTitles[i] + (i == s.SortColumn && i != ColAttach ? (s.SortAscending ? " △" : " ▽") : "");
        if (_list.IsHandleCreated) _list.Invalidate();
    }

    private System.Windows.Forms.Timer? _saveDeferred;
    private void SaveLayoutDeferred()
    {
        _saveDeferred ??= new System.Windows.Forms.Timer { Interval = 800 };
        _saveDeferred.Stop();
        _saveDeferred.Tick -= SaveDeferredTick;
        _saveDeferred.Tick += SaveDeferredTick;
        _saveDeferred.Start();
    }
    private void SaveDeferredTick(object? s, EventArgs e) { _saveDeferred!.Stop(); SaveLayout(); }

    private void List_KeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Enter: TogglePreview(); break;
            case Keys.Delete: TrashSelected(); break;
            case Keys.Escape: HideList(); break;
            case Keys.F5: _app.CheckAll(); break;
            case Keys.Space:
                var sel = SelectedMails().ToList();
                if (sel.Count > 0) { _app.MarkRead(sel, !sel.All(m => m.IsRead)); _list.Invalidate(); }
                break;
            case Keys.A when e.Control:
                _list.BeginUpdate();
                foreach (ListViewItem i in _list.Items) i.Selected = true;
                _list.EndUpdate();
                break;
            case Keys.E when e.Control: OpenInEditor(); break;
            default: return;
        }
        e.Handled = e.SuppressKeyPress = true;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { HideList(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private string GetCellText(MailItem m, int col) => col switch
    {
        // 未読は太字で表すので、マークは 重要 (!) と 新着 (★) だけ
        0 => m.HighPriority ? "!" : m.IsNew ? "★" : "",
        1 => _app.FindAccount(m.AccountId)?.DisplayName ?? "",
        2 => m.FromDisplay(_app.Settings.TrimFrom),
        3 => string.IsNullOrEmpty(m.Subject) ? NoSubject : m.Subject,
        4 => FormatDate(m.Date),
        _ => "", // 添付・ゴミ箱はアイコンを描画する
    };

    private static string NoSubject => L.T("(件名なし)", "(no subject)");

    private Color GetItemColor(MailItem m, int col)
    {
        var c = _app.Settings.Colors;
        if (col == 1 && _app.FindAccount(m.AccountId) is { } a) return ColorUtil.Parse(a.Color, Color.Lime);
        if (m.FilterColor is { } fc) return fc; // フィルタの「特殊色表示」
        return col switch
        {
            2 => ColorUtil.Parse(c.From, Color.Yellow),
            4 => ColorUtil.Parse(c.Date, Color.LightGreen),
            _ => ColorUtil.Parse(c.Subject, Color.White),
        };
    }

    private static string FormatDate(DateTimeOffset d)
    {
        if (d == default) return "";
        var l = d.LocalDateTime;
        return l.Date == DateTime.Today ? l.ToString("HH:mm") : l.Year == DateTime.Today.Year ? l.ToString("MM/dd HH:mm") : l.ToString("yy/MM/dd HH:mm");
    }

    public void RefreshItems()
    {
        var selectedKeys = SelectedMails().Select(m => m.Key).ToHashSet();
        var focusedKey = (_list.FocusedItem?.Tag as MailItem)?.Key;
        var s = _app.Settings;

        IEnumerable<MailItem> items = _app.VisibleItems;
        Func<MailItem, IComparable> key = s.SortColumn switch
        {
            0 => m => (m.IsNew ? 0 : !m.IsRead ? 1 : 2),
            1 => m => GetCellText(m, 1),
            2 => m => m.FromDisplay(true),
            3 => m => m.Subject,
            ColAttach => m => m.HasAttachment ? 1 : 0,
            _ => m => m.Date,
        };
        var ordered = s.SortAscending ? items.OrderBy(key) : items.OrderByDescending(key);
        var list = (s.SortColumn == 4 ? ordered : ordered.ThenByDescending(m => m.Date)).ToList();

        _suppressSelect = true;
        try
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var m in list)
            {
                var lvi = new ListViewItem(GetCellText(m, 0)) { Tag = m };
                for (int c = 1; c < ColumnTitles.Length; c++) lvi.SubItems.Add(GetCellText(m, c));
                lvi.ToolTipText = $"{m.FromDisplay(false)}\n{m.Subject}\n{m.Date.LocalDateTime:yyyy/MM/dd HH:mm}";
                if (selectedKeys.Contains(m.Key)) lvi.Selected = true;
                _list.Items.Add(lvi);
                if (m.Key == focusedKey) lvi.Focused = true;
            }
            _list.EndUpdate();
        }
        finally { _suppressSelect = false; }
    }

    private void SelectFirstNew()
    {
        // 選択はしない (選択 = プレビューを開く操作なので)。新着が見える位置にスクロールし、
        // キーボード操作の起点としてフォーカスだけ置く
        var first = _list.Items.Cast<ListViewItem>().FirstOrDefault(i => ((MailItem)i.Tag!).IsNew);
        if (first == null) return;
        _suppressSelect = true;
        try
        {
            _list.SelectedItems.Clear();
            first.Focused = true;
            first.EnsureVisible();
        }
        finally { _suppressSelect = false; }
    }

    private IEnumerable<MailItem> SelectedMails() => _list.SelectedItems.Cast<ListViewItem>().Select(i => (MailItem)i.Tag!);

    private void SetRead(bool read)
    {
        _app.MarkRead(SelectedMails().ToList(), read);
        RefreshItems();
    }

    private void TrashSelected()
    {
        var sel = SelectedMails().ToList();
        if (sel.Count == 0) return;
        var nextIndex = _list.SelectedIndices.Cast<int>().Min();
        _app.Trash(sel);
        if (_list.Items.Count > 0)
        {
            var i = Math.Min(nextIndex, _list.Items.Count - 1);
            _list.Items[i].Selected = _list.Items[i].Focused = true;
            _list.Items[i].EnsureVisible();
        }
        else ClosePreview();
    }

    /// <summary>ゴミ箱アイコンのクリック: その 1 件を一覧から削除 (サーバには残る)</summary>
    private void TrashOne(MailItem m)
    {
        if (ReferenceEquals(m, _previewItem)) ClosePreview();
        _app.Trash(new[] { m });
        if (_list.Items.Count == 0) ClosePreview();
    }

    private void AddFromFilter()
    {
        var m = SelectedMails().FirstOrDefault();
        if (m == null || string.IsNullOrEmpty(m.FromAddress)) return;
        if (MessageBox.Show(this, L.T($"差出人 \"{m.FromAddress}\" のメールを表示しないフィルタを追加しますか？", $"Add a filter that hides mail from \"{m.FromAddress}\"?"), "LookMailAlt",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        var s = _app.Settings.Clone();
        s.Filters.Add(new MailFilter { Field = FilterField.From, Pattern = m.FromAddress, Action = FilterAction.Hide });
        _app.ApplySettings(s);
    }

    // ------------------------------------------------------------------ プレビュー

    private void BuildPreview()
    {
        _headerBox.Multiline = true;
        _headerBox.ReadOnly = true;
        _headerBox.BorderStyle = BorderStyle.None;
        _headerBox.Dock = DockStyle.Top;
        _headerBox.ScrollBars = ScrollBars.None;
        _headerBox.TabStop = false;

        _attachPanel.Dock = DockStyle.Top;
        _attachPanel.AutoSize = true;
        _attachPanel.WrapContents = true;
        _attachPanel.Padding = new Padding(4, 0, 4, 2);

        _body.Dock = DockStyle.Fill;
        _body.ReadOnly = true;
        _body.BorderStyle = BorderStyle.None;
        _body.DetectUrls = true;
        _body.WordWrap = true;
        _body.HideSelection = false;
        // LinkClicked はマウスを押した時点で来る。その場でダイアログを出すと、続くクリック処理で一覧が前面に戻って
        // ダイアログが後ろに隠れるので、クリックの処理が終わってから出す
        _body.LinkClicked += (_, e) => { var link = e.LinkText; BeginInvoke(() => OpenUrl(link)); };
        _body.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) { TrashSelected(); e.Handled = true; }
            else if (e.KeyCode == Keys.Tab) { _list.Focus(); e.Handled = e.SuppressKeyPress = true; }
        };

        _bodyMenu.Items.Add(L.T("コピー(&C)", "&Copy"), null, (_, _) => _body.Copy());
        _bodyMenu.Items.Add(L.T("すべて選択(&A)", "Select &all"), null, (_, _) => _body.SelectAll());
        _bodyMenu.Items.Add(L.T("選択した URL を開く(&U)...", "Open selected &URL..."), null, (_, _) => OpenUrl(_body.SelectedText.Trim()));
        _bodyMenu.Items.Add(new ToolStripSeparator());
        _bodyMenu.Items.Add(L.T("エディタで表示(&E)", "Open in &editor"), null, (_, _) => OpenInEditor());
        _bodyMenu.Opening += (_, _) =>
        {
            _bodyMenu.Items[0].Enabled = _body.SelectionLength > 0;
            _bodyMenu.Items[2].Enabled = SafeUrl.TryParse(_body.SelectedText) != null;
        };
        _body.ContextMenuStrip = _bodyMenu;

        var bodyHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 2, 2) };
        bodyHost.Controls.Add(_body);
        var line = new Label { Dock = DockStyle.Top, Height = 1, BackColor = SystemColors.ControlDark };

        _split.Panel2.Controls.Add(bodyHost);
        _split.Panel2.Controls.Add(_attachPanel);
        _split.Panel2.Controls.Add(line);
        _split.Panel2.Controls.Add(_headerBox);
        _split.Panel2.Padding = new Padding(4, 2, 0, 0);
    }

    /// <summary>Enter / ツールバー: プレビュー部の開閉 (設定は変えない)</summary>
    private void TogglePreview()
    {
        if (!_split.Panel2Collapsed) { ClosePreview(); return; }
        if (_list.SelectedItems.Count == 0) return;
        OpenPreview();
        _ = LoadPreviewAsync();
    }

    private bool _suppressSelect;   // プログラムからの選択変更中
    private bool _previewGrewUp;    // プレビューを開く時に上方向へ広げたか

    /// <summary>
    /// プレビュー部を開く。一覧部分の大きさはそのままで、ウィンドウをプレビューの高さ分だけ広げる
    /// (画面の下半分にある時は上へ、上半分にある時は下へ)。作業領域からははみ出さない。
    /// </summary>
    private void OpenPreview()
    {
        if (!_split.Panel2Collapsed) return;
        var listH = _split.Height;
        if (!Visible) { _split.Panel2Collapsed = false; ApplySplitter(); return; }

        var wa = Screen.FromControl(this).WorkingArea;
        var b = Bounds;
        var extra = (int)(Math.Max(60, _app.Settings.PreviewHeight) * CurrentScale) + _split.SplitterWidth;
        var newH = Math.Min(b.Height + extra, wa.Height);
        _previewGrewUp = b.Top + b.Height / 2 >= wa.Top + wa.Height / 2;
        var top = _previewGrewUp ? b.Bottom - newH : b.Top;
        top = Math.Clamp(top, wa.Top, Math.Max(wa.Top, wa.Bottom - newH));

        _split.Panel2Collapsed = false;
        Bounds = new Rectangle(b.X, top, b.Width, newH);
        try { _split.SplitterDistance = Math.Clamp(listH, 40, Math.Max(40, _split.Height - 60)); } catch { }
        if (!_animTimer.Enabled) _animTarget = Bounds;
    }

    /// <summary>プレビュー部を閉じ、ウィンドウを一覧だけの高さに戻す。</summary>
    private void ClosePreview()
    {
        if (_split.Panel2Collapsed) return;
        var part = _split.Panel2.Height + _split.SplitterWidth;
        _split.Panel2Collapsed = true;
        ClearPreview();
        if (!Visible) return;
        SaveLayoutPreviewHeight(part - _split.SplitterWidth);
        var b = Bounds;
        var newH = Math.Max(MinimumSize.Height, b.Height - part);
        Bounds = new Rectangle(b.X, _previewGrewUp ? b.Bottom - newH : b.Top, b.Width, newH);
        _previewGrewUp = false;
        if (!_animTimer.Enabled) _animTarget = Bounds;
        _list.Focus();
    }

    private void SaveLayoutPreviewHeight(int px)
    {
        if (px > 0) _app.Settings.PreviewHeight = (int)(px / CurrentScale);
    }

    private void ClearPreview()
    {
        _previewItem = null;
        _previewMessage = null;
        _headerBox.Text = "";
        _body.Text = "";
        _attachPanel.Controls.Clear();
    }

    private async Task LoadPreviewAsync()
    {
        var item = (_list.FocusedItem?.Selected == true ? _list.FocusedItem : _list.SelectedItems.Cast<ListViewItem>().FirstOrDefault())?.Tag as MailItem;
        if (item == null) { ClearPreview(); return; }
        if (ReferenceEquals(item, _previewItem) && _previewMessage != null) return;

        var version = ++_previewVersion;
        _previewItem = item;
        _previewMessage = null;
        SetHeaderText(L.T("差出人: ", "From: ") + item.FromDisplay(false) + "\r\n" + L.T("宛先: ", "To: ") + item.To + "\r\n"
            + L.T("日時: ", "Date: ") + L.Date(item.Date.LocalDateTime, "yyyy/MM/dd (ddd) HH:mm:ss") + "\r\n" + L.T("件名: ", "Subject: ") + item.Subject);
        _attachPanel.Controls.Clear();
        _body.Text = L.T("読み込み中...", "Loading...");

        try
        {
            var msg = await _app.GetMessageAsync(item);
            if (version != _previewVersion) return;
            _previewMessage = msg;
            _body.Text = GetBodyText(msg);
            _body.SelectionStart = 0;
            _body.ScrollToCaret();
            var attachments = AttachmentRule.Find(msg);
            ShowAttachments(attachments);
            // 一覧の添付マークはヘッダからの推定なので、本文の中身で正す
            if (_app.SetHasAttachment(item, attachments.Count > 0)) _list.Invalidate();
            if (!item.IsRead || item.IsNew)
            {
                _app.MarkRead(new[] { item }, true);
                _list.Invalidate();
            }
        }
        catch (Exception ex)
        {
            if (version != _previewVersion) return;
            _body.Text = L.T("本文を取得できませんでした: ", "Could not retrieve the message: ") + MailChecker.Describe(ex);
            Log.Write("preview failed: " + ex);
        }
    }

    private void SetHeaderText(string text)
    {
        _headerBox.Text = text;
        var lines = text.Split('\n').Length;
        _headerBox.Height = TextRenderer.MeasureText("Ag", _headerBox.Font).Height * lines + 4;
    }

    private void ShowAttachments(IEnumerable<MimeEntity> attachments)
    {
        _attachPanel.Controls.Clear();
        foreach (var att in attachments)
        {
            var name = att is MimePart mp ? mp.FileName : att is MessagePart msgp ? (msgp.Message?.Subject ?? "message") + ".eml" : "attachment";
            name = string.IsNullOrWhiteSpace(name) ? "attachment" : name;
            var link = new LinkLabel
            {
                Text = L.T("[添付] ", "[Attachment] ") + name,
                AutoSize = true,
                LinkColor = _body.ForeColor,
                ActiveLinkColor = Color.Orange,
                Margin = new Padding(0, 2, 12, 2),
            };
            var entity = att;
            var fileName = name;
            link.LinkClicked += (_, _) => SaveAttachment(entity, fileName);
            _attachPanel.Controls.Add(link);
        }
    }

    private void SaveAttachment(MimeEntity entity, string fileName)
    {
        using var dlg = new SaveFileDialog { FileName = SanitizeFileName(fileName), Title = L.T("添付ファイルの保存", "Save attachment") };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            using var fs = File.Create(dlg.FileName);
            if (entity is MimePart part) part.Content.DecodeTo(fs);
            else if (entity is MessagePart mp) mp.Message.WriteTo(fs);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L.T("保存に失敗しました。\n", "Could not save the file.\n") + ex.Message, "LookMailAlt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>プレビュー・エディタ表示の本文 (HTML をテキスト化した時は先頭に注釈)</summary>
    public static string GetBodyText(MimeMessage msg) => HtmlText.BodyForDisplay(msg.TextBody, msg.HtmlBody);

    /// <summary>「エディタで表示」の一時ファイルの置き場所</summary>
    public static string EditorTempDir => Path.Combine(Path.GetTempPath(), "LookMailAlt");

    /// <summary>
    /// 「エディタで表示」で書き出した本文の一時ファイルを消す (起動時と終了時)。
    /// エディタで開いたままのものなど、消せないファイルは次回に回す。
    /// </summary>
    public static void CleanEditorTemp()
    {
        try
        {
            var dir = EditorTempDir;
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir, "*.txt"))
                try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch (Exception ex) { Log.Write("temp cleanup: " + ex.Message); }
    }

    /// <summary>
    /// 本文の URL: すぐには開かず、確認ダイアログ (UrlDialog) で「開く / URL をコピー / キャンセル」を選んでもらう。
    /// 既定ボタンはコピー (Enter で開かない)。接続先のホスト名と注意書き (国際化ドメイン、@ 付き、http) を見せる。
    /// </summary>
    private void OpenUrl(string url)
    {
        var u = SafeUrl.TryParse(url);
        if (u == null) return;

        using var d = new UrlDialog(u);
        d.ShowDialog(this);
        if (d.Result == UrlDialog.Choice.Open)
        {
            try { Process.Start(new ProcessStartInfo(u.Url) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Write("open url failed: " + ex.Message); }
        }
        else if (d.Result == UrlDialog.Choice.Copy)
        {
            try { Clipboard.SetText(u.CopyText); }
            catch (Exception ex) { Log.Write("copy url failed: " + ex.Message); }
        }
    }

    private async void OpenInEditor()
    {
        var item = SelectedMails().FirstOrDefault();
        if (item == null) return;
        try
        {
            var msg = ReferenceEquals(item, _previewItem) && _previewMessage != null ? _previewMessage : await _app.GetMessageAsync(item);
            var dir = EditorTempDir;
            Directory.CreateDirectory(dir);
            var name = SanitizeFileName(string.IsNullOrWhiteSpace(item.Subject) ? "no_subject" : item.Subject);
            if (name.Length > 60) name = name[..60];
            var path = Path.Combine(dir, name + ".txt");

            var sb = new StringBuilder();
            sb.AppendLine("From: " + item.FromDisplay(false));
            sb.AppendLine("To: " + item.To);
            sb.AppendLine("Date: " + item.Date.LocalDateTime.ToString("yyyy/MM/dd HH:mm:ss"));
            sb.AppendLine("Subject: " + item.Subject);
            sb.AppendLine();
            sb.Append(GetBodyText(msg));
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));

            var editor = _app.Settings.EditorPath;
            // 既定はメモ帳をフルパスで起動 (名前だけだと exe と同じフォルダの notepad.exe が優先されるため)
            if (string.IsNullOrWhiteSpace(editor)) editor = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            Process.Start(new ProcessStartInfo(editor) { ArgumentList = { path }, UseShellExecute = false });

            _app.MarkRead(new[] { item }, true);
            _list.Invalidate();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, L.T("エディタで開けませんでした。\n", "Could not open the editor.\n") + MailChecker.Describe(ex), "LookMailAlt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }

}

/// <summary>ちらつき防止 + 配色のためのオーナードロー ListView。</summary>
internal sealed class MailListView : ListView
{
    public Func<MailItem, int, string>? ItemTextProvider { get; set; }
    public Func<MailItem, int, Color>? ItemColorProvider { get; set; }
    public Color SelectionColor { get; set; } = Color.Gray;

    public MailListView()
    {
        DoubleBuffered = true;
        OwnerDraw = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    /// <summary>ゴミ箱列のクリック (選択・プレビューは変えない)</summary>
    public event EventHandler<MailItem>? TrashClicked;

    // Segoe MDL2 Assets (Windows 10/11 標準) のアイコン
    private const string GlyphAttach = "", GlyphPage = "", GlyphTrash = "";
    private Font? _iconFont;
    private Font IconFont => _iconFont ??= new Font("Segoe MDL2 Assets", Math.Max(7f, Font.Size * 0.85f));

    private void DrawGlyph(Graphics g, string glyph, Rectangle r, Color c) =>
        TextRenderer.DrawText(g, glyph, IconFont, r, c,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

    protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
    {
        if (e.ColumnIndex is ListForm.ColAttach or ListForm.ColTrash)
        {
            e.DrawBackground();
            DrawGlyph(e.Graphics, e.ColumnIndex == ListForm.ColAttach ? GlyphPage : GlyphTrash, e.Bounds, SystemColors.ControlText);
            return;
        }
        e.DrawDefault = true;
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONDBLCLK = 0x0203;
        if ((m.Msg == WM_LBUTTONDOWN || m.Msg == WM_LBUTTONDBLCLK) && View == View.Details)
        {
            var lp = (int)(long)m.LParam;
            var pt = new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
            var hit = HitTest(pt);
            if (hit.Item?.Tag is MailItem mail && hit.SubItem != null && hit.Item.SubItems.IndexOf(hit.SubItem) == ListForm.ColTrash)
            {
                if (m.Msg == WM_LBUTTONDOWN) TrashClicked?.Invoke(this, mail);
                return; // 選択を変えない (= プレビューを開かない)
            }
        }
        base.WndProc(ref m);
    }

    protected override void OnDrawItem(DrawListViewItemEventArgs e)
    {
        if (View != View.Details) e.DrawDefault = true;
    }

    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
    {
        if (e.Item?.Tag is not MailItem m || e.SubItem == null) { e.DrawDefault = true; return; }
        var selected = e.Item.Selected;
        // フィルタの「特殊色表示」で背景色が指定されていれば行の背景に使う
        using (var bg = new SolidBrush(selected ? SelectionColor : m.FilterBackColor ?? BackColor)) e.Graphics.FillRectangle(bg, e.Bounds);

        var fore = ItemColorProvider?.Invoke(m, e.ColumnIndex) ?? ForeColor;
        var rect = Rectangle.Inflate(e.Bounds, -3, 0);
        // NoPrefix: 件名の '&' が消える LookMail の不具合対策
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        if (e.ColumnIndex == ListForm.ColAttach) { if (m.HasAttachment) DrawGlyph(e.Graphics, GlyphAttach, e.Bounds, fore); }
        else if (e.ColumnIndex == ListForm.ColTrash) DrawGlyph(e.Graphics, GlyphTrash, e.Bounds, fore);
        else
        {
            if (e.ColumnIndex == 0) flags |= TextFormatFlags.HorizontalCenter;
            // 未読は太字
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, m.IsRead ? Font : BoldFont, rect, fore, flags);
        }

        if (GridHorizontal || GridVertical)
        {
            var lc = Color.FromArgb((BackColor.R * 2 + fore.R) / 3, (BackColor.G * 2 + fore.G) / 3, (BackColor.B * 2 + fore.B) / 3);
            using var pen = new Pen(Color.FromArgb(160, lc));
            if (GridHorizontal) e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            if (GridVertical) e.Graphics.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom);
        }
    }

    public bool GridHorizontal { get; set; }
    public bool GridVertical { get; set; }

    private Font? _boldFont;
    private Font BoldFont => _boldFont ??= new Font(Font, FontStyle.Bold);

    protected override void OnFontChanged(EventArgs e)
    {
        _boldFont?.Dispose();
        _boldFont = null;
        _iconFont?.Dispose();
        _iconFont = null;
        base.OnFontChanged(e);
    }
}

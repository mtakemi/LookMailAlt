using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace LookMailAlt;

internal static partial class Native
{
    public const int WM_HOTKEY = 0x0312;
    public const int MOD_NOREPEAT = 0x4000;
    public const int WS_EX_TOPMOST = 0x00000008;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040;
    public const int SW_SHOWNOACTIVATE = 4;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(IntPtr hWnd, int id);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(IntPtr hIcon);

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);

    /// <summary>2 つ目の起動から常駐中の LookMailAlt への依頼 (wParam: 0 = 一覧表示, 1 = 設定画面)</summary>
    public static readonly uint WM_LOOKMAIL_ACTIVATE = RegisterWindowMessage("LookMailAlt.Activate");

    public static void SignalRunningInstance(int request)
    {
        AllowSetForegroundWindow(-1); // ASFW_ANY: 常駐側が前面に出られるように
        PostMessage(new IntPtr(0xFFFF), WM_LOOKMAIL_ACTIVATE, request, IntPtr.Zero); // HWND_BROADCAST
    }

    [LibraryImport("user32.dll")]
    public static partial uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    /// <summary>前面のウィンドウが自プロセス (設定画面・保存ダイアログ・メッセージボックス等) か</summary>
    public static bool ForegroundIsOwnProcess()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return false;
        GetWindowThreadProcessId(h, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromPoint(POINT pt, uint flags);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    /// <summary>指定スクリーンの実効 DPI 倍率 (1.0 = 96dpi)。</summary>
    public static float ScaleOf(Screen screen)
    {
        try
        {
            var c = new POINT { X = screen.Bounds.Left + screen.Bounds.Width / 2, Y = screen.Bounds.Top + screen.Bounds.Height / 2 };
            var mon = MonitorFromPoint(c, 2 /* MONITOR_DEFAULTTONEAREST */);
            if (GetDpiForMonitor(mon, 0 /* MDT_EFFECTIVE_DPI */, out var dx, out _) == 0 && dx > 0) return dx / 96f;
        }
        catch { }
        return 1f;
    }

    // ---- モニタのデバイスパス (QueryDisplayConfig) ----

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathSourceInfo { public LUID AdapterId; public uint Id, ModeInfoIdx, StatusFlags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathTargetInfo
    {
        public LUID AdapterId;
        public uint Id, ModeInfoIdx, OutputTechnology, Rotation, Scaling, RefreshNum, RefreshDen, ScanLineOrdering;
        public int TargetAvailable;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo { public PathSourceInfo Source; public PathTargetInfo Target; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader { public uint Type, Size; public LUID AdapterId; public uint Id; }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct SourceDeviceName { public DeviceInfoHeader Header; public fixed char ViewGdiDeviceName[32]; }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct TargetDeviceName
    {
        public DeviceInfoHeader Header;
        public uint Flags, OutputTechnology;
        public ushort EdidManufactureId, EdidProductCodeId;
        public uint ConnectorInstance;
        public fixed char MonitorFriendlyDeviceName[64];
        public fixed char MonitorDevicePath[128];
    }

    private const int ModeInfoSize = 64; // DISPLAYCONFIG_MODE_INFO (中身は使わない)

    [LibraryImport("user32.dll")]
    private static partial int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);

    [LibraryImport("user32.dll")]
    private static unsafe partial int QueryDisplayConfig(uint flags, ref uint numPaths, PathInfo* paths, ref uint numModes, byte* modes, IntPtr topologyId);

    [LibraryImport("user32.dll")]
    private static unsafe partial int DisplayConfigGetDeviceInfo(DeviceInfoHeader* packet);

    /// <summary>
    /// \\.\DISPLAYn → (モニタのデバイスパス, モニタ名)。デバイスパスは機種と接続ポートを含むので、
    /// 入力切替などで DISPLAYn の番号が振り直されても同じ物理モニタを指す。取れなければ空の辞書。
    /// </summary>
    public static unsafe Dictionary<string, (string Path, string Name)> MonitorIds()
    {
        var result = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            const uint QDC_ONLY_ACTIVE_PATHS = 2;
            const int ERROR_INSUFFICIENT_BUFFER = 122;
            PathInfo[] paths;
            uint np;
            for (int retry = 0; ; retry++)
            {
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out np, out var nm) != 0) return result;
                paths = new PathInfo[Math.Max(1, np)];
                var modes = new byte[Math.Max(1, nm) * ModeInfoSize];
                int rc;
                fixed (PathInfo* pp = paths)
                fixed (byte* mp = modes)
                    rc = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, pp, ref nm, mp, IntPtr.Zero);
                if (rc == 0) break;
                if (rc != ERROR_INSUFFICIENT_BUFFER || retry >= 3) return result;
            }
            for (int i = 0; i < np; i++)
            {
                var src = new SourceDeviceName();
                src.Header = new DeviceInfoHeader { Type = 1 /* GET_SOURCE_NAME */, Size = (uint)sizeof(SourceDeviceName), AdapterId = paths[i].Source.AdapterId, Id = paths[i].Source.Id };
                if (DisplayConfigGetDeviceInfo(&src.Header) != 0) continue;
                var gdi = new string(src.ViewGdiDeviceName);
                if (gdi.Length == 0 || result.ContainsKey(gdi)) continue; // 複製表示は最初の 1 台

                var tgt = new TargetDeviceName();
                tgt.Header = new DeviceInfoHeader { Type = 2 /* GET_TARGET_NAME */, Size = (uint)sizeof(TargetDeviceName), AdapterId = paths[i].Target.AdapterId, Id = paths[i].Target.Id };
                if (DisplayConfigGetDeviceInfo(&tgt.Header) != 0) continue;
                result[gdi] = (new string(tgt.MonitorDevicePath), new string(tgt.MonitorFriendlyDeviceName));
            }
        }
        catch (Exception ex) { Log.Write("QueryDisplayConfig failed: " + ex.Message); }
        return result;
    }
}

/// <summary>接続中のモニタ (Screen + デバイスパス) と、「表示ディスプレイ」の保存値からの Screen の解決</summary>
internal static class Displays
{
    /// <summary>番号付けの順 (左から右) に並べた接続中のモニタ。設定画面の「ディスプレイ n」とホットキーの数字はこの順</summary>
    public static List<MonitorInfo> Current()
    {
        var ids = Native.MonitorIds();
        return DisplayRule.Ordered(Screen.AllScreens.Select(sc =>
        {
            ids.TryGetValue(sc.DeviceName, out var v);
            return new MonitorInfo(sc.DeviceName, v.Path ?? "", v.Name ?? "", sc.Bounds, sc.Primary);
        }));
    }

    /// <summary>保存値に当たる Screen。自動、または接続されていない場合は null</summary>
    public static Screen? Find(string? setting)
    {
        if (string.IsNullOrEmpty(setting)) return null;
        if (setting == DisplayRule.Primary) return Screen.PrimaryScreen;
        var m = DisplayRule.Resolve(setting, Current());
        return m == null ? null : Screen.AllScreens.FirstOrDefault(sc => sc.DeviceName.Equals(m.DeviceName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>画面に出す名前 (例: "DELL U2723QE 3840x2160")</summary>
    public static string Label(MonitorInfo m) =>
        (m.FriendlyName.Length > 0 ? m.FriendlyName + " " : "") + $"{m.Bounds.Width}x{m.Bounds.Height}";
}

/// <summary>グローバルホットキー受信用の不可視ウィンドウ。</summary>
internal sealed class HotKeyWindow : NativeWindow, IDisposable
{
    private const int Id = 0x4C4D; // 'LM'
    /// <summary>修飾キー + 1〜9 (ディスプレイ指定) の ID は Id + 1 〜 Id + 9</summary>
    private const int MaxDigit = 9;
    private bool _registered;
    private readonly List<int> _digitIds = [];
    public event EventHandler? Pressed;
    /// <summary>修飾キー + 数字 (1〜9) が押された</summary>
    public event EventHandler<int>? DigitPressed;
    /// <summary>2 つ目の LookMailAlt.exe の起動 (0 = 一覧表示, 1 = 設定画面)</summary>
    public event EventHandler<int>? ActivateRequested;

    public HotKeyWindow() => CreateHandle(new CreateParams());

    /// <summary>
    /// 一覧表示のホットキーと、ディスプレイ指定 (displayModifiers + 1〜9) を登録する。
    /// 戻り値は一覧表示のホットキーを登録できたか。数字キーは Ctrl か Alt を含まない修飾キーでは登録しない (普通の入力を奪うため)。
    /// 数字キーの登録失敗 (他のアプリが使用中) はログだけ残す。
    /// </summary>
    public bool Register(int modifiers, int key, int displayModifiers)
    {
        Unregister();
        if (AppSettings.IsUsableDisplayModifiers(displayModifiers))
        {
            for (int n = 1; n <= MaxDigit; n++)
            {
                var digitKey = (int)Keys.D0 + n;
                if (digitKey == key && displayModifiers == modifiers) continue; // 一覧表示のホットキーを優先
                if (Native.RegisterHotKey(Handle, Id + n, displayModifiers | Native.MOD_NOREPEAT, digitKey)) _digitIds.Add(Id + n);
                else Log.Write($"hotkey {Format(displayModifiers, digitKey)} could not be registered");
            }
        }
        if (key == 0) return true;
        _registered = Native.RegisterHotKey(Handle, Id, modifiers | Native.MOD_NOREPEAT, key);
        return _registered;
    }

    public void Unregister()
    {
        if (_registered) Native.UnregisterHotKey(Handle, Id);
        _registered = false;
        foreach (var id in _digitIds) Native.UnregisterHotKey(Handle, id);
        _digitIds.Clear();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY && (int)m.WParam == Id) Pressed?.Invoke(this, EventArgs.Empty);
        else if (m.Msg == Native.WM_HOTKEY && (int)m.WParam > Id && (int)m.WParam <= Id + MaxDigit) DigitPressed?.Invoke(this, (int)m.WParam - Id);
        else if (m.Msg == (int)Native.WM_LOOKMAIL_ACTIVATE) ActivateRequested?.Invoke(this, (int)m.WParam);
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Unregister();
        DestroyHandle();
    }

    public static string Format(int modifiers, int key)
    {
        if (key == 0) return L.T("(なし)", "(none)");
        var parts = new List<string>();
        if ((modifiers & 0x0002) != 0) parts.Add("Ctrl");
        if ((modifiers & 0x0004) != 0) parts.Add("Shift");
        if ((modifiers & 0x0001) != 0) parts.Add("Alt");
        if ((modifiers & 0x0008) != 0) parts.Add("Win");
        parts.Add((Keys)key switch
        {
            Keys.IMENonconvert => L.T("無変換", "Muhenkan"),
            Keys.IMEConvert => L.T("変換", "Henkan"),
            Keys.KanaMode => L.T("カタカナひらがな", "Kana"),
            var k => k.ToString(),
        });
        return string.Join(" + ", parts);
    }
}

public enum TrayState { Idle, Checking1, Checking2, NewMail, Error }

/// <summary>
/// トレイアイコン。exe と同じ場所の icons フォルダに .ico があればそれを使い (LookMail の「ユーザ指定トレイアイコン」相当)、
/// 無ければコードで描画する (DPI に合わせたサイズ)。読み込みは起動時のキャッシュなので、差し替えは再起動で反映。
/// </summary>
internal static class IconFactory
{
    private static readonly Dictionary<(TrayState, int), Icon> Cache = new();

    /// <summary>ユーザ指定アイコンの置き場所 (exe と同じ場所の icons。書き込めない場所なら設定と同じ場所の icons も見る)</summary>
    public static IEnumerable<string> IconDirs =>
        new[] { Path.Combine(AppContext.BaseDirectory, "icons"), Path.Combine(Store.DataDir, "icons") }
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>設定画面から開くフォルダ (無ければ作る)</summary>
    public static string PrimaryIconDir => Path.Combine(Store.DataDir, "icons");

    private static string[] FileNames(TrayState state) => state switch
    {
        TrayState.NewMail => new[] { "new.ico" },
        TrayState.Error => new[] { "error.ico" },
        TrayState.Checking1 => new[] { "check1.ico" },
        TrayState.Checking2 => new[] { "check2.ico", "check1.ico" }, // 2 コマ目が無ければ 1 コマ目
        _ => new[] { "idle.ico" },
    };

    private static Icon? LoadCustom(TrayState state, int size)
    {
        foreach (var dir in IconDirs)
            foreach (var name in FileNames(state))
            {
                var path = Path.Combine(dir, name);
                if (!File.Exists(path)) continue;
                try
                {
                    // 複数サイズを含む .ico から、要求サイズに最も合うものを選ぶ
                    using var src = new Icon(path, size, size);
                    if (src.Width == size) return (Icon)src.Clone();
                    using var bmp = new Bitmap(size, size);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawIcon(src, new Rectangle(0, 0, size, size));
                    }
                    var h = bmp.GetHicon();
                    var icon = (Icon)Icon.FromHandle(h).Clone();
                    Native.DestroyIcon(h);
                    return icon;
                }
                catch (Exception ex) { Log.Write($"icon load failed: {path}: {ex.Message}"); }
            }
        return null;
    }

    public static Icon Get(TrayState state, int size)
    {
        if (Cache.TryGetValue((state, size), out var ic)) return ic;
        var custom = LoadCustom(state, size);
        if (custom != null) return Cache[(state, size)] = custom;
        using var bmp = Draw(state, size);
        var h = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(h).Clone();
        Native.DestroyIcon(h);
        Cache[(state, size)] = icon;
        return icon;
    }

    public static Bitmap Draw(TrayState state, int size)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        var (body, flap) = state switch
        {
            TrayState.NewMail => (Color.FromArgb(255, 214, 0), Color.FromArgb(200, 140, 0)),
            TrayState.Checking1 => (Color.FromArgb(120, 190, 255), Color.FromArgb(30, 110, 210)),
            TrayState.Checking2 => (Color.FromArgb(200, 230, 255), Color.FromArgb(70, 150, 240)),
            TrayState.Error => (Color.FromArgb(200, 200, 200), Color.FromArgb(120, 120, 120)),
            _ => (Color.FromArgb(235, 235, 235), Color.FromArgb(110, 110, 110)),
        };

        float s = size;
        var rect = new RectangleF(s * 0.06f, s * 0.22f, s * 0.88f, s * 0.60f);
        using (var b = new SolidBrush(body)) g.FillRectangle(b, rect);
        using (var p = new Pen(flap, Math.Max(1f, s / 16f)))
        {
            g.DrawRectangle(p, rect.X, rect.Y, rect.Width, rect.Height);
            g.DrawLines(p, new[]
            {
                new PointF(rect.Left, rect.Top), new PointF(rect.Left + rect.Width / 2, rect.Top + rect.Height * 0.55f), new PointF(rect.Right, rect.Top),
            });
        }

        if (state == TrayState.NewMail)
        {
            var d = s * 0.42f;
            using var red = new SolidBrush(Color.FromArgb(230, 30, 30));
            g.FillEllipse(red, s - d - 0.5f, 0.5f, d, d);
        }
        else if (state == TrayState.Error)
        {
            using var p = new Pen(Color.FromArgb(220, 20, 20), Math.Max(1.5f, s / 8f));
            g.DrawLine(p, s * 0.55f, s * 0.05f, s * 0.95f, s * 0.45f);
            g.DrawLine(p, s * 0.95f, s * 0.05f, s * 0.55f, s * 0.45f);
        }
        return bmp;
    }
}

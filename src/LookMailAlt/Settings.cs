using System.Text.Json;
using System.Text.Json.Serialization;

namespace LookMailAlt;

public enum MailProtocol { Pop3, Imap }
public enum SecurityMode { None, SslOnConnect, StartTls, Auto }
/// <summary>認証方法。Microsoft = Outlook.com / Microsoft 365、Google = Gmail のサインイン (OAuth2, XOAUTH2)</summary>
public enum AuthMethod { Password, Microsoft, Google }
public enum PopupPosition { BottomRight, BottomLeft, TopRight, TopLeft, Center, Remember }
public enum ShowEffect { None, Fade, Slide, Roll }
public enum ShowDirection { Horizontal, Vertical }
public enum FilterField { Subject, From, To, Header, AnyHeader }
/// <summary>LookMail の表示属性。Hide = SPAM扱い (一覧にも出さない), Silent = 非表示扱い (通知しないが一覧には出す), Color = 特殊色表示</summary>
public enum FilterAction { Hide, Color, Silent }

public sealed class Account
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    // 新規アカウントの既定は IMAP (SSL/TLS 993)。LookMail の INI から取り込んだアカウントは POP3
    public MailProtocol Protocol { get; set; } = MailProtocol.Imap;
    public string Host { get; set; } = "";
    public int Port { get; set; } = 993;
    public SecurityMode Security { get; set; } = SecurityMode.SslOnConnect;
    public string User { get; set; } = "";
    public AuthMethod Auth { get; set; } = AuthMethod.Password;
    /// <summary>DPAPI (CurrentUser) protected, base64.</summary>
    public string ProtectedPassword { get; set; } = "";
    /// <summary>Google のサインイン用。利用者が Google Cloud で作った「デスクトップ アプリ」のクライアント ID</summary>
    public string OAuthClientId { get; set; } = "";
    /// <summary>同じくクライアント シークレット。DPAPI (CurrentUser) protected, base64.</summary>
    public string ProtectedOAuthClientSecret { get; set; } = "";
    /// <summary>Google のリフレッシュトークン。DPAPI (CurrentUser) protected, base64. (Microsoft のトークンは MSAL のキャッシュにある)</summary>
    public string ProtectedOAuthRefreshToken { get; set; } = "";
    public bool UseApop { get; set; }
    public bool AcceptInvalidCertificate { get; set; }
    public int IntervalMinutes { get; set; } = 10;
    public string Folder { get; set; } = "INBOX";
    /// <summary>一覧に出す最大件数 (POP3 / IMAP 共通。新しい方から)</summary>
    public int MaxMessages { get; set; } = 200;
    public string Color { get; set; } = "#00CA00";
    /// <summary>初回チェック済みか。初回にサーバにあったメールは既読扱いにして新着通知しない</summary>
    public bool BaselineDone { get; set; }
    /// <summary>
    /// 最後にチェックに成功した時刻 (チェック開始時刻)。一覧を保存しない設定で再起動した後の最初のチェックで、
    /// これより新しい日付のメールだけを新着にする (止まっていた間に届いたメールを通知するため)。終了時に設定と一緒に保存。
    /// </summary>
    public DateTimeOffset? LastCheckedUtc { get; set; }

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"{User}@{Host}" : Name;

    public static int DefaultPort(MailProtocol p, SecurityMode s) => (p, s) switch
    {
        (MailProtocol.Pop3, SecurityMode.SslOnConnect) => 995,
        (MailProtocol.Pop3, _) => 110,
        (MailProtocol.Imap, SecurityMode.SslOnConnect) => 993,
        _ => 143,
    };
}

public sealed class ColorSettings
{
    // LookMail と同じく列ごとの文字色 (新着/未読は ★●マークと太字で表す)
    public string Background { get; set; } = "#000000";
    public string From { get; set; } = "#FFFF00";
    public string Subject { get; set; } = "#FFFFFF";
    public string Date { get; set; } = "#98FB98";
    public string Selection { get; set; } = "#7F7F7F";
    public string PreviewText { get; set; } = "#FFFFFF";
    public string PreviewBackground { get; set; } = "#000000";
}

public sealed class MailFilter
{
    public bool Enabled { get; set; } = true;
    public FilterField Field { get; set; } = FilterField.From;
    public string HeaderName { get; set; } = "";
    public string Pattern { get; set; } = "";
    public bool UseRegex { get; set; }
    /// <summary>true = matches when the pattern is NOT found.</summary>
    public bool Negate { get; set; }
    public FilterAction Action { get; set; } = FilterAction.Hide;
    /// <summary>特殊色表示の文字色</summary>
    public string Color { get; set; } = "#FF0000";
    /// <summary>特殊色表示の行の背景色 ("" = 背景は変えない)。LookMail は行の背景にも色が付いていた</summary>
    public string BackColor { get; set; } = "#FFD0DC";

    public string Describe()
    {
        var target = Field switch
        {
            FilterField.Subject => L.T("件名", "Subject"),
            FilterField.From => L.T("差出人", "From"),
            FilterField.To => L.T("宛先", "To"),
            FilterField.Header => L.T($"ヘッダ[{HeaderName}]", $"Header[{HeaderName}]"),
            _ => L.T("全ヘッダ", "All headers"),
        };
        var act = Action switch
        {
            FilterAction.Hide => L.T("SPAM扱い", "Treat as spam"),
            FilterAction.Color => L.T("特殊色表示", "Highlight"),
            _ => L.T("非表示扱い", "Silent"),
        };
        return L.T(
            $"{target} に \"{Pattern}\" が{(Negate ? "ない時" : "ある時")}{(UseRegex ? " (正規表現)" : "")} → {act}",
            $"{target} {(Negate ? "does not contain" : "contains")} \"{Pattern}\"{(UseRegex ? " (regex)" : "")} → {act}");
    }
}

public sealed class AppSettings
{
    public List<Account> Accounts { get; set; } = new();
    public ColorSettings Colors { get; set; } = new();
    public List<MailFilter> Filters { get; set; } = new();

    /// <summary>画面の言語。"ja" = 日本語 (既定) / "en" = English。変更は再起動で反映</summary>
    public string Language { get; set; } = L.Japanese;

    // 表示
    public string FontName { get; set; } = "Yu Gothic UI";
    public float FontSize { get; set; } = 10f;
    public string PreviewFontName { get; set; } = "BIZ UDGothic";
    public float PreviewFontSize { get; set; } = 10f;
    public PopupPosition Position { get; set; } = PopupPosition.BottomRight;
    /// <summary>一覧を出すディスプレイ。"" = 自動 (新着はメイン、操作時はマウスのあるディスプレイ)、"primary" = メイン、それ以外はモニタの指定 (形式は DisplayRule。以前の形式の Screen.DeviceName も読める)</summary>
    public string Display { get; set; } = "";
    /// <summary>LookMail の「表示方法」(スライド/ロール/フェイド)</summary>
    public ShowEffect Effect { get; set; } = ShowEffect.Slide;
    /// <summary>LookMail の「表示方向」(左右/上下)</summary>
    public ShowDirection Direction { get; set; } = ShowDirection.Vertical;
    /// <summary>LookMail の「描画時」(アニメーション時間 msec)</summary>
    public int AnimationMs { get; set; } = 400;
    public bool GridHorizontal { get; set; } = true;
    public bool GridVertical { get; set; }
    public bool AutoClose { get; set; } = true;
    public int AutoCloseSeconds { get; set; } = 10;
    public bool ShowColumnHeader { get; set; } = true;
    public bool TrimFrom { get; set; } = true;
    public bool ShowPreview { get; set; } = true;
    public bool ShowTooltips { get; set; } = true;
    public int SortColumn { get; set; } = 4;
    public bool SortAscending { get; set; }

    // ウィンドウ (論理ピクセル = 96dpi 換算)
    public int WindowWidth { get; set; } = 720;
    public int WindowHeight { get; set; } = 420;
    public int WindowX { get; set; } = int.MinValue;
    public int WindowY { get; set; } = int.MinValue;
    public int PreviewHeight { get; set; } = 200;
    public List<int> ColumnWidths { get; set; } = new();

    // その他
    public string EditorPath { get; set; } = "";
    public string MailerPath { get; set; } = "";
    public bool PlaySound { get; set; }
    public string SoundFile { get; set; } = @"C:\Windows\Media\Windows Notify Email.wav";
    // 既定は Ctrl+Shift+Alt+M (JIS 以外のキーボードにもあるキー)
    public int HotKeyModifiers { get; set; } = 0x0002 | 0x0004 | 0x0001; // Ctrl+Shift+Alt
    public int HotKeyKey { get; set; } = 0x4D; // Keys.M (テスト用に WinForms に依存させない)
    /// <summary>
    /// ディスプレイ指定 (修飾キー + 1〜9) の修飾キー (MOD_ALT=1, MOD_CONTROL=2, MOD_SHIFT=4)。
    /// Ctrl か Alt を含まない時 (0 = すべてオフを含む) は無効 (Shift + 数字は記号の入力を奪うため)。
    /// </summary>
    public int DisplayHotKeyModifiers { get; set; } = 0x0002 | 0x0004 | 0x0001; // Ctrl+Shift+Alt

    /// <summary>ディスプレイ指定の数字キーを登録してよい修飾キーか (Ctrl か Alt を含む)</summary>
    public static bool IsUsableDisplayModifiers(int modifiers) => (modifiers & (0x0002 | 0x0001)) != 0;
    public bool CheckOnStartup { get; set; } = true;
    public bool ServerSync { get; set; } = true;
    public bool SkipWhenOffline { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 60;
    public bool EnableLog { get; set; }

    /// <summary>
    /// 取得したメールの一覧 (既読・ゴミ箱の状態を含む) を LookMailAlt.state.json に保存するか。
    /// 既定はオフ = メモリだけに持つ (LookMail と同じ。再起動すると既読・ゴミ箱は元に戻り、一覧はサーバから取り直す)。
    /// </summary>
    public bool SaveMailState { get; set; }

    public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, Store.JsonOptions), Store.JsonOptions)!;
}

public static class Store
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static string? _dataDir;

    /// <summary>exe と同じ場所に書き込めればそこ (ポータブル)、だめなら %APPDATA%\LookMailAlt。</summary>
    public static string DataDir
    {
        get
        {
            if (_dataDir != null) return _dataDir;
            var exeDir = AppContext.BaseDirectory;
            try
            {
                var probe = Path.Combine(exeDir, ".lookmail_write_test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                _dataDir = exeDir;
            }
            catch
            {
                _dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LookMailAlt");
                Directory.CreateDirectory(_dataDir);
            }
            MigrateOldNames(_dataDir);
            return _dataDir;
        }
    }

    /// <summary>
    /// LookMailAlt に改名する前 (LookMail.settings.json など) のファイルを新しい名前に移す。
    /// LookMail v1.x のファイル (LookMail.ini) は対象外 (名前が違うので触らない)。
    /// </summary>
    internal static void MigrateOldNames(string dir)
    {
        try
        {
            if (File.Exists(Path.Combine(dir, "LookMailAlt.settings.json"))) return;
            if (!File.Exists(Path.Combine(dir, "LookMail.settings.json"))) return;
            foreach (var suffix in new[] { ".settings.json", ".state.json", ".state.json.bak", ".log" })
            {
                var from = Path.Combine(dir, "LookMail" + suffix);
                var to = Path.Combine(dir, "LookMailAlt" + suffix);
                if (File.Exists(from) && !File.Exists(to)) File.Move(from, to);
            }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("migrate failed: " + ex.Message); }
    }

    public static string SettingsPath => Path.Combine(DataDir, "LookMailAlt.settings.json");
    public static string StatePath => Path.Combine(DataDir, "LookMailAlt.state.json");

    public static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            Log.Write("settings load failed: " + ex.Message);
            try { File.Copy(SettingsPath, SettingsPath + ".broken", true); } catch { }
        }
        return new AppSettings();
    }

    public static void SaveSettings(AppSettings s) => WriteAtomic(SettingsPath, JsonSerializer.Serialize(s, JsonOptions));

    public static List<MailItem> LoadState()
    {
        try
        {
            if (File.Exists(StatePath))
                return JsonSerializer.Deserialize<List<MailItem>>(File.ReadAllText(StatePath), JsonOptions) ?? new();
        }
        catch (Exception ex) { Log.Write("state load failed: " + ex.Message); }
        return new();
    }

    public static void SaveState(IEnumerable<MailItem> items)
    {
        try { WriteAtomic(StatePath, JsonSerializer.Serialize(items.ToList(), JsonOptions)); }
        catch (Exception ex) { Log.Write("state save failed: " + ex.Message); }
    }

    /// <summary>一覧を保存しない設定にした時: 保存済みの一覧 (メールのヘッダを含む) を消す</summary>
    public static void DeleteState()
    {
        foreach (var p in new[] { StatePath, StatePath + ".bak", StatePath + ".tmp" })
        {
            try { if (File.Exists(p)) File.Delete(p); }
            catch (Exception ex) { Log.Write("state delete failed: " + ex.Message); }
        }
    }

    private static void WriteAtomic(string path, string text)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new System.Text.UTF8Encoding(false));
        File.Move(tmp, path, true);
    }
}

public static class Log
{
    public static bool Enabled { get; set; }
    private static readonly object Gate = new();

    public static void Write(string message)
    {
        System.Diagnostics.Debug.WriteLine(message);
        if (!Enabled) return;
        try
        {
            lock (Gate)
                File.AppendAllText(Path.Combine(Store.DataDir, "LookMailAlt.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch { }
    }
}

public static class Secret
{
    // LookMailAlt に改名する前に保存したパスワードを復号できるよう、改名後もこの値のまま変えない
    private static readonly byte[] Entropy = "LookMail.v2"u8.ToArray();

    // 平文のバイト配列は使い終わったら 0 で消す (メモリに残る平文を減らすため)。
    // string は消去できないので完全ではない (MailKit が string しか受け付けない)。

    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var plainBytes = System.Text.Encoding.UTF8.GetBytes(plain);
        try
        {
            var bytes = System.Security.Cryptography.ProtectedData.Protect(
                plainBytes, Entropy, System.Security.Cryptography.DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(bytes);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(plainBytes); }
    }

    public static string Unprotect(string protectedText)
    {
        if (string.IsNullOrEmpty(protectedText)) return "";
        byte[]? bytes = null;
        try
        {
            bytes = System.Security.Cryptography.ProtectedData.Unprotect(
                Convert.FromBase64String(protectedText), Entropy, System.Security.Cryptography.DataProtectionScope.CurrentUser);
            return System.Text.Encoding.UTF8.GetString(bytes);
        }
        catch { return ""; }
        finally { if (bytes != null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }
}

public static class ColorUtil
{
    public static Color Parse(string? s, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(s)) return fallback;
        s = s.Trim().TrimStart('#');
        return s.Length == 6 && int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out var v)
            ? Color.FromArgb((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF)
            : fallback;
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Win32 COLORREF (0x00BBGGRR) → #RRGGBB</summary>
    public static string FromColorRef(int v) => $"#{v & 0xFF:X2}{(v >> 8) & 0xFF:X2}{(v >> 16) & 0xFF:X2}";
}

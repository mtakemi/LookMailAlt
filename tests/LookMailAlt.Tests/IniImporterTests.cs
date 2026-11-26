using System.Text;
using Xunit;

namespace LookMailAlt.Tests;

/// <summary>LookMail.ini の取り込み。INI はテスト用に作ったもの (Shift_JIS)。</summary>
public class IniImporterTests
{
    private static string WriteIni(string content)
    {
        var path = Path.Combine(TestSetup.TempDir(), "LookMail.ini");
        File.WriteAllText(path, content.Replace("\n", "\r\n"), Encoding.GetEncoding(932));
        return path;
    }

    private const string SampleIni = """
        ; comment
        [LookMail]
        ST1_RGB=65535
        ST2_RGB=16777215
        ST3_RGB=10025880
        BG_RGB=0
        DISP_POS=0
        SHOWSTYLE=4
        DRAW_SEC=400
        GRID=16
        PREVIEW_HEIGHT=300
        DISP_HEAD=0
        HOTKEY=1900547
        DISP_SEC=1
        SV_TIMEOUT=9999
        FONTNAME=ＭＳ ゴシック
        FONTSIZE=9

        [SERVER1]
        MAILBOX=仕事用
        POP3=pop.example.com
        PORT=995
        USER=user1
        PASS=dummy-not-a-real-value
        TIMER=15
        ENABLE=1
        APOP=0
        BOX_RGB=255

        [SERVER2]
        MAILBOX=old
        POP3=pop.example.net
        USER=user2
        ENABLE=0
        APOP=1

        [SERVER3]
        MAILBOX=empty host
        POP3=

        [Filter]
        FILTER_NUM=3
        FILTER0=1,1,0,0,255,0,2,0
        FILTER0_STR=spam@example.com
        FILTER1=1,3,1,1,0,0,1,0,X-Spam
        FILTER1_STR=/yes/i
        FILTER2=0,3,0,0,0,0,0,0
        FILTER2_STR=whatever
        """;

    [Fact]
    public void Import_DisplaySettings()
    {
        var s = new AppSettings();
        IniImporter.Import(WriteIni(SampleIni), s);

        Assert.Equal("#FFFF00", s.Colors.From);
        Assert.Equal("#FFFFFF", s.Colors.Subject);
        Assert.Equal("#98FB98", s.Colors.Date);
        Assert.Equal("#000000", s.Colors.Background);
        Assert.Equal(PopupPosition.TopLeft, s.Position);
        Assert.Equal(ShowEffect.Slide, s.Effect);
        Assert.Equal(ShowDirection.Vertical, s.Direction);
        Assert.Equal(400, s.AnimationMs);
        Assert.True(s.GridHorizontal);
        Assert.False(s.GridVertical);
        Assert.Equal(300, s.PreviewHeight);
        Assert.False(s.ShowColumnHeader);
        Assert.Equal(2, s.AutoCloseSeconds);   // 下限で丸める
        Assert.Equal(600, s.TimeoutSeconds);   // 上限で丸める
        Assert.Equal("ＭＳ ゴシック", s.FontName); // Shift_JIS を正しく読む
        Assert.Equal(9, s.FontSize);
    }

    [Fact]
    public void Import_HotKey_CtrlShiftMuhenkan()
    {
        var s = new AppSettings();
        IniImporter.Import(WriteIni(SampleIni), s);
        Assert.Equal(0x0002 | 0x0004, s.HotKeyModifiers); // MOD_CONTROL | MOD_SHIFT
        Assert.Equal(0x1D, s.HotKeyKey);                  // VK_NONCONVERT (無変換)
    }

    [Theory]
    [InlineData(0x80000, ShowEffect.Fade, ShowDirection.Vertical)]
    [InlineData(0x80001, ShowEffect.Fade, ShowDirection.Horizontal)]
    [InlineData(1, ShowEffect.Slide, ShowDirection.Horizontal)]
    public void Import_ShowStyle(int style, ShowEffect effect, ShowDirection dir)
    {
        var s = new AppSettings();
        IniImporter.Import(WriteIni($"[LookMail]\nSHOWSTYLE={style}\n"), s);
        Assert.Equal(effect, s.Effect);
        Assert.Equal(dir, s.Direction);
    }

    [Theory]
    [InlineData(1, PopupPosition.TopRight)]
    [InlineData(2, PopupPosition.BottomLeft)]
    [InlineData(3, PopupPosition.BottomRight)]
    public void Import_Position(int v, PopupPosition expected)
    {
        var s = new AppSettings();
        IniImporter.Import(WriteIni($"[LookMail]\nDISP_POS={v}\n"), s);
        Assert.Equal(expected, s.Position);
    }

    [Fact]
    public void Import_Accounts_WithoutPassword()
    {
        var s = new AppSettings();
        var log = IniImporter.Import(WriteIni(SampleIni), s);

        Assert.Equal(2, s.Accounts.Count); // SERVER3 はホスト無しで飛ばす
        var a = s.Accounts[0];
        Assert.Equal("仕事用", a.Name);
        Assert.Equal("pop.example.com", a.Host);
        Assert.Equal(995, a.Port);
        Assert.Equal(SecurityMode.SslOnConnect, a.Security);
        Assert.Equal(MailProtocol.Pop3, a.Protocol);
        Assert.Equal("user1", a.User);
        Assert.Equal(15, a.IntervalMinutes);
        Assert.True(a.Enabled);
        Assert.False(a.UseApop);
        Assert.Equal("#FF0000", a.Color);
        Assert.Equal("", a.ProtectedPassword); // パスワードは取り込まない

        var b = s.Accounts[1];
        Assert.Equal(110, b.Port);
        Assert.Equal(SecurityMode.None, b.Security);
        Assert.Equal(5, b.IntervalMinutes);
        Assert.False(b.Enabled);
        Assert.True(b.UseApop);
        Assert.Equal("", b.ProtectedPassword);

        Assert.Contains("パスワード", log);
    }

    [Fact]
    public void Import_SkipsDuplicateAccount()
    {
        var s = new AppSettings();
        s.Accounts.Add(new Account { Host = "POP.EXAMPLE.COM", User = "user1" });
        IniImporter.Import(WriteIni(SampleIni), s);
        Assert.Equal(2, s.Accounts.Count); // 既存 1 + SERVER2
        Assert.Single(s.Accounts, a => a.User == "user1");
    }

    [Fact]
    public void Import_Filters()
    {
        var s = new AppSettings();
        IniImporter.Import(WriteIni(SampleIni), s);

        Assert.Equal(3, s.Filters.Count);
        var f0 = s.Filters[0];
        Assert.True(f0.Enabled);
        Assert.Equal(FilterField.To, f0.Field);
        Assert.Equal(FilterAction.Hide, f0.Action); // 動作 2 = 削除 = SPAM扱い
        Assert.False(f0.UseRegex);
        Assert.False(f0.Negate);
        Assert.Equal("#FF0000", f0.Color);
        Assert.Equal("spam@example.com", f0.Pattern);

        var f1 = s.Filters[1];
        Assert.Equal(FilterField.Header, f1.Field);
        Assert.Equal("X-Spam", f1.HeaderName);
        Assert.True(f1.UseRegex);
        Assert.True(f1.Negate);
        Assert.Equal(FilterAction.Silent, f1.Action);
        Assert.Equal("/yes/i", f1.Pattern);

        var f2 = s.Filters[2];
        Assert.False(f2.Enabled);
        Assert.Equal(FilterField.AnyHeader, f2.Field); // ヘッダ名が無いヘッダ指定は全ヘッダ扱い
        Assert.Equal(FilterAction.Color, f2.Action);
    }

    [Fact]
    public void Import_EmptyIni_ChangesNothing()
    {
        var s = new AppSettings();
        var log = IniImporter.Import(WriteIni("; nothing\n"), s);
        Assert.Empty(s.Accounts);
        Assert.Empty(s.Filters);
        Assert.Equal("", log);
        Assert.Equal(PopupPosition.BottomRight, s.Position);
    }
}

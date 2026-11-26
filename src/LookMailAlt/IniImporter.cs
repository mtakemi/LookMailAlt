using System.Text;

namespace LookMailAlt;

/// <summary>LookMail (v1.x) の LookMail.ini / ColorList.ini を読み込む。</summary>
internal static class IniImporter
{
    private static Dictionary<string, Dictionary<string, string>> Parse(string path)
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var section = result[""] = new(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in File.ReadAllLines(path, Encoding.GetEncoding(932)))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                var name = line[1..^1];
                if (!result.TryGetValue(name, out section!)) result[name] = section = new(StringComparer.OrdinalIgnoreCase);
                continue;
            }
            var eq = line.IndexOf('=');
            if (eq > 0) section[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return result;
    }

    /// <summary>設定を取り込む。パスワードは LookMail の形式を復元できないため空にする。</summary>
    public static string Import(string path, AppSettings s)
    {
        var ini = Parse(path);
        var log = new StringBuilder();

        if (ini.TryGetValue("LookMail", out var m))
        {
            string? Get(string k) => m.TryGetValue(k, out var v) ? v : null;
            int? GetInt(string k) => int.TryParse(Get(k), out var v) ? v : null;

            if (Get("EDITOR") is { Length: > 0 } ed) s.EditorPath = ed;
            if (Get("MUA") is { Length: > 0 } mua) s.MailerPath = mua;
            // LookMail の「表示属性」: ST1 = From, ST2 = Subject, ST3 = Date の文字色 (LookMail の画面で確認済み)
            if (GetInt("ST1_RGB") is { } st1) s.Colors.From = ColorUtil.FromColorRef(st1);
            if (GetInt("ST2_RGB") is { } st2) s.Colors.Subject = ColorUtil.FromColorRef(st2);
            if (GetInt("ST3_RGB") is { } st3) s.Colors.Date = ColorUtil.FromColorRef(st3);
            // LookMail の「メッセージ一覧」: DISP_POS=0 が左上 (確認済み)。並びは 左上/右上/左下/右下
            if (GetInt("DISP_POS") is { } dp)
                s.Position = dp switch { 0 => PopupPosition.TopLeft, 1 => PopupPosition.TopRight, 2 => PopupPosition.BottomLeft, _ => PopupPosition.BottomRight };
            // SHOWSTYLE は AnimateWindow のフラグと推定 (4 = AW_VER_POSITIVE が「スライド/上下」で確認済み)
            if (GetInt("SHOWSTYLE") is { } st)
            {
                s.Effect = (st & 0x80000) != 0 ? ShowEffect.Fade : ShowEffect.Slide;
                s.Direction = (st & 0x3) != 0 ? ShowDirection.Horizontal : ShowDirection.Vertical;
            }
            if (GetInt("DRAW_SEC") is { } dr && dr > 0) s.AnimationMs = Math.Clamp(dr, 50, 3000);
            if (GetInt("GRID") is { } grid) { s.GridHorizontal = (grid & 16) != 0; s.GridVertical = (grid & 32) != 0; }
            if (GetInt("PREVIEW_HEIGHT") is { } ph && ph > 0) s.PreviewHeight = ph;
            // HOTKEY は HOTKEY コントロールの値: 下位バイト = HOTKEYF_ (SHIFT=1, CONTROL=2, ALT=4), 16-23bit = 仮想キー
            // 例: 1900547 = 0x1D0003 = Ctrl+Shift+無変換 (LookMail の画面では「Ctrl + Shift +」と表示)
            if (GetInt("HOTKEY") is { } hk && ((hk >> 16) & 0xFF) != 0)
            {
                var hf = hk & 0xFF;
                s.HotKeyModifiers = ((hf & 1) != 0 ? 0x0004 : 0) | ((hf & 2) != 0 ? 0x0002 : 0) | ((hf & 4) != 0 ? 0x0001 : 0);
                s.HotKeyKey = (hk >> 16) & 0xFF;
            }
            if (GetInt("BG_RGB") is { } bg) s.Colors.Background = ColorUtil.FromColorRef(bg);
            if (GetInt("SEL_RGB") is { } sel) s.Colors.Selection = ColorUtil.FromColorRef(sel);
            if (GetInt("PRE_RGB") is { } pre) s.Colors.PreviewText = ColorUtil.FromColorRef(pre);
            if (GetInt("PREBG_RGB") is { } prebg) s.Colors.PreviewBackground = ColorUtil.FromColorRef(prebg);
            if (GetInt("USE_SOUND") is { } snd) s.PlaySound = snd != 0;
            if (Get("SOUND_FILE") is { Length: > 0 } sf && File.Exists(sf)) s.SoundFile = sf;
            if (GetInt("DISP_SEC") is { } ds) s.AutoCloseSeconds = Math.Clamp(ds, 2, 600);
            if (GetInt("AUTOCLOSE") is { } ac) s.AutoClose = ac != 0;
            if (GetInt("DISP_HEAD") is { } dh) s.ShowColumnHeader = dh != 0;
            if (GetInt("TRIM_FROM") is { } tf) s.TrimFrom = tf != 0;
            if (GetInt("PREVIEW") is { } pv) s.ShowPreview = pv != 0;
            if (GetInt("SERVER_SYN") is { } sy) s.ServerSync = sy != 0;
            if (GetInt("START_RUN") is { } sr) s.CheckOnStartup = sr != 0;
            if (GetInt("SV_TIMEOUT") is { } to) s.TimeoutSeconds = Math.Clamp(to, 5, 600);
            if (Get("FONTNAME") is { Length: > 0 } fn) s.FontName = fn;
            if (GetInt("FONTSIZE") is { } fs && fs > 0) s.FontSize = fs;
            if (Get("FONTNAME_PREVIEW") is { Length: > 0 } pfn) s.PreviewFontName = pfn;
            if (GetInt("FONTSIZE_PREVIEW") is { } pfs && pfs > 0) s.PreviewFontSize = pfs;
            log.AppendLine(L.T("・表示/その他の設定を取り込みました", "- Imported display and other settings"));
        }

        int added = 0;
        for (int i = 1; i <= 10; i++)
        {
            if (!ini.TryGetValue("SERVER" + i, out var sv)) continue;
            string G(string k) => sv.TryGetValue(k, out var v) ? v : "";
            var host = G("POP3");
            if (host.Length == 0) continue;
            int.TryParse(G("PORT"), out var port);
            if (port == 0) port = 110;
            var a = new Account
            {
                Name = G("MAILBOX"),
                Host = host,
                User = G("USER"),
                Port = port,
                Protocol = MailProtocol.Pop3,
                Security = port == 995 ? SecurityMode.SslOnConnect : SecurityMode.None,
                IntervalMinutes = int.TryParse(G("TIMER"), out var t) && t > 0 ? t : 5,
                Enabled = G("ENABLE") == "1",
                UseApop = G("APOP") == "1",
            };
            if (int.TryParse(G("BOX_RGB"), out var box)) a.Color = ColorUtil.FromColorRef(box);
            // 同じサーバ・ユーザは重複させない
            if (s.Accounts.Any(x => x.Host.Equals(a.Host, StringComparison.OrdinalIgnoreCase) && x.User == a.User)) continue;
            s.Accounts.Add(a);
            added++;
            log.AppendLine(L.T($"・アカウント {a.DisplayName} ({a.Host}:{a.Port}{(a.Enabled ? "" : " / 無効")})",
                $"- Account {a.DisplayName} ({a.Host}:{a.Port}{(a.Enabled ? "" : " / disabled")})"));
        }

        if (ini.TryGetValue("Filter", out var f) && int.TryParse(f.GetValueOrDefault("FILTER_NUM"), out var num))
        {
            int fAdded = 0;
            for (int i = 0; i < num; i++)
            {
                var def = f.GetValueOrDefault("FILTER" + i);
                var str = f.GetValueOrDefault("FILTER" + i + "_STR");
                if (def == null || string.IsNullOrEmpty(str)) continue;
                var p = def.Split(',');
                int P(int idx) => idx < p.Length && int.TryParse(p[idx], out var v) ? v : 0;
                // LookMail の形式: 有効,対象,正規表現,否定,色,?,動作,?,ヘッダ名
                // 対象 1 = To、動作 2 = 「削除」(= SPAM扱い) は LookMail の画面で確認済み。それ以外の番号は推定
                var filter = new MailFilter
                {
                    Enabled = P(0) != 0,
                    Field = P(1) switch { 0 => FilterField.From, 1 => FilterField.To, 2 => FilterField.Subject, _ => FilterField.Header },
                    UseRegex = P(2) != 0,
                    Negate = P(3) != 0,
                    Color = ColorUtil.FromColorRef(P(4)),
                    Action = P(6) switch { 2 => FilterAction.Hide, 1 => FilterAction.Silent, _ => FilterAction.Color },
                    HeaderName = p.Length > 8 ? p[8] : "",
                    Pattern = str,
                };
                if (filter.Field == FilterField.Header && filter.HeaderName.Length == 0) filter.Field = FilterField.AnyHeader;
                s.Filters.Add(filter);
                fAdded++;
            }
            if (fAdded > 0) log.AppendLine(L.T($"・フィルタ {fAdded} 件 (内容を確認してください)", $"- {fAdded} filter(s) (please review them)"));
        }

        if (added > 0) log.AppendLine(L.T("\n※ パスワードは引き継げません。各アカウントで再入力してください。",
            "\nNote: passwords cannot be imported. Please enter the password for each account."));
        return log.ToString();
    }

    public static List<(string Name, string[] Colors)> LoadColorList()
    {
        var list = new List<(string, string[])>
        {
            (L.T("LookMail 標準 (黒)", "LookMail standard (black)"), new[] { "#000000", "#FFFF00", "#FFFFFF", "#98FB98", "#5A5A5A" }),
            (L.T("Windows ライト", "Windows light"), new[] { "#FFFFFF", "#C00000", "#1A1A1A", "#7A7A7A", "#CCE4F7" }),
            (L.T("Windows ダーク", "Windows dark"), new[] { "#202020", "#FFB900", "#F0F0F0", "#9A9A9A", "#3A5A80" }),
        };
        foreach (var dir in new[] { AppContext.BaseDirectory, Store.DataDir }.Distinct())
        {
            var path = Path.Combine(dir, "ColorList.ini");
            if (!File.Exists(path)) continue;
            try
            {
                var ini = Parse(path);
                if (!ini.TryGetValue("COLOR_LIST", out var sec)) continue;
                foreach (var (name, value) in sec)
                {
                    var parts = value.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                    // 値の並びは 背景 From Subject Date 選択 (推定)
                    if (parts.Length >= 5) list.Add((name, parts.Take(5).Select(x => "#" + x).ToArray()));
                }
            }
            catch (Exception ex) { Log.Write("ColorList.ini: " + ex.Message); }
            break;
        }
        return list;
    }
}

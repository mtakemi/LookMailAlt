namespace LookMailAlt;

/// <summary>
/// 接続中のモニタ 1 台。DeviceName は Windows の \\.\DISPLAYn (切断・再接続で振り直されることがある)、
/// Id はモニタのデバイスパス (機種と接続ポートを含み、番号が変わっても同じ物理モニタを指す。取れなければ "")。
/// </summary>
public sealed record MonitorInfo(string DeviceName, string Id, string FriendlyName, Rectangle Bounds, bool Primary);

/// <summary>
/// 「表示ディスプレイ」の保存値と、接続中のモニタとの対応 (GUI に依存しない。テストあり)。
/// 保存値: "" = 自動、"primary" = メイン、"mon:&lt;Id&gt;|&lt;メインから見た方向&gt;|&lt;モニタ名&gt;"。
/// 以前の形式 (\\.\DISPLAYn) も読めるようにしておく (設定画面で保存し直すと新しい形式になる)。
/// </summary>
public static class DisplayRule
{
    public const string Auto = "";
    public const string Primary = "primary";
    private const string Prefix = "mon:";

    /// <summary>番号付けの順 (左から右、同じ位置なら上から下)。Windows の番号は入力切替などで変わるので使わない</summary>
    public static List<MonitorInfo> Ordered(IEnumerable<MonitorInfo> monitors) =>
        monitors.OrderBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).ToList();

    /// <summary>メインから見た方向 ("right" / "left" / "above" / "below")。メインそのものなら ""</summary>
    public static string Relative(Rectangle target, Rectangle primary)
    {
        if (target == primary) return "";
        var dx = (target.Left + target.Width / 2.0) - (primary.Left + primary.Width / 2.0);
        var dy = (target.Top + target.Height / 2.0) - (primary.Top + primary.Height / 2.0);
        if (dx == 0 && dy == 0) return "";
        return Math.Abs(dx) >= Math.Abs(dy) ? (dx > 0 ? "right" : "left") : (dy > 0 ? "below" : "above");
    }

    public static string ToSetting(MonitorInfo m, IReadOnlyList<MonitorInfo> monitors)
    {
        var primary = monitors.FirstOrDefault(x => x.Primary);
        var rel = primary == null ? "" : Relative(m.Bounds, primary.Bounds);
        return $"{Prefix}{m.Id}|{rel}|{m.FriendlyName}";
    }

    /// <summary>保存値に書いたモニタ名 (未接続の表示用)。名前が無ければ以前の形式の値をそのまま返す</summary>
    public static string SavedName(string setting)
    {
        if (!setting.StartsWith(Prefix, StringComparison.Ordinal)) return setting;
        var p = setting[Prefix.Length..].Split('|', 3);
        return p.Length == 3 ? p[2] : "";
    }

    /// <summary>
    /// 保存値に当たる接続中のモニタ。自動、または見つからない場合は null。
    /// モニタの Id で探し、見つからない (Id が取れない・ポートを差し替えた) 時はメインから見た方向で探す。
    /// </summary>
    public static MonitorInfo? Resolve(string? setting, IReadOnlyList<MonitorInfo> monitors)
    {
        if (string.IsNullOrEmpty(setting) || monitors.Count == 0) return null;
        var primary = monitors.FirstOrDefault(m => m.Primary);
        if (setting == Primary) return primary ?? monitors[0];
        if (!setting.StartsWith(Prefix, StringComparison.Ordinal))
            return monitors.FirstOrDefault(m => m.DeviceName.Equals(setting, StringComparison.OrdinalIgnoreCase));

        var p = setting[Prefix.Length..].Split('|', 3);
        var id = p[0];
        var rel = p.Length > 1 ? p[1] : "";
        if (id.Length > 0 && monitors.FirstOrDefault(m => m.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } byId)
            return byId;
        if (primary == null) return null;
        if (rel.Length == 0) return primary;
        var pc = Center(primary.Bounds);
        return monitors
            .Where(m => !m.Primary && Relative(m.Bounds, primary.Bounds) == rel)
            .OrderBy(m => { var c = Center(m.Bounds); return Math.Pow(c.X - pc.X, 2) + Math.Pow(c.Y - pc.Y, 2); })
            .FirstOrDefault();
    }

    private static (double X, double Y) Center(Rectangle r) => (r.Left + r.Width / 2.0, r.Top + r.Height / 2.0);
}

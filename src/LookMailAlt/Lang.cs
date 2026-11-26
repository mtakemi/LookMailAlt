namespace LookMailAlt;

/// <summary>
/// 画面の言語 (日本語 / 英語)。文言は呼び出し側に <c>L.T("日本語", "English")</c> の形で両方を並べて書く。
/// 起動時に設定 (<see cref="AppSettings.Language"/>) から一度だけ決め、変更は再起動で反映する。
/// </summary>
public static class L
{
    public const string Japanese = "ja";
    public const string EnglishCode = "en";

    public static bool English { get; private set; }

    /// <summary>曜日 (ddd) などの表示に使うカルチャ</summary>
    public static System.Globalization.CultureInfo Culture { get; private set; } = System.Globalization.CultureInfo.GetCultureInfo("ja-JP");

    public static string T(string ja, string en) => English ? en : ja;

    public static void Apply(string? language)
    {
        English = string.Equals(language, EnglishCode, StringComparison.OrdinalIgnoreCase);
        Culture = System.Globalization.CultureInfo.GetCultureInfo(English ? "en-US" : "ja-JP");
    }

    /// <summary>日時を指定の書式で、画面の言語に合わせたカルチャで書く (曜日など)</summary>
    public static string Date(DateTime d, string format) => d.ToString(format, Culture);
}

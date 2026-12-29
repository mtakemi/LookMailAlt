using Xunit;

namespace LookMailAlt.Tests;

public class FilterEngineTests
{
    private static MailItem Mail(string subject = "Hello", string fromName = "Taro", string fromAddress = "taro@example.com",
        string to = "me@example.com", params (string Name, string Value)[] headers) => new()
    {
        Subject = subject,
        FromName = fromName,
        FromAddress = fromAddress,
        To = to,
        IsNew = true,
        Headers = headers.Select(h => new HeaderEntry { Name = h.Name, Value = h.Value }).ToList(),
    };

    private static MailFilter F(FilterField field, string pattern, FilterAction action, bool negate = false, bool regex = false) => new()
    {
        Field = field,
        Pattern = pattern,
        Action = action,
        Negate = negate,
        UseRegex = regex,
    };

    [Fact]
    public void Hide_WhenSubjectContainsPattern_HidesAndClearsNew()
    {
        var m = Mail(subject: "Buy cheap SPAM now");
        FilterEngine.Apply([F(FilterField.Subject, "spam", FilterAction.Hide)], m);
        Assert.True(m.Hidden);
        Assert.False(m.IsNew);
    }

    [Fact]
    public void NoMatch_LeavesMailUntouched()
    {
        var m = Mail(subject: "Meeting");
        FilterEngine.Apply([F(FilterField.Subject, "spam", FilterAction.Hide)], m);
        Assert.False(m.Hidden);
        Assert.True(m.IsNew);
        Assert.Null(m.FilterColor);
    }

    [Fact]
    public void DisabledOrEmptyPatternFilters_AreIgnored()
    {
        var disabled = F(FilterField.Subject, "Hello", FilterAction.Hide);
        disabled.Enabled = false;
        var empty = F(FilterField.Subject, "", FilterAction.Hide);
        var m = Mail();
        FilterEngine.Apply([disabled, empty], m);
        Assert.False(m.Hidden);
    }

    [Fact]
    public void Silent_ClearsNewButKeepsInList()
    {
        var m = Mail(fromAddress: "news@example.com");
        FilterEngine.Apply([F(FilterField.From, "news@", FilterAction.Silent)], m);
        Assert.False(m.Hidden);
        Assert.False(m.IsNew);
    }

    [Fact]
    public void Color_FirstMatchingFilterWins_ForTextAndBackground()
    {
        var first = F(FilterField.Subject, "Hello", FilterAction.Color);
        first.Color = "#112233";
        first.BackColor = "#445566";
        var second = F(FilterField.Subject, "Hello", FilterAction.Color);
        second.Color = "#AABBCC";
        second.BackColor = "#DDEEFF";
        var m = Mail();
        FilterEngine.Apply([first, second], m);
        Assert.Equal(Color.FromArgb(0x11, 0x22, 0x33), m.FilterColor);
        Assert.Equal(Color.FromArgb(0x44, 0x55, 0x66), m.FilterBackColor);
        Assert.True(m.IsNew); // 特殊色表示は通知を止めない
    }

    [Fact]
    public void Color_EmptyBackColor_DoesNotChangeBackground()
    {
        var f = F(FilterField.Subject, "Hello", FilterAction.Color);
        f.BackColor = "";
        var m = Mail();
        FilterEngine.Apply([f], m);
        Assert.NotNull(m.FilterColor);
        Assert.Null(m.FilterBackColor);
    }

    [Fact]
    public void Apply_ResetsPreviousResult()
    {
        var m = Mail();
        FilterEngine.Apply([F(FilterField.Subject, "Hello", FilterAction.Hide)], m);
        Assert.True(m.Hidden);
        FilterEngine.Apply([], m);
        Assert.False(m.Hidden);
        Assert.Null(m.FilterColor);
    }

    [Theory]
    [InlineData("a@example.com", false)]
    [InlineData("b@example.com", false)]
    [InlineData("c@example.com", true)]
    public void Negate_SameAction_IsOrOfAllPatterns(string from, bool hidden)
    {
        // 「ない時」(ホワイトリスト) を複数登録: どれにも一致しない時だけ発動する
        var filters = new[]
        {
            F(FilterField.From, "a@example.com", FilterAction.Hide, negate: true),
            F(FilterField.From, "b@example.com", FilterAction.Hide, negate: true),
        };
        var m = Mail(fromAddress: from);
        FilterEngine.Apply(filters, m);
        Assert.Equal(hidden, m.Hidden);
    }

    [Fact]
    public void Negate_DifferentActions_AreEvaluatedSeparately()
    {
        var filters = new[]
        {
            F(FilterField.From, "a@example.com", FilterAction.Hide, negate: true),
            F(FilterField.Subject, "Hello", FilterAction.Silent, negate: true),
        };
        var m = Mail(fromAddress: "a@example.com", subject: "Other");
        FilterEngine.Apply(filters, m);
        Assert.False(m.Hidden);  // From は許可リストに一致
        Assert.False(m.IsNew);   // Subject の「ない時」が発動
    }

    [Fact]
    public void From_MatchesNameAddressAndDisplayForm()
    {
        Assert.True(Hidden(F(FilterField.From, "Taro", FilterAction.Hide)));
        Assert.True(Hidden(F(FilterField.From, "taro@example.com", FilterAction.Hide)));
        Assert.True(Hidden(F(FilterField.From, "\"Taro\" <taro@", FilterAction.Hide)));

        static bool Hidden(MailFilter f)
        {
            var m = Mail();
            FilterEngine.Apply([f], m);
            return m.Hidden;
        }
    }

    [Fact]
    public void To_MatchesRecipients()
    {
        var m = Mail(to: "list@example.org, me@example.com");
        FilterEngine.Apply([F(FilterField.To, "list@example.org", FilterAction.Hide)], m);
        Assert.True(m.Hidden);
    }

    [Fact]
    public void Header_MatchesOnlyNamedHeader_CaseInsensitiveName()
    {
        var f = F(FilterField.Header, "yes", FilterAction.Hide);
        f.HeaderName = " x-spam-flag ";
        var hit = Mail(headers: ("X-Spam-Flag", "YES"));
        var other = Mail(headers: ("X-Other", "yes"));
        FilterEngine.Apply([f], hit);
        FilterEngine.Apply([f], other);
        Assert.True(hit.Hidden);
        Assert.False(other.Hidden);
    }

    [Fact]
    public void AnyHeader_MatchesNameColonValue()
    {
        var m = Mail(headers: ("List-Id", "<news.example.com>"));
        FilterEngine.Apply([F(FilterField.AnyHeader, "List-Id: <news", FilterAction.Hide)], m);
        Assert.True(m.Hidden);
    }

    [Fact]
    public void Regex_SlashFormWithFlags()
    {
        var m = Mail(subject: "Invoice No.123");
        FilterEngine.Apply([F(FilterField.Subject, @"/^invoice no\.\d+$/i", FilterAction.Hide, regex: true)], m);
        Assert.True(m.Hidden);
    }

    [Fact]
    public void Regex_SlashFormWithoutI_IsCaseSensitive()
    {
        var m = Mail(subject: "INVOICE");
        FilterEngine.Apply([F(FilterField.Subject, "/invoice/", FilterAction.Hide, regex: true)], m);
        Assert.False(m.Hidden);
    }

    [Fact]
    public void Regex_PlainForm_IsCaseInsensitive()
    {
        var m = Mail(subject: "INVOICE");
        FilterEngine.Apply([F(FilterField.Subject, "invoice|bill", FilterAction.Hide, regex: true)], m);
        Assert.True(m.Hidden);
    }

    [Fact]
    public void Regex_Invalid_ReturnsNullAndNeverMatches()
    {
        Assert.Null(FilterEngine.GetRegex("(unclosed"));
        var m = Mail(subject: "(unclosed");
        FilterEngine.Apply([F(FilterField.Subject, "(unclosed", FilterAction.Hide, regex: true)], m);
        Assert.False(m.Hidden);
    }

    [Fact]
    public void Regex_HasTimeout()
    {
        var re = FilterEngine.GetRegex("(a+)+b");
        Assert.NotNull(re);
        Assert.Equal(TimeSpan.FromMilliseconds(200), re!.MatchTimeout);
    }

    // 末尾の ! で一致しないと分かるまでに、バックトラックが爆発する件名
    private static readonly string SlowSubject = new string('a', 60) + "!";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Regex_Timeout_DoesNotThrowAndDoesNotFire(bool negate)
    {
        // 「ない時」で時間切れを不一致として扱うと、許可した相手のメールまで隠してしまう
        FilterEngine.ResetTimeouts();
        var m = Mail(subject: SlowSubject);
        FilterEngine.Apply([F(FilterField.Subject, "^(a+)+$", FilterAction.Hide, negate, regex: true)], m);
        Assert.False(m.Hidden);
        Assert.True(m.IsNew);
    }

    [Fact]
    public void Regex_Timeout_OtherFiltersStillWork()
    {
        FilterEngine.ResetTimeouts();
        var m = Mail(subject: SlowSubject);
        FilterEngine.Apply([
            F(FilterField.Subject, "^(a+)+$", FilterAction.Hide, regex: true),
            F(FilterField.From, "taro@", FilterAction.Silent),
        ], m);
        Assert.False(m.Hidden);
        Assert.False(m.IsNew);
    }

    [Fact]
    public void Regex_RepeatedTimeouts_StopsEvaluatingUntilReset()
    {
        FilterEngine.ResetTimeouts();
        var f = F(FilterField.Subject, "^(a+)+$", FilterAction.Hide, regex: true);
        for (int i = 0; i < FilterEngine.MaxTimeouts; i++) FilterEngine.Apply([f], Mail(subject: SlowSubject));

        var stopped = Mail(subject: "aaa"); // 本来はすぐ一致する
        FilterEngine.Apply([f], stopped);
        Assert.False(stopped.Hidden);

        FilterEngine.ResetTimeouts();
        var again = Mail(subject: "aaa");
        FilterEngine.Apply([f], again);
        Assert.True(again.Hidden);
    }

    [Fact]
    public void PlainPattern_RegexCharsAreLiteral()
    {
        var m = Mail(subject: "Price (USD) $10");
        FilterEngine.Apply([F(FilterField.Subject, "(USD) $10", FilterAction.Hide)], m);
        Assert.True(m.Hidden);
    }
}

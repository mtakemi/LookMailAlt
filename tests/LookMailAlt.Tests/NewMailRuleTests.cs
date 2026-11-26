using Xunit;

namespace LookMailAlt.Tests;

public class NewMailRuleTests
{
    private static readonly DateTimeOffset LastChecked = new(2026, 11, 25, 9, 0, 0, TimeSpan.Zero);

    private static MailItem Mail(DateTimeOffset date) => new() { Date = date };

    [Fact]
    public void AccountHasItems_FoundMailIsNew()
    {
        // 通常のチェック: 前回の時刻より古い日付でも新着 (届くのが遅れたメール)
        Assert.False(NewMailRule.StartsAsRead(Mail(LastChecked.AddDays(-1)), accountHasItems: true, baselineDone: true, LastChecked));
    }

    [Fact]
    public void FirstCheckEver_AllRead()
    {
        Assert.True(NewMailRule.StartsAsRead(Mail(LastChecked.AddHours(1)), accountHasItems: false, baselineDone: false, LastChecked));
        Assert.True(NewMailRule.StartsAsRead(Mail(LastChecked.AddHours(1)), accountHasItems: false, baselineDone: false, null));
    }

    [Fact]
    public void AfterRestart_OnlyMailNewerThanLastCheckIsNew()
    {
        Assert.True(NewMailRule.StartsAsRead(Mail(LastChecked.AddMinutes(-1)), accountHasItems: false, baselineDone: true, LastChecked));
        Assert.True(NewMailRule.StartsAsRead(Mail(LastChecked), accountHasItems: false, baselineDone: true, LastChecked));
        Assert.False(NewMailRule.StartsAsRead(Mail(LastChecked.AddMinutes(1)), accountHasItems: false, baselineDone: true, LastChecked));
    }

    [Fact]
    public void AfterRestart_UnknownLastCheck_AllRead()
    {
        Assert.True(NewMailRule.StartsAsRead(Mail(LastChecked.AddDays(1)), accountHasItems: false, baselineDone: true, null));
    }

    [Fact]
    public void AfterRestart_ComparesAcrossTimeZones()
    {
        // Date ヘッダは送信者のタイムゾーン (+09:00) のまま。UTC の前回時刻と正しく比べる
        var jst = TimeSpan.FromHours(9);
        Assert.False(NewMailRule.StartsAsRead(Mail(new DateTimeOffset(2026, 11, 25, 18, 30, 0, jst)), false, true, LastChecked)); // = 09:30Z
        Assert.True(NewMailRule.StartsAsRead(Mail(new DateTimeOffset(2026, 11, 25, 17, 30, 0, jst)), false, true, LastChecked));  // = 08:30Z
    }

    [Fact]
    public void Settings_SaveMailStateOffByDefault_AndLastCheckedRoundTrips()
    {
        var s = new AppSettings();
        Assert.False(s.SaveMailState);
        s.Accounts.Add(new Account { LastCheckedUtc = LastChecked });
        s.SaveMailState = true;
        var c = s.Clone();
        Assert.True(c.SaveMailState);
        Assert.Equal(LastChecked, c.Accounts[0].LastCheckedUtc);
    }
}

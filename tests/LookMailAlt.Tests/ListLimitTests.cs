using Xunit;

namespace LookMailAlt.Tests;

public class ListLimitTests
{
    private static readonly DateTimeOffset Base = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);

    private static MailItem Mail(string acc, string uid, int day) => new() { AccountId = acc, Uid = uid, Date = Base.AddDays(day) };

    [Fact]
    public void UnderLimit_RemovesNothing()
    {
        var items = new List<MailItem> { Mail("a", "1", 1), Mail("a", "2", 2) };
        Assert.Equal(0, ListLimit.Trim(items, "a", 3, new HashSet<string> { "2" }));
        Assert.Equal(2, items.Count);
    }

    [Fact]
    public void OverLimit_RemovesOldestOutsideServerRange()
    {
        // サーバ同期オフで、サーバの対象範囲 (新しい方から 3 件 = 3,4,5) から外れた 1,2 と、サーバで削除された x が残っている
        var items = new List<MailItem>
        {
            Mail("a", "1", 1), Mail("a", "x", 2), Mail("a", "2", 3),
            Mail("a", "3", 4), Mail("a", "4", 5), Mail("a", "5", 6),
        };
        var removed = ListLimit.Trim(items, "a", 4, new HashSet<string> { "3", "4", "5" });
        Assert.Equal(2, removed);
        Assert.Equal(new[] { "2", "3", "4", "5" }, items.Select(i => i.Uid));
    }

    [Fact]
    public void NeverRemovesMailInServerRange_EvenIfDateIsOld()
    {
        // 日付が古い (偽装・遅延) 新着でも、今回のチェックで見つかったメールは消さない
        var items = new List<MailItem> { Mail("a", "old", 9), Mail("a", "new", -100), Mail("a", "n2", 10) };
        var removed = ListLimit.Trim(items, "a", 2, new HashSet<string> { "new", "n2" });
        Assert.Equal(1, removed);
        Assert.Equal(new[] { "new", "n2" }, items.Select(i => i.Uid));
    }

    [Fact]
    public void OtherAccountsAreUntouched()
    {
        var items = new List<MailItem> { Mail("b", "1", 1), Mail("b", "2", 2), Mail("a", "1", 3), Mail("a", "2", 4) };
        Assert.Equal(1, ListLimit.Trim(items, "a", 1, new HashSet<string> { "2" }));
        Assert.Equal(3, items.Count);
        Assert.Equal(2, items.Count(i => i.AccountId == "b"));
    }

    [Fact]
    public void RemoveOrphans_RemovesOnlyMailOfDeletedAccounts()
    {
        var items = new List<MailItem> { Mail("a", "1", 1), Mail("gone", "1", 2), Mail("b", "1", 3), Mail("gone", "2", 4) };
        Assert.Equal(2, ListLimit.RemoveOrphans(items, new HashSet<string> { "a", "b" }));
        Assert.Equal(new[] { "a", "b" }, items.Select(i => i.AccountId));
        Assert.Equal(0, ListLimit.RemoveOrphans(items, new HashSet<string> { "a", "b" }));
    }
}

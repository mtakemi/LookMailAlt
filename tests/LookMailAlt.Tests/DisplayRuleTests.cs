using Xunit;

namespace LookMailAlt.Tests;

/// <summary>「表示ディスプレイ」の保存値と接続中のモニタの対応</summary>
public class DisplayRuleTests
{
    // ホストと同じ構成: メイン (4K) の右にもう 1 台
    private static readonly Rectangle Main = new(0, 0, 3840, 2160);
    private static readonly Rectangle Right = new(3840, 0, 3840, 2160);
    private static readonly Rectangle Left = new(-3840, 0, 3840, 2160);
    private static readonly Rectangle Above = new(0, -2160, 3840, 2160);

    private const string MainId = @"\\?\DISPLAY#DEL41B5#5&1&0&UID4352#{e6f07b5f}";
    private const string SubId = @"\\?\DISPLAY#DEL41B5#5&1&0&UID4353#{e6f07b5f}";

    private static MonitorInfo Mon(string dev, string id, Rectangle r, bool primary = false, string name = "DELL U2723QE") =>
        new(dev, id, name, r, primary);

    [Fact]
    public void Ordered_LeftToRight()
    {
        var list = DisplayRule.Ordered(new[] { Mon(@"\\.\DISPLAY1", SubId, Right), Mon(@"\\.\DISPLAY2", MainId, Main, true), Mon(@"\\.\DISPLAY3", "x", Left) });
        Assert.Equal(new[] { @"\\.\DISPLAY3", @"\\.\DISPLAY2", @"\\.\DISPLAY1" }, list.Select(m => m.DeviceName));
    }

    [Theory]
    [InlineData(3840, 0, "right")]
    [InlineData(-3840, 0, "left")]
    [InlineData(0, -2160, "above")]
    [InlineData(0, 2160, "below")]
    [InlineData(0, 0, "")]
    public void Relative_Direction(int x, int y, string expected) =>
        Assert.Equal(expected, DisplayRule.Relative(new Rectangle(x, y, 3840, 2160), Main));

    [Fact]
    public void DeviceNumbersSwapped_SameMonitorById()
    {
        // 入力切替の後に \\.\DISPLAY1 と DISPLAY2 が入れ替わった
        var before = new[] { Mon(@"\\.\DISPLAY2", MainId, Main, true), Mon(@"\\.\DISPLAY1", SubId, Right) };
        var setting = DisplayRule.ToSetting(before[1], before);
        var after = new[] { Mon(@"\\.\DISPLAY1", MainId, Main, true), Mon(@"\\.\DISPLAY2", SubId, Right) };
        Assert.Equal(@"\\.\DISPLAY2", DisplayRule.Resolve(setting, after)!.DeviceName);
    }

    [Fact]
    public void IdNotFound_FallsBackToDirection()
    {
        var before = new[] { Mon(@"\\.\DISPLAY1", MainId, Main, true), Mon(@"\\.\DISPLAY2", SubId, Right) };
        var setting = DisplayRule.ToSetting(before[1], before);
        // 別のポートに差し替えて Id が変わった。左にも 1 台あるが、右側のものを選ぶ
        var after = new[] { Mon(@"\\.\DISPLAY3", "x", Left), Mon(@"\\.\DISPLAY1", MainId, Main, true), Mon(@"\\.\DISPLAY4", "other", Right) };
        Assert.Equal(@"\\.\DISPLAY4", DisplayRule.Resolve(setting, after)!.DeviceName);
    }

    [Fact]
    public void Disconnected_ReturnsNull()
    {
        var before = new[] { Mon(@"\\.\DISPLAY1", MainId, Main, true), Mon(@"\\.\DISPLAY2", SubId, Right) };
        var setting = DisplayRule.ToSetting(before[1], before);
        Assert.Null(DisplayRule.Resolve(setting, new[] { Mon(@"\\.\DISPLAY1", MainId, Main, true) }));
        Assert.Null(DisplayRule.Resolve(setting, new[] { Mon(@"\\.\DISPLAY1", MainId, Main, true), Mon(@"\\.\DISPLAY3", "y", Above) }));
    }

    [Fact]
    public void NoIdAvailable_UsesDirection()
    {
        // QueryDisplayConfig が使えず Id が空
        var before = new[] { Mon(@"\\.\DISPLAY1", "", Main, true), Mon(@"\\.\DISPLAY2", "", Left) };
        var setting = DisplayRule.ToSetting(before[1], before);
        var after = new[] { Mon(@"\\.\DISPLAY2", "", Main, true), Mon(@"\\.\DISPLAY1", "", Left) };
        Assert.Equal(@"\\.\DISPLAY1", DisplayRule.Resolve(setting, after)!.DeviceName);
    }

    [Fact]
    public void PrimaryAndAuto()
    {
        var mons = new[] { Mon(@"\\.\DISPLAY2", MainId, Main, true), Mon(@"\\.\DISPLAY1", SubId, Right) };
        Assert.Null(DisplayRule.Resolve("", mons));
        Assert.Equal(@"\\.\DISPLAY2", DisplayRule.Resolve("primary", mons)!.DeviceName);
    }

    [Fact]
    public void OldFormat_DeviceName()
    {
        var mons = new[] { Mon(@"\\.\DISPLAY2", MainId, Main, true), Mon(@"\\.\DISPLAY1", SubId, Right) };
        Assert.Equal(SubId, DisplayRule.Resolve(@"\\.\display1", mons)!.Id);
        Assert.Equal(@"\\.\DISPLAY1", DisplayRule.SavedName(@"\\.\DISPLAY1"));
    }

    [Fact]
    public void SavedName_FromSetting()
    {
        var mons = new[] { Mon(@"\\.\DISPLAY1", MainId, Main, true), Mon(@"\\.\DISPLAY2", SubId, Right, name: "A|B") };
        Assert.Equal("A|B", DisplayRule.SavedName(DisplayRule.ToSetting(mons[1], mons)));
    }
}

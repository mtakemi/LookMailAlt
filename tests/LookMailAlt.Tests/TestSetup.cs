using System.Runtime.CompilerServices;
using System.Text;
using MimeKit;

namespace LookMailAlt.Tests;

internal static class TestSetup
{
    /// <summary>INI (Shift_JIS) を読むため。本体では Program.cs で登録している</summary>
    [ModuleInitializer]
    internal static void Init() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>"Name: value\r\n..." 形式のヘッダ文字列から HeaderList を作る</summary>
    public static HeaderList Headers(string raw)
    {
        if (!raw.EndsWith("\r\n")) raw += "\r\n";
        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(raw + "\r\n"));
        return HeaderList.Load(ms);
    }

    public static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "LookMailAltTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}

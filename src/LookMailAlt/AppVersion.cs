using System.Reflection;

namespace LookMailAlt;

/// <summary>
/// 画面に出すバージョン (About)。
/// AssemblyVersion (1.2.3.0) ではベータ版 (1.2.3-beta.1) と正式版の区別がつかないので、InformationalVersion を使う。
/// CI (GitHub Actions) のビルドでは git のコミット SHA が "+..." として付くので、その部分は表示しない。
/// </summary>
public static class AppVersion
{
    public static string Display(Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var fromInfo = FromInformational(info);
        if (fromInfo != null) return fromInfo;
        return assembly.GetName().Version?.ToString(3) ?? "";
    }

    /// <summary>"1.2.3-beta.1+abc123" → "1.2.3-beta.1"。空なら null。</summary>
    public static string? FromInformational(string? informational)
    {
        if (string.IsNullOrWhiteSpace(informational)) return null;
        var plus = informational.IndexOf('+');
        var v = (plus >= 0 ? informational[..plus] : informational).Trim();
        return v.Length == 0 ? null : v;
    }
}

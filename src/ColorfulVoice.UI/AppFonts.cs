using System;
using System.Globalization;
using Avalonia.Media;

namespace ColorfulVoice;

/// <summary>
/// 字体配置（桌面与 Android 共用）。
///
/// 为什么必须显式配：<c>App.axaml</c> 里那个 FontFamily 字符串原本写成
/// <c>"avares://…#Google Sans Flex, avares://…#Noto Sans SC"</c>，
/// 两个 <c>avares://</c> 带两个 <c>#</c>，Avalonia 解析时会切错 source 与 family。
/// 桌面碰巧还能显示，是因为最后回退到了系统字体；Android 的字体族名不一样，
/// 就直接不显示中文了。
///
/// 这里改由 <see cref="FontManagerOptions"/> 统一声明：
/// 一个 source（<c>Assets/Fonts</c> 目录）+ 明确的 family 名列表，
/// 不依赖字符串拼接的歧义解析。
/// </summary>
public static class AppFonts
{
    /// <summary>字体所在目录（avares 资源根）。</summary>
    public const string SourceRoot = "avares://ColorfulVoice.UI/Assets/Fonts";

    /// <summary>拉丁/数字用 Google Sans Flex。</summary>
    public static readonly FontFamily Sans =
        new($"{SourceRoot}#Google Sans Flex");

    /// <summary>中文用 Noto Sans SC（含完整 CJK 覆盖，8.3MB）。</summary>
    public static readonly FontFamily Cjk =
        new($"{SourceRoot}#Noto Sans SC");

    /// <summary>
    /// 注册给 AppBuilder 的字体选项。
    /// 默认族用 Noto Sans SC：它同时覆盖拉丁与中日韩，
    /// 缺少 Google Sans Flex 的几何感但保证任何字符都能显示。
    /// </summary>
    public static FontManagerOptions Options { get; } = new()
    {
        DefaultFamilyName = $"{SourceRoot}#Noto Sans SC",
        FontFallbacks = new[]
        {
            new FontFallback { FontFamily = Sans },
            new FontFallback { FontFamily = Cjk },
        },
    };

    /// <summary>
    /// 运行时自检：把字体解析结果写成一行，供 Android 启动日志记录。
    /// 中文空白时，看这一行就能判断是「字体没加载」还是「回退没生效」。
    /// </summary>
    public static string Describe()
    {
        try
        {
            var manager = FontManager.Current;
            var hasSans = manager.TryGetGlyphTypeface(new Typeface(Sans), out var sans);
            var hasCjk = manager.TryGetGlyphTypeface(new Typeface(Cjk), out var cjk);

            // Google Sans Flex 没有 CJK 字形，靠回退解析；解析不到就是空白。
            var hitOk = manager.TryMatchCharacter(
                '歌', FontStyle.Normal, FontWeight.Normal, FontStretch.Normal,
                Sans, CultureInfo.InvariantCulture, out var matched);
            var matchedName = hitOk ? matched.GlyphTypeface?.FamilyName ?? "(null)" : "(none)";

            var sansName = hasSans ? sans?.FamilyName ?? "(null)" : "MISS";
            var cjkName = hasCjk ? cjk?.FamilyName ?? "(null)" : "MISS";
            return $"fonts: sans={sansName} cjk={cjkName} fallback('歌')={matchedName}";
        }
        catch (Exception ex)
        {
            return "fonts: 自检失败 " + ex.GetType().Name;
        }
    }
}

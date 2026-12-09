using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using NanoFish.Interop;

namespace ColorfulVoice.Views;

/// <summary>
/// 关于页：一张几乎占满全屏的圆角黑底海报（标题 + 洪崖洞线稿），
/// 其余信息（支持格式、开源组件、数据目录）排在海报卡片下方。
///
/// 线稿由 <see cref="Controls.HongyaSketch"/> 代码绘制，不使用图片资源。
/// </summary>
public partial class AboutView : UserControl
{
    /// <summary>0.1.0 Preview 的代号。</summary>
    public const string Codename = "Hongya";

    /// <summary>海报卡在宽屏下的高度占比与上下限。</summary>
    private const double PosterHeightRatio = 0.78;
    private const double PosterMinHeight = 360;
    private const double PosterMaxHeight = 720;

    /// <summary>插画的宽高比（洪崖洞竖构图，约 0.72）。</summary>
    private const double ArtAspect = 325.3 / 452.2;

    public AboutView()
    {
        InitializeComponent();

        // 版本号取自程序集（csproj 的 Version），代号固定写在标题里
        var version = typeof(AboutView).Assembly.GetName().Version;
        VersionText.Text = version is null
            ? $"0.1.0 Preview ({Codename})"
            : $"{version.Major}.{version.Minor}.{version.Build} Preview ({Codename})";

        try
        {
            EngineChip.Text = $"NanoFish {NanoFish.Interop.NanoFish.Version}";
        }
        catch (Exception ex)
        {
            EngineChip.Text = $"NanoFish 未加载（{ex.GetType().Name}）";
        }

        var avalonia = typeof(Avalonia.Application).Assembly.GetName().Version;
        HostChip.Text = $"Avalonia {avalonia?.ToString(2) ?? "?"} · Arc";

        try
        {
            using var probe = new AudioPlayback();
            AudioChip.Text = probe.IsNullBackend ? "miniaudio · null 后端" : "miniaudio · AAudio";
        }
        catch
        {
            AudioChip.Text = "miniaudio · 不可用";
        }

        var appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ColorfulVoice");
        PathsText.Text = appData;
        ProjectsText.Text = $"工程：{Path.Combine(appData, "projects")}";

        SizeChanged += (_, _) => UpdateLayoutMode();
        AttachedToVisualTree += (_, _) => UpdateLayoutMode();
    }

    /// <summary>
    /// 海报卡高度按窗口高度取比例（"几乎占满全屏"），并夹在上下限之间；
    /// 窄屏时线稿会压到文字上，加一层暗化保证可读。
    /// </summary>
    private void UpdateLayoutMode()
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        var narrow = w < 720;

        // 卡片高度：宽屏占窗口约 78%；窄屏内容只有标题 + 底部线稿，按比例收一些，
        // 否则中间会留出大片空白
        var ratio = narrow ? 0.62 : PosterHeightRatio;
        var target = Math.Clamp(h * ratio, PosterMinHeight, PosterMaxHeight);
        PosterCard.Height = target;

        // 窄屏时线稿在文字下方，用一层半透明暗化保证可读；
        // 宽屏线稿在右侧、文字在左侧，无需暗化。
        // TextScrim 是宽屏用来把左侧文字与右侧线稿隔开的实心渐变，
        // 窄屏卡片宽度小于它的固定宽度，会把整张卡盖黑，必须关掉。
        Skrim.Opacity = narrow ? 0.42 : 0;
        TextScrim.IsVisible = !narrow;
        PosterBlock.VerticalAlignment = narrow
            ? Avalonia.Layout.VerticalAlignment.Top
            : Avalonia.Layout.VerticalAlignment.Center;
        PosterBlock.Margin = narrow
            ? new Thickness(24, 48, 24, 0)
            : new Thickness(36, 0, 36, 0);

        PosterBlock.MaxWidth = narrow ? 420 : 540;

        TitleText.FontSize = narrow ? 34 : 56;
        VersionText.FontSize = narrow ? 16 : 23;

        // 窄屏：线稿贴满卡片宽度、只占下半部，避免压住正文
        if (narrow)
        {
            var cardWidth = Math.Max(200, w - 40); // 减去左右外边距
            // 窄屏：插画靠右、只占下半卡，左侧留给标题；竖构图比例不变，不裁切
            var artWidth = cardWidth * 0.8;
            Sketch.Width = artWidth;
            Sketch.Height = artWidth / ArtAspect;
            Sketch.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
            Sketch.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom;
            Sketch.Margin = new Thickness(0, 0, 0, -10);
        }
        else
        {
            // 插画是竖构图（约 0.72 : 1），按卡片高度定尺寸，右侧贴边、底部出血
            var artHeight = target * 0.96;
            Sketch.Width = artHeight * ArtAspect;
            Sketch.Height = artHeight;
            Sketch.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
            Sketch.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom;
            Sketch.Margin = new Thickness(0, 0, 26, -26);
        }
    }
}

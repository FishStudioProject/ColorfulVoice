using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using NanoFish.Interop;

namespace ColorfulVoice.Views;

/// <summary>
/// 关于页：海报式布局（黑底 + 洪崖洞线稿），版本代号 Hongya。
/// 线稿由 <see cref="Controls.HongyaSketch"/> 代码绘制，不使用图片资源。
/// </summary>
public partial class AboutView : UserControl
{
    /// <summary>0.1.0 Preview 的代号。</summary>
    public const string Codename = "Hongya";

    /// <summary>自绘页头的返回按钮触发；宿主用它关闭浮层。</summary>
    public event Action? BackRequested;

    private void OnBackClick(object? sender, RoutedEventArgs e) => BackRequested?.Invoke();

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
        PathsText.Text = $"数据目录：{appData}";

        SizeChanged += (_, _) => UpdateLayoutMode();
        AttachedToVisualTree += (_, _) => UpdateLayoutMode();
    }

    /// <summary>
    /// 窄屏（手机）时线稿会压到文字下面：把标题区上移、底部信息压缩，
    /// 并加一层暗化保证可读性；宽屏保持参考图那种"左文右图"的海报感。
    /// </summary>
    private void UpdateLayoutMode()
    {
        var narrow = Bounds.Width > 0 && Bounds.Width < 720;

        Skrim.Opacity = narrow ? 0.62 : 0;

        MainBlock.Margin = narrow
            ? new Thickness(28, 0, 24, 0)
            : new Thickness(48, 0, 0, 0);
        MainBlock.VerticalAlignment = narrow
            ? Avalonia.Layout.VerticalAlignment.Top
            : Avalonia.Layout.VerticalAlignment.Center;

        FooterBlock.Margin = narrow
            ? new Thickness(28, 0, 24, 22)
            : new Thickness(48, 0, 48, 26);

        // 窄屏让标题离顶部远一点，避开返回按钮
        MainBlock.TranslatePoint(default, this);
        TitleSpacer.Height = narrow ? 88 : 0;
    }
}

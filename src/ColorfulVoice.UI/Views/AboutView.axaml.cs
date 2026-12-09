using System;
using System.IO;
using Avalonia.Controls;
using NanoFish.Interop;

namespace ColorfulVoice.Views;

/// <summary>关于页：版本、组成、支持的格式与数据目录。</summary>
public partial class AboutView : UserControl
{
    public AboutView()
    {
        InitializeComponent();

        // 版本号取自程序集（csproj 的 Version），不写死
        var version = typeof(AboutView).Assembly.GetName().Version;
        VersionText.Text = version is null
            ? "Preview"
            : $"Preview · {version.Major}.{version.Minor}.{version.Build}";

        try
        {
            EngineText.Text = $"Rust 引擎（cdylib / C ABI）· {NanoFish.Interop.NanoFish.Version}";
        }
        catch (Exception ex)
        {
            EngineText.Text = $"Rust 引擎（cdylib / C ABI）· 未加载（{ex.GetType().Name}）";
        }

        var avalonia = typeof(Avalonia.Application).Assembly.GetName().Version;
        HostText.Text = $"Avalonia {avalonia?.ToString(3) ?? "?"} + TKCode.Arc";

        try
        {
            using var probe = new AudioPlayback();
            AudioText.Text = probe.IsNullBackend
                ? "miniaudio · null 后端（本机没有可用声卡）"
                : "miniaudio · AAudio / OpenSL";
        }
        catch
        {
            AudioText.Text = "miniaudio · 不可用";
        }

        var appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ColorfulVoice");
        PathsText.Text = $"数据目录：{appData}";
    }
}

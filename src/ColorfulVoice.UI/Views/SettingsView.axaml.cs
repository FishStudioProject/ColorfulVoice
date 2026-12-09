using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using ColorfulVoice.Services;
using NanoFish.Interop;

namespace ColorfulVoice.Views;

/// <summary>
/// 设置页。每个控件都直接改 <see cref="AppSettings"/> 并落盘，
/// 同时把变化通知给宿主（音量、循环、呼吸、吸附都真的生效）。
/// </summary>
public partial class SettingsView : UserControl
{
    private static readonly long[] SnapSteps = [480, 240, 120, 60, 30, 15];
    private static readonly string[] SnapNames = ["1/1", "1/2", "1/4", "1/8", "1/16", "1/32"];

    private bool _loading = true;

    /// <summary>吸附单位变化（tick）。</summary>
    public event Action<long>? SnapChanged;

    /// <summary>音量变化（0..1 增益）。</summary>
    public event Action<float>? VolumeChanged;

    /// <summary>循环开关变化。</summary>
    public event Action<bool>? LoopChanged;

    /// <summary>呼吸音开关变化。</summary>
    public event Action<bool>? BreathChanged;

    public SettingsView()
    {
        InitializeComponent();
        LoadFromSettings();
        _loading = false;
    }

    private void LoadFromSettings()
    {
        var s = AppSettings.Current;
        SnapValue.Text = SnapName(s.SnapTicks);
        VolumeSlider.Value = s.Volume;
        VolumeValue.Text = $"{s.Volume}%";
        LoopSwitch.IsChecked = s.Loop;
        BreathSwitch.IsChecked = s.BreathEnabled;
        AutoFitSwitch.IsChecked = s.AutoFit;

        EngineText.Text = $"引擎版本 {NanoFish.Interop.NanoFish.Version} · 采样率 48 kHz";
        AudioBackendText.Text = DescribeAudio();
    }

    private static string DescribeAudio()
    {
        try
        {
            using var probe = new AudioPlayback();
            return probe.IsNullBackend
                ? "音频后端：null（没有可用声卡，播放头仍会走动）"
                : "音频后端：已就绪（miniaudio）";
        }
        catch (Exception ex)
        {
            return $"音频后端：不可用（{ex.Message}）";
        }
    }

    private static string SnapName(long ticks)
    {
        var i = Array.IndexOf(SnapSteps, ticks);
        return i >= 0 ? SnapNames[i] : $"{ticks} tick";
    }

    private void OnSnapCycle(object? sender, RoutedEventArgs e)
    {
        var s = AppSettings.Current;
        var i = Math.Max(0, Array.IndexOf(SnapSteps, s.SnapTicks));
        i = (i + 1) % SnapSteps.Length;
        s.SnapTicks = SnapSteps[i];
        s.Save();
        SnapValue.Text = SnapNames[i];
        SnapChanged?.Invoke(s.SnapTicks);
        HintText.Text = $"吸附单位已设为 {SnapNames[i]} 拍";
    }

    private void OnVolumeChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        var value = (int)Math.Round(e.NewValue);
        VolumeValue.Text = $"{value}%";
        if (_loading)
        {
            return;
        }
        var s = AppSettings.Current;
        s.Volume = value;
        s.Save();
        VolumeChanged?.Invoke(s.Gain);
    }

    private void OnLoopToggle(object? sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }
        var on = LoopSwitch.IsChecked == true;
        var s = AppSettings.Current;
        s.Loop = on;
        s.Save();
        LoopChanged?.Invoke(on);
    }

    private void OnBreathToggle(object? sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }
        var on = BreathSwitch.IsChecked == true;
        var s = AppSettings.Current;
        s.BreathEnabled = on;
        s.Save();
        BreathChanged?.Invoke(on);
    }

    private void OnAutoFitToggle(object? sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }
        var s = AppSettings.Current;
        s.AutoFit = AutoFitSwitch.IsChecked == true;
        s.Save();
    }

    private void OnReset(object? sender, RoutedEventArgs e)
    {
        AppSettings.Current.Reset();
        _loading = true;
        LoadFromSettings();
        _loading = false;
        SnapChanged?.Invoke(AppSettings.Current.SnapTicks);
        VolumeChanged?.Invoke(AppSettings.Current.Gain);
        LoopChanged?.Invoke(AppSettings.Current.Loop);
        BreathChanged?.Invoke(AppSettings.Current.BreathEnabled);
        HintText.Text = "已恢复默认设置";
    }
}

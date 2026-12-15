using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ColorfulVoice.Views;

/// <summary>速度（BPM）编辑浮层。</summary>
public partial class TempoWindow : UserControl
{
    /// <summary>浮层关闭时触发（true = 确认）。</summary>
    public event Action<bool>? Closed;

    /// <summary>确认后的 BPM（未确认时保持原值）。</summary>
    public double Tempo { get; private set; }

    public TempoWindow(double current)
    {
        InitializeComponent();
        Tempo = current;
        TempoBox.Value = (decimal)Math.Clamp(current, 20, 300);
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        var value = (double)(TempoBox.Value ?? (decimal)Tempo);
        Tempo = Math.Clamp(Math.Round(value, 1), 20, 300);
        Closed?.Invoke(true);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Closed?.Invoke(false);
}

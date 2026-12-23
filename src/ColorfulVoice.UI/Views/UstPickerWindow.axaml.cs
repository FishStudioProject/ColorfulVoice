using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ColorfulVoice.Views;

/// <summary>压缩包里含多个 .ust 时让用户选一个。</summary>
public partial class UstPickerWindow : UserControl
{
    /// <summary>浮层关闭时触发（true = 确认）。</summary>
    public event Action<bool>? Closed;

    /// <summary>确认后选中的候选（相对 zip 根的路径）。</summary>
    public string? Picked { get; private set; }

    public UstPickerWindow(IEnumerable<string> candidates, string? preselect = null)
    {
        InitializeComponent();
        var rows = candidates.ToList();
        UstList.ItemsSource = rows;
        var index = preselect is null
            ? 0
            : rows.FindIndex(c => string.Equals(c, preselect, StringComparison.OrdinalIgnoreCase));
        UstList.SelectedIndex = index < 0 ? 0 : index;
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        Picked = UstList.SelectedItem as string;
        Closed?.Invoke(Picked is not null);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Closed?.Invoke(false);
}

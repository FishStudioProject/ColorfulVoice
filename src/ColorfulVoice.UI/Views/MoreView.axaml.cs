using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ColorfulVoice.Views;

public partial class MoreView : UserControl
{
    public MoreView()
    {
        InitializeComponent();
    }

    public event Action? BackRequested;
    public event Action? VoicebankRequested;
    public event Action? SettingsRequested;
    public event Action? AboutRequested;

    private void OnBackClick(object? sender, RoutedEventArgs e) => BackRequested?.Invoke();

    private void OnVoicebankClick(object? sender, RoutedEventArgs e) => VoicebankRequested?.Invoke();

    private void OnSettingsClick(object? sender, RoutedEventArgs e) => SettingsRequested?.Invoke();

    private void OnAboutClick(object? sender, RoutedEventArgs e) => AboutRequested?.Invoke();
}

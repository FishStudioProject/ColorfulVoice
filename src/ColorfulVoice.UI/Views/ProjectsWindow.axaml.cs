using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using NanoFish.Interop;

namespace ColorfulVoice.Views;

public partial class ProjectsWindow : UserControl
{
    /// <summary>浮层关闭时触发（true = 确认）。</summary>
    public event Action<bool>? Closed;

    public event Action<string>? OpenRequested;

    public ProjectsWindow()
    {
        InitializeComponent();
        ProjectList.ItemsSource = RecentProjects.Items.ToList();
        ProjectList.DoubleTapped += OnListDoubleTapped;
    }

    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ProjectList.SelectedItem is RecentProject p)
        {
            OpenRequested?.Invoke(p.Path);
            Closed?.Invoke(true);
        }
    }

    private void OnOpenItemClick(object? sender, RoutedEventArgs e)
    {
        if (Selected() is { } p)
        {
            OpenRequested?.Invoke(p.Path);
            Closed?.Invoke(true);
        }
    }

    private async void OnExportItemClick(object? sender, RoutedEventArgs e)
    {
        if (Selected() is not { } project)
        {
            return;
        }
        try
        {
            var isProject = project.Path.EndsWith(".cvproj", StringComparison.OrdinalIgnoreCase);
            string oto;
            string voiceDir;
            AudioBuffer pcm;

            if (isProject)
            {
                // .cvproj 是 JSON，不是 UST——之前直接丢给 RenderUst 会解析失败。
                // 这里按工程里存的音符/速度/音源渲染，与编辑器里「导出 WAV…」一致。
                var loaded = Services.ProjectFile.Load(project.Path);
                var (notes, extras) = loaded.ToEditor();
                var resolvedOto = loaded.OtoPath is not null && System.IO.File.Exists(loaded.OtoPath)
                    ? loaded.OtoPath
                    : ResolveLibraryOto();
                if (resolvedOto is null)
                {
                    HintText.Text = "这个工程没有可用音源，无法渲染";
                    return;
                }
                oto = resolvedOto;
                voiceDir = System.IO.Path.GetDirectoryName(oto)!;
                var data = Services.NoteDataBuilder.Build(notes, extras);
                pcm = NanoFish.Interop.NanoFish.RenderNotes(data, (float)loaded.Tempo, oto, voiceDir);
            }
            else
            {
                var dir = System.IO.Path.GetDirectoryName(project.Path)!;
                oto = new[] { System.IO.Path.Combine(dir, "oto.ini"), System.IO.Path.Combine(dir, "voicebank", "oto.ini") }
                    .FirstOrDefault(System.IO.File.Exists)
                    ?? ResolveLibraryOto()
                    ?? string.Empty;
                if (oto.Length == 0)
                {
                    HintText.Text = "这个工程找不到 oto.ini，无法渲染";
                    return;
                }
                voiceDir = System.IO.Path.GetDirectoryName(oto)!;
                pcm = NanoFish.Interop.NanoFish.RenderUst(project.Path, oto, voiceDir);
            }

            using (pcm)
            {
                var file = await (TopLevel.GetTopLevel(this)?.StorageProvider ?? throw new InvalidOperationException("no storage"))!.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "导出 WAV",
                    SuggestedFileName = project.Name + ".wav",
                    DefaultExtension = "wav",
                });
                if (file is null)
                {
                    return;
                }
                var temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "colorfulvoice-export.wav");
                WavWriter.Save(temp, pcm.Samples, (int)pcm.SampleRate);
                await Services.FileStaging.WriteBackAsync(file, temp);
                HintText.Text = $"已导出 {file.Name}";
            }
        }
        catch (Exception ex)
        {
            HintText.Text = $"导出失败：{ex.Message}";
        }
    }

    private void OnRemoveItemClick(object? sender, RoutedEventArgs e)
    {
        if (Selected() is { } p)
        {
            RecentProjects.Remove(p.Path);
            ProjectList.ItemsSource = RecentProjects.Items.ToList();
        }
    }

    private RecentProject? Selected() => ProjectList.SelectedItem as RecentProject;

    /// <summary>工程目录里没有音源时，回退到音源库里当前选中的音源。</summary>
    private static string? ResolveLibraryOto()
    {
        var current = Services.VoicebankStore.Current;
        return current is not null && System.IO.File.Exists(current.OtoPath) ? current.OtoPath : null;
    }
}

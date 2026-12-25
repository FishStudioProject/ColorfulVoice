using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using ColorfulVoice.Controls;
using ColorfulVoice.Services;
using NanoFish.Interop;

namespace ColorfulVoice.Views;

public partial class MainView : UserControl
{
    private AudioBuffer? _rendered;
    /// <summary>与 <see cref="_rendered"/> 对应的内容指纹；相同说明未改动，可直接复用 PCM。</summary>
    private ulong _renderedKey;
    private bool _hasRendered;
    private float _renderedPeak;
    private string _renderedWarnings = string.Empty;
    /// <summary>实际调用引擎渲染的次数（测试用来确认「未改动不重新渲染」）。</summary>
    private int _renderCount;
    private AudioPlayback? _player;

    /// <summary>当前播放进度（秒）：进度条拖动/播放计时都会改它，起播时从这里开始。</summary>
    private double _seekSeconds;

    /// <summary>已渲染音频的总时长（秒），进度条 Maximum 用。</summary>
    private double _durationSeconds;

    /// <summary>程序内部刷新进度条时置位，避免把刷新当成用户拖动。</summary>
    private bool _syncingSeek;
    private readonly Avalonia.Threading.DispatcherTimer _playTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private string? _ustPath;
    private string? _otoPath;
    private string? _voiceDir;
    /// <summary>当前 .cvproj 工程路径（null = 还没存过）。</summary>
    private string? _projectPath;

    /// <summary>有未保存的编辑（标题上显示 *）。</summary>
    private bool _dirty;
    private readonly List<PianoNote> _notes = new();
    private readonly Dictionary<int, string> _extras = new();

    private IStorageProvider StorageProvider =>
        TopLevel.GetTopLevel(this)?.StorageProvider
        ?? throw new InvalidOperationException("没有可用的 StorageProvider");

    public MainView()
    {
        InitializeComponent();

#if TEXT_WATERMARK
        // 编译期水印（-p:TextWatermark=true / scripts/build.sh release text_watermark）
        Watermark.IsVisible = true;
        // 给水印让出底部空间，免得盖住编辑器的播放控制条
        Editor.Margin = new Avalonia.Thickness(16, 16, 16, 46);
#endif

        Home.NewProject += OnNewProject;
        Home.ContinueProject += OnContinueProject;
        Home.ImportProject += async () => await PickAndOpenUst();
        More.BackRequested += ShowHome;
        More.VoicebankRequested += () => OnBankClick(this, new RoutedEventArgs());
        More.SettingsRequested += OnSettingsRequested;
        More.AboutRequested += OnAboutRequested;
        ApplyStartupSettings();

        BuildDemoNotes();
        Roll.Notes = _notes;
        Roll.NoteCreated += _ => StatusText.Text = string.Empty;
        // 卷帘里的空格键走宿主的真实试听（卷帘自己不再跑无声播放头）
        Roll.PlayRequested += TogglePlayback;
        Roll.NotesChanged += () =>
        {
            InvalidateRender();
            _dirty = true;
            UpdateHeaderInfo();
        };
        UpdateHeaderInfo();
        AttachedToVisualTree += (_, _) => Roll.FitToNotes();

        CheckEngine();

        SizeChanged += (_, _) => UpdateResponsiveChrome();

        _playTimer.Tick += OnPlayTimer;

        DetachedFromVisualTree += (_, _) =>
        {
        };
    }

    /// <summary>先放一段 demo 旋律，等 UST 加载接进 UI 后再换成真实工程。</summary>
    private void BuildDemoNotes()
    {
        string[] lyrics = ["a", "i", "u", "e", "o", "a", "i", "u"];
        int[] pitches = [60, 62, 64, 65, 67, 69, 71, 72];
        for (var i = 0; i < lyrics.Length; i++)
        {
            _notes.Add(new PianoNote
            {
                Id = i,
                StartTick = i * 240L,
                LengthTicks = 240,
                NoteNum = pitches[i],
                Lyric = lyrics[i],
            });
        }
    }

    private bool _compactChrome;

    private void UpdateResponsiveChrome()
    {
        var compact = Bounds.Width > 0 && Bounds.Width < 780;
        if (compact == _compactChrome)
        {
            return;
        }
        _compactChrome = compact;
        HeaderGrid.RowDefinitions = new RowDefinitions(compact ? "Auto,Auto" : "Auto");
        Grid.SetRow(Toolbar, compact ? 1 : 0);
        Grid.SetColumn(Toolbar, compact ? 0 : 1);
        Grid.SetColumnSpan(Toolbar, compact ? 2 : 1);
        Toolbar.HorizontalAlignment = compact ? Avalonia.Layout.HorizontalAlignment.Left : Avalonia.Layout.HorizontalAlignment.Right;
        Toolbar.Margin = compact ? new Avalonia.Thickness(0, 8, 0, 0) : default;
        if (compact)
        {
            Toolbar.Classes.Add("compact");
        }
        else
        {
            Toolbar.Classes.Remove("compact");
        }

        // 窄屏只留"主页 / 预览 / ⋯"
        MoreButton.IsVisible = true;
        SaveProjectButton.IsVisible = !compact;
        OpenProjectButton.IsVisible = !compact;
        TitleBlock.Margin = compact ? new Avalonia.Thickness(0, 0, 0, 0) : default;
    }
    /// <summary>把持久化的设置应用到当前会话（吸附、循环、呼吸音）。</summary>
    private void ApplyStartupSettings()
    {
        var s = AppSettings.Current;
        ApplySnap(s.SnapTicks);
        _loop = s.Loop;
        MarkActive(LoopButton, s.Loop);
        if (s.BreathEnabled)
        {
            NanoFish.Interop.NanoFish.SetBreathAlias("br");
        }
    }

    private async void OnSettingsRequested()
    {
        var view = new Views.SettingsView();
        view.SnapChanged += ApplySnap;
        view.VolumeChanged += gain =>
        {
            if (_player is not null)
            {
                _player.Gain = gain;
            }
        };
        view.LoopChanged += SetLoop;
        view.BreathChanged += SetBreath;
        await ShowOverlayAsync(view, "设置");
    }

    private async void OnAboutRequested()
    {
        await ShowOverlayAsync(new Views.AboutView(), "关于");
    }

    private void OnBackClick(object? sender, RoutedEventArgs e) => ShowHome();

    private void OnNewProject()
    {
        _notes.Clear();
        _extras.Clear();
        _projectPath = null;
        _ustPath = null;
        _dirty = false;
        Roll.Notes = _notes;
        Roll.ClearHistory();
        InvalidateRender();

        // 新工程没有 UST 可继承音源：直接用音源库里上次选的音源，
        // 否则新建后按播放只会得到「当前工程没有音源路径」。
        if (_otoPath is null)
        {
            var current = Services.VoicebankStore.Current;
            if (current is not null && System.IO.File.Exists(current.OtoPath))
            {
                _otoPath = current.OtoPath;
                _voiceDir = System.IO.Path.GetDirectoryName(current.OtoPath);
            }
        }

        UpdateHeaderInfo();
        StatusText.Text = string.Empty;
        ShowEditor();
    }

        private TaskCompletionSource<bool>? _overlayResult;

    private async Task<bool> ShowOverlayAsync(Control view, string title, bool ownHeader = false)
    {
        OverlayTitle.Text = title;
        OverlayContent.Content = view;
        // 自绘页（如关于页）自己画背景与返回按钮，隐藏统一页头并去掉内边距
        OverlayHeader.IsVisible = !ownHeader;
        OverlayContent.Margin = ownHeader ? default : new Avalonia.Thickness(16, 0, 16, 16);
        Overlay.Background = ownHeader
            ? Avalonia.Media.Brushes.Black
            : Avalonia.Media.Brushes.White;
        if (TabBar is not null)
        {
            TabBar.IsVisible = false; // 浮层盖住整页时隐藏底部导航
        }
        Overlay.IsVisible = true;
        _overlayResult = new TaskCompletionSource<bool>();

        switch (view)
        {
            case Views.BankWindow b: b.Closed += CloseOverlay; break;
            case Views.ProjectsWindow p: p.Closed += CloseOverlay; break;
            case Views.NotePropertiesWindow n: n.Closed += CloseOverlay; break;
            case Views.TempoWindow t: t.Closed += CloseOverlay; break;
            case Views.LyricsWindow l: l.Closed += CloseOverlay; break;
            case Views.UstPickerWindow u: u.Closed += CloseOverlay; break;
            // 设置页只读或即时生效，用浮层左上角返回关闭
            case Views.SettingsView:
                break;
            case Views.AboutView:
                break;
        }

        return await _overlayResult.Task;
    }

    private void CloseOverlay(bool result)
    {
        Overlay.IsVisible = false;
        OverlayContent.Content = null;
        if (TabBar is not null)
        {
            TabBar.IsVisible = Home.IsVisible || More.IsVisible;
        }
        _overlayResult?.TrySetResult(result);
        _overlayResult = null;
    }

    private void OnOverlayClose(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => CloseOverlay(false);

    private async void OnContinueProject()
    {
        var view = new ProjectsWindow();
        view.OpenRequested += path =>
        {
            if (path.EndsWith(".cvproj", StringComparison.OrdinalIgnoreCase))
            {
                OpenProject(path);
            }
            else
            {
                OpenUst(path);
                ShowEditor();
            }
        };
        await ShowOverlayAsync(view, "最近项目");
    }

    public void ShowMorePage() => ShowMore();

    /// <summary>无头截图用：直接打开设置 / 关于浮层。</summary>
    public async void ShowSettingsPage()
    {
        ShowMore();
        OnSettingsRequested();
        await Task.CompletedTask;
    }

    /// <summary>无头截图用：直接打开关于浮层。</summary>
    public async void ShowAboutPage()
    {
        ShowMore();
        OnAboutRequested();
        await Task.CompletedTask;
    }

    private void OnTabSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // XAML 初始化 SelectedIndex 时字段还没赋值，这里用 sender 判断
        if (sender is not SelectingItemsControl list || list.SelectedIndex < 0)
        {
            return;
        }
        if (list.SelectedIndex == 0)
        {
            ShowHome();
        }
        else
        {
            ShowMore();
        }
    }

    private void ShowMore()
    {
        if (Home is null || More is null)
        {
            return;
        }
        // 离开编辑器要停掉试听：早先只切可见性，播放器还在后台放，
        // 回到主页/更多页时音乐继续响。
        StopPlayback();
        if (TabBar is not null)
        {
            TabBar.SelectedIndex = 1;
            TabBar.IsVisible = true;
        }
        Home.IsVisible = false;
        Editor.IsVisible = false;
        More.IsVisible = true;
    }

    private void ShowHome()
    {
        if (Home is null || More is null)
        {
            return; // XAML 初始化期间字段尚未赋值
        }
        StopPlayback();   // 回主页时停止试听（播放头也复位）
        if (TabBar is not null)
        {
            TabBar.SelectedIndex = 0;
            TabBar.IsVisible = true;
        }
        More.IsVisible = false;
        Editor.IsVisible = false;
        Home.IsVisible = true;
    }

    private void ShowEditor()
    {
        StopPlayback();
        if (TabBar is not null)
        {
            TabBar.IsVisible = false;
        }
        Home.IsVisible = false;
        More.IsVisible = false;
        Editor.IsVisible = true;
        if (AppSettings.Current.AutoFit)
        {
            Roll.FitToNotes();
        }
        UpdateHeaderInfo();
    }

        private async void OnBankClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new Views.BankWindow(_otoPath, _notes.Select(n => n.Lyric));
        if (!await ShowOverlayAsync(dialog, "音源管理器"))
        {
            return;
        }
        if (dialog.OtoPath is not null && dialog.OtoPath != _otoPath)
        {
            _otoPath = dialog.OtoPath;
            _voiceDir = dialog.VoiceDir;
            InvalidateRender();
            UpdateHeaderInfo();
            StatusText.Text = $"已切换音源：{System.IO.Path.GetFileName(_voiceDir)}";
        }
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "保存 UST",
                SuggestedFileName = _ustPath is null ? "untitled.ust" : System.IO.Path.GetFileName(_ustPath),
                DefaultExtension = "ust",
            });
            if (file is null)
            {
                return;
            }

            var notes = BuildNoteData();

            var temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "colorfulvoice-save.ust");
            UstWriter.Save(temp, (float)Roll.Tempo, notes);
            await Services.FileStaging.WriteBackAsync(file, temp);
            UpdateHeaderInfo();
            StatusText.Text = $"已保存 {file.Name}";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"保存失败：{ex.Message}";
        }
    }

    /// <summary>保存 .cvproj 工程（含音源、力度、颤音、音高曲线）。</summary>
    private async void OnSaveProjectClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_projectPath is not null)
            {
                WriteProject(_projectPath);
                StatusText.Text = $"已保存 {System.IO.Path.GetFileName(_projectPath)}";
                return;
            }

            await SaveProjectWithPickerAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"保存工程失败：{ex.Message}";
        }
    }

    /// <summary>把当前状态写成 .cvproj（不动磁盘上的 UST）。</summary>
    private void WriteProject(string path)
    {
        var title = ProjectFile.TitleFromPath(path);
        var project = ProjectFile.FromEditor(
            title, Roll.Tempo, _otoPath, _ustPath, _notes, _extras);
        project.App = $"ColorfulVoice {typeof(MainView).Assembly.GetName().Version?.ToString(3)}";
        project.Save(path);
        _dirty = false;
        UpdateHeaderInfo();
    }

    /// <summary>另存为：总是弹文件选择器。</summary>
    private async void OnSaveProjectAsClick(object? sender, RoutedEventArgs e)
    {
        // 不能直接清 _projectPath 再调 OnSaveProjectClick：
        // 用户在文件选择器里点取消，原来的工程路径就丢了，
        // 之后按「保存」会再弹一次选择器。这里失败/取消时恢复原路径。
        var previous = _projectPath;
        _projectPath = null;
        try
        {
            await SaveProjectWithPickerAsync();
        }
        finally
        {
            if (_projectPath is null)
            {
                _projectPath = previous;
            }
        }
    }

    /// <summary>弹选择器保存 .cvproj；取消时返回 false，不改 _projectPath。</summary>
    private async Task<bool> SaveProjectWithPickerAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "保存工程",
            SuggestedFileName = "未命名工程.cvproj",
            DefaultExtension = "cvproj",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("ColorfulVoice 工程") { Patterns = new[] { "*.cvproj" } },
            },
        });
        if (file is null)
        {
            return false;
        }

        var path = file.Path.LocalPath;
        WriteProject(path);
        _projectPath = path;
        RecentProjects.Add(path);
        StatusText.Text = $"已保存 {System.IO.Path.GetFileName(path)}";
        return true;
    }

    /// <summary>打开 .cvproj 工程。</summary>
    public void OpenProject(string path)
    {
        try
        {
            var project = ProjectFile.Load(path);
            var (notes, extras) = project.ToEditor();

            _notes.Clear();
            _extras.Clear();
            foreach (var n in notes)
            {
                _notes.Add(n);
            }
            foreach (var kv in extras)
            {
                _extras[kv.Key] = kv.Value;
            }

            Roll.Tempo = Math.Max(20, project.Tempo);
            _projectPath = path;
            _ustPath = project.SourceUst;
            _dirty = false;

            // 音源：工程里记的路径优先，失效则回退到音源库
            _otoPath = project.OtoPath is not null && System.IO.File.Exists(project.OtoPath)
                ? project.OtoPath
                : null;
            var fromLibrary = false;
            if (_otoPath is null)
            {
                var current = Services.VoicebankStore.Current;
                if (current is not null && System.IO.File.Exists(current.OtoPath))
                {
                    _otoPath = current.OtoPath;
                    fromLibrary = true;
                }
            }
            _voiceDir = _otoPath is null ? null : System.IO.Path.GetDirectoryName(_otoPath);

            InvalidateRender();
            Roll.ClearHistory();
            Roll.FitToNotes();
            UpdateHeaderInfo();
            RecentProjects.Add(path);
            ShowEditor();

            var bankNote = _otoPath is null
                ? " · 未绑定音源"
                : fromLibrary
                    ? $" · 工程原音源缺失，已用音源库：{System.IO.Path.GetFileName(_voiceDir)}"
                    : $" · 音源：{System.IO.Path.GetFileName(_voiceDir)}";
            StatusText.Text = $"已打开 {project.Title}{bankNote}";
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[OpenProject] {ex}");
            StatusText.Text = $"打开工程失败：{ex.Message}";
        }
    }

    /// <summary>选择并打开 .cvproj / .ust / .zip。</summary>
    private async void OnOpenProjectClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "打开工程",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("ColorfulVoice 工程") { Patterns = new[] { "*.cvproj" } },
                    new FilePickerFileType("UST 工程 / 压缩包") { Patterns = new[] { "*.ust", "*.zip" } },
                },
            });
            if (files.Count == 0)
            {
                return;
            }

            var path = files[0].Path.LocalPath;
            if (path.EndsWith(".cvproj", StringComparison.OrdinalIgnoreCase))
            {
                OpenProject(path);
                return;
            }

            await ImportAndOpenAsync(files[0]);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"打开失败：{ex.Message}";
        }
    }

    /// <summary>撤销 / 重做 / 删除选中：给触屏用的入口（键盘之外）。</summary>
    private void OnUndoClick(object? sender, RoutedEventArgs e) => Roll.UndoForUi();

    private void OnRedoClick(object? sender, RoutedEventArgs e) => Roll.RedoForUi();

    private void OnDeleteSelectionClick(object? sender, RoutedEventArgs e) => Roll.DeleteSelectionForUi();

    private void OnCopySelectionClick(object? sender, RoutedEventArgs e) => Roll.CopyForUi();

    private void OnPasteClick(object? sender, RoutedEventArgs e) => Roll.PasteForUi();

    private void OnPlayClick(object? sender, RoutedEventArgs e) => TogglePlayback();

    /// <summary>按当前内存音符导出 WAV（与试听同一条渲染路径）。</summary>
    private async void OnExportWavClick(object? sender, RoutedEventArgs e)
    {
        if (_otoPath is null || _voiceDir is null)
        {
            StatusText.Text = "没有音源，无法导出（先在「更多 → 音源管理」安装音源）";
            return;
        }
        if (_rendering)
        {
            StatusText.Text = "正在渲染，请稍候再导出";
            return;
        }
        _rendering = true;
        try
        {
            var name = _ustPath is null
                ? "colorfulvoice"
                : System.IO.Path.GetFileNameWithoutExtension(_ustPath);
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出 WAV",
                SuggestedFileName = name + ".wav",
                DefaultExtension = "wav",
            });
            if (file is null)
            {
                return;
            }

            // 每次导出用独立临时文件，避免并发/重入时互相覆盖
            var temp = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), $"colorfulvoice-export-{Guid.NewGuid():N}.wav");
            var oto = _otoPath;
            var voiceDir = _voiceDir;

            // 导出同样走后台渲染，并显示进度（长歌渲染要几秒）
            RenderProgress.Value = 0;
            RenderProgress.IsVisible = true;
            StatusText.Text = "导出中…";
            SetProgressThrottled("导出中…");

            // 音符列表属于 UI 线程：先在 UI 线程取快照，后台任务只碰快照
            var exportNotes = BuildNoteData();
            var exportTempo = (float)Roll.Tempo;
            var key = RenderKey(exportNotes, exportTempo, oto, voiceDir);

            (float Peak, double Seconds) result;
            string info;
            try
            {
                if (_hasRendered && _rendered is not null && _renderedKey == key)
                {
                    // 未改动：直接写已渲染的 PCM，不再合成
                    var cached = _rendered;
                    result = await Task.Run(() => WriteWavFromBuffer(temp, cached));
                    info = _renderedWarnings;
                }
                else
                {
                    var (buffer, freshPeak) = await Task.Run(() =>
                    {
                        var rendered = NanoFish.Interop.NanoFish.RenderNotes(exportNotes, exportTempo, oto, voiceDir);
                        var p = 0f;
                        foreach (var sample in rendered.Samples)
                        {
                            var v = MathF.Abs(sample);
                            if (v > p) p = v;
                        }
                        return (rendered, p);
                    });
                    info = NanoFish.Interop.NanoFish.LastRenderWarnings;
                    _renderCount++;
                    result = await Task.Run(() => WriteWavFromBuffer(temp, buffer));
                    // 导出的结果同样进缓存：接着按播放不必再合成
                    _rendered?.Dispose();
                    _rendered = buffer;
                    _renderedKey = key;
                    _hasRendered = true;
                    _renderedPeak = freshPeak;
                    _renderedWarnings = info;
                }
            }
            finally
            {
                NanoFish.Interop.NanoFish.SetProgressHandler(null);
                RenderProgress.IsVisible = false;
            }

            var (peak, seconds) = result;
            await Services.FileStaging.WriteBackAsync(file, temp);
            StatusText.Text = peak < 0.001f
                ? $"已导出 {file.Name}（静音）· {info}"
                : $"已导出 {file.Name} · {seconds:F1}s · peak {peak:0.00} · {info}";
        }
        catch (Exception ex)
        {
            RenderProgress.IsVisible = false;
            StatusText.Text = $"导出失败：{ex.Message}";
        }
        finally
        {
            _rendering = false;
        }
    }

    /// <summary>把已渲染好的 PCM 写成 WAV，返回峰值与时长。</summary>
    private static (float Peak, double Seconds) WriteWavFromBuffer(string path, AudioBuffer pcm)
    {
        var peak = 0f;
        foreach (var sample in pcm.Samples)
        {
            var value = MathF.Abs(sample);
            if (value > peak) peak = value;
        }
        WavWriter.Save(path, pcm.Samples, (int)pcm.SampleRate);
        return (peak, pcm.Length / (double)pcm.SampleRate);
    }

    /// <summary>
    /// 渲染当前音符并写成 WAV（同步方法：Span 不能在 async 里跨 await 使用）。
    /// 返回峰值与时长，供状态栏判断是否静音。
    /// </summary>
    private (float Peak, double Seconds) RenderToWav(
        string path, List<UstNoteData> notes, float tempo, string oto, string voiceDir)
    {
        using var pcm = NanoFish.Interop.NanoFish.RenderNotes(notes, tempo, oto, voiceDir);
        var peak = 0f;
        foreach (var sample in pcm.Samples)
        {
            var value = MathF.Abs(sample);
            if (value > peak) peak = value;
        }
        WavWriter.Save(path, pcm.Samples, (int)pcm.SampleRate);
        return (peak, pcm.Length / (double)pcm.SampleRate);
    }

    /// <summary>把当前内存里的音符转成引擎输入（保存与试听共用）。</summary>
    private List<UstNoteData> BuildNoteData() =>
        Services.NoteDataBuilder.Build(_notes, _extras);

    /// <summary>渲染版本号：每次编辑递增，用来丢弃过期的后台渲染结果。</summary>
    private int _renderVersion;

    /// <summary>
    /// 音符被编辑后调用：让进行中的后台渲染结果作废。
    ///
    /// 不在这里释放 <see cref="_rendered"/>：是否真的需要重新渲染由内容指纹
    /// （<see cref="_renderedKey"/>）决定。改了又改回来、或者只是点了一下没改动，
    /// 指纹相同就能直接复用已渲染的 PCM，不必重新合成。
    /// </summary>
    private void InvalidateRender()
    {
        _renderVersion++;
    }

    /// <summary>渲染内容指纹：音符、速度、音源、呼吸开关全一样才算「未更改」。</summary>
    private static ulong RenderKey(List<UstNoteData> notes, float tempo, string oto, string voiceDir)
    {
        var h = 14695981039346656037UL;
        void Mix(string? s)
        {
            if (s is not null)
            {
                foreach (var c in s)
                {
                    h ^= c;
                    h *= 1099511628211UL;
                }
            }
            h ^= 0x1F;
            h *= 1099511628211UL;
        }
        void MixInt(long v)
        {
            h ^= (ulong)v;
            h *= 1099511628211UL;
        }
        Mix(tempo.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        Mix(oto);
        Mix(voiceDir);
        Mix(AppSettings.Current.BreathEnabled ? "br" : string.Empty);
        MixInt(notes.Count);
        foreach (var n in notes)
        {
            MixInt(n.StartTick);
            MixInt(n.LengthTicks);
            MixInt(n.NoteNum);
            Mix(n.Lyric);
            Mix(n.Extras);
        }
        return h;
    }

    private void TogglePlayback()
    {
        if (_player is { IsPlaying: true })
        {
            StopPlayback();
            return;
        }
        if (_otoPath is null || _voiceDir is null)
        {
            StatusText.Text = "当前工程没有音源路径（需要 UST 同级或 voicebank/ 下的 oto.ini）";
            return;
        }

        if (_rendering)
        {
            return;
        }

        // 渲染放到后台线程，界面用进度条显示百分比。
        // 一首 1000+ 音符的歌要渲染几秒，卡在 UI 线程会像死机。
        _ = RenderAndPlayAsync();
    }

    private bool _rendering;

    /// <summary>
    /// 播放请求代次：每次 StopPlayback 递增。
    /// 用于丢弃「按播放后立刻离开编辑器」时后台渲染完成的结果——
    /// 否则渲染结束会把播放器起起来，用户已经在主页了却听见声音。
    /// </summary>
    private int _playbackEpoch;

    /// <summary>进度回调按整数百分比节流：每 1% 才 Post 一次，避免上千个音符压垮 UI 队列。</summary>
    private void SetProgressThrottled(string prefix)
    {
        var last = -1;
        NanoFish.Interop.NanoFish.SetProgressHandler((done, total) =>
        {
            var percent = total <= 0 ? 100 : (int)(done * 100L / total);
            if (percent == last)
            {
                return;
            }
            last = percent;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                RenderProgress.Value = percent / 100.0;
                StatusText.Text = $"{prefix} {percent}%";
            });
        });
    }

    private async Task RenderAndPlayAsync()
    {
        _rendering = true;
        var version = _renderVersion;
        var epoch = _playbackEpoch;
        var notes = BuildNoteData();
        var tempo = (float)Roll.Tempo;
        var oto = _otoPath!;
        var voiceDir = _voiceDir!;

        // 内容没变（指纹相同）就直接播已渲染的 PCM，不再重新合成
        var key = RenderKey(notes, tempo, oto, voiceDir);
        if (_hasRendered && _rendered is not null && _renderedKey == key)
        {
            _rendering = false;
            StartPlaybackFromBuffer();
            return;
        }

        RenderProgress.Value = 0;
        RenderProgress.IsVisible = true;
        StatusText.Text = "渲染中…";

        // 进度回调在引擎线程里同步触发，必须切回 UI 线程改控件
        SetProgressThrottled("渲染中…");

        try
        {
            // Span 不能跨 await：渲染与峰值统计都放进后台任务
            var (buffer, peak) = await Task.Run(() =>
            {
                var rendered = NanoFish.Interop.NanoFish.RenderNotes(notes, tempo, oto, voiceDir);
                var p = 0f;
                foreach (var sample in rendered.Samples)
                {
                    var v = MathF.Abs(sample);
                    if (v > p) p = v;
                }
                return (rendered, p);
            });
            var info = NanoFish.Interop.NanoFish.LastRenderWarnings;
            _renderCount++;

            // 渲染期间用户又改了音符：这份结果已经过期，丢掉重来
            if (version != _renderVersion)
            {
                buffer.Dispose();
                StatusText.Text = "音符已变化，请再按一次播放";
                return;
            }
            // 渲染期间用户已离开编辑器（回主页 / 切更多页）：不要再起播放
            if (epoch != _playbackEpoch)
            {
                buffer.Dispose();
                return;
            }

            _rendered?.Dispose();
            _rendered = buffer;
            _renderedKey = key;
            _hasRendered = true;
            _renderedPeak = peak;
            _renderedWarnings = info;
            _durationSeconds = buffer.Length / (double)AudioPlayback.SampleRate;
            TotalText.Text = FormatTime(_durationSeconds);
            if (_seekSeconds > _durationSeconds)
            {
                _seekSeconds = 0;
            }

            StartPlaybackFromBuffer();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"试听失败：{ex.Message}";
            StopPlayback();
        }
        finally
        {
            NanoFish.Interop.NanoFish.SetProgressHandler(null);
            RenderProgress.IsVisible = false;
            _rendering = false;
        }
    }

    /// <summary>
    /// 用当前 <see cref="_rendered"/> 起播（零拷贝）。试听与循环播放共用，
    /// 也是「未改动不重新渲染」的落点。
    /// </summary>
    private void StartPlaybackFromBuffer()
    {
        if (_rendered is null)
        {
            return;
        }
        _player = new AudioPlayback { Gain = AppSettings.Current.Gain };
        _player.Load(_rendered);   // 零拷贝：直接推引擎缓冲区
        // 从当前进度起播（进度条拖过就接着那里播；默认 0 = 从头）
        var start = Math.Clamp(_seekSeconds, 0, Math.Max(0, _durationSeconds));
        if (start > 0.001)
        {
            _player.Seek(start);
        }
        _player.Start();
        _playTimer.Start();
        SetPlayingChrome(true);
        Roll.Seek((long)(start * (Roll.Tempo / 60.0) * 480.0));
        SyncSeekSlider(start);

        if (_renderedPeak < 0.001f)
        {
            // 静音时把引擎警告原样显示出来——不然只能靠猜是别名还是波形的问题
            StatusText.Text = string.IsNullOrWhiteSpace(_renderedWarnings)
                ? "没有声音：音源里没有可用的采样"
                : $"没有声音：{_renderedWarnings}";
        }
        else
        {
            StatusText.Text = _player.IsNullBackend ? "没有可用的音频设备" : string.Empty;
        }
    }

    private void OnPlayTimer(object? sender, EventArgs e)
    {
        if (_player is null)
        {
            return;
        }
        _player.Pump();
        var ticks = _player.PositionSeconds * (Roll.Tempo / 60.0) * 480.0;
        Roll.Seek((long)ticks);
        PositionText.Text = FormatTime(_player.PositionSeconds);
        _seekSeconds = _player.PositionSeconds;
        SyncSeekSlider(_player.PositionSeconds);
        if (_player.Finished)
        {
            if (_loop && _rendered is not null)
            {
                // 循环：重建播放器从头开始（PCM 已在内存里，不必重新渲染）
                _player.Dispose();
                _player = null;
                StartPlaybackFromBuffer();
                return;
            }
            StopPlayback();
            StatusText.Text = "播放结束";
        }
    }

    private void StopPlayback()
    {
        _playbackEpoch++;
        _playTimer.Stop();
        _player?.Dispose();
        _player = null;
        SetPlayingChrome(false);
    }

    private async Task PickAndOpenUst()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "打开 UST 工程",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("UST 工程 / 压缩包") { Patterns = new[] { "*.ust", "*.zip" } },
                    new FilePickerFileType("UST 工程") { Patterns = new[] { "*.ust" } },
                },
            });
            if (files.Count == 0)
            {
                return;
            }
            await ImportAndOpenAsync(files[0]);
        }
        catch (Exception ex)
        {
            // 文件选择器本身失败（权限/ provider 异常）
            ReportImportError(ex.Message);
        }
    }

    /// <summary>
    /// 导入并打开 UST / zip。zip 里有多个 .ust 时先让用户选：
    /// Y_netuizyo.zip 里 HamoHigh / HamoLow / Main 在同一目录，
    /// 早先按深度取第一个，稳定选中高 5 个半音的 HamoHigh.ust。
    /// </summary>
    private async Task ImportAndOpenAsync(IStorageFile file)
    {
        try
        {
            var imported = await Services.UstImporter.ImportAsync(file);
            if (imported.FromZip && imported.Candidates.Count > 1)
            {
                var picker = new Views.UstPickerWindow(imported.Candidates, imported.PickedCandidate);
                if (!await ShowOverlayAsync(picker, "选择要打开的 UST"))
                {
                    Services.UstImporter.Discard(imported);
                    return;
                }
                if (picker.Picked is not null
                    && !string.Equals(picker.Picked, imported.PickedCandidate, StringComparison.OrdinalIgnoreCase))
                {
                    Services.UstImporter.Discard(imported);
                    imported = await Services.UstImporter.ImportAsync(file, picker.Picked);
                }
            }

            Home.ShowMessage(null);
            OpenUst(imported.UstPath);
            if (imported.FromZip)
            {
                StatusText.Text += $"（来自 zip，附带 {imported.ExtraFiles} 个文件）";
            }
            ShowEditor();
        }
        catch (Exception ex)
        {
            // 损坏的 zip（没有中央目录）会走到这里；早先没有 catch，直接未处理异常
            Console.Error.WriteLine($"[Import] {ex}");
            ReportImportError(ex.Message);
        }
    }

    /// <summary>导入失败：首页可见时写首页提示，编辑器可见时写状态栏。</summary>
    private void ReportImportError(string message)
    {
        var text = $"导入失败：{message}";
        StatusText.Text = text;
        Home.ShowMessage(Home.IsVisible ? text : null);
    }

    /// <summary>无头截图用：把播放头放到指定 tick。</summary>
    /// <summary>刷新顶栏的音源名与工程信息。</summary>
    private void UpdateHeaderInfo()
    {
        var bank = "未选择音源";
        if (!string.IsNullOrEmpty(_voiceDir))
        {
            bank = System.IO.Path.GetFileName(_voiceDir.TrimEnd('/', '\\'));
            try
            {
                using var vb = NanoFish.Interop.Voicebank.Open(_voiceDir!);
                if (!string.IsNullOrWhiteSpace(vb.Name) && vb.Name != "未命名音源")
                {
                    bank = vb.Name;
                }
            }
            catch
            {
                // 音源信息只是展示，失败就退回目录名
            }
        }
        else if (!string.IsNullOrEmpty(_otoPath))
        {
            bank = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(_otoPath) ?? _otoPath);
        }
        BankChipText.Text = bank;
        var dirty = _dirty ? " *" : string.Empty;
        InfoText.Text = $"{_notes.Count} 个音符 · Tempo {Roll.Tempo:0}{dirty}";
        // 顶栏显示当前打开的 UST / 工程名：早先固定写 "ColorfulVoice"，
        // 从 zip 导入时选中了哪个 UST 用户根本看不出来。
        var title = "ColorfulVoice";
        if (!string.IsNullOrEmpty(_projectPath))
        {
            title = System.IO.Path.GetFileNameWithoutExtension(_projectPath);
        }
        else if (!string.IsNullOrEmpty(_ustPath))
        {
            title = System.IO.Path.GetFileName(_ustPath);
        }
        ProjectTitleText.Text = title;
    }

    /// <summary>把 Velocity 写进 UST 附加行（去掉旧的同名行，避免重复）。</summary>

    /// <summary>
    /// 音符属性（歌词 / 音高 / 时值 / 力度 / 颤音）。
    /// 入口是工具栏按钮，不再是双击音符——双击音符现在用来创建音高曲线。
    /// </summary>
    private async void OnNotePropertiesClick(object? sender, RoutedEventArgs e)
    {
        var note = Roll.Selected;
        if (note is null)
        {
            StatusText.Text = "先选中一个音符";
            return;
        }
        try
        {
            var dialog = new Views.NotePropertiesWindow(note);
            if (await ShowOverlayAsync(dialog, "音符属性"))
            {
                // 属性窗可以把时值改长，可能盖住后面的音符：同一时刻只允许一个音在唱
                Roll.ResolveOverlaps();
                Roll.InvalidateVisual();
                InvalidateRender();
                _dirty = true;
                UpdateHeaderInfo();
                StatusText.Text = string.Empty;
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = $"打开属性失败：{ex.Message}";
        }
    }

    private void SetTool(PianoRoll.EditTool tool)
    {
        Roll.Tool = tool;
        MarkActive(PenTool, tool == PianoRoll.EditTool.Pen);
        MarkActive(SelectTool, tool == PianoRoll.EditTool.Select);
        MarkActive(EraserTool, tool == PianoRoll.EditTool.Eraser);
        StatusText.Text = tool switch
        {
            PianoRoll.EditTool.Pen => "画笔：空白处拖动可画音符",
            PianoRoll.EditTool.Select => "选择：框选后可拖动移动",
            _ => "橡皮：在音符上划过即可删除",
        };
    }

    private static void MarkActive(Control button, bool active) =>
        button.Classes.Set("active", active);

    private void OnPenToolClick(object? sender, RoutedEventArgs e) => SetTool(PianoRoll.EditTool.Pen);

    private void OnSelectToolClick(object? sender, RoutedEventArgs e) => SetTool(PianoRoll.EditTool.Select);

    private void OnEraserToolClick(object? sender, RoutedEventArgs e) => SetTool(PianoRoll.EditTool.Eraser);

    private static readonly long[] SnapSteps = { 480, 240, 120, 60, 30, 15 };
    private static readonly string[] SnapNames = { "1/1", "1/2", "1/4", "1/8", "1/16", "1/32" };

    private static string SnapNameOf(long ticks)
    {
        var i = Array.IndexOf(SnapSteps, ticks);
        return i >= 0 ? SnapNames[i] : "1/16";
    }

    /// <summary>把吸附单位应用到卷帘、工具条按钮与设置存储（三处保持同步）。</summary>
    private void ApplySnap(long ticks)
    {
        Roll.SnapTicks = ticks;
        AppSettings.Current.SnapTicks = ticks;
        AppSettings.Current.Save();
        SnapButton.Content = SnapNameOf(ticks);
    }

    private void OnSnapCycleClick(object? sender, RoutedEventArgs e)
    {
        var i = Math.Max(0, Array.IndexOf(SnapSteps, Roll.SnapTicks));
        var next = SnapSteps[(i + 1) % SnapSteps.Length];
        ApplySnap(next);
        StatusText.Text = $"吸附单位：{SnapNameOf(next)} 拍";
    }

    private static string FormatTime(double seconds)
    {
        var total = (int)Math.Round(seconds * 10);
        return $"{total / 600:000}:{total / 10 % 60:00}.{total % 10}";
    }

    private void SetPlayingChrome(bool playing)
    {
        MarkActive(BottomPlayButton, playing);
        ToolTip.SetTip(BottomPlayButton, playing ? "停止" : "播放");
        // 图标随状态切换：播放中显示暂停
        if (this.FindControl<Avalonia.Controls.PathIcon>("BottomPlayIcon") is { } icon)
        {
            icon.Data = (Avalonia.Media.Geometry?)this.FindResource(playing ? "PhPause" : "PhPlay");
        }
    }

    private void OnRewindClick(object? sender, RoutedEventArgs e) => SeekTo(0);

    /// <summary>进度条拖动：改播放位置（播放中会立刻跳过去）。</summary>
    private void OnSeekChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_syncingSeek)
        {
            return;
        }
        SeekTo(e.NewValue * _durationSeconds);
    }

    /// <summary>跳到指定秒数：同步播放头、时间文本、进度条与正在播放的音频。</summary>
    private void SeekTo(double seconds)
    {
        seconds = Math.Clamp(seconds, 0, Math.Max(0, _durationSeconds));
        _seekSeconds = seconds;
        PositionText.Text = FormatTime(seconds);
        Roll.Seek((long)(seconds * (Roll.Tempo / 60.0) * 480.0));
        _player?.Seek(seconds);
        SyncSeekSlider(seconds);
    }

    /// <summary>把进度条刷到指定秒数（不触发跳转）。</summary>
    private void SyncSeekSlider(double seconds)
    {
        _syncingSeek = true;
        try
        {
            SeekSlider.Value = _durationSeconds > 0
                ? Math.Clamp(seconds / _durationSeconds, 0, 1)
                : 0;
        }
        finally
        {
            _syncingSeek = false;
        }
    }

    private bool _loop;

    private void OnLoopClick(object? sender, RoutedEventArgs e) => SetLoop(!_loop);

    private void SetLoop(bool on)
    {
        _loop = on;
        MarkActive(LoopButton, on);
        AppSettings.Current.Loop = on;
        AppSettings.Current.Save();
        StatusText.Text = on ? "循环播放已开启" : "循环播放已关闭";
    }

    private void OnZoomInClick(object? sender, RoutedEventArgs e) => Roll.ZoomBy(1.4);

    private void OnZoomOutClick(object? sender, RoutedEventArgs e) => Roll.ZoomBy(1 / 1.4);

    private void OnZoomFitClick(object? sender, RoutedEventArgs e) => Roll.FitToNotes();

    private void OnBreathToggle(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        SetBreath((sender as MenuItem)?.IsChecked == true);
    }

    /// <summary>开关呼吸音（引擎别名 + 持久化 + 状态栏）。</summary>
    private void SetBreath(bool on)
    {
        NanoFish.Interop.NanoFish.SetBreathAlias(on ? "br" : null);
        AppSettings.Current.BreathEnabled = on;
        AppSettings.Current.Save();
        InvalidateRender();
        StatusText.Text = on ? "呼吸音已开启（休止处插 br）" : "呼吸音已关闭";
    }

    /// <summary>速度（BPM）编辑：改 Roll.Tempo，丢弃渲染缓存并标记未保存。</summary>
    private async void OnTempoClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var dialog = new Views.TempoWindow(Roll.Tempo);
            if (!await ShowOverlayAsync(dialog, "速度"))
            {
                return;
            }
            if (Math.Abs(dialog.Tempo - Roll.Tempo) < 1e-6)
            {
                return;
            }
            SetTempo(dialog.Tempo);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"设置速度失败：{ex.Message}";
        }
    }

    /// <summary>设置速度并同步界面/渲染缓存（测试与菜单共用）。</summary>
    public void SetTempo(double bpm)
    {
        Roll.Tempo = Math.Clamp(Math.Round(bpm, 1), 20, 300);
        InvalidateRender();
        _dirty = true;
        UpdateHeaderInfo();
        StatusText.Text = $"速度：{Roll.Tempo:0.#} BPM";
    }

    /// <summary>测试辅助：当前速度。</summary>
    public double TempoForTest => Roll.Tempo;

    // ---- 测试辅助（无头自测用）----

    /// <summary>测试辅助：当前音符列表（只读）。</summary>
    public IReadOnlyList<PianoNote> NotesForTest => _notes;

    /// <summary>测试辅助：当前音源路径。</summary>
    public string? OtoPathForTest => _otoPath;

    /// <summary>测试辅助：是否正在播放试听。</summary>
    public bool IsPlayingForTest => _player is { IsPlaying: true };

    /// <summary>测试辅助：停止试听（等同再按一次播放按钮）。</summary>
    public void StopPlaybackForTest() => StopPlayback();

    /// <summary>测试辅助：引擎实际渲染次数（未改动时不应增加）。</summary>
    public int RenderCountForTest => _renderCount;

    /// <summary>测试辅助：等同按播放按钮（异步渲染，需要 RunJobs 推进）。</summary>
    public void PlayForTest() => TogglePlayback();

    /// <summary>测试辅助：切到主页。</summary>
    public void ShowHomeForTest() => ShowHome();

    /// <summary>测试辅助：切到更多页。</summary>
    public void ShowMoreForTest() => ShowMore();

    /// <summary>测试辅助：钢琴卷帘控件。</summary>
    public PianoRoll RollForTest => Roll;

    /// <summary>测试辅助：直接保存 .cvproj 到指定路径（绕过文件选择器）。</summary>
    public void SaveProjectForTest(string path)
    {
        WriteProject(path);
        _projectPath = path;
        RecentProjects.Add(path);
    }

    /// <summary>测试辅助：是否处于编辑界面。</summary>
    public bool InEditorForTest => Editor.IsVisible;

    /// <summary>测试辅助：状态栏文字。</summary>
    public string StatusForTest => StatusText.Text ?? string.Empty;

    /// <summary>测试辅助：新建工程（等同首页「创建新作品」）。</summary>
    public void NewProjectForTest() => OnNewProject();

    /// <summary>
    /// 测试辅助：按当前内存音符导出 WAV 到指定路径（绕过文件选择器）。
    /// 与「导出 WAV…」共用同一套缓存判定：内容未改动时直接写已渲染的 PCM。
    /// </summary>
    public (float Peak, double Seconds) ExportWavForTest(string path)
    {
        if (_otoPath is null || _voiceDir is null)
        {
            throw new InvalidOperationException("没有音源路径");
        }
        var notes = BuildNoteData();
        var tempo = (float)Roll.Tempo;
        var key = RenderKey(notes, tempo, _otoPath, _voiceDir);
        if (_hasRendered && _rendered is not null && _renderedKey == key)
        {
            return WriteWavFromBuffer(path, _rendered);
        }
        using var pcm = NanoFish.Interop.NanoFish.RenderNotes(notes, tempo, _otoPath, _voiceDir);
        _renderCount++;
        var peak = 0f;
        foreach (var sample in pcm.Samples)
        {
            var value = MathF.Abs(sample);
            if (value > peak) peak = value;
        }
        WavWriter.Save(path, pcm.Samples, (int)pcm.SampleRate);
        return (peak, pcm.Length / (double)pcm.SampleRate);
    }

    /// <summary>测试辅助：给当前选中的音符填歌词（等同批量歌词对话框确认后）。</summary>
    public int FillLyricsForTest(string[] syllables)
    {
        var targets = _notes.Where(n => !n.Lyric.Equals("R", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.StartTick).ToList();
        var written = 0;
        foreach (var note in targets)
        {
            if (written >= syllables.Length)
            {
                break;
            }
            note.Lyric = syllables[written++];
        }
        Roll.InvalidateVisual();
        InvalidateRender();
        _dirty = true;
        UpdateHeaderInfo();
        return written;
    }

    private async void OnLyricsClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var dialog = new Views.LyricsWindow();
            if (!await ShowOverlayAsync(dialog, "歌词（うた）") || dialog.Syllables.Length == 0)
            {
                return;
            }
            var targets = _notes.Where(n => !n.Lyric.Equals("R", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n.StartTick).ToList();
            var written = 0;
            foreach (var note in targets)
            {
                if (written >= dialog.Syllables.Length)
                {
                    break;
                }
                note.Lyric = dialog.Syllables[written++];
            }
            Roll.InvalidateVisual();
            InvalidateRender();   // 歌词变了，旧渲染结果作废
            _dirty = true;
            UpdateHeaderInfo();
            StatusText.Text = $"已填入 {written} 个音符的歌词";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"批量歌词失败：{ex.Message}";
        }
    }

    public void SeekPreview(long tick) => Roll.Seek(tick);

    /// <summary>无头截图用：选中第 N 个音符（展示音高曲线把手）。</summary>
    public void SelectPreview(int index)
    {
        if (index >= 0 && index < _notes.Count)
        {
            Roll.SelectNote(_notes[index]);
        }
    }

    /// <summary>从磁盘加载 UST（解析在 Rust 侧完成，经 FFI 取回扁平音符表）。</summary>
    public void OpenUst(string path)
    {
        try
        {
            var doc = UstLoader.Load(path);
            _notes.Clear();
            _extras.Clear();
            var id = 0;
            foreach (var n in doc.Notes)
            {
                _extras[id] = n.Extras;
                var (vibDepth, vibPeriod) = Services.NoteDataBuilder.ParseVibrato(n.Extras);
                _notes.Add(new PianoNote
                {
                    Id = id++,
                    StartTick = n.StartTick,
                    LengthTicks = n.LengthTicks,
                    NoteNum = n.NoteNum,
                    Lyric = n.IsRest ? "R" : n.Lyric,
                    Velocity = Services.NoteDataBuilder.ParseVelocity(n.Extras),
                    VibratoDepth = vibDepth,
                    VibratoPeriod = vibPeriod,
                    Curve = n.Curve?.Clone(),
                });
            }
            Roll.Tempo = Math.Max(20, doc.Tempo);
            _ustPath = path;
            var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!;
            var candidates = new[]
            {
                System.IO.Path.Combine(dir, "oto.ini"),
                System.IO.Path.Combine(dir, "voicebank", "oto.ini"),
            };
            _otoPath = candidates.FirstOrDefault(System.IO.File.Exists);
            if (_otoPath is null)
            {
                // 工程目录没有音源时，回退到音源库里上次选的音源
                var current = Services.VoicebankStore.Current;
                if (current is not null && System.IO.File.Exists(current.OtoPath))
                {
                    _otoPath = current.OtoPath;
                }
            }
            _voiceDir = _otoPath is null ? null : System.IO.Path.GetDirectoryName(_otoPath);
            _projectPath = null;   // 打开的是 UST，别把之后的「保存工程」写进上一个 cvproj
            _dirty = false;
            InvalidateRender();
            Roll.ClearHistory();
            Roll.FitToNotes();
            UpdateHeaderInfo();
            // 只在确实缺音源时提示，正常加载不刷状态栏
            StatusText.Text = _otoPath is null ? "未找到音源，去「更多 → 音源管理」安装" : string.Empty;
            RecentProjects.Add(path);
            ShowEditor();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[OpenUst] {ex}");
            StatusText.Text = $"加载失败：{ex.Message}";
        }
    }

    /// <summary>启动时确认引擎库能加载；失败就把原因写在状态栏。</summary>
    private void CheckEngine()
    {
        try
        {
            UpdateHeaderInfo();
            StatusText.Text = string.Empty;
        }
        catch (NanoFishException ex)
        {
            StatusText.Text = $"引擎错误：{ex.Status} — {ex.Message}";
        }
        catch (DllNotFoundException)
        {
            StatusText.Text = "找不到 libnanofish.so：请先运行 scripts/build.sh 或设置 NANOFISH_LIB";
        }
    }
}
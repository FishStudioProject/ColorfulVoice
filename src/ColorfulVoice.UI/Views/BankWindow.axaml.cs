using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ColorfulVoice.Services;

namespace ColorfulVoice.Views;

/// <summary>音源库：ZIP 安装 + 列表选择。</summary>
public partial class BankWindow : UserControl
{
    public sealed record BankRow(string Id, string Title, string Meta);

    public event Action<bool>? Closed;

    public string? OtoPath { get; private set; }
    public string? VoiceDir { get; private set; }

    private readonly string? _initialOto;

    public BankWindow()
    {
        InitializeComponent();
        Refresh();
    }

    public BankWindow(string? currentOtoPath, IEnumerable<string>? _ = null) : this()
    {
        _initialOto = currentOtoPath;
        var match = VoicebankStore.Load().FirstOrDefault(b =>
            string.Equals(b.OtoPath, currentOtoPath, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            BankList.SelectedItem = BankList.ItemsSource?.Cast<BankRow>()
                .FirstOrDefault(r => r.Id == match.Id);
        }
    }

    private void Refresh(string? selectId = null)
    {
        var banks = VoicebankStore.Load();
        var rows = banks.Select(b => new BankRow(
            b.Id,
            string.IsNullOrWhiteSpace(b.CharacterName) || b.CharacterName == b.Name
                ? b.Name
                : $"{b.Name}（{b.CharacterName}）",
            $"{b.AliasCount} 个别名 · {VoicebankStore.FormatSize(b.SizeBytes)} · {b.InstalledAt}")).ToList();

        BankList.ItemsSource = rows;
        EmptyHint.IsVisible = rows.Count == 0;

        var target = selectId is null ? rows.FirstOrDefault() : rows.FirstOrDefault(r => r.Id == selectId);
        if (target is not null)
        {
            BankList.SelectedItem = target;
        }
        else
        {
            DetailText.Text = "";
        }
        SummaryText.Text = rows.Count == 0
            ? "把音源文件夹压缩成 zip 后安装"
            : $"已安装 {rows.Count} 个音源";
    }

    private void OnBankSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (BankList.SelectedItem is not BankRow row)
        {
            return;
        }
        var bank = VoicebankStore.Get(row.Id);
        if (bank is null)
        {
            return;
        }
        OtoPath = bank.OtoPath;
        VoiceDir = bank.Directory;

        var (missing, example) = VoicebankStore.CheckSamples(bank);
        DetailText.Text = missing == 0
            ? $"{bank.Name}：采样完整"
            : $"{bank.Name}：采样缺失 {missing}/{bank.AliasCount}" + (example is null ? "" : $"（如 {example}）");
    }

    private async void OnInstallZipClick(object? sender, RoutedEventArgs e)
    {
        var files = await (TopLevel.GetTopLevel(this)?.StorageProvider
            ?? throw new InvalidOperationException("no storage")).OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择音源压缩包（zip）",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("zip") { Patterns = new[] { "*.zip" } } },
        });
        if (files.Count == 0)
        {
            return;
        }

        try
        {
            SummaryText.Text = "正在安装…";
            var bank = await VoicebankStore.InstallZipAsync(files[0], s => SummaryText.Text = s);
            Refresh(bank.Id);
            VoicebankStore.SetCurrent(bank.Id);
            SummaryText.Text = $"已安装 {bank.Name} · {bank.AliasCount} 个别名";
        }
        catch (Exception ex)
        {
            SummaryText.Text = $"安装失败：{ex.Message}";
        }
    }

    /// <summary>安装文件夹形式的音源（Android 走 SAF 目录，复制到缓存再安装）。</summary>
    private async void OnInstallFolderClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await (TopLevel.GetTopLevel(this)?.StorageProvider
                ?? throw new InvalidOperationException("no storage")).OpenFolderPickerAsync(
                new FolderPickerOpenOptions
                {
                    Title = "选择音源文件夹（含 oto.ini）",
                    AllowMultiple = false,
                });
            if (folders.Count == 0)
            {
                return;
            }

            SummaryText.Text = "正在读取文件夹…";
            var (oto, copied, error) = await VoicebankImporter.ImportAsync(folders[0]);
            if (oto is null)
            {
                SummaryText.Text = error ?? "文件夹里没有 oto.ini";
                return;
            }

            var bank = VoicebankStore.InstallDirectory(
                System.IO.Path.GetDirectoryName(oto)!, folders[0].Name);
            Refresh(bank.Id);
            VoicebankStore.SetCurrent(bank.Id);
            SummaryText.Text = $"已安装 {bank.Name} · {bank.AliasCount} 个别名"
                               + (copied > 0 ? $"（复制 {copied} 个文件）" : string.Empty);
        }
        catch (Exception ex)
        {
            SummaryText.Text = $"安装失败：{ex.Message}";
        }
    }

    private void OnDeleteBankClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { Tag: string id })
        {
            return;
        }
        VoicebankStore.Remove(id);
        Refresh();
    }

    private void OnUseClick(object? sender, RoutedEventArgs e)
    {
        if (BankList.SelectedItem is BankRow row)
        {
            VoicebankStore.SetCurrent(row.Id);
        }
        Closed?.Invoke(true);
    }
}

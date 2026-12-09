using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace ColorfulVoice.Services;

/// <summary>已安装音源（OpenUtau Mobile 式：ZIP 安装 → 私有目录 → 列表选择）。</summary>
public sealed class InstalledBank
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string CharacterName { get; set; } = "";
    public string Directory { get; set; } = "";
    public int AliasCount { get; set; }
    public long SizeBytes { get; set; }
    public string InstalledAt { get; set; } = "";

    public string OtoPath => Path.Combine(Directory, "oto.ini");
}

public static class VoicebankStore
{
    private static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ColorfulVoice", "voicebanks");

    private static string IndexPath => Path.Combine(Root, "installed.json");

    public static IReadOnlyList<InstalledBank> Load()
    {
        try
        {
            if (!File.Exists(IndexPath))
            {
                return Array.Empty<InstalledBank>();
            }
            return JsonSerializer.Deserialize<List<InstalledBank>>(File.ReadAllText(IndexPath))
                   ?? new List<InstalledBank>();
        }
        catch
        {
            return Array.Empty<InstalledBank>();
        }
    }

    private static void Save(IEnumerable<InstalledBank> banks)
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(IndexPath, JsonSerializer.Serialize(banks.ToList(),
            new JsonSerializerOptions { WriteIndented = true }));
    }

    public static InstalledBank? Get(string id) => Load().FirstOrDefault(b => b.Id == id);

    private static string CurrentPath => Path.Combine(Root, "current.txt");

    /// <summary>记住上次使用的音源，工程里没有 oto.ini 时自动回退到它。</summary>
    public static InstalledBank? Current
    {
        get
        {
            try
            {
                return File.Exists(CurrentPath) ? Get(File.ReadAllText(CurrentPath).Trim()) : null;
            }
            catch
            {
                return null;
            }
        }
    }

    public static void SetCurrent(string id)
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(CurrentPath, id);
    }

    public static void Remove(string id)
    {
        var banks = Load().ToList();
        var bank = banks.FirstOrDefault(b => b.Id == id);
        banks.RemoveAll(b => b.Id == id);
        Save(banks);
        if (bank is not null && Directory.Exists(bank.Directory))
        {
            try
            {
                Directory.Delete(bank.Directory, recursive: true);
            }
            catch
            {
                // 目录被占用时保留，下次再删
            }
        }
    }

    /// <summary>安装 ZIP：自动跳过 __MACOSX，兼容「zip 里套一层文件夹」。</summary>
    public static async Task<InstalledBank> InstallZipAsync(IStorageFile zip, Action<string>? progress = null)
    {
        var zipPath = await FileStaging.StageReadAsync(zip);
        var temp = Path.Combine(Path.GetTempPath(), "cvz-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            progress?.Invoke("解压中…");
            ZipFile.ExtractToDirectory(zipPath, temp, overwriteFiles: true);

            foreach (var junk in Directory.EnumerateFileSystemEntries(temp, "__MACOSX", SearchOption.AllDirectories).ToList())
            {
                Directory.Delete(junk, true);
            }

            var oto = Directory.EnumerateFiles(temp, "oto.ini", SearchOption.AllDirectories)
                .OrderBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
                .FirstOrDefault()
                ?? throw new InvalidOperationException("压缩包里没有 oto.ini");

            var source = Path.GetDirectoryName(oto)!;
            progress?.Invoke("安装中…");
            var bank = InstallDirectory(source, zip.Name);
            return bank;
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { }
        }
    }

    /// <summary>从真实目录安装（桌面用；Android 的 SAF 目录由 VoicebankImporter 复制后走这里）。</summary>
    public static InstalledBank InstallDirectory(string sourceDir, string? displayName = null)
    {
        Directory.CreateDirectory(Root);
        var id = Guid.NewGuid().ToString("N")[..12];
        var target = Path.Combine(Root, id);
        CopyDirectory(sourceDir, target);

        var name = ReadCharacterName(target) ?? displayName ?? Path.GetFileName(sourceDir);
        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            name = Path.GetFileNameWithoutExtension(name);
        }

        var bank = new InstalledBank
        {
            Id = id,
            Name = name.Trim(),
            CharacterName = ReadCharacterName(target) ?? "",
            Directory = target,
            AliasCount = CountAliases(Path.Combine(target, "oto.ini")),
            SizeBytes = DirSize(target),
            InstalledAt = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm"),
        };

        var banks = Load().Where(b => !string.Equals(b.Name, bank.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        banks.Insert(0, bank);
        Save(banks);
        return bank;
    }

    public static int CountAliases(string otoPath)
    {
        try
        {
            return File.ReadAllLines(otoPath)
                .Count(line => line.Contains('=') && !line.TrimStart().StartsWith("#", StringComparison.Ordinal));
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>检查 oto 里引用的 wav 是否存在，返回 (缺失数, 示例)。</summary>
    public static (int Missing, string? Example) CheckSamples(InstalledBank bank)
    {
        if (!Directory.Exists(bank.Directory))
        {
            return (bank.AliasCount, null);
        }

        var files = Directory.EnumerateFiles(bank.Directory, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(bank.Directory, f))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var missing = 0;
        string? example = null;
        try
        {
            foreach (var line in File.ReadAllLines(bank.OtoPath))
            {
                var idx = line.IndexOf('=');
                if (idx <= 0)
                {
                    continue;
                }
                var wav = line[..idx].Replace('\\', '/').Trim();
                if (wav.Length == 0)
                {
                    continue;
                }
                if (!files.Contains(wav))
                {
                    missing++;
                    example ??= wav;
                }
            }
        }
        catch
        {
        }
        return (missing, example);
    }

    private static string? ReadCharacterName(string dir)
    {
        var path = Path.Combine(dir, "character.txt");
        if (!File.Exists(path))
        {
            return null;
        }
        foreach (var line in File.ReadAllLines(path))
        {
            if (line.StartsWith("name", StringComparison.OrdinalIgnoreCase))
            {
                var idx = line.IndexOf('=');
                if (idx > 0)
                {
                    return line[(idx + 1)..].Trim();
                }
            }
        }
        return null;
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, file);
            var dest = Path.Combine(target, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }

    private static long DirSize(string dir) =>
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);

    public static string FormatSize(long bytes) => bytes switch
    {
        > 1L << 30 => $"{bytes / (double)(1L << 30):F1} GB",
        > 1L << 20 => $"{bytes / (double)(1L << 20):F0} MB",
        _ => $"{Math.Max(1, bytes / 1024)} KB",
    };
}

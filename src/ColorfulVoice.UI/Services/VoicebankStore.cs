using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace ColorfulVoice.Services;

/// <summary>已安装音源：ZIP 安装 → 私有目录 → 列表选择。</summary>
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
            // 不能用 ZipFile.ExtractToDirectory：日文音源包多为 Shift-JIS 文件名
            // 且未设 UTF-8 标志，.NET 会按 CP437 解出乱码，导致 oto.ini 里的
            // 波形文件名与磁盘上的对不上，每个音符都"读不到波形"。
            ZipExtractor.ExtractTo(zipPath, temp);

            foreach (var junk in Directory.EnumerateFileSystemEntries(temp, "__MACOSX", SearchOption.AllDirectories).ToList())
            {
                Directory.Delete(junk, true);
            }

            // 一个包里常含多个音源：TETO 就同时有「単独音」（319 条别名，能唱整首歌）
            // 和「エクストラ」（39 条，只有 xか / a息 这类特殊音）。
            // 早先按路径深度排序取第一个，深度相同时完全看文件系统枚举顺序，
            // 一旦选中エクストラ，所有普通歌词都会「找不到别名」。
            // 改为挑别名最多的那个——那才是能正常唱歌的主音源。
            var candidates = Directory
                .EnumerateFiles(temp, "oto.ini", SearchOption.AllDirectories)
                .Select(p => (Path: p, Aliases: CountAliases(p)))
                .Where(c => c.Aliases > 0)
                .OrderByDescending(c => c.Aliases)
                .ToList();

            if (candidates.Count == 0)
            {
                throw new InvalidOperationException("压缩包里没有可用的 oto.ini");
            }

            var picked = candidates[0];
            var source = Path.GetDirectoryName(picked.Path)!;
            progress?.Invoke(candidates.Count > 1
                ? $"安装中…（包内 {candidates.Count} 个音源，选别名最多的：{Path.GetFileName(source)}，{picked.Aliases} 条）"
                : "安装中…");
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

        // 同名音源重装：把旧目录也删掉。
        // 只从索引里移除会留下孤儿目录，用户重装后磁盘翻倍却看不到变化。
        var previous = Load()
            .Where(b => string.Equals(b.Name, bank.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var old in previous)
        {
            if (!string.Equals(old.Directory, target, StringComparison.Ordinal)
                && Directory.Exists(old.Directory))
            {
                try
                {
                    Directory.Delete(old.Directory, recursive: true);
                }
                catch
                {
                    // 目录被占用时保留，不影响新音源
                }
            }
        }

        var banks = Load().Where(b => !string.Equals(b.Name, bank.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        banks.Insert(0, bank);
        Save(banks);
        return bank;
    }

    /// <summary>
    /// 数 oto.ini 里的别名行。
    /// 注意编码：UTAU 音源绝大多数是 Shift-JIS，用 UTF-8 读会抛异常，
    /// 早先的 catch 一律返回 0，导致多音源包里所有候选都被判成"空"。
    /// 这里按字节数 '=' 来算，与编码无关，Shift-JIS 的尾字节也不会误判
    /// （'=' 是 0x3D，不在 Shift-JIS 双字节范围 0x40-0xFC 的首字节里）。
    /// </summary>
    public static int CountAliases(string otoPath)
    {
        try
        {
            var bytes = File.ReadAllBytes(otoPath);
            var count = 0;
            var atLineStart = true;
            var hasEquals = false;
            foreach (var b in bytes)
            {
                if (b == (byte)'\n')
                {
                    if (hasEquals && !atLineStart)
                    {
                        count++;
                    }
                    atLineStart = true;
                    hasEquals = false;
                    continue;
                }
                if (b == (byte)' ' || b == (byte)'\t' || b == (byte)'\r')
                {
                    continue;
                }
                if (atLineStart && b == (byte)'#')
                {
                    // 注释行：跳到行尾
                    atLineStart = false;
                    hasEquals = false;
                    continue;
                }
                atLineStart = false;
                if (b == (byte)'=' && !hasEquals)
                {
                    hasEquals = true;
                }
            }
            if (hasEquals && !atLineStart)
            {
                count++;
            }
            return count;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>按 UTF-8 读文本，失败则回退 Shift-JIS（UTAU 音源的 oto.ini / character.txt 多为 Shift-JIS）。</summary>
    public static string[] ReadTextLines(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3)
                .Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        }
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes)
                .Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932).GetString(bytes)
                .Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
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
            // 不能用 File.ReadAllLines：它按 UTF-8 读，Shift-JIS 的 oto.ini 会解成乱码，
            // 于是 319 个别名全部被判成「采样缺失 319/319」（TETO 实测）。
            foreach (var line in ReadTextLines(bank.OtoPath))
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
        foreach (var line in ReadTextLines(path))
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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace ColorfulVoice.Services;

/// <param name="UstPath">导入后落在私有目录里的 UST 路径。</param>
/// <param name="FromZip">是否来自 zip。</param>
/// <param name="ExtraFiles">同目录一起复制过来的附带文件数。</param>
/// <param name="Candidates">zip 里所有 .ust 的相对路径（相对 zip 根；单个文件导入时为空）。</param>
/// <param name="PickedCandidate">Candidates 里实际选中的那个（单个文件导入时为空）。</param>
/// <param name="SourcePath">暂存后的本地源文件路径（换一个候选重导时用它）。</param>
/// <param name="DisplayName">用户选择的原始文件名。</param>
public sealed record UstImportResult(
    string UstPath,
    bool FromZip,
    int ExtraFiles,
    IReadOnlyList<string> Candidates,
    string PickedCandidate,
    string SourcePath,
    string DisplayName);

/// <summary>
/// UST 导入：单个 .ust 或打包的 .zip（zip 里可套一层文件夹）。
/// 导入后复制到应用私有目录，保证「最近项目」里的路径不会被系统清理掉。
/// </summary>
public static class UstImporter
{
    private static string ProjectsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ColorfulVoice", "projects");

    public static async Task<UstImportResult> ImportAsync(IStorageFile file, string? preferredUst = null)
    {
        var staged = await FileStaging.StageReadAsync(file);
        return ImportFromLocal(staged, file.Name, preferredUst);
    }

    /// <summary>从真实路径导入（Android 由 FileStaging 先落到缓存）。</summary>
    /// <param name="preferredUst">zip 里的多个 .ust 中优先选哪个（相对路径或文件名）。</param>
    public static UstImportResult ImportFromLocal(
        string localPath, string? displayName = null, string? preferredUst = null)
    {
        var name = displayName ?? Path.GetFileName(localPath);
        var isZip = localPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var id = Guid.NewGuid().ToString("N")[..12];
        var target = Path.Combine(ProjectsRoot, id);
        Directory.CreateDirectory(target);

        if (!isZip)
        {
            var fileName = Sanitize(name);
            if (!fileName.EndsWith(".ust", StringComparison.OrdinalIgnoreCase))
            {
                fileName += ".ust";
            }
            var dest = Path.Combine(target, fileName);
            File.Copy(localPath, dest, overwrite: true);

            // 选中的 .ust 就在一个自带音源的工程文件夹里（同级有 oto.ini 或 voicebank/oto.ini）时，
            // 把整个文件夹一起带过来，否则导入后打开会找不到音源。
            var copied = 0;
            var srcDir = Path.GetDirectoryName(Path.GetFullPath(localPath));
            if (srcDir is not null && HasVoicebank(srcDir))
            {
                foreach (var sibling in Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(srcDir, sibling);
                    if (rel == fileName)
                    {
                        continue;   // 已经复制过
                    }
                    var siblingDest = Path.Combine(target, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(siblingDest)!);
                    File.Copy(sibling, siblingDest, overwrite: true);
                    copied++;
                }
            }

            return new UstImportResult(dest, false, copied, Array.Empty<string>(), string.Empty, localPath, name);
        }

        var temp = Path.Combine(Path.GetTempPath(), "ustzip-" + id);
        Directory.CreateDirectory(temp);
        try
        {
            // 用 ZipExtractor：日文 UST 包的条目名多为 Shift-JIS 且未设 UTF-8 标志，
            // ZipFile.ExtractToDirectory 会按 CP437 解成乱码，里面的文件名全废。
            ZipExtractor.ExtractTo(localPath, temp);
            foreach (var junk in Directory.EnumerateFileSystemEntries(temp, "__MACOSX", SearchOption.AllDirectories).ToList())
            {
                Directory.Delete(junk, true);
            }

            // 扩展名大小写不敏感：Android 上 "*.ust" 匹配不到 SONG.UST。
            var all = Directory.EnumerateFiles(temp, "*", SearchOption.AllDirectories)
                .Where(p => p.EndsWith(".ust", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (all.Count == 0)
            {
                throw new InvalidOperationException("压缩包里没有 .ust 文件");
            }

            var candidates = all
                .Select(p => Path.GetRelativePath(temp, p).Replace(Path.DirectorySeparatorChar, '/'))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var ust = PickUst(all, temp, preferredUst);
            var picked = Path.GetRelativePath(temp, ust).Replace(Path.DirectorySeparatorChar, '/');

            var sourceDir = Path.GetDirectoryName(ust)!;
            var copiedFiles = 0;
            foreach (var file2 in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(sourceDir, file2);
                var dest = Path.Combine(target, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file2, dest, overwrite: true);
                copiedFiles++;
            }

            var destUst = Path.Combine(target, Path.GetRelativePath(sourceDir, ust));
            return new UstImportResult(
                destUst, true, Math.Max(0, copiedFiles - 1), candidates, picked, localPath, name);
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { }
        }
    }

    /// <summary>删掉一次导入复制出来的工程目录（用户改选另一个候选 UST 时用）。</summary>
    public static void Discard(UstImportResult result)
    {
        var dir = Path.GetDirectoryName(result.UstPath);
        if (dir is null || !Directory.Exists(dir))
        {
            return;
        }
        if (!Path.GetFullPath(dir).StartsWith(Path.GetFullPath(ProjectsRoot), StringComparison.Ordinal))
        {
            return;
        }
        try { Directory.Delete(dir, true); } catch { }
    }

    /// <summary>
    /// 多个 .ust 时的选择规则：指定优先 → 名字是 Main → 目录最浅 → 文件名。
    /// 不能只取「深度最小的第一个」：同目录下多个 UST 时那取决于文件系统枚举顺序，
    /// Y_netuizyo.zip（HamoHigh / HamoLow / Main 同目录）会稳定选中 HamoHigh.ust，
    /// 它比 Main.ust 高 5 个半音，听起来就是「整首歌偏高」。
    /// </summary>
    private static string PickUst(List<string> all, string root, string? preferredUst)
    {
        if (!string.IsNullOrWhiteSpace(preferredUst))
        {
            var want = preferredUst.Replace('\\', '/').Trim();
            var hit = all.FirstOrDefault(p => string.Equals(
                    Path.GetRelativePath(root, p).Replace(Path.DirectorySeparatorChar, '/'),
                    want, StringComparison.OrdinalIgnoreCase))
                ?? all.FirstOrDefault(p => string.Equals(
                    Path.GetFileName(p), Path.GetFileName(want), StringComparison.OrdinalIgnoreCase));
            if (hit is not null)
            {
                return hit;
            }
        }

        return all
            .OrderBy(p => string.Equals(
                Path.GetFileNameWithoutExtension(p), "main", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
            .ThenBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
            .First();
    }

    /// <summary>目录里是否自带音源（oto.ini 或 voicebank/oto.ini）。</summary>
    private static bool HasVoicebank(string dir) =>
        File.Exists(Path.Combine(dir, "oto.ini"))
        || File.Exists(Path.Combine(dir, "voicebank", "oto.ini"));

    private static string Sanitize(string name)
    {
        // 有的文件选择器给的 Name 带路径分隔符，先取文件名部分
        name = Path.GetFileName(name);
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }
        return string.IsNullOrWhiteSpace(name) ? "song.ust" : name;
    }
}

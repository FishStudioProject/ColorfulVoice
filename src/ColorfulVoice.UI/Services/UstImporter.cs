using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace ColorfulVoice.Services;

public sealed record UstImportResult(string UstPath, bool FromZip, int ExtraFiles);

/// <summary>
/// UST 导入：单个 .ust 或打包的 .zip（zip 里可套一层文件夹）。
/// 导入后复制到应用私有目录，保证「最近项目」里的路径不会被系统清理掉。
/// </summary>
public static class UstImporter
{
    private static string ProjectsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ColorfulVoice", "projects");

    public static async Task<UstImportResult> ImportAsync(IStorageFile file)
    {
        var staged = await FileStaging.StageReadAsync(file);
        return ImportFromLocal(staged, file.Name);
    }

    /// <summary>从真实路径导入（Android 由 FileStaging 先落到缓存）。</summary>
    public static UstImportResult ImportFromLocal(string localPath, string? displayName = null)
    {
        var isZip = localPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var id = Guid.NewGuid().ToString("N")[..12];
        var target = Path.Combine(ProjectsRoot, id);
        Directory.CreateDirectory(target);

        if (!isZip)
        {
            var name = Sanitize(displayName ?? Path.GetFileName(localPath));
            if (!name.EndsWith(".ust", StringComparison.OrdinalIgnoreCase))
            {
                name += ".ust";
            }
            var dest = Path.Combine(target, name);
            File.Copy(localPath, dest, overwrite: true);
            return new UstImportResult(dest, false, 0);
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

            var ust = Directory.EnumerateFiles(temp, "*.ust", SearchOption.AllDirectories)
                .OrderBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
                .FirstOrDefault()
                ?? throw new InvalidOperationException("压缩包里没有 .ust 文件");

            var sourceDir = Path.GetDirectoryName(ust)!;
            var copied = 0;
            foreach (var file2 in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(sourceDir, file2);
                var dest = Path.Combine(target, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file2, dest, overwrite: true);
                copied++;
            }

            var destUst = Path.Combine(target, Path.GetRelativePath(sourceDir, ust));
            return new UstImportResult(destUst, true, Math.Max(0, copied - 1));
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { }
        }
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }
        return string.IsNullOrWhiteSpace(name) ? "song.ust" : name;
    }
}

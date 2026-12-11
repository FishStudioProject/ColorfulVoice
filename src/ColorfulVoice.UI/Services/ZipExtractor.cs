using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ColorfulVoice.Services;

/// <summary>
/// ZIP 解压（正确处理文件名编码）。
///
/// <para>
/// 为什么不能直接用 <c>ZipFile.ExtractToDirectory</c>：
/// ZIP 规范规定「未设置 UTF-8 标志（general purpose bit 11）时文件名按 CP437 解释」，
/// 但现实中大量日文 UTAU 音源包是 <b>Shift-JIS 编码 + 不设标志</b>。
/// .NET 这时会按 CP437 解出乱码；更糟的是它把无法映射的字节直接变成
/// U+FFFD 替换符，<b>原始字节已经丢失</b>，拿到字符串后无法还原。
/// </para>
///
/// <para>
/// 所以这里不用 <see cref="ZipArchiveEntry.FullName"/>，
/// 而是自己解析中央目录，拿原始字节按 Shift-JIS / UTF-8 重新解码。
/// 文件内容仍走 <see cref="ZipArchive"/> 正常解压。
/// </para>
/// </summary>
public static class ZipExtractor
{
    private const uint CentralHeaderMagic = 0x02014b50; // PK\x01\x02
    private const uint LocalHeaderMagic = 0x04034b50;   // PK\x03\x04
    private const ushort Utf8Flag = 0x0800;

    static ZipExtractor()
    {
        // Shift-JIS 需要显式注册代码页（.NET Core 默认只带有限编码）
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>解压 ZIP 到 <paramref name="destDir"/>，返回写出的文件数。</summary>
    public static int ExtractTo(string zipPath, string destDir)
    {
        var rawNames = ReadRawNames(zipPath);

        using var archive = ZipFile.OpenRead(zipPath);
        var written = 0;

        for (var i = 0; i < archive.Entries.Count && i < rawNames.Count; i++)
        {
            var entry = archive.Entries[i];
            var name = SafeRelativePath(rawNames[i]);
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            var target = Path.Combine(destDir, name);
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\') || entry.Length == 0 && string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            var dir = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            entry.ExtractToFile(target, overwrite: true);
            written++;
        }

        return written;
    }

    /// <summary>
    /// 从中央目录读出每个条目的原始文件名字节，按 UTF-8 标志或启发式解码。
    /// </summary>
    private static List<string> ReadRawNames(string zipPath)
    {
        var data = File.ReadAllBytes(zipPath);
        var names = new List<string>();

        // 从文件尾往前找中央目录结束记录（EOCD）
        var eocd = -1;
        for (var i = data.Length - 22; i >= 0 && i >= data.Length - 65_557; i--)
        {
            if (BitConverter.ToUInt32(data, i) == 0x06054b50) // PK\x05\x06
            {
                eocd = i;
                break;
            }
        }

        if (eocd < 0)
        {
            throw new InvalidDataException("不是有效的 ZIP（找不到中央目录）");
        }

        var count = BitConverter.ToUInt16(data, eocd + 10);
        var cdOffset = BitConverter.ToUInt32(data, eocd + 16);
        var pos = (int)cdOffset;

        for (var n = 0; n < count && pos + 46 <= data.Length; n++)
        {
            if (BitConverter.ToUInt32(data, pos) != CentralHeaderMagic)
            {
                break;
            }

            var flags = BitConverter.ToUInt16(data, pos + 8);
            var nameLen = BitConverter.ToUInt16(data, pos + 28);
            var extraLen = BitConverter.ToUInt16(data, pos + 30);
            var commentLen = BitConverter.ToUInt16(data, pos + 32);

            var raw = new byte[nameLen];
            Array.Copy(data, pos + 46, raw, 0, nameLen);

            names.Add(DecodeName(raw, (flags & Utf8Flag) != 0));

            pos += 46 + nameLen + extraLen + commentLen;
        }

        return names;
    }

    /// <summary>设置了 UTF-8 标志就按 UTF-8，否则在 Shift-JIS / UTF-8 / CP437 里挑最像文本的。</summary>
    private static string DecodeName(byte[] raw, bool utf8Flag)
    {
        if (IsAscii(raw))
        {
            return Encoding.ASCII.GetString(raw);
        }

        if (utf8Flag)
        {
            return Encoding.UTF8.GetString(raw);
        }

        var candidates = new[]
        {
            TryDecode(raw, 932),     // Shift-JIS（UTAU 音源主流）
            TryDecode(raw, 65001),   // UTF-8（部分打包工具不设标志）
            TryDecode(raw, 437),     // CP437（规范默认）
        };

        string? best = null;
        var bestScore = int.MinValue;
        foreach (var c in candidates)
        {
            var score = Score(c);
            if (score > bestScore)
            {
                bestScore = score;
                best = c;
            }
        }

        return best ?? Encoding.UTF8.GetString(raw);
    }

    private static bool IsAscii(byte[] raw)
    {
        foreach (var b in raw)
        {
            if (b >= 0x80)
            {
                return false;
            }
        }
        return true;
    }

    private static string? TryDecode(byte[] raw, int codePage)
    {
        try
        {
            // 用 Exception 回退：解码失败要能被察觉，而不是静默塞替换符
            var enc = Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback,
                DecoderFallback.ExceptionFallback);
            return enc.GetString(raw);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>越大越像正常文本：假名/汉字/ASCII 加分，替换符与控制符减分。</summary>
    private static int Score(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return int.MinValue;
        }

        var score = 0;
        foreach (var c in text)
        {
            score += c switch
            {
                '\uFFFD' => -100,
                < ' ' => -50,
                >= '\u3040' and <= '\u30FF' => 5,   // 平假名 / 片假名
                >= '\u4E00' and <= '\u9FFF' => 5,   // 汉字
                >= ' ' and <= '~' => 2,             // ASCII 可见
                _ => -3,
            };
        }
        return score;
    }

    /// <summary>统一分隔符并去掉越界路径（..），避免解压到目标目录之外。</summary>
    private static string SafeRelativePath(string name)
    {
        var normalized = name.Replace('\\', '/');
        var parts = new List<string>();
        foreach (var part in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "." || part == "..")
            {
                continue;
            }
            parts.Add(part);
        }
        return string.Join(Path.DirectorySeparatorChar, parts);
    }
}

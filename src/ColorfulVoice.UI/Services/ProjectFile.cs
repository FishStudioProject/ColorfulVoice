using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ColorfulVoice.Controls;
using NanoFish.Interop;

namespace ColorfulVoice.Services;

/// <summary>
/// 工程文件（<c>.cvproj</c>，JSON）。
///
/// 只存 UST 表达不了的东西：音源路径、每个音符的力度/颤音/音高曲线，
/// 以及编辑时的附加字段原文。导出 UST 会丢掉这些，所以需要自己的格式。
///
/// 设计上刻意保持"人能读"：字段名直白、数字不做编码，
/// 出问题时用文本编辑器就能看出哪一项坏了。
/// </summary>
public sealed class ProjectFile
{
    /// <summary>
    /// 格式版本。
    /// 1 = 曲线 Y 是 UST 的 0.1 半音单位（历史遗留）；
    /// 2 = 曲线 Y 是半音（与编辑器/引擎一致），读 1 时自动换算。
    /// </summary>
    public int Format { get; set; } = 2;

    /// <summary>写文件时的程序版本，方便排查。</summary>
    public string App { get; set; } = "ColorfulVoice";

    /// <summary>工程标题（默认取文件名）。</summary>
    public string Title { get; set; } = "未命名工程";

    public double Tempo { get; set; } = 120;

    /// <summary>音源 oto.ini 的绝对路径；未选音源时为 null。</summary>
    public string? OtoPath { get; set; }

    /// <summary>来源 UST（如果这个工程是从 UST 打开的），否则 null。</summary>
    public string? SourceUst { get; set; }

    public List<ProjectNote> Notes { get; set; } = new();

    /// <summary>工程里的一个音符。字段与 <see cref="PianoNote"/> 一一对应。</summary>
    public sealed class ProjectNote
    {
        public int Id { get; set; }
        public long StartTick { get; set; }
        public long LengthTicks { get; set; }
        public int NoteNum { get; set; }
        public string Lyric { get; set; } = "a";
        public int Velocity { get; set; } = 100;
        public double VibratoDepth { get; set; }
        public double VibratoPeriod { get; set; } = 180;

        /// <summary>UST 附加字段原文（PBS/PBW/PBY 之外的自定义标签），可为空。</summary>
        public string? Extras { get; set; }

        /// <summary>音高曲线点；没有曲线时为 null（不写进 JSON）。</summary>
        public List<ProjectPoint>? Curve { get; set; }
    }

    public sealed class ProjectPoint
    {
        public double X { get; set; }
        public double Y { get; set; }

        /// <summary>'s' / 'r' / 'j'；线性时省略。</summary>
        public char? Shape { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>把当前编辑器状态打包成工程对象。</summary>
    public static ProjectFile FromEditor(
        string title,
        double tempo,
        string? otoPath,
        string? sourceUst,
        IEnumerable<PianoNote> notes,
        IReadOnlyDictionary<int, string> extras)
    {
        var file = new ProjectFile
        {
            Title = title,
            Tempo = tempo,
            OtoPath = otoPath,
            SourceUst = sourceUst,
        };

        foreach (var n in notes.OrderBy(n => n.StartTick))
        {
            var extra = extras.TryGetValue(n.Id, out var raw) ? raw : null;
            file.Notes.Add(new ProjectNote
            {
                Id = n.Id,
                StartTick = n.StartTick,
                LengthTicks = n.LengthTicks,
                NoteNum = n.NoteNum,
                Lyric = n.Lyric,
                Velocity = n.Velocity,
                VibratoDepth = n.VibratoDepth,
                VibratoPeriod = n.VibratoPeriod,
                Extras = string.IsNullOrWhiteSpace(extra) ? null : extra,
                Curve = n.Curve is null || n.Curve.Points.Count == 0
                    ? null
                    : n.Curve.Points.Select(p => new ProjectPoint
                    {
                        X = p.X,
                        Y = p.Y,
                        Shape = p.Shape == '\0' ? null : p.Shape,
                    }).ToList(),
            });
        }

        return file;
    }

    /// <summary>把工程对象还原成音符列表与附加字段表。</summary>
    public (List<PianoNote> Notes, Dictionary<int, string> Extras) ToEditor()
    {
        var notes = new List<PianoNote>(Notes.Count);
        var extras = new Dictionary<int, string>();

        foreach (var n in Notes)
        {
            var note = new PianoNote
            {
                Id = n.Id,
                StartTick = n.StartTick,
                LengthTicks = Math.Max(1, n.LengthTicks),
                NoteNum = n.NoteNum,
                Lyric = string.IsNullOrWhiteSpace(n.Lyric) ? "a" : n.Lyric,
                Velocity = n.Velocity,
                VibratoDepth = n.VibratoDepth,
                VibratoPeriod = n.VibratoPeriod,
            };

            if (n.Curve is { Count: > 0 })
            {
                var curve = new PitchCurve();
                foreach (var p in n.Curve)
                {
                    curve.Points.Add(new PitchPoint
                    {
                        X = p.X,
                        Y = p.Y,
                        Shape = p.Shape ?? '\0',
                    });
                }
                note.Curve = curve;
            }

            if (!string.IsNullOrWhiteSpace(n.Extras))
            {
                extras[note.Id] = n.Extras!;
            }

            notes.Add(note);
        }

        return (notes, extras);
    }

    public void Save(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }

    public static ProjectFile Load(string path)
    {
        var json = File.ReadAllText(path);
        var file = JsonSerializer.Deserialize<ProjectFile>(json, Options)
                   ?? throw new InvalidDataException("工程文件是空的");
        if (file.Format > 2)
        {
            throw new InvalidDataException($"工程格式版本 {file.Format} 比当前程序新，请升级 ColorfulVoice");
        }
        if (file.Format < 2)
        {
            // v1 的曲线 Y 是 0.1 半音单位（当年直接把 UST 的 PBY 原值存了进来）
            foreach (var n in file.Notes)
            {
                if (n.Curve is null)
                {
                    continue;
                }
                foreach (var p in n.Curve)
                {
                    p.Y /= 10.0;
                }
            }
        }
        return file;
    }

    /// <summary>标题缺省时用文件名补上。</summary>
    public static string TitleFromPath(string path) =>
        Path.GetFileNameWithoutExtension(path) is { Length: > 0 } name ? name : "未命名工程";
}

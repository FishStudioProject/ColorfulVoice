using System;
using System.Collections.Generic;
using System.Linq;
using ColorfulVoice.Controls;
using NanoFish.Interop;

namespace ColorfulVoice.Services;

/// <summary>
/// 把编辑器里的音符列表转成引擎输入（<see cref="UstNoteData"/>）。
/// 试听、导出 WAV、最近项目里对 .cvproj 导出 WAV 都用这一份，保证三条路径一致。
/// </summary>
public static class NoteDataBuilder
{
    public static List<UstNoteData> Build(IReadOnlyList<PianoNote> notes, IReadOnlyDictionary<int, string> extras) =>
        notes
            .OrderBy(n => n.StartTick)
            .Select(n => new UstNoteData
            {
                StartTick = (uint)n.StartTick,
                LengthTicks = (uint)n.LengthTicks,
                NoteNum = n.NoteNum,
                Lyric = n.Lyric,
                IsRest = n.Lyric is "R" or "r" or "-",
                Extras = WithVelocity(
                    PitchCurve.ReplaceLines(extras.TryGetValue(n.Id, out var raw) ? raw : string.Empty, n.Curve),
                    n.Velocity, n.VibratoDepth, n.VibratoPeriod),
            })
            .ToList();

    /// <summary>把力度与颤音写进附加字段（Velocity= / VBR=），其余字段原样保留。</summary>
    public static string WithVelocity(string extras, int velocity, double vibratoDepth, double vibratoPeriod)
    {
        var lines = extras
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(l => !l.TrimStart().StartsWith("Velocity=", StringComparison.OrdinalIgnoreCase)
                        && !l.TrimStart().StartsWith("VBR=", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (velocity != 100)
        {
            lines.Add($"Velocity={velocity}");
        }
        if (vibratoDepth > 0)
        {
            // VBR=length,period,depth,in,out,shift,drift
            // length 是颤音占音符长度的百分比（UTAU 约定，0..100），不是周期毫秒。
            // length/in/out/shift/drift 沿用原 extras 里已有的值，避免改一次属性就丢掉。
            var shape = ParseVibratoShape(extras);
            lines.Add($"VBR={shape.Length:0},{vibratoPeriod:0},{vibratoDepth:0}," +
                      $"{shape.FadeIn:0},{shape.FadeOut:0},{shape.Shift:0},{shape.Drift:0}");
        }
        return string.Join("\n", lines);
    }

    /// <summary>
    /// 从已有的 VBR 行里取出 length/in/out/shift/drift，保留用户/原文件的颤音形状。
    /// 没有 VBR 行时给默认值：后 50% 颤音、前后各 20% 淡入淡出。
    /// </summary>
    public static (double Length, double FadeIn, double FadeOut, double Shift, double Drift) ParseVibratoShape(string extras)
    {
        foreach (var line in extras.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var t = line.Trim();
            if (!t.StartsWith("VBR=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var parts = t[4..].Split(',');
            double Get(int i, double fallback) =>
                i < parts.Length && double.TryParse(parts[i], out var v) ? v : fallback;
            // length 夹到 0..100：旧版本错误写入的 180 之类的值不能沿用，否则等于全音符颤音
            return (Math.Clamp(Get(0, 50), 0, 100), Math.Clamp(Get(3, 20), 0, 100),
                Math.Clamp(Get(4, 20), 0, 100), Get(5, 0), Get(6, 0));
        }
        return (50, 20, 20, 0, 0);
    }

    /// <summary>把 UST 的 Velocity= 行读回编辑器（没有或非法时返回 100）。</summary>
    public static int ParseVelocity(string extras)
    {
        foreach (var line in extras.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var t = line.Trim();
            if (t.StartsWith("Velocity=", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(t["Velocity=".Length..].Trim(), out var v))
            {
                return Math.Clamp(v, 0, 200);
            }
        }
        return 100;
    }

    /// <summary>把 UST 的 VBR= 行读回编辑器（depth/period；没有或非法时返回 0/180）。</summary>
    public static (double Depth, double Period) ParseVibrato(string extras)
    {
        foreach (var line in extras.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var t = line.Trim();
            if (!t.StartsWith("VBR=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var parts = t[4..].Split(',');
            double Get(int i, double fallback) =>
                i < parts.Length && double.TryParse(parts[i], out var v) ? v : fallback;
            return (Get(2, 0), Get(1, 180));
        }
        return (0, 180);
    }
}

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
                IsRest = n.Lyric == "R",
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
            lines.Add($"VBR={vibratoPeriod:0},{vibratoPeriod:0},{vibratoDepth:0},20,20,0,0");
        }
        return string.Join("\n", lines);
    }
}

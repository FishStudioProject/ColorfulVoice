using System.Text;

namespace NanoFish.Interop;

/// <summary>把编辑后的音符写回 UST（附加字段原样透传，避免丢 PBS/Envelope）。</summary>
public static class UstWriter
{
    public static void Save(string path, float tempo, IReadOnlyList<UstNoteData> notes)
    {
        var (native, blob) = Encode(notes);

        unsafe
        {
            fixed (NfNoteNative* notePtr = native)
            fixed (byte* blobPtr = blob.Length > 0 ? blob : Array.Empty<byte>())
            {
                var status = (NfStatus)NativeMethods.nanofish_save_ust(
                    path, tempo, notePtr, (nuint)native.Length, blobPtr, (nuint)blob.Length);
                if (status != NfStatus.Ok)
                {
                    throw new NanoFishException(status, NanoFish.LastError);
                }
            }
        }
    }

    /// <summary>
    /// 把音符编码成 C ABI 需要的定长结构 + extras blob。
    /// 保存与「按内存音符渲染」共用同一套编码，保证两条路径看到的音符完全一致。
    /// </summary>
    internal static (NfNoteNative[] Native, byte[] Blob) Encode(IReadOnlyList<UstNoteData> notes)
    {
        var blob = new List<byte>();
        var native = new NfNoteNative[notes.Count];

        unsafe
        {
            for (var i = 0; i < notes.Count; i++)
            {
                var note = notes[i];
                var lyric = Encoding.UTF8.GetBytes(note.Lyric);
                var lyricLen = Utf8PrefixLength(lyric, 63);
                for (var j = 0; j < lyricLen; j++)
                {
                    native[i].Lyric[j] = lyric[j];
                }
                native[i].Lyric[lyricLen] = 0;

                var extras = Encoding.UTF8.GetBytes(note.Extras);
                native[i].StartTick = note.StartTick;
                native[i].LengthTicks = note.LengthTicks;
                native[i].NoteNum = note.NoteNum;
                native[i].Flags = note.IsRest ? 1u : 0u;
                native[i].ExtrasOff = (uint)blob.Count;
                native[i].ExtrasLen = (uint)extras.Length;
                blob.AddRange(extras);
            }
        }

        return (native, blob.ToArray());
    }

    /// <summary>
    /// 取 UTF-8 字节串在 max 字节内的最长合法前缀。
    /// 直接按字节截会把多字节字符截半，Rust 侧 to_string_lossy 会读成 U+FFFD。
    /// </summary>
    public static int Utf8PrefixLengthForTest(byte[] bytes, int max) => Utf8PrefixLength(bytes, max);

    internal static int Utf8PrefixLength(ReadOnlySpan<byte> bytes, int max)
    {
        if (bytes.Length <= max)
        {
            return bytes.Length;
        }
        var len = max;
        // 回退到字符边界：跳过所有 10xxxxxx 续字节
        while (len > 0 && (bytes[len] & 0xC0) == 0x80)
        {
            len--;
        }
        return len;
    }
}

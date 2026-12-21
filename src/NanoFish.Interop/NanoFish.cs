using System.Reflection;
using System.Runtime.InteropServices;

namespace NanoFish.Interop;

/// <summary>NanoFish 引擎异常，携带 Rust 端 last_error 文本。</summary>
public sealed class NanoFishException : Exception
{
    public NfStatus Status { get; }

    public NanoFishException(NfStatus status, string message) : base(message) => Status = status;
}

/// <summary>
/// 安装 <c>NANOFISH_LIB</c> 解析器。放在 <see cref="NativeMethods"/> 的静态构造里调用，
/// 保证无论从哪个类进入（NanoFish / UstLoader / OtoLoader / Voicebank / AudioPlayback）都会先装上。
/// 加载顺序：环境变量 <c>NANOFISH_LIB</c> → 程序目录 → 系统默认搜索路径。
/// </summary>
internal static class NativeFishResolver
{
    private static int _installed;

    internal static void Ensure()
    {
        if (Interlocked.Exchange(ref _installed, 1) != 0)
        {
            return;
        }

        try
        {
            NativeLibrary.SetDllImportResolver(typeof(NativeFishResolver).Assembly, Resolve);
        }
        catch (InvalidOperationException)
        {
            // 已有其他模块安装了解析器，退回到默认行为。
        }
    }

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, NativeMethods.Lib, StringComparison.Ordinal))
        {
            return IntPtr.Zero;
        }

        return TryLoadFrom(Environment.GetEnvironmentVariable("NANOFISH_LIB"))
            ?? TryLoadFrom(Path.Combine(AppContext.BaseDirectory, "libnanofish.so"))
            ?? TryLoadFrom(Path.Combine(AppContext.BaseDirectory, "libnanofish.dylib"))
            ?? TryLoadFrom(Path.Combine(AppContext.BaseDirectory, "nanofish.dll"))
            ?? IntPtr.Zero;
    }

    private static IntPtr? TryLoadFrom(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return null;
        }
        return NativeLibrary.TryLoad(path, out var handle) ? handle : null;
    }
}

/// <summary>对 NanoFish C ABI 的薄封装。</summary>
public static class NanoFish
{
    /// <summary>引擎版本号，例如 <c>0.1.0</c>。</summary>
    public static string Version =>
        Marshal.PtrToStringUTF8(NativeMethods.nanofish_version()) ?? string.Empty;

    /// <summary>进度回调（C# 侧），参数为 (已处理, 总数)。</summary>
    public static Action<int, int>? ProgressHandler { get; set; }

    // 委托必须保持引用，否则 GC 回收后引擎回调会踩空
    private static NativeMethods.NfProgressCallback? _progressDelegate;

    /// <summary>注册渲染进度回调；传 null 取消。</summary>
    public static void SetProgressHandler(Action<int, int>? handler)
    {
        ProgressHandler = handler;
        if (handler is null)
        {
            _progressDelegate = null;
            NativeMethods.nanofish_set_progress_callback(IntPtr.Zero);
            return;
        }

        _progressDelegate = (done, total) =>
        {
            try
            {
                ProgressHandler?.Invoke((int)done, (int)total);
            }
            catch
            {
                // 回调里抛异常会跨过 FFI 边界，绝不能传出去
            }
        };
        NativeMethods.nanofish_set_progress_callback(
            Marshal.GetFunctionPointerForDelegate(_progressDelegate));
    }

    /// <summary>设置呼吸音别名（null 关闭）。</summary>
    public static void SetBreathAlias(string? alias)
    {
        var ptr = IntPtr.Zero;
        try
        {
            if (!string.IsNullOrWhiteSpace(alias))
            {
                ptr = Marshal.StringToCoTaskMemUTF8(alias);
            }
            NativeMethods.nanofish_set_breath_alias(ptr);
        }
        finally
        {
            if (ptr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(ptr);
            }
        }
    }

    /// <summary>最近一次渲染的统计与警告（引擎内记录，手机端用来诊断）。</summary>
    public static string LastRenderWarnings
    {
        get
        {
            var ptr = NativeMethods.nanofish_last_warnings();
            // 警告是 UTF-8 中文：用 PtrToStringAnsi 在 Windows 中文系统上会按 GBK 解成乱码
            return ptr == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUTF8(ptr) ?? string.Empty;
        }
    }

    /// <summary>当前线程最近一次 FFI 调用的错误描述。</summary>
    public static string LastError =>
        Marshal.PtrToStringUTF8(NativeMethods.nanofish_last_error()) ?? string.Empty;

    /// <summary>调用 Rust 渲染整首 UST 为 PCM；返回的缓冲区由调用方 Dispose。</summary>
    public static AudioBuffer RenderUst(string ustPath, string otoPath, string voiceDir,
        uint sampleRate = 48_000)
    {
        var status = (NfStatus)NativeMethods.nanofish_render_ust(
            ustPath, otoPath, voiceDir, sampleRate, out var native);
        if (status != NfStatus.Ok)
        {
            throw new NanoFishException(status, LastError);
        }
        return new AudioBuffer(native);
    }

    /// <summary>
    /// 按宿主内存中的音符渲染（不经磁盘 UST）。
    /// 编辑后的歌词、音高曲线、颤音等会立刻反映到试听与导出里。
    /// </summary>
    public static AudioBuffer RenderNotes(IReadOnlyList<UstNoteData> notes, float tempo,
        string otoPath, string voiceDir, uint sampleRate = 48_000)
    {
        var (native, blob) = UstWriter.Encode(notes);

        unsafe
        {
            fixed (NfNoteNative* notePtr = native)
            fixed (byte* blobPtr = blob.Length > 0 ? blob : Array.Empty<byte>())
            {
                var status = (NfStatus)NativeMethods.nanofish_render_notes(
                    otoPath, voiceDir, sampleRate, tempo,
                    notePtr, (nuint)native.Length, blobPtr, (nuint)blob.Length, out var buffer);
                if (status != NfStatus.Ok)
                {
                    throw new NanoFishException(status, LastError);
                }
                return new AudioBuffer(buffer);
            }
        }
    }

    /// <summary>生成单声道正弦波，返回的缓冲区由调用方 Dispose。</summary>
    public static AudioBuffer GenerateSine(float frequencyHz, uint sampleRate = 48_000, uint durationMs = 100)
    {
        var status = (NfStatus)NativeMethods.nanofish_generate_sine(
            frequencyHz, sampleRate, durationMs, out var native);

        if (status != NfStatus.Ok)
        {
            throw new NanoFishException(status, LastError);
        }
        return new AudioBuffer(native);
    }
}

/// <summary>
/// 引擎分配、宿主只读的音频缓冲区。
/// <see cref="Samples"/> 直接映射非托管内存，不产生拷贝；必须 <see cref="Dispose"/>。
/// </summary>
public sealed class AudioBuffer : IDisposable
{
    private NfAudioBufferNative _native;
    private bool _disposed;

    internal AudioBuffer(NfAudioBufferNative native)
    {
        _native = native;
        // 让 GC 感知这块非托管内存（4 字节/样本）
        GC.AddMemoryPressure(checked((long)native.Len * sizeof(float)));
    }

    public uint SampleRate => _native.SampleRate;

    public int Length => checked((int)_native.Len);

    public bool IsDisposed => _disposed;

    /// <summary>零拷贝样本视图；缓冲区释放后访问会抛 <see cref="ObjectDisposedException"/>。</summary>
    public unsafe ReadOnlySpan<float> Samples
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return new ReadOnlySpan<float>((void*)_native.Data, checked((int)_native.Len));
        }
    }

    /// <summary>直接调用 Rust 端计算 RMS，用于交叉验证映射内容。</summary>
    public float Rms()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return NativeMethods.nanofish_rms(_native.Data, _native.Len);
    }

    /// <summary>非托管数据指针（测试用来验证 Span 确实指向引擎内存）。</summary>
    public IntPtr DataPointer => _native.Data;

    /// <summary>调用方忘 Dispose 时兜底，避免静默泄漏非托管内存。</summary>
    ~AudioBuffer() => Dispose();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        GC.SuppressFinalize(this);
        GC.RemoveMemoryPressure(checked((long)_native.Len * sizeof(float)));
        NativeMethods.nanofish_free_audio(ref _native); // Rust 端把结构体清零
        _native = default;
    }
}
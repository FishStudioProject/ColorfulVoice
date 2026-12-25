using System.Runtime.InteropServices;

namespace NanoFish.Interop;

/// <summary>
/// 原生播放器（miniaudio）。没有声卡时自动回退 null 后端，
/// 位置仍按真实时钟推进，因此播放头逻辑在任何机器上都能工作。
/// </summary>
public sealed class AudioPlayback : IDisposable
{
    private IntPtr _player;
    private float[] _samples = Array.Empty<float>();
    /// <summary>直接引用引擎缓冲区（不复制 PCM）；为 null 时用 <see cref="_samples"/>。</summary>
    private AudioBuffer? _buffer;
    private int _cursor;
    /// <summary>跳转起点（秒）：原生播放器重建后位置从 0 计，这里补回偏移。</summary>
    private double _offsetSeconds;
    private bool _disposed;

    public const int SampleRate = 48_000;

    public AudioPlayback()
    {
        _player = NativeMethods.nanofish_player_create(SampleRate, 1);
        if (_player == IntPtr.Zero)
        {
            throw new InvalidOperationException("无法创建音频设备（无可用后端）");
        }
    }

    public bool IsNullBackend => NativeMethods.nanofish_player_is_null(_player) == 1;

    public bool IsPlaying { get; private set; }

    /// <summary>播放增益（0..1），在推送时逐样本缩放；1 为原始音量。</summary>
    public float Gain { get; set; } = 1f;

    private float[] _pushBuffer = Array.Empty<float>();

    /// <summary>已播放秒数（设备时钟，含跳转起点）。</summary>
    public double PositionSeconds =>
        _offsetSeconds + NativeMethods.nanofish_player_position(_player) / (double)SampleRate;

    /// <summary>音频总时长（秒）。</summary>
    public double DurationSeconds => TotalSamples / (double)SampleRate;

    /// <summary>
    /// 跳到指定秒数。环形缓冲里排着的旧数据会继续出声，所以直接重建底层播放器，
    /// 再从头按新游标补数据；播放中调用会保持播放状态。
    /// </summary>
    public void Seek(double seconds)
    {
        if (_disposed)
        {
            return;
        }
        var total = TotalSamples;
        var index = (int)Math.Clamp(seconds * SampleRate, 0, Math.Max(0, total));
        var wasPlaying = IsPlaying;
        Stop();
        if (_player != IntPtr.Zero)
        {
            NativeMethods.nanofish_player_destroy(_player);
            _player = NativeMethods.nanofish_player_create(SampleRate, 1);
            if (_player == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法创建音频设备（无可用后端）");
            }
        }
        _cursor = index;
        _offsetSeconds = index / (double)SampleRate;
        if (wasPlaying)
        {
            Start();
        }
    }

    public int QueuedFrames => (int)NativeMethods.nanofish_player_queued(_player);

    /// <summary>装载待播 PCM（单声道），会复制一份供分块推送。</summary>
    public void Load(ReadOnlySpan<float> samples)
    {
        _samples = samples.ToArray();
        _buffer = null;
        _cursor = 0;
        _offsetSeconds = 0;
    }

    /// <summary>
    /// 直接播放引擎分配的缓冲区（零拷贝）。
    /// 调用方必须保证在播放/释放播放器之前不 Dispose 该缓冲区。
    /// </summary>
    public void Load(AudioBuffer buffer)
    {
        _buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
        _samples = Array.Empty<float>();
        _cursor = 0;
        _offsetSeconds = 0;
    }

    private int TotalSamples => _buffer?.Length ?? _samples.Length;

    public void Start()
    {
        if (_disposed || IsPlaying)
        {
            return;
        }
        // 先把环形缓冲填到一半以上再启动，避免开头几拍欠载
        for (var i = 0; i < 8 && QueuedFrames < SampleRate / 2; i++)
        {
            Pump();
        }
        IsPlaying = NativeMethods.nanofish_player_start(_player) == 0;
    }

    public void Stop()
    {
        if (_disposed || !IsPlaying)
        {
            return;
        }
        NativeMethods.nanofish_player_stop(_player);
        IsPlaying = false;
    }

    /// <summary>补充环形缓冲，由 UI 定时器周期调用。</summary>
    public void Pump()
    {
        var total = TotalSamples;
        if (_disposed || _cursor >= total)
        {
            return;
        }
        // 每次补 1 秒，UI 定时器偶尔抖动也不会断流
        var chunk = Math.Min(SampleRate, total - _cursor);
        if (_pushBuffer.Length < chunk)
        {
            _pushBuffer = new float[chunk];
        }
        // 音量在推送时应用：改动音量对正在播放的片段也生效
        var gain = Gain;
        var unity = Math.Abs(gain - 1f) < 1e-4;
        if (_buffer is not null)
        {
            var span = _buffer.Samples;
            if (unity)
            {
                span.Slice(_cursor, chunk).CopyTo(_pushBuffer);
            }
            else
            {
                for (var i = 0; i < chunk; i++)
                {
                    _pushBuffer[i] = span[_cursor + i] * gain;
                }
            }
        }
        else if (unity)
        {
            Array.Copy(_samples, _cursor, _pushBuffer, 0, chunk);
        }
        else
        {
            for (var i = 0; i < chunk; i++)
            {
                _pushBuffer[i] = _samples[_cursor + i] * gain;
            }
        }
        unsafe
        {
            fixed (float* p = &_pushBuffer[0])
            {
                var written = NativeMethods.nanofish_player_push(_player, p, (uint)chunk);
                _cursor += (int)written;
            }
        }
    }

    public bool Finished => _cursor >= TotalSamples && QueuedFrames == 0;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Stop();
        if (_player != IntPtr.Zero)
        {
            NativeMethods.nanofish_player_destroy(_player);
            _player = IntPtr.Zero;
        }
    }
}

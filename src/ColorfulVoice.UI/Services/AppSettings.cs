using System;
using System.IO;
using System.Text.Json;

namespace ColorfulVoice.Services;

/// <summary>
/// 应用设置（持久化到 <c>%AppData%/ColorfulVoice/settings.json</c>）。
/// 只保存真正会改变行为的项，避免界面出现「改了没用」的开关。
/// </summary>
public sealed class AppSettings
{
    private static string Path_ => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ColorfulVoice", "settings.json");

    private static AppSettings? _current;

    /// <summary>当前设置（首次访问时从磁盘读取，失败则用默认值）。</summary>
    public static AppSettings Current => _current ??= Load();

    /// <summary>网格吸附（tick）：120 = 1/4 拍，60 = 1/8，30 = 1/16。</summary>
    public long SnapTicks { get; set; } = 30;

    /// <summary>试听音量（0–100，界面值）。</summary>
    public int Volume { get; set; } = 100;

    /// <summary>循环播放。</summary>
    public bool Loop { get; set; }

    /// <summary>休止处插入呼吸音（别名 br）。</summary>
    public bool BreathEnabled { get; set; }

    /// <summary>打开工程后自动滚动到音符范围。</summary>
    public bool AutoFit { get; set; } = true;

    /// <summary>音量换算成增益系数（0..1）。</summary>
    public float Gain => Math.Clamp(Volume, 0, 100) / 100f;

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(Path_))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path_)) ?? new AppSettings();
            }
        }
        catch
        {
            // 设置损坏时退回默认值，不让启动失败
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(Path_)!;
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path_, JsonSerializer.Serialize(this,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 只读文件系统上保存失败不影响本次会话
        }
    }

    /// <summary>重置为默认值并落盘。</summary>
    public void Reset()
    {
        SnapTicks = 30;
        Volume = 100;
        Loop = false;
        BreathEnabled = false;
        AutoFit = true;
        Save();
    }
}

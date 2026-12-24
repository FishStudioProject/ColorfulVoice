# ColorfulVoice

一个用 UTAU 音源唱歌的歌声合成器，桌面（Windows / macOS / Linux）与 Android 都能跑。

- 导入 UTAU 音源（CV / VCV / CVVC），画音符、填歌词、调音高曲线，直接试听并导出 WAV。
- 引擎与界面彻底分离：合成引擎 **NanoFish** 是纯 Rust 库，界面 **ColorfulVoice** 是 Avalonia / C#。
- 开源：宿主 **AGPL-3.0**，引擎 **LGPL-3.0-or-later**。

![编辑器](docs/editor-current.png)

## 功能

- **钢琴卷帘编辑**：画笔绘制、拖动移动、拖右边缘改时值（往左拖即缩短）、橡皮擦除、框选、复制粘贴、撤销重做、吸附（1/4、1/8、1/16 拍）、缩放与平移。
- **音高曲线**：双击音符创建，拖动控制点调整半音（±24，吸附 1/2 半音），支持 UST 的 `PBS / PBW / PBY / PBM`（`s` 缓动、`r` 反向、`j` 阶跃）。
- **音源管理**：ZIP 或文件夹安装，自动识别音源类型（CV / VCV / CVVC），多音源包自动选择别名最全的那个，缺失别名会列出来。
- **歌词**：批量填入（空格或逗号分隔），支持罗马音、平假名、片假名、汉字注音、长音、促音、休止。
- **音符属性**：歌词、音高、时值、力度（Velocity）、颤音深度与周期。
- **速度**：随时改 BPM，播放与导出时长跟着变。
- **工程文件**：`.cvproj`（JSON）保存音源路径、力度、颤音、音高曲线；`.ust` 可导入导出。
- **试听与导出**：后台渲染并显示进度条，导出 16-bit WAV。
- **自适应界面**：宽屏与窄屏两套布局，手机竖屏可用。

## 快速开始

### 需要什么

| 项目 | 要求 |
| --- | --- |
| 引擎 | Rust 1.75+（仅编译时需要） |
| 桌面端 | .NET 8 SDK |
| Android | .NET 10 SDK + Android workload，Android 5.0（API 23）以上 |
| 音源 | 任意 UTAU 音源（含 `oto.ini` 的文件夹或 ZIP） |

### 构建并运行（桌面）

```bash
# 1) 编译引擎
cd ../NanoFish && cargo build --release

# 2) 编译宿主并启动
cd ../ColorfulVoice && ./scripts/build.sh
dotnet run -c Release --project src/ColorfulVoice.App
```

### 第一次使用

1. **更多 → 音源管理**，导入一个 UTAU 音源（ZIP 或文件夹）。
2. 首页 **创建新作品**（或 **导入项目** 打开现成的 UST）。
3. 在卷帘空白处拖动画出音符，**歌词** 按钮批量填词，双击音符加音高曲线。
   更多设置（音源、歌词、速度 BPM、呼吸音、导出 UST/WAV）在编辑器右上角的 **⋯** 菜单里。
4. 按空格试听，**⋯ → 导出 WAV…** 导出成品。

没有音源也能画谱、调曲线、存工程，只是渲染不出声。

## 编辑器操作

| 操作 | 行为 |
| --- | --- |
| 空白处按下拖动 | 画音符，拖动决定时值与音高 |
| 拖音符本体 | 移动（吸附到拍与半音） |
| 拖音符右边缘 | 改时值；从右半部分向左拖 = 缩短时值 |
| 双击音符 | 创建 / 选中音高曲线 |
| 双击空白 | 放一个默认长度的音符 |
| 橡皮工具 | 划过的音符被删除 |
| 选择工具 / Shift+拖拽 | 框选多个音符 |
| Ctrl+点音符 | 加选 / 减选 |
| Delete / Backspace | 删除选中 |
| Ctrl+A / C / V | 全选 / 复制 / 粘贴 |
| Ctrl+Z / Ctrl+Y | 撤销 / 重做 |
| 双指捏合 / Ctrl+滚轮 | 缩放（以光标为锚点） |
| 双指拖动 | 平移卷帘（单指只做编辑） |
| 滚轮 / Shift+滚轮 | 纵向滚动 / 横向滚动 |
| 工具栏「音符属性」 | 歌词、音高、时值、力度、颤音 |
| 编辑器 ⋯ → 速度（BPM）… | 改整首歌的速度 |

同一时刻只允许一个音符在唱：后画的音符会截断前面重叠的音符（引擎渲染时也会再裁一次）。

## 音高曲线

![音高曲线](docs/pitch-curve.png)

- 双击音符生成一条平直曲线（两个端点），拖动圆点上下调整半音（吸附 1/2 半音，范围 ±24），水平方向可调位置。
- 曲线按 `PBM` 形状（`s` / `r` / `j`）采样绘制，与引擎实际发声一致；只画在音符范围内。
- `PBY` 全 0 的默认曲线不显示。

## 歌词写法

| 写法 | 示例 | 说明 |
| --- | --- | --- |
| 罗马音 | `ka` `shi` `kya` | 先转平假名再取尾音元音（`kya`→a） |
| 平假名 / 片假名 | `か` `キミ` | 取最后一个假名的元音，片假名自动归一化 |
| 长音 | `きー` `コーヒー` | 末尾 `ー` 沿用前一假名的元音 |
| 促音 | `っか` | 元音取 `か` 的 a |
| 汉字注音 | `歌(うた)` `君[きみ]` | 用括号内读音 |
| 延续 | `+` | 沿用上一个音符的歌词 |
| 休止 | `R` 或空 | 只推进时间，可配呼吸音 |
| 拨音 | `ん` | 元音按 `n` 处理 |

别名匹配会交叉尝试假名与罗马音，注音写假名、音源别名是罗马音（或反之）都能命中。

## 已知限制（0.1.0）

- 只有单轨；引擎支持多轨，界面还没做。
- 没有节拍器和拍号，没有自动保存（关闭前请手动保存）。
- 音高曲线点还不能增删、不能切换 s/r/j 形状、不能跨音符延续。
- 表情声源引擎已支持，界面未接。
- 没有插件系统、批量渲染、崩溃恢复。
- Android 端可构建、可启动（miniaudio 播放路径已接通），但尚未在真机完整验证试听音质。

## 技术栈

| 层 | 选型 |
| --- | --- |
| 界面 | Avalonia 12.2.0（C#/.NET 8 桌面，net10.0-android Android） |
| 控件库 | TKCode.Arc 1.3.2（Core / Mobile / Special） |
| 自绘 | SkiaSharp 3（钢琴卷帘、关于页线稿） |
| 引擎 | Rust `libnanofish`，C ABI + P/Invoke，`Span<float>` 零拷贝 |
| 音频输出 | miniaudio（桌面走 WASAPI / CoreAudio / ALSA，Android 走 AAudio） |
| 字体 | Google Sans Flex（拉丁）、Noto Sans SC（中文） |
| 推理 | tract-onnx（ONNX 共振峰模型，可选特性 `ai`） |

## 仓库结构

```
NanoFish/                  引擎（独立仓库）
  src/render.rs            UST + oto + 采样 → PCM
  src/dsp.rs               WSOLA / 变调 / 交叉淡化 / 颤音 / 音高曲线
  src/voicebank.rs         音素器（CV / VCV / CVVC / presamp）
  src/ust.rs, oto.rs       UST 与 oto.ini 解析
  src/ffi.rs               C ABI
ColorfulVoice/             本仓库
  src/ColorfulVoice.UI/    共享界面库（编辑器、卷帘、音源库、设置）
  src/ColorfulVoice.App/   桌面入口
  src/ColorfulVoice.Android/ Android 入口
  src/NanoFish.Interop/    P/Invoke 封装
  tests/ColorfulVoice.Headless/  无头自检与截图
  docs/                    截图与开发说明
  scripts/                 构建脚本
```

## 构建与验证

```bash
scripts/build.sh                       # 编译引擎 + 宿主 + 同步原生库

cd ../NanoFish && cargo test          # 引擎单测
dotnet run -c Release --project tests/ColorfulVoice.Headless -- --self-test
dotnet run -c Release --project tests/ColorfulVoice.Headless -- --flow-test
dotnet run -c Release --project tests/ColorfulVoice.Headless -- docs/editor-current.png
```

完整自检列表见 [docs/HANDOVER.md](docs/HANDOVER.md) 与 [docs/android-ondevice.md](docs/android-ondevice.md)。

版本规划见 [docs/ROADMAP.md](docs/ROADMAP.md)。

## 许可证

- **ColorfulVoice**（本仓库）：**AGPL-3.0-or-later**，见 [LICENSE](LICENSE)。
- **NanoFish**（引擎仓库 [FishStudioProject/NanoFish](https://github.com/FishStudioProject/NanoFish)）：**LGPL-3.0-or-later**。

可以自由使用、修改、分发。如果把它作为网络服务提供给他人，必须公开你修改后的源码。想用在闭源商业产品里请联系作者另谈授权。

using TKCode.Arc;
using TKCode.Arc.Mobile;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using ColorfulVoice;
using ColorfulVoice.Controls;

// 只走 UstLoader（不碰 NanoFish 类）：验证 NANOFISH_LIB 解析器在任意入口都已安装。
if (args.Contains("--resolver-test"))
{
    var target = args[Array.IndexOf(args, "--resolver-test") + 1];
    var doc = NanoFish.Interop.UstLoader.Load(target);
    Console.WriteLine($"resolver OK: {doc.Notes.Count} 个音符");
    return doc.Notes.Count > 0 ? 0 : 1;
}

// 无显示器环境下的 UI 验证：真 Skia 渲染一帧，存成 PNG。
// 用法: dotnet run -c Release --project tests/ColorfulVoice.Headless -- out.png
if (args.Contains("--flow-test"))
{
    return FlowTest();
}

if (args.Contains("--self-test"))
{
    return SelfTest();
}

if (args.Contains("--font-test"))
{
    return FontTest();
}

if (args.Contains("--bank-test"))
{
    return BankTest(args);
}

if (args.Contains("--pan-guard-test"))
{
    // 回归：绘制 / 移动 / 擦除时卷帘不能被拖动平移。
    // 早先 DragMode.None 下有一句无条件的「单指空白拖动 = 平移」，
    // 只要模式没设上（或指针状态残留），任何拖动都会把卷帘拖走。
    var notes = new List<ColorfulVoice.Controls.PianoNote>
    {
        new() { Id = 1, StartTick = 480, LengthTicks = 480, NoteNum = 60, Lyric = "a" },
    };
    var roll = new ColorfulVoice.Controls.PianoRoll { Notes = notes, SnapTicks = 120 };
    roll.Measure(new Avalonia.Size(1000, 600));
    roll.Arrange(new Avalonia.Rect(0, 0, 1000, 600));

    roll.SetScrollXForTest(120);
    var startScroll = roll.ScrollXForTest;

    // 1) 在空白处画音符（画笔工具），拖完不能改变滚动
    var blankX = roll.TickToXForTest(3000);
    var blankY = roll.NoteToYForTest(72);
    roll.SimulateDrawNote(blankX, blankY, blankX - 200, blankY + 20);
    var afterDraw = roll.ScrollXForTest;

    // 2) 移动已有音符
    var nx = roll.TickToXForTest(600);
    var ny = roll.NoteToYForTest(60) + 8;
    roll.SimulateDragNote(nx, ny, nx - 150, ny + 10);
    var afterMove = roll.ScrollXForTest;

    // 3) 橡皮擦除
    roll.Tool = ColorfulVoice.Controls.PianoRoll.EditTool.Eraser;
    roll.SimulateEraseAt(nx, ny);
    var afterErase = roll.ScrollXForTest;

    var ok = Math.Abs(afterDraw - startScroll) < 0.01
             && Math.Abs(afterMove - startScroll) < 0.01
             && Math.Abs(afterErase - startScroll) < 0.01;
    Console.WriteLine($"卷帘滚动: 初始={startScroll} 画后={afterDraw} 移后={afterMove} 擦后={afterErase}");
    Console.WriteLine(ok ? "卷帘不被编辑拖动自检通过" : "卷帘不被编辑拖动自检失败");

    // 向左拖动（从右半部分按下）= 删除时值，音符起点不变
    var trimNotes = new List<ColorfulVoice.Controls.PianoNote>
    {
        new() { Id = 1, StartTick = 0, LengthTicks = 1920, NoteNum = 60, Lyric = "a" },
    };
    var roll2 = new ColorfulVoice.Controls.PianoRoll { Notes = trimNotes, SnapTicks = 120 };
    roll2.Measure(new Avalonia.Size(1000, 600));
    roll2.Arrange(new Avalonia.Rect(0, 0, 1000, 600));
    var note2 = trimNotes[0];
    var bodyX = (roll2.TickToXForTest(note2.StartTick) + roll2.TickToXForTest(note2.EndTick)) / 2 + 40;
    var bodyY = roll2.NoteToYForTest(note2.NoteNum) + 8;
    roll2.SimulateDragLeftFromBody(bodyX, bodyY, roll2.TickToXForTest(960), bodyY);
    var trimmed = note2.StartTick == 0 && note2.LengthTicks == 960;
    Console.WriteLine($"向左拖动删时值：起点={note2.StartTick} 长度={note2.LengthTicks} 正确={trimmed}");

    var allOk = ok && trimmed;
    Console.WriteLine(allOk ? "编辑交互自检通过" : "编辑交互自检失败");
    return allOk ? 0 : 1;
}

if (args.Contains("--note-draw-test"))
{
    var notes = new List<ColorfulVoice.Controls.PianoNote>();
    var roll = new ColorfulVoice.Controls.PianoRoll { Notes = notes, SnapTicks = 120 };
    roll.Measure(new Avalonia.Size(1000, 600));
    roll.Arrange(new Avalonia.Rect(0, 0, 1000, 600));

    var x1 = roll.TickToXForTest(960);
    var y1 = roll.NoteToYForTest(60);
    var x2 = roll.TickToXForTest(1440);
    var note = roll.SimulateDrawNote(x1, y1, x2, y1);

    var ok = notes.Count == 1
             && note.LengthTicks >= 120
             && note.NoteNum == 60
             && note.Lyric == "a";
    Console.WriteLine($"向右画：数量={notes.Count} 起点={note.StartTick} 长度={note.LengthTicks} 音高={note.NoteNum} 歌词={note.Lyric}");

    // 向左画：起点应取较小值，长度不变
    var leftStart = roll.TickToXForTest(2400);
    var leftEnd = roll.TickToXForTest(1920);
    var left = roll.SimulateDrawNote(leftStart, y1, leftEnd, roll.NoteToYForTest(64));
    ok &= notes.Count == 2 && left.StartTick <= 1920 && left.LengthTicks >= 120 && left.NoteNum == 64;
    Console.WriteLine($"向左画：数量={notes.Count} 起点={left.StartTick} 长度={left.LengthTicks} 音高={left.NoteNum}");

    // 第三个音符沿用上一个歌词
    ok &= left.Lyric == notes[0].Lyric;

    // 同一时刻只允许一个音符：画一个与已有音符重叠的，前一个应被截断
    var overlapStart = roll.TickToXForTest(960);   // 落在第一个音符内部
    var overlapEnd = roll.TickToXForTest(2400);
    var overlapping = roll.SimulateDrawNote(overlapStart, roll.NoteToYForTest(72), overlapEnd, roll.NoteToYForTest(72));
    var sorted = notes.OrderBy(n => n.StartTick).ToList();
    var anyOverlap = false;
    for (var i = 0; i < sorted.Count - 1; i++)
    {
        if (sorted[i].StartTick + sorted[i].LengthTicks > sorted[i + 1].StartTick) anyOverlap = true;
    }
    ok &= !anyOverlap;
    Console.WriteLine($"防重叠：{notes.Count} 个音符，仍有重叠={anyOverlap}");

    Console.WriteLine(ok ? "音符绘制自检通过" : "音符绘制自检失败");
    return ok ? 0 : 1;
}

if (args.Contains("--ust-zip-test"))
{
    var ok = true;
    void Check(bool cond, string what)
    {
        Console.WriteLine($"  {(cond ? "ok  " : "FAIL")} {what}");
        if (!cond) ok = false;
    }

    var src = Path.Combine(FindEngineTestData(), "demo.ust");
    var work = Path.Combine(Path.GetTempPath(), "ustzip-src-" + Guid.NewGuid().ToString("N")[..8]);
    var inner = Path.Combine(work, "song");
    Directory.CreateDirectory(inner);
    File.Copy(src, Path.Combine(inner, "song.ust"));
    File.WriteAllText(Path.Combine(inner, "readme.txt"), "hello");
    var zip = Path.Combine(Path.GetTempPath(), "song-" + Guid.NewGuid().ToString("N")[..8] + ".zip");
    System.IO.Compression.ZipFile.CreateFromDirectory(work, zip, System.IO.Compression.CompressionLevel.Fastest, false);

    var result = ColorfulVoice.Services.UstImporter.ImportFromLocal(zip, "song.zip");
    var notes = NanoFish.Interop.UstLoader.Load(result.UstPath).Notes.Count;
    Console.WriteLine($"导入: zip={result.FromZip} 附带={result.ExtraFiles} 音符={notes} 路径={result.UstPath}");
    Check(result.FromZip && result.ExtraFiles >= 1 && notes > 0 && File.Exists(result.UstPath),
        "单个 UST 的 zip 导入正常");

    // 同目录多个 UST：以前按「深度最小的第一个」，取决于文件系统枚举顺序。
    // Y_netuizyo.zip 里 HamoHigh / HamoLow / Main 同目录，会稳定选中高 5 个半音的 HamoHigh.ust。
    var multi = Path.Combine(Path.GetTempPath(), "ustzip-multi-" + Guid.NewGuid().ToString("N")[..8]);
    var pack = Path.Combine(multi, "pack");
    Directory.CreateDirectory(pack);
    File.Copy(src, Path.Combine(pack, "HamoHigh.ust"));
    File.Copy(src, Path.Combine(pack, "HamoLow.ust"));
    File.Copy(src, Path.Combine(pack, "Main.ust"));
    File.WriteAllText(Path.Combine(pack, "readme.txt"), "hello");
    var mzip = Path.Combine(Path.GetTempPath(), "multi-" + Guid.NewGuid().ToString("N")[..8] + ".zip");
    System.IO.Compression.ZipFile.CreateFromDirectory(multi, mzip, System.IO.Compression.CompressionLevel.Fastest, false);

    var multiResult = ColorfulVoice.Services.UstImporter.ImportFromLocal(mzip, "multi.zip");
    Check(Path.GetFileName(multiResult.UstPath) == "Main.ust",
        $"多 UST 默认选 Main（{Path.GetFileName(multiResult.UstPath)}）");
    Check(multiResult.Candidates.Count == 3, $"候选列表有 3 个（{multiResult.Candidates.Count}）");
    Check(multiResult.Candidates.Any(c => c.EndsWith("Main.ust")), "候选里能看到 Main.ust");

    // 指定候选：改选 HamoLow
    var low = ColorfulVoice.Services.UstImporter.ImportFromLocal(mzip, "multi.zip", "pack/HamoLow.ust");
    Check(Path.GetFileName(low.UstPath) == "HamoLow.ust",
        $"可指定候选（{Path.GetFileName(low.UstPath)}）");
    ColorfulVoice.Services.UstImporter.Discard(low);
    Check(!File.Exists(low.UstPath), "Discard 清掉改选前的导入目录");

    // 大写扩展名 .UST（Android 上 "*.ust" 匹配不到）
    var upper = Path.Combine(Path.GetTempPath(), "ustzip-upper-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(upper);
    File.Copy(src, Path.Combine(upper, "SONG.UST"));
    var uzip = Path.Combine(Path.GetTempPath(), "upper-" + Guid.NewGuid().ToString("N")[..8] + ".zip");
    System.IO.Compression.ZipFile.CreateFromDirectory(upper, uzip, System.IO.Compression.CompressionLevel.Fastest, false);
    try
    {
        var upperResult = ColorfulVoice.Services.UstImporter.ImportFromLocal(uzip, "upper.zip");
        Check(File.Exists(upperResult.UstPath), "大写 .UST 也能导入");
    }
    catch (Exception ex)
    {
        Check(false, $"大写 .UST 也能导入（{ex.Message}）");
    }

    // 单文件导入：.ust 就在自带音源的工程目录里时，一起把音源带过来
    var projectDir = Path.Combine(Path.GetTempPath(), "ustsingle-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(projectDir);
    File.Copy(src, Path.Combine(projectDir, "Main.ust"));
    File.WriteAllText(Path.Combine(projectDir, "oto.ini"), "a.wav=a,0,0,0,0,10\n");
    File.WriteAllBytes(Path.Combine(projectDir, "a.wav"), new byte[64]);
    var single = ColorfulVoice.Services.UstImporter.ImportFromLocal(
        Path.Combine(projectDir, "Main.ust"), "Main.ust");
    Check(single.ExtraFiles >= 2, $"单文件导入带上同目录音源（附带 {single.ExtraFiles} 个）");
    Check(File.Exists(Path.Combine(Path.GetDirectoryName(single.UstPath)!, "oto.ini")),
        "导入后工程目录里有 oto.ini");

    foreach (var d in new[] { work, multi, upper, projectDir })
    {
        try { Directory.Delete(d, true); } catch { }
    }
    foreach (var z in new[] { zip, mzip, uzip })
    {
        try { File.Delete(z); } catch { }
    }
    Console.WriteLine(ok ? "UST 导入自检通过" : "UST 导入自检失败");
    return ok ? 0 : 1;
}

if (args.Contains("--bank-seed"))
{
    var dir = Path.Combine(Path.GetTempPath(), "cv-seed-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "oto.ini"),
        "a.wav=a,0,0,0,0,10\ni.wav=i,0,0,0,0,10\nu.wav=u,0,0,0,0,10\n");
    File.WriteAllBytes(Path.Combine(dir, "a.wav"), new byte[2048]);
    File.WriteAllBytes(Path.Combine(dir, "i.wav"), new byte[2048]);
    File.WriteAllText(Path.Combine(dir, "character.txt"), "name=月音\n");
    var seeded = ColorfulVoice.Services.VoicebankStore.InstallDirectory(dir, "月音");
    Console.WriteLine($"seeded {seeded.Id} {seeded.Name}");
    Directory.Delete(dir, true);
    return 0;
}

if (args.Contains("--zip-encoding-test"))
{
    // 日文 UTAU 音源包常见「Shift-JIS 文件名 + 不设 UTF-8 标志」，
    // .NET 默认按 CP437 解成乱码，导致 oto.ini 里的波形名对不上。
    var zp = args[Array.IndexOf(args, "--zip-encoding-test") + 1];
    var outDir = Path.Combine(Path.GetTempPath(), "cv-zipenc-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(outDir);
    var n = ColorfulVoice.Services.ZipExtractor.ExtractTo(zp, outDir);

    var all = Directory.EnumerateFileSystemEntries(outDir, "*", SearchOption.AllDirectories).ToList();
    var mojibake = all.Count(p => Path.GetFileName(p).Any(c => c is >= '\u0080' and <= '\u00FF'));
    var kanaFiles = all.Count(p => Path.GetFileName(p).Any(c => c is >= '\u3040' and <= '\u30FF'));

    // oto.ini 里引用的 wav 是否都真的存在
    var oto = all.FirstOrDefault(p => p.EndsWith("oto.ini") && p.Contains("単独音"))
              ?? all.FirstOrDefault(p => p.EndsWith("oto.ini"));
    var dir = Path.GetDirectoryName(oto)!;
    var missing = 0;
    var checkedCount = 0;
    foreach (var line in File.ReadAllLines(oto, System.Text.Encoding.GetEncoding(932)))
    {
        var eq = line.IndexOf('=');
        if (eq <= 0) continue;
        var wav = line[..eq].Trim();
        if (!wav.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) continue;
        checkedCount++;
        if (!File.Exists(Path.Combine(dir, wav.Replace('\\', '/')))) missing++;
    }

    Console.WriteLine($"解压 {n} 项 · 乱码名 {mojibake} · 含假名 {kanaFiles}");
    foreach (var sample in all.Where(p => p.EndsWith(".wav")).Take(3))
    {
        Console.WriteLine($"  样例: {Path.GetFileName(sample)}");
    }
    Console.WriteLine($"oto 引用 {checkedCount} 个 wav，缺失 {missing}");
    Directory.Delete(outDir, true);

    var ok = mojibake == 0 && kanaFiles > 0 && missing == 0;
    Console.WriteLine(ok ? "ZIP 文件名编码自检通过" : "ZIP 文件名编码自检失败");
    return ok ? 0 : 1;
}

if (args.Contains("--bank-store-test"))
{
    var dir = Path.Combine(Path.GetTempPath(), "cv-bank-test-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "oto.ini"), "a.wav=a,0,0,0,0,10\nka.wav=ka,10,20,30,40,50\n");
    File.WriteAllBytes(Path.Combine(dir, "a.wav"), new byte[64]);
    File.WriteAllText(Path.Combine(dir, "character.txt"), "name=测试音源\n");

    var bank = ColorfulVoice.Services.VoicebankStore.InstallDirectory(dir, "测试音源");
    var (missing, example) = ColorfulVoice.Services.VoicebankStore.CheckSamples(bank);
    Console.WriteLine($"安装: {bank.Name} 别名={bank.AliasCount} 缺失={missing}/{bank.AliasCount} 示例={example} 目录={bank.Directory}");
    ColorfulVoice.Services.VoicebankStore.SetCurrent(bank.Id);
    var tempRoot = Path.Combine(Path.GetTempPath(), "cv-bank-test-" + Guid.NewGuid().ToString("N")[..8]);
    ColorfulVoice.Services.VoicebankStore.Remove(bank.Id);
    var gone = ColorfulVoice.Services.VoicebankStore.Get(bank.Id) is null && !Directory.Exists(bank.Directory);
    Directory.Delete(dir, true);

    // 一个 ZIP 里多个音源时，必须挑别名最多的那个。
    // 真实案例：TETO 包内同时有「単独音」（319 条，能唱歌）与
    // 「エクストラ」（39 条，只有 xか / a息 这类特殊音）。
    // 早先按路径深度取第一个，深度相同时看枚举顺序，选中エクストラ就会整首找不到别名。
    var multi = Path.Combine(Path.GetTempPath(), "cv-bank-multi-" + Guid.NewGuid().ToString("N")[..8]);
    var extra = Path.Combine(multi, "bank", "エクストラ");
    var main = Path.Combine(multi, "bank", "単独音");
    Directory.CreateDirectory(extra);
    Directory.CreateDirectory(main);
    File.WriteAllText(Path.Combine(extra, "oto.ini"), "x.wav=xか,0,0,0,0,10\n");
    var mainOto = new System.Text.StringBuilder();
    foreach (var l in new[] { "a", "i", "u", "e", "o", "shi", "n" })
    {
        mainOto.Append($"{l}.wav={l},0,0,0,0,10\n");
    }
    File.WriteAllText(Path.Combine(main, "oto.ini"), mainOto.ToString());

    var otoCandidates = Directory
        .EnumerateFiles(multi, "oto.ini", SearchOption.AllDirectories)
        .Select(p => (Path: p, Aliases: ColorfulVoice.Services.VoicebankStore.CountAliases(p)))
        .OrderByDescending(c => c.Aliases)
        .ToList();
    var pickedIsMain = otoCandidates[0].Path.Contains("単独音");
    Console.WriteLine($"多音源选择: {otoCandidates.Count} 个候选, 选中={Path.GetFileName(Path.GetDirectoryName(otoCandidates[0].Path))} " +
                      $"别名={otoCandidates[0].Aliases} 正确={pickedIsMain}");
    Directory.Delete(multi, true);

    // Shift-JIS 的 oto.ini / character.txt：早先 CheckSamples 用 File.ReadAllLines（按 UTF-8 读），
    // 日文音源的别名行全变乱码，319 个别名被报成「采样缺失 319/319」。
    var sjis = Path.Combine(Path.GetTempPath(), "cv-bank-sjis-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(sjis);
    System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
    var sjisEnc = System.Text.Encoding.GetEncoding(932);
    // 行：_あ.wav=あ,24,56,73,5,20  /  _い.wav=い,32,59,51,8,20
    File.WriteAllBytes(Path.Combine(sjis, "oto.ini"), sjisEnc.GetBytes(
        "_あ.wav=あ,24,56,73,5,20\r\n_い.wav=い,32,59,51,8,20\r\n"));
    File.WriteAllBytes(Path.Combine(sjis, "_あ.wav"), new byte[64]);
    File.WriteAllBytes(Path.Combine(sjis, "_い.wav"), new byte[64]);
    File.WriteAllBytes(Path.Combine(sjis, "character.txt"), sjisEnc.GetBytes("name=重音テスト\n"));
    var sjisBank = ColorfulVoice.Services.VoicebankStore.InstallDirectory(sjis, "sjis");
    var (sjisMissing, sjisExample) = ColorfulVoice.Services.VoicebankStore.CheckSamples(sjisBank);
    var sjisNameOk = sjisBank.Name == "重音テスト";
    Console.WriteLine($"Shift-JIS 音源: 别名={sjisBank.AliasCount} 缺失={sjisMissing}/{sjisBank.AliasCount} 名称={sjisBank.Name}");
    ColorfulVoice.Services.VoicebankStore.Remove(sjisBank.Id);
    Directory.Delete(sjis, true);

    var ok = gone && bank.AliasCount == 2 && missing == 1 && pickedIsMain
             && sjisBank.AliasCount == 2 && sjisMissing == 0 && sjisNameOk;
    Console.WriteLine(ok ? "音源库自检通过" : "音源库自检失败");
    return ok ? 0 : 1;
}

if (args.Contains("--bank-window"))
{
    return BankShot(args);
}

if (args.Contains("--pitch-test"))
{
    return PitchTest();
}

if (args.Contains("--host-audit-test"))
{
    return HostAuditTest();
}

if (args.Contains("--render-cache-test"))
{
    return RenderCacheTest();
}

if (args.Contains("--save-test"))
{
    return SaveTest();
}

if (args.Contains("--project-test"))
{
    return ProjectTest();
}

if (args.Contains("--audio-test"))
{
    return AudioTest();
}

if (args.Contains("--seek-test"))
{
    return SeekTest();
}

if (args.Contains("--render-notes-test"))
{
    return RenderNotesTest();
}

if (args.Contains("--icon-test"))
{
    return IconTest();
}

var path = args.Length > 0 ? args[0] : "phase0-window.png";

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .With(ColorfulVoice.AppFonts.Options)
    .UseArc(arc => arc
        .UseArcControls()
        .UseArcMobile()
        .UseArcSpecial()
        .WithTheme(t => t.Appearance(TKCode.Arc.ArcAppearance.Light)
            .Accent(TKCode.Arc.ArcAccentPreset.Neutral)))
    .SetupWithoutStarting();

var width = 1080.0;
var height = 640.0;
var sizeIndex = Array.IndexOf(args, "--size");
if (sizeIndex >= 0 && sizeIndex + 1 < args.Length)
{
    var parts = args[sizeIndex + 1].Split('x');
    if (parts.Length == 2 && double.TryParse(parts[0], out var w) && double.TryParse(parts[1], out var h))
    {
        width = w;
        height = h;
    }
}
var window = new MainWindow { Width = width, Height = height };
window.Show();
if (args.Contains("--more"))
{
    window.ShowMorePage();
}
if (args.Contains("--settings"))
{
    window.ShowSettingsPage();
}
if (args.Contains("--about"))
{
    window.ShowAboutPage();
}
if (args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal))
{
    window.OpenUst(args[1]);
}
if (args.Length > 2 && long.TryParse(args[2], out var seekTick))
{
    window.SeekPreview(seekTick);
}
var selectIndex = Array.IndexOf(args, "--select");
if (selectIndex >= 0 && selectIndex + 1 < args.Length && int.TryParse(args[selectIndex + 1], out var noteIndex))
{
    window.SelectPreview(noteIndex);
}

// 推进布局 + 渲染定时器，确保绘制真的发生
Dispatcher.UIThread.RunJobs();
AvaloniaHeadlessPlatform.ForceRenderTimerTick();
Dispatcher.UIThread.RunJobs();

var frame = window.CaptureRenderedFrame();
if (frame is null)
{
    Console.Error.WriteLine("渲染失败：CaptureRenderedFrame 返回 null");
    return 1;
}

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
frame.Save(path);
Console.WriteLine($"已保存 {Path.GetFullPath(path)} ({frame.PixelSize.Width}x{frame.PixelSize.Height})");
return 0;
/// <summary>
/// 图标资源自检：XAML 里每个 {DynamicResource Ph*} 都必须在 PhosphorIcons.axaml 里有定义。
/// 漏定义不会报错，只会静默画不出图标——这类问题只能靠扫描源码提前发现。
/// </summary>
static int IconTest()
{
    var root = FindUiSourceDir();
    if (root is null)
    {
        Console.Error.WriteLine("找不到 ColorfulVoice.UI 源码目录");
        return 1;
    }

    var dict = Path.Combine(root, "PhosphorIcons.axaml");
    var defined = System.Text.RegularExpressions.Regex
        .Matches(File.ReadAllText(dict), "x:Key=\"(Ph[A-Za-z0-9]+)\"")
        .Select(m => m.Groups[1].Value)
        .ToHashSet(StringComparer.Ordinal);

    var missing = new List<string>();
    foreach (var file in Directory.EnumerateFiles(root, "*.axaml", SearchOption.AllDirectories))
    {
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex
                     .Matches(File.ReadAllText(file), "DynamicResource (Ph[A-Za-z0-9]+)"))
        {
            var key = m.Groups[1].Value;
            if (!defined.Contains(key))
            {
                missing.Add($"{Path.GetFileName(file)}: {key}");
            }
        }
    }

    Console.WriteLine($"图标定义 {defined.Count} 个，未定义引用 {missing.Count} 个");
    foreach (var m in missing)
    {
        Console.WriteLine($"  FAIL {m}");
    }
    Console.WriteLine(missing.Count == 0 ? "图标资源自检通过" : "图标资源自检失败");
    return missing.Count == 0 ? 0 : 1;
}

static string? FindUiSourceDir()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
    {
        var candidate = Path.Combine(dir.FullName, "src", "ColorfulVoice.UI");
        if (Directory.Exists(candidate))
        {
            return candidate;
        }
    }
    return null;
}

/// <summary>
/// 0.1.0 常用流程自测：新建工程 → 画音符 → 改歌词 → 改速度 → 存工程 → 重新打开 →
/// 导出 WAV → 撤销栈隔离。走的是和界面按钮同一套代码路径。
/// </summary>
static int FlowTest()
{
    var failures = 0;
    void Check(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) failures++;
    }

    var root = FindEngineTestData();
    var oto = Path.Combine(root, "voicebank", "oto.ini");
    var dir = Path.Combine(root, "voicebank");

    // 先让音源库指向测试音源（新建工程会回退到「上次选的音源」）
    var bank = ColorfulVoice.Services.VoicebankStore.InstallDirectory(dir, "流程测试音源");
    ColorfulVoice.Services.VoicebankStore.SetCurrent(bank.Id);

    AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont()
        .With(ColorfulVoice.AppFonts.Options)
        .UseArc(arc => arc
            .UseArcControls()
            .UseArcMobile()
            .UseArcSpecial()
            .WithTheme(t => t.Appearance(TKCode.Arc.ArcAppearance.Light)
                .Accent(TKCode.Arc.ArcAccentPreset.Neutral)))
        .SetupWithoutStarting();

    var window = new MainWindow { Width = 1080, Height = 640 };
    window.Show();
    Dispatcher.UIThread.RunJobs();
    var view = (ColorfulVoice.Views.MainView)window.Content!;

    // 试听是后台异步渲染：等它真的起播再断言，别靠「RunJobs 一次就够」
    void PumpUntilPlaying(int timeoutMs = 20000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!view.IsPlayingForTest && sw.ElapsedMilliseconds < timeoutMs)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    // 1) 新建工程
    view.NewProjectForTest();
    Dispatcher.UIThread.RunJobs();
    Check(view.InEditorForTest, "新建工程进入编辑界面");
    Check(view.NotesForTest.Count == 0, $"新建工程音符为空（{view.NotesForTest.Count}）");
    Check(view.OtoPathForTest is not null, $"新建工程自动绑定音源（{view.OtoPathForTest}）");

    // 2) 画音符（通过卷帘的绘制路径）
    var roll = view.RollForTest;
    roll.Tempo = 120;
    var n1 = roll.SimulateDrawNote(roll.TickToXForTest(0), roll.NoteToYForTest(60), roll.TickToXForTest(480), roll.NoteToYForTest(60));
    var n2 = roll.SimulateDrawNote(roll.TickToXForTest(480), roll.NoteToYForTest(62), roll.TickToXForTest(960), roll.NoteToYForTest(62));
    Check(view.NotesForTest.Count == 2, $"画出 2 个音符（{view.NotesForTest.Count}）");
    Check(!roll.CanRedo && roll.CanUndo, "撤销栈可用");

    // 3) 批量填歌词
    var written = view.FillLyricsForTest(new[] { "a", "i" });
    Check(written == 2 && n1.Lyric == "a" && n2.Lyric == "i", $"批量填歌词（{written} 个）");

    // 4) 改速度
    view.SetTempo(150);
    Check(Math.Abs(view.TempoForTest - 150) < 0.01, $"改速度到 150（{view.TempoForTest}）");
    Check(view.StatusForTest.Contains("150"), "状态栏显示新速度");

    // 5) 导出 WAV（与「导出 WAV…」同一条渲染路径）
    var wav = Path.Combine(Path.GetTempPath(), "cv-flow-" + Guid.NewGuid().ToString("N")[..8] + ".wav");
    var (peak, seconds) = view.ExportWavForTest(wav);
    Check(peak > 0.001f, $"导出 WAV 有声音（peak={peak:F3}）");
    Check(File.Exists(wav) && new FileInfo(wav).Length > 1000, $"WAV 文件已写出（{new FileInfo(wav).Length} 字节）");
    // 150 BPM 比 120 BPM 短：2 拍 = 0.8s（120 时是 1.0s）
    Check(seconds > 0.5 && seconds < 1.1, $"导出时长符合 150 BPM（{seconds:F2}s）");

    // 6) 存 .cvproj → 重新打开
    var proj = Path.Combine(Path.GetTempPath(), "cv-flow-" + Guid.NewGuid().ToString("N")[..8] + ".cvproj");
    view.SaveProjectForTest(proj);
    Check(File.Exists(proj), "工程文件已写出");
    view.NewProjectForTest();
    Dispatcher.UIThread.RunJobs();
    Check(view.NotesForTest.Count == 0, "新建后清空");
    view.OpenProject(proj);
    Dispatcher.UIThread.RunJobs();
    Check(view.NotesForTest.Count == 2, $"重新打开工程音符数恢复（{view.NotesForTest.Count}）");
    Check(Math.Abs(view.TempoForTest - 150) < 0.01, $"速度恢复（{view.TempoForTest}）");
    Check(view.NotesForTest[0].Lyric == "a" && view.NotesForTest[1].Lyric == "i", "歌词恢复");

    // 6.5) 离开编辑器（回主页 / 去更多页）要停掉试听。
    //      早先 ShowHome/ShowMore 只切可见性，播放器还在后台放。
    view.NewProjectForTest();
    Dispatcher.UIThread.RunJobs();
    roll = view.RollForTest;
    roll.Tempo = 120;
    roll.SimulateDrawNote(roll.TickToXForTest(0), roll.NoteToYForTest(60), roll.TickToXForTest(480), roll.NoteToYForTest(60));
    view.PlayForTest();
    PumpUntilPlaying();
    Check(view.IsPlayingForTest, "开始试听后处于播放状态");
    view.ShowHomeForTest();
    Dispatcher.UIThread.RunJobs();
    Check(!view.IsPlayingForTest, "回到主页后停止播放");
    view.NewProjectForTest();
    Dispatcher.UIThread.RunJobs();
    roll = view.RollForTest;
    roll.Tempo = 120;
    roll.SimulateDrawNote(roll.TickToXForTest(0), roll.NoteToYForTest(60), roll.TickToXForTest(480), roll.NoteToYForTest(60));
    view.PlayForTest();
    PumpUntilPlaying();
    view.ShowMoreForTest();
    Dispatcher.UIThread.RunJobs();
    Check(!view.IsPlayingForTest, "切到更多页后停止播放");

    // 7) 撤销栈隔离：打开工程后按撤销不能把上一个工程的音符恢复出来
    view.NewProjectForTest();
    view.RollForTest.SimulateDrawNote(0, 0, 0, 0); // 先产生一步历史
    var before = view.NotesForTest.Count;
    view.OpenProject(proj);
    Dispatcher.UIThread.RunJobs();
    view.RollForTest.UndoForUi();
    Dispatcher.UIThread.RunJobs();
    Check(view.NotesForTest.Count == 2, $"打开工程后撤销不会恢复旧工程的音符（{view.NotesForTest.Count}，打开前 {before}）");

    try { File.Delete(wav); File.Delete(proj); } catch { }
    ColorfulVoice.Services.VoicebankStore.Remove(bank.Id);

    Console.WriteLine(failures == 0 ? "常用流程自测通过" : $"常用流程自测失败（{failures} 项）");
    return failures == 0 ? 0 : 1;
}

static int SelfTest()
{
    var failures = 0;
    void Check(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) failures++;
    }

    var layout = new PianoRollLayout
    {
        PixelsPerTick = 0.2,
        RowHeight = 20,
        KeyboardWidth = 64,
        TopNote = 84,
        SnapTicks = 120,
        ViewWidth = 900,
        ViewHeight = 600,
    };

    Check(layout.XToTick(layout.TickToX(480)) == 480, "tick -> x -> tick 往返");
    Check(layout.YToNote(layout.NoteToY(60)) == 60, "note -> y -> note 往返");
    Check(layout.Snap(130) == 120 && layout.Snap(190) == 240, "1/4 拍吸附");

    var notes = new List<PianoNote>
    {
        new() { Id = 1, StartTick = 0, LengthTicks = 240, NoteNum = 60, Lyric = "a" },
    };
    var inside = layout.HitTest(notes, 70, 490);
    Check(ReferenceEquals(inside.Note, notes[0]) && !inside.Resize, "命中音符本体");
    var edge = layout.HitTest(notes, 108, 490);
    Check(ReferenceEquals(edge.Note, notes[0]) && edge.Resize, "命中右边缘 = 改时值");
    Check(layout.HitTest(notes, 400, 100).Note is null, "空白处不命中");

    var before = layout.XToTick(160);
    layout.ZoomAt(160, 2.0);
    Check(layout.XToTick(160) == before, "缩放时光标下的 tick 不变");
    Check(layout.PixelsPerTick > 0.2, "缩放确实放大了");

    // 120 BPM：1 拍 = 0.5s = 480 tick
    // 双指平移：手指向右下拖 → 内容跟随 → 滚动量减小
    layout.ScrollX = 100;
    layout.ScrollY = 100;
    layout.PanBy(40, 30);
    Check(Math.Abs(layout.ScrollX - 60) < 0.001 && Math.Abs(layout.ScrollY - 70) < 0.001, "双指平移跟随位移");
    layout.PanBy(1000, 1000);
    Check(layout.ScrollX == 0 && layout.ScrollY == 0, "平移夹在 0 以上");

    // 触控热区：右边缘 16px 内都算改时值
    Check(PianoRollLayout.ResizeHandleWidth >= 16, "改时值热区 ≥16px");

    Check(Math.Abs(PianoRollLayout.TicksForMs(500, 120) - 480) < 0.5, "播放头推进：500ms @ 120BPM = 480 tick");
    Check(Math.Abs(PianoRollLayout.TicksForMs(1000, 60) - 480) < 0.5, "播放头推进：1s @ 60BPM = 480 tick");

    Console.WriteLine(failures == 0 ? "钢琴卷帘几何自检通过" : $"{failures} 项失败");
    return failures == 0 ? 0 : 1;
}

static string FindEngineTestData()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
    {
        var candidate = Path.Combine(dir.FullName, "NanoFish", "tests", "data");
        if (Directory.Exists(candidate))
        {
            return candidate;
        }
    }
    return "/root/workspace/NanoFish/tests/data";
}

static int AudioTest()
{
    var root = FindEngineTestData();
    var ust = Path.Combine(root, "demo.ust");
    var oto = Path.Combine(root, "voicebank", "oto.ini");
    var dir = Path.Combine(root, "voicebank");

    using var buffer = NanoFish.Interop.NanoFish.RenderUst(ust, oto, dir);
    Console.WriteLine($"渲染: {buffer.Length} 帧 @ {buffer.SampleRate} Hz (RMS {buffer.Rms():F3})");

    using var player = new NanoFish.Interop.AudioPlayback();
    Console.WriteLine($"后端: {(player.IsNullBackend ? "null（无声卡）" : "真实设备")}");
    // 走零拷贝路径：直接播放引擎缓冲区，不再复制一份 PCM
    player.Load(buffer);
    player.Start();
    Thread.Sleep(400);
    player.Pump();
    Console.WriteLine($"已播: {player.PositionSeconds:F3}s  队列: {player.QueuedFrames} 帧");

    if (player.PositionSeconds <= 0.01)
    {
        Console.Error.WriteLine("播放位置没有推进");
        return 1;
    }
    Console.WriteLine("音频链路 OK");
    return 0;
}

/// <summary>播放进度跳转：Seek 后位置应落在目标处，并继续按真实时钟推进。</summary>
static int SeekTest()
{
    var root = FindEngineTestData();
    using var buffer = NanoFish.Interop.NanoFish.RenderUst(
        Path.Combine(root, "demo.ust"),
        Path.Combine(root, "voicebank", "oto.ini"),
        Path.Combine(root, "voicebank"));
    using var player = new NanoFish.Interop.AudioPlayback();
    player.Load(buffer);
    player.Start();
    Thread.Sleep(150);
    var duration = player.DurationSeconds;
    var target = duration * 0.5;
    player.Seek(target);
    var afterSeek = player.PositionSeconds;
    Thread.Sleep(200);
    var afterWait = player.PositionSeconds;
    Console.WriteLine($"时长={duration:F2}s 跳转目标={target:F2}s 跳后={afterSeek:F2}s 等待后={afterWait:F2}s");
    var ok = duration > 0.2
             && Math.Abs(afterSeek - target) < 0.15
             && afterWait > afterSeek + 0.05
             && afterWait < duration + 0.2;
    // 跳到末尾后不应再推进（Finished 语义）
    player.Seek(duration);
    Thread.Sleep(80);
    var atEnd = player.PositionSeconds;
    ok &= atEnd >= duration - 0.05;
    Console.WriteLine(ok ? "播放进度跳转 OK" : "播放进度跳转失败");
    return ok ? 0 : 1;
}

static int SaveTest()
{
    var src = Path.Combine(FindEngineTestData(), "handshake.ust");
    var dst = "/tmp/ui-roundtrip.ust";
    var doc = NanoFish.Interop.UstLoader.Load(src);
    Console.WriteLine($"加载: {doc.Notes.Count} 个音符, tempo {doc.Tempo}");
    NanoFish.Interop.UstWriter.Save(dst, doc.Tempo, doc.Notes);
    var back = NanoFish.Interop.UstLoader.Load(dst);
    Console.WriteLine($"重载: {back.Notes.Count} 个音符");

    var ok = back.Notes.Count == doc.Notes.Count
             && back.Notes.Any(n => n.Extras.Contains("PBS="))
             && back.Notes.Any(n => n.Extras.Contains("Envelope="))
             && back.Notes[0].Lyric == "か";
    Console.WriteLine(ok ? "保存往返 OK（PBS/Envelope 保留）" : "保存往返失败");
    return ok ? 0 : 1;
}

/// <summary>
/// 工程文件往返：.cvproj 必须保住 UST 表达不了的东西——
/// 力度、颤音、音高曲线、音源路径。只测这一条链路，不碰 UI。
/// </summary>
static int ProjectTest()
{
    var path = Path.Combine(Path.GetTempPath(), "cv-project-" + Guid.NewGuid().ToString("N")[..8] + ".cvproj");

    var curve = new NanoFish.Interop.PitchCurve();
    curve.Points.Add(new NanoFish.Interop.PitchPoint { X = 0, Y = 0, Shape = '\0' });
    curve.Points.Add(new NanoFish.Interop.PitchPoint { X = 120, Y = 2.5, Shape = 's' });
    curve.Points.Add(new NanoFish.Interop.PitchPoint { X = 240, Y = -1, Shape = 'r' });

    var notes = new List<ColorfulVoice.Controls.PianoNote>
    {
        new() { Id = 0, StartTick = 0, LengthTicks = 480, NoteNum = 60, Lyric = "か",
                Velocity = 140, VibratoDepth = 35, VibratoPeriod = 220, Curve = curve },
        new() { Id = 1, StartTick = 480, LengthTicks = 240, NoteNum = 64, Lyric = "R" },
    };
    var extras = new Dictionary<int, string> { [0] = "Flags=g-5\nEnvelope=0,10,50,90,100,0,0,50,0" };

    var project = ColorfulVoice.Services.ProjectFile.FromEditor(
        "往返测试", 132, "/tmp/voice/oto.ini", "/tmp/song.ust", notes, extras);
    project.Save(path);

    var loaded = ColorfulVoice.Services.ProjectFile.Load(path);
    var (back, backExtras) = loaded.ToEditor();

    var ok = back.Count == 2
             && loaded.Tempo == 132
             && loaded.OtoPath == "/tmp/voice/oto.ini"
             && loaded.SourceUst == "/tmp/song.ust"
             && back[0].Velocity == 140
             && Math.Abs(back[0].VibratoDepth - 35) < 0.001
             && Math.Abs(back[0].VibratoPeriod - 220) < 0.001
             && back[0].Curve is { Points.Count: 3 }
             && Math.Abs(back[0].Curve!.Points[1].Y - 2.5) < 0.001
             && back[0].Curve!.Points[1].Shape == 's'
             && back[0].Curve!.Points[2].Shape == 'r'
             && back[1].Lyric == "R"
             && backExtras.TryGetValue(0, out var extra)
             && extra.Contains("Envelope=");

    Console.WriteLine($"工程往返：音符={back.Count} tempo={loaded.Tempo} " +
                      $"力度={back[0].Velocity} 颤音={back[0].VibratoDepth}/{back[0].VibratoPeriod} " +
                      $"曲线点={back[0].Curve?.Points.Count ?? 0} 附加={backExtras.Count}");

    // 空工程也必须能存能读（新建后立刻保存的场景）
    var emptyPath = Path.Combine(Path.GetTempPath(), "cv-empty-" + Guid.NewGuid().ToString("N")[..8] + ".cvproj");
    ColorfulVoice.Services.ProjectFile.FromEditor(
        "空工程", 120, null, null, Array.Empty<ColorfulVoice.Controls.PianoNote>(),
        new Dictionary<int, string>()).Save(emptyPath);
    var empty = ColorfulVoice.Services.ProjectFile.Load(emptyPath);
    ok &= empty.Notes.Count == 0 && empty.OtoPath is null;
    Console.WriteLine($"空工程：音符={empty.Notes.Count} 音源={(empty.OtoPath ?? "无")}");

    try { File.Delete(path); File.Delete(emptyPath); } catch { }
    Console.WriteLine(ok ? "工程保存往返 OK（力度/颤音/曲线/音源全保留）" : "工程保存往返失败");
    return ok ? 0 : 1;
}

static int BankShot(string[] args)
{
    var outPath = args[0];
    var oto = args[Array.IndexOf(args, "--bank-window") + 1];

    AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont()
    .With(ColorfulVoice.AppFonts.Options)
        .SetupWithoutStarting();

    var lyrics = new[] { "- か", "a か", "i か", "x 缺失" };
    var window = new Avalonia.Controls.Window
    {
        Title = "音源管理器",
        Width = 860,
        Height = 580,
        Content = new ColorfulVoice.Views.BankWindow(oto, lyrics),
    };
    window.Show();
    Dispatcher.UIThread.RunJobs();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    Dispatcher.UIThread.RunJobs();

    var frame = window.CaptureRenderedFrame();
    if (frame is null)
    {
        Console.Error.WriteLine("渲染失败");
        return 1;
    }
    frame.Save(outPath);
    Console.WriteLine($"已保存 {outPath}");
    return 0;
}

static int PitchTest()
{
    const string extras = "Envelope=0,5,35,0,100,100,0,%\nPBS=-40;0.5\nPBW=60,90\nPBY=0.5,-0.3\nPBM=,r";
    var curve = NanoFish.Interop.PitchCurve.FromExtras(extras);
    if (curve is null || curve.Points.Count != 3)
    {
        Console.Error.WriteLine("解析失败");
        return 1;
    }
    // UST 的 PBY 单位是 0.1 半音：-0.3 → -0.03 半音
    var ok = Math.Abs(curve.Points[0].X + 40) < 0.001
             && Math.Abs(curve.Points[2].X - 110) < 0.001
             && Math.Abs(curve.Points[2].Y + 0.03) < 0.001
             && curve.Points[1].Shape == 'r';

    var rebuilt = NanoFish.Interop.PitchCurve.ReplaceLines(extras, curve);
    var again = NanoFish.Interop.PitchCurve.FromExtras(rebuilt);
    ok &= again is not null && again.Points.Count == 3 && Math.Abs(again.Points[1].X - 20) < 0.001;
    ok &= rebuilt.Contains("Envelope=");

    // 形状语义必须和引擎 pitch_at / OpenUtau 一致：
    // 省略=S 型（余弦）、s=直线、r=R 型（前陡）、j=J 型（前缓）
    var shapeCurve = new NanoFish.Interop.PitchCurve();
    shapeCurve.Points.Add(new NanoFish.Interop.PitchPoint { X = 0, Y = 0 });
    shapeCurve.Points.Add(new NanoFish.Interop.PitchPoint { X = 100, Y = 1 });
    var quarterDefault = shapeCurve.YAt(25);   // S 型 1/4 处 < 0.25
    shapeCurve.Points[0].Shape = 's';
    var quarterLinear = shapeCurve.YAt(25);    // 直线 1/4 = 0.25
    shapeCurve.Points[0].Shape = 'r';
    var quarterR = shapeCurve.YAt(25);         // R 型前陡 > 0.25
    shapeCurve.Points[0].Shape = 'j';
    var quarterJ = shapeCurve.YAt(25);         // J 型前缓 < 0.25
    ok &= quarterDefault < 0.25 && Math.Abs(quarterLinear - 0.25) < 0.01
          && quarterR > 0.25 && quarterJ < 0.25;
    Console.WriteLine($"形状：默认(S)={quarterDefault:F3} s={quarterLinear:F3} r={quarterR:F3} j={quarterJ:F3}");

    // 全零曲线（UTAU 默认的 PBS/PBW，PBY 全 0）不算弯曲，显示时要跳过
    var flat = NanoFish.Interop.PitchCurve.FromExtras("PBS=-60\nPBW=119");
    var zero = new NanoFish.Interop.PitchCurve();
    zero.Points.Add(new NanoFish.Interop.PitchPoint { X = 0, Y = 0 });
    zero.Points.Add(new NanoFish.Interop.PitchPoint { X = 100, Y = 0 });
    ok &= zero.HasBend == false && curve.HasBend;
    Console.WriteLine($"全零曲线 HasBend={zero.HasBend}（应为 False），真实弯曲={curve.HasBend}");

    // 双击音符创建曲线（不再被属性窗截走）
    var rollNotes = new List<ColorfulVoice.Controls.PianoNote>
    {
        new() { Id = 1, StartTick = 0, LengthTicks = 480, NoteNum = 60, Lyric = "a" },
    };
    var roll = new ColorfulVoice.Controls.PianoRoll { Notes = rollNotes, SnapTicks = 120, Tempo = 120 };
    roll.Measure(new Avalonia.Size(1000, 600));
    roll.Arrange(new Avalonia.Rect(0, 0, 1000, 600));
    roll.OpenPitchCurve(rollNotes[0]);
    ok &= rollNotes[0].Curve is { Points.Count: 2 } && roll.Selected == rollNotes[0];
    Console.WriteLine($"双击创建曲线：点数={rollNotes[0].Curve?.Points.Count} 选中={roll.Selected == rollNotes[0]}");

    Console.WriteLine(ok ? "音高曲线往返 OK" : $"音高曲线往返失败:\n{rebuilt}");
    return ok ? 0 : 1;
}

/// <summary>
/// 按内存音符渲染的自检：证明编辑后的音符/音高曲线能直接进引擎，
/// 不再依赖磁盘上的 UST 文件（旧实现试听读磁盘，改完听不到变化）。
/// </summary>
static int RenderNotesTest()
{
    var root = FindEngineTestData();
    var oto = Path.Combine(root, "voicebank", "oto.ini");
    var dir = Path.Combine(root, "voicebank");
    var ok = true;

    var notes = new List<NanoFish.Interop.UstNoteData>
    {
        new() { StartTick = 0, LengthTicks = 480, NoteNum = 60, Lyric = "a" },
        new() { StartTick = 480, LengthTicks = 480, NoteNum = 62, Lyric = "i" },
    };
    using (var buffer = NanoFish.Interop.NanoFish.RenderNotes(notes, 120f, oto, dir))
    {
        Console.WriteLine($"内存渲染: {buffer.Length} 帧 · RMS {buffer.Rms():F4} · {NanoFish.Interop.NanoFish.LastRenderWarnings}");
        var hasSound = buffer.Rms() > 0.001f;
        ok &= hasSound;
        Console.WriteLine($"  {(hasSound ? "ok  " : "FAIL")} 内存音符能渲染出声音");
    }

    // 同样的音符加一条音高曲线：输出应与无曲线时不同（曲线真的进到音频里）
    var withCurve = notes
        .Select(n => new NanoFish.Interop.UstNoteData
        {
            StartTick = n.StartTick,
            LengthTicks = n.LengthTicks,
            NoteNum = n.NoteNum,
            Lyric = n.Lyric,
            Extras = n.Lyric == "a" ? "PBS=0;0\nPBW=200,280\nPBY=40,40\nPBM=,," : string.Empty,
        })
        .ToList();

    float[] flat, bent;
    using (var a = NanoFish.Interop.NanoFish.RenderNotes(notes, 120f, oto, dir))
    using (var b = NanoFish.Interop.NanoFish.RenderNotes(withCurve, 120f, oto, dir))
    {
        flat = a.Samples.ToArray();
        bent = b.Samples.ToArray();
    }
    var diff = 0.0;
    var n2 = Math.Min(flat.Length, bent.Length);
    for (var i = 0; i < n2; i++)
    {
        diff += Math.Abs(flat[i] - bent[i]);
    }
    var changed = n2 > 0 && diff > 1.0;
    ok &= changed;
    Console.WriteLine($"  {(changed ? "ok  " : "FAIL")} 音高曲线改变了音频（diff={diff:F1}）");

    // 音源目录不存在时不应该抛异常，而是静音 + 明确警告（手机端靠这行文字判断）
    var degraded = false;
    try
    {
        using var bad = NanoFish.Interop.NanoFish.RenderNotes(notes, 120f, oto, "/nonexistent-dir");
        var warnings = NanoFish.Interop.NanoFish.LastRenderWarnings;
        degraded = bad.Rms() < 0.001f && warnings.Contains("跳过");
        Console.WriteLine($"  {(degraded ? "ok  " : "WARN")} 无效音源目录 → 静音且报告跳过（{warnings}）");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"  WARN 无效音源目录抛异常：{ex.Message}");
    }
    ok &= degraded;

    Console.WriteLine(ok ? "内存渲染自检通过" : "内存渲染自检失败");
    return ok ? 0 : 1;
}

static int BankTest(string[] args)
{
    var dir = args[Array.IndexOf(args, "--bank-test") + 1];
    using var bank = NanoFish.Interop.Voicebank.Open(dir);
    Console.WriteLine($"音源: {bank.Name} ({bank.KindLabel}) aliases={bank.AliasCount}");

    string? prev = null;
    foreach (var lyric in new[] { "a", "i", "u", "e", "o" })
    {
        Console.WriteLine($"  {lyric} -> {bank.Resolve(prev, lyric) ?? "(none)"}");
        prev = lyric;
    }
    return 0;
}

static int FontTest()
{
    AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont()
    .With(ColorfulVoice.AppFonts.Options)
        .SetupWithoutStarting();

    var gsf = new Avalonia.Media.FontFamily("avares://ColorfulVoice.UI/Assets/Fonts#Google Sans Flex");
    var ok = Avalonia.Media.FontManager.Current.TryGetGlyphTypeface(new Avalonia.Media.Typeface(gsf), out var glyph);
    Console.WriteLine($"embedded: {(ok ? glyph?.FamilyName ?? "(null)" : "NOT FOUND")}");

    // 比较默认字体与 GSF 的排版宽度，判断是否真的生效
    double Measure(Avalonia.Media.FontFamily? family)
    {
        var tf = new Avalonia.Media.Typeface(family);
        var ft = new Avalonia.Media.FormattedText("ColorfulVoice 0123456789", System.Globalization.CultureInfo.InvariantCulture,
            Avalonia.Media.FlowDirection.LeftToRight, tf, 22, Avalonia.Media.Brushes.Black);
        return ft.Width;
    }
    var d = Measure(null);
    var g = Measure(gsf);
    Console.WriteLine($"default width={d:F2}  gsf width={g:F2}  same={Math.Abs(d-g)<0.5}");

    // 中文回退：Google Sans Flex 没有 CJK 字形，必须回退到 Noto Sans SC。
    // 这是「中文一片空白」的直接判据，光验证拉丁字体能加载抓不住。
    var cjkOk = true;
    foreach (var ch in "歌声合成器支持的格式开源组件")
    {
        var hit = Avalonia.Media.FontManager.Current.TryMatchCharacter(
            ch, Avalonia.Media.FontStyle.Normal, Avalonia.Media.FontWeight.Normal,
            Avalonia.Media.FontStretch.Normal, gsf, System.Globalization.CultureInfo.InvariantCulture,
            out var matched);
        if (!hit || matched.GlyphTypeface is null)
        {
            Console.WriteLine($"中文 U+{(int)ch:X4} '{ch}' 无字形");
            cjkOk = false;
            continue;
        }
        var fam = matched.GlyphTypeface.FamilyName;
        if (fam.Contains("Noto", StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }
        Console.WriteLine($"中文 U+{(int)ch:X4} '{ch}' 落到 {fam}（期望 Noto Sans SC）");
        cjkOk = false;
    }
    Console.WriteLine(cjkOk ? "中文回退 OK（全部命中 Noto Sans SC）" : "中文回退失败");

    return ok && cjkOk ? 0 : 1;
}


/// <summary>
/// 宿主通查回归：VBR 字段语义、休止符判定、UST 力度/颤音回读、
/// UTF-8 歌词截断、新音符 Id 同步、橡皮点音符即擦除、文本缓存按颜色区分。
/// </summary>
/// <summary>
/// 试听 / 导出的渲染缓存：内容未改动时不应重新合成（「未更改无需重新渲染」）。
/// 走 MainView 的真实路径（PlayForTest / ExportWavForTest），用 RenderCountForTest 计数。
/// </summary>
static int RenderCacheTest()
{
    var failures = 0;
    void Check(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) failures++;
    }

    // 等异步渲染结束：引擎在后台线程，UI 线程需要 RunJobs 推进续体
    void PumpUntil(Func<bool> cond, int timeoutMs = 20000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond() && sw.ElapsedMilliseconds < timeoutMs)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    var root = FindEngineTestData();
    var dir = Path.Combine(root, "voicebank");
    var bank = ColorfulVoice.Services.VoicebankStore.InstallDirectory(dir, "缓存测试音源");
    ColorfulVoice.Services.VoicebankStore.SetCurrent(bank.Id);

    AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont()
        .With(ColorfulVoice.AppFonts.Options)
        .UseArc(arc => arc
            .UseArcControls()
            .UseArcMobile()
            .UseArcSpecial()
            .WithTheme(t => t.Appearance(TKCode.Arc.ArcAppearance.Light)
                .Accent(TKCode.Arc.ArcAccentPreset.Neutral)))
        .SetupWithoutStarting();

    var window = new MainWindow { Width = 1080, Height = 640 };
    window.Show();
    Dispatcher.UIThread.RunJobs();
    var view = (ColorfulVoice.Views.MainView)window.Content!;

    view.NewProjectForTest();
    Dispatcher.UIThread.RunJobs();
    var roll = view.RollForTest;
    roll.Tempo = 120;
    roll.SimulateDrawNote(roll.TickToXForTest(0), roll.NoteToYForTest(60), roll.TickToXForTest(480), roll.NoteToYForTest(60));
    view.FillLyricsForTest(new[] { "a" });
    Dispatcher.UIThread.RunJobs();
    Check(view.NotesForTest.Count == 1, $"准备 1 个音符（{view.NotesForTest.Count}）");

    // 1) 第一次试听：必须真的渲染一次
    view.PlayForTest();
    PumpUntil(() => view.IsPlayingForTest);
    var afterFirst = view.RenderCountForTest;
    Check(afterFirst == 1, $"首次试听渲染 1 次（{afterFirst}）");
    Check(view.IsPlayingForTest, "首次试听进入播放状态");

    // 2) 停止后原样再播：内容没变，不应重新渲染
    view.StopPlaybackForTest();
    Dispatcher.UIThread.RunJobs();
    view.PlayForTest();
    PumpUntil(() => view.IsPlayingForTest);
    var afterReplay = view.RenderCountForTest;
    Check(afterReplay == afterFirst, $"未改动再次试听不重新渲染（{afterFirst} → {afterReplay}）");
    Check(view.IsPlayingForTest, "复用缓存后能正常播放");

    // 3) 改动音符后必须重新渲染
    view.StopPlaybackForTest();
    Dispatcher.UIThread.RunJobs();
    var note = view.NotesForTest[0];
    note.NoteNum = 64;
    roll.SimulateDragNote(roll.TickToXForTest(240), roll.NoteToYForTest(64) + 8,
        roll.TickToXForTest(240), roll.NoteToYForTest(64) + 8);
    Dispatcher.UIThread.RunJobs();
    view.PlayForTest();
    PumpUntil(() => view.IsPlayingForTest);
    var afterEdit = view.RenderCountForTest;
    Check(afterEdit == afterReplay + 1, $"改动后重新渲染（{afterReplay} → {afterEdit}）");

    // 4) 未改动导出 WAV：复用缓存，不重新渲染
    view.StopPlaybackForTest();
    Dispatcher.UIThread.RunJobs();
    var wav1 = Path.Combine(Path.GetTempPath(), "cv-cache-" + Guid.NewGuid().ToString("N")[..8] + ".wav");
    view.ExportWavForTest(wav1);
    var afterExport = view.RenderCountForTest;
    Check(afterExport == afterEdit, $"未改动导出复用缓存（{afterEdit} → {afterExport}）");
    Check(File.Exists(wav1) && new FileInfo(wav1).Length > 1000, "复用缓存仍写出 WAV");

    // 5) 改速度后导出：必须重新渲染
    view.SetTempo(150);
    Dispatcher.UIThread.RunJobs();
    var wav2 = Path.Combine(Path.GetTempPath(), "cv-cache-" + Guid.NewGuid().ToString("N")[..8] + ".wav");
    view.ExportWavForTest(wav2);
    var afterTempo = view.RenderCountForTest;
    Check(afterTempo == afterExport + 1, $"改速度后重新渲染（{afterExport} → {afterTempo}）");

    try { File.Delete(wav1); File.Delete(wav2); } catch { }
    ColorfulVoice.Services.VoicebankStore.Remove(bank.Id);
    window.Close();

    Console.WriteLine(failures == 0 ? "渲染缓存自检通过" : $"渲染缓存自检失败（{failures} 项）");
    return failures == 0 ? 0 : 1;
}

static int HostAuditTest()
{
    var failures = 0;
    void Check(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) failures++;
    }

    // 1) VBR=length,period,depth,in,out,shift,drift：length 必须是百分比，不是 period
    var vbr = ColorfulVoice.Services.NoteDataBuilder.WithVelocity("", 100, 35, 220);
    Console.WriteLine($"  VBR 行: {vbr}");
    var vbrFields = vbr.Trim().Split(',');
    Check(vbr.StartsWith("VBR=") && vbrFields.Length == 7, "VBR 行 7 个字段");
    Check(vbrFields[0] == "VBR=50" && vbrFields[1] == "220" && vbrFields[2] == "35",
        $"length=50 period=220 depth=35（实际 {vbrFields[0]},{vbrFields[1]},{vbrFields[2]}）");

    // 已有 VBR 的 length/in/out/shift/drift 要沿用，不能改一次属性就丢
    var kept = ColorfulVoice.Services.NoteDataBuilder.WithVelocity(
        "VBR=70,170,10,49,49,57.95,3\nFlags=g-5", 100, 40, 200);
    var keptFields = kept.Split('\n').First(l => l.StartsWith("VBR=")).Split(',');
    Check(keptFields[0] == "VBR=70" && keptFields[3] == "49" && keptFields[4] == "49"
          && keptFields[5] == "58" && keptFields[6] == "3",
        $"沿用原 VBR 形状（{string.Join(",", keptFields)}）");
    Check(kept.Contains("Flags=g-5"), "其他 extras 原样保留");

    // 旧版本写坏的 length=180 不能沿用
    var clamped = ColorfulVoice.Services.NoteDataBuilder.WithVelocity("VBR=180,180,10,20,20,0,0", 100, 40, 200);
    Check(clamped.Split(',')[0] == "VBR=100", $"越界 length 夹到 100（{clamped}）");

    // 2) 休止符判定与卷帘一致：R / r / -
    foreach (var rest in new[] { "R", "r", "-" })
    {
        var built = ColorfulVoice.Services.NoteDataBuilder.Build(
            new[] { new PianoNote { Id = 0, StartTick = 0, LengthTicks = 480, NoteNum = 60, Lyric = rest } },
            new Dictionary<int, string>());
        Check(built[0].IsRest, $"歌词 {rest} 判为休止");
    }
    var normal = ColorfulVoice.Services.NoteDataBuilder.Build(
        new[] { new PianoNote { Id = 0, StartTick = 0, LengthTicks = 480, NoteNum = 60, Lyric = "a" } },
        new Dictionary<int, string>());
    Check(!normal[0].IsRest, "歌词 a 不是休止");

    // 3) UST 里的 Velocity / VBR 能读回编辑器
    var extras = "Velocity=140\nVBR=50,220,35,20,20,0,0\nFlags=g-5";
    Check(ColorfulVoice.Services.NoteDataBuilder.ParseVelocity(extras) == 140, "Velocity 回读 140");
    var (depth, period) = ColorfulVoice.Services.NoteDataBuilder.ParseVibrato(extras);
    Check(Math.Abs(depth - 35) < 0.01 && Math.Abs(period - 220) < 0.01,
        $"VBR depth/period 回读 {depth}/{period}");
    Check(ColorfulVoice.Services.NoteDataBuilder.ParseVelocity("") == 100, "无 Velocity 时默认 100");
    var (d0, p0) = ColorfulVoice.Services.NoteDataBuilder.ParseVibrato("");
    Check(d0 == 0 && Math.Abs(p0 - 180) < 0.01, "无 VBR 时默认 0/180");

    // 4) 歌词按 UTF-8 字符边界截断，不产生半个字符
    var threeByte = System.Text.Encoding.UTF8.GetBytes(new string('か', 25)); // 75 字节
    var len3 = NanoFish.Interop.UstWriter.Utf8PrefixLengthForTest(threeByte, 63);
    Check(len3 == 63 && threeByte[len3] != 0x80, $"3 字节字符截到 63 字节边界（{len3}）");
    var fourChar = "\U0001D11E"; // 4 字节 UTF-8 字符
    var fourByte = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(fourChar, 20)));
    var len4 = NanoFish.Interop.UstWriter.Utf8PrefixLengthForTest(fourByte, 63);
    Check(len4 == 60 && fourByte[len4] != 0x80, $"4 字节字符截到 60 字节边界（{len4}）");
    Check(System.Text.Encoding.UTF8.GetString(fourByte, 0, len4) == string.Concat(Enumerable.Repeat(fourChar, 15)),
        "截断后解码没有 U+FFFD");

    // 5) 新音符 Id 必须大于已有最大 Id（重开工程后不能撞车）
    var loadedNotes = new List<PianoNote>
    {
        new() { Id = 0, StartTick = 0, LengthTicks = 480, NoteNum = 60, Lyric = "a" },
        new() { Id = 1500, StartTick = 480, LengthTicks = 480, NoteNum = 62, Lyric = "i" },
    };
    var roll = new PianoRoll { Notes = loadedNotes, SnapTicks = 120 };
    roll.Measure(new Avalonia.Size(1000, 600));
    roll.Arrange(new Avalonia.Rect(0, 0, 1000, 600));
    var drawn = roll.SimulateDrawNote(roll.TickToXForTest(1920), roll.NoteToYForTest(64),
        roll.TickToXForTest(2400), roll.NoteToYForTest(64));
    Check(drawn.Id > 1500, $"新音符 Id={drawn.Id} 大于已有最大 Id 1500");
    Check(loadedNotes.Select(n => n.Id).Distinct().Count() == loadedNotes.Count,
        "音符 Id 不重复");

    // 6) 歌词文本缓存必须按颜色区分（选中/未选中两种颜色）
    var brushA = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#FFFFFF"));
    var brushB = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#3A2A10"));
    var c1 = roll.PrimeTextCacheForTest("か", 11, brushA);
    var c2 = roll.PrimeTextCacheForTest("か", 11, brushB);
    Check(c2 == c1 + 1, $"同歌词不同颜色各占一条缓存（{c1} -> {c2}）");
    var c3 = roll.PrimeTextCacheForTest("か", 11, brushA);
    Check(c3 == c2, "同歌词同颜色复用缓存");

    // 7) 橡皮工具点在音符上：真实指针事件走的是擦除，不是移动
    AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont()
        .With(ColorfulVoice.AppFonts.Options)
        .UseArc(arc => arc
            .UseArcControls()
            .UseArcMobile()
            .UseArcSpecial()
            .WithTheme(t => t.Appearance(TKCode.Arc.ArcAppearance.Light)
                .Accent(TKCode.Arc.ArcAccentPreset.Neutral)))
        .SetupWithoutStarting();
    var eraseNotes = new List<PianoNote>
    {
        new() { Id = 1, StartTick = 0, LengthTicks = 960, NoteNum = 60, Lyric = "a" },
    };
    var eraseRoll = new PianoRoll { Notes = eraseNotes, SnapTicks = 120, Tool = PianoRoll.EditTool.Eraser };
    var win = new Avalonia.Controls.Window { Width = 1000, Height = 600, Content = eraseRoll };
    win.Show();
    Dispatcher.UIThread.RunJobs();
    var startBefore = eraseNotes[0].StartTick;
    var px = eraseRoll.TickToXForTest(480);
    var py = eraseRoll.NoteToYForTest(60) + 8;
    win.MouseDown(new Avalonia.Point(px, py), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
    win.MouseUp(new Avalonia.Point(px, py), Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None);
    Dispatcher.UIThread.RunJobs();
    Check(eraseNotes.Count == 0, $"橡皮点音符即擦除（剩 {eraseNotes.Count} 个）");
    win.Close();

    // 8) 空格键不启动卷帘自己的无声播放头，而是请求宿主试听
    var spaceNotes = new List<PianoNote>
    {
        new() { Id = 1, StartTick = 0, LengthTicks = 480, NoteNum = 60, Lyric = "a" },
    };
    var spaceRoll = new PianoRoll { Notes = spaceNotes, SnapTicks = 120 };
    var requested = 0;
    spaceRoll.PlayRequested += () => requested++;
    var win2 = new Avalonia.Controls.Window { Width = 1000, Height = 600, Content = spaceRoll };
    win2.Show();
    Dispatcher.UIThread.RunJobs();
    spaceRoll.Focus();
    win2.KeyPress(Avalonia.Input.Key.Space, Avalonia.Input.RawInputModifiers.None,
        Avalonia.Input.PhysicalKey.Space, " ");
    Dispatcher.UIThread.RunJobs();
    Check(requested == 1, $"空格键触发 PlayRequested（{requested} 次）");
    win2.Close();

    Console.WriteLine(failures == 0 ? "宿主通查回归通过" : $"宿主通查回归失败（{failures} 项）");
    return failures == 0 ? 0 : 1;
}

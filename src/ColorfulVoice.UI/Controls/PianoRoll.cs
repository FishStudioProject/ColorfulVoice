using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using NanoFish.Interop;

namespace ColorfulVoice.Controls;

/// <summary>
/// Skia 自绘钢琴卷帘（Phase 2.2）。
///
/// 工具：画笔绘制 / 选择框选 / 橡皮擦除。
///
/// 交互对齐 PaintVoice：
/// * 空白处按下拖拽 = 直接画出音符并拖出时值；
/// * 拖音符本体 = 移动（吸附 1/4 拍与半音）；
/// * 拖右边缘 / 从右半部分向左拖 = 改时值（向左即删除时值，最短一格）；
/// * 双指捏合 = 缩放，双指拖动 = 平移；滚轮纵向滚动，Ctrl+滚轮横向缩放。
///
/// 实现要点：完全不使用 ItemsControl，所有可见元素在一次
/// <see cref="Render"/> 里提交；音符数量再多也只是多几个矩形。
/// </summary>
public sealed class PianoRoll : Control
{
    private static readonly IBrush Background = new SolidColorBrush(Color.Parse("#FBFBFD"));
    private static readonly IBrush RowWhite = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush RowBlack = new SolidColorBrush(Color.Parse("#F1F2F7"));
    private static readonly IBrush KeyboardWhite = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush KeyboardBlack = new SolidColorBrush(Color.Parse("#2B2B36"));
    private static readonly IBrush KeyLabel = new SolidColorBrush(Color.Parse("#8A8A96"));
    // PaintVoice 风格：渐变音符块 + 白字居中 + 细描边
    private static readonly IBrush NoteFill = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#8FA0E6"), 0),
            new GradientStop(Color.Parse("#6C7FD0"), 1),
        },
    };
    private static readonly IBrush NoteSelected = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#F7C06A"), 0),
            new GradientStop(Color.Parse("#E39B3A"), 1),
        },
    };
    private static readonly IBrush NoteRest = new SolidColorBrush(Color.Parse("#C9CEDB"));
    private static readonly IBrush NoteText = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush NoteTextOnSelected = new SolidColorBrush(Color.Parse("#3A2A10"));
    private static readonly Pen NoteBorder = new(new SolidColorBrush(Color.Parse("#5D6FBF")), 1);
    private static readonly Pen NoteBorderSelected = new(new SolidColorBrush(Color.Parse("#C9822F")), 1.5);
    private static readonly Pen GridPen = new(new SolidColorBrush(Color.Parse("#E9EAF1")), 1);
    private static readonly Pen BeatPen = new(new SolidColorBrush(Color.Parse("#DCDEE9")), 1);
    private static readonly Pen BarPen = new(new SolidColorBrush(Color.Parse("#C6CAD9")), 1.5);
    private static readonly IBrush RulerText = new SolidColorBrush(Color.Parse("#8A8A96"));
    private static readonly Pen CurvePen = new(new SolidColorBrush(Color.Parse("#1F9E8F")), 1.6);
    private static readonly IBrush CurveHandle = new SolidColorBrush(Color.Parse("#1F9E8F"));
    private static readonly IBrush CurveHandleActive = new SolidColorBrush(Color.Parse("#E0873A"));
    private static readonly Pen PlayheadPen = new(new SolidColorBrush(Color.Parse("#F2B35C")), 1.5);
    private static readonly Pen EdgePen = new(new SolidColorBrush(Color.Parse("#5A5A6A")), 2);

    public static readonly StyledProperty<IReadOnlyList<PianoNote>> NotesProperty =
        AvaloniaProperty.Register<PianoRoll, IReadOnlyList<PianoNote>>(nameof(Notes), Array.Empty<PianoNote>());

    private enum DragMode { None, Move, Resize, Create, Pinch, BoxSelect, PitchPoint, Erase }

    /// <summary>编辑工具（画笔 / 选择 / 橡皮）。</summary>
    public enum EditTool { Select, Pen, Eraser }

    private EditTool _tool = EditTool.Pen;

    /// <summary>当前工具：选择移动 / 画笔绘制 / 橡皮擦除。</summary>
    public EditTool Tool
    {
        get => _tool;
        set
        {
            _tool = value;
            try
            {
                Cursor = new Cursor(value switch
                {
                    EditTool.Pen => StandardCursorType.Cross,
                    EditTool.Eraser => StandardCursorType.Hand,
                    _ => StandardCursorType.Arrow,
                });
            }
            catch
            {
                // 无头环境没有光标工厂，测试里直接忽略
            }
            InvalidateVisual();
        }
    }

    private readonly PianoRollLayout _layout = new();
    private readonly Dictionary<int, Point> _pointers = new();
    private readonly Dictionary<string, FormattedText> _textCache = new();

    private DragMode _mode = DragMode.None;
    private PianoNote? _dragNote;
    private PianoNote? _created;
    private long _origStart;
    private long _origLength;
    private double _pinchStartDistance;
    private Point _pinchMid;
    private double _pinchStartScrollX;
    private double _pinchStartScrollY;
    private double _pinchStartPpt;
    private Point _dragOrigin;
    private Point _boxStart;
    private PianoNote? _curveNote;
    private PitchPoint? _curvePoint;
    private Rect _box;
    private int _nextId = 1000;
    private readonly List<PianoNote> _selection = new();
    private readonly List<(PianoNote Note, long Start, int Num)> _dragOriginals = new();
    private readonly Stack<Snapshot> _undo = new();
    private readonly Stack<Snapshot> _redo = new();
    private static List<PianoNote> _clipboard = new();
    private static readonly IBrush SelectionFill = new SolidColorBrush(Color.Parse("#337C8FD8"));
    private static readonly Pen SelectionPen = new(new SolidColorBrush(Color.Parse("#7C8FD8")), 1.5);

    private sealed record Snapshot(List<PianoNote> Notes, List<int> SelectedIds);

    public PianoRoll()
    {
        _timer.Tick += OnTimerTick;
    }

    static PianoRoll()
    {
        AffectsRender<PianoRoll>(NotesProperty);
        FocusableProperty.OverrideDefaultValue<PianoRoll>(true);
        ClipToBoundsProperty.OverrideDefaultValue<PianoRoll>(true);
    }

    public IReadOnlyList<PianoNote> Notes
    {
        get => GetValue(NotesProperty);
        set => SetValue(NotesProperty, value);
    }

    public PianoNote? Selected { get; private set; }

    /// <summary>工程 BPM，播放头推进用。</summary>
    public double Tempo { get; set; } = 120.0;

    /// <summary>播放头位置（tick）。</summary>
    public long PlayheadTick { get; private set; }

    public bool IsPlaying => _timer.IsEnabled;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private DateTime _lastTick = DateTime.UtcNow;

    /// <summary>网格吸附粒度（tick）：默认 1/4 拍。</summary>
    public long SnapTicks
    {
        get => _layout.SnapTicks;
        set => _layout.SnapTicks = Math.Max(1, value);
    }

    /// <summary>以视图中心为锚点缩放。</summary>
    public void ZoomBy(double factor)
    {
        _layout.ZoomAt(Bounds.Width / 2 + _layout.KeyboardWidth / 2, factor);
        InvalidateVisual();
    }

    /// <summary>把视图滚动到音符范围（首次加载时调用）。</summary>
    public void FitToNotes()
    {
        if (Notes.Count == 0)
        {
            return;
        }
        var top = Notes.Max(n => n.NoteNum);
        var bottom = Notes.Min(n => n.NoteNum);
        _layout.ScrollY = 0;
        _layout.ScrollX = Math.Max(0, Notes.Min(n => n.StartTick) * _layout.PixelsPerTick - 24);

        // 让音符纵向填满约 85% 可视区（留出上方余量）
        if (_layout.ViewHeight > 40)
        {
            var span = Math.Max(8, top - bottom + 4);
            _layout.RowHeight = Math.Clamp(_layout.ViewHeight * 0.85 / span, 10, 28);
        }
        _layout.TopNote = top + 2;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        _layout.ViewWidth = w;
        _layout.ViewHeight = h;
        context.FillRectangle(Background, new Rect(0, 0, w, h));

        DrawRows(context, w, h);
        DrawGrid(context, w, h);
        DrawNotes(context, w, h);
        DrawKeyboard(context, h);
        DrawPitchCurves(context, w, h);

        // 小节号 + 播放头
        var barTicks = BarTicks;
        while (barTicks * _layout.PixelsPerTick < 40)
        {
            barTicks *= 2; // 缩得很小时每 2/4 小节标一次，避免数字重叠
        }
        var firstBar = Math.Max(0, _layout.XToTick(_layout.KeyboardWidth) / barTicks * barTicks);
        for (var t = firstBar; t <= _layout.XToTick(w); t += barTicks)
        {
            context.DrawText(GetText($"{(t / barTicks) + 1}", 9, RulerText), new Point(_layout.TickToX(t) + 3, 2));
        }
        var px = _layout.TickToX(PlayheadTick);
        if (px >= _layout.KeyboardWidth && px <= w)
        {
            context.DrawLine(PlayheadPen, new Point(px, 0), new Point(px, h));
        }

        if (_mode == DragMode.BoxSelect && _box.Width > 0 && _box.Height > 0)
        {
            context.DrawRectangle(SelectionFill, SelectionPen, _box);
        }

        // 空工程提示
        if (Notes.Count == 0)
        {
            var hint = GetText("在空白处拖动即可画出音符，双击音符编辑属性", 13, new SolidColorBrush(Color.Parse("#9AA0AE")));
            context.DrawText(hint, new Point((w - hint.Width) / 2, (h - hint.Height) / 2));
        }
    }

    private void DrawRows(DrawingContext context, double w, double h)
    {
        var topNote = _layout.TopNote;
        var rows = (int)Math.Ceiling((h + _layout.ScrollY) / _layout.RowHeight) + 1;
        for (var i = 0; i < rows; i++)
        {
            var note = topNote - i;
            if (note < 0 || note > 127)
            {
                continue;
            }
            var y = _layout.NoteToY(note);
            if (y > h)
            {
                break;
            }
            var brush = IsBlackKey(note) ? RowBlack : RowWhite;
            context.FillRectangle(brush, new Rect(0, y, w, _layout.RowHeight));
            context.DrawLine(GridPen, new Point(0, y + _layout.RowHeight), new Point(w, y + _layout.RowHeight));
        }
    }

    private void DrawGrid(DrawingContext context, double w, double h)
    {
        // 细线（吸附单位）、中线（1 拍 = 480 tick）、粗线（1 小节 = 4 拍 = 1920 tick）。
        // 小节/拍的位置是固定的，不能跟着吸附单位变——否则吸附改成 1/16 时
        // 每一拍都会被当成一个小节，标尺上的小节号会翻 4 倍。
        var startTick = Math.Max(0, _layout.XToTick(_layout.KeyboardWidth));
        var endTick = _layout.XToTick(w);
        var step = _layout.SnapTicks;

        // 吸附单位很小时细线会挤成一片，按像素密度逐级放大（不影响吸附精度）
        const double MinLineGap = 12.0;
        while (step * _layout.PixelsPerTick < MinLineGap && step < BeatTicks)
        {
            step *= 2;
        }
        for (var tick = startTick / step * step; tick <= endTick; tick += step)
        {
            var x = Math.Floor(_layout.TickToX(tick)) + 0.5;
            if (x < _layout.KeyboardWidth)
            {
                continue;
            }
            var pen = tick % BarTicks == 0 ? BarPen
                : tick % BeatTicks == 0 ? BeatPen
                : GridPen;
            context.DrawLine(pen, new Point(x, 0), new Point(x, h));
        }
    }

    /// <summary>1 拍 = 480 tick（UTAU 固定）。</summary>
    private const long BeatTicks = 480;

    /// <summary>1 小节 = 4 拍。</summary>
    private const long BarTicks = BeatTicks * 4;

    private void DrawNotes(DrawingContext context, double w, double h)
    {
        var notes = Notes;
        for (var i = 0; i < notes.Count; i++)
        {
            var n = notes[i];
            var x = _layout.TickToX(n.StartTick);
            var right = _layout.TickToX(n.EndTick);
            if (right < _layout.KeyboardWidth || x > w)
            {
                continue;
            }
            var y = _layout.NoteToY(n.NoteNum);
            if (y + _layout.RowHeight < 0 || y > h)
            {
                continue;
            }

            var width = Math.Max(5, right - x);
            var height = _layout.RowHeight - 2;
            var rect = new Rect(x + 1, y + 1, Math.Max(4, width - 2), height);
            var selected = _selection.Contains(n);
            var isRest = n.Lyric is "R" or "r" or "-";
            var fill = selected ? NoteSelected : isRest ? NoteRest : NoteFill;
            var border = selected ? NoteBorderSelected : NoteBorder;

            // 主体：小圆角，PaintVoice 的块状感
            var radius = Math.Min(6, rect.Height / 2);
            context.DrawRectangle(fill, border, rect, radius, radius);

            // 高光：顶部一条淡色线，让块面更像"有厚度"
            if (rect.Width > 10 && rect.Height > 14)
            {
                var gleam = new SolidColorBrush(Color.Parse(selected ? "#40FFFFFF" : "#33FFFFFF"));
                context.DrawRectangle(gleam, null, new Rect(rect.X + 3, rect.Y + 2, Math.Max(1, rect.Width - 6), 1.5), 1, 1);
            }

            // 右缘拖拽把手：短块时不画
            if (rect.Width > 26)
            {
                var grip = new SolidColorBrush(Color.Parse(selected ? "#66FFFFFF" : "#4DFFFFFF"));
                context.DrawRectangle(grip, null,
                    new Rect(rect.Right - 4, rect.Y + 4, 2, Math.Max(2, rect.Height - 8)), 1, 1);
            }

            // 歌词：居中，宽度不够时降字号，再不够就不画
            if (rect.Width < 14 || rect.Height < 12)
            {
                continue;
            }

            var label = isRest ? "—" : n.Lyric;
            FormattedText? text = null;
            foreach (var size in new[] { 11.0, 10.0, 9.0, 8.0 })
            {
                var candidate = GetText(label, size, selected ? NoteTextOnSelected : NoteText);
                if (candidate.Width <= rect.Width - 8 || size <= 8.0)
                {
                    text = candidate;
                    break;
                }
            }
            if (text is null)
            {
                continue;
            }

            using (context.PushClip(rect))
            {
                context.DrawText(text, new Point(
                    rect.X + (rect.Width - text.Width) / 2,
                    rect.Y + (rect.Height - text.Height) / 2));
            }
        }
    }


    private double TicksPerMs => Tempo / 60.0 * 480.0 / 1000.0;

    private double CurveX(PianoNote note, double xMs) =>
        _layout.TickToX(note.StartTick + xMs * TicksPerMs);

    private double CurveY(PianoNote note, double semitones) =>
        _layout.NoteToY(note.NoteNum) + _layout.RowHeight / 2 - semitones * _layout.RowHeight;

    private void DrawPitchCurves(DrawingContext context, double w, double h)
    {
        foreach (var note in Notes)
        {
            var curve = note.Curve;
            if (curve is null || curve.Points.Count < 2)
            {
                continue;
            }
            // 全零曲线（UTAU 给每个音符默认写的 PBS/PBW，PBY 全 0）没有音高变化，
            // 引擎会跳过它，这里也不画——否则每个音符上都横着一条绿线。
            var isSelected = ReferenceEquals(note, Selected);
            if (!curve.HasBend && !isSelected)
            {
                continue;
            }

            var noteLeft = _layout.TickToX(note.StartTick);
            var noteRight = _layout.TickToX(note.EndTick);
            if (noteRight < _layout.KeyboardWidth || noteLeft > w)
            {
                continue;
            }
            var top = _layout.NoteToY(note.NoteNum);
            var bottom = top + _layout.RowHeight;
            if (bottom < 0 || top > h)
            {
                continue;
            }

            // 按形状（s/r/j）采样成折线，跟引擎实际发声的曲线一致；
            // 只画音符范围内的部分——PBS 常是负值（起点在音符之前），
            // 不裁剪的话曲线会画到前一个音符上。
            var fromMs = 0.0;
            var toMs = note.LengthTicks / TicksPerMs;
            var startMs = Math.Max(fromMs, curve.Points[0].X);
            var endMs = Math.Min(toMs, curve.Points[^1].X);
            if (endMs <= startMs)
            {
                continue;
            }

            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                const int samples = 48;
                var firstX = CurveX(note, startMs);
                ctx.BeginFigure(new Point(firstX, CurveY(note, curve.YAt(startMs))), false);
                for (var i = 1; i <= samples; i++)
                {
                    var xMs = startMs + (endMs - startMs) * i / samples;
                    ctx.LineTo(new Point(CurveX(note, xMs), CurveY(note, curve.YAt(xMs))));
                }
                ctx.EndFigure(false);
            }

            using (context.PushClip(new Rect(noteLeft, 0, Math.Max(1, noteRight - noteLeft), h)))
            {
                context.DrawGeometry(null, CurvePen, geometry);
            }

            if (isSelected)
            {
                foreach (var p in curve.Points)
                {
                    // 超出音符范围的点不画（否则会落在相邻音符上，还拖不到）
                    if (p.X < fromMs || p.X > toMs)
                    {
                        continue;
                    }
                    var center = new Point(CurveX(note, p.X), CurveY(note, p.Y));
                    var brush = ReferenceEquals(p, _curvePoint) ? CurveHandleActive : CurveHandle;
                    context.DrawEllipse(brush, null, center, 4, 4);
                }
            }
        }
    }

    private void DrawKeyboard(DrawingContext context, double h)
    {
        var kw = _layout.KeyboardWidth;
        context.FillRectangle(new SolidColorBrush(Color.Parse("#F4F5F9")), new Rect(0, 0, kw, h));

        var topNote = _layout.TopNote;
        var rows = (int)Math.Ceiling((h + _layout.ScrollY) / _layout.RowHeight) + 1;
        for (var i = 0; i < rows; i++)
        {
            var note = topNote - i;
            if (note < 0 || note > 127)
            {
                continue;
            }
            var y = _layout.NoteToY(note);
            if (y > h)
            {
                break;
            }
            var black = IsBlackKey(note);
            // 白键铺满整列作为底，黑键是叠在上面的窄键
            context.FillRectangle(KeyboardWhite, new Rect(0, y, kw, _layout.RowHeight - 1));
            context.DrawLine(GridPen, new Point(0, y + _layout.RowHeight - 1), new Point(kw, y + _layout.RowHeight - 1));

            if (black)
            {
                // 黑键贴着卷帘一侧（右侧），像真实钢琴键盘
                var blackRect = new Rect(kw * 0.38, y, kw * 0.62, _layout.RowHeight - 1);
                context.DrawRectangle(KeyboardBlack, null, blackRect, 0, 0);
            }
            else
            {
                var ft = GetText(NoteName(note), 9, KeyLabel);
                context.DrawText(ft, new Point(kw - 8 - ft.Width, y + (_layout.RowHeight - ft.Height) / 2));
            }
        }
        context.DrawLine(BarPen, new Point(kw, 0), new Point(kw, h));
    }

    private FormattedText GetText(string text, double size = 11, IBrush? brush = null)
    {
        var key = $"{text}|{size}";
        if (_textCache.TryGetValue(key, out var cached))
        {
            return cached;
        }
        var ft = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter"),
            size,
            brush ?? NoteText);
        _textCache[key] = ft;
        return ft;
    }

    private static bool IsBlackKey(int note)
    {
        var n = ((note % 12) + 12) % 12;
        return n is 1 or 3 or 6 or 8 or 10;
    }

    private static string NoteName(int note)
    {
        string[] names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
        var n = ((note % 12) + 12) % 12;
        return $"{names[n]}{note / 12 - 1}";
    }

    // ------------------------------------------------------------------
    // 交互
    // ------------------------------------------------------------------


    /// <summary>用鼠标/手指新画出一个音符后触发。</summary>
    public event Action<PianoNote>? NoteCreated;

    /// <summary>音符内容发生变化（画/拖/改时值/擦除/撤销），宿主据此丢弃旧的渲染结果。</summary>
    public event Action? NotesChanged;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (e.ClickCount == 2)
        {
            var doublePos = e.GetPosition(this);
            var (doubleHit, _) = _layout.HitTest(Notes, doublePos.X, doublePos.Y);
            if (doubleHit is not null)
            {
                // 双击音符 = 创建/编辑它的音高曲线（PIT/PBS）。
                // 属性窗（歌词/音高/时值/力度）改由工具栏的「音符属性」按钮进入：
                // 早先双击先被属性窗截走，曲线创建分支永远到不了，
                // 用户双击音符只会弹出属性窗，看起来像"曲线画不出来"。
                OpenPitchCurve(doubleHit);
                e.Handled = true;
                return;
            }

            // 双击空白：落一个默认长度的音符就结束，不再接着进入"绘制"
            // （否则第一次按下的音符 + 第二次按下会连出两个）
            if (doublePos.X >= _layout.KeyboardWidth)
            {
                CreateNoteAt(doublePos, _layout.SnapTicks);
                e.Handled = true;
                return;
            }
        }
        var p = e.GetPosition(this);

        // 主指针（第一根手指 / 鼠标）按下时清掉所有残留的旧指针。
        // 系统可能在 OnPointerReleased 之前就收回指针（来电、分屏、手势被系统截走），
        // 残留条目会让后续的单指拖动被误判成「双指捏合」，
        // 结果绘制 / 移动 / 擦除全都变成平移卷帘。
        if (e.Pointer.IsPrimary)
        {
            _pointers.Clear();
            _mode = DragMode.None;
        }

        _pointers[e.Pointer.Id] = p;

        if (_pointers.Count == 2)
        {
            _mode = DragMode.Pinch;
            _pinchStartDistance = PinchDistance();
            _pinchMid = PinchMidpoint();
            _pinchStartPpt = _layout.PixelsPerTick;
            _pinchStartScrollX = _layout.ScrollX;
            _pinchStartScrollY = _layout.ScrollY;
            e.Pointer.Capture(this);
            return;
        }

        if (p.X < _layout.KeyboardWidth)
        {
            return; // 键盘区留给后续的试听
        }

        Focus();

        // 先判曲线点（选中音符才有把手）；超出音符范围的点不画也不给命中
        if (Selected?.Curve is { } selectedCurve)
        {
            var lengthMs = Selected.LengthTicks / TicksPerMs;
            foreach (var point in selectedCurve.Points)
            {
                if (point.X < 0 || point.X > lengthMs)
                {
                    continue;
                }
                var center = new Point(CurveX(Selected, point.X), CurveY(Selected, point.Y));
                if (Math.Abs(center.X - p.X) <= 8 && Math.Abs(center.Y - p.Y) <= 8)
                {
                    _curveNote = Selected;
                    _curvePoint = point;
                    _mode = DragMode.PitchPoint;
                    PushUndo();
                    e.Pointer.Capture(this);
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }
        }

        var (hit, resize) = _layout.HitTest(Notes, p.X, p.Y);
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (hit is null && shift)
        {
            _boxStart = p;
            _box = new Rect(p.X, p.Y, 0, 0);
            _mode = DragMode.BoxSelect;
            _selection.Clear();
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (hit is not null)
        {
            if (ctrl)
            {
                if (!_selection.Remove(hit))
                {
                    _selection.Add(hit);
                }
            }
            else if (!_selection.Contains(hit))
            {
                _selection.Clear();
                _selection.Add(hit);
            }
            Selected = _selection.LastOrDefault();
            _dragNote = hit;
            _mode = resize ? DragMode.Resize : DragMode.Move;
            _origStart = hit.StartTick;
            _origLength = hit.LengthTicks;
            _dragOrigin = p;
            CaptureDragOriginals();
            PushUndo();
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (_tool == EditTool.Eraser)
        {
            PushUndo();
            _selection.Clear();
            Selected = null;
            _mode = DragMode.Erase;
            EraseAt(p);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (_tool == EditTool.Select)
        {
            _boxStart = p;
            _box = new Rect(p.X, p.Y, 0, 0);
            _mode = DragMode.BoxSelect;
            _selection.Clear();
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        // 画笔：在空白处按下就开始"画"音符，拖动决定长度与音高
        BeginDrawNote(p);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    /// <summary>擦除落在坐标下的音符。</summary>
    private void EraseAt(Point p)
    {
        var (hit, _) = _layout.HitTest(Notes, p.X, p.Y);
        if (hit is null || Notes is not List<PianoNote> list)
        {
            return;
        }
        list.Remove(hit);
        _selection.Remove(hit);
        InvalidateVisual();
    }

    /// <summary>开始绘制：按下时创建一个音符（供指针事件与测试复用）。</summary>
    internal PianoNote BeginDrawNote(Point p)
    {
        var created = CreateNoteAt(p, _layout.SnapTicks, select: false);
        _created = created;
        _dragNote = created;
        _mode = DragMode.Create;
        _origStart = created.StartTick;
        _dragOrigin = p;
        InvalidateVisual();
        return created;
    }

    /// <summary>拖动中：按当前坐标更新起点/长度/音高（支持向左画）。</summary>
    internal void UpdateDrawNote(Point p)
    {
        if (_created is null)
        {
            return;
        }
        var current = _layout.Snap(_layout.XToTick(p.X));
        var start = Math.Max(0, Math.Min(_origStart, current));
        var end = Math.Max(_origStart, current);
        _created.StartTick = start;
        _created.LengthTicks = Math.Max(_layout.SnapTicks, end - start);
        _created.NoteNum = Math.Clamp(_layout.YToNote(p.Y), 0, 127);
        InvalidateVisual();
    }

    /// <summary>松开：保证最小长度、选中并通知宿主。</summary>
    internal PianoNote? FinishDrawNote()
    {
        if (_created is null)
        {
            return null;
        }
        if (_created.LengthTicks < _layout.SnapTicks)
        {
            _created.LengthTicks = _layout.SnapTicks;
        }
        ResolveOverlaps();
        _selection.Clear();
        _selection.Add(_created);
        Selected = _created;
        NoteCreated?.Invoke(_created);
        InvalidateVisual();
        return _created;
    }

    /// <summary>测试辅助：模拟一次「按下—拖动—松开」移动音符。</summary>
    public void SimulateDragNote(double fromX, double fromY, double toX, double toY)
    {
        var (hit, _) = _layout.HitTest(Notes, fromX, fromY);
        if (hit is null)
        {
            return;
        }
        _dragNote = hit;
        _mode = DragMode.Move;
        _dragOrigin = new Point(fromX, fromY);
        _dragOriginals.Clear();
        _dragOriginals.Add((hit, hit.StartTick, hit.NoteNum));
        PushUndo();

        var p = new Point(toX, toY);
        var deltaTicks = (long)((p.X - _dragOrigin.X) / _layout.PixelsPerTick);
        var deltaNote = _layout.YToNote(p.Y) - _layout.YToNote(_dragOrigin.Y);
        foreach (var (note, start, num) in _dragOriginals)
        {
            note.StartTick = Math.Max(0, _layout.Snap(start + deltaTicks));
            note.NoteNum = Math.Clamp(num + deltaNote, 0, 127);
        }
        ResolveOverlaps();
        _mode = DragMode.None;
        _dragNote = null;
        _dragOriginals.Clear();
        InvalidateVisual();
        NotesChanged?.Invoke();
    }

    /// <summary>测试辅助：模拟从音符右半部分向左拖动（应缩短时值而不是移动音符）。</summary>
    public void SimulateDragLeftFromBody(double fromX, double fromY, double toX, double toY)
    {
        var (hit, _) = _layout.HitTest(Notes, fromX, fromY);
        if (hit is null)
        {
            return;
        }
        var beforeStart = hit.StartTick;
        _dragNote = hit;
        _mode = DragMode.Move;
        _dragOrigin = new Point(fromX, fromY);
        _dragOriginals.Clear();
        _dragOriginals.Add((hit, hit.StartTick, hit.NoteNum));
        PushUndo();

        // 与 OnPointerMoved 的 Move 分支同一套判断：向左且起点在右半部分 → 转 Resize
        var p = new Point(toX, toY);
        if (p.X < _dragOrigin.X)
        {
            var centerX = (_layout.TickToX(hit.StartTick) + _layout.TickToX(hit.EndTick)) / 2;
            if (_dragOrigin.X >= centerX)
            {
                _mode = DragMode.Resize;
                hit.LengthTicks = Math.Max(
                    _layout.SnapTicks, _layout.Snap(_layout.XToTick(p.X)) - hit.StartTick);
            }
        }
        ResolveOverlaps();
        _mode = DragMode.None;
        _dragNote = null;
        _dragOriginals.Clear();
        InvalidateVisual();
        NotesChanged?.Invoke();
    }

    /// <summary>测试辅助：模拟橡皮擦在指定坐标擦除。</summary>
    public void SimulateEraseAt(double x, double y)
    {
        _mode = DragMode.Erase;
        EraseAt(new Point(x, y));
        ResolveOverlaps();
        _mode = DragMode.None;
        InvalidateVisual();
        NotesChanged?.Invoke();
    }

    /// <summary>
    /// 为音符创建/选中音高曲线：没有就生成一条平直的两点曲线（起点到终点），
    /// 有就只是选中它。双击音符和工具栏「音高曲线」按钮都走这里。
    /// </summary>
    public void OpenPitchCurve(PianoNote note)
    {
        if (note.Curve is null || note.Curve.Points.Count < 2)
        {
            PushUndo();
            var lengthMs = note.LengthTicks / TicksPerMs;
            var curve = new PitchCurve();
            curve.Points.Add(new PitchPoint { X = 0, Y = 0 });
            curve.Points.Add(new PitchPoint { X = lengthMs, Y = 0 });
            note.Curve = curve;
        }
        _selection.Clear();
        _selection.Add(note);
        Selected = note;
        InvalidateVisual();
        NotesChanged?.Invoke();
    }

    /// <summary>测试辅助：模拟一次"按下—拖动—松开"的绘制，返回新建音符。</summary>
    public PianoNote SimulateDrawNote(double fromX, double fromY, double toX, double toY)
    {
        BeginDrawNote(new Point(fromX, fromY));
        UpdateDrawNote(new Point(toX, toY));
        return FinishDrawNote()!;
    }

    /// <summary>测试辅助：把 tick 换算成画布 X。</summary>
    public double TickToXForTest(long tick) => _layout.TickToX(tick);

    /// <summary>测试辅助：当前横向滚动量。</summary>
    public double ScrollXForTest => _layout.ScrollX;

    /// <summary>测试辅助：设置横向滚动量。</summary>
    public void SetScrollXForTest(double x) { _layout.ScrollX = x; InvalidateVisual(); }

    /// <summary>测试辅助：把音符号换算成画布 Y。</summary>
    public double NoteToYForTest(int noteNum) => _layout.NoteToY(noteNum);

    /// <summary>在指定位置创建音符（歌词沿用上一个音符，没有就用 "a"）。</summary>
    private PianoNote CreateNoteAt(Point p, long lengthTicks, bool select = true)
    {
        PushUndo();
        var start = Math.Max(0, _layout.Snap(_layout.XToTick(p.X)));
        var created = new PianoNote
        {
            Id = _nextId++,
            StartTick = start,
            LengthTicks = Math.Max(_layout.SnapTicks, lengthTicks),
            NoteNum = Math.Clamp(_layout.YToNote(p.Y), 0, 127),
            Lyric = LastLyric(),
        };
        if (Notes is List<PianoNote> list)
        {
            list.Add(created);
        }
        if (select)
        {
            _selection.Clear();
            _selection.Add(created);
            Selected = created;
        }
        return created;
    }

    /// <summary>取时间上最后一个非休止音符的歌词，新建音符默认沿用它（同 PaintVoice）。</summary>
    private string LastLyric()
    {
        var last = Notes
            .Where(n => !string.IsNullOrWhiteSpace(n.Lyric) && n.Lyric is not ("R" or "r"))
            .OrderBy(n => n.StartTick)
            .LastOrDefault();
        return last?.Lyric ?? "a";
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_pointers.ContainsKey(e.Pointer.Id))
        {
            return;
        }
        var p = e.GetPosition(this);
        _pointers[e.Pointer.Id] = p;

        switch (_mode)
        {
            case DragMode.Pinch when _pointers.Count >= 2:
            {
                var distance = PinchDistance();
                if (_pinchStartDistance > 1)
                {
                    var factor = distance / _pinchStartDistance;
                    _layout.PixelsPerTick = Math.Clamp(_pinchStartPpt * factor, 0.02, 4.0);
                }
                // 双指同时平移：跟随两指中点位移
                var mid = PinchMidpoint();
                _layout.ScrollX = Math.Max(0, _pinchStartScrollX - (mid.X - _pinchMid.X));
                _layout.ScrollY = Math.Max(0, _pinchStartScrollY - (mid.Y - _pinchMid.Y));
                InvalidateVisual();
                break;
            }
            case DragMode.PitchPoint when _curveNote is not null && _curvePoint is not null:
            {
                var centerY = _layout.NoteToY(_curveNote.NoteNum) + _layout.RowHeight / 2;
                var semitones = (centerY - p.Y) / _layout.RowHeight;
                _curvePoint.Y = Math.Clamp(Math.Round(semitones * 2) / 2, -24, 24);

                // 水平方向也跟随（之前只能上下拖，点位置固定死）。
                // 夹在音符范围内，并保证不越过相邻点，避免出现负段宽。
                var ms = (_layout.XToTick(p.X) - _curveNote.StartTick) / TicksPerMs;
                var lengthMs = _curveNote.LengthTicks / TicksPerMs;
                var points = _curveNote.Curve!.Points;
                var index = points.IndexOf(_curvePoint);
                var lower = index > 0 ? points[index - 1].X + 1 : 0;
                var upper = index >= 0 && index < points.Count - 1 ? points[index + 1].X - 1 : lengthMs;
                _curvePoint.X = Math.Clamp(Math.Round(ms), Math.Min(lower, upper), Math.Max(lower, upper));
                InvalidateVisual();
                break;
            }
            case DragMode.BoxSelect:
            {
                var x = Math.Min(_boxStart.X, p.X);
                var y = Math.Min(_boxStart.Y, p.Y);
                _box = new Rect(x, y, Math.Abs(p.X - _boxStart.X), Math.Abs(p.Y - _boxStart.Y));
                _selection.Clear();
                foreach (var n in Notes)
                {
                    var nr = new Rect(
                        _layout.TickToX(n.StartTick),
                        _layout.NoteToY(n.NoteNum),
                        Math.Max(2, _layout.TickToX(n.EndTick) - _layout.TickToX(n.StartTick)),
                        _layout.RowHeight);
                    if (_box.Intersects(nr))
                    {
                        _selection.Add(n);
                    }
                }
                Selected = _selection.LastOrDefault();
                InvalidateVisual();
                break;
            }
            case DragMode.Move when _dragNote is not null:
            {
                // 向左拖动 = 删除时值（缩短），不是平移音符。
                // 手机上右边缘的感应区很窄，用户往左拖时常常按在音符本体上，
                // 以前这会变成「整个音符左移」。现在从右半部分往左拖直接转为改时值。
                if (p.X < _dragOrigin.X)
                {
                    var centerX = (_layout.TickToX(_dragNote.StartTick)
                                   + _layout.TickToX(_dragNote.EndTick)) / 2;
                    if (_dragOrigin.X >= centerX)
                    {
                        _mode = DragMode.Resize;
                        _dragNote.LengthTicks = Math.Max(
                            _layout.SnapTicks, _layout.Snap(_layout.XToTick(p.X)) - _dragNote.StartTick);
                        InvalidateVisual();
                        break;
                    }
                }
                var deltaTicks = (long)((p.X - _dragOrigin.X) / _layout.PixelsPerTick);
                var deltaNote = _layout.YToNote(p.Y) - _layout.YToNote(_dragOrigin.Y);
                foreach (var (note, start, num) in _dragOriginals)
                {
                    note.StartTick = Math.Max(0, _layout.Snap(start + deltaTicks));
                    note.NoteNum = Math.Clamp(num + deltaNote, 0, 127);
                }
                InvalidateVisual();
                break;
            }
            case DragMode.Resize when _dragNote is not null:
            {
                var end = _layout.Snap(_layout.XToTick(p.X));
                _dragNote.LengthTicks = Math.Max(_layout.SnapTicks, end - _dragNote.StartTick);
                InvalidateVisual();
                break;
            }
            case DragMode.Create when _created is not null:
            {
                UpdateDrawNote(p);
                break;
            }
            case DragMode.Erase:
            {
                EraseAt(p);
                break;
            }
            // 注：以前这里有个「DragMode.None 单指空白拖动 = 平移」的分支，
            // 但画笔在空白处按下就是画音符、选择是框选、橡皮是擦除，
            // 只要模式没设上（或指针状态残留），任何拖动都会变成平移卷帘。
            // 平移现在只走双指（DragMode.Pinch），单指拖动只做编辑。
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _pointers.Remove(e.Pointer.Id);
        if (_mode == DragMode.Create)
        {
            FinishDrawNote();
        }
        var edited = _mode is DragMode.Create or DragMode.Move or DragMode.Resize
            or DragMode.PitchPoint or DragMode.Erase;
        if (edited)
        {
            ResolveOverlaps();
        }
        _mode = DragMode.None;
        _dragNote = null;
        _created = null;
        _dragOriginals.Clear();
        _curveNote = null;
        _curvePoint = null;
        InvalidateVisual();
        if (edited)
        {
            NotesChanged?.Invoke();
        }
        e.Handled = true;
    }

    /// <summary>
    /// 同一时刻只允许一个音符：把时间上重叠的音符截断。
    /// 编辑器里拖动很容易把两个音符叠在一起，引擎的混音是直接相加，
    /// 重叠处会出现两个音同时唱（双重唱）。这里按起点排序，
    /// 后一个的起点若早于前一个的终点，就把前一个截到下一个起点。
    /// </summary>
    internal void ResolveOverlaps()
    {
        if (Notes is not List<PianoNote> list || list.Count < 2)
        {
            return;
        }

        // 起点相同时新建的（Id 大）优先：它覆盖旧的。
        list.Sort((a, b) => a.StartTick != b.StartTick
            ? a.StartTick.CompareTo(b.StartTick)
            : b.Id.CompareTo(a.Id));

        var kept = new List<PianoNote>(list.Count);
        foreach (var n in list)
        {
            if (kept.Count > 0)
            {
                var prev = kept[^1];
                if (n.StartTick == prev.StartTick)
                {
                    // 完全被更新的音符盖住：丢掉旧的
                    _selection.Remove(n);
                    if (ReferenceEquals(Selected, n))
                    {
                        Selected = null;
                    }
                    continue;
                }
                if (n.StartTick < prev.StartTick + prev.LengthTicks)
                {
                    prev.LengthTicks = Math.Max(1, n.StartTick - prev.StartTick);
                }
            }
            kept.Add(n);
        }

        if (kept.Count != list.Count)
        {
            list.Clear();
            list.AddRange(kept);
        }
        else
        {
            // 顺序可能变了，写回排序后的结果
            list.Clear();
            list.AddRange(kept);
        }
    }

    /// <summary>
    /// 指针被系统收回（来电、分屏、手势截走）时不会再来 OnPointerReleased。
    /// 这里必须清干净，否则 _pointers 残留会让后续拖动误判成双指捏合。
    /// </summary>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        var wasEditing = _mode is DragMode.Create or DragMode.Move or DragMode.Resize
            or DragMode.PitchPoint or DragMode.Erase;
        if (_mode == DragMode.Create)
        {
            FinishDrawNote();
        }
        if (wasEditing)
        {
            ResolveOverlaps();
        }
        _pointers.Clear();
        _mode = DragMode.None;
        _dragNote = null;
        _created = null;
        _dragOriginals.Clear();
        _curveNote = null;
        _curvePoint = null;
        InvalidateVisual();
        if (wasEditing)
        {
            NotesChanged?.Invoke();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var p = e.GetPosition(this);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            var factor = e.Delta.Y > 0 ? 1.15 : 1 / 1.15;
            _layout.ZoomAt(p.X, factor);
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            _layout.ScrollX = Math.Max(0, _layout.ScrollX - e.Delta.Y * 40);
        }
        else
        {
            _layout.ScrollY = Math.Max(0, _layout.ScrollY - e.Delta.Y * 48);
        }
        InvalidateVisual();
        e.Handled = true;
    }

    /// <summary>选中指定音符（调试 / 截图用）。</summary>
    public void SelectNote(PianoNote note)
    {
        _selection.Clear();
        _selection.Add(note);
        Selected = note;
        InvalidateVisual();
    }

    // ---- 供触屏工具栏调用：键盘快捷键之外的可达入口 ----

    /// <summary>撤销一步（等同 Ctrl+Z）。</summary>
    public void UndoForUi()
    {
        Undo();
        InvalidateVisual();
    }

    /// <summary>重做一步（等同 Ctrl+Y）。</summary>
    public void RedoForUi()
    {
        Redo();
        InvalidateVisual();
    }

    /// <summary>删除选中的音符（等同 Delete）。</summary>
    public void DeleteSelectionForUi() => DeleteSelection();

    /// <summary>把选中音符复制到内部剪贴板（等同 Ctrl+C）。</summary>
    public void CopyForUi()
    {
        _clipboard = _selection.Select(n => n.Clone()).ToList();
    }

    /// <summary>粘贴剪贴板内容（等同 Ctrl+V）。</summary>
    public void PasteForUi() => Paste();

    /// <summary>
    /// 清空撤销 / 重做栈。打开新工程、新建工程、切换音源后必须调用：
    /// 否则在新工程里按撤销会「恢复」出上一个工程的音符。
    /// </summary>
    public void ClearHistory()
    {
        _undo.Clear();
        _redo.Clear();
        _selection.Clear();
        Selected = null;
        _clipboard.Clear();
    }

    /// <summary>当前是否有可撤销 / 可重做的步骤（工具栏据此启用按钮）。</summary>
    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>选中的音符数量。</summary>
    public int SelectionCount => _selection.Count;

    /// <summary>把播放头移到指定 tick（用于调试与截图）。</summary>
    public void Seek(long tick)
    {
        PlayheadTick = Math.Max(0, tick);
        InvalidateVisual();
    }

    /// <summary>开始 / 暂停预览（目前只有播放头，音频输出在 Phase 2.4）。</summary>
    public void TogglePlayback()
    {
        if (_timer.IsEnabled)
        {
            _timer.Stop();
            InvalidateVisual();
            return;
        }
        var end = Notes.Count == 0 ? 0 : Notes.Max(n => n.EndTick);
        if (end <= 0 || PlayheadTick >= end)
        {
            PlayheadTick = 0;
        }
        _lastTick = DateTime.UtcNow;
        _timer.Start();
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        var ms = (now - _lastTick).TotalMilliseconds;
        _lastTick = now;
        PlayheadTick += (long)PianoRollLayout.TicksForMs(ms, Tempo);
        var end = Notes.Count == 0 ? 0 : Notes.Max(n => n.EndTick);
        if (PlayheadTick >= end)
        {
            PlayheadTick = end;
            _timer.Stop();
        }
        // 播放头跑出视口时自动跟随
        var px = _layout.TickToX(PlayheadTick);
        if (px > _layout.ViewWidth - 40)
        {
            _layout.ScrollX = Math.Max(0, PlayheadTick * _layout.PixelsPerTick - _layout.ViewWidth * 0.4);
        }
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (e.Key == Key.Space)
        {
            TogglePlayback();
            e.Handled = true;
            return;
        }
        if (e.Key is Key.Delete or Key.Back)
        {
            DeleteSelection();
        }
        else if (ctrl && e.Key == Key.A)
        {
            _selection.Clear();
            _selection.AddRange(Notes);
            Selected = _selection.LastOrDefault();
            InvalidateVisual();
        }
        else if (ctrl && e.Key == Key.C)
        {
            _clipboard = _selection.Select(n => n.Clone()).ToList();
        }
        else if (ctrl && e.Key == Key.V)
        {
            Paste();
        }
        else if (ctrl && e.Key == Key.Z)
        {
            Undo();
        }
        else if (ctrl && e.Key == Key.Y)
        {
            Redo();
        }
        else if (e.Key == Key.Escape)
        {
            _selection.Clear();
            Selected = null;
            InvalidateVisual();
        }
        else
        {
            base.OnKeyDown(e);
            return;
        }
        e.Handled = true;
    }

    private void DeleteSelection()
    {
        if (_selection.Count == 0 || Notes is not List<PianoNote> list)
        {
            return;
        }
        PushUndo();
        foreach (var n in _selection.ToList())
        {
            list.Remove(n);
        }
        _selection.Clear();
        Selected = null;
        InvalidateVisual();
        NotesChanged?.Invoke();
    }

    private void Paste()
    {
        if (_clipboard.Count == 0 || Notes is not List<PianoNote> list)
        {
            return;
        }
        PushUndo();
        var offset = 480L;
        _selection.Clear();
        foreach (var c in _clipboard)
        {
            var n = c.Clone();
            n.Id = _nextId++;
            n.StartTick += offset;
            list.Add(n);
            _selection.Add(n);
        }
        _clipboard = _selection.Select(n => n.Clone()).ToList();
        Selected = _selection.LastOrDefault();
        // 粘贴出来的音符可能和已有音符重叠——同样要保证同一时刻只有一个音在唱
        ResolveOverlaps();
        NotesChanged?.Invoke();
        InvalidateVisual();
    }

    private void CaptureDragOriginals()
    {
        _dragOriginals.Clear();
        foreach (var n in _selection)
        {
            _dragOriginals.Add((n, n.StartTick, n.NoteNum));
        }
    }

    private Snapshot Capture() => new(
        Notes.Select(n => n.Clone()).ToList(),
        _selection.Select(n => n.Id).ToList());

    private void PushUndo()
    {
        _undo.Push(Capture());
        _redo.Clear();
    }

    private void Undo()
    {
        if (_undo.Count == 0)
        {
            return;
        }
        _redo.Push(Capture());
        Restore(_undo.Pop());
    }

    private void Redo()
    {
        if (_redo.Count == 0)
        {
            return;
        }
        _undo.Push(Capture());
        Restore(_redo.Pop());
    }

    private void Restore(Snapshot snapshot)
    {
        if (Notes is not List<PianoNote> list)
        {
            return;
        }
        list.Clear();
        list.AddRange(snapshot.Notes.Select(n => n.Clone()));
        _selection.Clear();
        foreach (var id in snapshot.SelectedIds)
        {
            var match = list.FirstOrDefault(n => n.Id == id);
            if (match is not null)
            {
                _selection.Add(match);
            }
        }
        Selected = _selection.LastOrDefault();
        InvalidateVisual();
        NotesChanged?.Invoke();
    }

    private Point PinchMidpoint()
    {
        if (_pointers.Count < 2)
        {
            return default;
        }
        var pts = _pointers.Values.Take(2).ToArray();
        return new Point((pts[0].X + pts[1].X) / 2, (pts[0].Y + pts[1].Y) / 2);
    }

    private double PinchDistance()
    {
        if (_pointers.Count < 2)
        {
            return 0;
        }
        var pts = _pointers.Values.Take(2).ToArray();
        return Math.Sqrt(Math.Pow(pts[1].X - pts[0].X, 2) + Math.Pow(pts[1].Y - pts[0].Y, 2));
    }
}
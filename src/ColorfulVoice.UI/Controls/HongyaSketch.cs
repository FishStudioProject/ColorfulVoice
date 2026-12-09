using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ColorfulVoice.Controls;

/// <summary>线稿中的一条矢量形状：SVG path 数据 + 颜色类别 + 变换矩阵。</summary>
internal readonly record struct HongyaShape(
    string Data,
    bool Light,
    bool EvenOdd,
    float M11, float M12, float M21, float M22, float M31, float M32);

/// <summary>
/// 「洪崖洞」插画（0.1.0 Preview 的代号 Hongya）。
///
/// 矢量图形由用户提供的 SVG 转换而来（见 <c>tools/svg_to_cs.py</c> 与 <see cref="HongyaArtData"/>），
/// 在运行时解析成 <see cref="Geometry"/> 并按控件尺寸等比缩放绘制，
/// 不依赖任何位图资源，任意分辨率下都保持锐利。
///
/// 原图是白底黑线；海报卡是深色底，因此配色按亮度反相：
/// 深色线（原黑）画成浅灰，亮色块（原白高光）画成卡片底色。
/// </summary>
public sealed class HongyaSketch : Control
{
    private static readonly IBrush InkBrush = new SolidColorBrush(Color.Parse("#E6E6EE"));
    private static readonly IBrush PaperBrush = new SolidColorBrush(Color.Parse("#0A0A0C"));

    private static Geometry[]? _ink;
    private static Geometry[]? _paper;

    public HongyaSketch()
    {
        IsHitTestVisible = false;
    }

    /// <summary>整体不透明度，用于把插画压暗成背景。</summary>
    public static readonly StyledProperty<double> ArtOpacityProperty =
        AvaloniaProperty.Register<HongyaSketch, double>(nameof(ArtOpacity), 1.0);

    public double ArtOpacity
    {
        get => GetValue(ArtOpacityProperty);
        set => SetValue(ArtOpacityProperty, value);
    }

    /// <summary>底部渐隐高度占控件高度的比例（0 = 不渐隐）。</summary>
    public static readonly StyledProperty<double> FadeBottomProperty =
        AvaloniaProperty.Register<HongyaSketch, double>(nameof(FadeBottom), 0.0);

    public double FadeBottom
    {
        get => GetValue(FadeBottomProperty);
        set => SetValue(FadeBottomProperty, value);
    }

    /// <summary>左侧渐隐宽度占控件宽度的比例（0 = 不渐隐），让插画左缘融进卡片底色。</summary>
    public static readonly StyledProperty<double> FadeLeftProperty =
        AvaloniaProperty.Register<HongyaSketch, double>(nameof(FadeLeft), 0.0);

    public double FadeLeft
    {
        get => GetValue(FadeLeftProperty);
        set => SetValue(FadeLeftProperty, value);
    }

    private static void EnsureGeometries()
    {
        if (_ink is not null)
        {
            return;
        }

        var ink = new System.Collections.Generic.List<Geometry>();
        var paper = new System.Collections.Generic.List<Geometry>();
        foreach (var s in HongyaArtData.Shapes)
        {
            PathGeometry g;
            try
            {
                g = PathGeometry.Parse(s.Data);
            }
            catch (Exception)
            {
                // 单条路径解析失败不应让整幅画消失
                continue;
            }

            if (s.EvenOdd)
            {
                g.FillRule = FillRule.EvenOdd;
            }

            var m = new Matrix(s.M11, s.M12, s.M21, s.M22, s.M31, s.M32);
            if (!m.IsIdentity)
            {
                g.Transform = new MatrixTransform(m);
            }

            (s.Light ? paper : ink).Add(g);
        }

        _paper = paper.ToArray();
        _ink = ink.ToArray();
    }

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 8 || h < 8)
        {
            return;
        }

        EnsureGeometries();

        // preserveAspectRatio="xMidYMid meet"：等比缩放并居中。
        // 原 SVG 的 800x500 画布四周留白很大，这里改用内容包围盒，
        // 否则插画只占控件中间的一条，看起来像被缩小了。
        var scale = Math.Min(w / HongyaArtData.ViewWidth, h / HongyaArtData.ViewHeight);
        var dx = (w - HongyaArtData.ViewWidth * scale) / 2 - HongyaArtData.CropLeft * scale;
        var dy = (h - HongyaArtData.ViewHeight * scale) / 2 - HongyaArtData.CropTop * scale;

        using (ctx.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(dx, dy)))
        {
            var opacity = Math.Clamp(ArtOpacity, 0, 1);
            using (ctx.PushOpacity(opacity))
            {
                foreach (var g in _paper!)
                {
                    ctx.DrawGeometry(PaperBrush, null, g);
                }

                foreach (var g in _ink!)
                {
                    ctx.DrawGeometry(InkBrush, null, g);
                }
            }
        }

        if (FadeBottom > 0)
        {
            var fadeHeight = h * Math.Clamp(FadeBottom, 0, 1);
            var brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0, 10, 10, 12), 0),
                    new GradientStop(Color.FromArgb(255, 10, 10, 12), 1),
                },
            };
            ctx.FillRectangle(brush, new Rect(0, h - fadeHeight, w, fadeHeight));
        }

        // 左缘渐隐：插画贴着卡片左半边时，让线条平滑融进黑底，不留一条硬边
        if (FadeLeft > 0)
        {
            var fadeWidth = w * Math.Clamp(FadeLeft, 0, 1);
            var brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(255, 10, 10, 12), 0),
                    new GradientStop(Color.FromArgb(0, 10, 10, 12), 1),
                },
            };
            ctx.FillRectangle(brush, new Rect(0, 0, fadeWidth, h));
        }
    }
}

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ColorfulVoice.Controls;

/// <summary>
/// 「洪崖洞」线稿插画（0.1.0 Preview 的代号 Hongya）。
///
/// 纯代码绘制，不依赖任何图片资源：用固定种子的伪随机生成一组层叠的吊脚楼，
/// 每栋楼画起翘的飞檐、错落的挑台、栏杆与灯笼，按"越靠下越大越密"的透视叠起来，
/// 最后压一层黑色渐变让底部融进背景。
///
/// 刻意保留手绘感：轮廓轻微倾斜、楼层高度不均匀、线条不完全闭合，
/// 避免画成规整的表格网格。固定种子保证每次渲染完全一致（截图可回归）。
/// </summary>
public sealed class HongyaSketch : Control
{
    private static readonly IBrush LineBrush = new SolidColorBrush(Color.Parse("#E4E4EC"));
    private static readonly IBrush MidBrush = new SolidColorBrush(Color.Parse("#A8A8B8"));
    private static readonly IBrush FaintBrush = new SolidColorBrush(Color.Parse("#6A6A78"));

    public HongyaSketch()
    {
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 40 || h < 40)
        {
            return;
        }

        var rng = new Rng(0x486F6E67); // "Hong"

        // 从下往上叠：底层大而密，越往上越小，形成贴崖而建的感觉
        const int Layers = 7;
        for (var layer = Layers - 1; layer >= 0; layer--)
        {
            var t = layer / (double)(Layers - 1);       // 0 = 最底，1 = 最顶
            // 基线略低于画布底：底部被渐隐吃掉，不会出现一条平直的硬边
            var baseY = h * (0.94 - t * 0.46);
            var scale = 1.0 - t * 0.52;
            var leftMargin = w * (0.10 + t * 0.10);
            var rightLimit = w * (0.99 - t * 0.02);

            var x = leftMargin;
            while (x < rightLimit)
            {
                var bw = (0.10 + rng.NextDouble() * 0.17) * w * scale;
                // 楼高与宽度解耦，产生错落感
                // 楼高差异拉大：有的两层、有的六七层，才有洪崖洞那种参差
                var bh = (0.06 + Math.Pow(rng.NextDouble(), 1.6) * 0.30) * h * scale;
                if (x + bw > w)
                {
                    break;
                }
                DrawBuilding(ctx, x, baseY, bw, bh, scale, rng, layer, h);
                // 楼间距不均匀，偶尔贴得很近
                x += bw * (0.95 + rng.NextDouble() * 0.35);
            }
        }

        // 右缘渐隐：线稿铺到画面外，用渐变把边缘吃掉，避免出现硬切边
        var rightFade = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.62, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 10, 10, 12), 0),
                new GradientStop(Color.FromArgb(120, 10, 10, 12), 0.55),
                new GradientStop(Color.FromArgb(255, 10, 10, 12), 1),
            },
        };
        ctx.FillRectangle(rightFade, new Rect(0, 0, w, h));

        // 底部渐隐，让密集的线稿自然沉进背景
        var fade = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 10, 10, 12), 0),
                new GradientStop(Color.FromArgb(0, 10, 10, 12), 0.55),
                new GradientStop(Color.FromArgb(120, 10, 10, 12), 0.78),
                new GradientStop(Color.FromArgb(255, 10, 10, 12), 0.95),
                new GradientStop(Color.FromArgb(255, 10, 10, 12), 1),
            },
        };
        ctx.FillRectangle(fade, new Rect(0, 0, w, h));
    }

    private static void DrawBuilding(DrawingContext ctx, double x, double baseY, double w, double h,
        double scale, Rng rng, int layer, double canvasH)
    {
        // 远景（高层）线条更淡，形成纵深
        var line = layer >= 4 ? FaintBrush : layer >= 2 ? MidBrush : LineBrush;
        var pen = new Pen(line, layer >= 4 ? 0.7 : layer >= 2 ? 0.9 : 1.15);

        // 轻微倾斜：手绘的楼不是笔直矩形
        var skew = (rng.NextDouble() - 0.5) * w * 0.06;
        var top = baseY - h;

        // 主体轮廓（左右边各自带倾斜，形成梯形）
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(x + skew, top), false);
            g.LineTo(new Point(x + w, top - skew * 0.6));
            g.LineTo(new Point(x + w - skew * 0.5, baseY));
            g.LineTo(new Point(x, baseY));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(null, pen, geo);

        // 挑台：层高不均匀，偶尔有突出的阳台
        var floors = Math.Max(2, (int)(h / (13 * scale + 8)));
        var y = top;
        for (var i = 0; i < floors; i++)
        {
            var floorH = h / floors * (0.7 + rng.NextDouble() * 0.7);
            var y1 = Math.Min(baseY, y + floorH);
            if (y1 - y < 6)
            {
                y = y1;
                continue;
            }

            // 楼层分隔线：只有部分楼层画，且只画一段，避免整齐横线造成表格感
            if (rng.NextDouble() > 0.42)
            {
                var a = 0.05 + rng.NextDouble() * 0.45;
                var b = a + 0.2 + rng.NextDouble() * 0.4;
                ctx.DrawLine(pen, new Point(x + w * a, y1), new Point(x + Math.Min(1.0, b) * w, y1));
            }

            // 挑台：向外伸出一小段，只在部分楼层
            if (rng.NextDouble() > 0.45)
            {
                var over = w * (0.04 + rng.NextDouble() * 0.08);
                var oy = y1 - Math.Min(5, floorH * 0.2);
                ctx.DrawLine(pen, new Point(x - over, oy), new Point(x + w + over * 0.6, oy));
                // 栏杆立柱
                var posts = Math.Max(2, (int)(w / (9 * scale + 5)));
                for (var p = 1; p < posts; p++)
                {
                    var px = x - over + (w + over * 1.6) * p / posts;
                    ctx.DrawLine(new Pen(line, 0.6), new Point(px, oy), new Point(px, y1));
                }
            }

            // 窗：一两个，大小不一，不是整齐排布
            var wins = 1 + (int)(rng.NextDouble() * 2.4);
            for (var k = 0; k < wins; k++)
            {
                var ww = w * (0.16 + rng.NextDouble() * 0.22);
                var wx = x + w * (0.10 + rng.NextDouble() * 0.62);
                var wy = y + (y1 - y) * (0.22 + rng.NextDouble() * 0.18);
                var wh = (y1 - y) * (0.30 + rng.NextDouble() * 0.22);
                if (ww < 2.5 || wh < 2.5 || wx + ww > x + w - 1)
                {
                    continue;
                }
                ctx.DrawRectangle(null, new Pen(line, 0.75), new Rect(wx, wy, ww, wh));
                if (ww > 9 && rng.NextDouble() > 0.4)
                {
                    ctx.DrawLine(new Pen(line, 0.55),
                        new Point(wx + ww / 2, wy), new Point(wx + ww / 2, wy + wh));
                }
            }

            y = y1;
            if (y >= baseY - 4)
            {
                break;
            }
        }

        // 屋顶：多段飞檐（中式屋面不是单弧线，有正脊与两坡）
        DrawRoof(ctx, x, top, w, scale, rng, pen);

        // 屋檐下的灯笼（洪崖洞的标志性细节）
        if (layer <= 3 && rng.NextDouble() > 0.35)
        {
            var count = 1 + (int)(rng.NextDouble() * 3);
            for (var l = 0; l < count; l++)
            {
                var lx = x + w * (0.2 + 0.6 * l / Math.Max(1, count - 1));
                var ly = top + 5 * scale + 4;
                var r = Math.Max(1.4, 2.2 * scale);
                ctx.DrawEllipse(null, new Pen(line, 0.8), new Point(lx, ly), r, r * 1.25);
                ctx.DrawLine(new Pen(line, 0.5), new Point(lx, top), new Point(lx, ly - r * 1.25));
            }
        }

        // 吊脚：底层才有，向下延伸到画布底部
        if (layer <= 1)
        {
            var stiltPen = new Pen(FaintBrush, 0.7);
            var stilts = Math.Max(2, (int)(w / (13 * scale + 8)));
            var footY = Math.Min(canvasH, baseY + h * 0.18);
            for (var s = 0; s <= stilts; s++)
            {
                var sx = x + w * s / stilts;
                ctx.DrawLine(stiltPen, new Point(sx, baseY), new Point(sx + (rng.NextDouble() - 0.5) * 3, footY));
            }
        }
    }

    /// <summary>飞檐屋顶：正脊 + 两坡屋面 + 两端上翘的檐角。</summary>
    private static void DrawRoof(DrawingContext ctx, double x, double top, double w, double scale,
        Rng rng, Pen pen)
    {
        var overhang = w * (0.10 + rng.NextDouble() * 0.10);
        var rise = Math.Max(4.0, 9 * scale);
        var left = x - overhang;
        var right = x + w + overhang;
        var ridgeL = x + w * (0.18 + rng.NextDouble() * 0.10);
        var ridgeR = x + w * (0.72 + rng.NextDouble() * 0.10);
        var ridgeY = top - rise;

        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            // 左檐角（上翘）→ 左坡 → 正脊
            g.BeginFigure(new Point(left, top - rise * 0.15), false);
            g.QuadraticBezierTo(new Point(x + w * 0.06, top - rise * 0.55), new Point(ridgeL, ridgeY));
            g.LineTo(new Point(ridgeR, ridgeY));
            // 正脊 → 右坡 → 右檐角（上翘）
            g.QuadraticBezierTo(new Point(x + w * 0.94, top - rise * 0.55), new Point(right, top - rise * 0.15));
            g.EndFigure(false);

            // 檐口：略下垂的弧线，与屋面围出屋檐厚度
            g.BeginFigure(new Point(right, top - rise * 0.15), false);
            g.QuadraticBezierTo(new Point(x + w * 0.5, top + rise * 0.35), new Point(left, top - rise * 0.15));
            g.EndFigure(false);
        }
        ctx.DrawGeometry(null, pen, geo);

        // 檐角上挑的小勾（飞檐的"翘"）
        ctx.DrawLine(new Pen(pen.Brush, pen.Thickness * 0.8),
            new Point(left, top - rise * 0.15), new Point(left - overhang * 0.35, top - rise * 0.55));
        ctx.DrawLine(new Pen(pen.Brush, pen.Thickness * 0.8),
            new Point(right, top - rise * 0.15), new Point(right + overhang * 0.35, top - rise * 0.55));
    }

    /// <summary>确定性伪随机（xorshift），保证同尺寸下渲染结果完全一致。</summary>
    private struct Rng
    {
        private uint _state;

        public Rng(uint seed) => _state = seed == 0 ? 0x9E3779B9u : seed;

        public double NextDouble()
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return (_state & 0xFFFFFF) / (double)0x1000000;
        }
    }
}

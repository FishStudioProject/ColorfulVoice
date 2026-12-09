#!/usr/bin/env python3
"""把用户给的洪崖洞 SVG 转成 C# 数据文件（供 HongyaArt 控件在运行时解析成几何体）。

Avalonia 的 Geometry.Parse 支持 SVG path 迷你语法，所以只需要把
<g>/<path> 的 transform 链合成为 2x3 矩阵，再把 (d, 颜色, 矩阵) 落成数组。

两件额外的事：
  1. 配色按深色海报卡反相：暗色（原黑线）-> 浅灰，亮色（原白高光）-> 卡底色；
  2. 原 SVG 的 viewBox 是 800x500，但图形只占中间约 325x452 的一条，
     四周大片留白。这里算出真实内容包围盒，一并写进数据，
     控件按包围盒等比铺满，插画就不会缩成一小块。

用法: python3 tools/svg_to_cs.py /tmp/user.svg src/ColorfulVoice.UI/Controls/HongyaArtData.cs
"""
import re
import sys

IDENTITY = (1.0, 0.0, 0.0, 1.0, 0.0, 0.0)
ARG_COUNT = {"M": 2, "L": 2, "C": 6, "V": 1, "H": 1}


def parse_transform(s):
    a, b, c, d, e, f = IDENTITY
    for name, args in re.findall(r"(\w+)\s*\(([^)]*)\)", s):
        v = [float(x) for x in re.split(r"[,\s]+", args.strip()) if x]
        if name == "translate":
            tx, ty = v[0], (v[1] if len(v) > 1 else 0.0)
            a, b, c, d, e, f = a, b, c, d, a * tx + c * ty + e, b * tx + d * ty + f
        elif name == "scale":
            sx, sy = v[0], (v[1] if len(v) > 1 else v[0])
            a, b, c, d = a * sx, b * sx, c * sy, d * sy
        elif name == "matrix":
            a, b, c, d, e, f = (
                a * v[0] + c * v[1], b * v[0] + d * v[1],
                a * v[2] + c * v[3], b * v[2] + d * v[3],
                a * v[4] + c * v[5] + e, b * v[4] + d * v[5] + f,
            )
        else:
            raise SystemExit("unsupported transform " + name)
    return a, b, c, d, e, f


def compose(o, i):
    a1, b1, c1, d1, e1, f1 = o
    a2, b2, c2, d2, e2, f2 = i
    return (a1 * a2 + c1 * b2, b1 * a2 + d1 * b2,
            a1 * c2 + c1 * d2, b1 * c2 + d1 * d2,
            a1 * e2 + c1 * f2 + e1, b1 * e2 + d1 * f2 + f1)


def lum(hexcolor):
    h = hexcolor.lstrip("#")
    if len(h) == 3:
        h = "".join(ch * 2 for ch in h)
    return (0.299 * int(h[0:2], 16) + 0.587 * int(h[2:4], 16) + 0.114 * int(h[4:6], 16)) / 255.0


def trim(d):
    def fix(m):
        v = round(float(m.group(0)), 2)
        s = ("%.2f" % v).rstrip("0").rstrip(".")
        return "0" if s in ("", "-0") else s
    return re.sub(r"-?\d+\.\d+", fix, d)


def path_bounds(d):
    """粗略包围盒：把所有端点与控制点都算进去（略大，但足够裁边）。"""
    toks = re.findall(r"[A-Za-z]|-?\d*\.?\d+(?:[eE][-+]?\d+)?", d)
    xs, ys = [], []
    cx = cy = sx = sy = 0.0
    cmd = None
    i = 0
    while i < len(toks):
        t = toks[i]
        if re.match(r"[A-Za-z]", t):
            cmd = t
            i += 1
            if cmd in "Zz":
                cx, cy = sx, sy
            continue
        n = ARG_COUNT[cmd.upper()]
        args = []
        while i < len(toks) and len(args) < n and not re.match(r"[A-Za-z]", toks[i]):
            args.append(float(toks[i]))
            i += 1
        if len(args) < n:
            break
        up = cmd.upper()
        rel = cmd.islower()
        if up == "M":
            x, y = (args[0] + cx, args[1] + cy) if rel else (args[0], args[1])
            cx, cy = sx, sy = x, y
            xs.append(x); ys.append(y)
            cmd = "l" if rel else "L"
        elif up == "L":
            x, y = (args[0] + cx, args[1] + cy) if rel else (args[0], args[1])
            cx, cy = x, y
            xs.append(x); ys.append(y)
        elif up == "C":
            pts = [(args[0], args[1]), (args[2], args[3]), (args[4], args[5])]
            if rel:
                pts = [(cx + a, cy + b) for a, b in pts]
            for a, b in pts:
                xs.append(a); ys.append(b)
            cx, cy = pts[-1]
        elif up == "V":
            cy = args[0] + (cy if rel else 0)
            ys.append(cy)
        elif up == "H":
            cx = args[0] + (cx if rel else 0)
            xs.append(cx)
    if not xs:
        return None
    return min(xs), min(ys), max(xs), max(ys)


def collect(raw):
    """返回 [(d, is_light, even_odd, matrix)]，矩阵已把 <g> 与 path 的 transform 合并。"""
    rows = []
    stack = [IDENTITY]
    for m in re.finditer(r"<(g|path)\b([^>]*?)(/?)>|</g>", raw):
        tag = m.group(1)
        if tag is None:
            if len(stack) > 1:
                stack.pop()
            continue
        attrs = dict(re.findall(r'([\w:-]+)\s*=\s*"([^"]*)"', m.group(2)))
        local = parse_transform(attrs["transform"]) if "transform" in attrs else IDENTITY
        if tag == "g":
            stack.append(compose(stack[-1], local))
            if m.group(3):
                stack.pop()
            continue
        d = attrs.get("d")
        if not d:
            continue
        rows.append((
            d,
            lum(attrs.get("fill", "#000000")) >= 0.5,
            attrs.get("fill-rule") == "evenodd",
            compose(stack[-1], local),
        ))
    return rows


def main(src, dst):
    raw = open(src, encoding="utf-8").read().replace('\\"', '"').replace("\\n", "\n")
    rows = collect(raw)

    # 内容包围盒（用户给的 SVG 四周留白很大，必须裁掉，否则插画只占卡片中间一小条）
    minx = miny = 1e18
    maxx = maxy = -1e18
    for d, _, _, (a, b, c, dd, e, f) in rows:
        bb = path_bounds(d)
        if not bb:
            continue
        x0, y0, x1, y1 = bb
        for X, Y in ((x0, y0), (x1, y0), (x0, y1), (x1, y1)):
            px, py = a * X + c * Y + e, b * X + dd * Y + f
            minx, maxx = min(minx, px), max(maxx, px)
            miny, maxy = min(miny, py), max(maxy, py)

    out = [
        "// <auto-generated>",
        "// 由 tools/svg_to_cs.py 从洪崖洞 SVG 生成，请勿手改。",
        "// 每项 = (SVG path 数据, 是否亮色块, 是否 even-odd, 变换矩阵)。",
        "// </auto-generated>",
        "",
        "namespace ColorfulVoice.Controls;",
        "",
        "internal static class HongyaArtData",
        "{",
        "    /// <summary>内容包围盒（原始 viewBox 坐标），用于裁掉 SVG 四周的空白。</summary>",
        "    public const double CropLeft = %.3f;" % minx,
        "    public const double CropTop = %.3f;" % miny,
        "    public const double ViewWidth = %.3f;" % (maxx - minx),
        "    public const double ViewHeight = %.3f;" % (maxy - miny),
        "",
        "    public static readonly HongyaShape[] Shapes =",
        "    {",
    ]
    for d, light, even, mat in rows:
        out.append('        new("%s", %s, %s, %.6ff, %.6ff, %.6ff, %.6ff, %.3ff, %.3ff),'
                   % (trim(d), "true" if light else "false", "true" if even else "false", *mat))
    out += ["    };", "}", ""]
    text = "\n".join(out)
    open(dst, "w", encoding="utf-8").write(text)
    print("shapes:", len(rows), "bytes:", len(text),
          "crop: %.1f,%.1f %.1fx%.1f" % (minx, miny, maxx - minx, maxy - miny))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])

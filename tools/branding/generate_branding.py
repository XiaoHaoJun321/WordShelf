# -*- coding: utf-8 -*-
"""
生成 Wordshelf 的应用图标与开屏图。

运行方式：
    python tools/branding/generate_branding.py

依赖：
    - Windows 自带的 Edge（或 Chrome），用无头模式把 SVG 渲染成 PNG
    - Pillow，用于校验输出尺寸与透明度

产物：
    assets/branding/app_icon.png             512x512  项目图标
    assets/branding/icon_main_192.png        192x192  传统启动图标
    assets/branding/icon_foreground_432.png  432x432  自适应图标前景（透明底）
    assets/branding/icon_background_432.png  432x432  自适应图标背景
    assets/branding/icon_monochrome_432.png  432x432  主题图标（纯白、透明底）
    assets/branding/splash.png               1080x1920 开屏图
    assets/branding/boot_solid.png           32x32    引擎开屏用的纯色底
    tools/branding/svg/*.svg                 矢量源文件，便于预览与二次编辑

设计说明：
    图标主体为「书架 + 星标」：三本书脊由高到低排成书架，右上方一颗星标，
    呼应 App 内「星标加入学习」的功能；配色沿用界面主题的深色玻璃底与淡蓝强调色。
    自适应图标前景内容必须落在中心 264px 的安全圆内（Android 规范 66/108）。
"""

import math
import os
import random
import shutil
import subprocess

from PIL import Image

# ---------------------------------------------------------------------------
# 路径
# ---------------------------------------------------------------------------

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(SCRIPT_DIR, "..", ".."))
OUT_DIR = os.path.join(ROOT, "assets", "branding")
SVG_DIR = os.path.join(SCRIPT_DIR, "svg")
WORK_DIR = os.path.join(os.environ.get("TEMP", SCRIPT_DIR), "wordshelf_branding")

EDGE_CANDIDATES = [
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
    r"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
]

# ---------------------------------------------------------------------------
# 品牌色：与 assets/theme/GlassTheme.tres 保持一致
# ---------------------------------------------------------------------------

ACCENT = "#7AA2F7"   # 主题强调色
LIGHT = "#EEF2FA"    # 浅色文字
DEEP = "#5B7FD6"     # 强调色的加深版本
SHELF = "#DCE4F5"    # 书架横板
STAR = "#FFFFFF"     # 星标（与 App 内白色星标一致）
BG_TOP = "#1C2542"   # 图标背景渐变起点
BG_BOTTOM = "#0A0F1C"  # 图标背景渐变终点
SPLASH_TOP = "#141C33"  # 开屏背景渐变起点
SPLASH_BOTTOM = "#080B15"  # 开屏背景渐变终点
BOOT_BG = "#0B1020"     # 引擎开屏与覆盖层共用的纯色底

# ---------------------------------------------------------------------------
# 标记几何（本地坐标）：三本书脊 + 书架横板 + 星标
# ---------------------------------------------------------------------------

# 标记内容的包围盒（不含星标光晕），用于居中与安全区计算
MARK_BOX = (0.0, 9.0, 285.0, 322.0)

# 自适应图标规范：画布 432px，安全圆直径 264px
ADAPTIVE_SIZE = 432
ADAPTIVE_SAFE_DIAMETER = 264


def star_points(CenterX, CenterY, Radius, InnerRatio=0.44):
    """生成五角星顶点，尖端朝上。"""
    Points = []
    for Index in range(10):
        Angle = math.radians(-90 + Index * 36)
        CurrentRadius = Radius if Index % 2 == 0 else Radius * InnerRatio
        Points.append(
            "{:.2f},{:.2f}".format(
                CenterX + CurrentRadius * math.cos(Angle),
                CenterY + CurrentRadius * math.sin(Angle),
            )
        )
    return " ".join(Points)


def mark_group(Mono=False):
    """返回标记的 SVG 片段（本地坐标）。Mono=True 时全部使用纯白，用于主题图标。"""
    if Mono:
        FillA = FillB = FillC = ShelfColor = StarColor = "#FFFFFF"
        Bands = ""
        Glow = ""
    else:
        FillA, FillB, FillC = "url(#bookA)", "url(#bookB)", "url(#bookC)"
        ShelfColor, StarColor = SHELF, STAR
        Bands = (
            '<rect x="22" y="64" width="32" height="10" rx="5" fill="#FFFFFF" fill-opacity="0.55"/>'
            '<rect x="100" y="114" width="32" height="10" rx="5" fill="{accent}" fill-opacity="0.9"/>'
            '<rect x="178" y="164" width="32" height="10" rx="5" fill="#FFFFFF" fill-opacity="0.45"/>'
        ).format(accent=ACCENT)
        Glow = '<circle cx="224" cy="70" r="88" fill="url(#starGlow)"/>'

    return (
        "{glow}"
        '<rect x="6" y="40" width="64" height="250" rx="12" fill="{a}"/>'
        '<rect x="84" y="90" width="64" height="200" rx="12" fill="{b}"/>'
        '<rect x="162" y="140" width="64" height="150" rx="12" fill="{c}"/>'
        "{bands}"
        '<rect x="0" y="300" width="280" height="22" rx="11" fill="{shelf}"/>'
        '<polygon points="{points}" fill="{star}" stroke="{star}" stroke-width="10" stroke-linejoin="round"/>'
    ).format(
        glow=Glow,
        a=FillA,
        b=FillB,
        c=FillC,
        bands=Bands,
        shelf=ShelfColor,
        points=star_points(224, 70, 56),
        star=StarColor,
    )


def place_mark(TargetX, TargetY, Scale, Mono=False):
    """把标记包围盒的中心放到目标点，并按 Scale 缩放。"""
    X0, Y0, X1, Y1 = MARK_BOX
    OffsetX = TargetX - (X0 + X1) / 2 * Scale
    OffsetY = TargetY - (Y0 + Y1) / 2 * Scale
    return '<g transform="translate({:.2f} {:.2f}) scale({:.4f})">{}</g>'.format(
        OffsetX, OffsetY, Scale, mark_group(Mono)
    )


def adaptive_scale():
    """按安全圆直径计算自适应图标前景的最大缩放比例，并留出少量余量。"""
    X0, Y0, X1, Y1 = MARK_BOX
    HalfDiagonal = math.hypot((X1 - X0) / 2, (Y1 - Y0) / 2)
    return (ADAPTIVE_SAFE_DIAMETER / 2 - 4) / HalfDiagonal


# ---------------------------------------------------------------------------
# 星空点缀
# ---------------------------------------------------------------------------

def star_field(Width, Height, Count, Seed, Avoid=None, RMin=0.7, RMax=2.2, AMin=0.18, AMax=0.65):
    """在画布上随机撒星点；Avoid(x, y) 返回 True 的位置会被跳过。"""
    Random = random.Random(Seed)
    Parts = []
    Placed = 0
    Guard = 0
    while Placed < Count and Guard < Count * 20:
        Guard += 1
        X = Random.uniform(0, Width)
        Y = Random.uniform(0, Height)
        if Avoid is not None and Avoid(X, Y):
            continue
        Radius = Random.uniform(RMin, RMax)
        Alpha = Random.uniform(AMin, AMax)
        Parts.append(
            '<circle cx="{:.1f}" cy="{:.1f}" r="{:.2f}" fill="#FFFFFF" fill-opacity="{:.2f}"/>'.format(
                X, Y, Radius, Alpha
            )
        )
        Placed += 1
    return "".join(Parts)


def band_dots(Count, Seed, Avoid=None):
    """沿右上到左下的斜带撒一层细密星点，形成淡淡的银河感。"""
    Random = random.Random(Seed)
    StartX, StartY, EndX, EndY = 980.0, 60.0, 120.0, 1180.0
    DirectionX, DirectionY = EndX - StartX, EndY - StartY
    Length = math.hypot(DirectionX, DirectionY)
    NormalX, NormalY = -DirectionY / Length, DirectionX / Length
    Parts = []
    for _ in range(Count):
        T = Random.random()
        Offset = Random.gauss(0, 95)
        X = StartX + DirectionX * T + NormalX * Offset
        Y = StartY + DirectionY * T + NormalY * Offset
        if not (0 <= X <= 1080 and 0 <= Y <= 1920):
            continue
        if Avoid is not None and Avoid(X, Y):
            continue
        Radius = Random.uniform(0.5, 1.4)
        Alpha = Random.uniform(0.08, 0.32)
        Parts.append(
            '<circle cx="{:.1f}" cy="{:.1f}" r="{:.2f}" fill="#FFFFFF" fill-opacity="{:.2f}"/>'.format(
                X, Y, Radius, Alpha
            )
        )
    return "".join(Parts)


def bright_stars(Count, Seed, Avoid=None):
    """少量带柔光的大星点。"""
    Random = random.Random(Seed)
    Parts = []
    Guard = 0
    while len(Parts) < Count * 2 and Guard < 600:
        Guard += 1
        X = Random.uniform(60, 1020)
        Y = Random.uniform(60, 1860)
        if Avoid is not None and Avoid(X, Y):
            continue
        Radius = Random.uniform(1.8, 2.8)
        Parts.append(
            '<circle cx="{:.1f}" cy="{:.1f}" r="{:.1f}" fill="url(#whiteGlow)"/>'.format(X, Y, Radius * 7)
        )
        Parts.append(
            '<circle cx="{:.1f}" cy="{:.1f}" r="{:.2f}" fill="#FFFFFF" fill-opacity="0.9"/>'.format(X, Y, Radius)
        )
    return "".join(Parts)


# ---------------------------------------------------------------------------
# SVG 组装
# ---------------------------------------------------------------------------

BOOK_DEFS = """
    <linearGradient id="bookA" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#8FB1FF"/>
      <stop offset="1" stop-color="#6A91EC"/>
    </linearGradient>
    <linearGradient id="bookB" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#FFFFFF"/>
      <stop offset="1" stop-color="#DCE4F5"/>
    </linearGradient>
    <linearGradient id="bookC" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#6B8EE4"/>
      <stop offset="1" stop-color="#4E6FC6"/>
    </linearGradient>
"""

ICON_DEFS = """
    {book_defs}
    <linearGradient id="bgGrad" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0" stop-color="{top}"/>
      <stop offset="1" stop-color="{bottom}"/>
    </linearGradient>
    <radialGradient id="bgGlow" cx="0.5" cy="0.40" r="0.62">
      <stop offset="0" stop-color="{accent}" stop-opacity="0.26"/>
      <stop offset="1" stop-color="{accent}" stop-opacity="0"/>
    </radialGradient>
    <linearGradient id="sheen" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#FFFFFF" stop-opacity="0.10"/>
      <stop offset="0.45" stop-color="#FFFFFF" stop-opacity="0"/>
    </linearGradient>
    <radialGradient id="starGlow" cx="0.5" cy="0.5" r="0.5">
      <stop offset="0" stop-color="{accent}" stop-opacity="0.34"/>
      <stop offset="1" stop-color="{accent}" stop-opacity="0"/>
    </radialGradient>
""".format(top=BG_TOP, bottom=BG_BOTTOM, accent=ACCENT, book_defs=BOOK_DEFS)

SPLASH_DEFS = """
    {book_defs}
    <linearGradient id="splashBg" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="{top}"/>
      <stop offset="1" stop-color="{bottom}"/>
    </linearGradient>
    <radialGradient id="centerGlow" cx="0.5" cy="0.5" r="0.5">
      <stop offset="0" stop-color="{accent}" stop-opacity="0.20"/>
      <stop offset="1" stop-color="{accent}" stop-opacity="0"/>
    </radialGradient>
    <radialGradient id="whiteGlow" cx="0.5" cy="0.5" r="0.5">
      <stop offset="0" stop-color="#FFFFFF" stop-opacity="0.35"/>
      <stop offset="1" stop-color="#FFFFFF" stop-opacity="0"/>
    </radialGradient>
    <radialGradient id="starGlow" cx="0.5" cy="0.5" r="0.5">
      <stop offset="0" stop-color="{accent}" stop-opacity="0.34"/>
      <stop offset="1" stop-color="{accent}" stop-opacity="0"/>
    </radialGradient>
    <filter id="nebulaBlur" x="-50%" y="-50%" width="200%" height="200%">
      <feGaussianBlur stdDeviation="70"/>
    </filter>
""".format(top=SPLASH_TOP, bottom=SPLASH_BOTTOM, accent=ACCENT, book_defs=BOOK_DEFS)


def app_icon_svg(Size=512):
    """圆角方形主图标：深色玻璃底 + 标记。"""
    Stars = star_field(512, 512, 26, Seed=7, Avoid=lambda X, Y: 110 < X < 400 and 90 < Y < 410)
    return """<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 512 512">
  <defs>{defs}
    <clipPath id="roundClip"><rect width="512" height="512" rx="112"/></clipPath>
  </defs>
  <g clip-path="url(#roundClip)">
    <rect width="512" height="512" fill="url(#bgGrad)"/>
    <rect width="512" height="512" fill="url(#bgGlow)"/>
    {stars}
    <rect width="512" height="512" fill="url(#sheen)"/>
  </g>
  <rect x="5" y="5" width="502" height="502" rx="107" fill="none" stroke="#FFFFFF" stroke-opacity="0.10" stroke-width="2"/>
  {mark}
</svg>
""".format(size=Size, defs=ICON_DEFS, stars=Stars, mark=place_mark(256, 262, 0.95))


def adaptive_background_svg(Size=ADAPTIVE_SIZE):
    """自适应图标背景层：整幅铺满的深色渐变与星点。"""
    Stars = star_field(512, 512, 40, Seed=11)
    return """<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 512 512">
  <defs>{defs}</defs>
  <rect width="512" height="512" fill="url(#bgGrad)"/>
  <rect width="512" height="512" fill="url(#bgGlow)"/>
  {stars}
</svg>
""".format(size=Size, defs=ICON_DEFS, stars=Stars)


def adaptive_foreground_svg(Size=ADAPTIVE_SIZE, Mono=False):
    """自适应图标前景层：透明底，仅标记，且落在安全圆内。"""
    Center = ADAPTIVE_SIZE / 2
    return """<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 {size} {size}">
  <defs>{defs}</defs>
  {mark}
</svg>
""".format(
        size=Size,
        defs=ICON_DEFS,
        mark=place_mark(Center, Center, adaptive_scale(), Mono=Mono),
    )


def splash_svg(Width=1080, Height=1920):
    """开屏图：深色星空渐变 + 居中标记 + 应用名。"""
    MarkCenterX, MarkCenterY, MarkScale = 540, 790, 1.5

    def Avoid(X, Y):
        # 标记与应用名所在区域不放星点，保证主体干净
        if abs(X - MarkCenterX) < 260 and 520 < Y < 1060:
            return True
        if abs(X - MarkCenterX) < 340 and 1060 <= Y < 1210:
            return True
        return False

    Stars = star_field(Width, Height, 170, Seed=21, Avoid=Avoid)
    Band = band_dots(260, Seed=22, Avoid=Avoid)
    Bright = bright_stars(9, Seed=23, Avoid=Avoid)

    return """<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" viewBox="0 0 {width} {height}">
  <defs>{defs}</defs>
  <rect width="{width}" height="{height}" fill="url(#splashBg)"/>
  <circle cx="540" cy="790" r="780" fill="url(#centerGlow)"/>
  <ellipse cx="560" cy="600" rx="980" ry="170" transform="rotate(-57 560 600)" fill="{accent}" fill-opacity="0.10" filter="url(#nebulaBlur)"/>
  {band}
  {stars}
  {bright}
  {mark}
  <text x="542" y="1152" text-anchor="middle" font-family="Bahnschrift, 'Segoe UI', 'Microsoft YaHei', sans-serif" font-size="76" font-weight="600" letter-spacing="4" fill="{light}">Wordshelf</text>
</svg>
""".format(
        width=Width,
        height=Height,
        defs=SPLASH_DEFS,
        accent=ACCENT,
        light=LIGHT,
        band=Band,
        stars=Stars,
        bright=Bright,
        mark=place_mark(MarkCenterX, MarkCenterY, MarkScale),
    )


# ---------------------------------------------------------------------------
# 渲染
# ---------------------------------------------------------------------------

def find_browser():
    """查找可用的 Chromium 内核浏览器。"""
    for Candidate in EDGE_CANDIDATES:
        if os.path.isfile(Candidate):
            return Candidate
    raise SystemExit("未找到 Edge 或 Chrome，请检查 EDGE_CANDIDATES。")


def render(Browser, Name, SvgText, Width, Height, Transparent=False):
    """用无头浏览器把 SVG 渲染成指定尺寸的 PNG，返回临时文件路径。"""
    os.makedirs(WORK_DIR, exist_ok=True)
    SvgPath = os.path.join(WORK_DIR, Name + ".svg")
    PngPath = os.path.join(WORK_DIR, Name + ".png")
    with open(SvgPath, "w", encoding="utf-8") as File:
        File.write(SvgText)

    # 无头浏览器的实际视口会比窗口尺寸小一圈（扣掉窗口边框），
    # 因此窗口开大一些，渲染后再按目标尺寸裁剪左上角区域。
    Arguments = [
        Browser,
        "--headless=new",
        "--disable-gpu",
        "--hide-scrollbars",
        "--no-first-run",
        "--disable-extensions",
        "--force-device-scale-factor=1",
        "--virtual-time-budget=3000",
        "--window-size={},{}".format(Width + 240, Height + 240),
        "--user-data-dir={}".format(os.path.join(WORK_DIR, "profile")),
        "--screenshot={}".format(PngPath),
    ]
    if Transparent:
        Arguments.append("--default-background-color=00000000")
    Arguments.append("file:///" + SvgPath.replace("\\", "/"))

    subprocess.run(
        Arguments,
        check=True,
        timeout=180,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )
    if not os.path.isfile(PngPath):
        raise SystemExit("渲染失败：{}".format(PngPath))
    return PngPath


def save_checked(SourcePath, TargetPath, Width, Height, Transparent):
    """裁剪到目标尺寸，校验尺寸与透明度后写入最终位置。"""
    Image_ = Image.open(SourcePath).convert("RGBA")
    if Image_.size[0] < Width or Image_.size[1] < Height:
        raise SystemExit(
            "{} 渲染区域不足：期望至少 {}x{}，实际 {}x{}".format(
                os.path.basename(TargetPath), Width, Height, Image_.size[0], Image_.size[1]
            )
        )
    Image_ = Image_.crop((0, 0, Width, Height))
    if Transparent:
        Image_ = Image_.convert("RGBA")
        if Image_.getchannel("A").getextrema()[0] >= 250:
            raise SystemExit("{} 没有透明区域，透明底渲染可能失败。".format(os.path.basename(TargetPath)))
    else:
        Image_ = Image_.convert("RGB")
    os.makedirs(os.path.dirname(TargetPath), exist_ok=True)
    Image_.save(TargetPath, optimize=True)
    return Image_.size


def main():
    Browser = find_browser()
    os.makedirs(OUT_DIR, exist_ok=True)
    os.makedirs(SVG_DIR, exist_ok=True)

    # 名称、SVG 文本、宽、高、是否透明底、输出文件名、是否另存矢量源文件
    Jobs = [
        # 主图标保留圆角外的透明区域，窗口图标与旧版启动图标都用它
        ("app_icon", app_icon_svg(512), 512, 512, True, "app_icon.png", True),
        ("icon_main_192", app_icon_svg(192), 192, 192, True, "icon_main_192.png", False),
        (
            "icon_foreground_432",
            adaptive_foreground_svg(ADAPTIVE_SIZE),
            ADAPTIVE_SIZE,
            ADAPTIVE_SIZE,
            True,
            "icon_foreground_432.png",
            True,
        ),
        (
            "icon_background_432",
            adaptive_background_svg(ADAPTIVE_SIZE),
            ADAPTIVE_SIZE,
            ADAPTIVE_SIZE,
            False,
            "icon_background_432.png",
            True,
        ),
        (
            "icon_monochrome_432",
            adaptive_foreground_svg(ADAPTIVE_SIZE, Mono=True),
            ADAPTIVE_SIZE,
            ADAPTIVE_SIZE,
            True,
            "icon_monochrome_432.png",
            True,
        ),
        ("splash", splash_svg(1080, 1920), 1080, 1920, False, "splash.png", True),
    ]

    for Name, SvgText, Width, Height, Transparent, FileName, KeepSvg in Jobs:
        if KeepSvg:
            with open(os.path.join(SVG_DIR, Name + ".svg"), "w", encoding="utf-8") as File:
                File.write(SvgText)
        TempPng = render(Browser, Name, SvgText, Width, Height, Transparent)
        Size = save_checked(TempPng, os.path.join(OUT_DIR, FileName), Width, Height, Transparent)
        print("已生成 {} ({}x{})".format(FileName, Size[0], Size[1]))

    # 引擎开屏只画纯色底：生成一张纯色小图，由引擎拉伸铺满窗口。
    # 真正的开屏图与淡出动画由 scenes/BootSplash.tscn 覆盖层负责，
    # 两者底色一致，衔接时不会出现跳变。
    Image.new("RGB", (32, 32), BOOT_BG).save(os.path.join(OUT_DIR, "boot_solid.png"), optimize=True)
    print("已生成 boot_solid.png (32x32)")

    print("输出目录：{}".format(OUT_DIR))


if __name__ == "__main__":
    main()

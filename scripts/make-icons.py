"""Draws Glance's original icon (ring of dots around a simple smiling face) at every size we ship.

Run: python3 scripts/make-icons.py   (needs Pillow). Outputs are committed; rerun only to change the art.
"""
import math
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
GREEN, TEAL = (52, 199, 89), (48, 176, 199)


def glyph(draw: ImageDraw.ImageDraw, cx: float, cy: float, r: float, color, scale: int) -> None:
    # Ring of 16 dots
    for i in range(16):
        a = i / 16 * 2 * math.pi
        x, y = cx + r * math.sin(a), cy - r * math.cos(a)
        d = r * 0.085
        draw.ellipse([x - d, y - d, x + d, y + d], fill=color)
    # Eyes
    for ex in (-0.3, 0.3):
        x, y, d = cx + ex * r, cy - 0.18 * r, r * 0.095
        draw.ellipse([x - d, y - d, x + d, y + d], fill=color)
    # Smile
    w = max(2 * scale, int(r * 0.11))
    box = [cx - 0.38 * r, cy - 0.25 * r, cx + 0.38 * r, cy + 0.42 * r]
    draw.arc(box, start=30, end=150, fill=color, width=w)


def tile(size: int) -> Image.Image:
    s = 4  # supersample
    big = size * s
    grad = Image.new("RGB", (big, big))
    gd = ImageDraw.Draw(grad)
    for y in range(big):
        t = y / (big - 1)
        gd.line([(0, y), (big, y)], fill=tuple(int(GREEN[k] + (TEAL[k] - GREEN[k]) * t) for k in range(3)))
    mask = Image.new("L", (big, big), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, big - 1, big - 1], radius=int(big * 0.23), fill=255)
    img = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    img.paste(grad, (0, 0), mask)
    glyph(ImageDraw.Draw(img), big / 2, big / 2, big * 0.33, (255, 255, 255, 255), s)
    return img.resize((size, size), Image.LANCZOS)


def main() -> None:
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    ico = ROOT / "src/GlanceTray/Assets/glance.ico"
    tile(256).save(ico, sizes=[(n, n) for n in sizes])
    tile(256).save(ROOT / "installer/glance.ico" if (ROOT / "installer").exists() else ROOT / "src/GlanceTray/Assets/glance-256.png")
    # Credential provider tile: 192x192 24-bit BMP on the lock screen's dark circle.
    bmp = Image.new("RGB", (192, 192), (28, 28, 30))
    t = tile(132)
    bmp.paste(t, (30, 30), t)
    out = ROOT / "src/GlanceCredentialProvider"
    out.mkdir(parents=True, exist_ok=True)
    bmp.save(out / "tile.bmp")
    tile(512).save(ROOT / "docs/glance-icon.png")


if __name__ == "__main__":
    main()

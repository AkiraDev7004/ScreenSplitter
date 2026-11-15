"""Generates src/ScreenSplitter.App/Assets/ScreenSplitter.ico (multi-size).

The icon shows a screen split into one large and two small panes.
Run: python build/make_icon.py
"""
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "src" / "ScreenSplitter.App" / "Assets" / "ScreenSplitter.ico"

BG = (24, 28, 38, 255)
FRAME = (230, 235, 245, 255)
PANES = [(58, 130, 246, 255), (16, 185, 129, 255), (245, 158, 11, 255)]


def render(size: int) -> Image.Image:
    s = 4  # supersampling
    S = size * s
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    r = S * 0.18
    d.rounded_rectangle([0, 0, S - 1, S - 1], radius=r, fill=BG)
    m = S * 0.14
    gap = max(S * 0.045, s)
    x0, y0, x1, y1 = m, m * 1.15, S - m, S - m * 1.15
    d.rounded_rectangle([x0, y0, x1, y1], radius=S * 0.05, outline=FRAME, width=max(int(S * 0.035), s))
    inner = S * 0.06
    ix0, iy0, ix1, iy1 = x0 + inner, y0 + inner, x1 - inner, y1 - inner
    split = ix0 + (ix1 - ix0) * 0.58
    mid = iy0 + (iy1 - iy0) / 2
    rr = S * 0.025
    d.rounded_rectangle([ix0, iy0, split - gap / 2, iy1], radius=rr, fill=PANES[0])
    d.rounded_rectangle([split + gap / 2, iy0, ix1, mid - gap / 2], radius=rr, fill=PANES[1])
    d.rounded_rectangle([split + gap / 2, mid + gap / 2, ix1, iy1], radius=rr, fill=PANES[2])
    return img.resize((size, size), Image.LANCZOS)


def main() -> None:
    OUT.parent.mkdir(parents=True, exist_ok=True)
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    images = [render(sz) for sz in sizes]
    images[-1].save(OUT, format="ICO", sizes=[(sz, sz) for sz in sizes], append_images=images[:-1])
    render(512).save(OUT.with_suffix(".png"))
    print(f"wrote {OUT}")


if __name__ == "__main__":
    main()

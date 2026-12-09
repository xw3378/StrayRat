"""在一段帧序列上叠加「按键提示」小贴片。用法：
   python keycap.py <src_dir> <out_dir> --cap "R:8:26:SNIFF" [--cap "E:41:63:TAKE"] [--w 720]
"""
import argparse, pathlib, shutil
from PIL import Image, ImageDraw, ImageFont

FONTS = [
    "/System/Library/Fonts/SFNSMono.ttf",
    "/System/Library/Fonts/Supplemental/Andale Mono.ttf",
    "/System/Library/Fonts/Menlo.ttc",
    "/System/Library/Fonts/Supplemental/Courier New.ttf",
]

ap = argparse.ArgumentParser()
ap.add_argument("src"); ap.add_argument("out")
ap.add_argument("--cap", action="append", default=[])
ap.add_argument("--alpha", type=float, default=0.86)
a = ap.parse_args()

def font(size):
    for f in FONTS:
        try:
            return ImageFont.truetype(f, size)
        except Exception:
            continue
    return ImageFont.load_default()

src = pathlib.Path(a.src); out = pathlib.Path(a.out)
out.mkdir(parents=True, exist_ok=True)
files = sorted(src.glob("f*.png"))

caps = []
for spec in a.cap:
    key, f0, f1, label = spec.split(":")
    caps.append((key, int(f0), int(f1), label))

for i, f in enumerate(files):
    im = Image.open(f).convert("RGB")
    W, H = im.size
    layer = Image.new("RGBA", im.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)

    for key, f0, f1, label in caps:
        if not (f0 <= i <= f1):
            continue
        k = W / 720.0
        pad = int(22 * k)
        box = int(34 * k)
        x0 = pad
        y0 = H - pad - box
        # key 写 "-" 时不画键帽，只留一行说明（猫的听觉这种"没有按键"的机制用得到）
        if key == "-":
            lf = font(int(12 * k))
            d.text((x0 + 1, y0 + box // 2 + 1 - int(6 * k)), label, font=lf, fill=(0, 0, 0, 130))
            d.text((x0, y0 + box // 2 - int(6 * k)), label, font=lf, fill=(255, 255, 255, 228))
            continue
        # 键帽
        d.rounded_rectangle([x0, y0, x0 + box, y0 + box], radius=int(6 * k),
                            fill=(24, 27, 32, int(255 * a.alpha)))
        d.rounded_rectangle([x0, y0, x0 + box, y0 + box], radius=int(6 * k),
                            outline=(255, 255, 255, 90), width=max(1, int(1.4 * k)))
        fnt = font(int(19 * k))
        tw = d.textbbox((0, 0), key, font=fnt)
        d.text((x0 + box / 2 - (tw[2] - tw[0]) / 2, y0 + box / 2 - (tw[3] - tw[1]) / 2 - 2 * k),
               key, font=fnt, fill=(255, 255, 255, 245))
        # 文字
        lf = font(int(11 * k))
        lx = x0 + box + int(10 * k)
        ly = y0 + box / 2 - int(7 * k)
        d.text((lx + 1, ly + 1), label, font=lf, fill=(0, 0, 0, 120))
        d.text((lx, ly), label, font=lf, fill=(255, 255, 255, 225))

    Image.alpha_composite(im.convert("RGBA"), layer).convert("RGB").save(out / f.name)
print("done", len(files))

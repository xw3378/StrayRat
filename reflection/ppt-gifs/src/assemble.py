"""把逐帧 PNG 拼成 GIF。用法：
   python assemble.py <frames_dir> <out.gif> [--fps 25] [--crop y0,y1] [--width 640] [--colors 96]
"""
import sys, pathlib, argparse
from PIL import Image, ImageFilter

ap = argparse.ArgumentParser()
ap.add_argument("src"); ap.add_argument("out")
ap.add_argument("--fps", type=int, default=25)
ap.add_argument("--width", type=int, default=640)
ap.add_argument("--colors", type=int, default=96)
ap.add_argument("--crop", default="")      # 形如 0,60,720,405（l,t,r,b）
ap.add_argument("--step", type=int, default=1)
ap.add_argument("--skip", type=int, default=0)
ap.add_argument("--tail", type=int, default=0)
ap.add_argument("--blur", type=float, default=0.0)
a = ap.parse_args()

files = sorted(pathlib.Path(a.src).glob("f*.png"))[a.skip:]
if a.tail: files = files[:len(files) - a.tail]
files = files[::a.step]
print("frames:", len(files))
if not files: raise SystemExit("no frames")

frames = []
for f in files:
    im = Image.open(f).convert("RGB")
    if a.crop:
        box = tuple(int(v) for v in a.crop.split(","))
        im = im.crop(box)
    if im.width != a.width:
        h = round(im.height * a.width / im.width)
        im = im.resize((a.width, h), Image.LANCZOS)
    if a.blur > 0:
        im = im.filter(ImageFilter.GaussianBlur(a.blur))
    # 统一成偶数高度，GIF 更干净
    q = im.quantize(colors=a.colors, method=Image.MEDIANCUT, dither=Image.NONE)
    frames.append(q)

dur = round(1000 / a.fps)
frames[0].save(a.out, save_all=True, append_images=frames[1:],
               duration=dur, loop=0, optimize=True, disposal=2)
kb = pathlib.Path(a.out).stat().st_size / 1024
print(f"saved {a.out}  {frames[0].width}x{frames[0].height}  {len(frames)}f  {kb:.0f} KB")

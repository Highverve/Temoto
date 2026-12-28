"""Makes both apps' icons from the chosen design, 6g-enso-key. Needs Pillow. Run from anywhere."""
import io, struct
from math import cos, sin, pi, radians
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
NAVY, WHITE, CORAL = '#1D2740', '#FFFFFF', '#FF7A59'


def stroke(w0, w1, r=29, start=-62, sweep=322, power=4.6, n=120):
    """The ring's outer and inner edges on a 108 square: thick where the brush lands, thinning as it goes round."""
    outer, inner = [], []
    for i in range(n + 1):
        t = i / n
        a = radians(start - sweep * t)
        half = (w0 + (w1 - w0) * t ** 1.3 + 2 * sin(2 * pi * t) * (1 - t)) / 2
        ring = r / (abs(cos(a)) ** power + abs(sin(a)) ** power) ** (1 / power)
        outer.append((54 + (ring + half) * cos(a), 54 + (ring + half) * sin(a)))
        inner.append((54 + (ring - half) * cos(a), 54 + (ring - half) * sin(a)))
    return outer, inner


def android():
    outer, inner = stroke(11, 2.5)
    points = lambda q: ' '.join(f'{x:.1f},{y:.1f}' for x, y in q)
    ring = f'M{points(outer)} L{points(inner[::-1])} A5.5,5.5 0 0 0 {outer[0][0]:.1f},{outer[0][1]:.1f}Z'
    dot = 'M48.5,46a5.5,5.5 0 0 1 11,0v16a5.5,5.5 0 0 1 -11,0z'
    folder = ROOT / 'src/Temoto.Android/Resources/drawable'
    for name, dot_color in (('icon_front', CORAL), ('icon_mono', WHITE)):
        # Launchers show only the middle 72 of the 108, so the drawing is scaled to that.
        (folder / f'{name}.xml').write_text(f'''<?xml version="1.0" encoding="utf-8"?>
<!-- Made by design/icons/make-icons.py -->
<vector xmlns:android="http://schemas.android.com/apk/res/android" android:width="108dp" android:height="108dp" android:viewportWidth="108" android:viewportHeight="108">
  <group android:pivotX="54" android:pivotY="54" android:scaleX="0.667" android:scaleY="0.667">
    <path android:fillColor="{WHITE}" android:pathData="{ring}" />
    <path android:fillColor="{dot_color}" android:pathData="{dot}" />
  </group>
</vector>
''', encoding='utf-8')


def picture(size):
    # Bolder and fuller when small, where the thin end would vanish.
    w0, w1, r, dot = (11, 2.5, 29, 11) if size >= 64 else (13, 6, 31, 13) if size >= 32 else (14, 10, 33, 16)
    scale = 8 * size / 108
    image = Image.new('RGBA', (size * 8, size * 8))
    draw = ImageDraw.Draw(image)
    box = lambda x0, y0, x1, y1: [v * scale for v in (x0, y0, x1, y1)]
    draw.rounded_rectangle([0, 0, size * 8 - 1, size * 8 - 1], 25 * scale, fill=NAVY)
    outer, inner = stroke(w0, w1, r)
    draw.polygon([(x * scale, y * scale) for x, y in outer + inner[::-1]], fill=WHITE)
    for i, w in ((0, w0), (-1, w1)):
        x, y = (outer[i][0] + inner[i][0]) / 2, (outer[i][1] + inner[i][1]) / 2
        draw.ellipse(box(x - w / 2, y - w / 2, x + w / 2, y + w / 2), fill=WHITE)
    draw.rounded_rectangle(box(54 - dot / 2, 40.5, 54 + dot / 2, 67.5), dot / 2 * scale, fill=CORAL)
    return image.resize((size, size), Image.Resampling.LANCZOS)


def windows():
    sizes = [16, 20, 24, 32, 40, 48, 64, 256]
    images = []
    for size in sizes:
        out = io.BytesIO()
        picture(size).save(out, 'PNG')
        images.append(out.getvalue())
    head, at = struct.pack('<HHH', 0, 1, len(sizes)), 6 + 16 * len(sizes)
    for size, data in zip(sizes, images):
        head += struct.pack('<BBBBHHII', size % 256, size % 256, 0, 0, 1, 32, len(data), at)
        at += len(data)
    (ROOT / 'src/Temoto.Host/Assets/temoto.ico').write_bytes(head + b''.join(images))


android()
windows()

# Generates src/LookMailAlt/LookMailAlt.ico (envelope). Run in a python container:
#   docker run --rm -v "${PWD}:/work" -w /work python:3.12-slim sh -c "pip install -q pillow && python tools/make_icon.py"
from PIL import Image, ImageDraw

def draw(size):
    s = size * 4  # supersample
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    l, t, r, b = s * 0.06, s * 0.22, s * 0.94, s * 0.82
    w = max(4, s // 16)
    d.rectangle([l, t, r, b], fill=(255, 214, 0, 255), outline=(170, 110, 0, 255), width=w)
    d.line([(l, t), ((l + r) / 2, t + (b - t) * 0.55), (r, t)], fill=(170, 110, 0, 255), width=w, joint="curve")
    rr = s * 0.42
    d.ellipse([s - rr - 2, 2, s - 2, rr + 2], fill=(230, 30, 30, 255))
    return img.resize((size, size), Image.LANCZOS)

sizes = [16, 24, 32, 48, 64, 128, 256]
imgs = [draw(n) for n in sizes]
imgs[-1].save("src/LookMailAlt/LookMailAlt.ico", sizes=[(n, n) for n in sizes], append_images=imgs[:-1])
print("ok")

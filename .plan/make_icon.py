from PIL import Image, ImageDraw

X = 256
bg = (20, 23, 28, 255)        # #14171C
accent = (79, 140, 255, 255)  # #4F8CFF
img = Image.new("RGBA", (X, X), (0, 0, 0, 0))
d = ImageDraw.Draw(img)

# rounded square background
d.rounded_rectangle([8, 8, X - 8, X - 8], radius=52, fill=bg)

# subtle inner border
d.rounded_rectangle([8, 8, X - 8, X - 8], radius=52, outline=(40, 46, 58, 255), width=3)

# heartbeat / pulse line
pts = [
    (34, 140), (82, 140), (104, 92), (132, 196),
    (158, 60), (184, 140), (222, 140),
]
w = 16
for i in range(len(pts) - 1):
    d.line([pts[i], pts[i + 1]], fill=accent, width=w)
    # round joins
    r = w // 2
    x, y = pts[i]
    d.ellipse([x - r, y - r, x + r, y + r], fill=accent)
x, y = pts[-1]
d.ellipse([x - w // 2, y - w // 2, x + w // 2, y + w // 2], fill=accent)

# glow dot top-right
d.ellipse([190, 38, 214, 62], fill=(255, 255, 255, 235))

out = r"C:\Users\tarasov\hermesgenius\aio-st\src\AIO.St.App\Assets\App.ico"
import os
os.makedirs(os.path.dirname(out), exist_ok=True)
img.save(out, format="ICO", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("ico", os.path.getsize(out))

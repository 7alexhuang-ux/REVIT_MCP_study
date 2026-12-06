from PIL import Image
import numpy as np
from scipy import ndimage

im = np.array(Image.open(r"C:\Temp\imrevitperf\img\a_minus.png").convert("RGB")).astype(int)
# panel region (ghost holes): x 544..856, y 985..1170
sub = im[985:1170, 548:820]
lum = sub.sum(axis=2) / 3.0
# holes are lighter than the base plate; base ~ (214,214,200)
base = np.median(lum)
mask = lum > base + 6
lab, n = ndimage.label(mask)
print("blobs", n, "base", base)
cs = []
for i in range(1, n + 1):
    ys, xs = np.where(lab == i)
    if len(ys) < 80 or len(ys) > 600:
        continue
    cs.append((xs.mean() + 548, ys.mean() + 985, len(ys)))
cs.sort(key=lambda c: (round(c[1] / 8), c[0]))
for c in cs[:40]:
    print("x=%.1f y=%.1f area=%d diam=%.1f" % (c[0], c[1], c[2], 2 * (c[2] / 3.14159) ** 0.5))
ys = sorted(set(round(c[1]) for c in cs))
print("rows y:", ys)
px_per_cm = 312.0 / 120.0
print("px per cm", px_per_cm)

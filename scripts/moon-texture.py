"""由 NASA 的月面照片和激光测高数据生成首页月亮的贴图。平时不用跑，要换尺寸或起伏时才用。

用法：python scripts/moon-texture.py <下载目录>        需要 numpy 和 Pillow，约占 3 GB 内存

下载目录里要有这两个文件，来自 NASA SVS 的 CGI Moon Kit（https://svs.gsfc.nasa.gov/4720）：
  lroc_color_poles_4k.tif    月面颜色
  ldem_16_uint.tif           高程，单位半米

输出到 .vitepress/theme/assets/：
  moon-1200.webp、moon-640.webp   三张灰度图上下拼接：反照率、法线 x 偏移、法线 y 偏移。偏移按 127.5 + v * 180 存，
                                  着色器在 components/MoonCanvas.vue，改这里的系数时要一起改
  moon-full.webp                  打好光的满月，给表盘、二级页头和不支持 WebGL 的浏览器用
"""

import sys
from pathlib import Path

import numpy as np
from PIL import Image

Image.MAX_IMAGE_PIXELS = None
SOURCE = Path(sys.argv[1])
TARGET = Path(__file__).resolve().parent.parent / '.vitepress/theme/assets'
RADIUS = 1737.4  # 月球半径，km
RELIEF = 3.0  # 起伏放大倍数，不放大时晨昏线附近的环形山太淡
OVERSAMPLE = 2

color = np.asarray(Image.open(SOURCE / 'lroc_color_poles_4k.tif').convert('RGB')).astype(np.float32)
color = color @ np.array([0.35, 0.5, 0.15], np.float32)
height = np.asarray(Image.open(SOURCE / 'ldem_16_uint.tif')).astype(np.float32) * 0.5 / 1000

# 高程对东向、北向的坡度
rows, cols = height.shape
latitude = np.pi / 2 - (np.arange(rows) + 0.5) / rows * np.pi
east = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) / (2 * (2 * np.pi / cols) * RADIUS * np.maximum(np.cos(latitude), 0.05)[:, None])
north = -(np.vstack([height[1:], height[-1:]]) - np.vstack([height[:1], height[:-1]])) / (2 * (np.pi / rows) * RADIUS)


def project(size):
    """把经纬度展开图投影成正对地球的圆盘，返回反照率和法线偏移。"""
    m = size * OVERSAMPLE
    y, x = np.mgrid[0:m, 0:m].astype(np.float32)
    x, y = (x + 0.5) / m * 2 - 1, 1 - (y + 0.5) / m * 2
    r = np.sqrt(x * x + y * y)
    # 圆盘外面沿半径方向延伸边缘的颜色，缩小时边缘才不会混进黑色
    k = np.where(r > 0.999, 0.999 / np.maximum(r, 1e-6), 1.0)
    x, y = x * k, y * k
    z = np.sqrt(1 - x * x - y * y)
    lat, lon = np.arcsin(y), np.arctan2(x, z)

    def sample(a):
        h, w = a.shape
        u, v = ((lon / (2 * np.pi) + 0.5) * w - 0.5) % w, np.clip((0.5 - lat / np.pi) * h - 0.5, 0, h - 1.001)
        u0, v0 = np.floor(u).astype(int), np.floor(v).astype(int)
        fu, fv, u1 = u - u0, v - v0, (u0 + 1) % w
        u0 %= w
        return (a[v0, u0] * (1 - fu) + a[v0, u1] * fu) * (1 - fv) + (a[v0 + 1, u0] * (1 - fu) + a[v0 + 1, u1] * fu) * fv

    sin_lat, cos_lat, sin_lon, cos_lon = np.sin(lat), np.cos(lat), np.sin(lon), np.cos(lon)
    up = np.stack([cos_lat * sin_lon, sin_lat, cos_lat * cos_lon], -1)
    to_east = np.stack([cos_lon, 0 * cos_lon, -sin_lon], -1)
    to_north = np.stack([-sin_lat * sin_lon, cos_lat, -sin_lat * cos_lon], -1)
    normal = up - RELIEF * (sample(east)[..., None] * to_east + sample(north)[..., None] * to_north)
    normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
    shrink = lambda a: a.reshape(size, OVERSAMPLE, size, OVERSAMPLE).mean((1, 3))
    return shrink(sample(color)), shrink((normal - up)[..., 0]), shrink((normal - up)[..., 1])


for size, quality in ((1200, 56), (640, 62)):
    albedo, dx, dy = project(size)
    offset = lambda v: np.clip(127.5 + v * 180, 0, 255)
    tiles = np.vstack([np.clip(albedo, 0, 255), offset(dx), offset(dy)]).astype(np.uint8)
    Image.fromarray(tiles).save(TARGET / f'moon-{size}.webp', quality=quality, method=6)

    if size == 1200:
        y, x = np.mgrid[0:size, 0:size]
        r = np.hypot((x + 0.5) / size * 2 - 1, (y + 0.5) / size * 2 - 1)
        light = np.clip(albedo / 200, 0, 1) ** 0.95 * (1 - 0.22 * np.clip(r, 0, 1) ** 6) * 255
        alpha = np.clip((1 - r) * size / 2, 0, 1) * 255
        full = np.stack([light, light * 0.985, light * 0.95, alpha], -1).astype(np.uint8)
        Image.fromarray(full, 'RGBA').resize((560, 560), Image.LANCZOS).save(TARGET / 'moon-full.webp', quality=74, method=6)

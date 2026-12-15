"""Paint an icon from render_icon_passes.py's EXR, in the manner of the game's own painted icons.

The painted icons are dark, with bright edges, thin near-black ink on the outline and along panel
seams, and restrained colour. Ink is drawn where the depth steps (an occluding edge), where the
smooth normal turns sharply (a crease) and, lighter, where the normal map turns sharply (panel
detail), and a rim of ink runs round the silhouette. The colour is graded toward the game's values,
and a model dark enough to sink below the rest is lifted to a floor first. A pale model can be held
under a ceiling the same way, so a white body keeps its shading.

The game's wide vehicle icons are lit renders without ink, edged in soft dark; plain() draws those.

Everything is drawn at the render's resolution, a whole multiple of the icon's, and scaled down.
"""

from pathlib import Path

import cv2
import numpy as np
import OpenEXR

INK = np.array([0.035, 0.037, 0.042], np.float32)  # near-black, a little cool
LUMA = np.array([0.299, 0.587, 0.114], np.float32)
# Neighbouring normals further apart than these angles draw a line.
CREASE_DEG = 38.0
DETAIL_DEG = 55.0
CREASE_INK = 0.75
DETAIL_INK = 0.35
# A depth step longer than this many render pixels draws a line.
CONTOUR_PX = 6.0
# The grade: saturation kept, gamma, an S-curve's share, and the cool floor shadows sit on.
SATURATION = 0.85
GAMMA = 1.12
CONTRAST = 0.45
SHADOW_FLOOR = 0.02
# The least median brightness of an icon's solid pixels. The darkest of the game's own sit near it.
MEDIAN_FLOOR = 32 / 255
# The catalogue icon: its size, its turn (muzzle up and right), and the span of weapon it shows,
# for a rifle and for a heavy weapon, which the game draws a little further out.
SQUARE = 144
SQUARE_TURN = 33.0
SQUARE_SPAN_M = 0.24
HEAVY_SQUARE_SPAN_M = 0.36


def read_passes(path: Path):
    channels = {}
    with OpenEXR.File(str(path), separate_channels=True) as f:
        for part in f.parts:
            channels.update(part.channels)

    def get(name):
        key = next(k for k in channels if k.endswith("." + name) and "Noisy" not in k)
        return channels[key].pixels.astype(np.float32)

    rgba = np.dstack([get(f"Combined.{c}") for c in "RGBA"])
    depth = get("Depth.Z")
    geo = np.dstack([get(f"geo_normal.{c}") for c in "RGB"])
    shading = np.dstack([get(f"Normal.{c}") for c in "XYZ"])
    return rgba, depth, geo, shading


def srgb(x):
    x = np.clip(x, 0, None)
    return np.where(x <= 0.0031308, 12.92 * x, 1.055 * np.power(x, 1 / 2.4) - 0.055)


def grade(rgb):
    lum = rgb @ LUMA
    rgb = lum[..., None] + (rgb - lum[..., None]) * SATURATION
    rgb = np.clip(rgb, 0, 1) ** GAMMA
    rgb = rgb + (rgb * rgb * (3 - 2 * rgb) - rgb) * CONTRAST
    floor = np.array([1.0, 1.04, 1.15], np.float32) * SHADOW_FLOOR
    return floor + rgb * (1 - floor)


def neighbours_differ(alpha, differ):
    """1 where `differ(dy, dx)` holds between a solid pixel and a solid neighbour."""
    out = np.zeros(alpha.shape, np.float32)
    for dy, dx in ((0, 1), (1, 0), (1, 1), (1, -1)):
        both = (alpha > 0.5) & (np.roll(alpha, (dy, dx), axis=(0, 1)) > 0.5)
        out = np.maximum(out, (differ(dy, dx) & both).astype(np.float32))
    return out


def normal_break(n, alpha, degrees):
    cos = np.cos(np.radians(degrees))
    return neighbours_differ(alpha, lambda dy, dx: (n * np.roll(n, (dy, dx), axis=(0, 1))).sum(-1) < cos)


def depth_break(z, alpha, step):
    return neighbours_differ(alpha, lambda dy, dx: np.abs(z - np.roll(z, (dy, dx), axis=(0, 1))) > step)


def graded(rgb, solid, ceiling: float | None = None):
    """The graded display colour, with its exposure raised until its median reaches the floor, or,
    given a ceiling, lowered until its 90th percentile brightness falls under it."""
    def look(k):
        return grade(srgb(rgb * k).astype(np.float32))

    def median(k):
        return float(np.median(look(k)[solid] @ LUMA))

    def bright(k):
        return float(np.percentile(look(k)[solid] @ LUMA, 90))

    k = 1.0
    if ceiling is not None and bright(k) > ceiling:
        lo, hi = 0.2, 1.0
        for _ in range(12):
            mid = (lo + hi) / 2
            lo, hi = (lo, mid) if bright(mid) > ceiling else (mid, hi)
        k = lo
        print(f"[info] exposure lowered x{k:.2f}")
    if median(k) < MEDIAN_FLOOR:
        lo, hi = k, 4.0
        for _ in range(12):
            mid = (lo + hi) / 2
            lo, hi = (mid, hi) if median(mid) < MEDIAN_FLOOR else (lo, mid)
        k = hi
        print(f"[info] exposure lifted x{k:.2f}")
    return look(k)


def paint(exr: Path, m_per_px: float, supersample: int, ceiling: float | None = None) -> np.ndarray:
    """The painted icon at the render's resolution, premultiplied RGBA in 0..1."""
    rgba, z, geo, shading = read_passes(exr)
    a = np.clip(rgba[..., 3], 0, 1)
    rgb = rgba[..., :3] / np.maximum(a, 1e-4)[..., None]

    creases = normal_break(geo, a, CREASE_DEG)
    detail = normal_break(shading, a, DETAIL_DEG) * (1 - creases)
    contours = depth_break(z, a, m_per_px * CONTOUR_PX)
    lines = np.maximum.reduce([creases * CREASE_INK, contours, detail * DETAIL_INK])
    lines = cv2.GaussianBlur(lines, (0, 0), supersample * 0.35)

    col = graded(rgb, a > 0.9, ceiling)
    col = col * (1 - lines[..., None]) + INK * lines[..., None]
    return rimmed(col, a, supersample * 1.4, supersample * 0.4, 1.0)


def plain(exr: Path, supersample: int, ceiling: float | None = None) -> np.ndarray:
    """The render graded without ink, in a soft dark rim, premultiplied RGBA in 0..1."""
    rgba, _, _, _ = read_passes(exr)
    a = np.clip(rgba[..., 3], 0, 1)
    rgb = rgba[..., :3] / np.maximum(a, 1e-4)[..., None]
    col = graded(rgb, a > 0.9, ceiling)
    return rimmed(col, a, supersample * 1.2, supersample * 0.6, 0.7)


def rimmed(col, a, radius: float, blur: float, strength: float) -> np.ndarray:
    """Ink just outside the silhouette."""
    r = max(1, round(radius))
    grown = cv2.dilate(a, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * r + 1, 2 * r + 1)))
    grown = cv2.GaussianBlur(grown, (0, 0), blur) * strength
    out_a = np.maximum(a, grown)
    col = (col * a[..., None] + INK * (out_a - a)[..., None]) / np.maximum(out_a, 1e-4)[..., None]
    return np.dstack([np.clip(col, 0, 1) * out_a[..., None], out_a]).astype(np.float32)


def over(top: np.ndarray, bottom: np.ndarray) -> np.ndarray:
    """Premultiplied `top` laid over `bottom`."""
    return top + bottom * (1 - top[..., 3:4])


def fit(img: np.ndarray, width: int, height: int) -> np.ndarray:
    return cv2.resize(img, (width, height), interpolation=cv2.INTER_AREA)


def busiest(img: np.ndarray, side: float) -> tuple[float, float]:
    """Centre of the side-by-side window holding the most drawn detail, as a painter frames the
    action rather than a plain stretch of barrel or blade."""
    a = img[..., 3]
    lum = img[..., :3] @ LUMA
    detail = np.hypot(cv2.Sobel(lum, cv2.CV_32F, 1, 0, ksize=3), cv2.Sobel(lum, cv2.CV_32F, 0, 1, ksize=3))
    n = max(3, int(round(side)) | 1)
    density = cv2.blur(detail * (a > 0.5), (n, n), borderType=cv2.BORDER_CONSTANT)
    density[a < 0.5] = 0
    cy, cx = np.unravel_index(np.argmax(density), density.shape)
    return float(cy), float(cx)


def catalogue_square(img: np.ndarray, m_per_px: float, span_m: float | None = SQUARE_SPAN_M,
                     centre: bool = False, turn_deg: float = SQUARE_TURN) -> np.ndarray:
    """The square catalogue icon: a close crop on the weapon's busiest stretch, or its centred
    silhouette when `centre` is set, turned by `turn_deg`. With no `span_m` the square fits the
    whole silhouette, which only a centred crop can show, so it centres too."""
    if centre or span_m is None:
        ys, xs = np.where(img[..., 3] > 0.5)
        cy = float(ys.min() + ys.max()) / 2.0
        cx = float(xs.min() + xs.max()) / 2.0
        if span_m is None:
            side = max(16.0, float(max(ys.max() - ys.min(), xs.max() - xs.min())) * 1.12)
        else:
            side = span_m / m_per_px
    else:
        side = span_m / m_per_px
        cy, cx = busiest(img, side)
    turn = cv2.getRotationMatrix2D((cx, cy), turn_deg, 1.0)
    turn[0, 2] += side / 2 - cx
    turn[1, 2] += side / 2 - cy
    n = int(round(side))
    crop = cv2.warpAffine(img, turn, (n, n), flags=cv2.INTER_CUBIC, borderMode=cv2.BORDER_CONSTANT, borderValue=0)
    return fit(np.clip(crop, 0, 1), SQUARE, SQUARE)


def disabled(img: np.ndarray, brightness: float) -> np.ndarray:
    out = img.copy()
    out[..., :3] = ((img[..., :3] @ LUMA) * brightness)[..., None]
    return out


def save(img: np.ndarray, path: Path) -> None:
    straight = img.copy()
    straight[..., :3] = img[..., :3] / np.maximum(img[..., 3:], 1e-4)
    out = (np.clip(straight, 0, 1) * 255 + 0.5).astype(np.uint8)
    path.parent.mkdir(parents=True, exist_ok=True)
    if not cv2.imwrite(str(path), cv2.cvtColor(out, cv2.COLOR_RGBA2BGRA)):
        raise SystemExit(f"Could not write {path}")

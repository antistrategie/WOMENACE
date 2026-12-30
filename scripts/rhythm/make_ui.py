# /// script
# requires-python = ">=3.11"
# dependencies = ["numpy", "pillow"]
# ///
"""Draws the rhythm game's pictures: the speaker frame round the lanes, the cones, the notes, the
lights, what floats in the air and what a hit throws off, the curtain and the song list's icons.

    uv run scripts/rhythm/make_ui.py [--art <dir>]

It writes to unity/Assets/UI/rhythm/, and the curtain and the air to assets/textures/rhythm/. Everything is drawn here except the backgrounds and Yoohee's
picture, which are the GFL2 client's own. --art names a folder holding those as PNGs, exported with
`scripts/support_team/gfl2_client.py texture`, and is only needed to make them again:

    Img_AuditionGame_Bg1, Img_AuditionGame_Bg2, BG_White_Backstage_Day_01, Avatar_Whole_YooHeeSSR

UI Toolkit cannot add light to what is under it, so a glow is drawn as its colour at the opacity of
its brightness. Over the dark lanes the two look the same.
"""

import argparse
import math
import pathlib

import numpy as np
from PIL import Image, ImageChops, ImageDraw, ImageFilter

ROOT = pathlib.Path(__file__).resolve().parents[2]
OUT = ROOT / "unity/Assets/UI/rhythm"
# What the code draws with itself, and so loads as a texture.
CLOTH = ROOT / "assets/textures/rhythm"

SHELL, INK, ORANGE = (241, 238, 246), (12, 10, 18), (255, 91, 31)
OVER = 4  # how much larger shapes are drawn, to smooth their edges


def save(name, picture):
    OUT.mkdir(parents=True, exist_ok=True)
    picture.save(OUT / f"{name}.png", optimize=True)
    print(f"{name}.png  {picture.width} x {picture.height}")


def ramp(size, stops, down=True):
    """A picture filled with colours running down it, or across it."""
    w, h = size
    at = np.linspace(0, 1, h if down else w)
    where = [s[0] for s in stops]
    line = np.stack([np.interp(at, where, [s[1][c] for s in stops]) for c in range(4)], -1)
    grid = np.repeat(line[:, None] if down else line[None], w if down else h, 1 if down else 0)
    return Image.fromarray(np.clip(grid, 0, 255).astype(np.uint8), "RGBA")


def mask(size, draw):
    """A shape's coverage. draw is given an ImageDraw on a sheet OVER times the size."""
    big = Image.new("L", (size[0] * OVER, size[1] * OVER))
    draw(ImageDraw.Draw(big))
    return big.resize(size, Image.LANCZOS)


def polygon(size, scale, points):
    return mask(size, lambda d: d.polygon([(x * scale * OVER, y * scale * OVER) for x, y in points], fill=255))


def disc(size, scale, x, y, r):
    k = scale * OVER
    return mask(size, lambda d: d.ellipse([(x - r) * k, (y - r) * k, (x + r) * k, (y + r) * k], fill=255))


def put(picture, fill, shape):
    """Lays a colour or a picture over another through a shape."""
    if isinstance(fill, tuple):
        fill = Image.new("RGBA", picture.size, fill if len(fill) == 4 else (*fill, 255))
    fill = fill.copy()
    alpha = np.asarray(fill.getchannel("A"), float) * np.asarray(shape, float) / 255
    fill.putalpha(Image.fromarray(alpha.astype(np.uint8)))
    picture.alpha_composite(fill)


def bleed(picture, colour):
    """Gives the clear parts a colour, which filtering and compression mix into the edges."""
    a = np.asarray(picture).copy()
    a[a[..., 3] == 0, :3] = colour
    return Image.fromarray(a, "RGBA")


def cut(x, y, w, h, k):
    """A box with its corners cut."""
    return [(x + k, y), (x + w - k, y), (x + w, y + k), (x + w, y + h - k), (x + w - k, y + h),
            (x + k, y + h), (x, y + h - k), (x, y + k)]


def frame():
    """The speaker cabinet, 460 units wide. The rails run any height, and the base is 212 high."""
    s = 2
    half = [((38, 0), (49, 0), SHELL), ((49, 0), (52, 0), ORANGE)]
    rails = Image.new("RGBA", (460 * s, 32), (0, 0, 0, 0))
    put(rails, (9, 11, 16, 247), polygon(rails.size, s, [(52, 0), (408, 0), (408, 16), (52, 16)]))
    for (a, _), (b, _), colour in half:
        for x0, x1 in ((a, b), (460 - b, 460 - a)):
            put(rails, (228, 226, 236) if colour is SHELL else colour, polygon(rails.size, s, [(x0, 0), (x1, 0), (x1, 16), (x0, 16)]))
    save("frame_rails", bleed(rails, SHELL))

    base = Image.new("RGBA", (460 * s, 212 * s), (0, 0, 0, 0))
    # Numbers are down from the base's own top, which is 508 down the screen.
    dark = [(52, 0), (408, 0), (408, 12), (438, 52), (438, 212), (22, 212), (22, 52), (52, 12)]
    put(base, (9, 11, 16, 247), polygon(base.size, s, dark))
    for flip in (False, True):
        def side(points):
            return polygon(base.size, s, [(460 - x if flip else x, y) for x, y in points])
        put(base, (228, 226, 236), side([(38, 0), (49, 0), (49, 10), (18, 52), (8, 52), (8, 40), (38, 0)]))
        put(base, ORANGE, side([(49, 0), (52, 0), (52, 11), (49, 11)]))
    shell = ramp(base.size, [(0, (251, 250, 255, 255)), (.52, (251, 250, 255, 255)), (.86, (207, 202, 221, 255)), (1, (169, 163, 189, 255))])
    put(base, shell, polygon(base.size, s, [(8, 52), (40, 52), (62, 90), (398, 90), (420, 52), (452, 52), (452, 212), (8, 212)]))
    put(base, ORANGE, polygon(base.size, s, [(62, 90), (398, 90), (398, 94), (62, 94)]))
    put(base, (21, 18, 30), polygon(base.size, s, cut(56, 100, 348, 74, 14)))
    save("frame_base", bleed(base, SHELL))


def cones():
    """One key: its ring, the ring as it lights, and the cone that is pushed in. 68 units across."""
    s, size, c = 3, (204, 204), 34
    ring = Image.new("RGBA", size, (0, 0, 0, 0))
    put(ring, (*INK, 255), disc(size, s, c, c + .5, 33.5))
    put(ring, ramp(size, [(0, (255, 255, 255, 255)), (1, (183, 176, 204, 255))]), disc(size, s, c, c, 31))
    put(ring, ORANGE, disc(size, s, c, c, 23.6))
    save("cone_ring", bleed(ring, INK))
    lit = Image.new("RGBA", size, (0, 0, 0, 0))
    put(lit, (255, 255, 255, 255), disc(size, s, c, c, 31))
    put(lit, (255, 212, 138, 255), disc(size, s, c, c, 23.6))
    save("cone_lit", bleed(lit, (255, 212, 138)))
    y, x = np.mgrid[0:size[1], 0:size[0]] / s
    r = np.hypot(x - c, y - c - 2) / 17.4
    shade = np.stack([np.interp(r, [0, .45, 1], v) for v in ((58, 21, 5), (52, 18, 4), (72, 30, 9))] + [np.full(r.shape, 255.)], -1)
    push = Image.new("RGBA", size, (0, 0, 0, 0))
    put(push, Image.fromarray(shade.astype(np.uint8), "RGBA"), disc(size, s, c, c, 17.4))
    r = np.hypot(x - c + 2, y - c + 2.6) / 8
    cap = np.stack([np.interp(r, [0, 1], v) for v in ((150, 28), (142, 24), (172, 38))] + [np.full(r.shape, 255.)], -1)
    put(push, Image.fromarray(cap.astype(np.uint8), "RGBA"), disc(size, s, c, c, 6.6))
    save("cone_push", bleed(push, (5, 4, 9)))


def notes():
    """The two notes, 66 by 18 units, white for the outer lanes and orange for the inner."""
    s, size = 3, (200, 56)
    for name, top, middle, low, mark in (
            ("note_outer", (255, 255, 255), (241, 238, 248), (158, 156, 200), INK),
            ("note_inner", (255, 178, 122), (255, 116, 50), (214, 58, 8), (58, 13, 0))):
        note = Image.new("RGBA", size, (0, 0, 0, 0))
        k = size[0] / 66
        put(note, ramp(size, [(0, (*top, 255)), (.3, (*middle, 255)), (1, (*low, 255))]), polygon(size, k, cut(0, 0, 66, size[1] / k, 5)))
        put(note, (255, 255, 255, 255), polygon(size, k, [(6, 1.5), (60, 1.5), (60, 3.5), (6, 3.5)]))
        put(note, (*mark, 255), polygon(size, k, [(24, 9), (42, 9), (42, 12), (24, 12)]))
        save(name, bleed(note, middle))


def lights():
    """White lights, which the stylesheet and the code give their colours."""
    y, x = np.mgrid[0:128, 0:128]
    r = np.clip(np.hypot(x - 63.5, y - 63.5) / 64, 0, 1)
    save("glow", white(np.interp(r, [0, .12, .3, .55, 1], [1, .8, .4, .13, 0])))
    y, x = np.mgrid[0:768, 0:256]
    down, off = y / 767, np.abs(x - 127.5) / 127.5
    wide = .05 + .87 * down
    save("beam", white((1 - np.clip(off / wide, 0, 1)) ** 1.4 * np.interp(down, [0, .08, .6, 1], [.9, .75, .28, 0])))
    save("key_light", white(np.repeat(np.linspace(0, 1, 256)[:, None] ** 1.3, 8, 1)))
    save("shade_down", white(np.repeat(np.linspace(0, 1, 256)[:, None] ** .8, 8, 1)))
    save("shade_right", white(np.repeat(np.sin(np.linspace(0, np.pi / 2, 256))[None], 8, 0)))
    # Cut into nine by the stylesheet, so its size has to be one Unity does not change on import.
    plate = Image.new("RGBA", (128, 128), (255, 255, 255, 0))
    put(plate, (255, 255, 255, 255), polygon(plate.size, 2, [(0, 0), (50, 0), (64, 14), (64, 64), (14, 64), (0, 50)]))
    save("plate", bleed(plate, (255, 255, 255)))
    # The life meter's bars, 50 of them, each with its gap over it. 12 by 500 units.
    bars = np.zeros((1000, 24))
    for i in range(50):
        bars[i * 20 + 8:i * 20 + 20] = 1
    save("life_bars", white(bars))


def air():
    """What floats in the air and what a hit throws off, one white picture for each kind on one sheet.
    RhythmAir has the places."""
    sheet = np.zeros((256, 512))
    # Light falling in: narrow where it comes from, soft at its sides and gone before its end.
    y, x = np.mgrid[0:256, 0:128]
    down, off = y / 255, np.abs(x - 63.5) / 63.5
    wide = .05 + .87 * down
    sheet[:, :128] = np.clip(1 - off / wide, 0, 1) ** 1.6 * np.interp(down, [0, .1, .45, .8, 1], [.6, 1, .72, .3, 0])
    # A lamp out of focus: an even disc, a little brighter at its rim.
    y, x = np.mgrid[0:128, 0:128]
    r = np.hypot(x - 63.5, y - 63.5) / 60
    sheet[:128, 128:256] = np.interp(r, [0, .7, .9, .955, 1, 1.03], [.5, .56, .8, .92, .35, 0])
    # A glint: four long thin arms, and a small round light in the middle.
    x, y = np.abs(x - 63.5) / 62, np.abs(y - 63.5) / 62
    arms = np.maximum(np.clip(1 - x, 0, 1) ** 2.2 * np.exp(-(y / (.012 + .05 * np.clip(1 - x, 0, 1) ** 3)) ** 2),
                      np.clip(1 - y, 0, 1) ** 2.2 * np.exp(-(x / (.012 + .05 * np.clip(1 - y, 0, 1) ** 3)) ** 2))
    sheet[:128, 256:384] = np.clip(arms * 1.25 + np.exp(-(np.hypot(x, y) / .13) ** 2) + .28 * np.exp(-(np.hypot(x, y) / .3) ** 2), 0, 1)
    # A speck of dust, all but its middle a faint light.
    y, x = np.mgrid[0:64, 0:64]
    sheet[128:192, 128:192] = np.interp(np.hypot(x - 31.5, y - 31.5) / 31, [0, .2, .36, .62, 1], [1, 1, .42, .12, 0])
    # Paper. The code draws the middle half of it, so its edges stay hard. It stops short of its neighbours,
    # which would show it along their own edges.
    sheet[136:184, 200:248] = 1
    # A soft light that is gone before the edge of its picture.
    y, x = np.mgrid[0:128, 0:128]
    r = np.hypot(x - 63.5, y - 63.5) / 62
    sheet[:128, 384:512] = np.clip(np.exp(-(r / .42) ** 2) - np.exp(-(1 / .42) ** 2), 0, 1)
    # A ring, sharp outside and trailing off inwards.
    sheet[128:256, 384:512] = np.clip(np.where(r > .86, np.exp(-((r - .86) / .035) ** 2), np.maximum(np.exp(-((r - .86) / .05) ** 2), .04 * np.exp((r - .86) / .2))), 0, 1)
    # A note lit up: its shape in the middle and the light round it, 76 by 18 of 128 by 64.
    y, x = np.mgrid[0:64, 0:128]
    x, y = np.abs(x - 63.5), np.abs(y - 31.5)
    x, y = np.maximum(x - 34, 0), np.maximum(y - 5, 0)
    away = np.hypot(x, y) - 4
    sheet[128:192, 256:384] = np.where(away < 0, 1, .7 * np.exp(-away / 5)) * np.clip((21 - away) / 9, 0, 1)
    # A spark flying to the right: a bright head and a tail that thins out behind it, in a faint glow.
    y, x = np.mgrid[0:32, 0:128]
    along, off = (x - 4) / 118, np.abs(y - 15.5)
    wide = np.where(along < .78, np.clip(along / .78, 0, 1) ** 1.1, np.sqrt(np.clip(1 - ((along - .78) / .22) ** 2, 0, 1)))
    core = np.exp(-(off / (.3 + 3.1 * wide)) ** 2.4) * np.clip(wide * 1.3, 0, 1)
    sheet[192:224, 256:384] = np.maximum(core, .36 * wide * np.exp(-(off / (.6 + 7 * wide)) ** 2)) * np.clip((15 - off) / 4, 0, 1)
    CLOTH.mkdir(parents=True, exist_ok=True)
    picture = white(sheet)
    picture.save(CLOTH / "air.png", optimize=True)
    print(f"air.png  {picture.width} x {picture.height}")


def curtain():
    """One half of the curtain, hung from its left edge, which the code mirrors for the other half. It is
    as bright as it can be, and the code gives it its colour: compression would show in dark cloth."""
    size, folds = 1024, 10
    v, u = np.mgrid[0:size, 0:size] / (size - 1)
    # The folds are not all as wide as each other, and drift a little on their way down.
    at = folds * (u + .016 * np.sin(5.1 * u * math.pi + .6) + .009 * np.sin(13.7 * u * math.pi + 2)
                  + .012 * v * np.sin(9.3 * u * math.pi + 1.1))
    # Round where a fold comes forward and sharp where it goes back, with smaller ones that open towards
    # the foot.
    deep = np.abs(np.sin(math.pi * at)) ** .72 + (.1 + .16 * v) * np.sin(2 * math.pi * (at * 2.0 + .23 * np.sin(4 * u * math.pi)))
    slope = np.gradient(deep, axis=1) * size / folds / 3.2
    lit = .5 + .5 * np.clip((.62 - .78 * slope) / np.sqrt(1 + slope ** 2), -1, 1)
    lit = lit * (.3 + .7 * np.clip(deep, 0, 1) ** .8)
    lit *= np.interp(v, [0, .12, .5, .85, 1], [.55, .8, 1, .92, .7])
    lit *= 1 + np.random.default_rng(3).normal(0, .022, lit.shape)
    # The leading edge is hemmed.
    lit *= np.interp(u, [0, .975, .982, .99, 1], [1, 1, .55, .95, .5])
    lit = np.clip(lit / np.percentile(lit, 99.7), 0, 1)
    # The light catches the cloth a little greener than its shadows.
    colour = np.stack([lit ** 1.12, lit, lit ** .93], -1)
    CLOTH.mkdir(parents=True, exist_ok=True)
    picture = Image.fromarray((colour * 255).astype(np.uint8), "RGB")
    picture.save(CLOTH / "curtain.png", optimize=True)
    print(f"curtain.png  {size} x {size}")


def white(alpha):
    out = np.full((*alpha.shape, 4), 255, np.uint8)
    out[..., 3] = np.clip(alpha * 255, 0, 255).astype(np.uint8)
    return Image.fromarray(out, "RGBA")


def hands():
    """The left hand as it lies on the keys, for How to play, which turns it round for the right one. The
    two fingers that play are in the colours of their lanes. 152 by 192 units, the tips at the top."""
    s, size = 3, (456, 576)
    k = s * OVER

    def limb(points):
        """A finger: a line of circles, each as wide as is given, run together."""
        def draw(d):
            for (x0, y0, r0), (x1, y1, r1) in zip(points, points[1:]):
                for i in range(61):
                    t = i / 60
                    x, y, r = x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, r0 + (r1 - r0) * t
                    d.ellipse([(x - r) * k, (y - r) * k, (x + r) * k, (y + r) * k], fill=255)
        return draw

    skin, edge = (92, 118, 127), (9, 13, 16)
    palm = [(36, 130, 20), (62, 127, 22), (88, 132, 19), (92, 156, 18), (64, 166, 34), (42, 156, 18), (36, 130, 20)]
    wrist, thumb = [(64, 160, 32), (66, 200, 29)], [(88, 160, 17), (114, 142, 13), (130, 118, 10.5)]
    fingers = [([(27, 134, 11), (15, 106, 10), (9, 86, 8.5)], skin),
               ([(45, 126, 12), (36, 86, 11), (32, 54, 9.5)], skin),
               ([(67, 122, 12), (64, 76, 11.5), (63, 36, 10)], SHELL),
               ([(90, 126, 12), (98, 84, 11), (102, 47, 9.5)], ORANGE)]
    hand = Image.new("RGBA", size, (0, 0, 0, 0))
    # Each finger has a dark edge, which is what keeps it apart from the next.
    for points, colour in fingers:
        put(hand, edge, mask(size, limb([(x, y, r + 1.8) for x, y, r in points])))
        put(hand, colour, mask(size, limb(points)))
    # The rest is one shape over the knuckles, blurred and cut again to round the corners where its parts meet.
    whole = Image.new("L", size)
    for part in (palm, wrist, thumb):
        whole = ImageChops.lighter(whole, mask(size, limb(part)))
    put(hand, skin, whole.filter(ImageFilter.GaussianBlur(9)).point([max(0, min(255, (v - 118) * 13)) for v in range(256)]))
    save("hand", bleed(hand, skin))


def glyphs():
    """The song list's icons: one for each buff a dance gives, the lock, and a plus and a tick for the
    setlist. Then the headphones of How to play. All are white, for a tint."""
    size, k = (64, 64), 64 / 32 * OVER

    def glyph(name, draw):
        cover = mask(size, draw)
        white = Image.new("RGBA", size, (255, 255, 255, 0))
        white.putalpha(cover)
        save("glyph_" + name, white)

    def shape(d, points, fill=255):
        d.polygon([(x * k, y * k) for x, y in points], fill=fill)

    def round_(d, x, y, r, fill=255):
        d.ellipse([(x - r) * k, (y - r) * k, (x + r) * k, (y + r) * k], fill=fill)

    def box(d, x0, y0, x1, y1, fill=255):
        d.rectangle([x0 * k, y0 * k, x1 * k, y1 * k], fill=fill)

    def accuracy(d):
        round_(d, 16, 16, 11.5)
        round_(d, 16, 16, 9, 0)
        for x0, y0, x1, y1 in ((14.9, 1.5, 17.1, 10.5), (14.9, 21.5, 17.1, 30.5), (1.5, 14.9, 10.5, 17.1), (21.5, 14.9, 30.5, 17.1)):
            box(d, x0, y0, x1, y1)
        round_(d, 16, 16, 2)

    def drop(d, x, y, r):
        """A drop with its round end at x, y."""
        tip, lean = 2.5 * r, math.acos(1 / 2.5)
        side = [(x + s * math.sin(lean) * r, y - math.cos(lean) * r) for s in (-1, 1)]
        round_(d, x, y, r)
        shape(d, [side[0], (x, y - tip), side[1]])

    def damage(d):
        drop(d, 11, 15.5, 5.4)
        drop(d, 21, 23, 6.6)

    def shield(d):
        side = [(16, 2), (20.5, 5), (28, 6.5), (27.6, 16), (24.5, 23), (16, 30)]
        shape(d, side + [(32 - x, y) for x, y in reversed(side)])
        inner = [(16, 6.2), (20, 8.5), (24.6, 9.5), (24.2, 15.6), (21.8, 20.9), (16, 25.8)]
        shape(d, inner, 0)

    def penetration(d):
        # A round on its way through a plate, which breaks where it comes out.
        for flip in (1, -1):
            at = lambda x, y: (x, 16 + flip * y)
            shape(d, [at(16, -15), at(20.5, -15), at(20.5, -10.5), at(18.6, -8.2), at(16, -8.6)])
            shape(d, [at(23, -8.4), at(29.5, -13.2), at(26.2, -6.2)])
            shape(d, [at(6.5, 0), at(6.5, -5), at(14, -5), at(20, -4), at(25, -2.2), at(28.5, 0)])
        box(d, 1.5, 11, 4.5, 21)

    def suppression(d):
        for x, y, r in ((6.5, 4, .8), (25.5, 4, .8), (16, 6, 1.15)):
            shape(d, [(x + r * u, y + r * v) for u, v in ((-2.4, 0), (2.4, 0), (2.4, 10), (6, 10), (0, 19), (-6, 10), (-2.4, 10))])

    def hourglass(d):
        box(d, 6, 2, 26, 5)
        box(d, 6, 27, 26, 30)
        shape(d, [(8, 6.5), (24, 6.5), (24, 9), (17.6, 16), (24, 23), (24, 25.5), (8, 25.5), (8, 23), (14.4, 16), (8, 9)])
        shape(d, [(10.6, 7), (21.4, 7), (21.4, 9.4), (10.6, 9.4)], 0)
        shape(d, [(16, 17.8), (21.2, 23.4), (10.8, 23.4)], 0)

    def star(d):
        shape(d, [(16 + r * math.sin(i * math.pi / 5), 17.4 - r * math.cos(i * math.pi / 5)) for i in range(10) for r in ((15, 6.6)[i % 2],)])

    def lock(d):
        round_(d, 16, 11, 8)
        round_(d, 16, 11, 5, 0)
        box(d, 5, 11, 27, 15, 0)
        box(d, 8, 11, 11, 15)
        box(d, 21, 11, 24, 15)
        box(d, 5, 14, 27, 29)
        round_(d, 16, 20, 2.3, 0)
        box(d, 14.9, 20, 17.1, 25, 0)

    def plus(d):
        box(d, 13.5, 4, 18.5, 28)
        box(d, 4, 13.5, 28, 18.5)

    def tick(d):
        shape(d, [(3.5, 16.5), (7.1, 12.9), (13, 18.8), (24.9, 6.9), (28.5, 10.5), (13, 26)])

    def headphones(d):
        round_(d, 16, 16, 13)
        round_(d, 16, 16, 10, 0)
        box(d, 0, 17, 32, 32, 0)
        for x in (2.5, 22.5):
            d.rounded_rectangle([x * k, 16 * k, (x + 7) * k, 28 * k], radius=2.4 * k, fill=255)

    for name, draw in (("accuracy", accuracy), ("damage", damage), ("damagereduction", shield),
                       ("armourpenetration", penetration), ("suppression", suppression),
                       ("actionpoints", hourglass), ("criticalchance", star), ("lock", lock),
                       ("plus", plus), ("tick", tick), ("headphones", headphones)):
        glyph(name, draw)


def art(folder):
    """The GFL2 client's own pictures. The stage is the one in its dance game, where the sky is a
    picture behind it. The sky is blurred until nothing in it has an edge, and brought down to dusk."""
    sky = Image.open(folder / "Img_AuditionGame_Bg1.png").convert("RGB").resize((1024, 512), Image.LANCZOS)
    sky = np.asarray(sky.filter(ImageFilter.GaussianBlur(14)), float) / 255
    save("sky", Image.fromarray(np.clip(sky ** 1.25 * np.array([.62, .62, .85]) * 255, 0, 255).astype(np.uint8)))
    stage = Image.open(folder / "Img_AuditionGame_Bg2.png").convert("RGBA").resize((2048, 512), Image.LANCZOS)
    save("stage", bleed(stage, (12, 9, 10)))
    save("backstage", Image.open(folder / "BG_White_Backstage_Day_01.png").convert("RGB"))
    figure = Image.open(folder / "Avatar_Whole_YooHeeSSR.png").convert("RGBA")
    figure = figure.crop(figure.getchannel("A").getbbox())
    side = max(figure.size)
    square = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    square.alpha_composite(figure, ((side - figure.width) // 2, side - figure.height))
    save("yoohee", bleed(square.resize((1536, 1536), Image.LANCZOS), (40, 34, 38)))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--art", type=pathlib.Path, help="folder of the GFL2 pictures, to make those again")
    options = parser.parse_args()
    for part in (frame, cones, notes, lights, air, curtain, hands, glyphs):
        part()
    if options.art:
        art(options.art)

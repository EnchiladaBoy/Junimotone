#!/usr/bin/env python3
"""
Draws Junimotone's artwork and writes it to ../assets. Run it again after changing anything here:

    python3 art/make.py

Everything is drawn here from scratch, pixel by pixel; nothing is taken from the game's files.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from pixel import Canvas, mix  # noqa: E402

ASSETS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'assets')

# Colours
INK = '#3b2212'          # outlines of wooden and metal things
GREEN = dict(spec='#e6ffb8', light='#a9ee62', base='#6fd13e', shade='#43ad3c', dark='#2c8742', ink='#1d4a2c')
PURPLE = dict(spec='#f3dcff', light='#d59cff', base='#b06cf0', shade='#8548cf', dark='#6535a8', ink='#3a1f66')
YELLOW = dict(spec='#fffbd0', light='#ffe977', base='#ffcf3a', shade='#f0a224', dark='#c97a1c', ink='#6b3d0c')
BLUE = dict(spec='#e2f6ff', light='#9adcff', base='#58b6f5', shade='#3a8de0', dark='#2d68b8', ink='#1b3566')
RED = dict(spec='#ffe3da', light='#ff9d8a', base='#f2644f', shade='#d1423e', dark='#a52f3a', ink='#5c1826')


def sprite(rows, palette):
    c = Canvas(max(len(r) for r in rows), len(rows))
    c.sprite(rows, palette)
    return c


# ---------------------------------------------------------------------------------------------------------
# The junimo
# ---------------------------------------------------------------------------------------------------------
def junimo_body(c, cx, cy, rx, ry, pal):
    """The round body, lit from the top left. Wider low down and flatter underneath, like an apple."""
    for y in range(int(cy - ry) - 1, int(cy + ry) + 2):
        for x in range(int(cx - rx) - 2, int(cx + rx) + 3):
            dx, dy = x + 0.5 - cx, y + 0.5 - cy
            w = rx * (1.0 + 0.08 * dy / ry)
            h = ry * (1.0 if dy < 0 else 0.92)
            if (dx / w) ** 2 + (dy / h) ** 2 > 1.0:
                continue
            t = (dx / rx) * 0.55 + (dy / ry) * 0.8
            c.put(x, y, pal['light'] if t < -0.6 else pal['base'] if t < 0.3 else pal['shade'] if t < 0.8 else pal['dark'])


def junimo(pal, r=13, face=True, arms='up', key=False):
    """
    A junimo on its own see-through canvas, outlined. Returns (canvas, anchors): the anchors are the two
    hands, the feet line and the body's middle, in the canvas's pixels.
    """
    rx, ry = r, r * 0.93
    pad = r + 6
    c = Canvas(int(2 * rx + 2 * pad), int(2 * ry + 2 * pad))
    cx, cy = c.w // 2, pad + int(ry) + 2
    ink = pal['ink']
    limb = max(1, round(r / 7))

    # Legs and feet go behind the body.
    legs = Canvas(c.w, c.h)
    foot_y = int(cy + ry * 0.92) + max(2, r // 4)
    for side in (-1, 1):
        lx = cx + side * int(rx * 0.42) - (limb if side < 0 else 0)
        legs.rect(lx, int(cy + ry * 0.6), limb, foot_y - int(cy + ry * 0.6), ink)
        legs.rect(lx - (limb if side < 0 else 0), foot_y - limb, limb * 2, limb, ink)
    c.blit(legs)

    # The stem and its leaf.
    top = Canvas(c.w, c.h)
    stem_h = max(2, r // 3)
    stem_top = int(cy - ry) - stem_h + 1
    top.rect(cx - limb // 2 - (limb % 2 == 0), stem_top, limb, stem_h + 1, '#8a5a2b')
    lw, lh = max(2.0, r * 0.36), max(1.2, r * 0.2)
    leaf_cx, leaf_cy = cx + limb / 2 + lw - 0.5, stem_top - lh * 0.2
    top.ellipse(leaf_cx, leaf_cy, lw, lh, pal['base'])
    top.ellipse(leaf_cx - lw * 0.15, leaf_cy - lh * 0.35, lw * 0.6, lh * 0.45, pal['light'])
    c.blit(top.outlined(ink))

    # A wind-up key in its back, because this one runs by itself.
    if key:
        k = sprite(KEY, KEY_PAL)
        c.blit(k, cx - int(rx) - k.w + 3, cy + int(ry * 0.5) - k.h // 2)

    # The body.
    body = Canvas(c.w, c.h)
    junimo_body(body, cx, cy, rx, ry, pal)
    if r >= 8:
        body.ellipse(cx - rx * 0.46, cy - ry * 0.55, max(1.2, r * 0.2), max(0.8, r * 0.12), pal['spec'])
    if face:
        eye_w = max(1, round(r / 6))
        eye_h = max(2, round(r / 3.2))
        gap = max(2, round(r * 0.36))
        eye_y = int(cy - ry * 0.3)
        for side in (-1, 1):
            ex = cx + (gap if side > 0 else -gap - eye_w)
            body.rect(ex, eye_y, eye_w, eye_h, '#1a1220')
            if r >= 8:
                body.put(ex, eye_y, '#ffffff')
            if r >= 10:
                # rosy cheeks
                chx = cx + side * int(rx * 0.66) - (1 if side > 0 else 2)
                body.rect(chx, eye_y + eye_h + 1, 3, 2, mix(pal['base'], '#ff8fa0', 0.8))
        if r >= 12:
            # a small smile
            my = eye_y + eye_h + 1
            body.put(cx - 2, my, ink)
            body.put(cx - 1, my + 1, ink)
            body.put(cx, my + 1, ink)
            body.put(cx + 1, my, ink)
    c.blit(body.outlined(ink))

    # Arms, over the body's outline.
    shoulder_y = cy + int(ry * 0.1)
    hands = {}
    for side, name in ((-1, 'left'), (1, 'right')):
        sx = cx + side * int(rx * 0.98) - (limb if side < 0 else 0)
        if arms == 'up':
            hx, hy = sx + side * max(3, r // 3), shoulder_y - max(4, int(r * 0.62))
        elif arms == 'out':
            hx, hy = sx + side * max(3, int(r * 0.45)), shoulder_y - 1
        else:
            hx, hy = sx + side * max(2, r // 4), shoulder_y + max(3, r // 3)
        c.line(sx, shoulder_y, hx, hy, ink, max(1, limb - 1))
        hands[name] = (hx, hy)
    return c, dict(left=hands['left'], right=hands['right'], feet=foot_y, cx=cx, cy=cy, top=stem_top)


# ---------------------------------------------------------------------------------------------------------
# Things it carries
# ---------------------------------------------------------------------------------------------------------
PICKAXE = [
    '...ooooooo....',
    '..osssSSSSoo..',
    '.osSSSSSSSSSo.',
    '..oooooobSSSSo',
    '.......obboSSo',
    '......obbo.oSo',
    '.....obbo..oSo',
    '....obbo...oso',
    '...obbo....oso',
    '..obbo......o.',
    '.obbo.........',
    'obbo..........',
    'oBo...........',
    '.o............',
]
PICKAXE_PAL = {'o': INK, 's': '#8fa3b8', 'S': '#d8e4ee', 'b': '#b5762e', 'B': '#8a5320'}

KEY = [
    '.ooo......',
    'oYYYo.....',
    'oYoYo.....',
    'oYyYo.....',
    '.oYyooooo.',
    '.oYYyyyyo.',
    '.oYyooooo.',
    'oYyYo.....',
    'oYoYo.....',
    'oyyyo.....',
    '.ooo......',
]
KEY_PAL = {'o': INK, 'Y': '#ffd447', 'y': '#e89f1e'}

SWORD = [
    '...........oo.',
    '..........owwo',
    '.........owWso',
    '........owWso.',
    '.......owWso..',
    '......owWso...',
    '.....owWso....',
    '.o..owWso.....',
    'ogoowWso......',
    '.oggoso.......',
    '..oggo........',
    '.obogo........',
    'obbo.ogo......',
    'oBo...o.......',
    '.o............',
]
SWORD_PAL = {'o': INK, 'w': '#f4fbff', 'W': '#c9dcea', 's': '#8fa6bd', 'g': '#ffcf3a', 'b': '#b5762e', 'B': '#8a5320'}

MINI_SWORD = [
    '......oo',
    '.....owo',
    '....owo.',
    '.o.owo..',
    '.ogwo...',
    '..ogo...',
    '.oboo...',
    '.oo.....',
]

GEM = [
    '..ooo..',
    '.owcco.',
    'owcccdo',
    'occcddo',
    '.ocddo.',
    '..odo..',
    '...o...',
]
GEM_PAL = {'o': '#1b3566', 'w': '#ffffff', 'c': '#7fe3ff', 'd': '#3aa7e0'}

HEART = [
    '.oo.oo.',
    'ohhohro',
    'ohrrrro',
    'orrrrdo',
    '.orrdo.',
    '..odo..',
    '...o...',
]
HEART_PAL = {'o': '#5c1826', 'h': '#ffb3b3', 'r': '#f2536b', 'd': '#c43355'}

BIG_HEART = [
    '..ooo...ooo..',
    '.ohhho.orrro.',
    'ohhrrrorrrrro',
    'ohrrrrrrrrrro',
    'orrrrrrrrrrdo',
    'orrrrrrrrrddo',
    '.orrrrrrrrdo.',
    '..orrrrrrdo..',
    '...orrrrdo...',
    '....orrdo....',
    '.....odo.....',
    '......o......',
]

FISH = [
    '....oo....',
    '...oLLo...',
    '..oLLLLo..',
    '.oLwLLLbo.',
    '.oLkLLbbo.',
    '.oLLLbbbo.',
    '.ocLbbbdo.',
    '.occbbddo.',
    '..ocbddo..',
    '..obbddo..',
    '...obdo...',
    '..obbbdo..',
    '.obb.bdo..',
    '.oo...oo..',
]
FISH_PAL = {'o': '#1b3566', 'L': '#9adcff', 'b': '#58b6f5', 'd': '#3a8de0', 'c': '#e9f8ff', 'w': '#ffffff', 'k': '#1a1220'}


def character(pal=GREEN, r=13, rod=True, pick=True, key=True):
    """The mascot: a junimo with a pickaxe in one hand and a fishing rod, with a fish on it, in the other."""
    j, a = junimo(pal, r=r, key=key)
    c = Canvas(j.w + 26, j.h + 16)
    ox, oy = 13, 16
    lx, ly = a['left'][0] + ox, a['left'][1] + oy
    rx_, ry_ = a['right'][0] + ox, a['right'][1] + oy

    if pick:
        p = sprite(PICKAXE, PICKAXE_PAL).flipped()
        # the bottom-right end of the handle goes in the left hand
        c.blit(p, lx - p.w + 3, ly - p.h + 4)

    tip = None
    if rod:
        # a thick handle with a reel, then a thin rod that bends over at the tip
        rodc = Canvas(c.w, c.h)
        rodc.line(rx_ - 2, ry_ + 5, rx_ + 1, ry_ - 4, '#c98a3a', 2)
        rodc.rect(rx_ + 1, ry_ + 1, 2, 2, '#d8e4ee')
        c.blit(rodc.outlined(INK))
        c.line(rx_ + 2, ry_ - 5, rx_ + 7, ry_ - 20, '#7a4a21')
        for dx, dy in ((8, -21), (9, -21), (10, -20)):
            c.put(rx_ + dx, ry_ + dy, '#7a4a21')
        tip = (rx_ + 10, ry_ - 20)

    c.blit(j, ox, oy)
    # hands, drawn over what they hold
    c.rect(lx - 1, ly - 1, 2, 2, pal['ink'])
    c.rect(rx_, ry_ - 1, 2, 2, pal['ink'])

    anchors = dict(a)
    anchors.update(feet=a['feet'] + oy, cx=a['cx'] + ox, cy=a['cy'] + oy, tip=tip)
    return c, anchors


def hang_fish(c, tip, drop=7, ox=0, oy=0):
    """The line from the rod's tip and the fish on the end of it."""
    x, y = tip[0] + ox, tip[1] + oy
    fish = sprite(FISH, FISH_PAL)
    for i in range(1, drop + 1):
        c.put(x, y + i, '#ffffff')
    c.blit(fish, x - 4, y + drop)


# ---------------------------------------------------------------------------------------------------------
# Scenery
# ---------------------------------------------------------------------------------------------------------
SKY = ['#58b0ee', '#6dbcf2', '#84c9f6', '#9cd6f9', '#b5e2fb', '#cdeefd']


def sky(c, horizon):
    for y in range(horizon):
        band = min(len(SKY) - 1, y * len(SKY) // max(1, horizon))
        c.rect(0, y, c.w, 1, SKY[band])


def cloud(c, x, y, w):
    c.ellipse(x + w * 0.5, y + 3.2, w * 0.5, 2.6, '#e6f5ff')
    c.ellipse(x + w * 0.35, y + 2.0, w * 0.22, 2.4, '#ffffff')
    c.ellipse(x + w * 0.62, y + 1.4, w * 0.2, 2.6, '#ffffff')
    c.ellipse(x + w * 0.5, y + 2.6, w * 0.42, 1.8, '#ffffff')


def sparkle(c, x, y, color='#fff7c2', big=False):
    c.put(x, y, color)
    for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
        c.put(x + dx, y + dy, color)
    if big:
        for dx, dy in ((2, 0), (-2, 0), (0, 2), (0, -2)):
            c.put(x + dx, y + dy, color)
        c.put(x, y, '#ffffff')


def grass(c, top, seed=7):
    """Ground from `top` down: a bright edge with tufts, darker below."""
    c.rect(0, top, c.w, c.h - top, '#5cb848')
    c.rect(0, top, c.w, 1, '#9be06a')
    c.rect(0, top + 1, c.w, 1, '#78cf55')
    state = seed
    for x in range(c.w):
        state = (state * 1103515245 + 12345) & 0x7fffffff
        roll = state % 100
        if roll < 14:
            c.put(x, top - 1, '#78cf55')                       # a blade of grass
            if roll < 5:
                c.put(x, top - 2, '#9be06a')
        deep = top + 3 + (state >> 8) % max(1, c.h - top - 3)
        if roll > 78:
            c.put(x, deep, '#4aa33f')
            c.put(x + 1, deep, '#4aa33f')
    return c


def flower(c, x, y, petal='#fff1f6', heart='#ffcf3a'):
    c.put(x, y - 1, petal)
    c.put(x - 1, y, petal)
    c.put(x + 1, y, petal)
    c.put(x, y + 1, petal)
    c.put(x, y, heart)


def pond(c, cx, cy, rx, ry):
    c.ellipse(cx, cy, rx + 1, ry + 1, '#3f8f3a')
    c.ellipse(cx, cy, rx, ry, '#3a8de0')
    c.ellipse(cx, cy - 0.6, rx - 1, ry - 1, '#58b6f5')
    c.rect(int(cx - rx * 0.5), int(cy - ry * 0.3), max(2, int(rx * 0.5)), 1, '#bfe9ff')
    c.rect(int(cx + rx * 0.1), int(cy + ry * 0.25), max(2, int(rx * 0.35)), 1, '#9adcff')


ROCK = [
    '....oooooo....',
    '..oollllllo...',
    '.olllgllllmo..',
    'olllggglmmmmo.',
    'ollmmgmmmmgmdo',
    'ommmmmmmmgggdo',
    'ommgmmmmdmgddo',
    'omgggmddddddo.',
    '.oddgdddddoo..',
    '..oooooooo....',
]
ROCK_PAL = {'o': '#3d3a4a', 'l': '#b9bccb', 'm': '#8f93a6', 'd': '#6b6e82', 'g': '#ffb44a'}

LADDER = [
    'o....o',
    'oooooo',
    'o....o',
    'oooooo',
    'o....o',
    'oooooo',
    'o....o',
]


# ---------------------------------------------------------------------------------------------------------
# Lettering
# ---------------------------------------------------------------------------------------------------------
TITLE = {
    'J': ['...######', '...######', '.....###.', '.....###.', '.....###.', '.....###.', '.....###.', '.....###.',
          '###..###.', '###..###.', '.######..', '..####...'],
    'U': ['###...###'] * 10 + ['.#######.', '..#####..'],
    'N': ['###...###', '####..###', '####..###', '#####.###', '#####.###', '###.#####', '###.#####', '###..####',
          '###..####', '###...###', '###...###', '###...###'],
    'I': ['#######', '#######'] + ['..###..'] * 8 + ['#######', '#######'],
    'M': ['###.....###', '####...####', '####...####', '#####.#####', '#####.#####', '###.###.###', '###.###.###',
          '###..#..###', '###..#..###', '###.....###', '###.....###', '###.....###'],
    'O': ['..#####..', '.#######.'] + ['###...###'] * 8 + ['.#######.', '..#####..'],
    'T': ['#########', '#########'] + ['...###...'] * 10,
    'E': ['########', '########', '###.....', '###.....', '###.....', '######..', '######..', '###.....', '###.....',
          '###.....', '########', '########'],
}
TITLE_FILL = ['#fffbe0', '#fffbe0', '#fff2b0', '#fff2b0', '#ffe27a', '#ffe27a', '#ffd04a', '#ffd04a', '#ffbb33',
              '#ffbb33', '#f79f24', '#f79f24']


def title(text, bounce=True):
    """The wordmark: chunky gold letters with a brown outline and a shadow underneath."""
    width = sum(len(TITLE[ch][0]) + 2 for ch in text) + 2
    face = Canvas(width, 20)
    x = 2
    for i, ch in enumerate(text):
        glyph = TITLE[ch]
        y = 3 + ((i % 2) if bounce else 0)
        for gy, row in enumerate(glyph):
            for gx, bit in enumerate(row):
                if bit == '#':
                    face.put(x + gx, y + gy, TITLE_FILL[gy])
        x += len(glyph[0]) + 2
    edged = face.outlined('#6b3410', corners=True)
    out = Canvas(width, 20)
    out.blit(edged.recolored('#3b1c08'), 0, 2)
    out.blit(edged.recolored('#3b1c08'), 0, 1)
    out.blit(edged)
    return out.cropped()


FONT = {
    'A': ['.###.', '#...#', '#...#', '#####', '#...#', '#...#', '#...#'],
    'B': ['####.', '#...#', '#...#', '####.', '#...#', '#...#', '####.'],
    'C': ['.###.', '#...#', '#....', '#....', '#....', '#...#', '.###.'],
    'D': ['####.', '#...#', '#...#', '#...#', '#...#', '#...#', '####.'],
    'E': ['#####', '#....', '#....', '####.', '#....', '#....', '#####'],
    'F': ['#####', '#....', '#....', '####.', '#....', '#....', '#....'],
    'G': ['.###.', '#...#', '#....', '#.###', '#...#', '#...#', '.###.'],
    'H': ['#...#', '#...#', '#...#', '#####', '#...#', '#...#', '#...#'],
    'I': ['###', '.#.', '.#.', '.#.', '.#.', '.#.', '###'],
    'J': ['..###', '...#.', '...#.', '...#.', '...#.', '#..#.', '.##..'],
    'K': ['#...#', '#..#.', '#.#..', '##...', '#.#..', '#..#.', '#...#'],
    'L': ['#....', '#....', '#....', '#....', '#....', '#....', '#####'],
    'M': ['#...#', '##.##', '#.#.#', '#.#.#', '#...#', '#...#', '#...#'],
    'N': ['#...#', '##..#', '#.#.#', '#..##', '#...#', '#...#', '#...#'],
    'O': ['.###.', '#...#', '#...#', '#...#', '#...#', '#...#', '.###.'],
    'P': ['####.', '#...#', '#...#', '####.', '#....', '#....', '#....'],
    'Q': ['.###.', '#...#', '#...#', '#...#', '#.#.#', '#..#.', '.##.#'],
    'R': ['####.', '#...#', '#...#', '####.', '#.#..', '#..#.', '#...#'],
    'S': ['.####', '#....', '#....', '.###.', '....#', '....#', '####.'],
    'T': ['#####', '..#..', '..#..', '..#..', '..#..', '..#..', '..#..'],
    'U': ['#...#', '#...#', '#...#', '#...#', '#...#', '#...#', '.###.'],
    'V': ['#...#', '#...#', '#...#', '#...#', '#...#', '.#.#.', '..#..'],
    'W': ['#...#', '#...#', '#...#', '#.#.#', '#.#.#', '##.##', '#...#'],
    'X': ['#...#', '#...#', '.#.#.', '..#..', '.#.#.', '#...#', '#...#'],
    'Y': ['#...#', '#...#', '.#.#.', '..#..', '..#..', '..#..', '..#..'],
    'Z': ['#####', '....#', '...#.', '..#..', '.#...', '#....', '#####'],
    '0': ['.###.', '#...#', '#..##', '#.#.#', '##..#', '#...#', '.###.'],
    '1': ['.#.', '##.', '.#.', '.#.', '.#.', '.#.', '###'],
    '2': ['.###.', '#...#', '....#', '...#.', '..#..', '.#...', '#####'],
    '3': ['####.', '....#', '....#', '.###.', '....#', '....#', '####.'],
    '4': ['...#.', '..##.', '.#.#.', '#..#.', '#####', '...#.', '...#.'],
    '5': ['#####', '#....', '####.', '....#', '....#', '#...#', '.###.'],
    '6': ['.###.', '#....', '#....', '####.', '#...#', '#...#', '.###.'],
    '7': ['#####', '....#', '...#.', '..#..', '..#..', '..#..', '..#..'],
    '8': ['.###.', '#...#', '#...#', '.###.', '#...#', '#...#', '.###.'],
    '9': ['.###.', '#...#', '#...#', '.####', '....#', '....#', '.###.'],
    '.': ['.', '.', '.', '.', '.', '.', '#'],
    ',': ['..', '..', '..', '..', '..', '.#', '#.'],
    '+': ['...', '...', '.#.', '###', '.#.', '...', '...'],
    '-': ['...', '...', '...', '###', '...', '...', '...'],
    "'": ['#', '#', '.', '.', '.', '.', '.'],
    '!': ['#', '#', '#', '#', '#', '.', '#'],
    ' ': ['..', '..', '..', '..', '..', '..', '..'],
}


def text_width(text):
    return sum(len(FONT[ch][0]) + 1 for ch in text) - 1


def draw_text(c, text, x, y, color, shadow=None):
    for ch in text:
        glyph = FONT[ch]
        for gy, row in enumerate(glyph):
            for gx, bit in enumerate(row):
                if bit == '#':
                    if shadow:
                        c.put(x + gx, y + gy + 1, shadow)
        for gy, row in enumerate(glyph):
            for gx, bit in enumerate(row):
                if bit == '#':
                    c.put(x + gx, y + gy, color)
        x += len(glyph[0]) + 1


# ---------------------------------------------------------------------------------------------------------
# Frames
# ---------------------------------------------------------------------------------------------------------
def wood_frame(c, radius):
    """A wooden border around the whole canvas, drawn over whatever is at the edges."""
    w, h = c.w, c.h
    for i, color in enumerate(['#5a2b0c', '#d98b3a', '#b5651d', '#7a3d12']):
        ring = Canvas(w, h)
        ring.rect(i, i, w - 2 * i, h - 2 * i, color)
        ring.round_corners(max(1, radius - i))
        inner = Canvas(w, h)
        inner.rect(i + 1, i + 1, w - 2 * i - 2, h - 2 * i - 2, color)
        inner.round_corners(max(1, radius - i - 1))
        for y in range(h):
            for x in range(w):
                if ring.px[y][x] is not None and inner.px[y][x] is None:
                    c.px[y][x] = color
    c.round_corners(radius)


# ---------------------------------------------------------------------------------------------------------
# The pictures
# ---------------------------------------------------------------------------------------------------------
def logo():
    c = Canvas(72, 72)
    horizon = 56
    sky(c, horizon)
    cloud(c, 8, 9, 15)
    sparkle(c, 37, 10, big=True)
    sparkle(c, 9, 24)
    sparkle(c, 51, 12)
    grass(c, horizon)
    pond(c, 56.0, 62.5, 9, 3.2)
    c.blit(sprite(ROCK, ROCK_PAL), 5, 57)
    flower(c, 25, 65)
    flower(c, 40, 66, petal='#ffd9e6')

    who, a = character()
    ox = 33 - a['cx']
    oy = horizon + 3 - a['feet']
    # a soft shadow under its feet
    c.ellipse(a['cx'] + ox, horizon + 3.2, 9, 1.6, '#4aa33f')
    c.blit(who, ox, oy)
    hang_fish(c, a['tip'], drop=9, ox=ox, oy=oy)
    wood_frame(c, 9)
    return c


def helper(pal, item):
    """A small junimo holding something up: 'sword', 'gem' or 'heart'."""
    j, a = junimo(pal, r=6)
    c = Canvas(j.w + 8, j.h + 8)
    ox, oy = 4, 8
    c.blit(j, ox, oy)
    if item == 'sword':
        sw = sprite(MINI_SWORD, SWORD_PAL)
        c.blit(sw, a['right'][0] + ox - 2, a['right'][1] + oy - 6)
    elif item == 'gem':
        gem = sprite(GEM, GEM_PAL)
        c.blit(gem, a['cx'] + ox - 4, a['top'] + oy - 9)
    elif item == 'heart':
        heart = sprite(HEART, HEART_PAL)
        c.blit(heart, a['cx'] + ox - 4, a['top'] + oy - 9)
    feet = a['feet'] + oy
    return c, dict(feet=feet, cx=a['cx'] + ox)


def stand(c, who, anchors, x, ground):
    """Put a character on the ground with its middle at x."""
    c.ellipse(x, ground + 0.2, 5, 1.2, '#4aa33f')
    c.blit(who, x - anchors['cx'], ground - anchors['feet'])


def banner():
    c = Canvas(200, 60)
    horizon = 47
    sky(c, horizon)
    cloud(c, 70, 34, 16)
    cloud(c, 8, 8, 13)
    for x, y, big in ((62, 9, False), (190, 32, False), (77, 26, False), (120, 34, False), (30, 12, False)):
        sparkle(c, x, y, big=big)
    grass(c, horizon, seed=11)
    pond(c, 62.0, 53.0, 9, 3.0)
    c.blit(sprite(ROCK, ROCK_PAL), 6, 47)
    for x, y, petal in ((84, 54, '#fff1f6'), (118, 56, '#ffd9e6'), (150, 53, '#fff1f6'), (176, 56, '#fff6b8'), (40, 56, '#ffd9e6')):
        flower(c, x, y, petal=petal)

    who, a = character()
    ox, oy = 37 - a['cx'], horizon + 3 - a['feet']
    c.ellipse(a['cx'] + ox, horizon + 3.2, 9, 1.6, '#4aa33f')
    c.blit(who, ox, oy)
    hang_fish(c, a['tip'], drop=9, ox=ox, oy=oy)

    for x, pal, item in ((104, PURPLE, 'sword'), (134, YELLOW, 'gem'), (164, BLUE, 'heart')):
        small, sa = helper(pal, item)
        stand(c, small, sa, x, horizon + 4)

    word = title('JUNIMOTONE')
    c.blit(word, 80, 8)
    wood_frame(c, 8)
    return c


WATERING_CAN = [
    '.......oooooo...',
    '......o......o..',
    'oo...oooooooo.o.',
    'oho..obBbbbbbo.o',
    '.oho.obBbbbbbo.o',
    '..ohoobBbbbbbdoo',
    '...ohhbBbbbbbdo.',
    '....oobBbbbbddo.',
    '.....obBbbbbddo.',
    '.....obbbbbdddo.',
    '.....obbbbddddo.',
    '......oooooooo..',
]
CAN_PAL = {'o': '#1b3566', 'b': '#7fb9d6', 'B': '#e3f4fb', 'd': '#4a86a8', 'h': '#a9d6ea'}


HOUSE = [
    '.................',
    '..mm.............',
    '.mm.....oo...cc..',
    '.mm....orro..cc..',
    '..mm..orhrro.oc..',
    '.....orhrrrroco..',
    '....orhrrrrrroo..',
    '...orhrrrrrrrrro.',
    '..orrrrrrrrrrrrro',
    '..ooooooooooooooo',
    '...owwwwwwwwwwwo.',
    '...owyywwddwyywo.',
    '...owyywwddwyywo.',
    '...owwwwwdkwwwwo.',
    '...osssssddsssso.',
    '...ooooooooooooo.',
]
HOUSE_PAL = {'o': '#4a2a1c', 'r': '#c8433a', 'h': '#ee7a5e', 'w': '#f2d6a2', 's': '#d3ad74', 'y': '#ffd84a',
             'd': '#8a5230', 'k': '#ffcf3a', 'c': '#9a6a4c', 'm': '#e89f1e'}

LENS = [
    '....ooooo.......',
    '..oollllloo.....',
    '.olwwgggggLo....',
    '.olwggrggggLo...',
    'olwggrrrgggglo..',
    'olwgrhrrrggglo..',
    'olggrrrrrggglo..',
    'olgggrrrggggLo..',
    'oLggggrgggggLo..',
    '.oLgggsggggLo...',
    '.oLLgggggggLo...',
    '..ooLLLLLooddo..',
    '....ooooo.oddbo.',
    '...........obbbo',
    '............obbo',
    '.............oo.',
]
LENS_PAL = {'o': '#4a2a1c', 'l': '#ffd84a', 'L': '#e89f1e', 'g': '#bfe6f5', 'w': '#ffffff', 'r': '#c8433a', 'h': '#ff9c8a',
            's': '#4a9e3a', 'd': '#9a6a4c', 'b': '#7a4226'}

BASKET = [
    '......oooo......',
    '.oo..oddddo.oo..',
    'oyyoodo..odoRRo.',
    'oyYyydo..odRwRRo',
    '.oyyodo..odRRRwo',
    '.ogoodooooddwwo.',
    'oggggdggggdgcco.',
    'oooooooooooooooo',
    'obBbbBbbBbbBbbBo',
    'oooooooooooooooo',
    '.obbBbbBbbBbbBo.',
    '.oBbbBbbBbbBbbo.',
    '.obbBbbBbbBbbBo.',
    '..obbBbbBbbBbo..',
    '..oooooooooooo..',
]
BASKET_PAL = {'o': '#4a2a1c', 'd': '#9a6a4c', 'y': '#ffd84a', 'Y': '#e89f1e', 'g': '#4a9e3a', 'R': '#c8433a', 'w': '#ffffff', 'c': '#f2d6a2',
              'b': '#d3ad74', 'B': '#b0834e'}

SCROLL = [
    '..oooooooooooo..',
    '.orrRrrrrrrRrro.',
    '.orRooooooooRro.',
    '..oocccccccboo..',
    '...occcyyccbo...',
    '...occcyyccbo...',
    '...occcyyccbo...',
    '...occcyyccbo...',
    '...occcccccbo...',
    '...occcyyccbo...',
    '...occcyyccbo...',
    '..oocccccccboo..',
    '.orRooooooooRro.',
    '.orrRrrrrrrRrro.',
    '..oooooooooooo..',
]
SCROLL_PAL = {'o': '#4a2a1c', 'r': '#c98a55', 'R': '#9a5c34', 'c': '#fbe7b8', 'b': '#dcb87c', 'y': '#d8553a'}

EGG = [
    '....oooo....',
    '...oppppo...',
    '..oppwpppo..',
    '.oppwpppppo.',
    '.oyyyyyyyyo.',
    'oyyYyyYyyYyo',
    'obbbbbbbbbbo',
    'obBbbBbbBbbo',
    'obbbbbbbbbbo',
    'oggggggggggo',
    '.ogGggGggGo.',
    '.oggggggggo.',
    '..oggggggo..',
    '...oooooo...',
]
EGG_PAL = {'o': '#5a2b0c', 'p': '#ff9ec4', 'w': '#fff1f6', 'y': '#ffd447', 'Y': '#e89f1e', 'b': '#7fd0f5', 'B': '#3a8de0', 'g': '#8bd45c', 'G': '#4a9e3a'}


def tile(content, size=28):
    """A square slot, like a pocket in a backpack, with something in the middle."""
    c = Canvas(size, size)
    c.rect(0, 0, size, size, '#5a2b0c')
    c.rect(1, 1, size - 2, size - 2, '#c9772b')
    c.rect(2, 2, size - 4, size - 4, '#ffd592')
    c.rect(2, 2, size - 4, 1, '#e8a85a')
    c.rect(2, 2, 1, size - 4, '#e8a85a')
    c.rect(3, size - 3, size - 5, 1, '#ffe9bd')
    c.rect(size - 3, 3, 1, size - 5, '#ffe9bd')
    art = content.cropped()
    c.blit(art, (size - art.w) // 2, (size - art.h) // 2)
    c.round_corners(3)
    return c


def pair():
    """Two small junimos side by side: co-op."""
    c = Canvas(40, 30)
    for x, pal in ((15, GREEN), (23, PURPLE)):
        j, a = junimo(pal, r=5, arms='down')
        c.blit(j, x - a['cx'], 26 - a['feet'])
    return c


def badge(label, value, color='#4a9e3a'):
    """A little wooden sign: a name on the wood, a value on the paint."""
    pad = 4
    split = 1 + pad + text_width(label) + pad
    w = split + pad + text_width(value) + pad + 1
    h = 13
    c = Canvas(w, h)
    c.rect(0, 0, w, h, INK)
    c.rect(1, 1, split - 1, h - 2, '#9a5522')
    c.rect(1, 1, split - 1, 1, '#c27a36')
    c.rect(1, h - 2, split - 1, 1, '#6f3a14')
    c.rect(split, 1, w - split - 1, h - 2, color)
    c.rect(split, 1, w - split - 1, 1, mix(color, '#ffffff', 0.35))
    c.rect(split, h - 2, w - split - 1, 1, mix(color, '#000000', 0.3))
    draw_text(c, label, 1 + pad, 3, '#fff2c8', shadow='#5a2b0c')
    draw_text(c, value, split + pad, 3, '#ffffff', shadow=mix(color, '#000000', 0.5))
    for x, y in ((0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1)):
        c.px[y][x] = None
    return c


def divider():
    """A strip of lawn with a few flowers, to put between parts of a page."""
    c = Canvas(200, 9)
    turf = Canvas(200, 9)
    turf.rect(2, 5, 196, 3, '#5cb848')
    turf.rect(2, 5, 196, 1, '#9be06a')
    turf.rect(3, 8, 194, 1, '#4aa33f')
    state = 5
    for x in range(3, 197):
        state = (state * 1103515245 + 12345) & 0x7fffffff
        if state % 100 < 22:
            turf.put(x, 4, '#78cf55')
            if state % 100 < 8:
                turf.put(x, 3, '#9be06a')
    c.blit(turf)
    for x, petal in ((18, '#fff1f6'), (47, '#ffd9e6'), (76, '#fff6b8'), (100, '#fff1f6'), (124, '#ffd9e6'), (153, '#fff6b8'), (182, '#fff1f6')):
        c.put(x, 4, '#4aa33f')
        flower(c, x, 2, petal=petal)
    return c


def social():
    """The picture GitHub shows when the repository is linked somewhere: 1280 x 640."""
    c = Canvas(256, 128)
    horizon = 98
    sky(c, horizon)
    cloud(c, 18, 16, 24)
    cloud(c, 204, 30, 26)
    cloud(c, 150, 60, 18)
    cloud(c, 40, 62, 16)
    for x, y, big in ((60, 12, True), (222, 14, False), (196, 58, False), (30, 44, False), (236, 70, True), (96, 52, False)):
        sparkle(c, x, y, big=big)
    grass(c, horizon, seed=3)
    pond(c, 157.0, 106.0, 12, 3.6)
    c.blit(sprite(ROCK, ROCK_PAL), 84, 100)
    for x, y, petal in ((20, 110, '#fff1f6'), (16, 124, '#ffd9e6'), (240, 122, '#fff1f6'), (236, 108, '#fff6b8'), (176, 104, '#ffd9e6')):
        flower(c, x, y, petal=petal)

    word = title('JUNIMOTONE')
    c.blit(word, (c.w - word.w) // 2, 14)

    who, a = character()
    ox, oy = 128 - a['cx'], horizon + 4 - a['feet']
    c.ellipse(a['cx'] + ox, horizon + 4.2, 9, 1.6, '#4aa33f')
    c.blit(who, ox, oy)
    hang_fish(c, a['tip'], drop=9, ox=ox, oy=oy)
    for x, pal, item in ((48, PURPLE, 'sword'), (76, RED, 'gem'), (196, YELLOW, 'gem'), (222, BLUE, 'heart')):
        small, sa = helper(pal, item if (x, item) != (76, 'gem') else 'heart')
        stand(c, small, sa, x, horizon + 6)

    line = 'ASSISTED PLAY FOR STARDEW VALLEY'
    draw_text(c, line, (c.w - text_width(line)) // 2, 114, '#ffffff', shadow='#2f6f2c')
    return c


def mascot():
    """The junimo by itself, see-through background."""
    who, a = character()
    c = Canvas(who.w + 6, who.h + 6)
    c.blit(who, 2, 0)
    hang_fish(c, a['tip'], drop=9, ox=2, oy=0)
    return c.cropped()


def main():
    os.makedirs(ASSETS, exist_ok=True)
    art = logo()
    art.save_png(os.path.join(ASSETS, 'logo.png'), 8)
    art.save_svg(os.path.join(ASSETS, 'logo.svg'), 8, 'Junimotone')
    mascot().save_png(os.path.join(ASSETS, 'junimo.png'), 8)
    banner().save_png(os.path.join(ASSETS, 'banner.png'), 8)
    social().save_png(os.path.join(ASSETS, 'social-preview.png'), 5)
    divider().save_png(os.path.join(ASSETS, 'divider.png'), 4)

    icons = {
        'fishing': sprite(FISH, FISH_PAL),
        'combat': sprite(SWORD, SWORD_PAL),
        'mines': sprite(PICKAXE, PICKAXE_PAL),
        'farming': sprite(WATERING_CAN, CAN_PAL),
        'festival': sprite(EGG, EGG_PAL),
        'people': sprite(BIG_HEART, HEART_PAL),
        'home': sprite(HOUSE, HOUSE_PAL),
        'items': sprite(LENS, LENS_PAL),
        'foraging': sprite(BASKET, BASKET_PAL),
        'quests': sprite(SCROLL, SCROLL_PAL),
        'coop': pair(),
        'auto': sprite(KEY, KEY_PAL),
    }
    for name, art in icons.items():
        tile(art).save_png(os.path.join(ASSETS, 'icon-%s.png' % name), 4)

    badges = {
        'game': ('STARDEW VALLEY', '1.6', '#4a9e3a'),
        'smapi': ('SMAPI', '4.0+', '#3a8de0'),
        'coop': ('CO-OP', 'ONLY YOU NEED IT', '#b06cf0'),
        'fair': ('VALUES EDITED', 'NONE', '#e0703a'),
    }
    for name, (label, value, color) in badges.items():
        badge(label, value, color).save_png(os.path.join(ASSETS, 'badge-%s.png' % name), 4)
    print('wrote', sorted(os.listdir(ASSETS)))


if __name__ == '__main__':
    main()

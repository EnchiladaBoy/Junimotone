"""A tiny pixel-art canvas: draw with whole pixels, save as PNG or SVG. No dependencies."""
import struct
import zlib


def rgba(color):
    """'#rrggbb' or '#rrggbbaa' to a 4-tuple."""
    color = color.lstrip('#')
    if len(color) == 6:
        color += 'ff'
    return tuple(int(color[i:i + 2], 16) for i in (0, 2, 4, 6))


def mix(a, b, t):
    """A colour between two '#rrggbb' colours (t = 0 gives a, 1 gives b)."""
    ca, cb = rgba(a), rgba(b)
    return '#%02x%02x%02x' % tuple(round(ca[i] + (cb[i] - ca[i]) * t) for i in range(3))


class Canvas:
    def __init__(self, w, h, fill=None):
        self.w, self.h = w, h
        self.px = [[fill] * w for _ in range(h)]

    # reading and writing single pixels
    def get(self, x, y):
        return self.px[y][x] if 0 <= x < self.w and 0 <= y < self.h else None

    def put(self, x, y, color):
        x, y = int(x), int(y)
        if 0 <= x < self.w and 0 <= y < self.h:
            self.px[y][x] = color

    # shapes
    def rect(self, x, y, w, h, color):
        for yy in range(int(y), int(y + h)):
            for xx in range(int(x), int(x + w)):
                self.put(xx, yy, color)

    def line(self, x0, y0, x1, y1, color, width=1):
        x0, y0, x1, y1 = int(x0), int(y0), int(x1), int(y1)
        dx, dy = abs(x1 - x0), -abs(y1 - y0)
        sx, sy = (1 if x0 < x1 else -1), (1 if y0 < y1 else -1)
        err = dx + dy
        while True:
            self.rect(x0, y0, width, width, color)
            if x0 == x1 and y0 == y1:
                break
            e2 = 2 * err
            if e2 >= dy:
                err += dy
                x0 += sx
            if e2 <= dx:
                err += dx
                y0 += sy

    def ellipse(self, cx, cy, rx, ry, color):
        """Filled ellipse. cx, cy are in pixel-edge coordinates, so 8.0 is the line between pixels 7 and 8."""
        for y in range(int(cy - ry) - 1, int(cy + ry) + 2):
            for x in range(int(cx - rx) - 1, int(cx + rx) + 2):
                if ((x + 0.5 - cx) / rx) ** 2 + ((y + 0.5 - cy) / ry) ** 2 <= 1.0:
                    self.put(x, y, color() if callable(color) else color)

    def sprite(self, rows, palette, ox=0, oy=0):
        """Draw rows of characters; each character is looked up in the palette ('.' and ' ' are see-through)."""
        for y, row in enumerate(rows):
            for x, ch in enumerate(row):
                if ch not in '. ':
                    self.put(ox + x, oy + y, palette[ch])

    # whole-canvas operations
    def blit(self, other, ox=0, oy=0):
        for y in range(other.h):
            for x in range(other.w):
                if other.px[y][x] is not None:
                    self.put(ox + x, oy + y, other.px[y][x])

    def outlined(self, color, corners=False):
        """A copy with a one-pixel outline around everything drawn."""
        out = Canvas(self.w, self.h)
        near = [(1, 0), (-1, 0), (0, 1), (0, -1)]
        if corners:
            near += [(1, 1), (-1, 1), (1, -1), (-1, -1)]
        for y in range(self.h):
            for x in range(self.w):
                if self.px[y][x] is not None:
                    out.px[y][x] = self.px[y][x]
                elif any(self.get(x + dx, y + dy) is not None for dx, dy in near):
                    out.px[y][x] = color
        return out

    def flipped(self):
        out = Canvas(self.w, self.h)
        out.px = [list(reversed(row)) for row in self.px]
        return out

    def recolored(self, color):
        """A copy with every drawn pixel in one colour (for shadows)."""
        out = Canvas(self.w, self.h)
        out.px = [[color if p is not None else None for p in row] for row in self.px]
        return out

    def bounds(self):
        xs = [x for y in range(self.h) for x in range(self.w) if self.px[y][x] is not None]
        ys = [y for y in range(self.h) for x in range(self.w) if self.px[y][x] is not None]
        return (min(xs), min(ys), max(xs) + 1, max(ys) + 1) if xs else (0, 0, 0, 0)

    def cropped(self):
        x0, y0, x1, y1 = self.bounds()
        out = Canvas(x1 - x0, y1 - y0)
        out.px = [row[x0:x1] for row in self.px[y0:y1]]
        return out

    def round_corners(self, radius):
        """Cut the corners off (see-through)."""
        for y in range(self.h):
            for x in range(self.w):
                cx = min(max(x + 0.5, radius), self.w - radius)
                cy = min(max(y + 0.5, radius), self.h - radius)
                if (x + 0.5 - cx) ** 2 + (y + 0.5 - cy) ** 2 > radius ** 2:
                    self.px[y][x] = None

    # saving
    def save_png(self, path, scale=1):
        blank = (0, 0, 0, 0)
        cache = {}
        raw = bytearray()
        for row in self.px:
            line = bytearray()
            for p in row:
                if p not in cache:
                    cache[p] = bytes(rgba(p) if p is not None else blank) * scale
                line += cache[p]
            raw += (b'\x00' + bytes(line)) * scale

        def chunk(kind, data):
            return struct.pack('>I', len(data)) + kind + data + struct.pack('>I', zlib.crc32(kind + data) & 0xffffffff)

        header = struct.pack('>IIBBBBB', self.w * scale, self.h * scale, 8, 6, 0, 0, 0)
        with open(path, 'wb') as f:
            f.write(b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', header) + chunk(b'IDAT', zlib.compress(bytes(raw), 9)) + chunk(b'IEND', b''))

    def save_svg(self, path, scale=8, title=''):
        parts = []
        for y, row in enumerate(self.px):
            x = 0
            while x < self.w:
                color = row[x]
                run = 1
                while x + run < self.w and row[x + run] == color:
                    run += 1
                if color is not None:
                    parts.append('<rect x="%d" y="%d" width="%d" height="1" fill="%s"/>' % (x, y, run, color))
                x += run
        with open(path, 'w') as f:
            f.write('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 %d %d" width="%d" height="%d" shape-rendering="crispEdges">\n'
                    % (self.w, self.h, self.w * scale, self.h * scale))
            if title:
                f.write('<title>%s</title>\n' % title)
            f.write('\n'.join(parts))
            f.write('\n</svg>\n')

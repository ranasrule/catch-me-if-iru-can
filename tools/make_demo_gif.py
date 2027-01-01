#!/usr/bin/env python3
"""Builds media/iru-demo.gif and media/screenshot.png from the sprites in windows/sprites.

The GIF is a scripted "desktop scenario": a fake desktop (two windows + taskbar) with the
mouse cursor moving around, while Iru follows through every animation she has:
chase (side + top view), sniff, paw swipe, grooming, belly-up with purr hearts, zoomies,
stalking + pounce, napping with Zzz, wake-up stretch, screen scratching (left button held)
and finally sitting next to the cursor.

Usage:  python3 tools/make_demo_gif.py
"""
import math
import os

from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SPR = os.path.join(ROOT, "windows", "sprites")
MEDIA = os.path.join(ROOT, "media")

W, H = 960, 540
CH = 92  # sitting cat height in px inside the scene

FONT_B = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
FONT_R = "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
FONT_M = "/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf"


# --------------------------------------------------------------------------- #
# sprites
# --------------------------------------------------------------------------- #
def _load(name):
    return Image.open(os.path.join(SPR, name)).convert("RGBA")


def _fit(img, h):
    h = max(1, int(round(h)))
    return img.resize((max(1, int(round(img.width * h / img.height))), h), Image.LANCZOS)


def _flip(img):
    return img.transpose(Image.Transpose.FLIP_LEFT_RIGHT)


class Sprites:
    def __init__(self, ch):
        self.ch = ch
        s0 = _load("cat_sit.png")
        self.sit_r = _fit(_load("cat_sit.png"), ch)
        self.sit_l = _flip(self.sit_r)

        run_h = [0.72, 0.92, 0.72, 0.88]
        names = ["cat_run.png", "cat_run2.png", "cat_run3.png", "cat_run4.png"]
        self.run_r = [_fit(_load(names[i]), ch * run_h[i]) for i in range(4)]
        self.run_l = [_flip(p) for p in self.run_r]

        self.top = [_fit(_load(n), ch * 1.55) for n in
                    ("cat_top.png", "cat_top2.png", "cat_top3.png", "cat_top4.png")]
        self.sniff_r = [_fit(_load(n), ch) for n in
                        ("cat_sniff.png", "cat_sniff2.png", "cat_sniff3.png", "cat_sniff4.png")]
        self.groom_r = [_fit(_load(n), ch) for n in
                        ("cat_groom.png", "cat_groom2.png", "cat_groom3.png", "cat_groom4.png")]
        self.swipe_r = _fit(_load("cat_swipe.png"), ch)
        self.crouch_r = [_fit(_load(n), ch * 0.72) for n in
                         ("cat_crouch.png", "cat_crouch2.png", "cat_crouch3.png", "cat_crouch4.png")]
        self.sleep_r = _fit(_load("cat_sleep.png"), ch * 0.60)
        self.belly_r = [_fit(_load(n), ch * 0.80) for n in
                        ("cat_belly.png", "cat_belly2.png", "cat_belly3.png", "cat_belly4.png")]
        self.stretch_r = [_fit(_load(n), ch * 0.78) for n in
                          ("cat_stretch.png", "cat_stretch2.png", "cat_stretch3.png", "cat_stretch4.png")]
        self.scratch = [_fit(_load(n), ch) for n in
                        ("cat_scratch.png", "cat_scratch2.png", "cat_scratch3.png", "cat_scratch4.png")]
        self.dance = [_fit(_load(n), ch) for n in
                      ("cat_dance.png", "cat_dance2.png", "cat_dance3.png", "cat_dance4.png", "cat_dance5.png", "cat_dance6.png")]
        self.dance_l = [p.transpose(Image.Transpose.FLIP_LEFT_RIGHT) for p in self.dance]


# --------------------------------------------------------------------------- #
# fake desktop background
# --------------------------------------------------------------------------- #
def _grad(top, bottom):
    img = Image.new("RGB", (W, H))
    px = img.load()
    for y in range(H):
        for x in range(W):
            t = (x * 0.25 + y) / (H + W * 0.25)
            px[x, y] = (int(top[0] + (bottom[0] - top[0]) * t),
                        int(top[1] + (bottom[1] - top[1]) * t),
                        int(top[2] + (bottom[2] - top[2]) * t))
    return img


def make_bg():
    bg = _grad((26, 34, 56), (52, 34, 66)).convert("RGBA")

    # soft glowing blobs
    glow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.ellipse((560, -140, 1100, 380), fill=(120, 80, 200, 90))
    gd.ellipse((-190, 240, 380, 760), fill=(40, 130, 210, 80))
    glow = glow.filter(ImageFilter.GaussianBlur(90))
    bg.alpha_composite(glow)

    d = ImageDraw.Draw(bg)

    # ---- window 1: notes ----
    x0, y0, x1, y1 = 50, 66, 500, 402
    d.rounded_rectangle((x0 + 6, y0 + 8, x1 + 6, y1 + 8), 10, fill=(0, 0, 0, 90))
    d.rounded_rectangle((x0, y0, x1, y1), 10, fill=(28, 32, 42, 240), outline=(74, 82, 100, 255), width=1)
    d.rounded_rectangle((x0, y0, x1, y0 + 32), 10, fill=(40, 46, 60, 255))
    d.rectangle((x0, y0 + 20, x1, y0 + 32), fill=(40, 46, 60, 255))
    for i, c in enumerate([(255, 95, 87), (254, 188, 46), (40, 200, 64)]):
        d.ellipse((x0 + 12 + i * 16, y0 + 10, x0 + 22 + i * 16, y0 + 20), fill=c)
    f_t = ImageFont.truetype(FONT_R, 12)
    d.text((x0 + 70, y0 + 8), "notes — why is she on my desktop", font=f_t, fill=(170, 178, 196))
    d.rounded_rectangle((x0 + 22, y0 + 52, x0 + 210, y0 + 66), 4, fill=(210, 216, 230, 255))
    line_w = [360, 320, 380, 250, 390, 300, 340, 180, 370, 280, 330]
    for i, w in enumerate(line_w):
        yy = y0 + 84 + i * 21
        d.rounded_rectangle((x0 + 22, yy, x0 + 22 + w, yy + 9), 4, fill=(96, 106, 126, 255))
    d.rounded_rectangle((x0 + 22, y0 + 84 + 4 * 21, x0 + 22 + 132, y0 + 84 + 4 * 21 + 12), 4, fill=(120, 150, 230, 255))

    # ---- window 2: terminal ----
    x0, y0, x1, y1 = 540, 96, 906, 330
    d.rounded_rectangle((x0 + 6, y0 + 8, x1 + 6, y1 + 8), 10, fill=(0, 0, 0, 90))
    d.rounded_rectangle((x0, y0, x1, y1), 10, fill=(14, 18, 24, 245), outline=(64, 72, 88, 255), width=1)
    d.rounded_rectangle((x0, y0, x1, y0 + 30), 10, fill=(32, 38, 50, 255))
    d.rectangle((x0, y0 + 18, x1, y0 + 30), fill=(32, 38, 50, 255))
    for i, c in enumerate([(255, 95, 87), (254, 188, 46), (40, 200, 64)]):
        d.ellipse((x0 + 12 + i * 16, y0 + 9, x0 + 22 + i * 16, y0 + 19), fill=c)
    d.text((x0 + 70, y0 + 7), "terminal", font=f_t, fill=(150, 158, 176))
    fm = ImageFont.truetype(FONT_M, 13)
    lines = [("$ python3 iru.py", (150, 158, 176)),
             ("Iru is ready!!!", (110, 220, 140)),
             ("", None),
             ("$ ps aux | grep iru", (150, 158, 176)),
             ("iru      4231  0.4  0.2  catching cursor", (210, 216, 230)),
             ("iru      4231  0.3  0.2  sniffing it", (210, 216, 230)),
             ("iru      4231  0.3  0.2  napping (Zzz)", (210, 216, 230)),
             ("", None),
             ("$ _", (150, 158, 176))]
    for i, (txt, col) in enumerate(lines):
        if col:
            d.text((x0 + 14, y0 + 42 + i * 20), txt, font=fm, fill=col)

    # ---- taskbar ----
    tb = H - 34
    d.rectangle((0, tb, W, H), fill=(16, 18, 24, 255))
    d.line((0, tb, W, tb), fill=(60, 66, 82, 255))
    for i, c in enumerate([(90, 140, 255), (255, 170, 70), (90, 200, 130), (200, 110, 240), (230, 230, 240)]):
        cx = 26 + i * 42
        d.rounded_rectangle((cx - 13, tb + 5, cx + 13, tb + 31), 6, fill=(c[0], c[1], c[2], 255))
        if i == 2:  # the active one: little underline
            d.rectangle((cx - 8, tb + 30, cx + 8, tb + 32), fill=(255, 255, 255, 255))
    f_s = ImageFont.truetype(FONT_R, 12)
    d.text((W - 66, tb + 9), "17:04", font=f_s, fill=(220, 226, 236))
    d.text((W - 190, tb + 9), "Wi-Fi   vol 80%", font=f_s, fill=(150, 158, 176))
    return bg


# --------------------------------------------------------------------------- #
# drawing helpers
# --------------------------------------------------------------------------- #
CURSOR = [(0, 0), (0, 21), (5.4, 16), (9.6, 25.6), (13.2, 24), (9, 14.6), (15.6, 14.6)]


def draw_cursor(d, x, y, pressed=False):
    pts = [(x + px * 1.15, y + py * 1.15) for px, py in CURSOR]
    d.polygon(pts, fill=(255, 255, 255, 255), outline=(16, 16, 20, 255), width=2)
    if pressed:  # little click ring while the left button is held
        d.ellipse((x - 14, y - 14, x + 26, y + 26), outline=(120, 220, 160, 220), width=2)


def draw_zzz(d, cx, cy, t, dh):
    fnt = FONT_B
    for i in range(3):
        phase = (t * 0.55 + i * 0.42) % 1.35
        tt = phase / 1.35
        alpha = int(235 * math.sin(math.pi * tt))
        if alpha < 10:
            continue
        size = int(dh * (0.22 + 0.09 * i) * (0.7 + 0.5 * tt))
        f = ImageFont.truetype(fnt, max(9, size))
        zx = cx + dh * 0.34 + tt * dh * 0.42 + i * 4
        zy = cy - dh * 0.42 - tt * dh * 0.75 - i * 5
        d.text((zx + 1, zy + 1), "Z", font=f, fill=(0, 0, 0, alpha // 3))
        d.text((zx, zy), "Z", font=f, fill=(255, 255, 255, alpha))


def _heart(d, cx, cy, s, col):
    r = s * 0.36
    d.ellipse((cx - 2 * r, cy - r * 1.5, cx, cy + r * 0.5), fill=col)
    d.ellipse((cx, cy - r * 1.5, cx + 2 * r, cy + r * 0.5), fill=col)
    d.polygon([(cx - 2 * r, cy - r * 0.2), (cx + 2 * r, cy - r * 0.2), (cx, cy + s)], fill=col)


def draw_notes(d, cx, cy, t, dh):
    for i in range(2):
        tt = (t + i * 0.5) % 1.0
        alpha = int(240 * math.sin(math.pi * tt))
        if alpha < 12:
            continue
        fsize = int(dh * (0.30 + 0.07 * i))
        f = ImageFont.truetype(FONT_B, max(10, fsize))
        nx = cx + dh * 0.30 + tt * dh * 0.42 + i * 7
        ny = cy - dh * 0.36 - tt * dh * 0.55 - i * 5
        d.text((nx + 1, ny + 1), "\u266A", font=f, fill=(0, 0, 0, alpha // 3))
        d.text((nx, ny), "\u266A", font=f, fill=(150, 220, 255, alpha))


def draw_hearts(d, cx, cy, t, dh):
    for i in range(2):
        tt = min(1.0, t + i * 0.18)
        alpha = int(245 * math.sin(math.pi * tt))
        if alpha < 8:
            continue
        hs = dh * (0.16 + 0.05 * i)
        hx = cx + dh * 0.30 + tt * dh * 0.45 + i * 6
        hy = cy - dh * 0.40 - tt * dh * 0.45 - i * 5
        _heart(d, hx, hy, hs, (255, 92, 122, int(alpha * (1 - i * 0.25))))


def draw_caption(d, text):
    f = ImageFont.truetype(FONT_B, 17)
    tw = int(d.textlength(text, font=f))
    x, y = 16, H - 34 - 46
    d.rounded_rectangle((x, y, x + tw + 28, y + 34), 10, fill=(10, 12, 18, 205), outline=(90, 98, 120, 200), width=1)
    d.text((x + 14, y + 7), text, font=f, fill=(240, 244, 250, 255))


# --------------------------------------------------------------------------- #
# the scripted scenario
# --------------------------------------------------------------------------- #
def build_frames():
    sp = Sprites(CH)
    frames = []  # dict: img, cx, cy, cur(x,y), caption, pressed, zzz, hearts

    def add(cat, cx, cy, cur, cap, pressed=False, zzz=None, hearts=None, notes=None, smear=False):
        frames.append(dict(cat=cat, cx=cx, cy=cy, cur=cur, cap=cap, pressed=pressed, zzz=zzz, hearts=hearts, notes=notes, smear=smear))

    # 1) chasing the cursor (side view, running left)
    cap = "chasing the cursor"
    for i in range(14):
        t = i / 13
        cur = (560 - 230 * t, 250 + 24 * t)
        cx = 830 - 470 * min(1.0, t * 1.15)
        cy = cur[1] - 4 + 3 * math.sin(i * 1.9)
        add(sp.run_l[[0, 3, 1, 2][i % 4]], cx, cy, cur, cap)

    # 2) moving straight up -> top-down view
    cap = "top-down when you move straight up"
    for i in range(12):
        t = i / 11
        cur = (372, 300 - 185 * t)
        cy = cur[1] + 78 - 6 * math.sin(i * 1.7)
        add(sp.top[[0, 3, 1, 2][i % 4]], cur[0] - 6, cy, cur, cap)

    # 3) arrival: sniffing the cursor
    cap = "sniffing the cursor for two seconds"
    cur = (372, 108)
    for i, k in enumerate([0, 1, 2, 1, 2, 1, 2, 1, 2, 1]):
        add(sp.sniff_r[k], cur[0] - 40, cur[1] + 18, cur, cap)

    # 4) paw swipe
    cap = "a playful paw swipe"
    for i in range(5):
        t = i / 4
        off = 14 * math.sin(math.pi * t)
        add(sp.swipe_r, cur[0] - 40 + off, cur[1] + 18, cur, cap)

    # 5) grooming her paws
    cap = "grooming her paws"
    for i in range(8):
        k = [1, 2, 0, 3][i % 4]
        add(sp.groom_r[k], cur[0] - 40, cur[1] + 18, cur, cap)

    # 6) rolling on her back for belly rubs + purr hearts
    cap = "belly up for rubs (hover her: purr hearts)"
    for i in range(8):
        k = i % 4
        add(sp.belly_r[k], cur[0] - 46, cur[1] + 22, cur, cap, hearts=(i / 8.0))

    # 7) zoomies across the screen
    cap = "zoomies"
    cur = (480, 110)
    for i in range(10):
        t = i / 9
        add(sp.run_r[[0, 3, 1, 2][i % 4]], 120 + 740 * t, 300 - 8 * abs(math.sin(i * 1.8)), cur, cap)

    # 8) stalking a still cursor ... pounce
    cap = "stalking… pounce!"
    cur = (700, 250)
    for i in range(6):
        add(sp.crouch_r[i % 4], 600 + 3 * math.sin(i * 2.2), 262, cur, cap)
    for i in range(4):
        add(sp.run_r[[0, 1, 2, 3][i % 4]], 620 + i * 14, 252 - i * 2, cur, cap)

    # 9) napping with Zzz
    cap = "nap time when the cursor is still (Zzz)"
    rest = (cur[0] - 40, cur[1] + 20)
    for i in range(10):
        add(sp.sleep_r, rest[0], rest[1], cur, cap, zzz=i * 0.12)

    # 10) big wake-up stretch
    cap = "wake-up stretch"
    for i in range(4):
        add(sp.stretch_r[i], rest[0], rest[1] + 4, cur, cap)

    # 11) scratching the screen while the left mouse button is held
    cap = "scratching the screen while you drag (hold left mouse)"
    for i in range(10):
        t = i / 9
        cur = (430 + 250 * t, 300 + 26 * t)
        add(sp.scratch[i % 4], cur[0] - 44, cur[1] + 20, cur, cap, pressed=True)

    # 12) music plays -> the moonwalk / spin / tiptoe routine with music notes
    cap = "music! moonwalk → spin → tiptoe  …then back the other way ♪"
    cur = (480, 330)
    restx = cur[0] - 40
    resty = cur[1] - 12
    # loop 1: faces right, moonwalks gliding to the LEFT
    for i in range(24):
        k = (i // 6) % 2
        add(sp.dance[k], restx - i * 2.0, resty, cur, cap, notes=(i / 24.0))
    for i, k in enumerate([2, 2, 2, 3, 3, 3]):
        add(sp.dance[k], restx - 48, resty, cur, cap, notes=0.3 + i / 12.0, smear=True)
    for i in range(8):
        add(sp.dance[4], restx - 48, resty, cur, cap, notes=0.6 + i / 16.0)
    for i in range(8):
        add(sp.dance[5], restx - 48, resty, cur, cap, notes=0.7 + i / 16.0)
    # loop 2: turns around (mirrored) and moonwalks gliding to the RIGHT
    bx = restx - 48
    for i in range(24):
        k = (i // 6) % 2
        add(sp.dance_l[k], bx + i * 2.0, resty, cur, cap, notes=(i / 24.0))
    for i, k in enumerate([2, 2, 2, 3, 3, 3]):
        add(sp.dance_l[k], bx + 48, resty, cur, cap, notes=0.3 + i / 12.0, smear=True)
    for i in range(8):
        add(sp.dance_l[4], bx + 48, resty, cur, cap, notes=0.6 + i / 16.0)
    for i in range(8):
        add(sp.dance_l[5], bx + 48, resty, cur, cap, notes=0.7 + i / 16.0)

    cap = "…and back to sitting by your cursor"
    cur = (680, 326)
    for i in range(6):
        add(sp.sit_r, cur[0] - 40, cur[1] + 18, cur, cap, hearts=(i / 6.0))
    return frames


def main():
    os.makedirs(MEDIA, exist_ok=True)
    bg = make_bg()
    frames = build_frames()
    rendered = []
    for f in frames:
        im = bg.copy()
        cat = f["cat"]
        d = ImageDraw.Draw(im, "RGBA")
        # shadow
        sw = max(26, cat.width * 0.55)
        sh = max(8, cat.height * 0.10)
        for i in range(3):
            g = i * 4
            d.ellipse((f["cx"] - sw / 2 - g, f["cy"] + cat.height * 0.44 - sh / 2 - g * 0.4,
                       f["cx"] + sw / 2 + g, f["cy"] + cat.height * 0.44 + sh / 2 + g * 0.5),
                      fill=(0, 0, 0, 30 - i * 9))
        if f.get("smear"):
            for k, (gs, ga) in enumerate([(0.86, 0.30), (0.70, 0.18), (0.55, 0.10)], start=1):
                gw = max(4, int(cat.width * gs)); gh = cat.height
                ghost = cat.resize((gw, gh), Image.LANCZOS)
                al = ghost.split()[3].point(lambda v, a=ga: int(v * a))
                ghost.putalpha(al)
                im.alpha_composite(ghost, (int(f["cx"] - gw / 2 + (k * 12)), int(f["cy"] - gh / 2)))
        im.alpha_composite(cat, (int(f["cx"] - cat.width / 2), int(f["cy"] - cat.height / 2)))
        d = ImageDraw.Draw(im, "RGBA")
        if f["hearts"] is not None:
            draw_hearts(d, f["cx"], f["cy"], f["hearts"], cat.height)
        if f.get("notes") is not None:
            draw_notes(d, f["cx"], f["cy"], f["notes"], cat.height)
        if f["zzz"] is not None:
            draw_zzz(d, f["cx"], f["cy"], f["zzz"], cat.height)
        draw_cursor(d, f["cur"][0], f["cur"][1], f["pressed"])
        draw_caption(d, f["cap"])
        rendered.append(im.convert("RGB"))

    # one screenshot for the README (a nice sniffing frame)
    shot = rendered[0]
    for i, f in enumerate(frames):
        if f["cap"].startswith("chasing") and i == 8:
            shot = rendered[i]
    shot.save(os.path.join(MEDIA, "screenshot.png"), optimize=True)

    # shared global palette for the GIF (one palette for every frame -> no per-frame garbage)
    mont = Image.new("RGB", (W * 4, H * 3))
    picks = rendered[:: max(1, len(rendered) // 12)][:12]
    for i, im in enumerate(picks):
        mont.paste(im, ((i % 4) * W, (i // 4) * H))
    palette = mont.quantize(colors=128, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)
    pframes = [im.quantize(palette=palette, dither=Image.Dither.NONE) for im in rendered]
    out = os.path.join(MEDIA, "iru-demo.gif")
    pframes[0].save(out, save_all=True, append_images=pframes[1:], duration=70, loop=0, optimize=True, disposal=1)
    print("wrote", out, os.path.getsize(out), "bytes;", len(pframes), "frames")
    print("wrote", os.path.join(MEDIA, "screenshot.png"))


if __name__ == "__main__":
    main()

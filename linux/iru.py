#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
Catch Me If Iru Can  -  a tiny desktop pet for Linux.

Iru, a seal-point Siamese cat, lives on your desktop and chases your mouse
cursor around. She sits down next to the pointer, sniffs it, grooms her paws,
plays a paw swipe, rolls on her back, naps and - if you hold the left mouse
button - stands up and scratches the screen with you.

Requires: Python 3.9+ and PySide6 (pip install PySide6) on an X11 session.
Wayland note: Wayland does not let normal apps read the global pointer, so Iru
only works properly in an X11 / Xorg session (or XWayland games are fine, the
session itself has to be X11).

Run:      python3 iru.py
Options:  --size 80     cat height in px (40..400)
          --speed 100   chase speed in percent (40..250)
          --nap 40      seconds of cursor stillness before she curls up asleep
          --no-antics / --no-playful
          --tray-off    no system tray icon (Wayland sometimes hides it)
"""
import argparse
import ctypes
import ctypes.util
import json
import math
import os
import random
import subprocess
import sys
import threading
import time

try:
    from PySide6.QtCore import Qt, QTimer, QPoint, QRectF, QSize
    from PySide6.QtGui import QPainter, QPixmap, QColor, QFont, QTransform, QIcon, QRadialGradient, QPainterPath, QPolygonF
    from PySide6.QtWidgets import QApplication, QWidget, QSystemTrayIcon, QMenu
except ImportError:
    sys.stderr.write("Catch Me If Iru Can needs PySide6:  pip install PySide6\n")
    sys.exit(1)

APP_NAME = "Catch Me If Iru Can"
VERSION = "1.2.3"
HERE = os.path.dirname(os.path.abspath(__file__))
SPRITES = os.path.join(HERE, "sprites")
CONFIG_PATH = os.path.join(os.path.expanduser("~"), ".config", "iru", "config.json")

STOP_D = 26.0
GO_D = 78.0
RUN_ORDER = [0, 3, 1, 2]
GROOM_ORDER = [1, 2, 0, 3]


# --------------------------------------------------------------------------- #
# settings
# --------------------------------------------------------------------------- #
DEFAULT_CONFIG = {
    "size": 80,        # cat height in px
    "speed": 100,      # chase speed %
    "nap": 40,         # seconds of still cursor before she sleeps
    "playful": True,
    "antics": True,
    "dance": True,     # dance when music is playing (beat detection; silent for movie audio)
}


def load_config():
    cfg = dict(DEFAULT_CONFIG)
    try:
        with open(CONFIG_PATH, "r", encoding="utf-8") as fh:
            data = json.load(fh)
        for key in cfg:
            if key in data:
                cfg[key] = data[key]
    except Exception:
        pass
    return cfg


# --------------------------------------------------------------------------- #
# X11 global left-button state (ctypes, no extra packages)
# --------------------------------------------------------------------------- #
class _X11Buttons:
    def __init__(self):
        self.ok = False
        self.dpy = None
        self.root = 0
        try:
            name = ctypes.util.find_library("X11") or "libX11.so.6"
            self.lib = ctypes.CDLL(name)
            self.lib.XOpenDisplay.restype = ctypes.c_void_p
            self.lib.XOpenDisplay.argtypes = [ctypes.c_char_p]
            self.lib.XDefaultRootWindow.restype = ctypes.c_ulong
            self.lib.XDefaultRootWindow.argtypes = [ctypes.c_void_p]
            self.lib.XQueryPointer.argtypes = [ctypes.c_void_p, ctypes.c_ulong,
                                               ctypes.POINTER(ctypes.c_ulong), ctypes.POINTER(ctypes.c_ulong),
                                               ctypes.POINTER(ctypes.c_int), ctypes.POINTER(ctypes.c_int),
                                               ctypes.POINTER(ctypes.c_int), ctypes.POINTER(ctypes.c_int),
                                               ctypes.POINTER(ctypes.c_uint)]
            dpy = self.lib.XOpenDisplay(None)
            if not dpy:
                return
            self.dpy = dpy
            self.root = self.lib.XDefaultRootWindow(dpy)
            self.ok = True
        except Exception:
            self.ok = False

    def left_down(self):
        if not self.ok:
            return False
        try:
            r = ctypes.c_ulong()
            c = ctypes.c_ulong()
            rx = ctypes.c_int()
            ry = ctypes.c_int()
            wx = ctypes.c_int()
            wy = ctypes.c_int()
            mask = ctypes.c_uint()
            if not self.lib.XQueryPointer(self.dpy, self.root, ctypes.byref(r), ctypes.byref(c),
                                          ctypes.byref(rx), ctypes.byref(ry), ctypes.byref(wx),
                                          ctypes.byref(wy), ctypes.byref(mask)):
                return False
            return bool(mask.value & 0x100)  # Button1Mask
        except Exception:
            return False


# --------------------------------------------------------------------------- #
# audio: loopback capture (parec) + "is this music or a movie?" beat classifier
# --------------------------------------------------------------------------- #
class AudioWatch:
    """Listens to the system's playback audio (PulseAudio/PipeWire monitor via parec).

    level        smoothed loudness 0..1
    music        True while the onsets look like music (steady beat, sustained) - she dances
    flux/beat/rit/bpm  diagnostics
    Movie dialog / explosions stay silent for her (no periodic beat, lots of gaps).
    Needs numpy; if parec or numpy is missing she simply does not dance.
    """

    def __init__(self):
        self.level = 0.0
        self.music = False
        self.flux = 0.0
        self.beat = 0.0
        self.rit = 0.0
        self.sust = 0.0
        self.bpm = 0
        self.source = ""      # "music" / "video" / "" (from MPRIS via playerctl)
        self.ready = False
        self._np = None
        try:
            import numpy  # noqa: F401
            self._np = numpy
        except Exception:
            return
        self._proc = None
        try:
            self._proc = self._open_parec()
        except Exception:
            self._proc = None
        if self._proc is None:
            return
        self.ready = True
        threading.Thread(target=self._run, daemon=True).start()

    @staticmethod
    def _open_parec():
        dev = "@DEFAULT_MONITOR@"
        try:
            out = subprocess.run(["pactl", "list", "short", "sources"], capture_output=True, text=True, timeout=3).stdout
            for line in out.splitlines():
                parts = line.split("\t")
                if len(parts) > 1 and "monitor" in parts[1].lower():
                    dev = parts[1]
                    break
        except Exception:
            pass
        for args in (["parec", "--format=float32le", "--rate=48000", "--channels=1", "--device=" + dev],
                     ["parec", "--format=float32le", "--rate=48000", "--channels=1"]):
            try:
                p = subprocess.Popen(args, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
                time.sleep(0.05)
                if p.poll() is None:
                    return p
            except Exception:
                pass
        return None

    @staticmethod
    def _check_source():
        """Ask MPRIS (playerctl) which player is playing: a music player / a video player / unknown."""
        try:
            players = subprocess.run(["playerctl", "-l"], capture_output=True, text=True, timeout=1.5).stdout.split()
        except Exception:
            return ""
        for pl in players:
            try:
                st = subprocess.run(["playerctl", "-p", pl, "status"], capture_output=True, text=True, timeout=1.5).stdout.strip()
            except Exception:
                continue
            if st != "Playing":
                continue
            name = pl.split(".")[0].lower()
            if name in ("spotify", "rhythmbox", "lollypop", "clementine", "strawberry", "elisa", "audacious", "amberol", "tauon", "quodlibet"):
                return "music"
            if name in ("vlc", "mpv", "celluloid", "totem", "smplayer", "dragonplayer"):
                return "video"
            try:
                artist = subprocess.run(["playerctl", "-p", pl, "metadata", "xesam:artist"], capture_output=True, text=True, timeout=1.5).stdout.strip()
            except Exception:
                artist = ""
            if artist:
                return "music"
        return ""

    def _run(self):
        np = self._np
        rate = 48000
        n_fft = 1024
        tick_n = int(rate * 0.030)
        ring = np.zeros(4096, dtype=np.float32)
        fill = 0
        win = np.hanning(n_fft).astype(np.float32)
        freqs = np.fft.rfftfreq(n_fft, 1.0 / rate)
        edges = 40.0 * (12000.0 / 40.0) ** (np.arange(25) / 24.0)
        bidx = [np.where((freqs >= edges[i]) & (freqs < edges[i + 1]))[0] for i in range(24)]
        bars = np.zeros(24, dtype=np.float32)
        prev = np.zeros(24, dtype=np.float32)
        env = np.zeros(128, dtype=np.float32)
        epos = efill = 0
        lvlh = np.zeros(90, dtype=np.float32)
        lpos = lfill = 0
        agc = -90.0
        baseline = 0.0
        beat = 0.0
        level = 0.0
        flux = 0.0
        best = 0.0
        rit = 0.0
        sust = 0.0
        flat = 0.0
        music = False
        last_music = -99.0
        ticks = 0
        src = ""
        last_src = -99.0
        acc = np.zeros(0, dtype=np.float32)
        try:
            while True:
                data = self._proc.stdout.read(4096)      # 1024 float32 = 21 ms of audio
                if not data:
                    break
                s = np.frombuffer(data, dtype=np.float32)
                n = len(s)
                if n >= ring.size:
                    ring[:] = s[-ring.size:]
                    fill = ring.size
                else:
                    ring = np.roll(ring, -n)
                    ring[-n:] = s
                    fill = min(ring.size, fill + n)
                acc = np.concatenate([acc, s])
                while acc.size >= tick_n:
                    cur = acc[:tick_n]
                    acc = acc[tick_n:]
                    ticks += 1
                    rms = float(np.sqrt(np.mean(cur * cur)))
                    db = 20.0 * math.log10(rms) if rms > 1e-6 else -90.0
                    audible = db > -80.0
                    if audible:
                        if agc <= -80.0:
                            agc = db
                        if db > agc:
                            agc += (db - agc) * 0.25
                        else:
                            agc += (db - agc) * 0.003
                    else:
                        agc += (-90.0 - agc) * 0.0006
                    lv = min(1.0, max(0.0, (db - (agc - 26.0)) / 26.0)) if audible else 0.0
                    level += (lv - level) * (0.55 if lv > level else 0.16)
                    exc = lv - baseline
                    if exc > 0.06:
                        b = min(1.0, exc * 2.0)
                        if b > beat:
                            beat = b
                    beat *= 0.80
                    baseline += (lv - baseline) * 0.045
                    if level < 0.006:
                        level = 0.0
                    # spectrum -> 24 bands -> onset flux
                    fl = 0.0
                    if audible and level > 0.006 and fill >= n_fft:
                        seg = ring[-n_fft:] * win
                        sp = np.abs(np.fft.rfft(seg)) / n_fft
                        pp = (sp[1:400] ** 2) + 1e-14
                        flat += ((math.exp(float(np.log(pp).mean())) / float(pp.mean())) - flat) * 0.10
                        for i in range(24):
                            ix = bidx[i]
                            mx = float(sp[ix].max()) if ix.size else 0.0
                            val = min(1.0, math.sqrt(mx * 6.0))
                            if val > bars[i]:
                                bars[i] = val
                            else:
                                bars[i] *= 0.85
                            d = float(bars[i]) - float(prev[i])
                            if d > 0.0:
                                fl += d
                        prev[:] = bars
                    flux += (fl - flux) * 0.4
                    env[epos] = fl
                    epos = (epos + 1) % 128
                    efill = min(128, efill + 1)
                    lvlh[lpos] = level if audible else 0.0
                    lpos = (lpos + 1) % 90
                    lfill = min(90, lfill + 1)

                    if ticks % 4 == 0:
                        n_e = efill
                        if n_e >= 45:
                            o = np.roll(env, -(epos % 128))[-n_e:]
                            m = float(o.mean())
                            var = float(((o - m) ** 2).sum())
                            best_lag = 0
                            bestr = 0.0
                            if var > 1e-7:
                                lags = np.arange(max(6, int(0.333 / 0.030)), min(n_e - 12, int(1.10 / 0.030)) + 1)
                                for lag in lags:
                                    a = o[:-lag] - m
                                    b = o[lag:] - m
                                    r = float((a * b).mean()) / (var / n_e)
                                    if r > bestr:
                                        bestr, best_lag = r, int(lag)
                            best += (bestr - best) * 0.55
                            bpm = int(round(60.0 / (best_lag * 0.030))) if best_lag > 0 else 0
                            sust = float((lvlh[:lfill] > 0.12).sum()) / max(1, lfill)
                            # rhythm regularity: are onset peaks evenly spaced?
                            if var > 1e-7:
                                sd = math.sqrt(var / n_e)
                                sm = (o + np.roll(o, 1) + np.roll(o, -1)) / 3.0
                                th = m + 0.45 * sd
                                peaks = []
                                lastp = -100
                                for i in range(1, n_e - 1):
                                    if sm[i] > sm[i - 1] and sm[i] >= sm[i + 1] and sm[i] > th and i - lastp >= 6:
                                        peaks.append(i)
                                        lastp = i
                                rv = 0.0
                                if len(peaks) >= 4:
                                    iv = np.diff(np.array(peaks, dtype=np.float32))
                                    mi = float(iv.mean())
                                    cv = float(iv.std()) / max(1e-6, mi)
                                    rv = max(0.0, 1.0 - cv / 0.28)
                                rit += (rv - rit) * 0.5
                            now_t = time.monotonic()
                            if now_t - last_src > 2.0:
                                last_src = now_t
                                src = self._check_source()
                                self.source = src
                            music_now = audible and sust >= 0.55 and bestr >= 0.22 and flux >= 0.04 and flat <= 0.040
                            if src == "music":
                                music_now = audible
                            elif src == "video":
                                music_now = False
                            if music_now:
                                music = True
                                last_music = now_t
                            elif music and now_t - last_music > 4.0:
                                music = False
                            self.bpm = bpm
                            self.beat = best
                            self.sust = sust
                            self.flat = flat
                    if music and time.monotonic() - last_music > 4.0:
                        music = False
                    self.level = level
                    self.music = music
                    self.flux = flux
                    self.rit = rit
        except Exception:
            pass


# --------------------------------------------------------------------------- #
# sprite set
# --------------------------------------------------------------------------- #
def _load(name):
    pm = QPixmap(os.path.join(SPRITES, name))
    if pm.isNull():
        return None
    return pm


def _scale(pm, w, h):
    from PySide6.QtCore import Qt as _Qt
    return pm.scaled(max(1, int(round(w))), max(1, int(round(h))), _Qt.AspectRatioMode.IgnoreAspectRatio,
                     _Qt.TransformationMode.SmoothTransformation)


def _mirror(pm):
    return pm.transformed(QTransform().scale(-1.0, 1.0))


class Sprites:
    """All poses, scaled so the sitting cat is `ch` px tall (same math as the Windows build)."""

    def __init__(self, ch):
        self.ch = ch
        s0 = _load("cat_sit.png")
        if s0 is None:
            raise SystemExit("sprites/ folder is missing (cat_sit.png not found next to iru.py)")
        r0 = _load("cat_run.png") or s0
        r1 = _load("cat_run2.png") or r0
        r2 = _load("cat_run3.png") or r0
        r3 = _load("cat_run4.png") or r1
        g0 = _load("cat_groom.png") or s0
        g1 = _load("cat_groom2.png") or g0
        g2 = _load("cat_groom3.png") or g0
        g3 = _load("cat_groom4.png") or g1
        sw0 = _load("cat_swipe.png") or s0
        cr0 = _load("cat_crouch.png") or s0
        cr1 = _load("cat_crouch2.png") or cr0
        cr2 = _load("cat_crouch3.png") or cr0
        cr3 = _load("cat_crouch4.png") or cr1
        slp = _load("cat_sleep.png") or s0
        bl0 = _load("cat_belly.png") or s0
        bl1 = _load("cat_belly2.png") or bl0
        bl2 = _load("cat_belly3.png") or bl0
        bl3 = _load("cat_belly4.png") or bl1
        sn0 = _load("cat_sniff.png") or s0
        sn1 = _load("cat_sniff2.png") or sn0
        sn2 = _load("cat_sniff3.png") or sn0
        sn3 = _load("cat_sniff4.png") or sn1
        sr0 = _load("cat_scratch.png") or s0
        sr1 = _load("cat_scratch2.png") or sr0
        sr2 = _load("cat_scratch3.png") or sr0
        sr3 = _load("cat_scratch4.png") or sr1
        st0 = _load("cat_stretch.png") or s0
        st1 = _load("cat_stretch2.png") or st0
        st2 = _load("cat_stretch3.png") or st0
        st3 = _load("cat_stretch4.png") or st1
        tp0 = _load("cat_top.png") or r0
        tp1 = _load("cat_top2.png") or tp0
        tp2 = _load("cat_top3.png") or tp1
        tp3 = _load("cat_top4.png") or tp0

        run_h = [0.72, 0.92, 0.72, 0.88]
        raw_run = [r0, r1, r2, r3]
        self.run_r = []
        self.run_l = []
        for i in range(4):
            h = ch * run_h[i]
            w = raw_run[i].width() * h / raw_run[i].height()
            p = _scale(raw_run[i], w, h)
            self.run_r.append(p)
            self.run_l.append(_mirror(p))

        self.sit_r = _scale(s0, s0.width() * ch / s0.height() * 0.80, ch)
        self.sit_l = _mirror(self.sit_r)

        self.groom_r = []
        self.groom_l = []
        for src in (g0, g1, g2, g3):
            p = _scale(src, src.width() * ch / src.height() * 0.80, ch)
            self.groom_r.append(p)
            self.groom_l.append(_mirror(p))

        self.swipe_r = _scale(sw0, sw0.width() * ch / sw0.height() * 0.80, ch)
        self.swipe_l = _mirror(self.swipe_r)

        self.crouch_r = []
        self.crouch_l = []
        for src in (cr0, cr1, cr2, cr3):
            h = ch * 0.72
            p = _scale(src, src.width() * h / src.height(), h)
            self.crouch_r.append(p)
            self.crouch_l.append(_mirror(p))

        slh = ch * 0.60
        self.sleep_r = _scale(slp, slp.width() * slh / slp.height(), slh)
        self.sleep_l = _mirror(self.sleep_r)

        self.belly_r = []
        self.belly_l = []
        for src in (bl0, bl1, bl2, bl3):
            h = ch * 0.80
            p = _scale(src, src.width() * h / src.height(), h)
            self.belly_r.append(p)
            self.belly_l.append(_mirror(p))

        self.sniff_r = []
        self.sniff_l = []
        for src in (sn0, sn1, sn2, sn3):
            p = _scale(src, src.width() * ch / src.height() * 0.80, ch)
            self.sniff_r.append(p)
            self.sniff_l.append(_mirror(p))

        self.scratch = []
        for src in (sr0, sr1, sr2, sr3):
            self.scratch.append(_scale(src, src.width() * ch / src.height() * 0.88, ch))

        self.stretch_r = []
        self.stretch_l = []
        for src in (st0, st1, st2, st3):
            h = ch * 0.78
            p = _scale(src, src.width() * h / src.height(), h)
            self.stretch_r.append(p)
            self.stretch_l.append(_mirror(p))

        dn = [_load("cat_dance.png"), _load("cat_dance2.png"), _load("cat_dance3.png"),
              _load("cat_dance4.png"), _load("cat_dance5.png"), _load("cat_dance6.png")]
        self.dance_r = []
        self.dance_l = []
        for src in dn:
            if src is None:
                src = s0
            q = _scale(src, src.width() * ch / src.height() * 0.96, ch)
            self.dance_r.append(q)
            self.dance_l.append(_mirror(q))

        self.dh = float(ch)
        cand = [self.run_r[i].width() for i in range(4)] + [self.sit_r.width(), self.groom_r[0].width()]
        cand += [self.crouch_r[0].width(), self.crouch_r[1].width(), self.sleep_r.width(), self.stretch_r[0].width(),
                 self.swipe_r.width(), self.belly_r[0].width(), self.sniff_r[0].width(), self.scratch[0].width()]
        self.dw = float(max(cand))

        top_len = ch * 1.55
        self.top = []
        for src in (tp0, tp1, tp2, tp3):
            self.top.append(_scale(src, src.width() * top_len / src.height() * 0.80, top_len))

        diag = math.ceil(math.sqrt(self.dw * self.dw + self.dh * self.dh))
        for p in self.top:
            diag = max(diag, math.ceil(math.sqrt(p.width() ** 2 + p.height() ** 2)))
        self.W = int(diag + 20)
        self.H = int(diag + 20)


# --------------------------------------------------------------------------- #
# the pet
# --------------------------------------------------------------------------- #
class Iru(QWidget):
    def __init__(self, cfg, use_tray=True):
        super().__init__(None)
        flags = (Qt.WindowType.FramelessWindowHint | Qt.WindowType.WindowStaysOnTopHint |
                 Qt.WindowType.Tool | Qt.WindowType.WindowTransparentForInput |
                 Qt.WindowType.NoDropShadowWindowHint)
        self.setWindowFlags(flags)
        self.setAttribute(Qt.WidgetAttribute.WA_TranslucentBackground, True)
        self.setAttribute(Qt.WidgetAttribute.WA_ShowWithoutActivating, True)
        self.setAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents, True)
        self.setWindowTitle("Iru")
        self.setMouseTracking(False)

        self.sp = Sprites(int(cfg.get("size", 80)))
        self.speed_pct = max(40, min(250, int(cfg.get("speed", 100))))
        self.nap_after = max(5, min(3600, int(cfg.get("nap", 40))))
        self.playful = bool(cfg.get("playful", True))
        self.antics = bool(cfg.get("antics", True))
        self.paused = False

        self.W, self.H = self.sp.W, self.sp.H
        self.dw, self.dh = self.sp.dw, self.sp.dh
        self.resize(self.W, self.H)

        self.x11 = _X11Buttons()
        self.rnd = random.Random()

        # ---- state (same state machine as the Windows version) ----
        self.cx = 0.0
        self.cy = 0.0
        self.vx = 0.0
        self.vy = 0.0
        self.dir = 1
        self.sitting = True
        self.sitT = 0.0
        self.runPhase = 0.0
        self.runFrame = 0
        self.angDeg = 0.0
        self.useTop = False
        self.grooming = False
        self.groomT = 0.0
        self.groomAnim = 0.0
        self.groomLen = 0.0
        self.swipeT = -1.0
        self.swipeCool = 0.0
        self.dancing = False
        self.danceT = 0.0
        self.spin_pivot = 0.0
        self.spin_sqx = 1.0
        self.spin_active = False
        self.spin_theta = 0.0
        self.sniffing = False
        self.sniffT = 0.0
        self.napping = False
        self.napAnim = 0.0
        self.napCool = 0.0
        self.stretching = -1.0
        self.bellyUp = False
        self.bellyT = 0.0
        self.stalking = False
        self.stalkT = 0.0
        self.stalkClock = 0.0
        self.stalkCool = 0.0
        self.zooming = False
        self.zoomPasses = 0
        self.zoomDirX = 1
        self.zoomX = 0.0
        self.zoomY = 0.0
        self.zoomSpeedMul = 1.0
        self.scratching = False
        self.scratchT = 0.0
        self.hoverT = 0.0
        self.purrUntil = 0.0
        self.nextGroomAt = 1.6 + self.rnd.random() * 1.8
        self.cursorStillT = 0.0
        self.lastCur = None
        self.aimDeg = 0.0
        self.uxs = 0.0
        self.uys = 0.0
        self.lastRender = -1.0
        self.t0 = time.monotonic()
        self.lastTick = 0.0
        self.lastPaint = None        # (img, ox, oy, bob, sq, rot, zzz, hearts)
        self.paint_needed = True
        self._tick = QTimer(self)
        self._tick.setTimerType(Qt.TimerType.PreciseTimer)
        self._tick.timeout.connect(self.on_tick)

        self.tray = None
        if use_tray:
            self._setup_tray()

        self.audio = None
        if cfg.get("dance", True):
            try:
                self.audio = AudioWatch()
            except Exception:
                self.audio = None

        # start a bit left of the cursor
        cur = QCursorPos()
        self.cx = float(cur[0])
        self.cy = float(cur[1])
        self.lastCur = cur
        self.move(int(round(self.cx - self.W / 2)), int(round(self.cy - self.H / 2)))

    # ---------------- tray ----------------
    def _setup_tray(self):
        try:
            if not QSystemTrayIcon.isSystemTrayAvailable():
                return
            icon = QIcon(self.sp.sit_r.scaled(48, 48, Qt.AspectRatioMode.KeepAspectRatio,
                                               Qt.TransformationMode.SmoothTransformation))
            tray = QSystemTrayIcon(icon, self)
            tray.setToolTip("Iru is ready!!!")
            menu = QMenu()
            act_pause = menu.addAction("Pause Iru")
            act_pause.triggered.connect(self.toggle_pause)
            size_menu = menu.addMenu("Size")
            for name, px in (("Small", 60), ("Normal", 80), ("Large", 115), ("Huge", 160)):
                a = size_menu.addAction(name)
                a.triggered.connect(lambda checked=False, p=px: self.set_size(p))
            menu.addSeparator()
            act_quit = menu.addAction("Quit")
            act_quit.triggered.connect(self.quit_app)
            tray.setContextMenu(menu)
            tray.activated.connect(lambda reason: self.toggle_pause()
                                   if reason == QSystemTrayIcon.ActivationReason.Trigger else None)
            tray.show()
            self.tray = tray
            self._pause_action = act_pause
        except Exception:
            self.tray = None
            self._pause_action = None

    def toggle_pause(self):
        self.paused = not self.paused
        if self._pause_action is not None:
            self._pause_action.setText("Resume Iru" if self.paused else "Pause Iru")
        if not self.paused:
            self.lastTick = time.monotonic() - self.t0

    def set_size(self, px):
        px = max(40, min(400, int(px)))
        cur = QCursorPos()
        self.sp = Sprites(px)
        self.W, self.H = self.sp.W, self.sp.H
        self.dw, self.dh = self.sp.dw, self.sp.dh
        self.resize(self.W, self.H)
        self.paint_needed = True
        self.lastRender = -1.0
        self.render(self.now())

    def quit_app(self):
        try:
            self._tick.stop()
            if self.tray is not None:
                self.tray.hide()
        except Exception:
            pass
        QApplication.instance().quit()

    # ---------------- helpers ----------------
    def now(self):
        return time.monotonic() - self.t0

    def vscreen(self):
        """virtual desktop rectangle in global coords."""
        scr = QApplication.screens()
        left = min(s.geometry().x() for s in scr)
        top = min(s.geometry().y() for s in scr)
        right = max(s.geometry().x() + s.geometry().width() for s in scr)
        bottom = max(s.geometry().y() + s.geometry().height() for s in scr)
        return left, top, right, bottom

    @staticmethod
    def norm_rot(deg):
        while deg > 90:
            deg -= 360
        while deg < -90:
            deg += 360
        return deg

    @staticmethod
    def norm_rot_full(deg):
        while deg > 180:
            deg -= 360
        while deg < -180:
            deg += 360
        return deg

    # ---------------- main tick ----------------
    def showEvent(self, ev):
        super().showEvent(ev)
        self._tick.start(15)

    def on_tick(self):
        now = self.now()
        dt = now - self.lastTick
        self.lastTick = now
        if dt <= 0:
            return
        if dt > 0.1:
            dt = 0.1
        if self.paused:
            return

        vleft, vtop, vright, vbottom = self.vscreen()
        cur = QCursorPos()
        cx = float(cur[0])
        cy = float(cur[1])

        # is the pointer standing still?
        if self.lastCur is not None and cur[0] == self.lastCur[0] and cur[1] == self.lastCur[1]:
            self.cursorStillT += dt
        else:
            self.cursorStillT = 0.0
        self.lastCur = cur

        ax = cx - self.cx
        ay = cy - self.cy
        alen = math.hypot(ax, ay)
        ux = ax / alen if alen > 0.001 else float(self.dir)
        uy = ay / alen if alen > 0.001 else 0.0
        uxs, uys = ux, uy
        self.uxs, self.uys = uxs, uys
        aim_deg = math.degrees(math.atan2(ay, ax))
        self.aimDeg = aim_deg
        if abs(cx - self.cx) > 6:
            self.dir = 1 if cx > self.cx else -1

        lmb = self.x11.left_down()
        scratch_on = lmb and self.antics
        speed = 520.0 * (self.speed_pct / 100.0)

        music_now = bool(self.audio is not None and self.audio.music and self.audio.level > 0.01)
        if not music_now:
            self.dancing = False

        # rest target: left of and below the cursor
        R = self.dw * 0.27
        tx = cx - R
        ty = cy + self.dh * 0.22
        flipped = False
        if tx < vleft + self.W / 2.0 + 2:
            tx = cx + R
            flipped = True
        if self.zooming:
            tx = self.zoomX
            ty = self.zoomY
        ctx = max(vleft + self.W / 2.0, min(vright - self.W / 2.0, tx))
        cty = max(vtop + self.H / 2.0, min(vbottom - self.H / 2.0, ty))
        dist = math.hypot(ctx - self.cx, cty - self.cy)

        changed = False

        if scratch_on and self.sitting:
            self.sitting = False
            self.sitT = 0.0
            self.runPhase = 0.0
            self.swipeT = -1.0
            self.grooming = self.bellyUp = self.stalking = self.sniffing = self.napping = False
            self.stretching = -1.0
            self.angDeg = aim_deg
            self.useTop = False
            self.zooming = False

        if self.sitting:
            self.sitT += dt
            self.swipeCool -= dt
            self.stalkCool -= dt

            if self.napping:
                self.napAnim += dt
                if self.cursorStillT < 0.25 or alen < max(30.0, self.sp.sit_r.width() * 0.80) or music_now:
                    self.napping = False
                    self.napCool = now + 30.0
                    if self.antics:
                        self.stretching = 0.0
                    self.nextGroomAt = self.sitT + 1.6 + self.rnd.random() * 1.6
                    changed = True
                elif now - self.lastRender >= 0.050:
                    changed = True
            elif self.stretching >= 0:
                self.stretching += dt
                if self.stretching > 0.99:
                    self.stretching = -1.0
                changed = True
            elif self.swipeT >= 0:
                self.swipeT += dt
                if self.swipeT > 0.24:
                    self.swipeT = -1.0
                    self.swipeCool = 1.0 + self.rnd.random() * 1.4
                changed = True
            elif music_now and not self.grooming and not self.bellyUp and not self.sniffing and not self.stalking and self.stretching < 0:
                # music is playing: moonwalk glide, one-toe spin, frozen tiptoe, anti-gravity lean (8.4 s),
                # then the direction flips and she moonwalks back the other way - forever while music plays
                self.dancing = True
                self.danceT += dt
                loop_pos = self.danceT % 8.4
                loop_no = int(self.danceT / 8.4)
                self.dir = 1 if loop_no % 2 == 0 else -1     # every loop she turns around
                if loop_pos < 3.2:
                    # moonwalk: she glides BACKWARD, i.e. opposite to the way she faces
                    gx = self.cx + (1.0 if self.dir < 0 else -1.0) * 34.0 * dt
                    half = self.dw * 0.60
                    if vleft + half < gx < vright - half:
                        self.cx = gx
                changed = True
            elif dist > GO_D or (not flipped and self.cx > cx - 10.0):
                self.sitting = False
                self.sitT = 0.0
                self.runPhase = 0.0
                self.swipeT = -1.0
                self.grooming = self.bellyUp = self.stalking = self.sniffing = False
                self.angDeg = aim_deg
                self.useTop = abs(uy) > abs(ux) * 1.1
            elif self.stalking:
                self.stalkT += dt
                self.stalkClock += dt
                if self.stalkT > 0.65:
                    self.stalking = False
                    self.sitting = False
                    self.runPhase = 0.0
                    self.grooming = False
                    self.swipeT = -1.0
                    self.angDeg = aim_deg
                    self.useTop = abs(uy) > abs(ux) * 1.1
                    self.vx = ux * speed * 1.6
                    self.vy = uy * speed * 1.6
                    self.stalkCool = 14.0 + self.rnd.random() * 24.0
                    changed = True
                else:
                    changed = True
            elif self.sniffing:
                self.sniffT += dt
                if self.sniffT > 2.0:
                    self.sniffing = False
                    self.nextGroomAt = self.sitT + 1.6 + self.rnd.random() * 1.8
                changed = True
            elif self.bellyUp:
                self.bellyT += dt
                if alen < self.dw * 0.30 and now > self.purrUntil:
                    self.purrUntil = now + 0.9
                    changed = True
                if self.bellyT > 2.45:
                    self.bellyUp = False
                    self.nextGroomAt = self.sitT + 1.2 + self.rnd.random() * 1.6
                changed = True
            elif self.grooming:
                self.groomT += dt
                self.groomAnim += dt
                if self.groomT > 2.6 + self.groomLen:
                    self.grooming = False
                    self.nextGroomAt = self.sitT + 1.4 + self.rnd.random() * 2.0
                changed = True
            else:
                if self.antics and self.cursorStillT > self.nap_after and self.sitT > 3 and now > self.napCool:
                    self.napping = True
                    self.napAnim = 0.0
                    changed = True
                elif (self.antics and self.cursorStillT > 1.0 and 40 < alen < 320 and self.stalkCool <= 0
                      and self.rnd.random() < 0.3):
                    self.stalking = True
                    self.stalkT = 0.0
                    self.stalkClock = 0.0
                    changed = True
                elif self.sitT > self.nextGroomAt:
                    r = self.rnd.random()
                    if r < 0.30 and self.playful and alen < 240:
                        self.swipeT = 0.0
                        self.nextGroomAt = self.sitT + 1.2 + self.rnd.random() * 1.6
                    elif self.antics and r < 0.42:
                        self.bellyUp = True
                        self.bellyT = 0.0
                    elif self.antics and r < 0.56:
                        self.zooming = True
                        self.zoomPasses = 2 + self.rnd.randrange(2)
                        self.zoomDirX = 1 if self.rnd.random() < 0.5 else -1
                        self.zoomY = self.cy
                        amp = 420 + self.rnd.random() * 500
                        zx1 = self.cx + self.zoomDirX * amp
                        if zx1 < vleft + self.W / 2.0 or zx1 > vright - self.W / 2.0:
                            self.zoomDirX = -self.zoomDirX
                            zx1 = self.cx + self.zoomDirX * amp
                        self.zoomX = max(vleft + self.W / 2.0, min(vright - self.W / 2.0, zx1))
                        self.zoomSpeedMul = 2.0
                        self.sitting = False
                        self.sitT = 0.0
                        self.runPhase = 0.0
                        self.useTop = False
                        self.angDeg = 0.0 if self.zoomDirX > 0 else 180.0
                        self.dir = self.zoomDirX
                    else:
                        self.grooming = True
                        self.groomT = 0.0
                        self.groomAnim = 0.0
                        self.groomLen = self.rnd.random() * 2.2
                    changed = True

                # hover purr: pointer resting on her
                if alen < max(30.0, self.sp.sit_r.width() * 0.80):
                    self.hoverT += dt
                else:
                    self.hoverT = 0.0
                if self.hoverT > 0.22 and now > self.purrUntil:
                    self.purrUntil = now + 0.9
                    changed = True

            if self.sitting and now - self.lastRender >= (0.050 if (self.grooming or self.napping) else 0.080):
                changed = True

        if not self.sitting:
            if not self.zooming:
                rt = abs(uy) / max(0.0001, abs(ux))
                if rt > 1.30:
                    self.useTop = True
                elif rt < 0.95:
                    self.useTop = False
                d_ang = aim_deg - self.angDeg
                while d_ang > 180:
                    d_ang -= 360
                while d_ang < -180:
                    d_ang += 360
                self.angDeg += d_ang * (1.0 - math.exp(-dt * 14.0))

            ex = ctx - self.cx
            ey = cty - self.cy
            gain = 5.0 if self.zooming else 4.2
            vmax = speed * (self.zoomSpeedMul if self.zooming else 1.0)
            want_vx = ex * gain
            want_vy = ey * gain
            vm = math.hypot(want_vx, want_vy)
            if vm > vmax:
                want_vx *= vmax / vm
                want_vy *= vmax / vm
            k = 1.0 - math.exp(-dt * 9.0)
            self.vx += (want_vx - self.vx) * k
            self.vy += (want_vy - self.vy) * k
            self.cx += self.vx * dt
            self.cy += self.vy * dt

            min_x, max_x = vleft + self.W / 2.0, vright - self.W / 2.0
            min_y, max_y = vtop + self.H / 2.0, vbottom - self.H / 2.0
            if self.cx < min_x:
                self.cx, self.vx = min_x, 0.0
            if self.cx > max_x:
                self.cx, self.vx = max_x, 0.0
            if self.cy < min_y:
                self.cy, self.vy = min_y, 0.0
            if self.cy > max_y:
                self.cy, self.vy = max_y, 0.0

            self.scratching = scratch_on and dist < 55.0
            if self.scratching:
                self.scratchT += dt
            else:
                self.scratchT = 0.0

            if self.zooming:
                self.dir = self.zoomDirX
                self.angDeg = 0.0 if self.zoomDirX > 0 else 180.0
                if dist < STOP_D + 8:
                    self.zoomPasses -= 1
                    if self.zoomPasses <= 0:
                        self.zooming = False
                        self.sitting = True
                        self.sitT = 0.0
                        self.nextGroomAt = 1.4 + self.rnd.random() * 1.6
                        self.vx = self.vy = 0.0
                    else:
                        self.zoomDirX = -self.zoomDirX
                        amp = 420 + self.rnd.random() * 500
                        self.zoomX = max(vleft + self.W / 2.0, min(vright - self.W / 2.0, self.cx + self.zoomDirX * amp))
                        self.zoomY = self.cy
            elif dist < STOP_D and not scratch_on:
                self.sitting = True
                self.sitT = 0.0
                self.swipeCool = 0.5 + self.rnd.random()
                self.grooming = False
                self.nextGroomAt = 1.6 + self.rnd.random() * 1.8
                self.sniffing = True
                self.sniffT = 0.0
                self.vx = self.vy = 0.0
                self.cx, self.cy = ctx, cty

            self.runPhase += dt
            nf = RUN_ORDER[int(self.runPhase / 0.070) % 4]
            if nf != self.runFrame:
                self.runFrame = nf
                changed = True
            changed = True

        if changed:
            self.render(now)

    # ---------------- render ----------------
    def render(self, now):
        self.lastRender = now
        sp = self.sp
        face_left = self.dir < 0
        ox = oy = bob = 0.0
        sq = 1.0
        rot = 0.0
        draw_zzz = False
        draw_hearts = False
        draw_notes = False
        self.spin_pivot = 0.0
        self.spin_sqx = 1.0
        self.spin_active = False
        img = None

        if not self.sitting and self.swipeT < 0:
            ph = self.runPhase / 0.070
            if self.scratching:
                sc = int(self.scratchT / 0.09) % 4
                img = sp.scratch[sc]
                bob = -abs(math.sin(self.scratchT * math.pi * 7.0)) * self.dh * 0.025
            elif self.useTop:
                img = sp.top[self.runFrame]
                sq = 1.0 + 0.028 * math.sin(ph * 2.0 * math.pi)
                rot = self.norm_rot_full(self.angDeg + 90.0)
            else:
                img = sp.run_l[self.runFrame] if face_left else sp.run_r[self.runFrame]
                bob = -abs(math.sin(ph * math.pi)) * self.dh * 0.05
                rot = self.norm_rot(self.angDeg - (180.0 if face_left else 0.0))
        elif self.swipeT >= 0 and self.sitting:
            img = sp.swipe_l if face_left else sp.swipe_r
            t = min(1.0, self.swipeT / 0.24)
            lunge = math.sin(t * math.pi)
            ox = self.uxs * self.dw * 0.12 * lunge
            oy = self.uys * self.dw * 0.10 * lunge
            sq = 1.0 + 0.030 * lunge
        elif self.stalking and self.sitting:
            ci = int(self.stalkClock / 0.085) % 4
            img = sp.crouch_l[ci] if face_left else sp.crouch_r[ci]
            rot = (-1.0 if face_left else 1.0) * 1.2 * math.sin(self.stalkClock * 2.0 * math.pi * 6.0)
            bob = self.dh * 0.02
        elif self.stretching >= 0 and self.sitting:
            si = min(3, int(self.stretching / 0.24))
            img = sp.stretch_l[si] if face_left else sp.stretch_r[si]
        elif self.sniffing and self.sitting:
            if self.sniffT < 0.26:
                si = 0
            elif self.sniffT < 0.52:
                si = 1
            else:
                si = 2 if (int((self.sniffT - 0.52) / 0.10) % 2 == 0) else 1
            img = sp.sniff_l[si] if face_left else sp.sniff_r[si]
            if si == 2:
                ox = self.dir * 2.0
                bob = self.dh * 0.008
        elif self.bellyUp and self.sitting:
            bi = int(self.bellyT / 0.35) % 4
            img = sp.belly_l[bi] if face_left else sp.belly_r[bi]
        elif self.grooming and self.sitting:
            gi = GROOM_ORDER[int((self.groomAnim / 0.10) % 4)]
            img = sp.groom_l[gi] if face_left else sp.groom_r[gi]
            low = gi in (0, 3)
            bob = self.dh * 0.012 if low else -self.dh * 0.018
        elif self.dancing and self.sitting:
            # 8.4 s loop: moonwalk (0-3.2 s, 8 slow strides) -> one-toe spin (3.2-4.4 s)
            # -> frozen tiptoe (4.4-6.4 s) -> anti-gravity lean (6.4-8.4 s)
            dtm = self.danceT % 8.4
            spin_flip = False
            if dtm < 3.2:
                dk = int(dtm / 0.40) % 2
            elif dtm < 4.4:
                # Tasmanian-devil spin IN PLACE on one toe: fast turn round the vertical axis (2.5 rev/s).
                # A flat sprite cannot really turn its back, so the body squeezes edge-on (width = |cos|)
                # and pops out mirrored - the classic cartoon turntable spin: upright, on the same toe
                th = (dtm - 3.2) * 2.0 * math.pi * 2.5
                cs = math.cos(th)
                self.spin_sqx = max(0.10, abs(cs))
                spin_flip = cs < 0
                self.spin_active = True
                self.spin_theta = th
                dk = 3
            elif dtm < 6.4:
                dk = 4
            else:
                dk = 5
            if (face_left != spin_flip):
                img = sp.dance_l[dk]
            else:
                img = sp.dance_r[dk]
            if 3.2 <= dtm < 4.4:
                rot = 0.0                                                # spin: stays on the toe, no lift, no tilt
                bob = 0.0
            elif dk == 4:
                bob = -abs(math.sin((dtm - 4.4) * 4.0)) * sp.dh * 0.008   # tiny toe bounce
            elif dk == 5:
                bob = math.sin((dtm - 6.4) * 3.2) * sp.dh * 0.004         # lean, trembling
            else:
                bob = -abs(math.sin(dtm * math.pi * 2.5)) * sp.dh * 0.012  # moonwalk bob
            draw_notes = True
        elif self.napping and self.sitting:
            img = sp.sleep_l if face_left else sp.sleep_r
            sq = 1.0 + 0.012 * math.sin(self.napAnim * 2.2)
            draw_zzz = True
        else:
            img = sp.sit_l if face_left else sp.sit_r
            sq = 1.0 + 0.010 * math.sin(self.sitT * 2.2)

        if self.purrUntil > now and self.sitting and not self.napping:
            draw_hearts = True

        self.paint_state = dict(img=img, ox=ox, oy=oy, bob=bob, sq=sq, rot=rot,
                                zzz=draw_zzz, hearts=draw_hearts, notes=draw_notes,
                                nap=self.napAnim, purr=self.purrUntil)
        self.move(int(round(self.cx - self.W / 2.0)), int(round(self.cy - self.H / 2.0)))
        self.update()

    # ---------------- painting ----------------
    def paintEvent(self, ev):
        st = getattr(self, "paint_state", None)
        if st is None:
            return
        p = QPainter(self)
        p.setRenderHint(QPainter.RenderHint.Antialiasing, True)
        p.setRenderHint(QPainter.RenderHint.SmoothPixmapTransform, True)

        img = st["img"]
        sq = st["sq"]
        ox, oy, bob, rot = st["ox"], st["oy"], st["bob"], st["rot"]
        W, H, dw, dh = self.W, self.H, self.dw, self.dh

        # soft shadow under her
        ground_y = H / 2.0 + dh * 0.55
        shadow_w = dw * 0.60 * sq
        shadow_h = max(8.0, dh * 0.085)
        sh_x = W / 2.0 - shadow_w / 2.0 + ox * 0.5
        p.setPen(Qt.PenStyle.NoPen)
        for i in range(4):
            grow = i * 5.0
            p.setBrush(QColor(0, 0, 0, 36 - i * 8))
            p.drawEllipse(QRectF(sh_x - grow, ground_y - shadow_h / 2.0 - grow * 0.5,
                                 shadow_w + grow * 2.0, shadow_h + grow))

        # sprite, rotated so she faces the cursor
        p.save()
        piv = self.spin_pivot
        p.translate(W / 2.0 + ox, H / 2.0 + oy + bob + piv)
        p.rotate(rot)
        draw_w = img.width() * sq * self.spin_sqx
        draw_h = img.height() * sq
        if self.spin_active:
            # motion smear: a few fainter copies at slightly earlier angles of the turn
            for k in (3, 2, 1):
                tk = self.spin_theta - k * 0.28
                sk = max(0.10, abs(math.cos(tk)))
                gw = draw_w * sk
                p.setOpacity(0.40 if k == 1 else (0.25 if k == 2 else 0.13))
                p.drawPixmap(QRectF(-gw / 2.0, -draw_h / 2.0 - piv, gw, draw_h), img,
                             QRectF(0, 0, img.width(), img.height()))
            p.setOpacity(1.0)
        p.drawPixmap(QRectF(-draw_w / 2.0, -draw_h / 2.0 - piv, draw_w, draw_h), img,
                     QRectF(0, 0, img.width(), img.height()))
        p.restore()

        if st["zzz"]:
            self._draw_zzz(p, st["nap"])
        if st["hearts"]:
            self._draw_hearts(p, st["purr"])
        if st.get("notes"):
            self._draw_notes(p)
        p.end()

    def _draw_zzz(self, p, nap_anim):
        W, H, dw, dh = self.W, self.H, self.dw, self.dh
        base_x = W / 2.0 + dw * 0.16
        base_y = H / 2.0 - dh * 0.30
        for i in range(3):
            phase = (nap_anim * 0.55 + i * 0.42) % 1.35
            t = phase / 1.35
            alpha = int(235 * math.sin(math.pi * t))
            if alpha < 8:
                continue
            size = dh * (0.13 + 0.05 * i) * (0.7 + 0.5 * t)
            f = QFont("DejaVu Sans")
            f.setPixelSize(max(8, int(round(size * 1.5))))
            f.setBold(True)
            f.setItalic(True)
            zx = base_x + t * dw * 0.22 + i * 3
            zy = base_y - t * dh * 0.55 - i * 4
            p.setFont(f)
            p.setPen(QColor(0, 0, 0, alpha // 3))
            p.drawText(QRectF(zx + 1.5, zy + 1.5, 80, 40), int(Qt.AlignmentFlag.AlignLeft), "Z")
            p.setPen(QColor(255, 255, 255, alpha))
            p.drawText(QRectF(zx, zy, 80, 40), int(Qt.AlignmentFlag.AlignLeft), "Z")

    def _draw_notes(self, p):
        W, H, dw, dh = self.W, self.H, self.dw, self.dh
        base_x = W / 2.0 + dw * 0.22
        base_y = H / 2.0 - dh * 0.34
        for i in range(2):
            phase = (self.danceT * 0.45 + i * 0.5) % 1.0
            t = phase
            alpha = int(240 * math.sin(math.pi * t))
            if alpha < 10:
                continue
            f = QFont("DejaVu Sans")
            f.setPixelSize(max(9, int(round(dh * (0.30 + 0.07 * i)))))
            f.setBold(True)
            nx = base_x + t * dw * 0.34 + i * 7
            ny = base_y - t * dh * 0.62 - i * 5
            p.setFont(f)
            p.setPen(QColor(0, 0, 0, alpha // 3))
            p.drawText(QRectF(nx + 1.5, ny + 1.5, 80, 50), int(Qt.AlignmentFlag.AlignLeft), "\u266A")
            p.setPen(QColor(150, 220, 255, alpha))
            p.drawText(QRectF(nx, ny, 80, 50), int(Qt.AlignmentFlag.AlignLeft), "\u266A")

    def _draw_hearts(self, p, purr_until):
        now = self.now()
        life = 0.9
        t = 1.0 - max(0.0, (purr_until - now) / life)
        t = min(1.0, max(0.0, t))
        W, H, dw, dh = self.W, self.H, self.dw, self.dh
        for i in range(2):
            tt = min(1.0, t + i * 0.18)
            alpha = int(245 * math.sin(math.pi * tt))
            if alpha < 6:
                continue
            hs = dh * (0.26 + 0.08 * i) * 0.5
            hx = W / 2.0 + dw * 0.08 + tt * dw * 0.18 + i * 5.0
            hy = H / 2.0 - (dh * 0.38 + tt * dh * 0.32) - i * 4.0
            path = QPainterPath()
            path.addEllipse(QRectF(hx - 2 * hs, hy - hs * 1.5, 2 * hs, 2 * hs))
            path.addEllipse(QRectF(hx, hy - hs * 1.5, 2 * hs, 2 * hs))
            poly = QPolygonF()
            poly.append(QPointF(hx - 2 * hs + 0.03 * hs * 2, hy - hs * 0.25))
            poly.append(QPointF(hx + 2 * hs, hy - hs * 0.25))
            poly.append(QPointF(hx, hy + hs * 1.04))
            path.addPolygon(poly)
            p.setPen(Qt.PenStyle.NoPen)
            p.setBrush(QColor(255, 90, 120, int(alpha * (1.0 - i * 0.25))))
            p.drawPath(path)


def QCursorPos():
    from PySide6.QtGui import QCursor
    pos = QCursor.pos()
    return pos.x(), pos.y()


# --------------------------------------------------------------------------- #
def main():
    ap = argparse.ArgumentParser(description="%s - Iru the Siamese chases your mouse cursor." % APP_NAME)
    ap.add_argument("--size", type=int, default=None, help="cat height in px (40..400, default 80)")
    ap.add_argument("--speed", type=int, default=None, help="chase speed %% (40..250, default 100)")
    ap.add_argument("--nap", type=int, default=None, help="seconds of still cursor before she naps (default 40)")
    ap.add_argument("--no-antics", action="store_true", help="disable naps, belly-up, zoomies, stalking, scratching")
    ap.add_argument("--no-playful", action="store_true", help="disable random paw swipes while resting")
    ap.add_argument("--tray-off", action="store_true", help="no system tray icon")
    ap.add_argument("--no-dance", action="store_true", help="do not listen to playback audio (no dancing)")
    ap.add_argument("--version", action="version", version="%s %s" % (APP_NAME, VERSION))
    args = ap.parse_args()

    cfg = load_config()
    if args.size is not None:
        cfg["size"] = args.size
    if args.speed is not None:
        cfg["speed"] = args.speed
    if args.nap is not None:
        cfg["nap"] = args.nap
    if args.no_antics:
        cfg["antics"] = False
    if args.no_playful:
        cfg["playful"] = False
    if args.no_dance:
        cfg["dance"] = False

    app = QApplication(sys.argv)
    app.setApplicationName(APP_NAME)
    app.setQuitOnLastWindowClosed(True)

    plat = app.platformName().lower()
    if "wayland" in plat:
        sys.stderr.write("Note: this is a Wayland session. Wayland does not expose the global cursor "
                         "position to apps - run an X11/Xorg session (or XWayland-based desktop) for Iru to chase "
                         "the pointer properly.\n")

    pet = Iru(cfg, use_tray=not args.tray_off)
    pet.show()
    pet.render(pet.now())
    if pet.tray is not None and hasattr(pet.tray, "showMessage"):
        try:
            pet.tray.showMessage("Iru is ready!!!", "Iru is ready!!!", pet.tray.icon(), 4000)
        except Exception:
            pass
    sys.exit(app.exec())


if __name__ == "__main__":
    main()

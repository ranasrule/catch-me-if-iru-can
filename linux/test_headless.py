#!/usr/bin/env python3
"""Headless smoke test for linux/iru.py (QT_QPA_PLATFORM=offscreen).

Simulates a cursor, drives the state machine through chase -> arrive -> sniff -> sit
-> nap -> wake -> scratch, and saves widget grabs to /tmp/iru_test_*.png so the
rendering can be eyeballed.
"""
import os
import sys
import time
import types

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "linux"))

import iru  # noqa: E402

from PySide6.QtWidgets import QApplication  # noqa: E402
from PySide6.QtCore import Qt, QPoint  # noqa: E402

app = QApplication.instance() or QApplication(sys.argv)

# fake cursor provider
cur = [400, 300]
iru.QCursorPos = lambda: (cur[0], cur[1])

cfg = iru.load_config()
cfg.update(size=80)
pet = iru.Iru(cfg, use_tray=False)
pet.show()
pet.lastTick = pet.now()
pet.render(pet.now())


def run(seconds, dt_sleep=0.016):
    end = pet.now() + seconds
    while pet.now() < end:
        pet.on_tick()
        app.processEvents()
        time.sleep(dt_sleep)


def grab(tag):
    pet.repaint()
    app.processEvents()
    pm = pet.grab()
    pm.save("/tmp/iru_test_%s.png" % tag)
    return pm.size().width(), pm.size().height()


print("sprites:", pet.W, pet.H, "dw", pet.dw, "dh", pet.dh)
print("grab initial:", grab("00_start"))

# 1. move the cursor far away -> she should chase
cur[0], cur[1] = 1200, 900
run(0.4)
print("chasing:", "sitting=", pet.sitting, "dist to target=", round(((cur[0] - pet.dw * 0.27) - pet.cx) ** 2 + ((cur[1] + pet.dh * 0.22) - pet.cy) ** 2, 0) ** 0.5)
grab("01_chase")
run(2.5)
print("after chase: sitting=", pet.sitting, "sniffing=", pet.sniffing, "cx,cy=", round(pet.cx), round(pet.cy))
grab("02_arrived")
run(1.0)
print("sniff:", pet.sniffing, round(pet.sniffT, 2))
grab("03_sniff")
run(1.4)
print("post-sniff: sniffing=", pet.sniffing, "grooming=", pet.grooming, "napping=", pet.napping, "belly=", pet.bellyUp)
grab("04_rest")

# 2. no cursor movement for nap_after+ seconds -> nap (set nap=6 for the test)
pet.nap_after = 6
for _ in range(9):
    run(1.0)
print("after 9 s still: napping=", pet.napping, "sleep pose?", pet.paint_state["zzz"])
grab("05_nap")
# wake by moving
cur[0] += 3
run(0.3)
print("wake: napping=", pet.napping, "stretching=", pet.stretching)
grab("06_wake")

# 3. scratch (LMB held)
class FakeX:
    ok = True
    down = True
    def left_down(self):
        return self.down

pet.x11 = FakeX()
cur[0], cur[1] = 900, 700
run(1.2)
print("scratch: scratching=", pet.scratching, "sitting=", pet.sitting)
grab("07_scratch")
pet.x11.down = False
run(1.0)
print("after release: scratching=", pet.scratching, "sitting=", pet.sitting)

# 4. dancing (fake audio: music playing, beat detected)
class _FakeAudio:
    music = True
    level = 0.8

pet.audio = _FakeAudio()
cur[0], cur[1] = 900, 700
run(2.6)
print("after music start: sitting=", pet.sitting, "dancing=", pet.dancing, "danceT=", round(pet.danceT, 2), "notes=", pet.paint_state.get("notes"))
grab("08_dance_moonwalk")
run(0.9)
print("later: dancing=", pet.dancing, "danceT=", round(pet.danceT, 2))
grab("09_dance_spin")
run(0.9)
grab("10_dance_tiptoe")
class _StillAudio:
    music = False
    level = 0.0
pet.audio = _StillAudio()
run(0.3)
print("after music stop: dancing=", pet.dancing)
print("OK - test finished")

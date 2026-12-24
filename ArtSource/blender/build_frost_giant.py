"""Builds the Frost Giant (SPEC-v2 §6.2, the Snowy Tundra's boss) and exports it as one FBX of rigid parts.

    blender --background --factory-startup --python ArtSource/blender/build_frost_giant.py

Output: ElementGuardians/Assets/_Project/Art/Bosses/FrostGiant/FrostGiant.fbx
A hunched giant of rime-crusted rune stone grown through with ice crystals: stump legs, a broad back bristling with
crystals, a glacier-block head with cold eyes toward the camera, an ice heart in its chest. Parts (animated in code by
BossView, no skinning): Half.L, Half.R (the arms with their ice fists, opened on a telegraph), Leg.L, Leg.R (the stump
legs, turned at the hip as it walks), Core (the ice heart), Ring.A (a crown of ice shards over the head), Shard.0..3 (ice
motes); the root is the body. Built with the Tundra kit's
helpers; slots remapped by EG.EditorTools.BossImport.
"""
import math
import os
import random
import sys

import bpy

sys.path.insert(0, os.path.dirname(__file__))
import build_tundra as tundra   # noqa: E402  (sets up the Tundra slots, Glow included)
from build_highland import blob, carve, displace, make, move, paint, tube   # noqa: E402
import build_highland as kit   # noqa: E402

kit.MATS.append("Core")
kit.M["Core"] = len(kit.MATS) - 1
kit.PREVIEW["Core"] = (0.55, 0.85, 1.0)
OUT = os.path.join(kit.REPO, "ElementGuardians", "Assets", "_Project", "Art", "Bosses", "FrostGiant")


def body():
    """A hunched torso of frost stone with snow on its shoulders, crystals bursting from the back (the stump legs are
    parts of their own)."""
    parts = []
    torso = blob((1.15, 0.85, 1.05), subdiv=4)
    move(torso, (0, -0.15, 1.85))
    for v in torso.verts:   # hunched: the shoulders roll forward over the chest
        if v.co.z > 2.2:
            v.co.y += 0.3 * (v.co.z - 2.2)
    displace(torso, 0.08, 1.8, 11)
    displace(torso, 0.025, 5.0, 12)
    paint(torso, "Stone")
    paint(torso, "Moss", lambda f: tundra.snowy(f, 0.75))

    def heart(f):
        c = f.calc_center_median()
        return c.y > 0.45 and abs(c.x) < 0.38 and 1.55 < c.z < 2.25
    carve(torso, heart, depth=0.12)   # the chest opens round the ice heart
    carve(torso, lambda f: f.calc_center_median().y > 0.5 and abs(abs(f.calc_center_median().x) - 0.6) < 0.06
          and 1.3 < f.calc_center_median().z < 2.4, depth=0.04)   # rune channels either side of it
    parts.append(torso)
    rng = random.Random(7)
    for k in range(9):   # the crystal ridge on the back, tallest in the middle
        x = (k / 8 - 0.5) * 1.8
        h = 1.3 - abs(x) * 0.6 + rng.uniform(-0.15, 0.15)
        parts.append(tundra.crystal((x, -0.75 + rng.uniform(-0.1, 0.1), 2.3 + rng.uniform(-0.1, 0.2)), h, 0.16 + 0.05 * (k % 2),
                                    (-0.5 + rng.uniform(-0.15, 0.15), x * 0.35), 60 + k))
    # The head: a glacier block sunk between the shoulders, a brow of stone, cold eyes toward the camera (+Y).
    head = blob((0.48, 0.45, 0.42), subdiv=3)
    move(head, (0, 0.45, 2.95))
    displace(head, 0.05, 3.0, 20)
    paint(head, "Glow")
    parts.append(head)
    brow = blob((0.56, 0.22, 0.14), subdiv=2)
    move(brow, (0, 0.62, 3.2), rot_x=0.25)
    paint(displace(brow, 0.03, 4.0, 21), "Stone")
    parts.append(paint(brow, "Moss", lambda f: f.normal.z > 0.5))
    parts += kit.eyes((0, 0.86, 3.02), 0.17, 0.08)
    parts.append(snow_base())
    return parts


def snow_base():
    """A low drift of snow under the giant's feet."""
    bm = blob((1.6, 1.3, 0.18), subdiv=3)
    move(bm, (0, -0.1, 0.02))
    displace(bm, 0.05, 1.5, 30)
    return paint(bm, "Moss")


def arm(side):
    """A stone arm hanging from the shoulder, its forearm and fist of ice; opened in code on a telegraph."""
    shoulder = (side * 1.15, 0.05, 2.45)
    upper = tube([shoulder, (side * 1.45, 0.25, 1.85), (side * 1.55, 0.45, 1.3)], [0.34, 0.3, 0.27], segs=10)
    paint(displace(upper, 0.04, 3.0, 40 + side), "Stone")
    paint(upper, "Moss", lambda f: f.normal.z > 0.6)
    parts = [upper]
    fore = tube([(side * 1.55, 0.45, 1.35), (side * 1.6, 0.7, 0.95)], [0.3, 0.34], segs=6)   # hexagonal: ice
    parts.append(paint(displace(fore, 0.01, 6.0, 42 + side), "Glow"))
    fist = blob((0.45, 0.45, 0.42), subdiv=2)
    move(fist, (side * 1.62, 0.78, 0.68))
    parts.append(paint(displace(fist, 0.06, 2.5, 44 + side), "Glow"))
    rng = random.Random(50 + side)
    for k in range(3):   # crystals out of the fist's knuckles
        parts.append(tundra.crystal((side * (1.5 + 0.12 * k), 1.0, 0.85 - 0.1 * k), 0.5 + rng.uniform(0, 0.2), 0.08,
                                    (-1.1, side * 0.3 * (k - 1)), 46 + k + side))
    for k in range(2):   # and the shoulder
        parts.append(tundra.crystal((side * (1.15 + 0.15 * k), -0.15, 2.65), 0.7 - 0.2 * k, 0.12, (-0.2, side * (0.6 + 0.3 * k)), 48 + k + side))
    return parts, shoulder


def crown(radius=0.75, z=3.75):
    """A circlet of ice shards floating over the head, points outward and up (spun in code)."""
    parts = []
    for k in range(8):
        a = k / 8 * math.pi * 2
        at = (math.cos(a) * radius, 0.45 + math.sin(a) * radius, z)
        h = 0.55 if k % 2 == 0 else 0.35
        parts.append(tundra.crystal(at, h, 0.08, (math.sin(a) * -0.5, math.cos(a) * 0.5), 70 + k))
    return parts


def leg(side):
    """A stump leg, turned near its top, the hip (T113: a part of its own, so it steps as the giant walks)."""
    bm = blob((0.42, 0.45, 0.55), subdiv=3)
    move(bm, (side * 0.62, -0.1, 0.5))
    paint(displace(bm, 0.05, 2.5, 3 + side), "Stone")
    return [paint(bm, "Moss", lambda f: f.calc_center_median().z < 0.25)], (side * 0.62, -0.1, 0.95)   # snow round the feet


def giant():
    root = make("FrostGiant", body())
    for side, name in ((-1, "Half.L"), (1, "Half.R")):
        parts, shoulder = arm(side)
        make(name, parts, parent=root, origin=shoulder)
    for side, name in ((-1, "Leg.L"), (1, "Leg.R")):
        parts, hip = leg(side)
        make(name, parts, parent=root, origin=hip)
    heart = tube([(0, 0.55, 1.55), (0, 0.6, 1.9), (0, 0.55, 2.3)], [0.05, 0.3, 0.05], segs=6)
    make("Core", [paint(displace(heart, 0.01, 6.0, 80), "Core")], parent=root, origin=(0, 0.55, 1.9))
    make("Ring.A", crown(), parent=root, origin=(0, 0.45, 3.75))
    for k in range(4):   # ice motes
        a = k / 4 * math.pi * 2 + 0.4
        at = (math.cos(a) * 2.5, math.sin(a) * 2.5, 1.6 + 0.6 * (k % 2))
        mote = tube([(at[0], at[1], at[2] - 0.22), (at[0], at[1], at[2]), (at[0], at[1], at[2] + 0.22)], [0.01, 0.1, 0.01], segs=6)
        make(f"Shard.{k}", [paint(mote, "Glow")], parent=root, origin=at)


if __name__ == "__main__":
    kit.OUT = OUT
    bpy.ops.wm.read_factory_settings(use_empty=True)
    kit.MATERIALS.clear()
    giant()
    kit.export("FrostGiant")

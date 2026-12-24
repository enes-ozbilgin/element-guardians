"""Builds the Sun Sphinx (SPEC-v2 §6.2, the Sand Desert's boss) and exports it as one FBX of rigid parts.

    blender --background --factory-startup --python ArtSource/blender/build_sun_sphinx.py

Output: ElementGuardians/Assets/_Project/Art/Bosses/SunSphinx/SunSphinx.fbx
A winged sandstone sphinx couched on a drift of sand, a striped headdress and a calm face toward the camera, a sun disc
turning over its back. Parts (animated in code by BossView, no skinning): Half.L, Half.R (the wings spread on a
telegraph), Core (the sun), Ring.A (the sun's ring of rays), Shard.0..3 (sun motes); the root is the body. Built with the
Desert kit's helpers; slots remapped by EG.EditorTools.BossImport.
"""
import math
import os
import random
import sys

import bpy

sys.path.insert(0, os.path.dirname(__file__))
import build_desert as desert   # noqa: E402  (sets up the Desert slots, Glow included)
from build_highland import blob, carve, displace, make, move, paint, tube   # noqa: E402
import build_highland as kit   # noqa: E402

kit.MATS.append("Core")
kit.M["Core"] = len(kit.MATS) - 1
kit.PREVIEW["Core"] = (1.0, 0.8, 0.4)
OUT = os.path.join(kit.REPO, "ElementGuardians", "Assets", "_Project", "Art", "Bosses", "SunSphinx")


def body():
    """A couched lion of sandstone: deep chest, haunches behind, forepaws laid out toward the camera."""
    parts = []
    torso = blob((0.9, 1.45, 0.72), subdiv=4)
    move(torso, (0, -0.25, 0.85))
    for v in torso.verts:   # the chest rises toward the head
        if v.co.y > 0:
            v.co.z += 0.25 * v.co.y
    parts.append(paint(displace(torso, 0.04, 2.0, 1), "Stone"))
    haunch = blob((1.0, 0.75, 0.6), subdiv=3)
    move(haunch, (0, -1.25, 0.6))
    parts.append(paint(displace(haunch, 0.04, 2.0, 2), "Stone"))
    for side in (-1, 1):
        paw = tube([(side * 0.5, 0.2, 0.35), (side * 0.52, 1.0, 0.22), (side * 0.5, 1.65, 0.18)], [0.3, 0.24, 0.22], segs=10)
        parts.append(paint(displace(paw, 0.02, 4.0, 3 + side), "Stone"))
        hind = tube([(side * 0.85, -1.0, 0.35), (side * 0.95, -0.2, 0.18), (side * 0.85, 0.3, 0.14)], [0.28, 0.22, 0.18], segs=9)
        parts.append(paint(displace(hind, 0.02, 4.0, 6 + side), "Stone"))
    tail = tube([(0.3, -1.9, 0.25), (0.9, -1.8, 0.15), (1.2, -1.2, 0.12)], [0.1, 0.08, 0.06], segs=7)
    parts.append(paint(tail, "Stone"))
    # The head: a striped headdress (gold and stone), lappets on the shoulders, the face toward the camera (+Y).
    head = blob((0.5, 0.48, 0.6), subdiv=4)
    move(head, (0, 0.9, 2.15))
    displace(head, 0.02, 4.0, 10)

    def face(f):
        c = f.calc_center_median()
        return c.y > 1.15 and abs(c.x) < 0.3 and 1.75 < c.z < 2.4
    paint(head, "Stone")
    paint(head, "Metal", lambda f: not face(f) and int(math.floor((f.calc_center_median().x + 3.0) * 7.0)) % 2 == 1)
    carve(head, lambda f: face(f) and abs(abs(f.calc_center_median().x) - 0.14) < 0.07 and 2.12 < f.calc_center_median().z < 2.26, depth=0.04)
    parts.append(head)
    for side in (-1, 1):
        lappet = blob((0.2, 0.14, 0.42), subdiv=3)
        move(lappet, (side * 0.42, 0.95, 1.65))
        parts.append(paint(paint(lappet, "Stone"), "Metal", lambda f: int(math.floor(f.calc_center_median().z * 7.0)) % 2 == 1))
    parts.append(desert.sand_pile(20, (1.7, 2.3, 0.45), (0, -0.2, 0)))
    return parts


def wing(side):
    """A folded wing of stone feathers rising from the shoulder, gold at the tips; spread in code on a telegraph."""
    shoulder = (side * 0.65, -0.1, 1.45)
    parts = []
    for k in range(5):
        length = 2.4 - 0.25 * k
        blade = blob((0.22, 0.08, length / 2), subdiv=3)
        top = length
        move(blade, (0, 0, length / 2))
        paint(blade, "Stone")
        paint(blade, "Metal", lambda f, top=top: f.calc_center_median().z > top * 0.78)
        move(blade, (0, 0, 0), rot_x=-0.2 - 0.1 * k, rot_y=side * (0.55 + 0.22 * k))   # up and out: a V the game camera sees
        move(blade, (shoulder[0] + side * 0.08 * k, shoulder[1] - 0.12 * k, shoulder[2]))
        parts.append(displace(blade, 0.01, 6.0, 30 + k + side))
    root = blob((0.22, 0.3, 0.22), subdiv=2)
    move(root, shoulder)
    parts.append(paint(root, "Stone"))
    return parts, shoulder


def sun_ring(radius=1.25, z=3.3):
    """The sun's ring of bronze rays, lying flat over the sphinx's back (spun in code)."""
    parts = [paint(tube([(math.cos(a) * radius, math.sin(a) * radius, z) for a in [k / 32 * math.pi * 2 for k in range(33)]], [0.06] * 33, segs=6), "Metal")]
    for k in range(12):
        a = k / 12 * math.pi * 2
        long = 0.55 if k % 2 == 0 else 0.35
        ray = tube([(math.cos(a) * radius, math.sin(a) * radius, z), (math.cos(a) * (radius + long), math.sin(a) * (radius + long), z)], [0.07, 0.015], segs=5)
        parts.append(paint(ray, "Metal"))
    return parts


def sphinx():
    root = make("SunSphinx", body())
    for side, name in ((-1, "Half.L"), (1, "Half.R")):
        parts, shoulder = wing(side)
        make(name, parts, parent=root, origin=shoulder)
    sun = blob((0.42, 0.42, 0.42), subdiv=3)
    move(sun, (0, -0.25, 3.3))
    make("Core", [paint(sun, "Core")], parent=root, origin=(0, -0.25, 3.3))
    ring = sun_ring()
    for bm in ring:
        move(bm, (0, -0.25, 0))
    make("Ring.A", ring, parent=root, origin=(0, -0.25, 3.3))
    rng = random.Random(5)
    for k in range(4):   # sun motes
        a = k / 4 * math.pi * 2 + 0.4
        at = (math.cos(a) * 2.4, math.sin(a) * 2.4, 1.7 + 0.6 * (k % 2))
        mote = blob((0.14, 0.14, 0.14), subdiv=2)
        move(mote, at)
        make(f"Shard.{k}", [paint(displace(mote, 0.01, 6.0, 40 + k), "Glow")], parent=root, origin=at)


if __name__ == "__main__":
    kit.OUT = OUT
    bpy.ops.wm.read_factory_settings(use_empty=True)
    kit.MATERIALS.clear()
    sphinx()
    kit.export("SunSphinx")

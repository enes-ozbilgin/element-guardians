"""Builds the Magma Titan (SPEC-v2 §6.2, the Volcano's boss, the last) and exports it as one FBX of rigid parts.

    blender --background --factory-startup --python ArtSource/blender/build_magma_titan.py

Output: ElementGuardians/Assets/_Project/Art/Bosses/MagmaTitan/MagmaTitan.fbx
A towering titan of basalt plates over a molten body: lava glows in every seam, a horned basalt helm with ember eyes
toward the camera, a lava heart in its open chest. Parts (animated in code by BossView, no skinning): Half.L, Half.R
(the arms with their great basalt fists, opened on a telegraph), Leg.L, Leg.R (the column legs, turned at the hip as it
walks), Core (the lava heart), Ring.A (a ring of basalt shards turning over its shoulders), Shard.0..3 (molten rocks);
the root is the body. Built with the Volcano kit's helpers;
slots remapped by EG.EditorTools.BossImport.
"""
import math
import os
import random
import sys

import bpy

sys.path.insert(0, os.path.dirname(__file__))
import build_volcano as volcano   # noqa: E402  (sets up the Volcano slots, Glow included)
from build_highland import blob, carve, displace, make, move, paint, tube   # noqa: E402
import build_highland as kit   # noqa: E402
from mathutils import Vector, noise   # noqa: E402

kit.MATS.append("Core")
kit.M["Core"] = len(kit.MATS) - 1
kit.PREVIEW["Core"] = (1.0, 0.45, 0.12)
OUT = os.path.join(kit.REPO, "ElementGuardians", "Assets", "_Project", "Art", "Bosses", "MagmaTitan")


def plated(bm, seed, seams=0.07):
    """Basalt plates with lava glowing in the seams between them."""
    paint(bm, "Stone")
    return paint(bm, "Glow", lambda f: abs(noise.noise(f.calc_center_median() * 2.2 + Vector((seed, 1.0, 2.0)))) < seams)


def body():
    """A broad plated torso leaning forward, a horned helm, a lava pool at its feet (the legs are parts of their own)."""
    parts = []
    torso = blob((1.25, 0.9, 1.15), subdiv=4)
    move(torso, (0, 0, 2.15))
    for v in torso.verts:   # the shoulders hunch forward
        if v.co.z > 2.5:
            v.co.y += 0.25 * (v.co.z - 2.5)
    displace(torso, 0.1, 1.8, 11)
    displace(torso, 0.03, 5.0, 12)
    plated(torso, 13.0)
    carve(torso, lambda f: f.calc_center_median().y > 0.55 and abs(f.calc_center_median().x) < 0.42 and 1.75 < f.calc_center_median().z < 2.55, depth=0.14)
    parts.append(torso)
    for side in (-1, 1):   # pauldrons: heavy basalt slabs
        pad = blob((0.6, 0.55, 0.32), subdiv=3)
        move(pad, (side * 1.15, 0.0, 2.95), rot_y=side * 0.4)
        parts.append(plated(displace(pad, 0.05, 2.5, 20 + side), 21 + side, 0.05))
        for k in range(3):   # basalt spikes rising from them
            spike = tube([(side * (0.95 + 0.2 * k), -0.1 + 0.15 * k, 3.15), (side * (1.15 + 0.3 * k), -0.2 + 0.1 * k, 3.75 + 0.15 * (1 - k))], [0.14, 0.01], segs=6)
            parts.append(paint(spike, "Stone"))
    helm = blob((0.48, 0.45, 0.42), subdiv=3)
    move(helm, (0, 0.5, 3.3))
    displace(helm, 0.04, 3.0, 30)
    parts.append(paint(paint(helm, "Stone"), "Glow", lambda f: f.calc_center_median().y > 0.85 and abs(f.calc_center_median().z - 3.28) < 0.06))   # a glowing visor slit
    for side in (-1, 1):   # horns
        horn = tube([(side * 0.35, 0.45, 3.55), (side * 0.75, 0.35, 3.95), (side * 0.85, 0.15, 4.4)], [0.13, 0.08, 0.01], segs=6)
        parts.append(paint(horn, "Metal"))
    parts += kit.eyes((0, 0.9, 3.3), 0.16, 0.08)
    pool = blob((1.9, 1.6, 0.05), subdiv=3)
    move(pool, (0, -0.1, 0.0))
    parts.append(paint(displace(pool, 0.02, 2.0, 40), "Glow"))
    return parts


def arm(side):
    """A plated arm hanging from the shoulder, its fist a great basalt block split by lava; opened on a telegraph."""
    shoulder = (side * 1.3, 0.1, 2.75)
    upper = tube([shoulder, (side * 1.6, 0.3, 2.1), (side * 1.7, 0.5, 1.5)], [0.4, 0.36, 0.32], segs=8)
    parts = [plated(displace(upper, 0.04, 3.0, 50 + side), 51 + side)]
    fore = tube([(side * 1.7, 0.5, 1.55), (side * 1.75, 0.75, 1.0)], [0.33, 0.38], segs=6)
    parts.append(plated(displace(fore, 0.03, 4.0, 52 + side), 53 + side))
    fist = blob((0.55, 0.55, 0.5), subdiv=3)
    move(fist, (side * 1.8, 0.85, 0.7))
    parts.append(plated(displace(fist, 0.07, 2.5, 54 + side), 55 + side, 0.09))
    return parts, shoulder


def leg(side):
    """A column leg, turned at its top, the hip (T113: a part of its own, so it steps as the titan walks)."""
    hip = (side * 0.65, 0, 1.2)
    bm = tube([(side * 0.7, 0, -0.05), (side * 0.75, 0.05, 0.6), hip], [0.5, 0.48, 0.45], segs=6)   # hexagonal: basalt
    return [plated(displace(bm, 0.04, 3.0, 2 + side), 3 + side)], hip


def shard_ring(radius=1.6, z=3.6):
    """Basalt shards floating in a ring over the shoulders, glowing at their tips (spun in code)."""
    parts = []
    rng = random.Random(60)
    for k in range(10):
        a = k / 10 * math.pi * 2
        at = Vector((math.cos(a) * radius, 0.3 + math.sin(a) * radius, z + rng.uniform(-0.1, 0.1)))
        out = Vector((math.cos(a), math.sin(a), 0.6)).normalized() * rng.uniform(0.35, 0.55)
        sh = tube([tuple(at - out), tuple(at), tuple(at + out)], [0.03, 0.12, 0.01], segs=6)
        paint(sh, "Stone")
        parts.append(paint(sh, "Glow", lambda f, at=at, out=out: (f.calc_center_median() - at).dot(out) > out.length * 0.4))
    return parts


def titan():
    root = make("MagmaTitan", body())
    for side, name in ((-1, "Half.L"), (1, "Half.R")):
        parts, shoulder = arm(side)
        make(name, parts, parent=root, origin=shoulder)
    for side, name in ((-1, "Leg.L"), (1, "Leg.R")):
        parts, hip = leg(side)
        make(name, parts, parent=root, origin=hip)
    heart = blob((0.32, 0.25, 0.36), subdiv=3)
    move(heart, (0, 0.62, 2.15))
    make("Core", [paint(displace(heart, 0.04, 4.0, 70), "Core")], parent=root, origin=(0, 0.62, 2.15))
    make("Ring.A", shard_ring(), parent=root, origin=(0, 0.3, 3.6))
    for k in range(4):   # molten rocks
        a = k / 4 * math.pi * 2 + 0.4
        at = (math.cos(a) * 2.6, math.sin(a) * 2.6, 1.5 + 0.7 * (k % 2))
        rock = blob((0.2, 0.18, 0.18), subdiv=2)
        move(rock, at)
        make(f"Shard.{k}", [plated(displace(rock, 0.03, 5.0, 80 + k), 81 + k, 0.2)], parent=root, origin=at)


if __name__ == "__main__":
    kit.OUT = OUT
    bpy.ops.wm.read_factory_settings(use_empty=True)
    kit.MATERIALS.clear()
    titan()
    kit.export("MagmaTitan")

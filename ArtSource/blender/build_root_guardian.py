"""Builds the Root Guardian (SPEC-v2 §6.2, the Ancient Forest's boss) and its sapling, one FBX each of rigid parts.

    blender --background --factory-startup --python ArtSource/blender/build_root_guardian.py

Output: ElementGuardians/Assets/_Project/Art/Bosses/RootGuardian/{RootGuardian,Sapling}.fbx
A body of twisted roots under a carved stone mask, a green-gold heart in the cleft of its chest, two great root arms,
a crown of thorny roots and spore pods drifting round it. Parts (animated in code by BossView, no skinning): Half.L,
Half.R (the arms open on a telegraph), Core, Ring.A, Shard.0..3; the root is the body. The sapling (the boss's healing
minion) is a rooted shoot with a glowing bud. Built with the Forest kit's helpers; slots remapped by EG.EditorTools.BossImport.
"""
import math
import os
import random
import sys

import bpy

sys.path.insert(0, os.path.dirname(__file__))
import build_forest as forest   # noqa: E402  (sets up the Forest slots, Glow included)
from build_highland import blob, carve, displace, grid_box, make, move, paint, shape, tube   # noqa: E402
import build_highland as kit   # noqa: E402

kit.MATS.append("Core")
kit.M["Core"] = len(kit.MATS) - 1
kit.PREVIEW["Core"] = (0.8, 1.0, 0.4)
OUT = os.path.join(kit.REPO, "ElementGuardians", "Assets", "_Project", "Art", "Bosses", "RootGuardian")


def body():
    """The trunk: roots twisted into a stooped torso, flaring into the ground, a cleft in the chest for the heart."""
    parts = []
    rng = random.Random(7)
    for k in range(5):   # strands wound round each other make the torso
        a = k / 5 * math.pi * 2
        pts = []
        for i in range(8):
            t = i / 7
            r = 0.75 - 0.3 * t + 0.1 * math.sin(t * 5 + k)
            aa = a + t * 1.6
            pts.append((math.cos(aa) * r, math.sin(aa) * r - 0.15 * t, 0.1 + 3.4 * t))
        strand = tube(pts, [0.42 - 0.2 * (i / 7) for i in range(8)], segs=9)
        parts.append(paint(displace(strand, 0.04, 3.5, 70 + k), "Bark"))
    for bm in parts[:2]:   # moss in small patches only: big flat green reads as blocks from the game camera
        paint(bm, "Moss", lambda f: f.normal.z > 0.6 and forest.noise.noise(f.calc_center_median() * 3.0) > 0.35)
    parts += forest.flare_roots(77, 1.0, 7, 2.1)   # the base spreads within reach of its 1.6 m body
    mound = blob((1.1, 1.0, 0.35), subdiv=3)
    move(mound, (0, 0, 0.05))
    parts.append(paint(paint(displace(mound, 0.08, 2.0, 78), "Bark"), "Moss", lambda f: f.normal.z > 0.4))
    for x, y in ((0.95, 0.6), (-0.9, 0.75), (0.2, -1.0)):
        parts += forest.mushroom(x, y, 0.45, 0.2, 79 + int(x * 10), lean=rng.uniform(-0.3, 0.3))
    return parts


def mask():
    """The carved stone mask: an oval face of old stone, brow ridge, deep eyes that glow, glyphs on the cheeks."""
    face = blob((0.62, 0.28, 0.78), subdiv=3)
    for v in face.verts:   # flatten the back, keep the face proud
        if v.co.y < 0:
            v.co.y *= 0.4
    displace(face, 0.04, 2.2, 90)
    paint(face, "Stone")
    carve(face, lambda f: f.normal.y > 0.5 and abs(f.calc_center_median().x) > 0.25 and f.calc_center_median().z < -0.1, depth=0.03)
    paint(face, "Moss", lambda f: f.normal.z > 0.6)
    brow = tube([(-0.55, 0.22, 0.25), (0, 0.32, 0.38), (0.55, 0.22, 0.25)], [0.12, 0.15, 0.12], segs=7)
    paint(displace(brow, 0.02, 4.0, 91), "Stone")
    move(face, (0, 0.95, 3.25)); move(brow, (0, 0.95, 3.25))
    glow = []
    for side in (-1, 1):
        e = paint(blob((0.13, 0.06, 0.08), subdiv=2), "Core")
        glow.append(move(e, (side * 0.24, 1.2, 3.35)))
    return [face, brow] + glow


def arm(side):
    """A great root arm: out of the shoulder, down and forward, splitting into three gnarled fingers."""
    shoulder = (side * 0.7, 0.1, 3.0)
    pts = [shoulder, (side * 1.35, 0.25, 2.9), (side * 1.65, 0.55, 2.1), (side * 1.5, 0.85, 1.3)]
    parts = [paint(displace(tube(pts, [0.34, 0.3, 0.24, 0.2], segs=9), 0.035, 4.0, 100 + side), "Bark")]
    for k, (dx, dy) in enumerate(((-0.25, 0.2), (0.05, 0.35), (0.3, 0.15))):
        tip = (side * (1.5 + dx), 0.85 + dy, 0.35)
        finger = tube([pts[-1], (side * (1.5 + dx * 0.6), 0.85 + dy * 0.7, 0.8), tip], [0.17, 0.11, 0.04], segs=7)
        parts.append(paint(displace(finger, 0.02, 5.0, 110 + k + side), "Bark"))
    paint(parts[0], "Moss", lambda f: f.normal.z > 0.7 and forest.noise.noise(f.calc_center_median() * 3.0 + forest.Vector((side, 0, 0))) > 0.3)
    return parts, shoulder


def thorn_crown(radius=1.35, z=3.95):
    """A ring of thorny root segments round the head (tilted and spun in code)."""
    parts = []
    for k in range(6):
        a0 = k / 6 * math.pi * 2
        pts = [(math.cos(a0 + t * 0.8) * radius, math.sin(a0 + t * 0.8) * radius, z + 0.12 * math.sin(t * 3)) for t in (0.0, 0.33, 0.66, 1.0)]
        seg = paint(displace(tube(pts, [0.09, 0.11, 0.09, 0.05], segs=6), 0.015, 6.0, 120 + k), "Bark")
        parts.append(seg)
        mid = pts[1]
        out = (math.cos(a0 + 0.27), math.sin(a0 + 0.27))
        thorn = tube([mid, (mid[0] + out[0] * 0.35, mid[1] + out[1] * 0.35, mid[2] + 0.3)], [0.06, 0.01], segs=5)
        parts.append(paint(thorn, "Bark"))
    return parts


def guardian():
    root = make("RootGuardian", body() + mask())
    for side, name in ((-1, "Half.L"), (1, "Half.R")):
        parts, shoulder = arm(side)
        make(name, parts, parent=root, origin=shoulder)
    heart = blob((0.26, 0.22, 0.34), subdiv=2)
    move(heart, (0, 0.62, 2.3))
    displace(heart, 0.03, 4.0, 95)
    paint(heart, "Core")
    make("Core", [heart], parent=root, origin=(0, 0.62, 2.3))
    make("Ring.A", thorn_crown(), parent=root, origin=(0, 0, 3.95))
    for k in range(4):   # spore pods drifting round it
        a = k / 4 * math.pi * 2 + 0.6
        at = (math.cos(a) * 2.3, math.sin(a) * 2.3, 1.8 + 0.7 * (k % 2))
        pod = blob((0.2, 0.2, 0.26), subdiv=2)
        move(pod, at)
        make(f"Shard.{k}", [paint(displace(pod, 0.03, 5.0, 130 + k), "Glow")], parent=root, origin=at)


def sapling():
    """The guardian's sapling: a young shoot on clutching roots, two leaves and a glowing bud (r 0.45, ~1.3 m)."""
    stem = tube([(0, 0, 0), (0.05, 0.02, 0.5), (-0.03, 0.04, 1.0)], [0.16, 0.1, 0.06], segs=8)
    parts = [paint(displace(stem, 0.015, 6.0, 140), "Bark")]
    parts += forest.flare_roots(141, 0.16, 4, 0.42)
    for side in (-1, 1):
        leaf = blob((0.22, 0.06, 0.1), subdiv=2)
        move(leaf, (side * 0.2, 0.0, 0.75 + 0.12 * side), rot_y=side * 0.5)
        parts.append(paint(displace(leaf, 0.01, 6.0, 142 + side), "Leaf"))
    bud = blob((0.13, 0.13, 0.18), subdiv=2)
    move(bud, (-0.03, 0.04, 1.12))
    parts.append(paint(bud, "Core"))
    make("Sapling", parts)


if __name__ == "__main__":
    kit.OUT = OUT
    for build, name in ((guardian, "RootGuardian"), (sapling, "Sapling")):
        bpy.ops.wm.read_factory_settings(use_empty=True)
        kit.MATERIALS.clear()
        build()
        kit.export(name)

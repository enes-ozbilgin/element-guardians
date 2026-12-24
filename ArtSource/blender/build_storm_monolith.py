"""Builds the Storm Monolith (SPEC-v2 §6.2, the Windswept Highland's boss) and exports it as one FBX of rigid parts.

    blender --background --factory-startup --python ArtSource/blender/build_storm_monolith.py

Output: ElementGuardians/Assets/_Project/Art/Bosses/StormMonolith/StormMonolith.fbx
A split obelisk hovering over a ring of fallen stones, a storm-light core in the cleft and two broken stone rings around it.
Parts (animated in code by BossView, no skinning): Half.L, Half.R, Core, Ring.A, Ring.B, Shard.0..3; the root is the base.
Built with the Highland kit's helpers (same conventions: camera side authored at +Y, slots remapped by EG.EditorTools.BossImport).
"""
import math
import os
import random
import sys

import bpy

sys.path.insert(0, os.path.dirname(__file__))
import build_highland as kit  # noqa: E402

kit.MATS.append("Core")
kit.M["Core"] = len(kit.MATS) - 1
kit.PREVIEW["Core"] = (0.85, 1.0, 0.95)
OUT = os.path.join(kit.REPO, "ElementGuardians", "Assets", "_Project", "Art", "Bosses", "StormMonolith")


def half(side, seed):
    """One half of the split obelisk: tapered, wind-cut, the cleft face jagged; a rune channel on the camera side."""
    rng = random.Random(seed)
    bm = kit.grid_box((0.78, 1.15, 4.4), cuts=8, rounding=0.18)
    kit.move(bm, (0, 0, 2.2))
    kit.shape(bm, taper=0.62, lean=0.0)
    for v in bm.verts:   # the cleft: the inner face is broken, not cut
        if v.co.x * side < -0.2:
            v.co.x += side * 0.12 * kit.noise.noise(v.co * 2.6 + kit.Vector((seed, 0, 0)))
        if v.co.z > 3.9:   # a sheared top
            v.co.z -= (v.co.z - 3.9) * (0.5 + 0.5 * side * v.co.x)
    kit.displace(bm, 0.05, 1.7, seed)
    kit.displace(bm, 0.02, 5.0, seed + 1)
    kit.paint(bm, "Stone")
    kit.carve(bm, lambda f: f.calc_center_median().y > 0.35 and abs(f.calc_center_median().x - side * 0.05) < 0.14 and 0.8 < f.calc_center_median().z < 3.6, depth=0.04)
    kit.move(bm, (side * 0.5, 0, 1.0))   # hovering a metre up, a 0.25 m cleft between the halves
    return bm


def ring(radius, pieces, seed, thick=0.22):
    """A broken stone ring of curved blocks, lying flat around the origin (tilted and spun in code)."""
    rng = random.Random(seed)
    parts = []
    span = 2 * math.pi / pieces
    for k in range(pieces):
        a0 = k * span + rng.uniform(0, 0.1)
        a1 = a0 + span * rng.uniform(0.55, 0.75)
        bm = kit.bmesh.new()
        segs, rows = 6, []
        for i in range(segs + 1):
            a = a0 + (a1 - a0) * i / segs
            c = kit.Vector((math.cos(a) * radius, math.sin(a) * radius, 0))
            out = kit.Vector((math.cos(a), math.sin(a), 0))
            rows.append([bm.verts.new(c + out * dx + kit.Vector((0, 0, dz))) for dx, dz in ((-thick, -thick * 0.6), (thick, -thick * 0.6), (thick, thick * 0.6), (-thick, thick * 0.6))])
        for i in range(segs):
            for j in range(4):
                bm.faces.new((rows[i][j], rows[i][(j + 1) % 4], rows[i + 1][(j + 1) % 4], rows[i + 1][j]))
        bm.faces.new(list(reversed(rows[0]))); bm.faces.new(rows[-1])
        kit.bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        kit.bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=1, use_grid_fill=True)
        kit.displace(bm, 0.04, 3.0, seed + k)
        kit.paint(bm, "Stone")
        if k % 2 == 0:
            kit.carve(bm, lambda f: f.normal.z > 0.6, depth=0.02)   # glyphs on every other block
        parts.append(bm)
    return parts


def build():
    base_parts = []
    rng = random.Random(5)
    for k in range(6):   # fallen stones the monolith hovers over
        a = k / 6 * math.pi * 2 + rng.uniform(-0.2, 0.2)
        st = kit.boulder(200 + k, (rng.uniform(0.3, 0.45), rng.uniform(0.25, 0.4), rng.uniform(0.18, 0.28)), rune=k % 2 == 0)
        kit.move(st, (math.cos(a) * 1.25, math.sin(a) * 1.25, 0), rot_z=rng.uniform(0, 6.28))
        base_parts.append(st)
    root = kit.make("StormMonolith", base_parts)

    for side, name in ((-1, "Half.L"), (1, "Half.R")):
        kit.make(name, [half(side, 210 + side)], parent=root, origin=(side * 0.5, 0, 3.2))

    core = kit.grid_box((0.22, 0.3, 1.6), cuts=3, rounding=0.08)
    kit.shape(core, taper=0.4)
    kit.move(core, (0, 0, 2.6))
    kit.paint(core, "Core")
    kit.make("Core", [core], parent=root, origin=(0, 0, 3.2))

    for name, radius, pieces, seed in (("Ring.A", 1.75, 5, 230), ("Ring.B", 2.15, 4, 240)):
        parts = ring(radius, pieces, seed)
        for bm in parts:
            kit.move(bm, (0, 0, 3.2))
        kit.make(name, parts, parent=root, origin=(0, 0, 3.2))

    for k in range(4):   # orbiting shards
        a = k / 4 * math.pi * 2 + 0.4
        shard = kit.grid_box((0.24, 0.2, 0.62), cuts=2, rounding=0.05)
        kit.shape(shard, taper=0.3)
        at = (math.cos(a) * 2.6, math.sin(a) * 2.6, 2.2 + 0.6 * (k % 2))
        kit.move(shard, at)
        kit.paint(kit.displace(shard, 0.015, 6.0, 250 + k), "Stone")
        kit.make(f"Shard.{k}", [shard], parent=root, origin=at)


if __name__ == "__main__":
    bpy.ops.wm.read_factory_settings(use_empty=True)
    kit.MATERIALS.clear()
    build()
    kit.OUT = OUT
    kit.export("StormMonolith")

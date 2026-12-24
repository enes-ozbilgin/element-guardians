"""Builds the Ancient Forest kit (SPEC-v2 §6.2, biome 2) and exports one FBX per piece for Unity.

    blender --background --factory-startup --python ArtSource/blender/build_forest.py [-- Piece ...]
    (after `--`, only those pieces are exported: the rest stay as they are)

Output: ElementGuardians/Assets/_Project/Art/Biomes/Forest/<Piece>.fbx
Mossy carved ruins, roots that grip the stone, glowing mushrooms; green-gold runes. Same conventions and helpers as
build_highland.py (pivot at the base centre, camera side authored at +Y, bevel + displace everywhere for AC-V9); the
extra Glow slot is the mushrooms' light. EG.EditorTools.BiomeImport maps the slots to M_Forest_* materials.
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.dirname(__file__))
import build_highland as kit   # noqa: E402  (the geometry helpers, make() and export())
from build_highland import blob, carve, displace, grid_box, make, move, paint, shape, sit, tops, tube   # noqa: E402
from mathutils import Vector, noise   # noqa: E402

import bmesh   # noqa: E402
import bpy   # noqa: E402

kit.OUT = os.path.join(kit.REPO, "ElementGuardians", "Assets", "_Project", "Art", "Biomes", "Forest")
kit.MATS.append("Glow")
kit.M["Glow"] = len(kit.MATS) - 1
kit.PREVIEW.update({"Stone": (0.58, 0.56, 0.52), "Moss": (0.33, 0.42, 0.22), "Rune": (0.78, 0.95, 0.32), "Bark": (0.26, 0.19, 0.13),
                    "Leaf": (0.2, 0.38, 0.17), "Glow": (0.95, 0.75, 0.3)})

FRONT = (math.radians(45), math.radians(135))   # authoring +Y is the camera side: roots keep off it so the runes show


def mossy(f, cover=0.2, scale=1.4):
    """Moss in noisy patches: most of the tops, a little way down the sides (`cover`: how far), never the whole stone."""
    c = f.calc_center_median()
    n = noise.noise(c * scale + Vector((5.0, 1.0, 3.0)))
    return (f.normal.z > 0.55 and n > -0.25) or (f.normal.z > -0.2 and n > 0.6 - cover)


def root(seed, surface, z_top, a0, sweep, thick=0.14, flare=0.7):
    """A root out of the ground at angle a0, climbing to z_top while curling `sweep` radians round the piece.
    `surface(a, z)`: the piece's radius at that angle and height."""
    pts, radii = [], []
    n = 10
    for i in range(n):
        t = i / (n - 1)
        a = a0 + sweep * t
        z = -0.06 + z_top * t
        r = surface(a, max(0.0, z)) + thick * 0.35 + flare * (1 - t) ** 2
        pts.append((math.cos(a) * r, math.sin(a) * r, z))
        radii.append(thick * (1.0 - 0.6 * t) + 0.03)
    bm = tube(pts, radii, segs=7)
    displace(bm, 0.025, 5.0, seed)
    return paint(bm, "Bark")


def ellipse(w, d, height, taper):
    """Radius of a tapered w x d block at angle a and height z (what roots wrap)."""
    def r(a, z):
        k = 1.0 + (taper - 1.0) * min(1.0, z / height)
        return k / math.sqrt((math.cos(a) / (w / 2)) ** 2 + (math.sin(a) / (d / 2)) ** 2)
    return r


def off_front(a0, sweep):
    for t in (0.0, 0.25, 0.5, 0.75, 1.0):
        a = (a0 + sweep * t) % (2 * math.pi)
        if FRONT[0] < a < FRONT[1]:
            return False
    return True


# ---------------------------------------------------------------- kit pieces

def root_stone(seed, height, width, depth):
    """A carved standing stone, heavy with moss, gripped by roots that grow up its back and sides."""
    rng = random.Random(seed)
    bm = grid_box((width, depth, height), cuts=8, rounding=min(width, depth) * 0.42)
    move(bm, (0, 0, height / 2))
    shape(bm, taper=0.6, lean=rng.uniform(-0.25, 0.25))
    for v in bm.verts:   # an old break across the crown
        if v.co.z > height * 0.86:
            v.co.z -= (v.co.z - height * 0.86) * (0.4 + 0.5 * (v.co.x / width + 0.5))
    displace(bm, 0.14, 1.1, seed)
    displace(bm, 0.03, 4.5, seed + 1)
    paint(bm, "Stone")
    paint(bm, "Moss", lambda f: mossy(f, 0.15))
    carve(bm, lambda f: f.calc_center_median().y > depth * 0.28 and abs(f.calc_center_median().x) < width * 0.16
          and height * 0.2 < f.calc_center_median().z < height * 0.72, depth=0.045)
    parts = [sit(bm)]
    surface = ellipse(width, depth, height, 0.6)
    k = 0
    while len(parts) < 5 and k < 40:
        a0, sweep = rng.uniform(0, 2 * math.pi), rng.choice((-1, 1)) * rng.uniform(0.7, 1.4)
        k += 1
        if off_front(a0, sweep):
            parts.append(root(seed * 10 + k, surface, height * rng.uniform(0.35, 0.7), a0, sweep, thick=rng.uniform(0.15, 0.22), flare=0.35))
    make(f"RootStone_{'ABC'[seed % 3]}", parts)


def ruin_pillar(seed):
    """A broken column: three weathered drums on a plinth, the top one cracked off, a fallen drum in the moss."""
    rng = random.Random(seed)
    parts = []
    plinth = grid_box((1.5, 1.5, 0.32), cuts=6, rounding=0.12)
    move(plinth, (0, 0, 0.16), rot_z=0.2)
    parts.append(paint(paint(displace(plinth, 0.04, 2.4, seed), "Stone"), "Moss", lambda f: mossy(f, 0.25)))
    z = 0.32
    for i, h in enumerate((0.85, 0.8, 0.55)):
        r = 0.5 - 0.03 * i
        drum = tube([(0, 0, z), (0, 0, z + h)], [r, r * 0.98], segs=14)
        if i == 2:   # the break
            for v in drum.verts:
                if v.co.z > z + h * 0.5:
                    v.co.z -= h * 0.45 * (0.5 + 0.5 * math.sin(math.atan2(v.co.y, v.co.x) * 2 + seed))
        move(drum, (rng.uniform(-0.04, 0.04), rng.uniform(-0.04, 0.04), 0), rot_z=rng.uniform(0, 1))
        displace(drum, 0.03, 3.0, seed + i)
        paint(drum, "Stone")
        paint(drum, "Moss", lambda f: mossy(f, 0.1 + 0.05 * i))
        if i == 1:   # a band of glyphs round the camera side
            carve(drum, lambda f, z=z, h=h: f.normal.y > 0.45 and z + h * 0.35 < f.calc_center_median().z < z + h * 0.65, depth=0.025)
        parts.append(drum)
        z += h
    fallen = tube([(0.9, -0.2, 0.36), (1.65, 0.5, 0.4)], [0.42, 0.4], segs=14)
    parts.append(paint(paint(displace(fallen, 0.03, 3.0, seed + 9), "Stone"), "Moss", lambda f: mossy(f, 0.2)))
    surface = lambda a, zz: 0.5
    parts.append(root(seed * 10 + 1, surface, 1.6, math.radians(200), 1.1, thick=0.17, flare=0.35))
    parts.append(root(seed * 10 + 2, surface, 1.1, math.radians(330), -0.8, thick=0.14, flare=0.3))
    make("RuinPillar", parts)


def ruin_wall(seed):
    """A mossy wall of fitted blocks, falling away to one side, a root draped over its crown."""
    rng = random.Random(seed)
    parts = []
    x = -2.2
    for i, top in enumerate((1.9, 2.3, 1.5)):
        w = rng.uniform(1.3, 1.6)
        z = 0.0
        while z < top:
            h = min(rng.uniform(0.7, 1.0), top - z + 0.25)
            bm = grid_box((w * rng.uniform(0.85, 1.0), 0.8 * rng.uniform(0.85, 1.0), h), cuts=7, rounding=0.3)
            shape(bm, taper=rng.uniform(0.8, 0.95))
            move(bm, (x + w / 2 + rng.uniform(-0.08, 0.08), rng.uniform(-0.1, 0.1), z + h / 2),
                 rot_z=rng.uniform(-0.15, 0.15), rot_x=rng.uniform(-0.07, 0.07), rot_y=rng.uniform(-0.1, 0.1))
            displace(bm, 0.11, 1.6, seed + i * 10 + int(z * 10))
            displace(bm, 0.03, 4.5, seed + i * 20 + int(z * 10))
            paint(bm, "Stone")
            if z + h >= top - 0.05:
                paint(bm, "Moss", tops(0.75, 0.35))
            parts.append(bm)
            z += h * 0.92
        x += w - 0.05
    carve(parts[2], lambda f: f.normal.y > 0.7, depth=0.03)
    drape = tube([(-0.9, -0.7, -0.05), (-0.6, -0.45, 1.2), (-0.2, 0.0, 2.35), (0.3, 0.42, 1.5), (0.55, 0.75, -0.05)],
                 [0.17, 0.14, 0.11, 0.12, 0.15], segs=7)
    parts.append(paint(displace(drape, 0.025, 5.0, seed + 50), "Bark"))
    make("RuinWall", parts)


def mushroom(x, y, h, cap, seed, lean=0.0):
    stem = tube([(x, y, -0.03), (x + lean * 0.4, y, h * 0.55), (x + lean, y, h)], [cap * 0.3, cap * 0.24, cap * 0.2], segs=8)
    paint(displace(stem, 0.008, 8.0, seed), "Stone")
    top = blob((cap, cap * 0.92, cap * 0.55), subdiv=2)
    for v in top.verts:   # flat gills underneath, a dome above
        if v.co.z < 0:
            v.co.z *= 0.2
    move(top, (x + lean, y, h))
    displace(top, 0.015, 5.0, seed + 1)
    paint(top, "Glow")
    return [stem, top]


def mushrooms(seed):
    """A glowing cluster on a mossy hump: the forest's lamps."""
    rng = random.Random(seed)
    hump = blob((0.75, 0.6, 0.22), subdiv=3)
    displace(hump, 0.06, 2.5, seed)
    parts = [paint(sit(hump, 0.05), "Moss")]
    count = 5 if seed % 2 == 0 else 3
    for k in range(count):
        a = k / count * math.pi * 2 + rng.uniform(-0.4, 0.4)
        r = rng.uniform(0.1, 0.45)
        big = k == 0
        parts += mushroom(math.cos(a) * r, math.sin(a) * r, 0.75 if big else rng.uniform(0.3, 0.55),
                          0.32 if big else rng.uniform(0.12, 0.2), seed * 10 + k, lean=rng.uniform(-0.12, 0.12))
    make(f"Mushrooms_{'AB'[seed % 2]}", parts)


def boulder(seed, radii, rune=True):
    bm = blob(radii, subdiv=3)
    move(bm, (0, 0, radii[2] * 0.85))
    displace(bm, 0.12 * max(radii), 1.4, seed)
    displace(bm, 0.035, 4.5, seed + 1)
    paint(bm, "Stone")
    paint(bm, "Moss", lambda f: mossy(f, 0.1, 2.2))
    if rune:   # a glowing crack down the camera side: this one can be broken
        carve(bm, lambda f: f.normal.y > 0.35 and abs(f.calc_center_median().x - 0.15 * math.sin(f.calc_center_median().z * 5)) < 0.09, depth=0.05)
    return sit(bm)


def rock():
    radii = (0.74, 0.68, 0.6)
    parts = [boulder(15, radii)]
    surface = lambda a, z: 0.62
    parts.append(root(151, surface, 0.95, math.radians(170), 1.2, thick=0.13, flare=0.08))
    parts.append(root(152, surface, 0.8, math.radians(345), -1.0, thick=0.12, flare=0.06))
    make("Rock", parts)


def rock_broken():
    rng = random.Random(16)
    parts = []
    for k in range(6):
        a = k / 6 * math.pi * 2 + rng.uniform(-0.3, 0.3)
        r = rng.uniform(0.35, 0.8)
        frag = boulder(160 + k, (rng.uniform(0.2, 0.34), rng.uniform(0.18, 0.3), rng.uniform(0.14, 0.22)), rune=k % 3 == 0)
        move(frag, (math.cos(a) * r, math.sin(a) * r, 0), rot_z=rng.uniform(0, 6.28))
        parts.append(frag)
    snapped = tube([(-0.9, 0.2, 0.05), (-0.2, 0.5, 0.25), (0.3, 0.6, 0.12)], [0.1, 0.08, 0.05], segs=6)   # the root that held it
    parts.append(paint(displace(snapped, 0.02, 5.0, 169), "Bark"))
    make("Rock_Broken", parts)


def canopy(seed, clumps, darker=1.0):
    parts = []
    for k, (x, y, z, r) in enumerate(clumps):
        clump = blob((r * 1.25, r, r * 0.65), subdiv=3)
        move(clump, (x, y, z))
        parts.append(paint(displace(clump, 0.16, 2.0, seed + k), "Leaf"))
    return parts


def gnarled_trunk(seed, height, r0, twist=0.35):
    rng = random.Random(seed)
    pts, radii = [], []
    for i in range(8):
        t = i / 7
        pts.append((twist * math.sin(t * 3.0 + seed) * t + rng.uniform(-0.03, 0.03), twist * 0.6 * math.cos(t * 2.3 + seed) * t, height * t))
        radii.append(r0 * (1 - 0.6 * t) + (r0 * 0.35 if i == 0 else 0))
    return pts, radii


def flare_roots(seed, r0, count, reach):
    """Buttress roots: thick where they leave the trunk, bending down into the ground and curling aside."""
    rng = random.Random(seed)
    parts = []
    for k in range(count):
        a = k / count * math.pi * 2 + 0.4 + rng.uniform(-0.25, 0.25)
        bend = rng.choice((-1, 1)) * rng.uniform(0.2, 0.45)
        far = reach * rng.uniform(0.75, 1.0)
        pts = [(math.cos(a) * r0 * 0.5, math.sin(a) * r0 * 0.5, r0 * 1.3), (math.cos(a) * r0 * 1.05, math.sin(a) * r0 * 1.05, r0 * 0.55),
               (math.cos(a + bend * 0.5) * (r0 + far) * 0.55, math.sin(a + bend * 0.5) * (r0 + far) * 0.55, r0 * 0.12),
               (math.cos(a + bend) * far, math.sin(a + bend) * far, -0.08)]
        parts.append(paint(displace(tube(pts, [r0 * 0.55, r0 * 0.42, r0 * 0.24, r0 * 0.1], segs=8), 0.025, 4.0, seed + k), "Bark"))
    return parts


def tree():
    """An old twisted oak, breakable (0.45 m trunk at the base for the prop's radius)."""
    pts, radii = gnarled_trunk(17, 3.4, 0.4)
    parts = [paint(displace(tube(pts, radii, segs=10), 0.035, 4.0, 17), "Bark")]
    parts += flare_roots(170, 0.4, 5, 0.95)
    for k, (z, a) in enumerate(((2.0, 0.6), (2.6, 2.6), (2.3, 4.4))):
        base = (pts[4][0], pts[4][1], z)
        tip = (base[0] + math.cos(a) * 1.4, base[1] + math.sin(a) * 1.1, z + 0.8)
        parts.append(paint(tube([base, tip], [0.13, 0.05], segs=6), "Bark"))
    parts += canopy(270, ((0.2, 0.0, 3.6, 1.05), (1.1, 0.4, 3.3, 0.75), (-0.9, 0.3, 3.4, 0.7), (0.4, -0.6, 3.9, 0.65),
                          (-0.4, -0.5, 3.2, 0.6), (1.0, -0.4, 3.9, 0.5)))
    make("Tree", parts, tint=kit.foliage)


def tree_broken():
    pts, radii = gnarled_trunk(17, 3.4, 0.4)
    stump = tube(pts[:2] + [(pts[1][0], pts[1][1], 0.8)], radii[:3], segs=10)
    for v in stump.verts:
        if v.co.z > 0.62:
            v.co.z += 0.2 * noise.noise(v.co * 9.0)
    parts = [paint(displace(stump, 0.03, 4.0, 18), "Bark")]
    parts += flare_roots(170, 0.4, 5, 0.95)
    log = tube([(0.5, 0.2, 0.25), (1.8, 0.7, 0.28), (3.0, 0.9, 0.22)], [0.3, 0.24, 0.16], segs=9)
    parts.append(paint(paint(displace(log, 0.025, 4.0, 19), "Bark"), "Moss", lambda f: f.normal.z > 0.6))
    parts += canopy(280, ((3.2, 1.0, 0.35, 0.55), (2.6, 0.3, 0.3, 0.45)))
    make("Tree_Broken", parts, tint=kit.foliage)


def ancient_tree():
    """A huge old tree for the forest's walls: roots spread wide, the canopy high over the path's edge."""
    pts, radii = gnarled_trunk(21, 6.5, 1.0, twist=0.6)
    parts = [paint(displace(tube(pts, radii, segs=14), 0.06, 2.5, 21), "Bark")]
    parts += flare_roots(210, 1.0, 7, 2.4)
    trunk = parts[0]
    carve(trunk, lambda f: f.normal.y > 0.6 and 1.2 < f.calc_center_median().z < 2.4, depth=0.05)   # an old shrine glyph in the bark
    for k, (z, a) in enumerate(((4.2, 0.3), (5.0, 2.2), (4.6, 3.9), (5.4, 5.3))):
        base = (pts[5][0], pts[5][1], z)
        tip = (base[0] + math.cos(a) * 2.6, base[1] + math.sin(a) * 2.2, z + 1.2)
        parts.append(paint(tube([base, tip], [0.32, 0.1], segs=7), "Bark"))
    parts += canopy(310, ((0.0, 0.0, 7.0, 2.2), (2.2, 0.6, 6.4, 1.6), (-2.0, 0.8, 6.6, 1.6), (0.8, -1.8, 6.8, 1.5),
                          (-1.0, -1.6, 6.2, 1.4), (1.6, 1.8, 7.4, 1.3), (-1.6, 2.0, 7.2, 1.2)))
    parts += mushrooms_at(211, ((1.5, -0.9), (-1.3, -1.2)))
    make("AncientTree", parts, tint=kit.foliage)


def mushrooms_at(seed, spots):
    parts = []
    for k, (x, y) in enumerate(spots):
        parts += mushroom(x, y, 0.35, 0.16, seed * 10 + k)
    return parts


def chest():
    kit.chest()   # the Highland chest's shape: the Forest materials give it its look


def litter(p, n):
    """Forest floor: dark loam showing through moss, a little grain."""
    loam = max(0.0, min(1.0, 0.5 + 1.4 * noise.noise(p * 0.3 + Vector((2, 9, 0)))))
    k = 0.82 + 0.18 * noise.noise(p * 1.9)
    return (k, k * (1.0 - 0.3 * loam), k * (1.0 - 0.45 * loam))


def ground(flat=False):
    """A 12 x 12 m forest floor tile: moss over loam and a few stones; flat at its border so tiles join."""
    bm = bmesh_grid()
    for v in bm.verts:
        edge = min(1.0, (6.0 - max(abs(v.co.x), abs(v.co.y))) / 1.5)
        v.co.z = 0.0 if flat else edge * (0.1 * noise.noise(v.co * 0.4 + Vector((1, 6, 0))) + 0.035 * noise.noise(v.co * 1.5))
    bm.normal_update()
    parts = [paint(bm, "Moss")]
    rng = random.Random(97)
    for k in range(0 if flat else 3):
        x, y = rng.uniform(-4.4, 4.4), rng.uniform(-4.4, 4.4)
        pebble = blob((rng.uniform(0.18, 0.3), rng.uniform(0.15, 0.25), 0.08), subdiv=2)
        move(pebble, (x, y, 0.02))
        parts.append(paint(displace(pebble, 0.03, 4.0, 110 + k), "Stone"))

    def tint(p, n):
        if p.z >= 0.05:
            return (1.0, 1.0, 1.0)
        edge = max(0.0, min(1.0, (6.0 - max(abs(p.x), abs(p.y))) / 1.5))
        t = litter(p, n)
        return tuple(0.92 + (c - 0.92) * edge for c in t)
    make("Ground_Forest_Flat" if flat else "Ground_Forest", parts, tint=tint)


def bmesh_grid():
    import bmesh
    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=24, y_segments=24, size=6.0)
    return bm


# NPCs face Blender -Y (Unity +Z), like the mages. Parts are authored in place; each part's pivot is its centre.

def npc_brute():
    """A stump golem: a hollow-hearted trunk on root feet, a carved stone mask for a face, fists of knotted root."""
    body = tube([(0, 0, -0.02), (0.03, 0.0, 0.5), (0, 0.02, 1.05)], [0.5, 0.46, 0.4], segs=11)
    displace(body, 0.04, 3.5, 121)
    paint(body, "Bark")
    paint(body, "Moss", lambda f: f.normal.z > 0.5 or (f.calc_center_median().z > 0.8 and noise.noise(f.calc_center_median() * 3) > 0.1))
    carve(body, lambda f: f.normal.y < -0.6 and 0.35 < f.calc_center_median().z < 0.7 and abs(f.calc_center_median().x) < 0.12, depth=0.04)
    parts = [body] + flare_roots(122, 0.42, 4, 0.75)
    root_obj = make("Npc_Brute", parts)
    mask = kit.stone(123, (0.3, 0.2, 0.3))
    move(mask, (0, -0.12, 1.35))
    make("Head", [mask] + kit.eyes((0, -0.32, 1.4), 0.11, 0.07), parent=root_obj, origin=(0, -0.12, 1.35))
    for side, name in ((-1, "Fist.L"), (1, "Fist.R")):
        knot = blob((0.24, 0.26, 0.24), subdiv=3)
        move(knot, (side * 0.74, -0.12, 0.45))
        twig = tube([(side * 0.74, -0.12, 0.55), (side * 0.6, -0.05, 0.85)], [0.08, 0.04], segs=6)
        make(name, [paint(displace(knot, 0.05, 3.5, 124 + side), "Bark"), paint(twig, "Bark")], parent=root_obj, origin=(side * 0.74, -0.12, 0.45))


def npc_seer():
    """A mushroom shaman: a stalk with one glowing eye under a wide shining cap, spore pods drifting beside it."""
    mound = blob((0.45, 0.42, 0.18), subdiv=3)
    displace(mound, 0.05, 2.5, 131)
    root_obj = make("Npc_Seer", [paint(sit(mound, 0.04), "Moss")])
    stalk = tube([(0, 0, 0.1), (0.04, 0, 0.9), (0, 0.02, 1.6)], [0.2, 0.17, 0.15], segs=10)
    paint(displace(stalk, 0.012, 7.0, 132), "Stone")
    cap = blob((0.6, 0.56, 0.32), subdiv=3)
    for v in cap.verts:
        if v.co.z < 0:
            v.co.z *= 0.25
    move(cap, (0, 0, 1.62))
    paint(displace(cap, 0.025, 4.0, 133), "Glow")
    eye = move(paint(blob((0.09, 0.05, 0.09), subdiv=1), "Rune"), (0, -0.18, 1.25))
    make("Core", [stalk, cap, eye], parent=root_obj, origin=(0, 0, 1.3))
    for k, (x, z) in enumerate(((-0.62, 1.45), (0.58, 1.1))):
        pod = blob((0.11, 0.1, 0.13), subdiv=2)
        move(pod, (x, 0, z))
        make(f"Shard.{'AB'[k]}", [paint(displace(pod, 0.01, 6.0, 134 + k), "Glow")], parent=root_obj, origin=(x, 0, z))


def npc_ram():
    """A root boar: a low mossy body on stubby root legs, tusks of curling root."""
    body = blob((0.42, 0.62, 0.34), subdiv=3)
    move(body, (0, 0, 0.5))
    displace(body, 0.05, 2.8, 141)
    paint(body, "Bark")
    paint(body, "Moss", lambda f: f.normal.z > 0.45)
    parts = [body]
    for k, (x, y) in enumerate(((-0.25, -0.35), (0.25, -0.35), (-0.25, 0.35), (0.25, 0.35))):
        leg = tube([(x, y, 0.4), (x * 1.2, y, 0.15), (x * 1.35, y * 1.05, -0.03)], [0.11, 0.09, 0.1], segs=6)
        parts.append(paint(displace(leg, 0.015, 6.0, 142 + k), "Bark"))
    root_obj = make("Npc_Ram", parts)
    head = (0, -0.62, 0.55)
    tusks = []
    for side in (-1, 1):
        pts = [(side * 0.14, -0.7, 0.45), (side * 0.3, -0.92, 0.52), (side * 0.34, -1.02, 0.75), (side * 0.25, -0.95, 0.95)]
        tusks.append(paint(tube(pts, [0.09, 0.07, 0.05, 0.02], segs=7), "Bark"))
        crown = [(side * 0.12, -0.5, 0.75), (side * 0.25, -0.45, 0.98), (side * 0.38, -0.35, 1.08)]
        tusks.append(paint(tube(crown, [0.06, 0.045, 0.02], segs=6), "Bark"))
    snout = blob((0.2, 0.22, 0.18), subdiv=2)
    move(snout, (0, -0.68, 0.5))
    tusks.append(paint(displace(snout, 0.02, 5.0, 147), "Stone"))
    make("Horn", tusks + kit.eyes((0, -0.82, 0.62), 0.14, 0.06), parent=root_obj, origin=head)



# ---------------------------------------------------------------- the detail layer (T61, SPEC-v3 §9.1)

def frond(a, length, height, width):
    """A fern frond: a flattened three-sided prism arching out along angle `a` and drooping at its tip, its leaflets a
    saw edge (three sides: it shows from every side under back-face culling)."""
    bm = bmesh.new()
    d, side = Vector((math.cos(a), math.sin(a), 0.0)), Vector((-math.sin(a), math.cos(a), 0.0))
    segs, rings = 9, []
    for i in range(segs + 1):
        t = i / segs
        c = d * length * t + Vector((0.0, 0.0, height * math.sin(t * math.pi * 0.8) - 0.02))
        if i == segs:
            rings.append([bm.verts.new(c)])
            break
        w = width * (1.0 - t) ** 0.6 * (0.55 + 0.45 * abs(math.sin(t * math.pi * 6)))
        rings.append([bm.verts.new(c + side * w), bm.verts.new(c - side * w), bm.verts.new(c + Vector((0.0, 0.0, 0.014)))])
    for r0, r1 in zip(rings, rings[1:]):
        for k in range(3):
            if len(r1) == 1:
                bm.faces.new((r0[k], r0[(k + 1) % 3], r1[0]))
            else:
                bm.faces.new((r0[k], r0[(k + 1) % 3], r1[(k + 1) % 3], r1[k]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def fern():
    """A low fern, fronds spreading round from its heart, dark green there and lighter at the tips. Under 0.4 m: no
    collision (AC-V3); it sways (Flora)."""
    rng = random.Random(41)
    parts = []
    for k in range(9):
        a = k / 9 * 2 * math.pi + rng.uniform(-0.25, 0.25)
        parts.append(paint(frond(a, rng.uniform(0.45, 0.62), rng.uniform(0.2, 0.3), rng.uniform(0.06, 0.08)), "Flora"))

    def tint(p, n):
        t = min(1.0, Vector((p.x, p.y)).length / 0.55)
        k = 1.0 + 0.1 * noise.noise(p * 5.0)
        return kit.lin(tuple(k * (r + (q - r) * t) for r, q in zip((0.16, 0.34, 0.12), (0.42, 0.62, 0.24))))
    make("Fern", parts, tint=tint)


def mushroom_patch(seed):
    """A few small glowing mushrooms on a low hump of moss: ground cover that lights the forest floor. Under 0.4 m."""
    rng = random.Random(seed)
    hump = blob((0.36, 0.28, 0.07), subdiv=2)
    displace(hump, 0.02, 4.0, seed)
    parts = [paint(sit(hump, 0.03), "Moss")]
    for k in range(6 if seed % 2 == 0 else 4):
        a, r = rng.uniform(0, 2 * math.pi), rng.uniform(0.04, 0.3)
        parts += mushroom(math.cos(a) * r, math.sin(a) * r, rng.uniform(0.08, 0.22), rng.uniform(0.05, 0.1), seed * 10 + k, lean=rng.uniform(-0.04, 0.04))
    make(f"MushroomPatch_{'AB'[seed % 2]}", parts)


def ivy_curtain():
    """A ruined doorway: two broken posts and their lintel, ivy hanging from it in a curtain."""
    rng = random.Random(43)
    parts = []
    for k, x in enumerate((-0.95, 0.95)):
        post = grid_box((0.4, 0.36, 2.25), cuts=3, rounding=0.08)
        move(post, (x, 0.0, 1.1), rot_z=rng.uniform(-0.06, 0.06))
        parts.append(paint(paint(displace(post, 0.04, 2.5, 430 + k), "Stone"), "Moss", lambda f: mossy(f, 0.2)))
    lintel = grid_box((2.5, 0.42, 0.34), cuts=3, rounding=0.08)
    move(lintel, (0.0, 0.0, 2.35), rot_y=0.04)
    parts.append(paint(paint(displace(lintel, 0.04, 2.5, 433), "Stone"), "Moss", lambda f: mossy(f, 0.35)))
    for k in range(9):
        x = -0.8 + 1.6 * k / 8 + rng.uniform(-0.05, 0.05)
        y = rng.uniform(-0.12, 0.12)
        bottom = rng.uniform(0.5, 1.5)
        sway = rng.uniform(-0.12, 0.12)
        vine = tube([(x, y, 2.2), (x + sway * 0.3, y, (2.2 + bottom) / 2 + 0.25), (x + sway, y + 0.04, bottom)], [0.025, 0.022, 0.015], segs=4)
        parts.append(paint(vine, "Bark"))
        for j in range(4):
            t = (j + 0.5) / 4
            leaf = blob((0.08, 0.06, 0.02), subdiv=1)
            move(leaf, (x + sway * t + rng.uniform(-0.05, 0.05), y + rng.choice((-0.05, 0.05)), 2.2 + (bottom - 2.2) * t), rot_x=1.3, rot_z=rng.uniform(0, 6.28))
            parts.append(paint(leaf, "Leaf"))
    make("IvyCurtain", parts, tint=kit.foliage)


def root_arch():
    """Roots that left their tree and grew over the path as an arch, moss on their backs and strands hanging under."""
    rng = random.Random(44)
    parts = []
    for k, (dy, top, thick) in enumerate(((0.0, 2.7, 0.27), (0.22, 2.45, 0.18), (-0.2, 2.55, 0.16), (0.08, 2.9, 0.12))):
        pts, radii = [], []
        for i in range(9):
            t = i / 8
            x = -1.25 + 2.5 * t + 0.1 * math.sin(t * 9 + k)
            pts.append((x, dy + 0.12 * math.sin(t * 5 + k * 2), -0.08 + top * math.sin(t * math.pi) + 0.08 * math.sin(t * 13 + k)))
            radii.append(thick * (1.0 + 0.6 * (abs(t - 0.5) * 2) ** 2))
        root_bm = tube(pts, radii, segs=8)
        displace(root_bm, 0.03, 5.0, 440 + k)
        paint(root_bm, "Bark")
        paint(root_bm, "Moss", tops(0.55, 0.6))
        parts.append(root_bm)
    for k in range(4):
        x = rng.uniform(-0.5, 0.5)
        strand = tube([(x, 0.0, 2.55), (x + 0.04, 0.02, 2.2), (x - 0.02, 0.0, rng.uniform(1.7, 2.0))], [0.03, 0.022, 0.012], segs=4)
        parts.append(paint(strand, "Moss"))
    make("RootArch", parts)


def broken_statue():
    """A robed figure on its plinth, broken at the neck; the head lies in the moss, a root climbs the plinth."""
    plinth = grid_box((0.95, 0.95, 0.42), cuts=4, rounding=0.08)
    move(plinth, (0.0, 0.0, 0.21), rot_z=0.1)
    paint(displace(plinth, 0.03, 3.0, 450), "Stone")
    paint(plinth, "Moss", lambda f: mossy(f, 0.3))
    body = tube([(0, 0, 0.4), (0, 0, 0.7), (0, 0.02, 1.0), (0, 0.04, 1.3), (0.02, 0.04, 1.52)], [0.36, 0.3, 0.26, 0.32, 0.22], segs=10)
    for v in body.verts:   # the robe's folds, and the break at the neck
        k = 1.0 - 0.05 * max(0.0, math.cos(math.atan2(v.co.y, v.co.x) * 6)) * (1.4 - v.co.z)
        v.co.x *= k
        v.co.y *= k
        if v.co.z > 1.45:
            v.co.z += 0.1 * noise.noise(Vector((v.co.x * 7, v.co.y * 7, 2.0)))
    displace(body, 0.015, 5.0, 451)
    paint(body, "Stone")
    paint(body, "Moss", tops(0.5, 0.4))
    arm = tube([(0.28, 0.0, 1.3), (0.38, 0.1, 1.05), (0.36, 0.16, 0.86)], [0.09, 0.08, 0.07], segs=6)
    head = blob((0.17, 0.15, 0.19), subdiv=2)
    move(head, (0.7, -0.45, 0.15), rot_x=1.1)
    parts = [plinth, body, paint(displace(arm, 0.01, 6.0, 452), "Stone"),
             paint(paint(displace(head, 0.02, 5.0, 453), "Stone"), "Moss", tops(0.4, 0.5))]
    parts.append(root(454, ellipse(0.95, 0.95, 0.42, 1.0), 0.45, math.radians(250), 1.1, thick=0.1, flare=0.25))
    make("BrokenStatue", parts)


def lantern():
    """A stone shrine lantern: foot, post, a lamp box lit from within, a mossy roof."""
    foot = grid_box((0.55, 0.55, 0.16), cuts=3, rounding=0.05)
    move(foot, (0, 0, 0.08))
    post = tube([(0, 0, 0.1), (0, 0, 0.6), (0, 0, 1.06)], [0.13, 0.11, 0.12], segs=8)
    box = grid_box((0.42, 0.42, 0.36), cuts=3, rounding=0.04)
    move(box, (0, 0, 1.24))
    paint(box, "Stone")
    paint(box, "Lamp", lambda f: abs(f.normal.z) < 0.4 and 1.14 < f.calc_center_median().z < 1.34)   # its windows
    roof = blob((0.36, 0.36, 0.16), subdiv=2)
    move(roof, (0, 0, 1.5))
    parts = [paint(displace(foot, 0.02, 4.0, 460), "Stone"), paint(displace(post, 0.012, 6.0, 461), "Stone"), displace(box, 0.008, 6.0, 462),
             paint(paint(displace(roof, 0.03, 4.0, 463), "Stone"), "Moss", tops(0.45, 0.7))]
    make("Lantern", parts)


def stone_pile():
    """A cairn: flat stones stacked smaller and smaller, a few fallen at its foot, moss on top."""
    rng = random.Random(47)
    parts = []
    z = 0.0
    for k, (rx, ry, rz) in enumerate(((0.44, 0.38, 0.17), (0.34, 0.3, 0.15), (0.26, 0.23, 0.12), (0.18, 0.16, 0.1))):
        stone = blob((rx, ry, rz), subdiv=2)
        z += rz
        move(stone, (rng.uniform(-0.04, 0.04), rng.uniform(-0.04, 0.04), z - 0.03), rot_z=rng.uniform(0, 6.28))
        z += rz * 0.8
        parts.append(paint(paint(displace(stone, 0.03, 4.0, 470 + k), "Stone"), "Moss", tops(0.5, 0.45)))
    for k in range(3):
        a = k * 2.1 + 0.4
        loose = blob((0.16, 0.13, 0.08), subdiv=2)
        move(loose, (math.cos(a) * 0.55, math.sin(a) * 0.5, 0.04), rot_z=a)
        parts.append(paint(paint(displace(loose, 0.02, 5.0, 475 + k), "Stone"), "Moss", tops(0.6, 0.3)))
    make("StonePile", parts)


def tree_line(seed, width):
    """The forest's wall (T62 places it along the corridor's edge): a row of tall trunks under one dense canopy, brush
    between their feet so nothing shows through."""
    rng = random.Random(seed)
    parts = []
    n = 4
    for k in range(n):
        x = -width / 2 + width * (k + 0.5) / n + rng.uniform(-0.2, 0.2)
        y = rng.uniform(-0.35, 0.35)
        pts, radii = gnarled_trunk(480 + seed * 10 + k, rng.uniform(5.0, 6.5), rng.uniform(0.34, 0.46), twist=0.3)
        pts = [(px + x, py + y, pz) for px, py, pz in pts]
        parts.append(paint(displace(tube(pts, radii, segs=8), 0.03, 3.0, 490 + k), "Bark"))
        for bm in flare_roots(500 + seed * 10 + k, radii[0] * 0.8, 2, 0.8):
            move(bm, (x, y, 0))
            parts.append(bm)
    for k in range(10):   # the canopy: one roof over the row
        t = k / 9
        lobe = blob((rng.uniform(1.1, 1.5), rng.uniform(0.9, 1.2), rng.uniform(0.7, 0.95)), subdiv=2)
        move(lobe, (-width / 2 + width * t + rng.uniform(-0.3, 0.3), rng.uniform(-0.5, 0.5), rng.uniform(4.6, 6.6)))
        parts.append(paint(displace(lobe, 0.18, 1.8, 520 + k), "Leaf"))
    for k in range(4):   # brush between the trunks
        brush = blob((rng.uniform(0.6, 0.8), 0.5, rng.uniform(0.45, 0.6)), subdiv=2)
        move(brush, (-width / 2 + width * (k + 1) / 5, rng.uniform(-0.2, 0.3), 0.3))
        parts.append(paint(displace(brush, 0.1, 2.5, 540 + k), "Leaf"))
    make(f"TreeLine_{'AB'[seed % 2]}", parts, tint=kit.foliage)


DETAIL = [fern, lambda: mushroom_patch(0), lambda: mushroom_patch(1), ivy_curtain, root_arch, broken_statue, lantern, stone_pile,
          lambda: tree_line(0, 5.0), lambda: tree_line(1, 4.2)]


PIECES = [lambda: root_stone(0, 3.8, 1.3, 0.9), lambda: root_stone(1, 5.2, 1.5, 1.0), lambda: root_stone(2, 2.8, 1.7, 1.1),
          lambda: ruin_pillar(3), lambda: ruin_wall(4), lambda: mushrooms(0), lambda: mushrooms(1), ancient_tree,
          rock, rock_broken, tree, tree_broken, chest, ground, lambda: ground(flat=True), npc_brute, npc_seer, npc_ram] + DETAIL


if __name__ == "__main__":
    only = set(sys.argv[sys.argv.index("--") + 1:]) if "--" in sys.argv else set()
    for build in PIECES:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        kit.MATERIALS.clear()
        build()
        root_obj = next(o for o in bpy.context.scene.objects if o.parent is None)
        if not only or root_obj.name in only:
            kit.export(root_obj.name)

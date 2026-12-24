"""Builds the Sand Desert kit (SPEC-v2 §6.2, biome 3) and exports one FBX per piece for Unity.

    blender --background --factory-startup --python ArtSource/blender/build_desert.py [-- Piece ...]
    (after `--`, only those pieces are exported: the rest stay as they are)

Output: ElementGuardians/Assets/_Project/Art/Biomes/Desert/<Piece>.fbx
A sandstone temple half under the dunes: obelisks, a colossal buried head, broken columns, sun discs; amber runes.
Same conventions and helpers as build_highland.py (pivot at the base centre, camera side authored at +Y, bevel + displace
everywhere for AC-V9). The Moss slot is drifted sand here; Glow is the sun discs' light. EG.EditorTools.BiomeImport maps
the slots to M_Desert_* materials.
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.dirname(__file__))
import build_highland as kit   # noqa: E402  (the geometry helpers, make() and export())
from build_highland import blob, carve, displace, grid_box, make, move, paint, shape, sit, tube   # noqa: E402
from mathutils import Vector, noise   # noqa: E402

import bpy   # noqa: E402

kit.OUT = os.path.join(kit.REPO, "ElementGuardians", "Assets", "_Project", "Art", "Biomes", "Desert")
kit.MATS.append("Glow")
kit.M["Glow"] = len(kit.MATS) - 1
kit.MATS.append("Canvas")   # T63: bleached bone, an awning's cloth (the market's canvas slot)
kit.M["Canvas"] = len(kit.MATS) - 1
kit.PREVIEW["Canvas"] = (0.92, 0.86, 0.72)
kit.PREVIEW.update({"Stone": (0.82, 0.68, 0.5), "Moss": (0.67, 0.53, 0.35), "Rune": (1.0, 0.68, 0.25), "Bark": (0.45, 0.33, 0.22),
                    "Leaf": (0.45, 0.52, 0.25), "Wood": (0.5, 0.35, 0.2), "Metal": (0.75, 0.58, 0.3), "Glow": (1.0, 0.82, 0.45)})


def drift(f, cover=0.3, scale=1.2):
    """Sand drifts in noisy patches at the foot of a piece (sand on the tops reads as snow from the game camera)."""
    c = f.calc_center_median()
    n = noise.noise(c * scale + Vector((4.0, 2.0, 7.0)))
    return c.z < 0.3 and f.normal.z < 0.7 and n > 0.4 - cover


def sand_pile(seed, radii, at=(0, 0, 0)):
    """A low heap of blown sand round a piece's foot."""
    bm = blob(radii, subdiv=3)
    for v in bm.verts:
        if v.co.z < 0:
            v.co.z *= 0.1
    displace(bm, 0.05, 1.5, seed)
    move(bm, at)
    return paint(bm, "Moss")


# ---------------------------------------------------------------- kit pieces

def obelisk(seed, height, width):
    """A sandstone obelisk with a pyramid cap, glyphs cut down the camera side, sand banked at its foot."""
    rng = random.Random(seed)
    bm = grid_box((width, width * 0.9, height), cuts=8, rounding=width * 0.12)
    move(bm, (0, 0, height / 2))
    shape(bm, taper=0.62, lean=rng.uniform(-0.12, 0.12))
    top = max(v.co.z for v in bm.verts)
    for v in bm.verts:   # the pyramidion
        if v.co.z > top - width * 0.6:
            k = (v.co.z - (top - width * 0.6)) / (width * 0.6)
            v.co.x *= 1.0 - 0.85 * k
            v.co.y *= 1.0 - 0.85 * k
    displace(bm, 0.05, 1.7, seed)
    displace(bm, 0.02, 5.0, seed + 1)
    paint(bm, "Stone")
    paint(bm, "Moss", lambda f: drift(f, 0.25))
    carve(bm, lambda f: f.calc_center_median().y > width * 0.3 and abs(f.calc_center_median().x) < width * 0.17
          and height * 0.18 < f.calc_center_median().z < height * 0.75, depth=0.04)
    make(f"Obelisk_{'AB'[seed % 2]}", [sit(bm)])


def statue():
    """A colossal head buried to the chin: a gold-and-stone striped headdress that reads from above, a calm stone face
    on the camera side, glyph-lit eyes, a sand mound round its jaw."""
    head = blob((1.0, 0.95, 1.3), subdiv=4)
    for v in head.verts:   # the headdress flares at the sides and falls behind; a flat crown on top
        if v.co.z < 0.5:
            v.co.x *= 1.0 + 0.3 * max(0.0, 0.5 - v.co.z)
        if v.co.y < 0:
            v.co.y *= 1.15
        v.co.z = min(v.co.z, 1.12)
    move(head, (0, 0, 1.35))
    displace(head, 0.04, 1.6, 41)
    displace(head, 0.015, 5.0, 42)

    def face(f):
        c = f.calc_center_median()
        return c.y > 0.35 and abs(c.x) < 0.62 and 0.7 < c.z < 2.15
    paint(head, "Stone")
    paint(head, "Metal", lambda f: not face(f) and int(math.floor((f.calc_center_median().x + 3.0) * 4.5)) % 2 == 1)
    carve(head, lambda f: face(f) and abs(abs(f.calc_center_median().x) - 0.3) < 0.12 and 1.55 < f.calc_center_median().z < 1.75, depth=0.06)
    nose = grid_box((0.2, 0.28, 0.5), cuts=3, rounding=0.08)
    move(nose, (0, 0.92, 1.3), rot_x=0.25)
    paint(displace(nose, 0.015, 5.0, 43), "Stone")
    mound = sand_pile(45, (2.0, 1.7, 0.75))
    rubble = []
    for k, (x, y) in enumerate(((1.7, 0.9), (-1.8, 0.6), (0.9, -1.5))):
        st = blob((0.28, 0.24, 0.18), subdiv=2)
        move(st, (x, y, 0.12), rot_z=k)
        rubble.append(paint(displace(st, 0.04, 3.0, 46 + k), "Stone"))
    make("Statue", [sit(head, 0.3), nose, mound] + rubble, tint=lambda p, n: dune_tint(p, n, 2.45) if p.z < 0.5 else (1.0, 1.0, 1.0))


def temple_column(seed):
    """A broken sandstone column: fluted drums under a lotus capital, the top snapped off, a fallen drum in the sand."""
    rng = random.Random(seed)
    parts = []
    base = grid_box((1.3, 1.3, 0.3), cuts=6, rounding=0.1)
    move(base, (0, 0, 0.15), rot_z=0.15)
    parts.append(paint(displace(base, 0.03, 2.4, seed), "Stone"))
    z = 0.3
    for i, h in enumerate((0.9, 0.9, 0.7)):
        r = 0.45 - 0.02 * i
        drum = tube([(0, 0, z), (0, 0, z + h)], [r, r * 0.97], segs=16)
        for v in drum.verts:   # flutes
            a = math.atan2(v.co.y, v.co.x)
            k = 1.0 - 0.04 * (0.5 + 0.5 * math.cos(a * 12))
            v.co.x *= k
            v.co.y *= k
        if i == 2:
            for v in drum.verts:
                if v.co.z > z + h * 0.45:
                    v.co.z -= h * 0.5 * (0.5 + 0.5 * math.sin(math.atan2(v.co.y, v.co.x) * 2 + seed))
        move(drum, (rng.uniform(-0.03, 0.03), rng.uniform(-0.03, 0.03), 0), rot_z=rng.uniform(0, 1))
        displace(drum, 0.025, 3.0, seed + i)
        paint(drum, "Stone")
        if i == 1:   # a band of glyphs round the camera side
            carve(drum, lambda f, z=z, h=h: f.normal.y > 0.45 and z + h * 0.35 < f.calc_center_median().z < z + h * 0.65, depth=0.02)
        parts.append(drum)
        z += h
    capital = blob((0.7, 0.6, 0.3), subdiv=3)   # the fallen lotus capital
    move(capital, (1.1, -0.5, 0.25), rot_x=0.4)
    parts.append(paint(displace(capital, 0.03, 3.0, seed + 8), "Stone"))
    fallen = tube([(-0.6, 0.8, 0.35), (-1.6, 1.3, 0.38)], [0.4, 0.38], segs=14)
    parts.append(paint(displace(fallen, 0.03, 3.0, seed + 9), "Stone"))
    make("TempleColumn", parts)


def ruin_wall(seed):
    """A temple wall of big dressed blocks, falling away to one side, sand drifted up against it."""
    rng = random.Random(seed)
    parts = []
    x = -2.2
    for i, top in enumerate((2.4, 2.0, 1.3)):
        w = rng.uniform(1.3, 1.55)
        z = 0.0
        while z < top:
            h = min(rng.uniform(0.6, 0.8), top - z + 0.2)
            bm = grid_box((w * rng.uniform(0.9, 1.0), 0.8 * rng.uniform(0.9, 1.0), h), cuts=6, rounding=0.12)
            move(bm, (x + w / 2 + rng.uniform(-0.05, 0.05), rng.uniform(-0.06, 0.06), z + h / 2),
                 rot_z=rng.uniform(-0.08, 0.08), rot_x=rng.uniform(-0.05, 0.05), rot_y=rng.uniform(-0.06, 0.06))
            displace(bm, 0.06, 2.0, seed + i * 10 + int(z * 10))
            displace(bm, 0.02, 5.0, seed + i * 20 + int(z * 10))
            paint(bm, "Stone")
            if z < 0.1:
                paint(bm, "Moss", lambda f: drift(f, 0.3))
            parts.append(bm)
            z += h * 0.96
        x += w - 0.04
    carve(parts[1], lambda f: f.normal.y > 0.7, depth=0.03)
    make("RuinWall", parts)


def sun_disc():
    """A sun disc on a stone cradle: a bronze-rimmed lens of light leaning back toward the sky."""
    parts = []
    for side in (-1, 1):
        post = grid_box((0.35, 0.4, 1.7), cuts=4, rounding=0.1)
        move(post, (side * 0.85, 0, 0.85))
        shape(post, taper=0.75)
        parts.append(paint(paint(displace(post, 0.025, 3.0, 60 + side), "Stone"), "Moss", lambda f: drift(f, 0.2)))
    disc = blob((0.82, 0.14, 0.82), subdiv=3)
    displace(disc, 0.01, 4.0, 62)
    paint(disc, "Glow")
    rim = tube([(math.cos(a) * 0.86, 0.0, math.sin(a) * 0.86) for a in [k / 24 * math.pi * 2 for k in range(25)]], [0.07] * 25, segs=6)
    paint(rim, "Metal")
    for bm in (disc, rim):
        move(bm, (0, 0, 0), rot_x=-0.22)   # leaning back to the sun
        move(bm, (0, 0.05, 1.75))
    rays = []
    for k in range(8):   # short bronze rays round the rim
        a = k / 8 * math.pi * 2
        ray = tube([(math.cos(a) * 0.9, 0, math.sin(a) * 0.9), (math.cos(a) * 1.15, 0, math.sin(a) * 1.15)], [0.06, 0.015], segs=5)
        move(ray, (0, 0, 0), rot_x=-0.22)
        move(ray, (0, 0.05, 1.75))
        rays.append(paint(ray, "Metal"))
    plinth = grid_box((2.2, 0.8, 0.25), cuts=6, rounding=0.08)
    move(plinth, (0, 0, 0.1), rot_z=0.04)
    parts.append(paint(displace(plinth, 0.03, 2.5, 63), "Stone"))
    make("SunDisc", parts + [disc, rim] + rays)


def dune():
    """A soft dune for beyond the walkable edge, wind-rippled, a stone half drowned in it."""
    bm = blob((3.2, 2.2, 1.3), subdiv=4)
    for v in bm.verts:
        if v.co.z < 0:
            v.co.z *= 0.05
        if v.co.y < 0:   # a sharper slip face on the lee side
            v.co.z *= 1.0 + 0.25 * min(1.0, -v.co.y / 2.2)
        v.co.z += 0.04 * math.sin(v.co.x * 3.0 + v.co.y * 1.2) * max(0.0, v.co.z)
    displace(bm, 0.06, 0.8, 70)
    paint(bm, "Moss")
    st = grid_box((0.9, 0.6, 0.7), cuts=3, rounding=0.12)
    move(st, (1.2, 0.8, 0.5), rot_z=0.5, rot_y=0.4)
    make("Dune", [bm, paint(displace(st, 0.04, 3.0, 71), "Stone")], tint=dune_tint)


def dune_tint(p, n, height=1.45):
    """Sand that matches the ground where it meets it: make() darkens every piece toward its foot, which turns a low
    sand heap into a pale plate with a dark rim, so that shade is divided out here and the slope lights it instead
    (the slip face a little darker)."""
    shade = 0.62 + 0.38 * min(1.0, max(0.0, p.z) / height * 1.6 + 0.15)
    k = (0.8 + 0.1 * max(0.0, n.z) - 0.12 * max(0.0, -n.y)) / shade
    t = sand_tint(p, n)
    return tuple(min(1.0, c * k) for c in t)


def boulder(seed, radii, rune=True):
    bm = blob(radii, subdiv=3)
    move(bm, (0, 0, radii[2] * 0.85))
    displace(bm, 0.1 * max(radii), 1.5, seed)
    displace(bm, 0.03, 4.5, seed + 1)
    for v in bm.verts:   # wind-carved strata
        v.co += v.normal * 0.025 * math.sin(v.co.z * 18.0)
    paint(bm, "Stone")
    if rune:   # a glowing crack down the camera side: this one can be broken
        carve(bm, lambda f: f.normal.y > 0.35 and abs(f.calc_center_median().x - 0.15 * math.sin(f.calc_center_median().z * 5)) < 0.09, depth=0.05)
    return sit(bm)


def rock():
    make("Rock", [boulder(15, (0.8, 0.72, 0.6))])


def rock_broken():
    rng = random.Random(16)
    parts = []
    for k in range(6):
        a = k / 6 * math.pi * 2 + rng.uniform(-0.3, 0.3)
        r = rng.uniform(0.35, 0.8)
        frag = boulder(160 + k, (rng.uniform(0.2, 0.34), rng.uniform(0.18, 0.3), rng.uniform(0.14, 0.22)), rune=k % 3 == 0)
        move(frag, (math.cos(a) * r, math.sin(a) * r, 0), rot_z=rng.uniform(0, 6.28))
        parts.append(frag)
    make("Rock_Broken", parts)


def palm_trunk(height, lean, seed):
    pts, radii = [], []
    for i in range(9):
        t = i / 8
        pts.append((lean * t * t, 0.15 * math.sin(t * 2.0 + seed) * t, height * t))
        radii.append(0.4 - 0.18 * t + (0.08 if i == 0 else 0))
    bm = tube(pts, radii, segs=10)
    for v in bm.verts:   # the stubs of old fronds ring the trunk
        v.co += v.normal * 0.035 * (0.5 + 0.5 * math.sin(v.co.z * 14.0))
    return pts, paint(displace(bm, 0.015, 5.0, seed), "Bark")


def fronds(seed, top, count, length=1.9):
    """Palm fronds: V-folded blades arching out and drooping, both faces built so they read from any side."""
    import bmesh
    rng = random.Random(seed)
    parts = []
    for k in range(count):
        a = k / count * math.pi * 2 + rng.uniform(-0.2, 0.2)
        d = Vector((math.cos(a), math.sin(a), 0))
        side = d.cross(Vector((0, 0, 1)))
        reach = length * rng.uniform(0.8, 1.05)
        rise = rng.uniform(0.2, 0.55)
        bm = bmesh.new()
        rows = []
        for t in (0.0, 0.2, 0.4, 0.6, 0.8, 1.0):
            c = Vector(top) + d * reach * t + Vector((0, 0, rise * math.sin(t * math.pi * 0.9) - 0.9 * t * t))
            w = 0.32 * math.sin(math.pi * min(1.0, t * 1.1 + 0.08))
            rows.append([c - side * w + Vector((0, 0, -0.06 * w)), c + Vector((0, 0, 0.03)), c + side * w + Vector((0, 0, -0.06 * w))])
        for flip in (False, True):   # the top, then the underside on its own vertices
            vs = [[bm.verts.new(p) for p in row] for row in rows]
            for r0, r1 in zip(vs, vs[1:]):
                for m in range(2):
                    quad = (r0[m], r0[m + 1], r1[m + 1], r1[m])
                    bm.faces.new(tuple(reversed(quad)) if flip else quad)
        parts.append(paint(displace(bm, 0.01, 6.0, seed + k), "Leaf"))
    return parts


def tree():
    """A date palm, breakable (0.45 m trunk at the base for the prop's radius)."""
    pts, trunk = palm_trunk(4.0, 0.7, 17)
    top = pts[-1]
    parts = [trunk] + fronds(270, top, 9)
    dates = blob((0.22, 0.2, 0.28), subdiv=2)
    move(dates, (top[0] + 0.1, top[1] + 0.25, top[2] - 0.35))
    parts.append(paint(displace(dates, 0.02, 6.0, 271), "Wood"))
    make("Tree", parts, tint=kit.foliage)


def tree_broken():
    pts, _ = palm_trunk(4.0, 0.7, 17)
    stump = tube([pts[0], pts[1], (pts[1][0], pts[1][1], 0.85)], [0.48, 0.38, 0.36], segs=10)
    for v in stump.verts:
        if v.co.z > 0.65:
            v.co.z += 0.18 * noise.noise(v.co * 9.0)
    parts = [paint(displace(stump, 0.02, 5.0, 18), "Bark")]
    log = tube([(0.5, 0.2, 0.3), (1.8, 0.6, 0.3), (3.1, 0.8, 0.24)], [0.32, 0.26, 0.2], segs=9)
    parts.append(paint(displace(log, 0.02, 5.0, 19), "Bark"))
    parts += fronds(280, (3.3, 0.85, 0.35), 5, length=1.3)
    make("Tree_Broken", parts, tint=kit.foliage)


def chest():
    kit.chest()   # the Highland chest's shape: the Desert materials give it its look


def sand_tint(p, n):
    """Wind ripples and a slow drift of paler and warmer sand."""
    warm = max(0.0, min(1.0, 0.5 + 0.6 * noise.noise(p * 0.18 + Vector((3, 8, 0)))))
    ripple = 0.025 * math.sin(p.x * 2.1 + 1.3 * noise.noise(p * 0.3) * 4.0)
    k = 0.92 + ripple + 0.03 * noise.noise(p * 1.7)
    return (k, k * (0.98 - 0.03 * warm), k * (0.94 - 0.06 * warm))


def ground(flat=False):
    """A 12 x 12 m sand tile: soft swells and ripples; flat at its border so tiles join."""
    bm = bmesh_grid()
    for v in bm.verts:
        edge = min(1.0, (6.0 - max(abs(v.co.x), abs(v.co.y))) / 1.5)
        v.co.z = 0.0 if flat else edge * (0.09 * noise.noise(v.co * 0.35 + Vector((4, 1, 0))) + 0.015 * math.sin(v.co.x * 2.2 + v.co.y * 0.6))
    bm.normal_update()
    parts = [paint(bm, "Moss")]
    rng = random.Random(97)
    for k in range(0 if flat else 2):
        x, y = rng.uniform(-4.4, 4.4), rng.uniform(-4.4, 4.4)
        pebble = blob((rng.uniform(0.18, 0.3), rng.uniform(0.15, 0.25), 0.07), subdiv=2)
        move(pebble, (x, y, 0.02))
        parts.append(paint(displace(pebble, 0.03, 4.0, 110 + k), "Stone"))

    def tint(p, n):
        if p.z >= 0.05:
            return (1.0, 1.0, 1.0)
        edge = max(0.0, min(1.0, (6.0 - max(abs(p.x), abs(p.y))) / 1.5))
        t = sand_tint(p, n)
        return tuple(0.92 + (c - 0.92) * edge for c in t)
    make("Ground_Desert_Flat" if flat else "Ground_Desert", parts, tint=tint)


def bmesh_grid():
    import bmesh
    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=24, y_segments=24, size=6.0)
    return bm


# NPCs face Blender -Y (Unity +Z), like the mages. Parts are authored in place; each part's pivot is its centre.

def npc_brute():
    """A sandstone golem: a heavy block torso, a pharaoh's stone mask, fists of dressed stone."""
    torso = grid_box((0.95, 0.7, 0.95), cuts=4, rounding=0.2)
    move(torso, (0, 0, 0.72))
    shape(torso, taper=1.15)
    displace(torso, 0.04, 2.5, 121)
    paint(torso, "Stone")
    carve(torso, lambda f: f.normal.y < -0.6 and 0.6 < f.calc_center_median().z < 0.95 and abs(f.calc_center_median().x) < 0.12, depth=0.03)
    legs = []
    for side in (-1, 1):
        leg = grid_box((0.3, 0.32, 0.38), cuts=2, rounding=0.1)
        move(leg, (side * 0.25, 0, 0.17))
        legs.append(paint(displace(leg, 0.02, 4.0, 122 + side), "Stone"))
    root_obj = make("Npc_Brute", [torso] + legs)
    mask = kit.stone(123, (0.27, 0.22, 0.3))
    hood = blob((0.36, 0.3, 0.32), subdiv=3)   # the striped headdress behind the face
    for v in hood.verts:
        v.co.z -= 0.15 * max(0.0, -v.co.z) + 0.1 * max(0.0, v.co.y)
    move(hood, (0, 0.06, 1.38))
    paint(displace(hood, 0.015, 5.0, 124), "Metal")
    move(mask, (0, -0.08, 1.38))
    make("Head", [mask, hood] + kit.eyes((0, -0.3, 1.42), 0.1, 0.065), parent=root_obj, origin=(0, -0.08, 1.38))
    for side, name in ((-1, "Fist.L"), (1, "Fist.R")):
        fist = grid_box((0.36, 0.38, 0.36), cuts=3, rounding=0.12)
        move(fist, (side * 0.72, -0.12, 0.45))
        make(name, [paint(displace(fist, 0.03, 3.5, 125 + side), "Stone")], parent=root_obj, origin=(side * 0.72, -0.12, 0.45))


def npc_seer():
    """A sun priest: a robed stone figure with a sun disc halo; two small gold discs circle it."""
    robe = tube([(0, 0, 0), (0, 0, 0.7), (0, 0, 1.4)], [0.45, 0.32, 0.2], segs=12)
    displace(robe, 0.03, 3.0, 131)
    paint(robe, "Stone")
    collar = tube([(math.cos(a) * 0.25, math.sin(a) * 0.25, 1.32) for a in [k / 16 * math.pi * 2 for k in range(17)]], [0.06] * 17, segs=6)
    root_obj = make("Npc_Seer", [robe, paint(collar, "Metal")])
    head = blob((0.17, 0.16, 0.2), subdiv=2)
    move(head, (0, 0, 1.6))
    paint(displace(head, 0.01, 6.0, 132), "Stone")
    halo = blob((0.5, 0.06, 0.5), subdiv=3)
    move(halo, (0, 0, 0), rot_x=-0.75)
    move(halo, (0, 0.2, 1.75))
    paint(halo, "Glow")
    eye = move(paint(blob((0.06, 0.04, 0.05), subdiv=1), "Rune"), (0, -0.16, 1.62))
    make("Core", [head, halo, eye], parent=root_obj, origin=(0, 0, 1.6))
    for k, (x, z) in enumerate(((-0.6, 1.45), (0.58, 1.05))):
        disc = blob((0.13, 0.04, 0.13), subdiv=2)
        move(disc, (x, 0, z))
        make(f"Shard.{'AB'[k]}", [paint(displace(disc, 0.005, 6.0, 134 + k), "Metal")], parent=root_obj, origin=(x, 0, z))


def npc_ram():
    """A great scarab: a bronze-sheened carapace on six legs, a horned head that charges."""
    shell = blob((0.48, 0.62, 0.3), subdiv=3)
    move(shell, (0, 0.05, 0.48))
    displace(shell, 0.02, 3.0, 141)
    paint(shell, "Metal")
    carve(shell, lambda f: f.normal.z > 0.6 and abs(f.calc_center_median().x) < 0.03, depth=0.02)   # the seam between the wing cases
    parts = [shell]
    for k in range(3):
        for side in (-1, 1):
            y = -0.3 + k * 0.32
            leg = tube([(side * 0.35, y, 0.4), (side * 0.65, y - 0.05, 0.35), (side * 0.75, y - 0.1, -0.02)], [0.06, 0.05, 0.03], segs=5)
            parts.append(paint(leg, "Bark"))
    root_obj = make("Npc_Ram", parts)
    head = (0, -0.6, 0.45)
    h = blob((0.3, 0.2, 0.2), subdiv=2)
    move(h, head)
    horn = tube([(0, -0.7, 0.5), (0, -0.92, 0.7), (0, -0.95, 0.95)], [0.09, 0.06, 0.02], segs=6)
    make("Horn", [paint(displace(h, 0.01, 6.0, 147), "Stone"), paint(horn, "Stone")] + kit.eyes((0, -0.78, 0.5), 0.13, 0.05),
         parent=root_obj, origin=head)



# ---------------------------------------------------------------- the detail layer (T63, SPEC-v3 §9.1)

def dry_shrub():
    """A dry desert shrub: thin grey twigs fanning out of the sand, a few dusty leaf tufts at their ends. Under 0.4 m:
    no collision (AC-V3); it sways (Flora)."""
    rng = random.Random(81)
    parts = []
    for k in range(14):
        a = k / 14 * 2 * math.pi + rng.uniform(-0.2, 0.2)
        reach, h = rng.uniform(0.18, 0.36), rng.uniform(0.18, 0.3)
        d = Vector((math.cos(a), math.sin(a), 0.0))
        mid = d * reach * 0.45 + Vector((0.0, 0.0, h * 0.65))
        tip = d * reach + Vector((0.0, 0.0, h))
        parts.append(paint(tube([(0.0, 0.0, -0.02), tuple(mid), tuple(tip)], [0.014, 0.009, 0.004], segs=4), "Flora"))
        if k % 2 == 0:
            tuft = blob((0.045, 0.045, 0.03), subdiv=1)
            move(tuft, tuple(tip))
            parts.append(paint(displace(tuft, 0.008, 12.0, 810 + k), "Flora"))

    def tint(p, n):
        t = min(1.0, max(0.0, p.z) / 0.3)
        k = 1.0 + 0.08 * noise.noise(p * 6.0)
        return kit.lin(tuple(k * (r + (q - r) * t) for r, q in zip((0.36, 0.3, 0.22), (0.62, 0.6, 0.46))))
    make("DryShrub", parts, tint=tint)


def cactus():
    """A tall ribbed cactus with two arms turned up, sand drifted round its foot."""
    rings = 9
    trunk = tube([(0.0, 0.0, -0.05 + 2.0 * i / (rings - 1)) for i in range(rings)], [0.21 - 0.03 * (i / (rings - 1)) ** 3 for i in range(rings)], segs=12)
    parts = [trunk]
    for side, z0, out, up in ((1, 0.85, 0.42, 0.62), (-1, 1.15, 0.36, 0.48)):
        arm = tube([(0.0, 0.0, z0), (side * out * 0.7, 0.0, z0 + 0.02), (side * out, 0.0, z0 + 0.18), (side * out, 0.0, z0 + up)], [0.12, 0.12, 0.115, 0.1], segs=10)
        parts.append(arm)
    for bm in parts:
        for v in bm.verts:   # the ribs, and a dome over each top
            r = Vector((v.co.x, v.co.y, 0.0)).length
            v.co.x *= 1.0 - 0.07 * max(0.0, math.cos(math.atan2(v.co.y, v.co.x) * 8))
            v.co.y *= 1.0 - 0.07 * max(0.0, math.cos(math.atan2(v.co.y, v.co.x) * 8))
        displace(bm, 0.006, 8.0, 820)
        paint(bm, "Leaf")
    for top in ((0.0, 0.0, 1.95), (0.42, 0.0, 1.47), (-0.36, 0.0, 1.63)):
        cap = blob((0.17 if top[0] == 0.0 else 0.1, 0.17 if top[0] == 0.0 else 0.1, 0.1), subdiv=2)
        move(cap, top)
        parts.append(paint(cap, "Leaf"))
    parts.append(sand_pile(821, (0.55, 0.5, 0.18)))
    make("Cactus", parts)


def bones():
    """A beast's bones half in the sand: a curve of ribs, the spine they hang from, a horned skull. Under 0.4 m."""
    parts = [sand_pile(830, (0.5, 0.32, 0.05))]   # a thin drift: a big pale heap read as an egg on the photo ground (T64)
    spine = tube([(-0.65, 0.0, 0.05), (-0.2, 0.04, 0.09), (0.25, 0.0, 0.08), (0.6, -0.04, 0.04)], [0.045, 0.05, 0.045, 0.035], segs=6)
    parts.append(paint(displace(spine, 0.008, 9.0, 831), "Canvas"))
    for k in range(5):
        x = -0.45 + k * 0.2
        rib = tube([(x, 0.02, 0.07), (x + 0.02, 0.2, 0.22), (x + 0.03, 0.38, 0.12), (x + 0.03, 0.46, -0.03)], [0.025, 0.022, 0.018, 0.012], segs=5)
        parts.append(paint(rib, "Canvas"))
    skull = blob((0.15, 0.11, 0.1), subdiv=2)
    move(skull, (0.82, -0.08, 0.08), rot_z=0.4)
    parts.append(paint(displace(skull, 0.012, 7.0, 832), "Canvas"))
    for side in (-1, 1):
        horn = tube([(0.86, -0.08 + side * 0.08, 0.13), (0.9, -0.08 + side * 0.2, 0.2), (0.82, -0.08 + side * 0.28, 0.27)], [0.025, 0.018, 0.006], segs=5)
        parts.append(paint(horn, "Canvas"))
    make("Bones", parts)


def urn(at, height, belly, seed, lying=False):
    """A clay urn: foot, round belly, narrow neck, a lip."""
    profile = [(0.0, 0.45), (0.12, 0.8), (0.42, 1.0), (0.75, 0.72), (0.9, 0.38), (1.0, 0.5)]
    bm = tube([(0.0, 0.0, height * z) for z, _ in profile], [belly * r for _, r in profile], segs=12)
    displace(bm, 0.004, 9.0, seed)
    if lying:
        move(bm, (0, 0, -height * 0.5), rot_y=1.45)
        move(bm, (0, 0, belly * 0.85))
    move(bm, at)
    return paint(bm, "Stone")


def pots():
    """Clay urns, one on its side and one broken, terracotta in the vertices, sand drifted against them."""
    parts = [urn((0.0, 0.0, -0.02), 0.85, 0.28, 840), urn((0.42, 0.18, -0.02), 0.6, 0.22, 841), urn((-0.3, 0.32, -0.02), 0.5, 0.19, 842),
             urn((0.55, -0.35, 0.0), 0.55, 0.2, 843, lying=True)]
    shard = blob((0.12, 0.08, 0.02), subdiv=1)
    move(shard, (-0.45, -0.3, 0.02), rot_z=0.7)
    parts.append(paint(shard, "Stone"))
    parts.append(sand_pile(844, (0.8, 0.65, 0.12)))
    clay = kit.lin((0.92, 0.6, 0.42))

    def tint(p, n):   # above the sand heap: the urns' feet stay buried in it
        return clay if p.z > 0.13 else (1.0, 1.0, 1.0)
    make("Pots", parts, tint=tint)


def broken_wall():
    """A stretch of old mud-brick wall, crumbling down to one end, sand heaped at its foot."""
    rng = random.Random(85)
    parts = []
    for row in range(5):
        z = 0.12 + row * 0.25
        top_end = 1.25 - row * 0.25   # each course reaches less far: the wall falls away to +x
        x = -1.2 + (0.3 if row % 2 else 0.0)
        while x < top_end:
            w = min(0.6, top_end - x + 0.1)
            if w < 0.2:
                break
            brick = grid_box((w - 0.04, 0.42, 0.23), cuts=1, rounding=0.035)
            move(brick, (x + w / 2, rng.uniform(-0.03, 0.03), z), rot_z=rng.uniform(-0.04, 0.04))
            parts.append(paint(displace(brick, 0.012, 6.0, 850 + row * 10 + int(x * 10)), "Stone"))
            x += w
    for k in range(3):   # fallen bricks
        brick = grid_box((0.5, 0.36, 0.22), cuts=1, rounding=0.035)
        move(brick, (0.9 + k * 0.4, rng.uniform(-0.6, -0.3), 0.1), rot_z=rng.uniform(-0.6, 0.6), rot_x=rng.uniform(-0.2, 0.2))
        parts.append(paint(displace(brick, 0.012, 6.0, 870 + k), "Stone"))
    parts.append(sand_pile(875, (1.3, 0.55, 0.16), at=(-0.2, 0.25, 0.0)))
    make("BrokenWall", parts)


def awning_post():
    """Two weathered poles and a crossbar, a torn canvas awning sagging from it: shade left by travellers."""
    parts = []
    for x, h in ((-1.25, 2.45), (1.25, 2.2)):
        pole = tube([(x, 0.0, -0.05), (x + 0.03, 0.0, h * 0.5), (x + 0.05, 0.02, h)], [0.075, 0.068, 0.06], segs=7)
        parts.append(paint(displace(pole, 0.01, 6.0, 880 + int(h * 10)), "Wood"))
    parts.append(paint(tube([(-1.3, 0.0, 2.3), (1.3, 0.0, 2.08)], [0.045, 0.045], segs=6), "Wood"))
    cloth = grid_box((2.4, 1.3, 0.025), cuts=6, rounding=0.01)
    for v in cloth.verts:   # it hangs from the bar (y = 0) down and back, sagging, its far edge torn
        t = (v.co.y + 0.65) / 1.3
        v.co.z += 2.2 - 0.9 * t - 0.25 * math.sin(math.pi * (v.co.x + 1.2) / 2.4) * t - 0.05 * v.co.x
        if t > 0.8:
            v.co.y -= 0.12 * max(0.0, noise.noise(Vector((v.co.x * 5.0, 1.0, 2.0))))
    move(cloth, (0.0, -0.65, 0.0))
    parts.append(paint(cloth, "Canvas"))
    parts.append(paint(tube([(1.27, 0.0, 2.05), (1.6, -0.5, 0.9), (1.75, -0.7, -0.02)], [0.012, 0.012, 0.012], segs=4), "Wood"))   # a guy rope
    peg = blob((0.04, 0.04, 0.08), subdiv=1)
    move(peg, (1.75, -0.7, 0.03))
    parts.append(paint(peg, "Wood"))
    make("AwningPost", parts)


def sand_heap():
    """A low wind-shaped heap of sand with a few stones in it, its colour the ground's. Under 0.4 m."""
    bm = blob((0.95, 0.62, 0.26), subdiv=3)
    for v in bm.verts:
        if v.co.z < 0:
            v.co.z *= 0.05
        if v.co.y < 0:   # the lee side steeper
            v.co.z *= 1.0 + 0.25 * min(1.0, -v.co.y / 0.62)
        v.co.z += 0.015 * math.sin(v.co.x * 9.0 + v.co.y * 3.0) * max(0.0, v.co.z) / 0.26
    displace(bm, 0.02, 1.5, 890)
    parts = [paint(bm, "Moss")]
    for k, (x, y) in enumerate(((0.55, 0.25), (-0.5, -0.2), (0.1, -0.45))):
        stone = blob((0.09, 0.07, 0.05), subdiv=2)
        move(stone, (x, y, 0.03))
        parts.append(paint(displace(stone, 0.012, 7.0, 891 + k), "Stone"))
    make("SandPile", parts, tint=lambda p, n: dune_tint(p, n, height=0.3))


def sundial():
    """A stone sundial on its step: a round dial with bronze marks and a bronze gnomon."""
    step = grid_box((1.0, 1.0, 0.16), cuts=3, rounding=0.05)
    move(step, (0, 0, 0.08), rot_z=0.2)
    pedestal = tube([(0, 0, 0.12), (0, 0, 0.3), (0, 0, 0.7), (0, 0, 0.92), (0, 0, 0.98)], [0.3, 0.2, 0.17, 0.24, 0.3], segs=10)
    dial = tube([(0, 0, 0.98), (0, 0, 1.06)], [0.42, 0.42], segs=16)
    parts = [paint(displace(step, 0.02, 4.0, 900), "Stone"), paint(displace(pedestal, 0.01, 5.0, 901), "Stone"), paint(dial, "Stone")]
    for k in range(12):   # the hour marks
        a = k / 12 * 2 * math.pi
        mark = blob((0.03, 0.03, 0.012), subdiv=1)
        move(mark, (math.cos(a) * 0.34, math.sin(a) * 0.34, 1.065))
        parts.append(paint(mark, "Metal"))
    gnomon = grid_box((0.04, 0.34, 0.26), cuts=2, rounding=0.01)
    for v in gnomon.verts:   # a triangle: tall at one end, nothing at the other
        v.co.z = (v.co.z + 0.13) * (0.5 - v.co.y / 0.34)
    move(gnomon, (0.0, 0.0, 1.07))
    parts.append(paint(gnomon, "Metal"))
    parts.append(sand_pile(902, (0.75, 0.7, 0.1)))
    make("Sundial", parts)


def border_dune(seed, length, height):
    """A long dune for the walkable area's edge (T64 lays them along it): a sharp crest, a steep slip face toward the path,
    wind ripples, a stone and a bleached bone peeking out."""
    rng = random.Random(seed)
    bm = blob((length * 0.5, 2.3, height), subdiv=4)
    for v in bm.verts:
        if v.co.z < 0:
            v.co.z *= 0.04
        if v.co.y > 0:   # the slip face looks at the camera side, where the path is
            v.co.z *= 1.0 + 0.3 * min(1.0, v.co.y / 2.3)
        v.co.z *= 1.0 - 0.35 * (abs(v.co.x) / (length * 0.5)) ** 2   # lower toward its ends
        v.co.z += 0.05 * math.sin(v.co.x * 2.6 + v.co.y * 1.1) * max(0.0, v.co.z) / height
    displace(bm, 0.08, 0.6, seed)
    parts = [paint(bm, "Moss")]
    st = grid_box((0.8, 0.55, 0.6), cuts=3, rounding=0.12)
    move(st, (rng.uniform(-1.5, 1.5), 1.6, 0.35), rot_z=rng.uniform(0, 3), rot_y=0.3)
    parts.append(paint(displace(st, 0.04, 3.0, seed + 1), "Stone"))
    bone = tube([(0.0, 0.0, 0.0), (0.35, 0.05, 0.12), (0.7, 0.0, 0.05)], [0.04, 0.035, 0.03], segs=5)
    move(bone, (rng.uniform(-length * 0.3, 0.0), 1.9, 0.1), rot_z=rng.uniform(0, 3))
    parts.append(paint(bone, "Canvas"))
    make(f"BorderDune_{'AB'[seed % 2]}", parts, tint=lambda p, n: dune_tint(p, n, height=height))


DETAIL = [dry_shrub, cactus, bones, pots, broken_wall, awning_post, sand_heap, sundial, lambda: border_dune(860, 7.0, 2.6), lambda: border_dune(861, 6.0, 3.2)]


PIECES = [lambda: obelisk(0, 3.8, 1.0), lambda: obelisk(1, 5.4, 1.15), statue, lambda: temple_column(3), lambda: ruin_wall(4),
          sun_disc, dune, rock, rock_broken, tree, tree_broken, chest, ground, lambda: ground(flat=True), npc_brute, npc_seer, npc_ram] + DETAIL


if __name__ == "__main__":
    only = set(sys.argv[sys.argv.index("--") + 1:]) if "--" in sys.argv else set()
    for build in PIECES:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        kit.MATERIALS.clear()
        build()
        root_obj = next(o for o in bpy.context.scene.objects if o.parent is None)
        if not only or root_obj.name in only:
            kit.export(root_obj.name)

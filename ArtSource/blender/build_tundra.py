"""Builds the Snowy Tundra kit (SPEC-v2 §6.2, biome 4) and exports one FBX per piece for Unity.

    blender --background --factory-startup --python ArtSource/blender/build_tundra.py [-- Piece ...]
    (after `--`, only those pieces are exported: the rest stay as they are)

Output: ElementGuardians/Assets/_Project/Art/Biomes/Tundra/<Piece>.fbx
Rime-crusted rune stones, ice crystal clusters, a frozen pond, snowy pines; ice-blue runes. Same conventions and helpers as
build_highland.py (pivot at the base centre, camera side authored at +Y, bevel + displace everywhere for AC-V9). The Moss
slot is snow here; Glow is the ice's cold light; Ice (T65) is clear ice, EG/Surface, how clear in the vertex alpha.
EG.EditorTools.BiomeImport maps the slots to M_Tundra_* materials.
"""
import math
import os
import random
import sys

import bmesh

sys.path.insert(0, os.path.dirname(__file__))
import build_highland as kit   # noqa: E402  (the geometry helpers, make() and export())
from build_highland import authored, blob, carve, closed, displace, grid_box, heightfield, make, move, paint, shape, sit, tube   # noqa: E402
from mathutils import Vector, noise   # noqa: E402

import bpy   # noqa: E402

kit.OUT = os.path.join(kit.REPO, "ElementGuardians", "Assets", "_Project", "Art", "Biomes", "Tundra")
kit.MATS.append("Glow")
kit.M["Glow"] = len(kit.MATS) - 1
kit.MATS.append("Canvas")   # T65: a tent's hide, a skull's bone (the market's canvas slot, tinted in the vertices)
kit.M["Canvas"] = len(kit.MATS) - 1
kit.MATS.append("Ice")      # T65: clear ice (EG/Surface): the frozen pond, the glaciers; how clear it is in the vertex alpha
kit.M["Ice"] = len(kit.MATS) - 1
kit.PREVIEW.update({"Canvas": (0.62, 0.5, 0.38), "Ice": (0.25, 0.45, 0.6)})
kit.PREVIEW.update({"Stone": (0.6, 0.64, 0.7), "Moss": (0.93, 0.96, 1.0), "Rune": (0.45, 0.8, 1.0), "Bark": (0.3, 0.24, 0.2),
                    "Leaf": (0.18, 0.32, 0.28), "Wood": (0.42, 0.3, 0.2), "Metal": (0.55, 0.6, 0.65), "Glow": (0.6, 0.85, 1.0)})


def snowy(f, cover=0.6, scale=1.4):
    """Snow lies on the tops in soft drifts; a noisy edge so it never reads as a flat cap."""
    c = f.calc_center_median()
    n = noise.noise(c * scale + Vector((6.0, 3.0, 1.0)))
    return f.normal.z > 0.55 and n > 0.4 - 1.2 * cover


def snow_tint(p, n):
    """Snow: blue in the shade, warm white where the sun falls, a faint grain."""
    k = 0.86 + 0.14 * max(0.0, n.z) + 0.03 * noise.noise(p * 2.0)
    return (k * 0.96, k * 0.98, min(1.0, k * 1.04))


# ---------------------------------------------------------------- kit pieces

def frost_stone(seed, height, width, depth):
    """A standing rune stone furred with rime: frost feathers on the windward side, snow on its shoulders."""
    rng = random.Random(seed)
    bm = grid_box((width, depth, height), cuts=8, rounding=min(width, depth) * 0.3)
    move(bm, (0, 0, height / 2))
    shape(bm, taper=0.7, lean=rng.uniform(-0.2, 0.2))
    for v in bm.verts:   # a broken crown
        if v.co.z > height * 0.85:
            v.co.z -= (v.co.z - height * 0.85) * (0.4 + 0.5 * (v.co.x / width + 0.5))
    displace(bm, 0.08, 1.4, seed)
    displace(bm, 0.025, 5.0, seed + 1)
    paint(bm, "Stone")
    paint(bm, "Moss", lambda f: snowy(f, 0.7))
    carve(bm, lambda f: f.calc_center_median().y > depth * 0.28 and abs(f.calc_center_median().x) < width * 0.17
          and height * 0.2 < f.calc_center_median().z < height * 0.72, depth=0.045)
    parts = [sit(bm)]
    for k in range(4):   # rime feathers: thin ice blades growing into the wind (-X side)
        z = rng.uniform(0.3, 0.8) * height
        blade = blob((0.22, 0.05, 0.12), subdiv=2)
        move(blade, (-width * 0.55 - 0.08, rng.uniform(-0.2, 0.2) * depth, z), rot_y=rng.uniform(-0.3, 0.3))
        parts.append(paint(displace(blade, 0.01, 6.0, seed * 10 + k), "Glow"))
    make(f"FrostStone_{'ABC'[seed % 3]}", parts)


def crystal(at, height, radius, tilt, seed):
    """One ice crystal: a hexagonal prism with a pointed tip."""
    bm = tube([(0, 0, -0.05), (0, 0, height * 0.75), (0, 0, height)], [radius, radius * 0.9, 0.02], segs=6)
    displace(bm, 0.01, 6.0, seed)
    move(bm, (0, 0, 0), rot_x=tilt[0], rot_y=tilt[1])
    move(bm, at)
    return paint(bm, "Glow")


def crystals(seed):
    """An ice crystal cluster bursting from a snowy rock: the tundra's lamps."""
    rng = random.Random(seed)
    base = blob((0.7, 0.6, 0.3), subdiv=3)
    displace(base, 0.06, 2.0, seed)
    parts = [paint(paint(sit(base, 0.05), "Stone"), "Moss", lambda f: snowy(f, 0.8))]
    count = 6 if seed % 2 == 0 else 4
    for k in range(count):
        a = k / count * math.pi * 2 + rng.uniform(-0.3, 0.3)
        r = rng.uniform(0.05, 0.35)
        big = k == 0
        h = 2.3 if big else rng.uniform(1.0, 1.6)
        parts.append(crystal((math.cos(a) * r, math.sin(a) * r, 0.1), h, 0.24 if big else rng.uniform(0.13, 0.18),
                             (rng.uniform(-0.35, 0.35), rng.uniform(-0.35, 0.35)), seed * 10 + k))
    make(f"Crystals_{'AB'[seed % 2]}", parts)


def frozen_pond():
    """A frozen pond for beyond the walkable edge: clear ice (T65: EG/Surface draws its cracks, frost, drifting snow and
    glints), deep in the middle and frosted toward the shore (the vertex alpha), a snow bank round it in one skin."""
    ice = blob((2.6, 1.9, 0.08), subdiv=4)
    for v in ice.verts:
        v.co.z = max(v.co.z, -0.02) * 0.6
    displace(ice, 0.01, 1.0, 50)
    paint(ice, "Ice")

    def bank(x, y):   # highest on the shore, under the ice's edge on the inside, into the ground outside
        a = math.atan2(y, x)
        r = math.hypot(x / (2.75 + 0.15 * math.sin(a * 3)), y / (2.05 + 0.12 * math.cos(a * 2)))
        return (0.2 + 0.06 * math.sin(a * 5.0)) * math.exp(-((r - 1.0) / (0.13 if r < 1.0 else 0.2)) ** 2) - 0.03
    rim = paint(displace(heightfield((6.9, 5.3), (30, 24), bank), 0.03, 2.0, 60), "Moss")

    def clarity(p, n):   # clear in the middle, frosted toward the shore in uneven patches; the baked shade divided out
        q = authored(p)
        r = math.hypot(q.x / 2.6, q.y / 1.9) + 0.1 * noise.noise(q * 0.9 + Vector((4.0, 2.0, 0.0)))
        return (1.3, 1.3, 1.3, max(0.25, min(1.0, 1.0 - (r - 0.35) / 0.55 * 0.72)))
    make("FrozenPond", [ice, rim], tint=snow_tint, tints={"Ice": clarity})


def snow_drift():
    """A soft snow drift for beyond the walkable edge, a rock half buried in it."""
    bm = blob((3.0, 2.1, 1.1), subdiv=4)
    for v in bm.verts:
        if v.co.z < 0:
            v.co.z *= 0.05
        if v.co.y < 0:   # a cornice on the lee side
            v.co.z *= 1.0 + 0.2 * min(1.0, -v.co.y / 2.1)
    displace(bm, 0.06, 0.9, 70)
    paint(bm, "Moss")
    st = grid_box((0.8, 0.6, 0.7), cuts=3, rounding=0.15)
    move(st, (1.3, 0.7, 0.4), rot_z=0.5, rot_y=0.3)
    make("SnowDrift", [bm, paint(displace(st, 0.05, 3.0, 71), "Stone")], tint=drift_tint)


def drift_tint(p, n, height=1.25):
    """Snow that matches the ground where it meets it: make()'s darker foot is divided out, the slope lights it."""
    shade = 0.62 + 0.38 * min(1.0, max(0.0, p.z) / height * 1.6 + 0.15)
    k = (0.72 + 0.22 * max(0.0, n.z) - 0.14 * max(0.0, -n.y)) / shade
    t = snow_tint(p, n)
    return tuple(min(1.0, c * k) for c in t)


def ruin_wall(seed):
    """An old wall of frost-split blocks, snow along its crown and banked at its foot."""
    rng = random.Random(seed)
    parts = []
    x = -2.1
    for i, top in enumerate((2.2, 1.8, 1.2)):
        w = rng.uniform(1.25, 1.5)
        z = 0.0
        while z < top:
            h = min(rng.uniform(0.55, 0.75), top - z + 0.2)
            bm = grid_box((w * rng.uniform(0.88, 1.0), 0.75 * rng.uniform(0.88, 1.0), h), cuts=6, rounding=0.13)
            move(bm, (x + w / 2 + rng.uniform(-0.05, 0.05), rng.uniform(-0.06, 0.06), z + h / 2),
                 rot_z=rng.uniform(-0.1, 0.1), rot_x=rng.uniform(-0.05, 0.05), rot_y=rng.uniform(-0.07, 0.07))
            displace(bm, 0.07, 1.9, seed + i * 10 + int(z * 10))
            displace(bm, 0.02, 5.0, seed + i * 20 + int(z * 10))
            paint(bm, "Stone")
            if z + h >= top - 0.05:
                paint(bm, "Moss", lambda f: snowy(f, 0.75))
            parts.append(bm)
            z += h * 0.95
        x += w - 0.04
    carve(parts[1], lambda f: f.normal.y > 0.7, depth=0.03)
    for k in range(3):   # icicles under the crown's overhang
        ic = tube([(-1.5 + k * 1.4, 0.42, 1.6 - 0.3 * k), (-1.5 + k * 1.4, 0.44, 1.1 - 0.3 * k)], [0.05, 0.01], segs=5)
        parts.append(paint(ic, "Glow"))
    make("RuinWall", parts)


def boulder(seed, radii, rune=True):
    bm = blob(radii, subdiv=3)
    move(bm, (0, 0, radii[2] * 0.85))
    displace(bm, 0.11 * max(radii), 1.5, seed)
    displace(bm, 0.03, 4.5, seed + 1)
    paint(bm, "Stone")
    paint(bm, "Moss", lambda f: snowy(f, 0.6, 2.0))
    if rune:   # a glowing crack down the camera side: this one can be broken
        carve(bm, lambda f: f.normal.y > 0.35 and abs(f.calc_center_median().x - 0.15 * math.sin(f.calc_center_median().z * 5)) < 0.09, depth=0.05)
    return sit(bm)


def rock():
    make("Rock", [boulder(15, (0.8, 0.72, 0.62))])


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


def pine_tiers(seed, base_z, top_z, r0, count, at=(0, 0)):
    """Stacked drooping cones of needles, each with snow on its upper face."""
    parts = []
    for i in range(count):
        t = i / max(1, count - 1)
        z = base_z + (top_z - base_z) * t
        r = r0 * (1.0 - 0.75 * t)
        h = 0.9 - 0.3 * t
        cone = tube([(at[0], at[1], z + h * f) for f in (0.0, 0.18, 0.42, 0.7, 1.0)], [r, r * 0.8, r * 0.58, r * 0.32, 0.02], segs=14)   # rings enough for a collar of snow and a green hem
        for v in cone.verts:   # a ragged, drooping hem
            if v.co.z < z + 0.05:
                v.co.z -= 0.12 + 0.1 * noise.noise(v.co * 4.0)
                v.co.x *= 1.0 + 0.12 * noise.noise(v.co * 3.0 + Vector((1, 2, 3)))
        displace(cone, 0.04, 3.0, seed + i)
        paint(cone, "Leaf")
        # snow rests near the trunk and thins toward the hem (a soft, noisy edge)
        paint(cone, "Moss", lambda f, r=r, at=at: f.normal.z > 0.3 and
              math.hypot(f.calc_center_median().x - at[0], f.calc_center_median().y - at[1]) < r * (0.7 + 0.12 * noise.noise(f.calc_center_median() * 5.0)))
        parts.append(cone)
    return parts


def tree():
    """A snowy pine, breakable (0.45 m trunk at the base for the prop's radius)."""
    trunk = tube([(0, 0, -0.05), (0.03, 0, 1.2), (0, 0.02, 3.6)], [0.42, 0.3, 0.08], segs=10)
    parts = [paint(displace(trunk, 0.02, 5.0, 17), "Bark")]
    parts += pine_tiers(270, 0.9, 3.5, 1.45, 5)
    make("Tree", parts, tint=kit.foliage)


def tree_broken():
    stump = tube([(0, 0, -0.05), (0.02, 0, 0.5), (0.02, 0, 0.8)], [0.45, 0.38, 0.36], segs=10)
    for v in stump.verts:
        if v.co.z > 0.6:
            v.co.z += 0.18 * noise.noise(v.co * 9.0)
    parts = [paint(paint(displace(stump, 0.02, 5.0, 18), "Bark"), "Moss", lambda f: f.normal.z > 0.6)]
    log = tube([(0.5, 0.2, 0.3), (1.9, 0.6, 0.3), (3.2, 0.8, 0.22)], [0.3, 0.24, 0.12], segs=9)
    parts.append(paint(paint(displace(log, 0.02, 5.0, 19), "Bark"), "Moss", lambda f: f.normal.z > 0.55))
    for k, (x, y) in enumerate(((2.0, 0.65), (2.8, 0.75))):   # fallen boughs
        bough = blob((0.6, 0.4, 0.22), subdiv=2)
        move(bough, (x, y + 0.35, 0.3))
        parts.append(paint(paint(displace(bough, 0.05, 3.0, 20 + k), "Leaf"), "Moss", lambda f: f.normal.z > 0.6))
    make("Tree_Broken", parts, tint=kit.foliage)


def chest():
    kit.chest()   # the Highland chest's shape: the Tundra materials give it its look


def ground(flat=False):
    """A 12 x 12 m snowfield: soft swells and wind ripples; flat at its border so tiles join."""
    bm = bmesh_grid()
    for v in bm.verts:
        edge = min(1.0, (6.0 - max(abs(v.co.x), abs(v.co.y))) / 1.5)
        v.co.z = 0.0 if flat else edge * (0.09 * noise.noise(v.co * 0.35 + Vector((2, 5, 0))) + 0.012 * math.sin(v.co.x * 1.8 + v.co.y * 0.9))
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
        k = 0.9 + 0.03 * noise.noise(p * 0.25 + Vector((5, 1, 0))) + 0.015 * math.sin(p.x * 1.8 + p.y * 0.9)
        t = (k * 0.95, k * 0.97, min(1.0, k * 1.02))
        return tuple(0.92 + (c - 0.92) * edge for c in t)
    make("Ground_Tundra_Flat" if flat else "Ground_Tundra", parts, tint=tint)


def bmesh_grid():
    import bmesh
    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=24, y_segments=24, size=6.0)
    return bm


# NPCs face Blender -Y (Unity +Z), like the mages. Parts are authored in place; each part's pivot is its centre.

def npc_brute():
    """An ice golem: a frost-cracked stone torso with ice shards on its shoulders, a glacier-block head, fists of ice."""
    torso = blob((0.6, 0.45, 0.6), subdiv=3)
    move(torso, (0, 0, 0.8))
    displace(torso, 0.06, 2.4, 121)
    paint(torso, "Stone")
    paint(torso, "Moss", lambda f: snowy(f, 0.5))
    parts = [torso]
    for side in (-1, 1):
        leg = blob((0.2, 0.22, 0.3), subdiv=2)
        move(leg, (side * 0.28, 0, 0.25))
        parts.append(paint(displace(leg, 0.03, 4.0, 122 + side), "Stone"))
        for k in range(2):   # ice shards out of the shoulder
            sh = tube([(side * 0.45, 0.05 * k, 1.15), (side * (0.75 + 0.1 * k), 0.1 - 0.15 * k, 1.6 + 0.15 * k)], [0.1, 0.01], segs=6)
            parts.append(paint(sh, "Glow"))
    root_obj = make("Npc_Brute", parts)
    head = blob((0.26, 0.24, 0.24), subdiv=2)
    displace(head, 0.03, 4.0, 123)
    move(head, (0, -0.05, 1.45))
    make("Head", [paint(head, "Glow")] + kit.eyes((0, -0.28, 1.48), 0.1, 0.065), parent=root_obj, origin=(0, -0.05, 1.45))
    for side, name in ((-1, "Fist.L"), (1, "Fist.R")):
        fist = blob((0.24, 0.26, 0.24), subdiv=2)
        move(fist, (side * 0.72, -0.12, 0.45))
        make(name, [paint(displace(fist, 0.04, 3.5, 125 + side), "Glow")], parent=root_obj, origin=(side * 0.72, -0.12, 0.45))


def npc_seer():
    """A rime shaman: a hooded cloak of frozen hide, a floating ice crystal for a heart, two shards circling it."""
    cloak = tube([(0, 0, 0), (0, 0, 0.8), (0, 0, 1.55)], [0.48, 0.34, 0.18], segs=12)
    displace(cloak, 0.03, 3.0, 131)
    paint(cloak, "Metal")
    paint(cloak, "Moss", lambda f: f.normal.z > 0.3 or f.calc_center_median().z < 0.15)
    hood = blob((0.24, 0.24, 0.26), subdiv=2)
    move(hood, (0, 0.04, 1.62))
    root_obj = make("Npc_Seer", [cloak, paint(paint(hood, "Metal"), "Moss", lambda f: f.normal.z > 0.5)])
    heart = tube([(0, -0.4, 1.3), (0, -0.4, 1.75), (0, -0.4, 2.1)], [0.2, 0.17, 0.01], segs=6)
    under = tube([(0, -0.4, 1.31), (0, -0.4, 1.0)], [0.2, 0.01], segs=6)
    eye = move(paint(blob((0.06, 0.04, 0.05), subdiv=1), "Rune"), (0, -0.2, 1.62))
    make("Core", [paint(heart, "Glow"), paint(under, "Glow"), eye], parent=root_obj, origin=(0, -0.4, 1.5))
    for k, (x, z) in enumerate(((-0.6, 1.5), (0.58, 1.1))):
        sh = tube([(x, 0, z - 0.2), (x, 0, z), (x, 0, z + 0.25)], [0.01, 0.07, 0.01], segs=6)
        make(f"Shard.{'AB'[k]}", [paint(sh, "Glow")], parent=root_obj, origin=(x, 0, z))


def npc_ram():
    """A frost ram: a heavy woolly body of snow-white fleece, dark legs, great curled horns of blue ice."""
    body = blob((0.45, 0.65, 0.4), subdiv=3)
    move(body, (0, 0.05, 0.62))
    displace(body, 0.07, 3.5, 141)
    paint(body, "Moss")
    parts = [body]
    for k, (x, y) in enumerate(((-0.25, -0.35), (0.25, -0.35), (-0.25, 0.4), (0.25, 0.4))):
        leg = tube([(x, y, 0.4), (x, y, 0.15), (x, y, -0.03)], [0.09, 0.07, 0.06], segs=6)
        parts.append(paint(leg, "Bark"))
    root_obj = make("Npc_Ram", parts)
    head = (0, -0.62, 0.62)
    h = blob((0.2, 0.26, 0.2), subdiv=2)
    move(h, head)
    horns = [paint(displace(h, 0.01, 6.0, 147), "Bark")]
    for side in (-1, 1):
        pts = [(side * (0.15 + 0.28 * math.sin(t * 2.6)), -0.6 - 0.25 * math.sin(t * 1.8), 0.75 + 0.2 * math.cos(t * 2.6)) for t in (0, 0.25, 0.5, 0.75, 1.0)]
        horns.append(paint(tube(pts, [0.12, 0.11, 0.09, 0.07, 0.03], segs=7), "Glow"))
    make("Horn", horns + kit.eyes((0, -0.85, 0.67), 0.12, 0.05), parent=root_obj, origin=head)


# ---------------------------------------------------------------- the detail layer (T65, SPEC-v3 §9.1)

def snow_tone(height):
    """Snow on a piece whose foot is the ground's snow: make()'s darker foot divided out (as drift_tint), the tops a touch
    brighter and the steep sides a touch blue (the sky's light in the shade)."""
    def tint(p, n):
        shade = 0.62 + 0.38 * min(1.0, max(0.0, p.z) / height * 1.6 + 0.15)
        up = max(0.0, n.z)
        k = (0.93 + 0.07 * up) / shade
        return (k * (0.95 + 0.05 * up), k * (0.97 + 0.03 * up), k)
    return tint


def straw(height):
    """Dead grass in the vertices (Flora is white): dark at the root, pale straw at the tip."""
    def tint(p, n):
        t = max(0.0, min(1.0, p.z / height)) ** 1.2
        k = 1.0 + 0.1 * noise.noise(p * 5.0)
        return kit.lin(tuple(k * (r + (q - r) * t) for r, q in zip((0.34, 0.27, 0.18), (0.8, 0.7, 0.48))))
    return tint


def stalks(rng, at, count, height, spread=0.07):
    """A tuft of dead grass out of the snow: thin blades leaning out and downwind (+X)."""
    parts = []
    for k in range(count):
        a, r = rng.uniform(0, 2 * math.pi), spread * math.sqrt(rng.random())
        h = height * rng.uniform(0.6, 1.0)
        lean = Vector((math.cos(a) * 0.5 + 0.8, math.sin(a) * 0.5)).normalized()
        parts.append(paint(kit.blade((at[0] + math.cos(a) * r, at[1] + math.sin(a) * r, at[2]), h, rng.uniform(0.016, 0.024), lean,
                                     h * rng.uniform(0.2, 0.45), rng.uniform(0, math.pi)), "Flora"))
    return parts


def snow_pile(seed):
    """A low drift the wind has carved: A a sastrugi, its steep end facing into the wind (-X), its crests running downwind
    and thinning to a tail; B the snow trailing downwind of a stone. Dead grass pokes out of both and sways (Flora).
    Under 0.4 m: no collision (AC-V3); its foot is the ground's snow."""
    rng = random.Random(seed)
    a, b, height = (0.85, 0.42, 0.24) if seed % 2 == 0 else (0.65, 0.45, 0.2)
    stone_at = (-0.42, 0.02) if seed % 2 else None

    def rise(x, y):
        rim = 1.0 + 0.18 * noise.noise(Vector((x * 2.2, y * 2.2, seed)))
        r = ((x / a) ** 2 + (y / b) ** 2) * rim
        if r >= 1.0:
            return -0.03
        t = (x / a + 1.0) / 2.0                                         # 0 into the wind, 1 at the tail
        if stone_at:
            along = min(1.0, t / 0.35) ** 0.5 * (1.0 - 0.55 * t)        # highest just behind the stone
        else:
            along = min(1.0, t / 0.18) ** 0.45 * (1.0 - 0.7 * t)        # a steep face into the wind, then down to the tail
        crests = 0.78 + 0.3 * math.cos(y / b * 4.4 + x * 1.6) ** 2
        return height * (1.0 - r) ** 0.9 * along * crests * 1.55 - 0.03
    parts = [paint(displace(heightfield((2 * a + 0.2, 2 * b + 0.2), (18, 10), rise), 0.008, 4.0, seed), "Moss")]
    if stone_at:
        stone = blob((0.24, 0.2, 0.17), subdiv=3)
        move(stone, (stone_at[0], stone_at[1], 0.08), rot_z=0.4)
        for v in stone.verts:   # its buried half cut off: the piece stays under 0.4 m from its lowest point
            v.co.z = max(v.co.z, -0.03)
        parts.append(paint(paint(displace(stone, 0.035, 5.0, seed + 1), "Stone"), "Moss", lambda f: snowy(f, 0.7, 4.0)))
    for k, (x, y) in enumerate(((0.35 * a, 0.25 * b), (0.62 * a, -0.35 * b), (-0.1 * a, -0.6 * b))):
        parts += stalks(rng, (x, y, max(0.0, rise(x, y)) - 0.02), 5 + k, 0.2)
    make(f"SnowPile_{'AB'[seed % 2]}", parts, tints={"Moss": snow_tone(0.38), "Flora": straw(0.36)})


def frozen_shrub():
    """A dwarf willow the frost has caught: dark red-brown twigs fanning out of a snow cushion, rime white on their
    windward side (-X), a few rust leaves the winter left and beads of ice at the tips. Under 0.4 m: no collision
    (AC-V3); its twigs sway, stiffly (Flora)."""
    rng = random.Random(653)
    parts, leaves, beads = [], [], []
    for k in range(12):
        a = k / 12 * 2 * math.pi + rng.uniform(-0.2, 0.2)
        reach, h = rng.uniform(0.14, 0.3), rng.uniform(0.19, 0.31)
        d = Vector((math.cos(a), math.sin(a), 0.0))
        side = Vector((-d.y, d.x, 0.0))
        mid = d * reach * 0.45 + Vector((0.0, 0.0, h * 0.55))
        tip = d * reach + Vector((0.0, 0.0, h))
        parts.append(paint(tube([(0.0, 0.0, -0.02), tuple(mid), tuple(tip)], [0.016, 0.01, 0.0045], segs=4), "Flora"))
        fork = mid + d * 0.07 + side * rng.uniform(-0.07, 0.07) + Vector((0.0, 0.0, 0.08))
        parts.append(paint(tube([tuple(mid), tuple(fork)], [0.008, 0.003], segs=3), "Flora"))
        if k % 3 == 1:
            at = tip - d * 0.05 - Vector((0.0, 0.0, 0.02))
            leaf = blob((0.032, 0.016, 0.006), subdiv=1)
            move(leaf, tuple(at), rot_z=a + 0.7)
            parts.append(paint(leaf, "Flora"))
            leaves.append(at)
        bead = blob((0.015, 0.015, 0.018), subdiv=1)
        move(bead, tuple(tip))
        parts.append(paint(bead, "Flora"))
        beads.append(tip)
    cushion = heightfield((0.75, 0.65), (8, 7), lambda x, y: 0.11 * max(0.0, 1.0 - (x / 0.34) ** 2 - (y / 0.29) ** 2) ** 1.2 - 0.03)
    parts.append(paint(displace(cushion, 0.006, 6.0, 654), "Moss"))

    def colour(p, n):
        q, m = authored(p), authored(n)
        if any((q - b).length < 0.022 for b in beads):
            return kit.lin((0.78, 0.9, 1.0))     # ice
        if any((q - c).length < 0.04 for c in leaves):
            return kit.lin((0.66, 0.32, 0.14))   # rust
        rime = max(0.0, -m.x) * min(1.0, max(0.0, q.z - 0.06) / 0.12) * (0.6 + 0.4 * noise.noise(q * 14.0))
        return kit.lin(tuple(c + (w - c) * min(1.0, rime) for c, w in zip((0.3, 0.13, 0.09), (0.86, 0.92, 0.98))))
    make("FrozenShrub", parts, tints={"Flora": colour, "Moss": snow_tone(0.36)})


def shard(at, height, radius, tilt, seed):
    """A small ice crystal: a hexagonal prism to a point (crystal()'s, with a tip in proportion)."""
    bm = tube([(0, 0, -0.03), (0, 0, height * 0.72), (0, 0, height)], [radius, radius * 0.92, radius * 0.12], segs=6)
    displace(bm, 0.003, 9.0, seed)
    move(bm, (0, 0, 0), rot_x=tilt[0], rot_y=tilt[1])
    return paint(move(bm, at), "Glow")


def crystal_cluster():
    """A small knot of ice crystals pushing out of a snow tuft by a stone, lit from within (Glow): a cold light low in the
    snow. Under 0.4 m: no collision (AC-V3)."""
    rng = random.Random(655)
    parts = [shard((x, y, 0.0), h, r, (-y * 2.6 + rng.uniform(-0.08, 0.08), x * 2.6 + rng.uniform(-0.08, 0.08)), 656 + k)
             for k, (x, y, h, r) in enumerate(((0.0, 0.0, 0.3, 0.05), (0.11, 0.05, 0.21, 0.038), (-0.08, 0.08, 0.17, 0.034),
                                               (0.05, -0.1, 0.14, 0.03), (-0.11, -0.05, 0.11, 0.026), (0.15, -0.07, 0.09, 0.022)))]
    tuft = heightfield((0.6, 0.52), (8, 7), lambda x, y: 0.08 * max(0.0, 1.0 - (x / 0.27) ** 2 - (y / 0.23) ** 2) ** 1.2 - 0.03)
    parts.append(paint(displace(tuft, 0.005, 7.0, 662), "Moss"))
    stone = blob((0.1, 0.08, 0.07), subdiv=2)
    move(stone, (-0.2, 0.12, 0.03), rot_z=0.5)
    parts.append(paint(paint(displace(stone, 0.015, 8.0, 663), "Stone"), "Moss", lambda f: snowy(f, 0.6, 5.0)))
    make("CrystalCluster", parts, tints={"Moss": snow_tone(0.33)})


def icicle_rock():
    """A weathered boulder leaning out over the camera side (+Y), its foot undercut there; icicles hang from the faces of
    the overhang that look down (Glow); snow on its top and banked at its foot: mid decor."""
    rng = random.Random(657)
    rock = blob((0.78, 0.62, 0.74), subdiv=4)
    move(rock, (0.0, -0.05, 0.62))
    for v in rock.verts:
        z = v.co.z
        lean = 0.42 * min(1.0, max(0.0, (z - 0.55) / 0.6)) ** 1.5                     # the top leans out
        cut = 0.18 * min(1.0, max(0.0, (0.75 - z) / 0.4)) * max(0.0, v.co.y) / 0.6   # the foot undercut below it
        v.co.y += lean * (0.4 + 0.6 * max(0.0, v.co.y + 0.6) / 1.2) - cut
        v.co.x += 0.12 * math.sin(z * 2.2)
    displace(rock, 0.16, 0.9, 657)
    displace(rock, 0.05, 2.6, 658)
    displace(rock, 0.015, 7.0, 659)
    paint(rock, "Stone")
    paint(rock, "Moss", lambda f: snowy(f, 0.8))
    rock.normal_update()
    under = sorted((f for f in rock.faces if f.normal.z < -0.3 and f.calc_center_median().y > 0.15 and f.calc_center_median().z > 0.45),
                   key=lambda f: f.calc_center_median().x)
    assert len(under) >= 7, "the overhang has faces to hang icicles from"
    parts = [rock]
    for f in under[::len(under) // 7][:7]:   # rooted a little inside the rock, the longest where the overhang is deepest
        c = f.calc_center_median() - f.normal * 0.02
        length = rng.uniform(0.16, 0.3) + 0.25 * max(0.0, c.y - 0.2)
        parts.append(paint(tube([tuple(c), (c.x + 0.008, c.y + 0.01, c.z - length * 0.55), (c.x + 0.012, c.y + 0.014, c.z - length)],
                                [0.03 + 0.04 * length, 0.016 + 0.02 * length, 0.003], segs=5), "Glow"))
    bank = heightfield((2.3, 1.9), (12, 10), lambda x, y: 0.24 * max(0.0, 1.0 - (x / 1.05) ** 2 - (y / 0.86) ** 2) ** 1.2 - 0.03)
    parts.append(paint(displace(bank, 0.02, 2.5, 672), "Moss"))
    make("IcicleRock", parts, tints={"Moss": snow_tone(1.5)})



def ruined_tent():
    """A herder's hide tent left to the snow: poles leaning together and bound at the top, the hide gone from the side
    facing the camera (+Y) so the frame and a cold hearth show, its hem torn, snow on the hide and drifted at the windward
    foot; one pole snapped, the rest of it lying beside the tent: mid decor."""
    rng = random.Random(659)
    H, R = 2.45, 1.15                     # where the poles cross; their spread on the ground
    apex = Vector((0.0, 0.0, H))
    parts = []
    for k in range(6):
        a = k / 6 * 2 * math.pi + math.pi / 12
        foot = Vector((math.cos(a) * R, math.sin(a) * R, -0.05))
        d = (apex - foot).normalized()
        if k == 1:   # snapped at a man's knee, in the open side
            parts.append(paint(displace(tube([tuple(foot), tuple(foot + d * 0.75)], [0.05, 0.046], segs=6), 0.005, 9.0, 660), "Wood"))
            parts.append(paint(displace(closed(tube([(0.55, 1.45, 0.05), (-1.05, 1.6, 0.06)], [0.046, 0.036], segs=6)), 0.005, 9.0, 661), "Wood"))
            continue
        top = apex + d * 0.38 + Vector((rng.uniform(-0.04, 0.04), rng.uniform(-0.04, 0.04), 0.0))
        parts.append(paint(displace(tube([tuple(foot), tuple(foot.lerp(apex, 0.5)), tuple(top)], [0.05, 0.045, 0.034], segs=6), 0.005, 9.0, 662 + k), "Wood"))
    binding = blob((0.11, 0.11, 0.09), subdiv=1)
    move(binding, tuple(apex))
    parts.append(paint(binding, "Bark"))

    hide = bmesh.new()   # a cone round the back (150..395 degrees; the camera side, 90, is open), torn at its hem, a rip
    rows, cols = 7, 16
    grid = []
    for i in range(rows):
        s = i / (rows - 1)
        z = 0.12 + s * (H - 0.45)
        row = []
        for j in range(cols):
            a = math.radians(150 + 245 * j / (cols - 1)) + 0.12 * noise.noise(Vector((i * 0.7, j * 0.3, 5.0))) * (1 - s)
            r = (R * (1.0 - z / H) + 0.04) * (1.0 - 0.07 * abs(math.sin(3 * (a - math.pi / 12))))   # sagging between the poles
            zz = z + (0.12 * (noise.noise(Vector((j * 0.8, 3.0, 1.0))) + 0.5) if i == 0 else 0.0)
            row.append(hide.verts.new((math.cos(a) * r, math.sin(a) * r, zz)))
        grid.append(row)
    for i in range(rows - 1):
        for j in range(cols - 1):
            if (i, j) not in ((2, 9), (3, 9), (2, 10)):
                hide.faces.new((grid[i][j], grid[i][j + 1], grid[i + 1][j + 1], grid[i + 1][j]))
    bmesh.ops.recalc_face_normals(hide, faces=hide.faces[:])
    bmesh.ops.solidify(hide, geom=hide.faces[:], thickness=0.025)
    paint(hide, "Canvas")
    paint(hide, "Moss", lambda f: f.normal.z > 0.36 and noise.noise(f.calc_center_median() * 2.2 + Vector((1.0, 7.0, 0.0))) > -0.05)
    parts.append(hide)

    for k in range(7):   # the hearth: a ring of stones inside, charred logs
        a = k / 7 * 2 * math.pi + rng.uniform(-0.2, 0.2)
        st = blob((rng.uniform(0.07, 0.1), rng.uniform(0.06, 0.08), 0.06), subdiv=1)
        move(st, (math.cos(a) * 0.32, 0.15 + math.sin(a) * 0.32, 0.03), rot_z=a)
        parts.append(paint(displace(st, 0.01, 8.0, 680 + k), "Stone"))
    for a, b in (((-0.2, 0.05, 0.06), (0.18, 0.28, 0.1)), ((0.15, 0.0, 0.06), (-0.12, 0.3, 0.09)), ((0.0, 0.38, 0.05), (0.05, -0.05, 0.08))):
        parts.append(paint(closed(tube([a, b], [0.035, 0.03], segs=5)), "Bark"))

    def drift(x, y):
        d = math.hypot(x, y)
        ring = 0.13 * math.exp(-((d - R) / 0.3) ** 2)
        windward = 0.32 * max(0.0, 1.0 - ((x + 0.95) / 0.62) ** 2 - (y / 1.2) ** 2) ** 1.2
        return max(ring, windward) - 0.03 if d < 1.65 else -0.03
    parts.append(paint(displace(heightfield((3.4, 3.4), (14, 14), drift), 0.015, 3.0, 690), "Moss"))

    def hide_tone(p, n):   # tanned hide, patched, sooty toward the smoke hole
        q = authored(p)
        k = 0.9 + 0.12 * noise.noise(Vector((math.atan2(q.y, q.x) * 1.7, q.z * 0.8, 2.0))) - 0.25 * max(0.0, q.z - 1.7) / 0.6
        return tuple(k * c for c in kit.lin((0.86, 0.78, 0.66)))
    make("RuinedTent", parts, tints={"Canvas": hide_tone, "Bark": lambda p, n: (0.45, 0.45, 0.45), "Moss": snow_tone(2.8)})


def rune_pole():
    """A carved post of the old herders: three bands of ice-blue runes on the camera side (+Y), a ram's skull with curled
    horns on top, strips of red cloth and bone charms from a crossbar, a cairn at its foot, snow on what faces up:
    mid decor."""
    rng = random.Random(664)
    n = 14
    post = tube([(0.012 * math.sin(i * 0.7), 0.0, -0.05 + 2.5 * i / (n - 1)) for i in range(n)], [0.16 - 0.035 * i / (n - 1) for i in range(n)], segs=8)
    displace(post, 0.006, 8.0, 664)
    paint(post, "Wood")
    paint(post, "Moss", lambda f: f.normal.z > 0.6)
    carve(post, lambda f: f.calc_center_median().y > 0.07 and any(z0 < f.calc_center_median().z < z0 + 0.36 for z0 in (0.62, 1.18, 1.74)), depth=0.018)
    parts = [post]
    skull_at = Vector((0.0, 0.05, 2.6))
    skull = blob((0.13, 0.17, 0.11), subdiv=2)
    for v in skull.verts:   # a long snout toward the camera side
        if v.co.y > 0:
            v.co.x *= 1.0 - 0.45 * v.co.y / 0.17
            v.co.z *= 1.0 - 0.3 * v.co.y / 0.17
    move(skull, tuple(skull_at))
    parts.append(paint(paint(displace(skull, 0.006, 9.0, 665), "Canvas"), "Moss", lambda f: f.normal.z > 0.75))
    for side in (-1, 1):
        sock = blob((0.03, 0.02, 0.025), subdiv=1)
        move(sock, tuple(skull_at + Vector((side * 0.065, 0.1, 0.035))))
        parts.append(paint(sock, "Bark"))
        pts = [tuple(skull_at + Vector((side * (0.08 + 0.2 * math.sin(2.6 * t)), -0.05 - 0.2 * math.sin(1.8 * t), 0.08 + 0.15 * math.cos(2.6 * t))))
               for t in (0.0, 0.25, 0.5, 0.75, 1.0)]
        parts.append(paint(tube(pts, [0.05, 0.045, 0.036, 0.026, 0.01], segs=7), "Canvas"))
    bar = closed(tube([(-0.44, -0.02, 2.12), (0.0, -0.02, 2.14), (0.44, -0.02, 2.1)], [0.035, 0.037, 0.033], segs=6))
    parts.append(paint(paint(displace(bar, 0.004, 9.0, 666), "Wood"), "Moss", lambda f: f.normal.z > 0.7))
    for k, x in enumerate((-0.32, 0.3)):   # red strips, hanging still in the cold
        strip = grid_box((0.11, 0.012, 0.6), cuts=2, rounding=0.005)
        for v in strip.verts:
            t = (0.3 - v.co.z) / 0.6
            v.co.y += 0.03 * math.sin(v.co.z * 9.0 + k) * t
        move(strip, (x, 0.02, 2.1 - 0.32))
        parts.append(paint(strip, "Cloth"))
    for x, drop in ((-0.13, 0.18), (0.04, 0.26), (0.17, 0.15)):   # bone charms on thongs
        parts.append(paint(tube([(x, 0.0, 2.09), (x, 0.0, 2.09 - drop)], [0.005, 0.005], segs=3), "Bark"))
        charm = blob((0.025, 0.018, 0.04), subdiv=1)
        move(charm, (x, 0.0, 2.07 - drop))
        parts.append(paint(charm, "Canvas"))
    for k in range(6):   # the cairn
        a = k / 6 * 2 * math.pi + rng.uniform(-0.3, 0.3)
        r = (rng.uniform(0.13, 0.2), rng.uniform(0.11, 0.16), rng.uniform(0.09, 0.14))
        st = blob(r, subdiv=2)
        move(st, (math.cos(a) * 0.28, math.sin(a) * 0.28, r[2] * 0.55), rot_z=a)
        parts.append(paint(paint(displace(st, 0.02, 6.0, 667 + k), "Stone"), "Moss", lambda f: snowy(f, 0.7, 3.0)))

    def bone(p, n):   # the skull and the charms bone-white, the horns darker toward their tips
        q = authored(p)
        tipward = min(1.0, (q - skull_at).length / 0.3)
        return kit.lin(tuple(c + (h - c) * tipward for c, h in zip((0.96, 0.94, 0.88), (0.62, 0.55, 0.46))))
    make("RunePole", parts, tints={"Canvas": bone, "Moss": snow_tone(2.8)})


def log_pile():
    """Firewood stacked for a winter that did not end: logs in a pyramid between stakes, their pale cut ends toward the
    camera (+Y), snow on top; beside it a chopping stump with the axe left in it: mid decor."""
    rng = random.Random(673)
    parts = []
    for row, (count, z) in enumerate(((4, 0.15), (3, 0.41), (2, 0.66), (1, 0.9))):
        for j in range(count):
            x = (j - (count - 1) / 2) * 0.27 + rng.uniform(-0.02, 0.02)
            r = rng.uniform(0.12, 0.145)
            y0, y1 = -0.6 + rng.uniform(-0.07, 0.07), 0.6 + rng.uniform(-0.07, 0.07)
            log = closed(tube([(x, y0, z), (x + rng.uniform(-0.02, 0.02), 0.0, z), (x, y1, z)], [r, r * 0.97, r * 0.95], segs=8))
            displace(log, 0.006, 6.0, 674 + row * 10 + j)
            paint(log, "Bark")
            paint(log, "Wood", lambda f: abs(f.normal.y) > 0.85)
            paint(log, "Moss", lambda f: f.normal.z > 0.62 and noise.noise(f.calc_center_median() * 3.0) > -0.2)
            parts.append(log)
    for x, y in ((-0.64, -0.42), (-0.64, 0.42), (0.64, -0.42), (0.64, 0.42)):   # the stakes, leaning out
        out = 0.07 if x > 0 else -0.07
        parts.append(paint(tube([(x, y, -0.05), (x + out, y, 1.02)], [0.045, 0.038], segs=6), "Wood"))
    stump = closed(tube([(1.15, 0.35, -0.04), (1.15, 0.35, 0.42)], [0.27, 0.24], segs=10))
    displace(stump, 0.01, 6.0, 690)
    paint(stump, "Bark")
    paint(stump, "Wood", lambda f: f.normal.z > 0.85)
    parts.append(stump)
    parts.append(paint(tube([(1.09, 0.29, 0.44), (0.93, 0.13, 0.98)], [0.022, 0.02], segs=5), "Wood"))   # the axe: its haft
    head = grid_box((0.2, 0.035, 0.11), cuts=1, rounding=0.012)
    for v in head.verts:   # a wedge: broad at the edge, buried in the stump
        v.co.z *= 1.0 + 0.6 * max(0.0, -v.co.x) / 0.1
    move(head, (1.13, 0.31, 0.47), rot_z=0.7, rot_y=0.5)
    parts.append(paint(head, "Metal"))
    bank = heightfield((2.9, 2.0), (13, 9), lambda x, y: 0.24 * max(0.0, 1.0 - ((x - 0.2) / 1.35) ** 2 - (y / 0.92) ** 2) ** 1.2 - 0.03)
    parts.append(paint(displace(bank, 0.015, 3.0, 691), "Moss"))
    make("LogPile", parts, tints={"Moss": snow_tone(1.1)})


def glacier(seed, length, depth, height):
    """A tongue of old glacier ice for the walkable area's edge (T66 lays them along it): a ragged ridge of seracs, blue
    ice narrowing to broken crowns, lower toward its ends, chunks fallen at its foot, snow on the tops and drifted round
    it, a moraine stone or two. The ice is the clear ice (Ice, EG/Surface): frosted near the weathered tops, deeper blue
    low down (the vertex alpha)."""
    rng = random.Random(seed)
    parts = []
    widths = [rng.uniform(0.7, 1.3) for _ in range(5)]
    x = -length / 2
    for k, w in enumerate(widths):
        w *= length / sum(widths)
        t = (x + w / 2) / (length / 2)
        h = height * (1.0 - 0.5 * t * t) * rng.uniform(0.72, 1.0)
        d = depth * rng.uniform(0.62, 0.95) * (1.0 - 0.25 * t * t)
        block = grid_box((w * 1.12, d, h), cuts=4, rounding=0.3)
        for v in block.verts:
            up = (v.co.z + h / 2) / h
            v.co.y *= 1.0 - 0.45 * up        # a serac narrows toward its top
            v.co.x *= 1.0 - 0.25 * up
            v.co.z += 0.35 * up * up * noise.noise(Vector((v.co.x * 1.8, v.co.y * 1.8, seed + k)))   # its broken crown
        move(block, (x + w / 2, rng.uniform(-0.35, 0.35), h / 2 - 0.15), rot_z=rng.uniform(-0.25, 0.25), rot_x=rng.uniform(-0.12, 0.12),
             rot_y=rng.uniform(-0.12, 0.12))
        displace(block, 0.14, 0.8, seed * 10 + k)
        displace(block, 0.045, 2.4, seed * 10 + k + 5)
        paint(block, "Ice")
        paint(block, "Moss", lambda f: f.normal.z > 0.72 or (f.normal.z > 0.55 and noise.noise(f.calc_center_median() * 1.8) > 0.15))
        parts.append(block)
        x += w
    for k in range(3):   # seracs fallen at its foot
        chunk = grid_box((rng.uniform(0.5, 0.8), rng.uniform(0.45, 0.7), rng.uniform(0.35, 0.55)), cuts=2, rounding=0.12)
        move(chunk, (rng.uniform(-0.35, 0.35) * length, (1 if k % 2 else -1) * (depth / 2 + rng.uniform(0.05, 0.35)), 0.12),
             rot_z=rng.uniform(0, 3), rot_x=rng.uniform(-0.3, 0.3), rot_y=rng.uniform(-0.3, 0.3))
        displace(chunk, 0.05, 2.0, seed + 20 + k)
        paint(chunk, "Ice")
        paint(chunk, "Moss", lambda f: f.normal.z > 0.6)
        parts.append(chunk)

    def drift(x, y):   # a soft bank round the ridge, its edge wandering, thinning at the ends
        along = max(0.0, 1.0 - (abs(x) / (length / 2 + 0.4)) ** 2.5)
        reach = depth / 2 + 0.55 + 0.3 * noise.noise(Vector((x * 0.7, 3.0, seed)))
        return 0.5 * along * max(0.0, 1.0 - (y / reach) ** 2) ** 1.3 - 0.03
    parts.append(paint(displace(heightfield((length + 1.0, depth + 1.9), (16, 8), drift), 0.015, 1.8, seed + 3), "Moss"))
    for k in range(2):   # moraine
        st = blob((rng.uniform(0.2, 0.32), rng.uniform(0.18, 0.26), rng.uniform(0.14, 0.2)), subdiv=2)
        move(st, (rng.uniform(-0.4, 0.4) * length, (1 if k % 2 else -1) * (depth / 2 + rng.uniform(0.2, 0.5)), 0.08), rot_z=rng.uniform(0, 3))
        parts.append(paint(paint(displace(st, 0.04, 4.0, seed + 10 + k), "Stone"), "Moss", lambda f: snowy(f, 0.6, 3.0)))

    def ice(p, n):   # glacier blue (less red than the pond's ice); paler near the weathered tops, deeper low down, in bands
        up = max(0.0, min(1.0, p.z / height))
        clear = 0.72 - 0.42 * up + 0.12 * noise.noise(p * 0.8) + 0.06 * math.sin(p.z * 7.0)
        return (0.85, 1.05, 1.2, max(0.15, min(0.95, clear)))
    make(f"Glacier_{'AB'[seed % 2]}", parts, tints={"Ice": ice, "Moss": snow_tone(height)})


DETAIL = [lambda: snow_pile(650), lambda: snow_pile(651), frozen_shrub, crystal_cluster, icicle_rock, ruined_tent, rune_pole, log_pile,
          lambda: glacier(694, 7.0, 3.4, 3.2), lambda: glacier(695, 6.2, 3.8, 3.9)]


PIECES = [lambda: frost_stone(0, 3.6, 1.2, 0.85), lambda: frost_stone(1, 5.2, 1.4, 0.95), lambda: frost_stone(2, 2.6, 1.7, 1.1),
          lambda: ruin_wall(4), lambda: crystals(0), lambda: crystals(1), frozen_pond, snow_drift,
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

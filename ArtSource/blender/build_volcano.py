"""Builds the Volcano kit (SPEC-v2 §6.2, biome 5) and exports one FBX per piece for Unity.

    blender --background --factory-startup --python ArtSource/blender/build_volcano.py [-- Piece ...]
    (after `--`, only those pieces are exported: the rest stay as they are)

Output: ElementGuardians/Assets/_Project/Art/Biomes/Volcano/<Piece>.fbx
Basalt columns, lava cracks, ash; ember-orange runes. Same conventions and helpers as build_highland.py (pivot at the base
centre, camera side authored at +Y, bevel + displace everywhere for AC-V9). The Moss slot is ash here; Glow is the lava's
light; Lava (T67) is the moving lava, EG/Surface's lava side, how molten in the vertex alpha; Obsidian is black glass.
EG.EditorTools.BiomeImport maps the slots to M_Volcano_* materials.
"""
import math
import os
import random
import sys

import bmesh

sys.path.insert(0, os.path.dirname(__file__))
import build_highland as kit   # noqa: E402  (the geometry helpers, make() and export())
from build_highland import authored, blob, carve, closed, displace, grid_box, heightfield, make, move, paint, sit, tube   # noqa: E402
from mathutils import Vector, noise   # noqa: E402

import bpy   # noqa: E402

kit.OUT = os.path.join(kit.REPO, "ElementGuardians", "Assets", "_Project", "Art", "Biomes", "Volcano")
kit.MATS.append("Glow")
kit.M["Glow"] = len(kit.MATS) - 1
kit.MATS.append("Canvas")     # T67: bones, sulfur (the market's canvas slot, tinted in the vertices)
kit.M["Canvas"] = len(kit.MATS) - 1
kit.MATS.append("Lava")       # T67: the moving lava (EG/Surface): how molten it is in the vertex alpha
kit.M["Lava"] = len(kit.MATS) - 1
kit.MATS.append("Obsidian")   # T67: black volcanic glass
kit.M["Obsidian"] = len(kit.MATS) - 1
kit.PREVIEW.update({"Canvas": (0.85, 0.8, 0.68), "Lava": (1.0, 0.42, 0.1), "Obsidian": (0.06, 0.05, 0.07)})
kit.PREVIEW.update({"Stone": (0.24, 0.23, 0.24), "Moss": (0.5, 0.48, 0.47), "Rune": (1.0, 0.5, 0.15), "Bark": (0.12, 0.1, 0.09),
                    "Leaf": (0.3, 0.2, 0.15), "Wood": (0.3, 0.2, 0.14), "Metal": (0.35, 0.33, 0.32), "Glow": (1.0, 0.45, 0.12)})


def ashy(f, cover=0.5, scale=1.6):
    """Ash settles on the tops in noisy patches."""
    c = f.calc_center_median()
    return f.normal.z > 0.5 and noise.noise(c * scale + Vector((4.0, 1.0, 7.0))) > 0.4 - 1.2 * cover


# ---------------------------------------------------------------- kit pieces

def column(at, height, radius, seed, tilt=(0.0, 0.0)):
    """One basalt column: a hexagonal prism (a facet toward the camera), its top cracked off at a slant."""
    rings = 8
    bm = tube([(0, 0, height * k / rings - 0.05) for k in range(rings + 1)], [radius] * (rings + 1), segs=6)
    rng = random.Random(seed)
    slant, dip = rng.uniform(-0.25, 0.25), rng.uniform(-0.2, 0.2)
    for v in bm.verts:   # the crown breaks off at a slant
        if v.co.z > height * 0.9:
            v.co.z += slant * v.co.x + dip * v.co.y
    displace(bm, 0.035, 3.0, seed)
    move(bm, (0, 0, 0), rot_x=tilt[0], rot_y=tilt[1])
    move(bm, at)
    paint(bm, "Stone")
    return paint(bm, "Moss", lambda f: ashy(f, 0.6))


def basalt(seed, heights, spread):
    """A cluster of basalt columns; the tallest carries an ember rune down its camera facet, lava glows at the foot."""
    rng = random.Random(seed)
    parts = []
    for k, h in enumerate(heights):
        a = k / len(heights) * math.pi * 2 + rng.uniform(-0.3, 0.3)
        r = 0.0 if k == 0 else spread * rng.uniform(0.7, 1.0)
        radius = 0.42 if k == 0 else rng.uniform(0.3, 0.38)
        at = (0, 0.35, 0) if k == 0 else (math.cos(a) * r, math.sin(a) * r - 0.25, 0)   # the rune column stands in front
        col = column(at, h, radius, seed * 10 + k, (rng.uniform(-0.05, 0.05), rng.uniform(-0.06, 0.06)))
        if k == 0:
            carve(col, lambda f, h=h: f.normal.y > 0.8 and h * 0.25 < f.calc_center_median().z < h * 0.75, depth=0.04)
        parts.append(col)
    for k in range(2):   # lava pooled in the joints at the foot, mostly under the columns
        a = rng.uniform(0, math.pi * 2)
        pool = blob((rng.uniform(0.45, 0.6), rng.uniform(0.3, 0.4), 0.03), subdiv=2)
        move(pool, (math.cos(a) * spread * 0.6, math.sin(a) * spread * 0.6, 0.0), rot_z=a)
        parts.append(paint(displace(pool, 0.02, 3.0, seed * 7 + k), "Glow"))
    make(f"Basalt_{'ABC'[seed % 3]}", parts)


def ruin_wall(seed):
    """An old wall of basalt blocks, a lava seam glowing in one joint, ash along its crown."""
    rng = random.Random(seed)
    parts = []
    x = -2.1
    for i, top in enumerate((2.2, 1.7, 1.25)):
        w = rng.uniform(1.25, 1.5)
        z = 0.0
        while z < top:
            h = min(rng.uniform(0.55, 0.75), top - z + 0.2)
            bm = grid_box((w * rng.uniform(0.88, 1.0), 0.75 * rng.uniform(0.88, 1.0), h), cuts=6, rounding=0.12)
            move(bm, (x + w / 2 + rng.uniform(-0.05, 0.05), rng.uniform(-0.06, 0.06), z + h / 2),
                 rot_z=rng.uniform(-0.1, 0.1), rot_x=rng.uniform(-0.05, 0.05), rot_y=rng.uniform(-0.07, 0.07))
            displace(bm, 0.07, 1.9, seed + i * 10 + int(z * 10))
            displace(bm, 0.02, 5.0, seed + i * 20 + int(z * 10))
            paint(bm, "Stone")
            if z + h >= top - 0.05:
                paint(bm, "Moss", lambda f: ashy(f, 0.15))
            parts.append(bm)
            z += h * 0.95
        x += w - 0.04
    carve(parts[1], lambda f: f.normal.y > 0.7, depth=0.03)
    seam = tube([(-0.75, 0.4, 0.1), (-0.72, 0.42, 0.7), (-0.8, 0.42, 1.3)], [0.06, 0.05, 0.03], segs=5)
    parts.append(paint(seam, "Glow"))
    make("RuinWall", parts)


def lava_crack():
    """A field of cooled crust split by glowing lava, for beyond the walkable edge. T67: the lava is the moving lava (Lava),
    molten in the middle, crusting over toward the rim."""
    lava = blob((2.8, 2.0, 0.06), subdiv=4)
    for v in lava.verts:
        v.co.z = max(v.co.z, -0.02) * 0.5
    parts = [paint(displace(lava, 0.01, 1.0, 40), "Lava")]
    rng = random.Random(41)
    for k in range(9):   # crust plates, gaps between them showing the lava
        a = k / 9 * math.pi * 2 + rng.uniform(-0.2, 0.2)
        r = rng.uniform(0.5, 1.7) if k else 0.0
        plate = blob((rng.uniform(0.55, 0.8), rng.uniform(0.45, 0.65), 0.12), subdiv=2)
        move(plate, (math.cos(a) * r * 1.3, math.sin(a) * r, 0.06), rot_z=rng.uniform(0, 3.14))
        paint(displace(plate, 0.04, 3.0, 42 + k), "Stone")
        parts.append(paint(plate, "Moss", lambda f: ashy(f, 0.4, 3.0)))
    loop = [(math.cos(a) * 2.9, math.sin(a) * 2.1, 0.04) for a in [k / 32 * math.pi * 2 for k in range(33)]]
    rim = tube(loop, [0.3 + 0.08 * math.sin(k * 1.3) for k in range(33)], segs=6)
    for v in rim.verts:
        v.co.z = max(0.0, v.co.z) * 0.6
    parts.append(paint(displace(rim, 0.05, 2.0, 50), "Stone"))
    make("LavaCrack", parts, tints={"Lava": heat(0.7, toward=(0.0, 0.0), reach=2.6, rise=0.35)})


def vent():
    """A fumarole: a squat cone of basalt and ash, its throat glowing."""
    cone = tube([(0, 0, -0.05), (0, 0, 0.6), (0, 0, 1.25), (0, 0, 1.45)], [1.5, 1.0, 0.55, 0.45], segs=14)
    displace(cone, 0.08, 1.6, 60)
    paint(cone, "Stone")
    paint(cone, "Moss", lambda f: ashy(f, 0.55))
    throat = blob((0.42, 0.42, 0.12), subdiv=2)
    move(throat, (0, 0, 1.42))
    parts = [cone, paint(throat, "Glow")]
    for k in range(3):   # glowing runnels down the camera side
        x = (k - 1) * 0.35
        run = tube([(x * 0.6, 0.5, 1.35), (x, 0.9, 0.7), (x * 1.3, 1.35, 0.08)], [0.06, 0.05, 0.03], segs=5)
        parts.append(paint(run, "Glow"))
    make("Vent", parts)


def ash_mound():
    """A peaked heap of grey ash and cinders for beyond the walkable edge, basalt blocks half buried in it."""
    bm = tube([(0, 0, -0.05), (0, 0, 0.25), (0, 0, 0.55), (0.05, 0, 0.9), (0.1, 0, 1.25), (0.14, 0, 1.55), (0.15, 0, 1.75)],
              [2.6, 2.25, 1.8, 1.3, 0.8, 0.4, 0.08], segs=28)
    displace(bm, 0.14, 1.3, 70)
    displace(bm, 0.04, 4.0, 73)
    paint(bm, "Moss")
    parts = [bm]
    rng = random.Random(72)
    for k in range(4):
        a = k / 4 * math.pi * 2 + 0.5
        block = grid_box((0.8, 0.6, 0.7), cuts=3, rounding=0.12)
        move(block, (math.cos(a) * 1.7, math.sin(a) * 1.4, 0.3), rot_z=rng.uniform(0, 3), rot_y=rng.uniform(-0.4, 0.4))
        parts.append(paint(displace(block, 0.05, 3.0, 71 + k), "Stone"))
    for k in range(12):   # cinders strewn down its flanks
        a = rng.uniform(0, math.pi * 2); r = rng.uniform(0.6, 2.2)
        cinder = blob((0.12, 0.1, 0.08), subdiv=1)
        move(cinder, (math.cos(a) * r, math.sin(a) * r, max(0.05, 1.5 - r * 0.7)))
        parts.append(paint(cinder, "Stone"))
    make("AshMound", parts)


def boulder(seed, radii, rune=True):
    bm = blob(radii, subdiv=3)
    move(bm, (0, 0, radii[2] * 0.85))
    displace(bm, 0.11 * max(radii), 1.5, seed)
    displace(bm, 0.03, 4.5, seed + 1)
    paint(bm, "Stone")
    if rune:   # an ember crack down the camera side: this one can be broken
        carve(bm, lambda f: f.normal.y > 0.35 and abs(f.calc_center_median().x - 0.15 * math.sin(f.calc_center_median().z * 5)) < 0.09, depth=0.05)
    return sit(bm)


def rock():
    make("Rock", [boulder(25, (0.8, 0.72, 0.62))])


def rock_broken():
    rng = random.Random(26)
    parts = []
    for k in range(6):
        a = k / 6 * math.pi * 2 + rng.uniform(-0.3, 0.3)
        r = rng.uniform(0.35, 0.8)
        frag = boulder(260 + k, (rng.uniform(0.2, 0.34), rng.uniform(0.18, 0.3), rng.uniform(0.14, 0.22)), rune=k % 3 == 0)
        move(frag, (math.cos(a) * r, math.sin(a) * r, 0), rot_z=rng.uniform(0, 6.28))
        parts.append(frag)
    make("Rock_Broken", parts)


def charred(bm, seed):
    """Charred bark split by ember cracks."""
    paint(bm, "Bark")
    return paint(bm, "Glow", lambda f: noise.noise(f.calc_center_median() * 4.0 + Vector((seed, 2.0, 1.0))) > 0.55)


def tree():
    """A dead tree burnt black, ember cracks in its bark, bare crooked limbs (0.45 m trunk at the base)."""
    trunk = tube([(0, 0, -0.05), (0.08, 0, 1.2), (-0.05, 0.05, 2.4), (0.1, 0, 3.3)], [0.44, 0.32, 0.2, 0.06], segs=10)
    parts = [charred(displace(trunk, 0.03, 4.0, 27), 1.0)]
    rng = random.Random(28)
    for k in range(4):   # bare limbs
        a = k / 4 * math.pi * 2 + rng.uniform(-0.4, 0.4)
        z = 1.5 + 0.45 * k
        l = 1.3 - 0.2 * k
        limb = tube([(0, 0, z), (math.cos(a) * l * 0.5, math.sin(a) * l * 0.5, z + 0.35), (math.cos(a + 0.3) * l, math.sin(a + 0.3) * l, z + 0.9)],
                    [0.12, 0.08, 0.02], segs=6)
        parts.append(charred(displace(limb, 0.02, 5.0, 29 + k), 2.0 + k))
    make("Tree", parts)


def tree_broken():
    stump = tube([(0, 0, -0.05), (0.02, 0, 0.5), (0.02, 0, 0.75)], [0.45, 0.38, 0.35], segs=10)
    for v in stump.verts:
        if v.co.z > 0.55:
            v.co.z += 0.18 * noise.noise(v.co * 9.0)
    parts = [charred(displace(stump, 0.02, 5.0, 30), 3.0)]
    log = tube([(0.5, 0.2, 0.28), (1.8, 0.55, 0.28), (3.0, 0.7, 0.2)], [0.28, 0.22, 0.1], segs=9)
    parts.append(charred(displace(log, 0.02, 5.0, 31), 4.0))
    ash = blob((0.9, 0.7, 0.15), subdiv=2)
    move(ash, (0.2, -0.3, 0.0))
    parts.append(paint(displace(ash, 0.04, 2.5, 32), "Moss"))
    make("Tree_Broken", parts)


def chest():
    kit.chest()   # the Highland chest's shape: the Volcano materials give it its look


def ground(flat=False):
    """A 12 x 12 m field of ash over basalt: low swells, scattered cinders; flat at its border so tiles join."""
    bm = bmesh_grid()
    for v in bm.verts:
        edge = min(1.0, (6.0 - max(abs(v.co.x), abs(v.co.y))) / 1.5)
        v.co.z = 0.0 if flat else edge * 0.08 * noise.noise(v.co * 0.4 + Vector((7, 3, 0)))
    bm.normal_update()
    parts = [paint(bm, "Moss")]
    rng = random.Random(99)
    for k in range(0 if flat else 3):   # cinders
        x, y = rng.uniform(-4.4, 4.4), rng.uniform(-4.4, 4.4)
        cinder = blob((rng.uniform(0.15, 0.28), rng.uniform(0.12, 0.22), 0.07), subdiv=2)
        move(cinder, (x, y, 0.02))
        parts.append(paint(displace(cinder, 0.03, 4.0, 120 + k), "Stone"))

    def tint(p, n):
        if p.z >= 0.05:
            return (1.0, 1.0, 1.0)
        edge = max(0.0, min(1.0, (6.0 - max(abs(p.x), abs(p.y))) / 1.5))
        k = 0.88 + 0.05 * noise.noise(p * 0.3 + Vector((2, 8, 0)))
        return tuple(0.9 + (k - 0.9) * edge for _ in range(3))
    make("Ground_Volcano_Flat" if flat else "Ground_Volcano", parts, tint=tint)


def bmesh_grid():
    import bmesh
    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=24, y_segments=24, size=6.0)
    return bm


# NPCs face Blender -Y (Unity +Z), like the mages. Parts are authored in place; each part's pivot is its centre.

def npc_brute():
    """A magma golem: a basalt torso split by glowing seams, a cooled-crust head with ember eyes, fists of glowing rock."""
    torso = blob((0.6, 0.45, 0.6), subdiv=3)
    move(torso, (0, 0, 0.8))
    displace(torso, 0.06, 2.4, 151)
    paint(torso, "Stone")
    paint(torso, "Glow", lambda f: abs(noise.noise(f.calc_center_median() * 3.0 + Vector((1.0, 2.0, 3.0)))) < 0.06)   # magma seams
    parts = [paint(torso, "Moss", lambda f: ashy(f, 0.35))]
    for side in (-1, 1):
        leg = blob((0.2, 0.22, 0.3), subdiv=2)
        move(leg, (side * 0.28, 0, 0.25))
        parts.append(paint(displace(leg, 0.03, 4.0, 152 + side), "Stone"))
    root_obj = make("Npc_Brute", parts)
    head = blob((0.24, 0.22, 0.22), subdiv=2)
    displace(head, 0.03, 4.0, 153)
    move(head, (0, -0.05, 1.45))
    make("Head", [paint(head, "Stone")] + kit.eyes((0, -0.26, 1.48), 0.1, 0.06), parent=root_obj, origin=(0, -0.05, 1.45))
    for side, name in ((-1, "Fist.L"), (1, "Fist.R")):
        fist = blob((0.24, 0.26, 0.24), subdiv=2)
        move(fist, (side * 0.72, -0.12, 0.45))
        paint(displace(fist, 0.04, 3.5, 155 + side), "Stone")
        make(name, [paint(fist, "Glow", lambda f: f.normal.y < -0.3)], parent=root_obj, origin=(side * 0.72, -0.12, 0.45))


def npc_seer():
    """An ash cultist: a hooded cloak of ash-grey cloth over iron, an ember heart floating before it, two cinders circling."""
    cloak = tube([(0, 0, 0), (0, 0, 0.8), (0, 0, 1.55)], [0.48, 0.34, 0.18], segs=12)
    displace(cloak, 0.03, 3.0, 161)
    paint(cloak, "Metal")
    paint(cloak, "Moss", lambda f: f.normal.z > 0.3 or f.calc_center_median().z < 0.2)
    hood = blob((0.24, 0.24, 0.26), subdiv=2)
    move(hood, (0, 0.04, 1.62))
    root_obj = make("Npc_Seer", [cloak, paint(paint(hood, "Metal"), "Moss", lambda f: f.normal.z > 0.5)])
    heart = blob((0.17, 0.17, 0.22), subdiv=2)
    move(heart, (0, -0.4, 1.5))
    eye = move(paint(blob((0.06, 0.04, 0.05), subdiv=1), "Rune"), (0, -0.2, 1.62))
    make("Core", [paint(displace(heart, 0.03, 5.0, 162), "Glow"), eye], parent=root_obj, origin=(0, -0.4, 1.5))
    for k, (x, z) in enumerate(((-0.6, 1.5), (0.58, 1.1))):
        cinder = blob((0.09, 0.09, 0.09), subdiv=1)
        move(cinder, (x, 0, z))
        make(f"Shard.{'AB'[k]}", [paint(displace(cinder, 0.02, 6.0, 163 + k), "Glow")], parent=root_obj, origin=(x, 0, z))


def npc_ram():
    """A cinder boar: a hunched body plated with basalt, lava glowing between the plates, obsidian tusks."""
    body = blob((0.45, 0.65, 0.4), subdiv=3)
    move(body, (0, 0.05, 0.62))
    displace(body, 0.06, 3.5, 171)
    paint(body, "Stone")
    paint(body, "Glow", lambda f: abs(noise.noise(f.calc_center_median() * 4.0 + Vector((5.0, 1.0, 2.0)))) < 0.07)   # lava between the plates
    parts = [body]
    rng = random.Random(172)
    for k in range(7):   # basalt plates on the back
        y = -0.4 + k * 0.15
        plate = blob((0.3, 0.12, 0.1), subdiv=2)
        move(plate, (rng.uniform(-0.05, 0.05), y, 0.95 - 0.25 * abs(y)), rot_x=-0.3)
        parts.append(paint(paint(displace(plate, 0.02, 5.0, 173 + k), "Stone"), "Moss", lambda f: ashy(f, 0.3)))
    for side in (-1, 1):   # basalt flanks over the lava
        flank = blob((0.12, 0.5, 0.3), subdiv=2)
        move(flank, (side * 0.38, 0.05, 0.6))
        parts.append(paint(displace(flank, 0.03, 4.0, 180 + side), "Stone"))
    for k, (x, y) in enumerate(((-0.25, -0.35), (0.25, -0.35), (-0.25, 0.4), (0.25, 0.4))):
        leg = tube([(x, y, 0.4), (x, y, 0.15), (x, y, -0.03)], [0.1, 0.08, 0.07], segs=6)
        parts.append(paint(leg, "Stone"))
    root_obj = make("Npc_Ram", parts)
    head = (0, -0.62, 0.62)
    h = blob((0.22, 0.26, 0.2), subdiv=2)
    move(h, head)
    tusks = [paint(displace(h, 0.02, 6.0, 177), "Stone")]
    for side in (-1, 1):
        pts = [(side * 0.12, -0.78, 0.55), (side * 0.22, -0.92, 0.62), (side * 0.2, -0.98, 0.8)]
        tusks.append(paint(tube(pts, [0.06, 0.04, 0.01], segs=6), "Metal"))
    make("Horn", tusks + kit.eyes((0, -0.85, 0.67), 0.12, 0.05), parent=root_obj, origin=head)

# ---------------------------------------------------------------- the detail layer (T67, SPEC-v3 §9.1)

def heat(level, toward=None, reach=1.0, rise=0.0):
    """The lava's heat in its vertex alpha (EG/Surface: 1 molten, 0 crusted over): `level`, `rise` more toward the point
    `toward` (authored x, y) within `reach` metres of it, a little noise."""
    def tint(p, n):
        q = authored(p)
        k = level + 0.06 * noise.noise(q * 2.5)
        if toward is not None:
            k += rise * max(0.0, 1.0 - math.hypot(q.x - toward[0], q.y - toward[1]) / reach)
        return (1.0, 1.0, 1.0, max(0.0, min(1.0, k)))
    return tint


def ash_tone(height):
    """Ash on a piece whose foot is the ground's ash: make()'s darker foot divided out (as build_tundra's snow_tone), the
    tops a touch lighter."""
    def tint(p, n):
        shade = 0.62 + 0.38 * min(1.0, max(0.0, p.z) / height * 1.6 + 0.15)
        k = (0.9 + 0.1 * max(0.0, n.z)) / shade
        return (k, k, k)
    return tint


def crack_line(pts):
    """A crack's centre line through `pts` (x ascending): its y at x."""
    def at(x):
        for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
            if x <= x1:
                return y0 + (y1 - y0) * max(0.0, min(1.0, (x - x0) / (x1 - x0)))
        return pts[-1][1]
    return at


def ember_crack():
    """A fissure split open in the ash: two lips of basalt crust heaved up along it, ash on their tops, and in it a ribbon
    of molten lava (Lava, hot) a hand below them; crust chunks fallen in, embers on the lips. Under 0.4 m: no collision
    (AC-V3)."""
    rng = random.Random(700)
    line = crack_line([(-0.95, 0.06), (-0.6, -0.07), (-0.25, 0.07), (0.1, -0.06), (0.45, 0.08), (0.95, -0.03)])

    def width(x):   # open in the middle, closing toward the ends
        return 0.1 * max(0.0, 1.0 - (x / 0.95) ** 2) ** 0.7

    def lips(x, y):
        d, w = abs(y - line(x)), width(x)
        if d < w:
            return -0.05   # the gap
        along = max(0.0, 1.0 - (x / 1.1) ** 2)
        heave = 0.16 * along * math.exp(-((d - w) / 0.15) ** 2) * (1.0 + 0.3 * noise.noise(Vector((x * 4.0, y * 4.0, 1.0))))
        return heave - 0.03
    crust = displace(heightfield((2.4, 1.1), (26, 12), lips), 0.012, 6.0, 701)
    paint(crust, "Moss")   # ash over the heaved crust; its broken inner walls bare basalt
    paint(crust, "Stone", lambda f: f.normal.z < 0.92 and (line(f.calc_center_median().x) - f.calc_center_median().y) * f.normal.y > 0)
    parts = [crust]
    ribbon = heightfield((2.1, 0.5), (24, 6), lambda x, y: 0.015 if abs(y - line(x)) < width(x) + 0.015 else -0.06)   # T68: a line, not a band
    parts.append(paint(ribbon, "Lava"))
    for k, x in enumerate((-0.42, 0.28)):   # crust chunks fallen in
        chunk = blob((0.07, 0.05, 0.035), subdiv=2)
        move(chunk, (x, line(x), 0.015), rot_z=rng.uniform(0, 3))
        parts.append(paint(displace(chunk, 0.01, 8.0, 702 + k), "Stone"))
    for k in range(4):   # embers on the lips
        x = rng.uniform(-0.7, 0.7)
        y = line(x) + (1 if k % 2 else -1) * (width(x) + rng.uniform(0.04, 0.12))
        ember = blob((0.022, 0.02, 0.016), subdiv=1)
        move(ember, (x, y, max(0.0, lips(x, y)) + 0.005))
        parts.append(paint(ember, "Glow"))
    make("EmberCrack", parts, tints={"Lava": heat(0.8)})   # T68: smouldering, not a bright bolt across the floor


def ash_pile():
    """A soft heap of grey ash rippled by the wind, embers still glowing in it (Glow), cinders strewn over it: its foot is
    the ground's ash. Under 0.4 m: no collision (AC-V3). T68: no branch (on the level's floor, mound and branch read as a
    beetle)."""
    rng = random.Random(710)
    a, b, height = 0.78, 0.56, 0.27

    def rise(x, y):
        r = ((x / a) ** 2 + (y / b) ** 2) * (1.0 + 0.16 * noise.noise(Vector((x * 2.4, y * 2.4, 7.0))))
        if r >= 1.0:
            return -0.03
        return height * (1.0 - r) ** 1.4 * (1.0 + 0.07 * math.sin(x * 15.0 + y * 5.0) * r) - 0.03
    parts = [paint(displace(heightfield((2 * a + 0.2, 2 * b + 0.2), (16, 12), rise), 0.006, 5.0, 711), "Moss")]
    for k in range(5):   # embers, half buried
        x, y = rng.uniform(-0.45, 0.45) * a, rng.uniform(-0.45, 0.45) * b
        ember = blob((rng.uniform(0.025, 0.04), rng.uniform(0.02, 0.035), 0.02), subdiv=1)
        move(ember, (x, y, max(0.0, rise(x, y)) - 0.004))
        parts.append(paint(ember, "Glow"))
    for k in range(7):   # cinders
        ang, r = rng.uniform(0, 2 * math.pi), rng.uniform(0.2, 0.95)
        x, y = math.cos(ang) * r * a, math.sin(ang) * r * b
        cinder = blob((rng.uniform(0.035, 0.06), rng.uniform(0.03, 0.05), 0.03), subdiv=1)
        move(cinder, (x, y, max(0.0, rise(x, y)) + 0.005), rot_z=ang)
        parts.append(paint(displace(cinder, 0.008, 9.0, 712 + k), "Stone"))
    make("AshPile", parts, tints={"Moss": ash_tone(height)})


def lava_crust():
    """A lobe of lava that has crusted over: ropy folds bowed toward its toe, the crust (Lava, cool) breaking into plates
    with lava glowing between them, still molten where it breaks out at the toe (+Y, the camera side); basalt rubble at its
    edge. Under 0.4 m: no collision (AC-V3)."""
    rng = random.Random(730)
    a, b = 1.05, 0.72

    def lobe(x, y):
        r = ((x / a) ** 2 + (y / b) ** 2) * (1.0 + 0.12 * noise.noise(Vector((x * 2.0, y * 2.0, 3.0))))
        if r >= 1.0:
            return -0.03
        ropes = 0.03 * math.sin(math.hypot(x, y + 0.9) * 24.0) * (1.0 - r)   # pahoehoe ropes, bowed toward the toe
        return 0.2 * (1.0 - r) ** 0.45 + ropes - 0.03
    parts = [paint(displace(heightfield((2 * a + 0.2, 2 * b + 0.2), (20, 14), lobe), 0.01, 4.0, 731), "Lava")]
    for k in range(5):   # rubble at the edge
        ang = rng.uniform(0, 2 * math.pi)
        st = blob((rng.uniform(0.07, 0.12), rng.uniform(0.06, 0.1), rng.uniform(0.05, 0.08)), subdiv=2)
        move(st, (math.cos(ang) * a * 1.02, math.sin(ang) * b * 1.02, 0.02), rot_z=ang)
        parts.append(paint(paint(displace(st, 0.012, 7.0, 732 + k), "Stone"), "Moss", lambda f: f.normal.z > 0.8))
    make("LavaCrust", parts, tints={"Lava": heat(0.15, toward=(0.2, b * 0.85), reach=0.65, rise=0.8)})


def obsidian_spike():
    """Spikes of black volcanic glass thrust up through broken basalt: a tall one leaning out, smaller ones splayed round
    it, each a faceted blade to a sharp point (Obsidian, glossy); rubble and ash at the foot, a lava glow in the crack they
    rose from: mid decor."""
    rng = random.Random(740)
    parts = []
    for k, (x, y, h, r, lean, turn) in enumerate(((0.0, 0.0, 2.05, 0.27, 0.16, 0.3), (0.38, -0.12, 1.25, 0.19, 0.42, -0.6),
                                                  (-0.36, -0.05, 1.0, 0.17, 0.4, 2.6), (0.12, 0.36, 0.75, 0.14, 0.5, 1.4),
                                                  (-0.22, 0.32, 0.55, 0.12, 0.55, 2.0))):
        spike = tube([(0, 0, -0.1), (0, 0, h * 0.4), (0, 0, h * 0.8), (0, 0, h)], [r, r * 0.8, r * 0.35, 0.008], segs=5)
        for v in spike.verts:   # a blade, not a cone: flattened across
            v.co.y *= 0.62
        displace(spike, r * 0.1, 3.0, 741 + k)
        move(spike, (x, y, 0), rot_y=lean, rot_z=turn)
        parts.append(paint(spike, "Obsidian"))
    for k in range(6):   # rubble
        ang = k / 6 * 2 * math.pi + rng.uniform(-0.3, 0.3)
        st = blob((rng.uniform(0.09, 0.15), rng.uniform(0.08, 0.12), rng.uniform(0.06, 0.1)), subdiv=2)
        move(st, (math.cos(ang) * 0.55, math.sin(ang) * 0.45, 0.03), rot_z=ang)
        parts.append(paint(paint(displace(st, 0.015, 6.0, 750 + k), "Stone"), "Moss", lambda f: f.normal.z > 0.75))
    bank = heightfield((1.7, 1.5), (12, 10), lambda x, y: 0.14 * max(0.0, 1.0 - (x / 0.75) ** 2 - (y / 0.65) ** 2) ** 1.2 - 0.03)
    parts.append(paint(displace(bank, 0.01, 4.0, 757), "Moss"))
    parts.append(paint(tube([(-0.3, 0.44, 0.02), (0.0, 0.5, 0.03), (0.32, 0.42, 0.02)], [0.03, 0.035, 0.025], segs=5), "Glow"))
    make("ObsidianSpike", parts, tints={"Moss": ash_tone(0.25)})


def burnt_log():
    """A fallen trunk burnt black: its char cracked into blocks with embers glowing in the seams (Bark, Glow), the broken
    end still smouldering, the root plate burnt to stubs, branch stubs, ash settled along its back and banked at its foot:
    mid decor, long and low."""
    rng = random.Random(760)
    n = 16

    def axis(x):   # the trunk's centre line and radius at x
        t = (x + 1.45) / 2.8
        return Vector((x, 0.05 * math.sin(t * (n - 1) * 0.5), 0.3 - 0.08 * t)), 0.31 - 0.1 * t

    def bark(x, ang, sink):   # a point just under the bark at x, `ang` from the top toward the camera side (+Y)
        c, r = axis(x)
        return tuple(c + Vector((0.0, math.sin(ang), math.cos(ang))) * (r - sink))
    xs = [-1.45 + 2.8 * i / (n - 1) for i in range(n)]
    trunk = closed(tube([tuple(axis(x)[0]) for x in xs], [axis(x)[1] for x in xs], segs=12))
    for v in trunk.verts:   # the broken end splinters
        if v.co.x > 1.25:
            v.co.x += 0.18 * noise.noise(v.co * 7.0)
    displace(trunk, 0.01, 5.0, 761)
    paint(trunk, "Bark")
    paint(trunk, "Glow", lambda f: f.calc_center_median().x > 1.32)   # the broken end, still smouldering
    parts = [trunk]
    for k in range(5):   # the char split along the grain, embers glowing in the cracks (Glow)
        x0, a0 = -1.25 + k * 0.5 + rng.uniform(-0.1, 0.1), rng.uniform(-0.3, 1.5)
        parts.append(paint(tube([bark(x0 + j * 0.15, a0 + 0.25 * math.sin(j * 1.7 + k), 0.008) for j in range(6)], [0.017] * 6, segs=4), "Glow"))
    for k in range(6):   # and across it, into blocks
        x0, a0 = -1.1 + k * 0.42 + rng.uniform(-0.08, 0.08), rng.uniform(-0.5, 0.5)
        parts.append(paint(tube([bark(x0 + 0.03 * math.sin(j * 2.0), a0 + j * 0.3, 0.008) for j in range(5)], [0.015] * 5, segs=4), "Glow"))
    base = Vector((-1.45, 0.0, 0.3))
    for k in range(6):   # the root plate, burnt to stubs
        ang = k / 6 * 2 * math.pi + rng.uniform(-0.2, 0.2)
        d = Vector((0.0, math.cos(ang), math.sin(ang)))
        tip = base + Vector((-0.22, 0.0, 0.0)) + d * rng.uniform(0.28, 0.36)
        tip.z = max(-0.02, min(0.6, tip.z))
        root = tube([tuple(base + d * 0.15), tuple((base + tip) / 2 + Vector((-0.05, 0.0, 0.0))), tuple(tip)], [0.11, 0.07, 0.025], segs=6)
        parts.append(charred(displace(root, 0.01, 7.0, 762 + k), 10.0 + k))
    for k, (x, ang) in enumerate(((-0.4, 0.9), (0.4, 2.3), (0.9, 1.2))):   # branch stubs
        d = Vector((0.3, math.cos(ang), math.sin(ang))).normalized()
        at = Vector((x, 0.0, 0.26))
        stub = tube([tuple(at + d * 0.15), tuple(at + d * 0.42)], [0.07, 0.04], segs=6)
        parts.append(charred(displace(stub, 0.008, 8.0, 770 + k), 20.0 + k))
    bank = heightfield((3.3, 1.2), (16, 6), lambda x, y: 0.1 * max(0.0, 1.0 - (x / 1.6) ** 2 - ((y + 0.15) / 0.55) ** 2) ** 1.2 - 0.03)
    parts.append(paint(displace(bank, 0.008, 4.0, 775), "Moss"))
    make("BurntLog", parts, tints={"Moss": ash_tone(0.6)})


def chain(points, size=0.26):
    """An iron chain along a polyline: oval links, each turned a quarter from the last."""
    path = [Vector(p) for p in points]
    parts, k = [], 0
    for a, b in zip(path, path[1:]):
        length = (b - a).length
        d = (b - a).normalized()
        side = d.cross(Vector((0.0, 0.0, 1.0)))
        side = side.normalized() if side.length > 1e-3 else Vector((1.0, 0.0, 0.0))
        up = side.cross(d).normalized()
        count = max(1, round(length / (size * 0.78)))
        for i in range(count):
            c = a + d * length * (i + 0.5) / count
            across = side if k % 2 == 0 else up
            loop = [tuple(c + d * math.cos(t) * size * 0.55 + across * math.sin(t) * size * 0.33) for t in (j / 6 * 2 * math.pi for j in range(7))]
            parts.append(paint(tube(loop, [size * 0.09] * 7, segs=4), "Metal"))
            k += 1
    return parts


def chained_pillar():
    """A basalt pillar bound in iron: two loops of heavy chain round it, a third chain run out to a stake driven into the
    ground on the camera side (+Y), ember runes carved down its camera facet between the loops, a cracked crown; ash
    banked at its foot: mid decor."""
    col = column((0, 0, 0), 2.7, 0.42, 780)
    carve(col, lambda f: f.normal.y > 0.8 and 1.15 < f.calc_center_median().z < 1.75, depth=0.03)
    parts = [col]
    for z, tilt in ((0.95, 0.08), (1.95, -0.06)):
        parts += chain([(math.cos(t) * 0.48, math.sin(t) * 0.48, z + tilt * math.cos(t)) for t in (k / 12 * 2 * math.pi for k in range(13))])
    parts += chain([(0.18, 0.5, 0.95), (0.24, 0.95, 0.45), (0.28, 1.3, 0.14)])
    parts.append(paint(tube([(0.3, 1.38, -0.05), (0.28, 1.33, 0.22)], [0.035, 0.03], segs=6), "Metal"))   # the stake
    bank = heightfield((1.9, 1.9), (10, 10), lambda x, y: 0.18 * max(0.0, 1.0 - (math.hypot(x, y) / 0.85) ** 2) ** 1.4 - 0.03)
    parts.append(paint(displace(bank, 0.01, 4.0, 781), "Moss"))
    make("ChainedPillar", parts, tints={"Moss": ash_tone(2.7)})


def smoke_stack():
    """A hornito: a chimney of spatter the vent has built up, clots of basalt in rough layers narrowing to a mouth where the
    lava glows down inside (Lava, molten), sulfur crusting yellow round the mouth (Canvas) and soot darkening the stone
    below it, a small vent glowing at its foot on the camera side (+Y); spatter bombs and ash round it: mid decor."""
    rng = random.Random(790)
    n = 18
    path = [(0.06 * math.sin(i * 0.5), 0.05 * math.cos(i * 0.7), -0.08 + 2.8 * i / (n - 1)) for i in range(n)]
    stack = tube(path, [0.95 - 0.62 * (i / (n - 1)) ** 0.8 for i in range(n)], segs=12)
    for v in stack.verts:   # clotted in layers; its foot level (the first ring tilts with the path)
        v.co.x *= 1.0 + 0.08 * math.sin(v.co.z * 11.0 + v.co.y * 3.0)
        v.co.y *= 1.0 + 0.08 * math.sin(v.co.z * 11.0 + v.co.x * 3.0)
        v.co.z = max(v.co.z, -0.08)
    mouth = max(stack.faces, key=lambda f: f.calc_center_median().z)
    bmesh.ops.inset_individual(stack, faces=[mouth], thickness=0.1, depth=-0.28)
    displace(stack, 0.035, 3.0, 791)
    paint(stack, "Stone")
    paint(stack, "Canvas", lambda f: f.calc_center_median().z > 2.2 and f.normal.z > -0.3 and noise.noise(f.calc_center_median() * 4.0) > 0.15)
    paint(stack, "Lava", lambda f: f is mouth)
    parts = [stack]
    vent = blob((0.16, 0.08, 0.12), subdiv=2)   # the small vent at its foot
    move(vent, (0.05, 0.86, 0.16))
    parts.append(paint(vent, "Lava"))
    for k in range(5):   # spatter bombs
        ang = rng.uniform(0, 2 * math.pi)
        r = rng.uniform(1.05, 1.4)
        bomb = blob((rng.uniform(0.1, 0.16), rng.uniform(0.08, 0.13), rng.uniform(0.07, 0.11)), subdiv=2)
        move(bomb, (math.cos(ang) * r, math.sin(ang) * r, 0.04), rot_z=ang)
        parts.append(paint(paint(displace(bomb, 0.015, 6.0, 792 + k), "Stone"), "Moss", lambda f: f.normal.z > 0.8))
    bank = heightfield((2.9, 2.9), (12, 12), lambda x, y: 0.22 * max(0.0, 1.0 - (math.hypot(x, y) / 1.35) ** 2) ** 1.2 - 0.03)
    parts.append(paint(displace(bank, 0.012, 3.5, 799), "Moss"))

    def soot(p, n):   # the stone darkens toward the mouth
        k = 1.0 - 0.55 * max(0.0, min(1.0, (p.z - 1.6) / 1.0))
        return (k, k, k)

    def sulfur(p, n):
        return kit.lin((1.0, 0.92 + 0.05 * noise.noise(p * 6.0), 0.42))
    make("SmokeStack", parts, tints={"Lava": heat(1.0), "Stone": soot, "Canvas": sulfur, "Moss": ash_tone(1.0)})


def bone_pile():
    """The bones of something big the mountain killed, heaped in the ash: its ribcage half buried, the ribs arching across
    the heap from a spine that runs toward the camera, its horned skull at the front looking at the camera (+Y), long bones
    and smaller skulls round it; bleached where they stand out, charred toward the ash (Canvas, toned in the vertices):
    mid decor."""
    heap = heightfield((1.9, 1.6), (12, 10), lambda x, y: 0.28 * max(0.0, 1.0 - (x / 0.85) ** 2 - (y / 0.7) ** 2) ** 1.1 - 0.03)
    parts = [paint(displace(heap, 0.012, 4.0, 801), "Moss")]
    parts.append(paint(closed(tube([(0.0, -0.52, 0.36), (0.02, -0.12, 0.47), (0.0, 0.2, 0.42)], [0.045, 0.045, 0.04], segs=6)), "Canvas"))
    for k in range(5):   # the ribs, down either side into the ash; a few broken short
        y, top, half = -0.44 + k * 0.14, 0.46 - 0.02 * abs(k - 2), 0.42 - 0.03 * abs(k - 2)
        for side in (-1, 1):
            pts = [(side * 0.04, y, top), (side * half * 0.6, y + 0.02, top - 0.05), (side * half * 0.92, y + 0.04, top * 0.5), (side * half, y + 0.05, -0.02)]
            if (k * 2 + (side > 0)) % 5 == 3:
                pts = pts[:3]
            parts.append(paint(tube(pts, [0.028, 0.026, 0.022, 0.018][:len(pts)], segs=5), "Canvas"))
    for a, b in (((0.45, 0.35, 0.05), (0.85, 0.1, 0.03)), ((-0.85, 0.25, 0.04), (-0.42, 0.5, 0.06)), ((0.42, -0.55, 0.05), (0.8, -0.3, 0.04))):   # long bones
        parts.append(paint(closed(tube([a, b], [0.035, 0.03], segs=6)), "Canvas"))
        for e in (a, b):
            parts.append(paint(move(blob((0.055, 0.05, 0.045), subdiv=1), e), "Canvas"))
    skull_at = Vector((0.0, 0.34, 0.36))
    skull = blob((0.16, 0.24, 0.14), subdiv=2)
    for v in skull.verts:   # a long snout toward the camera
        if v.co.y > 0:
            v.co.x *= 1.0 - 0.4 * v.co.y / 0.24
            v.co.z *= 1.0 - 0.3 * v.co.y / 0.24
    move(skull, tuple(skull_at), rot_x=-0.25)
    parts.append(paint(displace(skull, 0.006, 9.0, 802), "Canvas"))
    for side in (-1, 1):
        sock = blob((0.035, 0.025, 0.03), subdiv=1)
        move(sock, tuple(skull_at + Vector((side * 0.075, 0.12, 0.05))))
        parts.append(paint(sock, "Bark"))
        horn = [tuple(skull_at + Vector((side * (0.1 + 0.26 * t), -0.06 - 0.16 * t, 0.06 + 0.3 * math.sin(2.2 * t) - 0.08 * t * t))) for t in (0.0, 0.25, 0.5, 0.75, 1.0)]
        parts.append(paint(tube(horn, [0.05, 0.042, 0.032, 0.022, 0.008], segs=6), "Canvas"))
    for k, (x, y, z, turn) in enumerate(((-0.55, -0.4, 0.1, 0.6), (0.62, 0.42, 0.08, -0.9))):   # smaller skulls
        small = blob((0.08, 0.1, 0.07), subdiv=2)
        move(small, (x, y, z), rot_z=turn)
        parts.append(paint(displace(small, 0.004, 10.0, 803 + k), "Canvas"))

    def bone(p, n):   # bleached where it stands out of the ash, charred toward it
        t = max(0.0, min(1.0, (p.z - 0.04) / 0.3))
        return kit.lin(tuple(c + (w - c) * t for c, w in zip((0.36, 0.31, 0.27), (0.95, 0.92, 0.84))))
    make("BonePile", parts, tints={"Canvas": bone, "Moss": ash_tone(0.3)})


def cinders():
    """Scoria the vents have thrown: a scatter of dark, pitted cinders half sunk in the ash, one of them still glowing
    (Glow). The Volcano's floor ornament (T68: the ash heaps read as eggs on the level's ground). Under 0.4 m: no
    collision (AC-V3)."""
    rng = random.Random(820)
    parts = []
    for k in range(11):
        a, r = rng.uniform(0, 2 * math.pi), 0.55 * math.sqrt(rng.random())
        size = rng.uniform(0.045, 0.1) * (1.4 if k == 0 else 1.0)
        st = blob((size, size * rng.uniform(0.7, 0.95), size * rng.uniform(0.5, 0.75)), subdiv=2)
        move(st, (math.cos(a) * r * 1.3, math.sin(a) * r, size * 0.25), rot_z=rng.uniform(0, 6.28))
        displace(st, size * 0.25, 18.0, 821 + k)   # pitted
        parts.append(paint(st, "Glow" if k == 3 else "Stone"))
    make("Cinders", parts, tints={"Stone": lambda p, n: (0.62, 0.6, 0.6)})


def basalt_wall(seed, length, depth, height):
    """Columnar basalt for the walkable area's edge (T68 lays them along it): a cliff of crowded hexagonal columns, tallest
    at the back and in the middle, stepping down like stairs toward the front (+Y, the camera side) and the ends; a few
    broken off and fallen at its foot, ash on the column tops, a lava seam glowing low in one joint."""
    rng = random.Random(seed)
    R = 0.36                         # the columns' spacing: hexagons with a facet toward the camera, a joint between them
    parts = []
    i, x = 0, -length / 2
    while x <= length / 2 + 1e-6:
        y = -depth / 2 + (R * 0.866 if i % 2 else 0.0)
        while y <= depth / 2 + 1e-6:
            ex, ey = x / (length / 2), y / (depth / 2)
            if ex * ex + 0.35 * ey * ey <= 1.0 + 0.15 * noise.noise(Vector((x, y, seed))):   # its outline, ragged at the ends
                back = (depth / 2 - y) / depth                                              # 1 at the back, 0 at the front
                h = height * (1.0 - 0.45 * ex * ex) * (0.42 + 0.58 * back) * rng.uniform(0.82, 1.06)
                if rng.random() < 0.12:
                    h *= 0.45                                                                 # broken off low
                h = max(0.35, h)
                cx, cy, rr = x + rng.uniform(-0.04, 0.04), y + rng.uniform(-0.04, 0.04), R * rng.uniform(0.86, 0.95)   # not a honeycomb
                col = tube([(cx, cy, -0.08), (cx, cy, h * 0.55), (cx, cy, h)], [rr, rr, rr * 0.97], segs=6)
                slant, dip = rng.uniform(-0.18, 0.18), rng.uniform(-0.12, 0.12)
                for v in col.verts:
                    if v.co.z > h * 0.9:
                        v.co.z += slant * (v.co.x - cx) + dip * (v.co.y - cy)
                displace(col, 0.025, 2.5, seed * 100 + len(parts))
                paint(col, "Stone")
                parts.append(paint(col, "Moss", lambda f: f.normal.z > 0.85 and noise.noise(f.calc_center_median() * 2.0) > 0.05))
            y += R * 1.732
        x += R * 1.5
        i += 1
    for k in range(3):   # fallen at its foot, toward the camera
        l = rng.uniform(0.9, 1.5)
        fallen = closed(tube([(0, 0, -l / 2), (0, 0, l / 2)], [R * 0.9, R * 0.88], segs=6))
        move(fallen, (rng.uniform(-0.35, 0.35) * length, depth / 2 + rng.uniform(0.15, 0.45), R * 0.75),
             rot_x=math.pi / 2, rot_z=rng.uniform(0, math.pi))
        displace(fallen, 0.02, 2.5, seed + 30 + k)
        parts.append(paint(paint(fallen, "Stone"), "Moss", lambda f: f.normal.z > 0.8))
    x0 = rng.uniform(-0.25, 0.25) * length
    seam = tube([(x0 - 0.5, depth / 2 - 0.1, 0.04), (x0, depth / 2 + 0.02, 0.12), (x0 + 0.45, depth / 2 - 0.05, 0.05)], [0.04, 0.05, 0.03], segs=5)
    parts.append(paint(seam, "Glow"))
    make(f"BasaltWall_{'AB'[seed % 2]}", parts, tints={"Moss": ash_tone(height)})


DETAIL = [ember_crack, ash_pile, lava_crust, obsidian_spike, burnt_log, chained_pillar, smoke_stack, bone_pile,
          lambda: basalt_wall(810, 7.0, 2.8, 3.6), lambda: basalt_wall(811, 6.2, 3.3, 4.3), cinders]


PIECES = [lambda: basalt(0, (3.6, 2.6, 2.1, 1.6), 0.7), lambda: basalt(1, (5.2, 3.8, 3.0, 2.2, 1.5), 0.75), lambda: basalt(2, (2.6, 2.2, 1.8, 1.4, 1.1), 0.8),
          lambda: ruin_wall(4), lava_crack, vent, ash_mound,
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

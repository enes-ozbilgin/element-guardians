"""Builds the market house (SPEC-v3 §8.1, T50) for every biome and exports one FBX each for Unity.

    blender --background --factory-startup --python ArtSource/blender/build_market.py

Output: ElementGuardians/Assets/_Project/Art/Biomes/<Biome>/Market.fbx for Highland, Forest, Desert, Tundra and Volcano.
One silhouette in the five biomes, in the biome's materials: a small house under a gabled roof on corner posts, a counter
in front of it under a striped cloth awning, the masked merchant behind the counter, crates and a barrel, a lantern, and
at the eaves a sign with "MARKET" in raised letters. The sign leans back towards the game camera (pitch 52, orthographic
9.2) so that every letter is >= 1.5 % of the screen's height (ArtImportTests: TheMarketSignReadsFromTheGameCamera). The
awning stops short of the counter's front edge so that the camera sees the merchant under it: ray casts check it here
and the export line prints the share of the merchant's head and shoulders in view.

Same conventions and helpers as build_highland.py: 1 unit = 1 m, pivot at the base centre, the camera side authored at
+Y (make() turns the piece so that it ends up at Unity -Z), bevel + displace everywhere for AC-V9. Slots: the biome's
Stone, Moss, Rune, Bark, Wood, Metal and Glow, and three of the market's own, the same in every biome: Cloth and Canvas (the
red and cream stripes of the awning, the red of the merchant's robe) and Lamp (warm light: the lantern and the letters). EG.EditorTools.BiomeImport maps
them to M_<Biome>_*. Children: Merchant (pivot at the feet), Lantern (pivot at its hook), Letter_1_M .. Letter_6_T, and
the empty Counter on the middle of the counter's front top edge (T51 puts the reach ring and the hint there).
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.dirname(__file__))
import build_highland as kit   # noqa: E402  (the geometry helpers, make() and export())
from build_highland import blob, carve, displace, eyes, grid_box, make, move, paint, tube   # noqa: E402
from mathutils import Vector, noise   # noqa: E402
from mathutils.bvhtree import BVHTree   # noqa: E402

import bpy   # noqa: E402

for slot, preview in (("Glow", (1.0, 0.8, 0.45)), ("Cloth", (0.7, 0.25, 0.18)), ("Canvas", (0.92, 0.86, 0.72)), ("Lamp", (1.0, 0.78, 0.42))):
    if slot not in kit.M:
        kit.MATS.append(slot)
        kit.M[slot] = len(kit.MATS) - 1
    kit.PREVIEW[slot] = preview

ART = os.path.join(kit.REPO, "ElementGuardians", "Assets", "_Project", "Art", "Biomes")

# The plan (metres, authored with the camera side at +Y).
FLOOR = 0.22                  # the plinth's top
HALF_W = 2.1                  # the house: x in +-2.1
BACK, FRONT = -1.55, 0.3      # its walls in y
EAVE, RIDGE = 3.0, 3.95       # wall top and ridge height
RIDGE_Y = (BACK + FRONT) / 2
OVERHANG = 0.2                # the roof past the walls, horizontally
COUNTER = (0.88, 1.45, 1.26)  # the counter: back and front in y, top height
AWNING_WALL, AWNING_Y, AWNING_Z = 2.9, 1.0, 2.8   # the awning: its height at the wall, its front edge
MERCHANT = (0.35, 0.6)        # where the merchant stands
TILT = math.radians(15)       # the sign leans back by this much: towards the camera's line of sight
PITCH = math.radians(52)      # the game camera (CameraRig.Pitch)

# Per biome: what the walls, posts, roof courses, their cover, the ridge and the counter top are made of (SPEC-v3 §8.1:
# stone and grass; mossy wood; sandstone and awning; a snowy roof; basalt and embers). "Tent": the roof is striped cloth.
# Moss is turf, moss, drifted sand, snow and ash in turn (the biomes' own Moss colours): the plinth's top wears it.
STYLE = {
    "Highland": dict(wall="Stone", wall_amp=0.05, post="Wood", roof="Stone", cover=0.4, ridge="Wood", top="Stone", seed=11),
    "Forest": dict(wall="Wood", wall_amp=0.025, post="Bark", roof="Wood", cover=0.4, ridge="Bark", top="Wood", seed=12, mushrooms=True),
    "Desert": dict(wall="Stone", wall_amp=0.035, post="Wood", roof="Tent", cover=0.0, ridge="Wood", top="Stone", seed=13),
    "Tundra": dict(wall="Bark", wall_amp=0.035, post="Wood", roof="Wood", cover=0.0, ridge="Wood", top="Wood", seed=14, snow=True),
    "Volcano": dict(wall="Stone", wall_amp=0.05, post="Metal", roof="Stone", cover=0.0, ridge="Glow", top="Stone", seed=15, embers=True),
}


# ---------------------------------------------------------------- helpers

def frame(bm, origin, ax, ay, az):
    """Maps a part built around the origin into the frame (origin, ax, ay, az): local x, y, z go along ax, ay, az."""
    o, ax, ay, az = Vector(origin), Vector(ax), Vector(ay), Vector(az)
    for v in bm.verts:
        x, y, z = v.co
        v.co = o + ax * x + ay * y + az * z
    return bm


def strip(width, height, depth, cols, raise_bottom):
    """A hanging cloth strip along x, its top at z = 0 and its bottom edge raised by raise_bottom(x): cut into columns
    along x only (a grid_box would cut it as finely in every direction)."""
    import bmesh
    bm = bmesh.new()
    rows = []
    for i in range(cols + 1):
        x = -width / 2 + width * i / cols
        z0 = -height + raise_bottom(x)
        rows.append([bm.verts.new((x, y, z)) for y in (-depth / 2, depth / 2) for z in (0.0, z0)])   # back top, back bottom, front top, front bottom
    for a, b in zip(rows, rows[1:]):
        bm.faces.new((a[2], b[2], b[3], a[3]))   # front
        bm.faces.new((a[0], a[1], b[1], b[0]))   # back
        bm.faces.new((a[1], a[3], b[3], b[1]))   # bottom edge
        bm.faces.new((a[0], b[0], b[2], a[2]))   # top edge
    for r in (rows[0], rows[-1]):
        bm.faces.new((r[0], r[2], r[3], r[1]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def post(at, height, mat, seed, size=0.2):
    bm = grid_box((size, size, height), cuts=2, rounding=0.04)
    move(bm, (at[0], at[1], FLOOR + height / 2))
    return paint(displace(bm, 0.012, 5.0, seed), mat)


def sheet(width, length, thick, cols, rows):
    """A thin slab cut into a grid on its faces only (x by y, y from 0 to `length`): cloth that can sag and be striped
    (a grid_box would cut it as finely through its thickness too)."""
    import bmesh
    bm = bmesh.new()
    g = {(side, i, j): bm.verts.new((-width / 2 + width * i / cols, length * j / rows, (side - 0.5) * thick))
         for side in (0, 1) for i in range(cols + 1) for j in range(rows + 1)}
    for i in range(cols):
        for j in range(rows):
            bm.faces.new((g[1, i, j], g[1, i + 1, j], g[1, i + 1, j + 1], g[1, i, j + 1]))
            bm.faces.new((g[0, i, j], g[0, i, j + 1], g[0, i + 1, j + 1], g[0, i + 1, j]))
        for j in (0, rows):
            bm.faces.new((g[0, i, j], g[0, i + 1, j], g[1, i + 1, j], g[1, i, j]))
    for j in range(rows):
        for i in (0, cols):
            bm.faces.new((g[0, i, j], g[1, i, j], g[1, i, j + 1], g[0, i, j + 1]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def stripe(bm, width, n):
    """Red and cream stripes across x: `n` of them over `width`, by each face's middle (before the part is placed)."""
    for f in bm.faces:
        k = int((f.calc_center_median().x + width / 2) / (width / n))
        f.material_index = kit.M["Cloth" if k % 2 == 0 else "Canvas"]
    return bm


def slope(front):
    """A side of the roof, towards the camera (front) or away: its ridge point, the way down it, its outer normal and its
    length from the ridge to past the wall by the overhang."""
    sign = 1 if front else -1
    run = abs((FRONT if front else BACK) - RIDGE_Y)
    angle = math.atan2(EAVE - RIDGE, run)   # negative: the slope falls
    down = Vector((0, sign * math.cos(angle), math.sin(angle)))
    out = Vector((0, sign * -math.sin(angle), math.cos(angle)))
    return Vector((0, RIDGE_Y, RIDGE)), down, out, (run + OVERHANG) / math.cos(angle) + 0.06


def roof_slab(front, mat, seed):
    """A plain side of the roof (the one the camera does not see): one weathered slab."""
    ridge, down, out, length = slope(front)
    bm = grid_box((2 * HALF_W + 0.5, length, 0.16), cuts=4, rounding=0.05)
    frame(bm, ridge + down * (length / 2 - 0.06) + out * 0.09, (1, 0, 0), down, out)
    return paint(displace(bm, 0.03, 2.2, seed), mat)


ROWS, ROW = 5, 0.38   # the front roof's courses and their width down the slope (they overlap by 0.05)


def roof_rows(s, seed):
    """The side the camera sees: courses of slates or planks from the ridge down, each one lifted at its lower edge so it
    throws a line of shadow on the next. A plank is the roof's material, or its cover (turf, moss) at random."""
    rng = random.Random(seed)
    ridge, down, out, _ = slope(True)
    lift = math.radians(7)
    d2 = down * math.cos(lift) + out * math.sin(lift)
    o2 = out * math.cos(lift) - down * math.sin(lift)
    end = HALF_W + 0.25
    parts = []
    for k in range(ROWS):
        along = 0.12 + k * (ROW - 0.05)
        x = -end
        while x < end - 0.01:
            w = rng.uniform(0.9, 1.6)
            if end - (x + w) < 0.45:
                w = end - x   # no stub at the end of a course
            plank = grid_box((w - (0.12 if s.get("embers") else 0.03), ROW, 0.07), cuts=1, rounding=0.02)
            frame(plank, ridge + down * (along + ROW / 2) + out * 0.07 + Vector((x + w / 2, 0, 0)), (1, 0, 0), d2, o2)
            displace(plank, 0.008, 6.0, seed + 7 * k + int(10 * (x + 3)))
            parts.append(paint(plank, "Moss" if rng.random() < s["cover"] else s["roof"]))
            x += w
        if s.get("embers"):   # basalt and embers: a glowing bed under each course, seen through the gaps between the slates
            bed = grid_box((2 * end, ROW - 0.04, 0.02), cuts=1, rounding=0.008)
            frame(bed, ridge + down * (along + ROW / 2) + out * 0.03, (1, 0, 0), down, out)
            parts.append(paint(bed, "Glow"))
    return parts


def tent(seed):
    """The desert's roof side towards the camera: striped cloth over the frame, sagging between the ridge and the eaves."""
    ridge, down, out, length = slope(True)
    bm = sheet(2 * HALF_W + 0.5, length, 0.04, 12, 4)
    stripe(bm, 2 * HALF_W + 0.5, 12)
    for v in bm.verts:
        v.co.z -= 0.07 * math.sin(math.pi * v.co.y / length)
    frame(bm, ridge - down * 0.06 + out * 0.1, (1, 0, 0), down, out)
    return displace(bm, 0.01, 3.0, seed)


def snow_blanket(seed):
    """The tundra's roof: a soft blanket of snow over the courses, the eaves' planks showing below it."""
    ridge, down, out, length = slope(True)
    span = length - 0.35
    bm = grid_box((2 * HALF_W + 0.4, span, 0.12), cuts=3, rounding=0.06)
    frame(bm, ridge + down * (span / 2 - 0.04) + out * 0.17, (1, 0, 0), down, out)
    return paint(displace(bm, 0.025, 2.5, seed), "Moss")


def house(s):
    """The walls: a box pulled up into a gable between the eaves and the ridge, weathered."""
    bm = grid_box((2 * HALF_W, FRONT - BACK, RIDGE - FLOOR), cuts=5, rounding=0.08)
    move(bm, (0, RIDGE_Y, (RIDGE + FLOOR) / 2))
    for v in bm.verts:
        if v.co.z > EAVE:
            t = min(1.0, (v.co.z - EAVE) / (RIDGE - EAVE))
            v.co.y = RIDGE_Y + (v.co.y - RIDGE_Y) * (1 - t)
    displace(bm, s["wall_amp"], 1.4, 7)
    displace(bm, s["wall_amp"] * 0.4, 4.5, 8)
    return paint(bm, s["wall"])


# ---------------------------------------------------------------- letters

H, T, GAP = 0.5, 0.095, 0.075   # cap height, stroke, space between letters
B_, T_, M_ = T / 2, H - T / 2, H / 2


def arc(cu, cv, r, a0, a1, n):
    pts = [(cu + r * math.cos(math.radians(a0 + (a1 - a0) * i / n)), cv + r * math.sin(math.radians(a0 + (a1 - a0) * i / n))) for i in range(n + 1)]
    return list(zip(pts, pts[1:]))


# Each letter: its width and its strokes (centre lines, from one point to another, in metres from the bottom left).
GLYPHS = [
    ("M", 0.48, [((B_, B_), (B_, T_)), ((0.48 - B_, B_), (0.48 - B_, T_)), ((B_, T_), (0.24, M_ - 0.04)), ((0.48 - B_, T_), (0.24, M_ - 0.04))]),
    ("A", 0.44, [((B_, B_), (0.22, T_)), ((0.44 - B_, B_), (0.22, T_)), ((0.12, 0.17), (0.32, 0.17))]),
    ("R", 0.4, [((B_, B_), (B_, T_)), ((B_, T_), (0.24, T_)), ((B_, M_), (0.24, M_)), ((0.17, M_), (0.4 - B_, B_))]
     + arc(0.24, (T_ + M_) / 2, (T_ - M_) / 2, 90, -90, 5)),
    ("K", 0.4, [((B_, B_), (B_, T_)), ((B_ + 0.03, M_ - 0.03), (0.4 - B_, T_)), ((0.15, M_ + 0.04), (0.4 - B_, B_))]),
    ("E", 0.34, [((B_, B_), (B_, T_)), ((B_, T_), (0.34 - B_, T_)), ((B_, M_), (0.28, M_)), ((B_, B_), (0.34 - B_, B_))]),
    ("T", 0.42, [((B_, T_), (0.42 - B_, T_)), ((0.21, B_), (0.21, T_))]),
]


def stroke(p0, p1, depth):
    """A stroke of a letter: a rounded bar over the centre line, as (u right, v up, w out of the board)."""
    (u0, v0), (u1, v1) = p0, p1
    du, dv = u1 - u0, v1 - v0
    length = math.hypot(du, dv)
    du, dv = du / length, dv / length
    bm = grid_box((length + T, T, depth), cuts=1, rounding=T * 0.2)
    mu, mv = (u0 + u1) / 2, (v0 + v1) / 2
    for v in bm.verts:
        a, b, c = v.co
        v.co = Vector((mu + a * du - b * dv, mv + a * dv + b * du, c + depth / 2))
    return bm


# ---------------------------------------------------------------- the market

def market(biome):
    s = STYLE[biome]
    parts = []

    # The plinth it stands on, weathered and partly covered (turf, moss, sand, snow, ash).
    plinth = grid_box((4.8, 3.3, 0.3), cuts=4, rounding=0.08)
    move(plinth, (0, -0.1, FLOOR - 0.15))
    displace(plinth, 0.02, 3.0, 1)
    paint(plinth, "Stone")
    paint(plinth, "Moss", lambda f: f.normal.z > 0.6)
    if s.get("embers"):   # basalt and embers: glowing cracks along the plinth's sides
        paint(plinth, "Glow", lambda f: f.normal.z < 0.3 and noise.noise(f.calc_center_median() * 2.2 + Vector((4.0, 1.0, 2.0))) > 0.35)
    parts.append(plinth)

    parts.append(house(s))
    if s["roof"] == "Tent":
        parts += [tent(20), roof_slab(False, "Cloth", 21)]
    else:
        parts += roof_rows(s, s["seed"])
        parts.append(roof_slab(False, "Moss" if s.get("snow") else s["roof"], 21))
        if s.get("snow"):
            parts.append(snow_blanket(22))
    ridge = tube([(-HALF_W - 0.3, RIDGE_Y, RIDGE + 0.14), (0, RIDGE_Y, RIDGE + 0.17), (HALF_W + 0.3, RIDGE_Y, RIDGE + 0.14)], [0.1, 0.1, 0.1], segs=8)
    parts.append(paint(ridge, s["ridge"]))
    for k, (x, y) in enumerate(((-HALF_W, FRONT), (HALF_W, FRONT), (-HALF_W, BACK), (HALF_W, BACK))):
        parts.append(post((x, y), EAVE - FLOOR, s["post"], 30 + k, size=0.24))

    # The front wall behind the merchant: a dark doorway and a shelf of jars.
    door = grid_box((0.9, 0.08, 1.7), cuts=2, rounding=0.04)
    move(door, (-0.85, FRONT + 0.02, FLOOR + 0.85))
    parts.append(paint(displace(door, 0.01, 6.0, 40), "Bark"))
    shelf = grid_box((1.2, 0.26, 0.06), cuts=2, rounding=0.02)
    move(shelf, (1.05, FRONT + 0.13, 1.55))
    parts.append(paint(shelf, "Wood"))
    for k, x in enumerate((0.6, 0.85, 1.1, 1.4)):
        jar = blob((0.07, 0.07, 0.1), subdiv=1)
        move(jar, (x, FRONT + 0.13, 1.68))
        parts.append(paint(jar, "Rune" if k % 2 else "Metal"))

    # The counter, its top and a rune band on its front; goods on it.
    back, front, top = COUNTER
    body = grid_box((3.1, front - back - 0.06, top - FLOOR - 0.08), cuts=4, rounding=0.05)
    move(body, (0, (back + front) / 2 - 0.03, (top - 0.08 + FLOOR) / 2))
    displace(body, 0.015, 5.0, 50)
    paint(body, "Wood")
    carve(body, lambda f: f.normal.y > 0.8 and 0.55 < f.calc_center_median().z < 0.82 and abs(f.calc_center_median().x) < 1.3, depth=0.02)
    parts.append(body)
    board = grid_box((3.3, front - back + 0.12, 0.08), cuts=3, rounding=0.03)
    move(board, (0, (back + front) / 2, top - 0.04))
    parts.append(paint(displace(board, 0.008, 6.0, 51), s["top"]))
    for k, x in enumerate((-1.2, -1.02, -0.86)):
        flask = blob((0.065, 0.065, 0.1), subdiv=1)
        move(flask, (x, (back + front) / 2 + 0.05 * (k % 2), top + 0.1))
        parts.append(paint(flask, "Rune"))
    coins = blob((0.14, 0.11, 0.035), subdiv=1)
    move(coins, (1.05, (back + front) / 2, top + 0.03))
    parts.append(paint(displace(coins, 0.008, 9.0, 52), "Metal"))
    box = grid_box((0.26, 0.2, 0.16), cuts=1, rounding=0.03)
    move(box, (-0.45, (back + front) / 2 + 0.02, top + 0.08), rot_z=0.3)
    parts.append(paint(box, "Wood"))

    # The awning: from the wall under the eaves to two posts short of the counter's front, with a scalloped edge.
    def drape(bm, depth, lift=0.0):   # from the wall (y = 0) to the front: falling a little, sagging between
        for v in bm.verts:
            t = v.co.y / depth
            v.co = Vector((v.co.x, FRONT + v.co.y, AWNING_WALL + (AWNING_Z - AWNING_WALL) * t - 0.04 * math.sin(math.pi * t) + v.co.z + lift))
        return bm
    width = 2 * HALF_W + 0.1
    awning = drape(stripe(sheet(width, AWNING_Y - FRONT, 0.05, 12, 3), width, 12), AWNING_Y - FRONT)
    displace(awning, 0.006, 3.0, 60)
    valance = stripe(strip(width, 0.14, 0.03, 36, lambda x: 0.045 * abs(math.sin(x * math.pi / 0.5))), width, 12)   # scallops, half a metre wide
    move(valance, (0, AWNING_Y + 0.01, AWNING_Z))
    cloth = [awning, valance]
    if s.get("snow"):   # a soft cap of snow on the awning
        cap = sheet(width - 0.5, AWNING_Y - FRONT - 0.2, 0.05, 4, 2)
        cloth.append(paint(displace(drape(cap, AWNING_Y - FRONT - 0.2, 0.05), 0.012, 4.0, 61), "Moss"))
    for k, x in enumerate((-HALF_W + 0.1, HALF_W - 0.1)):
        parts.append(post((x, AWNING_Y), AWNING_Z - FLOOR, s["post"], 61 + k, size=0.14))

    # Crates and a barrel beside the counter.
    crate = grid_box((0.58, 0.56, 0.56), cuts=2, rounding=0.05)
    move(crate, (-1.82, 0.62, FLOOR + 0.28), rot_z=0.12)
    parts.append(paint(displace(crate, 0.012, 6.0, 70), "Wood"))
    crate2 = grid_box((0.44, 0.42, 0.42), cuts=2, rounding=0.04)
    move(crate2, (-1.86, 0.6, FLOOR + 0.77), rot_z=-0.35)
    parts.append(paint(displace(crate2, 0.01, 6.0, 71), "Wood"))
    barrel = tube([(1.86, 0.62, FLOOR), (1.86, 0.62, FLOOR + 0.35), (1.86, 0.62, FLOOR + 0.72)], [0.26, 0.31, 0.27], segs=12)
    parts.append(paint(displace(barrel, 0.008, 6.0, 72), "Wood"))
    for z in (0.15, 0.55):
        hoop = tube([(1.86, 0.62, FLOOR + z), (1.86, 0.62, FLOOR + z + 0.05)], [0.31, 0.32], segs=12)
        parts.append(paint(hoop, "Metal"))

    if s.get("mushrooms"):   # mossy wood: lamp mushrooms at the plinth's corners
        for k, (x, y) in enumerate(((-2.25, 1.3), (2.2, 1.25), (2.3, -1.6))):
            stem = tube([(x, y, FLOOR - 0.05), (x, y, FLOOR + 0.2)], [0.05, 0.04], segs=6)
            cap = blob((0.16, 0.16, 0.08), subdiv=1)
            move(cap, (x, y, FLOOR + 0.22))
            parts += [paint(stem, "Stone"), paint(cap, "Glow")]

    # The sign: a board on brackets at the eaves, leaning back towards the camera, its frame raised.
    n = Vector((0, math.cos(TILT), math.sin(TILT)))   # out of the board, towards the camera
    up = Vector((0, -math.sin(TILT), math.cos(TILT)))  # up the board
    across = Vector((-1, 0, 0))                          # left to right as the camera sees it (see make())
    width, height = 3.3, 0.82
    bottom = Vector((0, FRONT + OVERHANG + 0.04, EAVE + 0.05))
    centre = bottom + up * (height / 2)
    sign = grid_box((width, 0.1, height), cuts=4, rounding=0.03)
    frame(sign, centre, (1, 0, 0), n, up)
    parts.append(paint(displace(sign, 0.006, 6.0, 80), "Wood"))
    for (w, h, du, dv) in ((width + 0.06, 0.07, 0, height / 2), (width + 0.06, 0.07, 0, -height / 2), (0.07, height, width / 2, 0), (0.07, height, -width / 2, 0)):
        trim = grid_box((w, 0.07, h), cuts=1, rounding=0.02)
        frame(trim, centre + across * du + up * dv + n * 0.04, (1, 0, 0), n, up)
        parts.append(paint(trim, s["post"] if s["post"] != "Wood" else "Bark"))
    for k, x in enumerate((-1.25, 1.25)):
        bracket = grid_box((0.09, 0.09, 0.9), cuts=1, rounding=0.02)
        frame(bracket, bottom + up * 0.4 - n * 0.1 + Vector((x, 0, -0.18)), (1, 0, 0), n, up)
        parts.append(paint(bracket, "Metal"))

    root = make("Market", parts)
    make("Awning", cloth, parent=root, origin=(0, AWNING_Y, AWNING_Z))

    # The letters, each its own child: raised from the board's face, centred on it.
    total = sum(w for _, w, _ in GLYPHS) + GAP * (len(GLYPHS) - 1)
    face = centre + n * 0.05
    left = face - across * (total / 2) - up * (H / 2)
    u = 0.0
    for k, (ch, w, strokes) in enumerate(GLYPHS):
        letter = []
        for p0, p1 in strokes:
            st = stroke(p0, p1, 0.06)
            frame(st, left + across * u, across, up, n)
            letter.append(paint(st, "Lamp"))
        pivot = left + across * (u + w / 2) + up * (H / 2)
        make(f"Letter_{k + 1}_{ch}", letter, parent=root, origin=tuple(pivot))
        u += w + GAP

    merchant(root)
    lantern(root)

    counter = bpy.data.objects.new("Counter", None)   # the middle of the counter's front top edge (T51)
    bpy.context.scene.collection.objects.link(counter)
    counter.parent = root
    counter.location = Vector((0.0, -COUNTER[1], COUNTER[2]))   # turned like the piece (make())
    return root


def merchant(root):
    """The masked merchant, behind the counter facing the camera: robe and hood in the market's cloth, a metal mask with
    the biome's runes for eyes, hands resting on the counter."""
    x, y = MERCHANT
    robe = tube([(x, y, FLOOR), (x, y, FLOOR + 0.6), (x, y, FLOOR + 1.15), (x, y, FLOOR + 1.42)], [0.32, 0.29, 0.24, 0.2], segs=10)
    shoulders = blob((0.31, 0.24, 0.14), subdiv=2)
    move(shoulders, (x, y, FLOOR + 1.36))
    hood = blob((0.2, 0.21, 0.24), subdiv=2)
    move(hood, (x, y - 0.02, FLOOR + 1.6))
    mask = blob((0.13, 0.07, 0.16), subdiv=2)
    move(mask, (x, y + 0.15, FLOOR + 1.58))
    parts = [paint(displace(robe, 0.012, 5.0, 90), "Cloth"), paint(shoulders, "Cloth"), paint(displace(hood, 0.01, 6.0, 91), "Cloth"),
             paint(mask, "Metal")] + eyes((x, y + 0.21, FLOOR + 1.62), 0.05, 0.028)
    for side in (-1, 1):
        hand = blob((0.075, 0.08, 0.06), subdiv=1)
        move(hand, (x + side * 0.2, COUNTER[0] - 0.02, COUNTER[2] + 0.04))
        parts.append(paint(hand, "Bark"))
    make("Merchant", parts, parent=root, origin=(x, y, FLOOR))


def lantern(root):
    """A lantern hanging from the awning's front edge: an iron cap and base around warm glass."""
    x, y, z = -1.62, AWNING_Y - 0.02, AWNING_Z - 0.08
    hook = tube([(x, y, z), (x, y, z - 0.12)], [0.012, 0.012], segs=6)
    cap = blob((0.11, 0.11, 0.05), subdiv=1)
    move(cap, (x, y, z - 0.15))
    glass = blob((0.085, 0.085, 0.12), subdiv=1)
    move(glass, (x, y, z - 0.29))
    base = blob((0.09, 0.09, 0.035), subdiv=1)
    move(base, (x, y, z - 0.42))
    make("Lantern", [paint(hook, "Metal"), paint(cap, "Metal"), paint(glass, "Lamp"), paint(base, "Metal")], parent=root, origin=(x, y, z))


# ---------------------------------------------------------------- checks

def merchant_in_view():
    """Share of the merchant's head and shoulders (above the counter, the side facing the camera) the game camera sees:
    rays from its vertices towards the camera (pitch 52; the camera side is Blender -Y once make() has turned the piece),
    against everything else."""
    mesh_objs = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    verts, polys = [], []
    for o in mesh_objs:
        if o.name == "Merchant":
            continue
        base = len(verts)
        verts += [o.matrix_world @ v.co for v in o.data.vertices]
        polys += [[base + i for i in p.vertices] for p in o.data.polygons]
    tree = BVHTree.FromPolygons(verts, polys)
    m = bpy.data.objects["Merchant"]
    to_camera = Vector((0, -math.cos(PITCH), math.sin(PITCH)))
    turn = m.matrix_world.to_3x3()
    points = [m.matrix_world @ v.co for v in m.data.vertices if (turn @ v.normal).dot(to_camera) > 0.2]
    points = [p for p in points if p.z > COUNTER[2] + 0.15]
    seen = sum(1 for p in points if tree.ray_cast(p + to_camera * 0.02, to_camera, 50.0)[0] is None)
    return seen / max(1, len(points))


if __name__ == "__main__":
    for biome in STYLE:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        kit.MATERIALS.clear()
        kit.OUT = os.path.join(ART, biome)
        market(biome)
        bpy.context.view_layer.update()
        seen = merchant_in_view()
        kit.export("Market")
        print(f"EG_KIT Market {biome}: merchant in view {seen:.0%}")
        if seen < 0.75:
            raise SystemExit(f"{biome}: the awning or the roof hides the merchant ({seen:.0%} in view)")

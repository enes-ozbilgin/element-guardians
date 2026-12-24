"""Builds the Windswept Highland kit (SPEC-v2 §6.2, biome 1) and exports one FBX per piece for Unity.

    blender --background --factory-startup --python ArtSource/blender/build_highland.py [-- Piece ...]
    (after `--`, only those pieces are exported: the rest stay as they are, no new FBX bytes for them)

Output: ElementGuardians/Assets/_Project/Art/Biomes/Highland/<Piece>.fbx
Conventions: 1 unit = 1 m, pivot at the base centre. Pieces are authored with the side the game camera sees at +Y and an
NPC's front at -Y; make() turns each piece 180 degrees about Z, so after the baked FBX export the camera side is Unity -Z
and an NPC looks along Unity +Z (HighlandKitTests.RunesFaceTheCamera checks it). Material slot names (Stone, Moss, Rune, Bark, Leaf, Wood, Metal; T56:
Flora, the swaying plants, white with their colour in the vertices; Lamp and Cloth, the market's) are remapped to the
biome's URP materials by EG.EditorTools.BiomeImport. Every surface is beveled and displaced: no axis-aligned boxes (AC-V9).
"""
import math
import os
import random

import bmesh
import bpy
from mathutils import Vector, noise

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(REPO, "ElementGuardians", "Assets", "_Project", "Art", "Biomes", "Highland")
MATS = ["Stone", "Moss", "Rune", "Bark", "Leaf", "Wood", "Metal", "Flora", "Lamp", "Cloth"]
PREVIEW = {"Stone": (0.6, 0.62, 0.6), "Moss": (0.38, 0.55, 0.3), "Rune": (0.35, 1.0, 0.82), "Bark": (0.3, 0.22, 0.16),
           "Leaf": (0.33, 0.55, 0.42), "Wood": (0.42, 0.29, 0.18), "Metal": (0.55, 0.48, 0.36), "Flora": (0.45, 0.6, 0.3),
           "Lamp": (1.0, 0.68, 0.32), "Cloth": (0.7, 0.25, 0.18)}
M = {name: i for i, name in enumerate(MATS)}


# ---------------------------------------------------------------- geometry helpers (each returns a fresh bmesh)

def grid_box(size, cuts=5, rounding=0.15):
    """A subdivided box with rounded edges (radius `rounding`), centred on the origin."""
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=cuts, use_grid_fill=True)
    h = Vector(size) / 2
    r = min(rounding, h.x * 0.95, h.y * 0.95, h.z * 0.95)
    for v in bm.verts:
        p = Vector((v.co.x * size[0], v.co.y * size[1], v.co.z * size[2]))
        inner = Vector((max(-h.x + r, min(h.x - r, p.x)), max(-h.y + r, min(h.y - r, p.y)), max(-h.z + r, min(h.z - r, p.z))))
        d = p - inner
        v.co = inner + d.normalized() * r if d.length > 1e-6 else p
    return bm


def blob(radii, subdiv=3):
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=1.0)
    for v in bm.verts:
        v.co = Vector((v.co.x * radii[0], v.co.y * radii[1], v.co.z * radii[2]))
    return bm


def tube(path, radii, segs=8):
    """A tube along `path` (points) with a radius per point, capped at the top."""
    bm = bmesh.new()
    rings = []
    for i, (p, r) in enumerate(zip(path, radii)):
        p = Vector(p)
        d = (Vector(path[min(i + 1, len(path) - 1)]) - Vector(path[max(i - 1, 0)])).normalized()
        side = d.cross(Vector((0, 1, 0)) if abs(d.y) < 0.9 else Vector((1, 0, 0))).normalized()
        up = side.cross(d).normalized()
        rings.append([bm.verts.new(p + (side * math.cos(2 * math.pi * k / segs) + up * math.sin(2 * math.pi * k / segs)) * r) for k in range(segs)])
    for a, b in zip(rings, rings[1:]):
        for k in range(segs):
            bm.faces.new((a[k], a[(k + 1) % segs], b[(k + 1) % segs], b[k]))
    bm.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def displace(bm, amp, scale, seed):
    """Weathering: every vertex moves along its normal by two octaves of noise."""
    bm.normal_update()
    off = Vector((seed * 17.31, seed * -9.13, seed * 5.71))
    moves = []
    for v in bm.verts:
        q = v.co * scale + off
        n = noise.noise(q) + 0.5 * noise.noise(q * 2.3 + Vector((3.1, 1.7, 0.4)))
        moves.append((v, v.normal * amp * n))
    for v, d in moves:
        v.co += d
    return bm


def move(bm, offset=(0, 0, 0), rot_z=0.0, rot_x=0.0, rot_y=0.0):
    for v in bm.verts:
        p = v.co.copy()
        if rot_x:
            p = Vector((p.x, p.y * math.cos(rot_x) - p.z * math.sin(rot_x), p.y * math.sin(rot_x) + p.z * math.cos(rot_x)))
        if rot_y:
            p = Vector((p.x * math.cos(rot_y) + p.z * math.sin(rot_y), p.y, -p.x * math.sin(rot_y) + p.z * math.cos(rot_y)))
        if rot_z:
            p = Vector((p.x * math.cos(rot_z) - p.y * math.sin(rot_z), p.x * math.sin(rot_z) + p.y * math.cos(rot_z), p.z))
        v.co = p + Vector(offset)
    return bm


def shape(bm, taper=1.0, lean=0.0):
    """Narrows toward the top (`taper` = top scale) and bends the top downwind (+X) by `lean` metres."""
    zs = [v.co.z for v in bm.verts]
    z0, z1 = min(zs), max(zs)
    for v in bm.verts:
        t = (v.co.z - z0) / max(1e-6, z1 - z0)
        k = 1.0 + (taper - 1.0) * t
        v.co.x = v.co.x * k + lean * t * t
        v.co.y *= k
    return bm


def sit(bm, sink=0.08):
    """Puts the piece on the ground: lowest point at -sink, anything below flattened."""
    z0 = min(v.co.z for v in bm.verts)
    for v in bm.verts:
        v.co.z -= z0 + sink
    return bm


def paint(bm, mat, where=None):
    for f in bm.faces:
        if where is None or where(f):
            f.material_index = M[mat]
    return bm


def tops(threshold=0.55, cover=0.0):
    """Upward faces; with `cover` < 1 only a noisy patch of them (cover = share of the top that is moss)."""
    cut = 0.6 - 1.2 * cover
    return lambda f: f.normal.z > threshold and (cover >= 1.0 or noise.noise(f.calc_center_median() * 1.6 + Vector((2.0, 5.0, 1.0))) > cut)


def carve(bm, where, depth=0.04):
    """Rune channel: the chosen faces become Rune and sink into the stone."""
    bm.normal_update()
    faces = [f for f in bm.faces if where(f)]
    verts = {v for f in faces for v in f.verts}
    for f in faces:
        f.material_index = M["Rune"]
    for v in verts:
        v.co -= v.normal * depth
    return bm


# ---------------------------------------------------------------- objects

MATERIALS = {}


def material(name):
    if name not in MATERIALS:
        m = bpy.data.materials.new(name)
        m.diffuse_color = (*PREVIEW[name], 1.0)
        MATERIALS[name] = m
    return MATERIALS[name]


def make(name, parts, parent=None, origin=(0, 0, 0), tint=None, tints=None):
    """One mesh object from bmesh parts; material slots only for the materials it uses; box-projected UVs (Rune faces
    get a strip along their height for the glyph texture) and baked shade in vertex colours (times `tint(p, n)` if given;
    T65: `tints` gives a material slot its own)."""
    combined = bmesh.new()
    for bm in parts:
        tmp = bpy.data.meshes.new("tmp")
        bm.to_mesh(tmp)
        combined.from_mesh(tmp)
        bpy.data.meshes.remove(tmp)
        bm.free()
    origin = Vector((-origin[0], -origin[1], origin[2]))   # turned with the piece (see the module notes)
    for v in combined.verts:
        v.co = Vector((-v.co.x, -v.co.y, v.co.z)) - origin
    combined.normal_update()
    used = sorted({f.material_index for f in combined.faces})
    remap = {old: new for new, old in enumerate(used)}
    for f in combined.faces:
        f.material_index = remap[f.material_index]

    uv = combined.loops.layers.uv.new("UVMap")
    col = combined.loops.layers.color.new("Col")
    zs = [v.co.z for v in combined.verts]
    z0, z1 = min(zs), max(zs)
    rune = used.index(M["Rune"]) if M["Rune"] in used else -1
    rune_verts = [v.co for f in combined.faces if f.material_index == rune for v in f.verts]
    across0 = sum(c.x + c.y for c in rune_verts) / len(rune_verts) if rune_verts else 0.0
    for f in combined.faces:
        n = f.normal
        ax = max(range(3), key=lambda i: abs(n[i]))
        for loop in f.loops:
            p = loop.vert.co
            if f.material_index == rune:
                loop[uv].uv = (p.z * 0.8, 0.5 + (p.x + p.y - across0) * 1.4)
            elif ax == 2:
                loop[uv].uv = (p.x * 0.5, p.y * 0.5)
            elif ax == 1:
                loop[uv].uv = (p.x * 0.5, p.z * 0.5)
            else:
                loop[uv].uv = (p.y * 0.5, p.z * 0.5)
            h = (p.z - z0) / max(1e-6, z1 - z0)
            grain = 0.08 * noise.noise(p * 3.7)
            shade = max(0.0, min(1.0, 0.62 + 0.38 * min(1.0, h * 1.6 + 0.15) + grain))   # darker at the foot: cheap ground contact
            own = tints.get(MATS[used[f.material_index]]) if tints else None
            t = (own or tint)(p, f.normal) if (own or tint) else (1.0, 1.0, 1.0)
            # a fourth value is the alpha (T65: how clear EG/Surface's ice is there); else 1
            loop[col] = (min(1.0, shade * t[0]), min(1.0, shade * t[1]), min(1.0, shade * t[2]), t[3] if len(t) > 3 else 1.0)

    mesh = bpy.data.meshes.new(name)
    combined.to_mesh(mesh)
    combined.free()
    for i in used:
        mesh.materials.append(material(MATS[i]))
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = origin
    if parent is not None:
        obj.parent = parent
        obj.location = Vector(origin) - parent.matrix_world.translation
    bpy.context.view_layer.update()
    return obj


# ---------------------------------------------------------------- kit pieces

def monolith(seed, height, width, depth, lean):
    rng = random.Random(seed)
    bm = grid_box((width, depth, height), cuts=8, rounding=min(width, depth) * 0.22)
    move(bm, (0, 0, height / 2))
    shape(bm, taper=0.72, lean=lean)
    # A wind-cut notch near the top, then weathering.
    for v in bm.verts:
        if v.co.z > height * 0.82 and v.co.x > 0:
            v.co.z -= (v.co.z - height * 0.82) * 0.55 * rng.uniform(0.6, 1.0)
    displace(bm, 0.06, 1.6, seed)
    displace(bm, 0.025, 5.0, seed + 1)
    paint(bm, "Stone")
    paint(bm, "Moss", tops(0.6, 0.6))
    carve(bm, lambda f: f.calc_center_median().y > depth * 0.28 and abs(f.calc_center_median().x - lean * 0.25) < width * 0.17
          and height * 0.22 < f.calc_center_median().z < height * 0.78)
    sit(bm)
    make(f"Monolith_{'ABC'[seed % 3]}", [bm])


def steps(seed):
    rng = random.Random(seed)
    parts = []
    for i, (w, d) in enumerate(((3.4, 1.5), (2.8, 1.2), (2.1, 1.0))):
        bm = grid_box((w, d, 0.32), cuts=11, rounding=0.15)   # fine enough that moss patches have soft edges
        for v in bm.verts:   # no straight edges: the outline wanders
            v.co.x += 0.14 * noise.noise(Vector((v.co.y * 1.3, seed + i, 0.5)))
            v.co.y += 0.12 * noise.noise(Vector((v.co.x * 1.1, seed - i, 1.5)))
        move(bm, (rng.uniform(-0.15, 0.15), -i * 0.55, 0.16 + i * 0.27), rot_z=rng.uniform(-0.12, 0.12), rot_x=rng.uniform(-0.04, 0.04))
        displace(bm, 0.045, 2.2, seed + i)
        paint(bm, "Stone")
        paint(bm, "Moss", tops(0.75, 0.55))
        parts.append(bm)
    for k in range(5):   # grass tufts spilling over the edges
        tuft = blob((rng.uniform(0.18, 0.3), rng.uniform(0.14, 0.22), 0.1), subdiv=2)
        move(tuft, (rng.uniform(-1.5, 1.5), rng.uniform(0.5, 0.75), rng.uniform(0.25, 0.35)))
        displace(tuft, 0.05, 6.0, seed + 10 + k)
        parts.append(paint(tuft, "Moss"))
    make(f"Steps_{'AB'[seed % 2]}", parts)


def ruin_wall(seed):
    rng = random.Random(seed)
    parts = []
    x = -2.0
    heights = [2.3, 1.9, 1.4, 0.8]
    for i, top in enumerate(heights):
        w = rng.uniform(0.9, 1.15)
        z = 0.0
        while z < top:
            h = min(rng.uniform(0.45, 0.62), top - z + 0.2)
            bw = w * rng.uniform(0.85, 1.0)
            bm = grid_box((bw, 0.7 * rng.uniform(0.85, 1.0), h), cuts=7, rounding=0.14)
            move(bm, (x + w / 2 + rng.uniform(-0.06, 0.06), rng.uniform(-0.08, 0.08), z + h / 2),
                 rot_z=rng.uniform(-0.12, 0.12), rot_x=rng.uniform(-0.05, 0.05), rot_y=rng.uniform(-0.06, 0.06))
            displace(bm, 0.05, 2.6, seed + i * 10 + int(z * 10))
            paint(bm, "Stone")
            if z + h >= top - 0.05:   # only the wall's crown gathers moss, in patches
                paint(bm, "Moss", tops(0.7, 0.45))
            parts.append(bm)
            z += h
        x += w + 0.02
    rubble = blob((0.45, 0.4, 0.25), subdiv=2)
    move(rubble, (x + 0.3, 0.6, 0.1))
    parts.append(paint(displace(rubble, 0.08, 2.5, seed + 99), "Stone"))
    keystone = parts[1]
    carve(keystone, lambda f: f.normal.y > 0.7, depth=0.03)
    make("RuinWall", parts)


def ruin_arch(seed):
    rng = random.Random(seed)
    parts = []
    for side in (-1, 1):
        z = 0.0
        while z < 2.6:
            h = rng.uniform(0.5, 0.65)
            bm = grid_box((0.75, 0.7, h), cuts=4, rounding=0.14)
            move(bm, (side * 1.35, 0, z + h / 2), rot_z=rng.uniform(-0.12, 0.12), rot_y=rng.uniform(-0.05, 0.05))
            parts.append(paint(displace(bm, 0.05, 2.6, seed + int(z * 10) + side), "Stone"))
            z += h
    # The arch: voussoirs on a half circle, the right half fallen.
    n = 7
    for k in range(n):
        a = math.pi * (k + 0.5) / n
        if a < math.pi * 0.42:
            continue
        bm = grid_box((0.62, 0.7, 0.42), cuts=4, rounding=0.12)
        move(bm, (0, 0, 0), rot_y=-(a - math.pi / 2))
        move(bm, (-math.cos(a) * 1.35, 0, 2.6 + math.sin(a) * 0.9))
        parts.append(paint(displace(bm, 0.025, 3.0, seed + 40 + k), "Stone"))
    carve(parts[-1], lambda f: f.normal.y > 0.6, depth=0.03)
    for k in range(3):
        rubble = blob((rng.uniform(0.25, 0.4), rng.uniform(0.25, 0.4), 0.22), subdiv=2)
        move(rubble, (rng.uniform(0.6, 1.6), rng.uniform(-0.6, 0.6), 0.12))
        parts.append(paint(displace(rubble, 0.06, 3.0, seed + 70 + k), "Stone"))
    for bm in parts:
        paint(bm, "Moss", tops(0.8, 0.35))
    make("RuinArch", parts)


def boulder(seed, radii, rune=True):
    bm = blob(radii, subdiv=3)
    move(bm, (0, 0, radii[2] * 0.85))
    displace(bm, 0.12 * max(radii), 1.4, seed)
    displace(bm, 0.035, 4.5, seed + 1)
    paint(bm, "Stone")
    paint(bm, "Moss", tops(0.78, 0.5))
    if rune:   # a glowing crack running down the camera side: this one can be broken
        carve(bm, lambda f: f.normal.y > 0.35 and abs(f.calc_center_median().x - 0.15 * math.sin(f.calc_center_median().z * 5)) < 0.09, depth=0.05)
    return sit(bm)


def rock():
    make("Rock", [boulder(5, (0.82, 0.74, 0.62))])


def rock_broken():
    rng = random.Random(6)
    parts = []
    for k in range(6):
        a = k / 6 * math.pi * 2 + rng.uniform(-0.3, 0.3)
        r = rng.uniform(0.35, 0.8)
        frag = boulder(60 + k, (rng.uniform(0.2, 0.34), rng.uniform(0.18, 0.3), rng.uniform(0.14, 0.22)), rune=k % 3 == 0)
        move(frag, (math.cos(a) * r, math.sin(a) * r, 0), rot_z=rng.uniform(0, 6.28))
        parts.append(frag)
    make("Rock_Broken", parts)


def trunk_path(height, lean, seed):
    rng = random.Random(seed)
    pts, radii = [], []
    for i in range(7):
        t = i / 6
        pts.append((lean * t * t + rng.uniform(-0.04, 0.04), rng.uniform(-0.04, 0.04), height * t))
        radii.append(0.32 * (1 - t) + 0.1 * t + (0.1 if i == 0 else 0))
    return pts, radii


def tree():
    rng = random.Random(7)
    pts, radii = trunk_path(3.2, 0.9, 7)
    parts = [paint(displace(tube(pts, radii, segs=9), 0.03, 4.0, 7), "Bark")]
    for k, (z, dx) in enumerate(((1.9, 0.6), (2.5, -0.4))):   # two branches, the long one downwind
        base = (pts[3][0] * (z / 1.6), 0, z)
        tip = (base[0] + dx * 1.6 + 0.5, rng.uniform(-0.3, 0.3), z + 0.7)
        parts.append(paint(tube([base, tip], [0.12, 0.05], segs=6), "Bark"))
    clumps = ((0.9, 0.0, 3.45, 0.95), (1.75, 0.3, 3.15, 0.7), (0.15, -0.25, 3.05, 0.65), (1.35, -0.4, 3.8, 0.6),
              (0.55, 0.45, 3.85, 0.55), (2.3, -0.1, 3.0, 0.5), (-0.3, 0.2, 3.5, 0.45))
    for k, (x, y, z, r) in enumerate(clumps):
        clump = blob((r * 1.3, r, r * 0.7), subdiv=3)
        move(clump, (x, y, z))
        parts.append(paint(displace(clump, 0.14, 2.2, 20 + k), "Leaf"))
    roots = blob((0.55, 0.5, 0.18), subdiv=2)
    parts.append(paint(displace(roots, 0.07, 3.0, 30), "Bark"))
    make("Tree", parts, tint=foliage)


def tree_broken():
    pts, radii = trunk_path(3.2, 0.9, 7)
    stump = tube(pts[:2] + [(pts[1][0] + 0.05, 0, 0.75)], radii[:3], segs=9)
    for v in stump.verts:   # a jagged break
        if v.co.z > 0.6:
            v.co.z += 0.18 * noise.noise(v.co * 9.0)
    parts = [paint(displace(stump, 0.03, 4.0, 8), "Bark")]
    log = tube([(0.4, 0.3, 0.22), (1.6, 0.6, 0.24), (2.8, 0.75, 0.2)], [0.26, 0.2, 0.14], segs=8)
    parts.append(paint(displace(log, 0.025, 4.0, 9), "Bark"))
    for k, (x, y) in enumerate(((3.0, 0.9), (2.4, 0.2))):
        clump = blob((0.6, 0.5, 0.35), subdiv=2)
        move(clump, (x, y, 0.3))
        parts.append(paint(displace(clump, 0.1, 2.0, 40 + k), "Leaf"))
    roots = blob((0.55, 0.5, 0.18), subdiv=2)
    parts.append(paint(displace(roots, 0.07, 3.0, 30), "Bark"))
    make("Tree_Broken", parts, tint=foliage)


def foliage(p, n):
    """Leaves catch light on top and darken underneath; the wind bleaches their tops a little."""
    k = 0.72 + 0.28 * max(0.0, n.z) + 0.08 * noise.noise(p * 2.5)
    return (k * 1.05, k, k * 0.9) if n.z > 0.6 else (k, k, k)


def chest():
    w, d, h = 0.95, 0.62, 0.48
    body = grid_box((w, d, h), cuts=4, rounding=0.06)
    move(body, (0, 0, h / 2))
    shape(body, taper=0.9)
    displace(body, 0.012, 6.0, 11)
    paint(body, "Wood")
    parts = [body]
    for x in (-w * 0.32, w * 0.32):   # bronze bands
        band = grid_box((0.08, d * 1.04, h * 1.02), cuts=2, rounding=0.03)
        move(band, (x, 0, h / 2))
        shape(band, taper=0.9)
        parts.append(paint(displace(band, 0.006, 8.0, 12), "Metal"))
    lock = grid_box((0.2, 0.06, 0.22), cuts=2, rounding=0.04)
    move(lock, (0, d * 0.47, h * 0.62))
    parts.append(paint(lock, "Rune"))
    base = make("Chest", parts)

    # The lid: a half barrel, pivot on the back hinge (Blender -Y) so it can swing open.
    lid_parts = []
    segs, rings = 10, 6
    lid = bmesh.new()
    grid = []
    for i in range(rings + 1):
        x = -w / 2 + w * i / rings
        row = []
        for j in range(segs + 1):
            a = math.pi * j / segs
            row.append(lid.verts.new((x * 1.0, -math.cos(a) * d / 2 * 0.98, h + math.sin(a) * 0.22)))
        grid.append(row)
    for i in range(rings):
        for j in range(segs):
            lid.faces.new((grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1]))
    for i in (0, rings):   # end caps
        lid.faces.new(grid[i] if i else list(reversed(grid[i])))
    for i in range(rings):   # the flat underside: an open lid shows wood, not a hollow shell
        lid.faces.new((grid[i][0], grid[i][segs], grid[i + 1][segs], grid[i + 1][0]))
    bmesh.ops.recalc_face_normals(lid, faces=lid.faces)
    lid_parts.append(paint(displace(lid, 0.008, 6.0, 13), "Wood"))
    for x in (-w * 0.32, w * 0.32):
        hoop = bmesh.new()
        ring = [hoop.verts.new((x + dx, -math.cos(math.pi * j / segs) * (d / 2 + 0.012), h + math.sin(math.pi * j / segs) * 0.235))
                for dx in (-0.045, 0.045) for j in range(segs + 1)]
        for j in range(segs):
            hoop.faces.new((ring[j], ring[j + 1], ring[segs + 2 + j], ring[segs + 1 + j]))
        bmesh.ops.recalc_face_normals(hoop, faces=hoop.faces)
        lid_parts.append(paint(hoop, "Metal"))
    make("Lid", lid_parts, parent=base, origin=(0, -d / 2, h))


def meadow(p, n):
    """Grass colour drifts between lush and wind-dried patches; a little grain everywhere."""
    dry = max(0.0, min(1.0, 0.5 + 1.1 * noise.noise(p * 0.22 + Vector((7, 3, 0)))))
    k = 0.86 + 0.14 * noise.noise(p * 1.7)
    return (k * (1.0 + 0.3 * dry), k * (1.0 + 0.04 * dry), k * (1.0 - 0.3 * dry))


def ground(flat=False):
    """A 12 x 12 m meadow tile: low swells of grass and a few worn flagstones; flat at its border so tiles join.
    `flat`: no swells and no stones, for the ground round the boss arena (it lies just under the arena floor)."""
    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=24, y_segments=24, size=6.0)
    for v in bm.verts:
        edge = min(1.0, (6.0 - max(abs(v.co.x), abs(v.co.y))) / 1.5)
        v.co.z = 0.0 if flat else edge * (0.12 * noise.noise(v.co * 0.35 + Vector((4, 2, 0))) + 0.04 * noise.noise(v.co * 1.3))
    bm.normal_update()
    parts = [paint(bm, "Moss")]
    rng = random.Random(77)
    for k in range(0 if flat else 5):
        x, y = rng.uniform(-4.2, 4.2), rng.uniform(-4.2, 4.2)
        flag = blob((rng.uniform(0.55, 0.95), rng.uniform(0.45, 0.75), 0.035), subdiv=2)
        move(flag, (x, y, 0.03), rot_z=rng.uniform(0, 6.28))
        parts.append(paint(displace(flag, 0.03, 2.5, 80 + k), "Stone"))
    def tint(p, n):
        if p.z >= 0.06:
            return (1.0, 1.0, 1.0)
        edge = max(0.0, min(1.0, (6.0 - max(abs(p.x), abs(p.y))) / 1.5))
        t = meadow(p, n)
        return tuple(0.95 + (c - 0.95) * edge for c in t)
    make("Ground_Meadow_Flat" if flat else "Ground_Meadow", parts, tint=tint)


def stone(seed, radii, amp=0.1):
    """A weathered stone centred on the origin (rigid NPC parts)."""
    bm = blob(radii, subdiv=3)
    displace(bm, amp * max(radii), 1.8, seed)
    displace(bm, 0.02, 5.0, seed + 1)
    return paint(bm, "Stone")


def eyes(at, gap, size=0.05):
    pair = []
    for side in (-1, 1):
        e = paint(blob((size, size * 0.6, size * 0.7), subdiv=1), "Rune")
        pair.append(move(e, (at[0] + side * gap, at[1], at[2])))
    return pair


# NPCs face Blender -Y (Unity +Z), like the mages. Parts are authored in place; each part's pivot is its centre.

def npc_brute():
    body = boulder(81, (0.55, 0.45, 0.6), rune=False)
    paint(body, "Moss", tops(0.85, 0.5))
    root = make("Npc_Brute", [body])
    head = move(stone(82, (0.27, 0.25, 0.23)), (0, -0.02, 1.36))
    make("Head", [head] + eyes((0, -0.25, 1.4), 0.1, 0.07), parent=root, origin=(0, -0.02, 1.36))
    for side, name in ((-1, "Fist.L"), (1, "Fist.R")):
        fist = move(stone(83 + side, (0.22, 0.24, 0.22)), (side * 0.7, -0.12, 0.42))
        make(name, [fist], parent=root, origin=(side * 0.7, -0.12, 0.42))


def npc_seer():
    base = boulder(91, (0.42, 0.42, 0.16), rune=False)
    root = make("Npc_Seer", [base])
    crystal = grid_box((0.56, 0.46, 1.3), cuts=4, rounding=0.14)
    move(crystal, (0, 0, 1.3))
    shape(crystal, taper=0.35)
    displace(crystal, 0.02, 4.0, 92)
    paint(crystal, "Stone")
    carve(crystal, lambda f: abs(f.calc_center_median().x) < 0.08 and f.normal.y < -0.3, depth=0.02)
    eye = move(paint(blob((0.1, 0.06, 0.1), subdiv=1), "Rune"), (0, -0.25, 1.55))
    make("Core", [crystal, eye], parent=root, origin=(0, 0, 1.3))
    for k, (x, z) in enumerate(((-0.48, 1.55), (0.48, 1.2))):
        shard = grid_box((0.18, 0.15, 0.55), cuts=2, rounding=0.05)
        shape(shard, taper=0.3)
        move(shard, (x, 0, z))
        paint(displace(shard, 0.01, 6.0, 93 + k), "Stone")
        make(f"Shard.{'AB'[k]}", [shard], parent=root, origin=(x, 0, z))


def npc_ram():
    body = grid_box((0.8, 1.15, 0.62), cuts=4, rounding=0.22)
    move(body, (0, 0, 0.45))
    displace(body, 0.05, 2.5, 101)
    paint(body, "Stone")
    paint(body, "Moss", tops(0.8, 0.5))
    root = make("Npc_Ram", [body])
    head = (0, -0.55, 0.62)
    horns = []
    for side in (-1, 1):
        pts = [(head[0] + side * (0.18 + 0.3 * math.sin(t * 2.4)), head[1] - 0.1 - 0.35 * math.sin(t * 1.6), head[2] + 0.25 * math.cos(t * 2.4) + 0.1 * t)
               for t in (0, 0.25, 0.5, 0.75, 1.0)]
        horns.append(paint(tube(pts, [0.16, 0.14, 0.12, 0.09, 0.04], segs=8), "Stone"))
    make("Horn", horns + eyes((0, -0.83, 0.64), 0.16, 0.065), parent=root, origin=head)


# ---------------------------------------------------------------- the detail layer (T56, SPEC-v3 §9.1)

def closed(bm):
    """Fills a part's open rings (a tube's start), so no end shows a hole."""
    bmesh.ops.holes_fill(bm, edges=[e for e in bm.edges if e.is_boundary], sides=0)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def authored(v):
    """A point or a normal back in the frame the piece was authored in (make() has turned it 180 degrees about Z)."""
    return Vector((-v.x, -v.y, v.z))


def heightfield(size, cells, height_at):
    """A skin of snow, ash or lava crust (T65, T67): a grid `size` metres across (x, y) in `cells` quads, raised to height_at(x, y); where that is below 0
    it sinks out of sight, and a quad wholly sunk is dropped (no hidden underside, no hidden margin: a level's collision
    and edge checks read the piece's vertices)."""
    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=cells[0], y_segments=cells[1], size=0.5)
    for v in bm.verts:
        x, y = v.co.x * size[0], v.co.y * size[1]
        v.co = Vector((x, y, height_at(x, y)))
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if all(v.co.z < -0.025 for v in f.verts)], context="FACES")
    bm.normal_update()
    return bm


def blade(base, height, width, lean_dir, lean, twist, segs=3):
    """A grass blade: a flat three-sided prism narrowing to a point and bending `lean` metres along `lean_dir`. Three
    sides, so it shows from every side under the game's back-face culling."""
    bm = bmesh.new()
    rings = []
    ct, st = math.cos(twist), math.sin(twist)
    for i in range(segs + 1):
        t = i / segs
        c = Vector((base[0] + lean_dir[0] * lean * t * t, base[1] + lean_dir[1] * lean * t * t, base[2] + height * t))
        if i == segs:
            rings.append([bm.verts.new(c)])
            break
        w = width * (1.0 - t) ** 0.7
        ring = []
        for k in range(3):
            a = 2 * math.pi * k / 3
            lx, ly = math.cos(a) * w, math.sin(a) * w * 0.3
            ring.append(bm.verts.new(c + Vector((lx * ct - ly * st, lx * st + ly * ct, 0.0))))
        rings.append(ring)
    for a, b in zip(rings, rings[1:]):
        for k in range(3):
            if len(b) == 1:
                bm.faces.new((a[k], a[(k + 1) % 3], b[0]))
            else:
                bm.faces.new((a[k], a[(k + 1) % 3], b[(k + 1) % 3], b[k]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def lin(colour):
    """A colour for the vertices of a Flora piece: the FBX stores them as sRGB and Unity reads them as linear, so a colour
    meant to show as it is gets the gamma taken off first (shade multipliers near 1 hardly change; real colours do)."""
    return tuple(max(0.0, c) ** 2.2 for c in colour)


def grass_colour(height):
    """Deep green at the root, wind-bleached straw at the tips (the Flora material is white: the vertices carry it)."""
    def tint(p, n):
        t = max(0.0, min(1.0, p.z / height)) ** 1.4
        k = 1.0 + 0.12 * noise.noise(p * 4.0)
        root, tip = (0.3, 0.5, 0.2), (0.78, 0.76, 0.46)
        return lin(tuple(k * (r + (q - r) * t) for r, q in zip(root, tip)))
    return tint


def grass_clump(seed, blades, radius, height):
    """A tuft of blades leaning out and downwind, the outer ones shorter. Under 0.4 m: no collision (AC-V3)."""
    rng = random.Random(seed)
    parts = []
    for k in range(blades):
        a, r = rng.uniform(0, 2 * math.pi), radius * math.sqrt(rng.random())
        x, y = math.cos(a) * r, math.sin(a) * r
        out = Vector((x, y)).normalized() if r > 1e-3 else Vector((1.0, 0.0))
        lean_dir = (out * 0.6 + Vector((1.0, 0.0)) * 0.4).normalized()
        h = height * rng.uniform(0.55, 1.0) * (1.0 - 0.35 * r / radius)
        parts.append(paint(blade((x, y, -0.02), h, rng.uniform(0.022, 0.036), lean_dir, h * rng.uniform(0.25, 0.5), rng.uniform(0, math.pi)), "Flora"))
    make(f"GrassClump_{'ABC'[seed % 3]}", parts, tint=grass_colour(height))


def flowers():
    """Heather purple, gorse yellow and a white one on thin stems, leaves at their foot."""
    rng = random.Random(21)
    parts, heads = [], []
    colours = [(0.62, 0.38, 0.78), (0.95, 0.84, 0.32), (0.92, 0.92, 0.88), (0.7, 0.42, 0.84)]
    for k in range(11):
        a, r = rng.uniform(0, 2 * math.pi), 0.3 * math.sqrt(rng.random())
        x, y = math.cos(a) * r, math.sin(a) * r
        h = rng.uniform(0.18, 0.3)
        tip = (x + rng.uniform(-0.04, 0.04) + 0.03, y + rng.uniform(-0.04, 0.04), h)
        stem = tube([(x, y, -0.02), ((x + tip[0]) / 2, (y + tip[1]) / 2, h * 0.55), tip], [0.009, 0.008, 0.006], segs=4)
        parts.append(paint(stem, "Flora"))
        head = blob((0.065, 0.065, 0.035), subdiv=1)
        move(head, tip)
        parts.append(paint(displace(head, 0.006, 20.0, 30 + k), "Flora"))
        heads.append((Vector(tip), colours[k % len(colours)]))
    for k in range(4):
        leaf = blob((0.07, 0.03, 0.012), subdiv=1)
        move(leaf, (rng.uniform(-0.12, 0.12), rng.uniform(-0.12, 0.12), 0.02), rot_z=rng.uniform(0, 6.28))
        parts.append(paint(leaf, "Flora"))
    green = (0.34, 0.52, 0.24)

    def tint(p, n):
        q = Vector((-p.x, -p.y, p.z))   # back to the authored frame (make() has turned the piece)
        for c, col in heads:
            if (q - c).length < 0.08:
                return lin(col)
        return lin(green)
    make("Flowers", parts, tint=tint)


def gravel():
    """Loose pebbles in a patch, the big ones in the middle."""
    rng = random.Random(23)
    parts = []
    for k in range(16):
        a, r = rng.uniform(0, 2 * math.pi), math.sqrt(rng.random())
        x, y = math.cos(a) * r * 0.75, math.sin(a) * r * 0.5
        s = rng.uniform(0.04, 0.12) * (1.15 - 0.5 * r)
        pebble = blob((s * rng.uniform(1.0, 1.5), s, s * rng.uniform(0.45, 0.7)), subdiv=2)
        move(pebble, (x, y, s * 0.3), rot_z=rng.uniform(0, 6.28))
        parts.append(paint(displace(pebble, s * 0.25, 9.0, 50 + k), "Stone"))
    make("Gravel", parts)


def bush():
    """Foliage lobes on a few twigs, waist high; green in the vertices, lighter on top."""
    rng = random.Random(25)
    parts = []
    for k in range(4):
        a = k / 4 * 2 * math.pi + rng.uniform(-0.4, 0.4)
        twig = tube([(0, 0, -0.03), (math.cos(a) * 0.25, math.sin(a) * 0.25, 0.35), (math.cos(a) * 0.45, math.sin(a) * 0.45, 0.55)], [0.05, 0.035, 0.02], segs=5)
        parts.append(paint(twig, "Bark"))
    lobes = ((0.0, 0.0, 0.62, 0.5), (0.42, 0.18, 0.48, 0.38), (-0.4, 0.22, 0.45, 0.36), (0.15, -0.38, 0.42, 0.36), (-0.25, -0.3, 0.38, 0.32), (0.5, -0.2, 0.3, 0.28))
    for k, (x, y, z, r) in enumerate(lobes):
        lobe = blob((r * 1.15, r, r * 0.8), subdiv=3)
        move(lobe, (x, y, z))
        parts.append(paint(displace(lobe, 0.08, 3.0, 60 + k), "Flora"))

    def tint(p, n):
        k = 0.72 + 0.28 * max(0.0, n.z) + 0.08 * noise.noise(p * 2.5)
        return lin((0.3 * k, 0.48 * k, 0.22 * k))
    make("Bush", parts, tint=tint)


def broken_column():
    """A fluted column on its plinth, broken off at a man's height; one drum lies beside it."""
    plinth = grid_box((1.05, 1.05, 0.3), cuts=5, rounding=0.1)
    move(plinth, (0, 0, 0.15), rot_z=0.12)
    displace(plinth, 0.03, 3.0, 80)
    paint(plinth, "Stone")
    paint(plinth, "Moss", tops(0.7, 0.4))
    segs, n = 14, 7
    shaft = tube([(0, 0, 0.28 + 1.4 * i / (n - 1)) for i in range(n)], [0.36 - 0.03 * i / (n - 1) for i in range(n)], segs=segs)
    for v in shaft.verts:
        k = 1.0 - 0.06 * max(0.0, math.cos(math.atan2(v.co.y, v.co.x) * 8))   # the flutes
        v.co.x *= k
        v.co.y *= k
        if v.co.z > 1.45:   # the break
            v.co.z += 0.22 * noise.noise(Vector((v.co.x * 6, v.co.y * 6, 3.0))) - (0.1 if v.co.x > 0 else 0.0)
    displace(shaft, 0.012, 6.0, 81)
    paint(shaft, "Stone")
    paint(shaft, "Moss", tops(0.5, 0.7))
    drum = closed(tube([(0, -0.3, 0), (0, 0.3, 0)], [0.34, 0.33], segs=segs))
    move(drum, (0.95, 0.35, 0.3), rot_z=0.5)
    displace(drum, 0.015, 5.0, 82)
    paint(drum, "Stone")
    paint(drum, "Moss", tops(0.75, 0.35))
    make("BrokenColumn", [plinth, shaft, drum])


def fence():
    """Two bays of an old fence: three leaning posts, the second bay's top rail broken and hanging."""
    rng = random.Random(29)
    parts = []
    posts = [(-1.2, 0.0, 1.05), (0.0, 0.08, 1.15), (1.2, -0.05, 0.95)]
    for k, (x, y, h) in enumerate(posts):
        lean = rng.uniform(-0.08, 0.08)
        post = tube([(x, y, -0.05), (x + lean * 0.5, y, h * 0.5), (x + lean, y + rng.uniform(-0.03, 0.03), h)], [0.075, 0.068, 0.06], segs=6)
        parts.append(paint(displace(post, 0.012, 7.0, 90 + k), "Wood"))
    for k, z in enumerate((0.38, 0.82)):
        rail = closed(tube([(-1.32, 0.06, z), (0.0, 0.14, z + 0.03)], [0.045, 0.042], segs=5))
        parts.append(paint(displace(rail, 0.01, 6.0, 95 + k), "Wood"))
    rail = closed(tube([(0.0, 0.12, 0.4), (1.25, 0.05, 0.36)], [0.045, 0.042], segs=5))
    parts.append(paint(displace(rail, 0.01, 6.0, 97), "Wood"))
    hanging = closed(tube([(0.02, 0.12, 0.84), (0.75, 0.15, 0.25)], [0.044, 0.04], segs=5))
    parts.append(paint(displace(hanging, 0.01, 6.0, 98), "Wood"))
    make("Fence", parts)


def lantern():
    """A wooden post with an arm, an iron lantern hanging from it, its flame lit (the market's Lamp)."""
    parts = []
    post = tube([(0, 0, -0.05), (0.03, 0, 1.0), (0.05, 0.02, 2.05)], [0.085, 0.075, 0.065], segs=7)
    parts.append(paint(displace(post, 0.012, 6.0, 100), "Wood"))
    parts.append(paint(closed(tube([(0.02, 0.0, 1.92), (0.5, 0.02, 1.98)], [0.04, 0.035], segs=5)), "Wood"))
    hook = (0.46, 0.02, 1.95)
    cap = blob((0.13, 0.13, 0.07), subdiv=2)
    move(cap, (hook[0], hook[1], 1.72))
    floor = blob((0.11, 0.11, 0.04), subdiv=2)
    move(floor, (hook[0], hook[1], 1.38))
    parts += [paint(cap, "Metal"), paint(floor, "Metal")]
    for k in range(4):
        a = k * math.pi / 2 + math.pi / 4
        x, y = hook[0] + math.cos(a) * 0.1, hook[1] + math.sin(a) * 0.1
        parts.append(paint(tube([(x, y, 1.4), (x, y, 1.7)], [0.012, 0.012], segs=4), "Metal"))
    parts.append(paint(tube([(hook[0], hook[1], 1.77), hook], [0.01, 0.01], segs=4), "Metal"))
    flame = blob((0.07, 0.07, 0.11), subdiv=2)
    move(flame, (hook[0], hook[1], 1.55))
    parts.append(paint(flame, "Lamp"))
    make("Lantern", parts)


def banner():
    """A tall pole, a crossbar and a long cloth with a swallowtail hem, rippled as if the wind had just left it."""
    parts = []
    pole = tube([(0, 0, -0.05), (0.02, 0.0, 1.6), (0.0, 0.0, 3.2)], [0.065, 0.058, 0.05], segs=7)
    parts.append(paint(displace(pole, 0.01, 6.0, 110), "Wood"))
    parts.append(paint(closed(tube([(-0.05, 0.0, 3.0), (0.95, 0.0, 3.0)], [0.035, 0.035], segs=5)), "Wood"))
    finial = blob((0.07, 0.07, 0.1), subdiv=2)
    move(finial, (0.0, 0.0, 3.26))
    parts.append(paint(finial, "Metal"))
    cloth = grid_box((0.8, 0.03, 1.4), cuts=6, rounding=0.012)
    move(cloth, (0.48, 0.06, 3.0 - 0.72))
    for v in cloth.verts:
        t = (3.0 - v.co.z) / 1.4   # 0 at the bar, 1 at the hem
        v.co.y += 0.09 * math.sin(v.co.x * 7.0 + t * 2.0) * t + 0.04 * noise.noise(v.co * 3.0)
        if t > 0.8:   # the swallowtail: the hem's middle cut up
            v.co.z += 0.32 * max(0.0, 1.0 - abs(v.co.x - 0.48) / 0.18) * (t - 0.8) / 0.2
    parts.append(paint(cloth, "Cloth"))
    make("Banner", parts)


def cliff(seed, width, height, depth):
    """A run of boulders that closes the corridor's edge (T57 places them): lower at its ends, moss on top, no runes (on
    a rock a rune means it breaks)."""
    rng = random.Random(seed)
    parts = []
    n = 5
    for k in range(n):
        t = k / (n - 1) - 0.5
        r = (rng.uniform(0.75, 1.05) * height * 0.5, rng.uniform(0.7, 1.0) * depth * 0.5, rng.uniform(0.6, 1.0) * height * 0.55)
        if k in (0, n - 1):
            r = (r[0] * 0.7, r[1] * 0.8, r[2] * 0.65)
        rock = blob(r, subdiv=3)
        move(rock, (t * width * 0.8, rng.uniform(-0.2, 0.2) * depth, r[2] * 0.75 - 0.1), rot_z=rng.uniform(-0.3, 0.3))
        displace(rock, 0.18 * max(r), 1.1, seed * 10 + k)
        displace(rock, 0.05, 3.5, seed * 10 + k + 5)
        paint(rock, "Stone")
        paint(rock, "Moss", tops(0.7, 0.45))
        parts.append(rock)
    make(f"Cliff_{'AB'[seed % 2]}", parts)


DETAIL = [lambda: grass_clump(0, 30, 0.3, 0.32), lambda: grass_clump(1, 40, 0.42, 0.36), lambda: grass_clump(2, 22, 0.24, 0.28), flowers, gravel,
          bush, broken_column, fence, lantern, banner, lambda: cliff(0, 5.0, 2.8, 2.6), lambda: cliff(1, 4.2, 3.3, 2.4)]


PIECES = [lambda: monolith(0, 4.2, 1.2, 0.8, 0.35), lambda: monolith(1, 5.6, 1.4, 0.9, 0.5), lambda: monolith(2, 3.0, 1.6, 1.0, 0.2),
          lambda: steps(0), lambda: steps(1), lambda: ruin_wall(3), lambda: ruin_arch(4), rock, rock_broken, tree, tree_broken, chest,
          ground, lambda: ground(flat=True), npc_brute, npc_seer, npc_ram] + DETAIL


def boxiness(objs):
    """The AC-V9 measure MapBaker.IsBoxy applies: share of area on faces looking along an axis, and on how many axes."""
    total, on = 0.0, [0.0, 0.0, 0.0]
    for o in objs:
        for p in o.data.polygons:
            total += p.area
            for a in range(3):
                if abs(p.normal[a]) > 0.9998:
                    on[a] += p.area
    return sum(on) / max(total, 1e-9)


def export(name):
    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, f"{name}.fbx")
    bpy.ops.export_scene.fbx(filepath=path, use_selection=False, object_types={"MESH", "EMPTY"}, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", use_mesh_modifiers=False, mesh_smooth_type="OFF", add_leaf_bones=False,
                             bake_anim=False, colors_type="SRGB",
                             bake_space_transform=True)   # axis change in the mesh: identity roots in Unity
    objs = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    tris = sum(len(p.vertices) - 2 for o in objs for p in o.data.polygons)
    lo = [min((o.matrix_world @ v.co)[i] for o in objs for v in o.data.vertices) for i in range(3)]
    hi = [max((o.matrix_world @ v.co)[i] for o in objs for v in o.data.vertices) for i in range(3)]
    print(f"EG_KIT {name}: objects={len(objs)} tris={tris} size={hi[0]-lo[0]:.2f}x{hi[1]-lo[1]:.2f}x{hi[2]-lo[2]:.2f} "
          f"axisAligned={boxiness(objs):.2f} -> {os.path.relpath(path, REPO)}")


if __name__ == "__main__":
    import sys
    only = set(sys.argv[sys.argv.index("--") + 1:]) if "--" in sys.argv else set()
    for build in PIECES:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        MATERIALS.clear()
        build()
        root = next(o for o in bpy.context.scene.objects if o.parent is None)
        if not only or root.name in only:
            export(root.name)

"""Builds the four element mages (mesh + armature + 6 actions) and exports FBX for Unity.

    blender --background --factory-startup --python ArtSource/blender/build_mages.py -- [--preview]

Output: ElementGuardians/Assets/_Project/Art/Models/Mages/Mage_<Element>.fbx (+ Build/Captures/mage_preview_*.png with --preview)
Conventions: 1 unit = 1 m, character faces -Y in Blender (+Z in Unity after export), pivot at the feet.
Material slot names (Robe, Cloth2, Trim, Mask, Glow, Stone, Wood) are remapped to URP materials by EG.EditorTools.MageImport.
"""
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(REPO, "ElementGuardians", "Assets", "_Project", "Art", "Models", "Mages")
PREVIEW = os.path.join(REPO, "Build", "Captures")
FPS = 30

SLOT_COLORS = {  # preview colours only; Unity uses its own materials
    "Fire": {"Robe": (0.42, 0.07, 0.05), "Cloth2": (0.13, 0.1, 0.1), "Trim": (0.78, 0.47, 0.2), "Mask": (0.86, 0.8, 0.68), "Glow": (1, 0.42, 0.1), "Stone": (0.5, 0.45, 0.4), "Wood": (0.24, 0.16, 0.1)},
    "Water": {"Robe": (0.05, 0.16, 0.33), "Cloth2": (0.55, 0.66, 0.74), "Trim": (0.8, 0.83, 0.88), "Mask": (0.92, 0.94, 0.97), "Glow": (0.2, 0.65, 1), "Stone": (0.5, 0.45, 0.4), "Wood": (0.24, 0.16, 0.1)},
    "Earth": {"Robe": (0.27, 0.21, 0.11), "Cloth2": (0.42, 0.23, 0.1), "Trim": (0.3, 0.29, 0.28), "Mask": (0.72, 0.6, 0.42), "Glow": (0.95, 0.7, 0.25), "Stone": (0.55, 0.5, 0.45), "Wood": (0.24, 0.16, 0.1)},
    "Air": {"Robe": (0.8, 0.81, 0.75), "Cloth2": (0.4, 0.58, 0.48), "Trim": (0.86, 0.74, 0.45), "Mask": (0.82, 0.9, 0.85), "Glow": (0.55, 1, 0.82), "Stone": (0.5, 0.45, 0.4), "Wood": (0.24, 0.16, 0.1)},
}

BONES = {  # name: (head, tail, parent)
    "root": ((0, 0, 0), (0, 0, 0.25), None),
    "hips": ((0, 0, 0.95), (0, 0, 1.12), "root"),
    "robe": ((0, 0, 0.95), (0, 0, 0.35), "hips"),
    "spine": ((0, 0, 1.12), (0, 0, 1.48), "hips"),
    "head": ((0, 0, 1.52), (0, 0, 1.92), "spine"),
    "arm.L": ((0.3, 0, 1.42), (0.34, -0.04, 0.98), "spine"),
    "arm.R": ((-0.3, 0, 1.42), (-0.34, -0.04, 0.98), "spine"),
    "tail": ((0, 0.18, 1.42), (0, 0.45, 0.85), "spine"),     # cape / scarf
}


# ---------------------------------------------------------------- mesh helpers

class Part:
    """Geometry in world space, bound 100 % to one bone (or blended along height for the robe)."""

    def __init__(self, name, bm, material, bone, smooth=True, subdiv=0):
        self.name, self.bm, self.material, self.bone, self.smooth, self.subdiv = name, bm, material, bone, smooth, subdiv


def lathe(profile, segs=24, sx=1.0, sy=1.0, folds=0, fold_amp=0.0, fold_fall=None, offset=(0, 0, 0), cap_top=True, cap_bottom=False, twist=0.0):
    """profile: list of (radius, z). Returns bmesh. Folds add cloth pleats that fade with height."""
    bm = bmesh.new()
    rings = []
    for (r, z) in profile:
        ring = []
        for i in range(segs):
            a = 2 * math.pi * i / segs + twist * z
            k = 1.0
            if folds:
                fall = fold_fall(z) if fold_fall else 1.0
                k += math.sin(a * folds) * fold_amp * fall
            ring.append(bm.verts.new((offset[0] + math.sin(a) * r * sx * k, offset[1] - math.cos(a) * r * sy * k, offset[2] + z)))
        rings.append(ring)
    for a, b in zip(rings, rings[1:]):
        for i in range(segs):
            j = (i + 1) % segs
            bm.faces.new((a[i], a[j], b[j], b[i]))
    if cap_top:
        bm.faces.new(list(reversed(rings[-1])))
    if cap_bottom:
        bm.faces.new(rings[0])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def ellipsoid(center, radii, segs=16, rings=10, deform=None):
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=segs, v_segments=rings, radius=1.0)
    for v in bm.verts:
        p = Vector((v.co.x * radii[0], v.co.y * radii[1], v.co.z * radii[2]))
        if deform:
            p = deform(p)
        v.co = Vector(center) + p
    return bm


def cone(base, tip, r0, r1, segs=8):
    bm = bmesh.new()
    d = Vector(tip) - Vector(base)
    bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=True, segments=segs, radius1=r0, radius2=r1, depth=d.length)
    rot = d.to_track_quat("Z", "Y").to_matrix().to_4x4()
    mid = (Vector(base) + Vector(tip)) / 2
    bmesh.ops.transform(bm, matrix=Matrix.Translation(mid) @ rot, verts=bm.verts)
    return bm


def torus(center, major, minor, segs=24, sides=8, axis="Z", scale=(1, 1, 1)):
    bm = bmesh.new()
    rows = []
    for i in range(segs):
        a = 2 * math.pi * i / segs
        row = []
        for j in range(sides):
            b = 2 * math.pi * j / sides
            p = Vector(((major + minor * math.cos(b)) * math.cos(a), (major + minor * math.cos(b)) * math.sin(a), minor * math.sin(b)))
            if axis == "Y":
                p = Vector((p.x, p.z, p.y))
            if axis == "X":
                p = Vector((p.z, p.y, p.x))
            p = Vector((p.x * scale[0], p.y * scale[1], p.z * scale[2]))
            row.append(bm.verts.new(Vector(center) + p))
        rows.append(row)
    for i in range(segs):
        for j in range(sides):
            a, b = rows[i], rows[(i + 1) % segs]
            bm.faces.new((a[j], b[j], b[(j + 1) % sides], a[(j + 1) % sides]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


def slab(center, size, bevel=0.02, rot=(0, 0, 0)):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=size, verts=bm.verts)
    if bevel > 0:
        bmesh.ops.bevel(bm, geom=list(bm.edges), offset=bevel, segments=2, profile=0.5, affect="EDGES")
    m = Matrix.Translation(center) @ Matrix.Rotation(rot[2], 4, "Z") @ Matrix.Rotation(rot[1], 4, "Y") @ Matrix.Rotation(rot[0], 4, "X")
    bmesh.ops.transform(bm, matrix=m, verts=bm.verts)
    return bm


def rock(center, size, seed, jag=0.25):
    import random
    rnd = random.Random(seed)
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=1, radius=1.0)
    for v in bm.verts:
        k = 1 + (rnd.random() - 0.5) * 2 * jag
        v.co = Vector(center) + Vector((v.co.x * size[0] * k, v.co.y * size[1] * k, v.co.z * size[2] * k))
    return bm


def ribbon(points, widths, thickness=0.015, up=Vector((0, 0, 1))):
    """A cloth strip through a polyline (scarf, cape tails, sashes)."""
    bm = bmesh.new()
    left, right = [], []
    for i, p in enumerate(points):
        p = Vector(p)
        d = (Vector(points[min(i + 1, len(points) - 1)]) - Vector(points[max(i - 1, 0)])).normalized()
        side = d.cross(up).normalized() if abs(d.dot(up)) < 0.95 else Vector((1, 0, 0))
        w = widths[i] / 2
        left.append(bm.verts.new(p - side * w))
        right.append(bm.verts.new(p + side * w))
    for i in range(len(points) - 1):
        bm.faces.new((left[i], right[i], right[i + 1], left[i + 1]))
    bmesh.ops.solidify(bm, geom=list(bm.faces), thickness=thickness)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return bm


# ---------------------------------------------------------------- the mages

def body(e):
    """Shared robed silhouette, proportions varied per element."""
    parts = []
    hem = {"Fire": 0.42, "Water": 0.52, "Earth": 0.47, "Air": 0.36}[e]
    waist = {"Fire": 0.24, "Water": 0.24, "Earth": 0.3, "Air": 0.21}[e]
    chest = {"Fire": 0.3, "Water": 0.28, "Earth": 0.37, "Air": 0.25}[e]
    folds = {"Fire": 7, "Water": 9, "Earth": 6, "Air": 8}[e]
    robe = lathe([(hem, 0.05), (hem * 0.98, 0.12), (hem * 0.86, 0.35), (waist * 1.25, 0.7), (waist, 0.98), (waist * 0.98, 1.06)],
                 segs=28, sy=0.86, folds=folds, fold_amp=0.07, fold_fall=lambda z: max(0.0, 1 - z / 1.0), cap_top=False)
    parts.append(Part("Robe", robe, "Robe", ("robe", "hips"), subdiv=1))
    torso = lathe([(waist * 0.98, 1.04), (chest * 0.92, 1.22), (chest, 1.36), (chest * 0.9, 1.46), (0.13, 1.55), (0.08, 1.58)], segs=20, sy=0.78)
    parts.append(Part("Torso", torso, "Robe" if e != "Air" else "Cloth2", "spine", subdiv=1))
    parts.append(Part("Sash", torus((0, 0, 1.03), waist * 1.02, 0.035, segs=24, sides=6, scale=(1, 0.86, 1)), "Trim" if e != "Earth" else "Cloth2", "hips", smooth=True))
    tabs = ribbon([(0.05, -waist * 0.9, 1.0), (0.06, -waist * 1.0, 0.8), (0.07, -waist * 1.05, 0.6)], [0.09, 0.1, 0.11])
    parts.append(Part("SashTab", tabs, "Cloth2", "hips"))
    mantle = lathe([(0.1, 1.6), (0.2, 1.55), (chest * 1.02, 1.45), (chest * 1.08, 1.37)], segs=22, sy=0.82, folds=5, fold_amp=0.04, cap_top=False)
    parts.append(Part("Mantle", mantle, "Cloth2" if e != "Air" else "Robe", "spine", subdiv=1))
    parts.append(Part("MantleTrim", torus((0, 0, 1.37), chest * 1.08, 0.018, segs=24, sides=5, scale=(1, 0.82, 1)), "Trim", "spine"))

    def hood_shape(p):
        if p.z > 0:
            p = Vector((p.x * (1 - 0.35 * p.z / 0.26), p.y + p.z * 0.45, p.z * 1.15))
        return p
    hood = ellipsoid((0, 0.04, 1.73), (0.23, 0.24, 0.27), segs=18, rings=12, deform=hood_shape if e != "Earth" else None)
    parts.append(Part("Hood", hood, "Robe", "head", subdiv=1))
    parts.append(Part("Shadow", ellipsoid((0, -0.06, 1.7), (0.15, 0.12, 0.17), segs=12, rings=8), "Cloth2", "head"))

    for side, bone in ((1, "arm.L"), (-1, "arm.R")):
        sx = side * (0.31 if e != "Earth" else 0.37)
        sleeve = lathe([(0.075, 0.0), (0.085, -0.18), (0.1, -0.33), (0.15, -0.45)], segs=14, cap_top=False, offset=(0, 0, 0))
        bmesh.ops.transform(sleeve, matrix=Matrix.Translation((sx, -0.02, 1.42)) @ Matrix.Rotation(side * 0.18, 4, "Y"), verts=sleeve.verts)
        parts.append(Part(f"Sleeve{side}", sleeve, "Robe", bone, subdiv=1))
        parts.append(Part(f"Hand{side}", ellipsoid((sx + side * 0.07, -0.04, 0.95), (0.065, 0.07, 0.08), segs=10, rings=6), "Cloth2", bone))
    return parts


def mask(e):
    parts = []
    if e == "Fire":
        m = ellipsoid((0, -0.17, 1.7), (0.13, 0.05, 0.16), segs=14, rings=8, deform=lambda p: Vector((p.x, p.y - max(0, -p.z) * 0.1, p.z)))
        parts.append(Part("Mask", m, "Mask", "head", smooth=False))
        for s in (1, -1):
            parts.append(Part(f"Horn{s}", cone((s * 0.09, -0.12, 1.8), (s * 0.2, 0.02, 2.02), 0.035, 0.004, segs=7), "Mask", "head", smooth=False))
            parts.append(Part(f"Eye{s}", slab((s * 0.05, -0.22, 1.72), (0.05, 0.012, 0.018), 0.003, rot=(0, s * 0.35, 0)), "Glow", "head", smooth=False))
    elif e == "Water":
        m = ellipsoid((0, -0.17, 1.69), (0.12, 0.055, 0.17), segs=16, rings=10)
        parts.append(Part("Mask", m, "Mask", "head"))
        parts.append(Part("Crest", cone((0, -0.16, 1.84), (0, -0.1, 2.0), 0.03, 0.005, segs=8), "Trim", "head"))
        for s in (1, -1):
            parts.append(Part(f"Eye{s}", ellipsoid((s * 0.045, -0.215, 1.71), (0.02, 0.01, 0.013), segs=8, rings=5), "Glow", "head"))
        parts.append(Part("Halo", torus((0, 0.14, 1.78), 0.23, 0.014, segs=28, sides=5, axis="Y"), "Trim", "head"))
    elif e == "Earth":
        parts.append(Part("Mask", slab((0, -0.17, 1.7), (0.3, 0.07, 0.3), 0.03), "Stone", "head", smooth=False))
        parts.append(Part("Brow", slab((0, -0.2, 1.77), (0.32, 0.06, 0.06), 0.015), "Stone", "head", smooth=False))
        for s in (1, -1):
            parts.append(Part(f"Eye{s}", slab((s * 0.06, -0.215, 1.72), (0.05, 0.012, 0.025), 0.004), "Glow", "head", smooth=False))
    else:
        def beak(p):
            if p.z < 0:
                p = Vector((p.x * (1 + p.z * 2.5), p.y + p.z * 0.7, p.z * 1.3))
            return p
        parts.append(Part("Mask", ellipsoid((0, -0.17, 1.72), (0.12, 0.05, 0.14), segs=14, rings=8, deform=beak), "Mask", "head", smooth=False))
        for s in (1, -1):
            parts.append(Part(f"Eye{s}", slab((s * 0.045, -0.215, 1.745), (0.04, 0.01, 0.015), 0.003, rot=(0, -s * 0.3, 0)), "Glow", "head", smooth=False))
        for i, a in enumerate((-0.9, -0.45, 0.0, 0.45, 0.9)):
            tip = (math.sin(a) * 0.32, 0.12, 1.78 + math.cos(a) * 0.3)
            parts.append(Part(f"Feather{i}", ribbon([(0, 0.08, 1.8), ((tip[0]) * 0.5, 0.11, (1.8 + tip[2]) / 2), tip], [0.02, 0.07, 0.01], 0.01, up=Vector((0, 1, 0))), "Trim", "head"))
    return parts


def emphasise_face(parts):
    """Masks are the character's identity: enlarge them and tilt them up toward the 52-degree game camera."""
    pivot = Vector((0, -0.15, 1.7))
    m = Matrix.Translation(pivot) @ Matrix.Rotation(math.radians(-22), 4, "X") @ Matrix.Scale(1.4, 4) @ Matrix.Translation(-pivot)
    for p in parts:
        if p.name != "Halo" and not p.name.startswith("Feather"):
            bmesh.ops.transform(p.bm, matrix=m, verts=p.bm.verts)
    return parts


def accessories(e):
    parts = []
    if e == "Fire":
        parts.append(Part("Staff", cone((-0.44, -0.12, 0.08), (-0.44, -0.12, 2.0), 0.022, 0.018, segs=8), "Wood", "arm.R", smooth=True))
        parts.append(Part("Brazier", torus((-0.44, -0.12, 2.04), 0.08, 0.018, segs=16, sides=6), "Trim", "arm.R"))
        for i in range(4):
            a = i * math.pi / 2 + math.pi / 4
            parts.append(Part(f"Prong{i}", cone((-0.44 + math.cos(a) * 0.05, -0.12 + math.sin(a) * 0.05, 1.98), (-0.44 + math.cos(a) * 0.1, -0.12 + math.sin(a) * 0.1, 2.14), 0.012, 0.004, segs=5), "Trim", "arm.R", smooth=False))
        parts.append(Part("Ember", ellipsoid((-0.44, -0.12, 2.09), (0.055, 0.055, 0.07), segs=10, rings=6), "Glow", "arm.R"))
        cape = ribbon([(0, 0.2, 1.45), (0, 0.3, 1.1), (0, 0.36, 0.75)], [0.52, 0.5, 0.42], 0.02, up=Vector((0, 1, 0)))
        parts.append(Part("Cape", cape, "Cloth2", "tail"))
        for i, x in enumerate((-0.17, 0.0, 0.17)):
            parts.append(Part(f"CapeTip{i}", cone((x, 0.36, 0.76), (x * 1.1, 0.4, 0.58 - (i % 2) * 0.08), 0.07, 0.004, segs=4), "Cloth2", "tail", smooth=False))
    elif e == "Water":
        parts.append(Part("Orb", ellipsoid((0.36, -0.3, 1.12), (0.09, 0.09, 0.09), segs=16, rings=10), "Glow", "arm.L"))
        parts.append(Part("OrbRing", torus((0.36, -0.3, 1.12), 0.14, 0.01, segs=24, sides=5, axis="X"), "Trim", "arm.L"))
        train = ribbon([(0, 0.25, 0.6), (0, 0.45, 0.27), (0, 0.62, 0.07)], [0.55, 0.62, 0.7], 0.02, up=Vector((0, 1, 0)))
        parts.append(Part("Train", train, "Robe", "robe"))
    elif e == "Earth":
        for s, bone in ((1, "arm.L"), (-1, "arm.R")):
            parts.append(Part(f"Pauldron{s}", rock((s * 0.38, 0.0, 1.5), (0.19, 0.17, 0.13), 40 + s, 0.22), "Stone", bone, smooth=False))
        parts.append(Part("Gauntlet", rock((-0.45, -0.06, 0.96), (0.11, 0.1, 0.12), 77, 0.2), "Stone", "arm.R", smooth=False))
        parts.append(Part("Belt", slab((0, -0.27, 1.03), (0.16, 0.05, 0.1), 0.015), "Stone", "hips", smooth=False))
        parts.append(Part("Crest", rock((0, 0.02, 1.99), (0.1, 0.17, 0.1), 91, 0.2), "Stone", "head", smooth=False))
    else:
        scarf = ribbon([(0.08, -0.12, 1.55), (0.16, 0.14, 1.48), (0.16, 0.36, 1.25), (0.1, 0.5, 1.0), (0.02, 0.6, 0.78)], [0.13, 0.12, 0.12, 0.11, 0.09], 0.012)
        parts.append(Part("Scarf", scarf, "Cloth2", "tail"))
        parts.append(Part("Collar", torus((0, 0, 1.55), 0.15, 0.04, segs=20, sides=6, scale=(1, 0.9, 1)), "Cloth2", "spine"))
    return parts


# ---------------------------------------------------------------- assembly

def build_armature():
    arm_data = bpy.data.armatures.new("MageRig")
    arm = bpy.data.objects.new("MageRig", arm_data)
    bpy.context.scene.collection.objects.link(arm)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    for name, (head, tail, parent) in BONES.items():
        b = arm_data.edit_bones.new(name)
        b.head, b.tail, b.roll = head, tail, 0.0
    for name, (_, _, parent) in BONES.items():
        if parent:
            arm_data.edit_bones[name].parent = arm_data.edit_bones[parent]
    bpy.ops.object.mode_set(mode="OBJECT")
    return arm


def build_mesh(e, parts, arm):
    mats = {}
    for slot, col in SLOT_COLORS[e].items():
        m = bpy.data.materials.new(slot)
        m.diffuse_color = (*col, 1.0)
        mats[slot] = m
    objs = []
    for p in parts:
        me = bpy.data.meshes.new(p.name)
        p.bm.to_mesh(me)
        p.bm.free()
        obj = bpy.data.objects.new(p.name, me)
        bpy.context.scene.collection.objects.link(obj)
        obj.data.materials.append(mats[p.material])
        for poly in me.polygons:
            poly.use_smooth = p.smooth
        if p.subdiv:
            mod = obj.modifiers.new("Sub", "SUBSURF")
            mod.levels = p.subdiv
            mod.render_levels = p.subdiv
            with bpy.context.temp_override(object=obj, active_object=obj, selected_objects=[obj]):
                bpy.ops.object.modifier_apply(modifier=mod.name)
        # Skin weights: 100 % to one bone, or a height blend (robe: hips at the waist -> robe bone at the hem).
        if isinstance(p.bone, tuple):
            lo, hi = p.bone
            g_lo, g_hi = obj.vertex_groups.new(name=lo), obj.vertex_groups.new(name=hi)
            for v in me.vertices:
                t = max(0.0, min(1.0, (v.co.z - 0.2) / 0.8))
                g_hi.add([v.index], t, "REPLACE")
                g_lo.add([v.index], 1 - t, "REPLACE")
        else:
            obj.vertex_groups.new(name=p.bone).add([v.index for v in me.vertices], 1.0, "REPLACE")
        objs.append(obj)
    with bpy.context.temp_override(active_object=objs[0], selected_editable_objects=objs, object=objs[0], selected_objects=objs):
        bpy.ops.object.join()
    mage = objs[0]
    mage.name = f"Mage_{e}"
    mage.data.name = f"Mage_{e}"
    mage.parent = arm
    mod = mage.modifiers.new("Armature", "ARMATURE")
    mod.object = arm
    cast = bpy.data.objects.new("CastPoint", None)
    bpy.context.scene.collection.objects.link(cast)
    cast.location = (0, -0.55, 1.3)
    cast.parent = arm
    return mage


# ---------------------------------------------------------------- animation

STYLE = {  # (idle frames, move lean deg, bob, arm swing deg, float height)
    "Fire": (40, 12, 0.03, 26, 0.0),
    "Water": (80, 5, 0.02, 12, 0.0),
    "Earth": (70, 7, 0.05, 16, 0.0),
    "Air": (60, 9, 0.04, 20, 0.06),
}


def key(pb, frame, rot=None, loc=None):
    if rot is not None:
        pb.rotation_euler = [math.radians(a) for a in rot]
        pb.keyframe_insert("rotation_euler", frame=frame)
    if loc is not None:
        pb.location = loc
        pb.keyframe_insert("location", frame=frame)


def new_action(arm, name):
    act = bpy.data.actions.new(name)
    act.use_fake_user = True
    arm.animation_data_create()
    arm.animation_data.action = act
    for pb in arm.pose.bones:
        pb.rotation_mode = "XYZ"
        pb.rotation_euler = (0, 0, 0)
        pb.location = (0, 0, 0)
    return act


def animate(arm, e):
    idle_len, lean, bob, swing, lift = STYLE[e]
    P = arm.pose.bones
    # Bone axes (roll 0): for upward bones local X tilts forward(+)/back(-); arms hang down, local X swings forward(-).

    new_action(arm, "idle")
    for f in range(0, idle_len + 1, idle_len // 4):
        s = math.sin(2 * math.pi * f / idle_len)
        key(P["root"], f, loc=(0, 0, lift + (lift * 0.4 * s if lift else 0)))
        key(P["hips"], f, loc=(0, bob * 0.3 * s, 0))
        key(P["spine"], f, rot=(2 * s, 0, 0))
        key(P["head"], f, rot=(-2 * s, 3 * math.sin(2 * math.pi * f / idle_len + 1), 0))
        key(P["arm.L"], f, rot=(-4 - 3 * s, 0, 4))
        key(P["arm.R"], f, rot=(-4 + 3 * s, 0, -4))
        key(P["robe"], f, rot=(2 * s, 0, 0))
        key(P["tail"], f, rot=(6 * s, 0, 4 * s))

    new_action(arm, "move")
    n = 20
    for f in range(0, n + 1, 5):
        s = math.sin(2 * math.pi * f / n)
        c = math.cos(2 * math.pi * f / n * 2)
        key(P["root"], f, loc=(0, 0, lift + abs(s) * bob))
        key(P["hips"], f, rot=(lean * 0.4, 0, 4 * s))
        key(P["spine"], f, rot=(lean * 0.6, 0, -3 * s))
        key(P["head"], f, rot=(-lean * 0.5, 0, 0))
        key(P["arm.L"], f, rot=(swing * s, 0, 6))
        key(P["arm.R"], f, rot=(-swing * s, 0, -6))
        key(P["robe"], f, rot=(-lean * 1.2 + 3 * c, 0, 0))
        key(P["tail"], f, rot=(-30 - 6 * c, 0, 5 * s))

    new_action(arm, "cast")
    for f, (arm_r, spine, head) in {0: (0, 0, 0), 4: (-95, 10, -6), 7: (-80, 6, -4), 15: (-5, 0, 0)}.items():
        key(P["arm.R"], f, rot=(arm_r, 0, -10 if f else -4))
        key(P["arm.L"], f, rot=(-arm_r * 0.3, 0, 12 if f else 4))
        key(P["spine"], f, rot=(spine, -spine, 0))
        key(P["head"], f, rot=(head, 0, 0))
        key(P["robe"], f, rot=(-spine * 0.5, 0, 0))
        key(P["tail"], f, rot=(-spine * 2, 0, 0))

    new_action(arm, "dash")
    for f, k in {0: 0.0, 2: 1.0, 7: 0.6, 10: 0.0}.items():
        key(P["spine"], f, rot=(28 * k, 0, 0))
        key(P["hips"], f, rot=(12 * k, 0, 0))
        key(P["arm.L"], f, rot=(40 * k, 0, 18 * k))
        key(P["arm.R"], f, rot=(40 * k, 0, -18 * k))
        key(P["robe"], f, rot=(-35 * k, 0, 0))
        key(P["tail"], f, rot=(-60 * k, 0, 0))
        key(P["head"], f, rot=(-15 * k, 0, 0))

    new_action(arm, "hit")
    for f, k in {0: 0.0, 2: 1.0, 5: 0.6, 10: 0.0}.items():
        key(P["spine"], f, rot=(-18 * k, 6 * k, 0))
        key(P["head"], f, rot=(-14 * k, 0, 0))
        key(P["arm.L"], f, rot=(-25 * k, 0, 30 * k))
        key(P["arm.R"], f, rot=(-25 * k, 0, -30 * k))

    new_action(arm, "death")
    frames = {0: 0.0, 10: 0.45, 22: 0.85, 34: 1.0, 40: 1.0}
    for f, k in frames.items():
        key(P["root"], f, loc=(0, 0, lift * (1 - k)))
        key(P["hips"], f, loc=(0, 0.25 * k, -0.55 * k), rot=(15 * k, 0, 0))
        key(P["spine"], f, rot=(55 * k, 0, 8 * k))
        key(P["head"], f, rot=(35 * k, 0, 10 * k))
        key(P["arm.L"], f, rot=(-60 * k, 0, 25 * k))
        key(P["arm.R"], f, rot=(-60 * k, 0, -25 * k))
        key(P["robe"], f, rot=(-20 * k, 0, 0))
        key(P["tail"], f, rot=(25 * k, 0, 0))

    arm.animation_data.action = bpy.data.actions["idle"]


# ---------------------------------------------------------------- export & preview

def triangle_count(obj):
    deps = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(deps)
    return sum(len(p.vertices) - 2 for p in ev.data.polygons)


def export(e, arm, mage):
    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, f"Mage_{e}.fbx")
    bpy.ops.export_scene.fbx(filepath=path, use_selection=False, object_types={"ARMATURE", "MESH", "EMPTY"},
                             apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", use_mesh_modifiers=False,
                             mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=True, bake_anim_use_all_actions=True,
                             bake_anim_use_nla_strips=False, bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0.0)
    print(f"EG_MAGE {e}: tris={triangle_count(mage)} height={max((mage.matrix_world @ v.co).z for v in mage.data.vertices):.2f} -> {path}")


def preview(e):
    """Game-like view: orthographic, 52 degrees down, from the front (the direction the camera sees mages)."""
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "MATERIAL"
    scene.display.shading.show_shadows = True
    scene.render.resolution_x, scene.render.resolution_y = 900, 900
    scene.render.film_transparent = False
    world = bpy.data.worlds.new("W")
    scene.world = world
    world.color = (0.05, 0.05, 0.06)
    cam_data = bpy.data.cameras.new("Cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = 3.2
    cam = bpy.data.objects.new("Cam", cam_data)
    scene.collection.objects.link(cam)
    pitch = math.radians(52)
    d = 10
    cam.location = (0, -math.cos(pitch) * d, 1.0 + math.sin(pitch) * d)
    cam.rotation_euler = (math.radians(90) - pitch, 0, 0)
    scene.camera = cam
    os.makedirs(PREVIEW, exist_ok=True)
    for action, frame in (("idle", 0), ("move", 5), ("cast", 5)):
        bpy.data.objects["MageRig"].animation_data.action = bpy.data.actions[action]
        scene.frame_set(frame)
        scene.render.filepath = os.path.join(PREVIEW, f"mage_preview_{e}_{action}.png")
        bpy.ops.render.render(write_still=True)
    bpy.data.objects["MageRig"].animation_data.action = bpy.data.actions["idle"]


def build(e, with_preview):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.fps = FPS
    arm = build_armature()
    parts = body(e) + emphasise_face(mask(e)) + accessories(e)
    mage = build_mesh(e, parts, arm)
    animate(arm, e)
    scene.frame_start, scene.frame_end = 0, 80
    export(e, arm, mage)
    if with_preview:
        preview(e)


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    only = [a for a in argv if not a.startswith("--")]
    for element in only or ["Fire", "Water", "Earth", "Air"]:
        build(element, "--preview" in argv)

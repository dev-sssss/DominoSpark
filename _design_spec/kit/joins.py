"""Joins and level pieces for the Juicy kit.
Every model: pivot at bottom centre, sits on the tile top (height 0.30), faces north (+Y in
Blender = +Z in Unity), fits inside 0.86 x 0.86. Exception: Bridge_* sits at the cell base
(height 0) so its deck top is level with the tiles.
All joins share one material palette (names start with M_), so Unity can batch them."""
import sys, os, math
sys.path.insert(0, os.path.dirname(__file__))
from kit_common import *
import bpy, bmesh
from mathutils import Vector

OUT = sys.argv[sys.argv.index('--out') + 1] if '--out' in sys.argv else '/home/claude/kit/out'
ONLY = sys.argv[sys.argv.index('--only') + 1].split(',') if '--only' in sys.argv else None
os.makedirs(OUT, exist_ok=True)
sc = reset()

P = {  # shared palette
    'M_Gold': principled('M_Gold', '#E5AE47', rough=0.22, metal=1.0),
    'M_Ivory': principled('M_Ivory', '#F7EFDD', rough=0.32, coat=0.35),
    'M_Cream': principled('M_Cream', '#F3E2C3', rough=0.45, coat=0.2),
    'M_Coral': principled('M_Coral', '#F26B55', rough=0.3, coat=0.5),
    'M_CyanGlow': principled('M_CyanGlow', '#38D6FF', rough=0.15, coat=0.6, emission='#38D6FF', estrength=1.6),
    'M_CoralGlow': principled('M_CoralGlow', '#FF5E5B', rough=0.08, coat=1.0, emission='#FF4D4D', estrength=1.2),
    'M_Glass': principled('M_Glass', '#FFFFFF', rough=0.04),
    'M_BlackGloss': principled('M_BlackGloss', '#1E2130', rough=0.18, coat=1.0),
    'M_Copper': principled('M_Copper', '#D07A3A', rough=0.3, metal=1.0),
    'M_Purple': principled('M_Purple', '#8A4BEA', rough=0.25, coat=0.6),
    'M_Red': principled('M_Red', '#E7443B', rough=0.3, coat=0.6),
    'M_Silver': principled('M_Silver', '#DDE3EE', rough=0.15, metal=1.0),
    'M_OrangeGlow': principled('M_OrangeGlow', '#FFA43A', rough=0.3, emission='#FF8A1F', estrength=2.2),
    'M_Navy': principled('M_Navy', '#2E3F5E', rough=0.4, coat=0.3),
    'M_TileBlue': principled('M_TileBlue', '#5FB8EC', rough=0.5, coat=0.12),
    'M_TileGreen': principled('M_TileGreen', '#6BD093', rough=0.5, coat=0.12),
}
g = P['M_Glass'].node_tree.nodes['Principled BSDF']
g.inputs['Transmission Weight'].default_value = 1.0; g.inputs['IOR'].default_value = 1.45
P['M_Glass'].surface_render_method = 'BLENDED'


def mat(o, name):
    o.data.materials.clear(); o.data.materials.append(P[name]); return o


def active():
    return bpy.context.active_object


def cyl(r, h, z0, m, verts=48, r2=None, bevel=0.0):
    if r2 is None:
        bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=r, depth=h, location=(0, 0, z0 + h / 2))
    else:
        bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r, radius2=r2, depth=h, location=(0, 0, z0 + h / 2))
    o = active()
    if bevel:
        b = o.modifiers.new('b', 'BEVEL'); b.width = bevel; b.segments = 3; b.limit_method = 'ANGLE'
        bpy.ops.object.modifier_apply(modifier='b')
    bpy.ops.object.shade_smooth_by_angle(angle=math.radians(35))
    return mat(o, m)


def rbox(sx, sy, sz, bev, m, z0=0.0, x=0.0, y=0.0):
    o = rounded_box('rb', sx, sy, sz, bev, 3, z0=z0)
    o.location = (x, y, 0); bpy.ops.object.transform_apply(location=True)
    return mat(o, m)


def sphere(r, loc, m, sx=1, sy=1, sz=1, sub=4):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=40, ring_count=20, radius=r, location=loc)
    o = active(); o.scale = (sx, sy, sz); bpy.ops.object.transform_apply(scale=True)
    bpy.ops.object.shade_smooth(); return mat(o, m)


def torus(R, r, loc, m, arc=360, rot=(0, 0, 0)):
    """Torus or arc of a torus in the XY plane, then rotated."""
    bm_ = bmesh.new()
    segs = max(8, int(64 * arc / 360)); ring = 14
    full = arc >= 360
    rings = []
    for i in range(segs + (0 if full else 1)):
        t = math.radians(arc) * i / segs
        c = Vector((R * math.cos(t), R * math.sin(t), 0)); n = Vector((math.cos(t), math.sin(t), 0))
        rings.append([bm_.verts.new(c + n * r * math.cos(2 * math.pi * j / ring) + Vector((0, 0, r * math.sin(2 * math.pi * j / ring)))) for j in range(ring)])
    pairs = list(zip(rings, rings[1:])) + ([(rings[-1], rings[0])] if full else [])
    for a, b in pairs:
        for j in range(ring):
            bm_.faces.new([a[j], a[(j + 1) % ring], b[(j + 1) % ring], b[j]])
    if not full:
        bm_.faces.new(rings[0][::-1]); bm_.faces.new(rings[-1])
    bmesh.ops.recalc_face_normals(bm_, faces=bm_.faces)
    me = bpy.data.meshes.new('torus'); bm_.to_mesh(me)
    o = bpy.data.objects.new('torus', me); bpy.context.collection.objects.link(o)
    bpy.context.view_layer.objects.active = o; bpy.ops.object.select_all(action='DESELECT'); o.select_set(True)
    o.rotation_euler = rot; o.location = loc
    bpy.ops.object.transform_apply(location=True, rotation=True)
    bpy.ops.object.shade_smooth()
    return mat(o, m)


def tube(points, r, m):
    cu = bpy.data.curves.new('c', 'CURVE'); cu.dimensions = '3D'; cu.bevel_depth = r; cu.bevel_resolution = 4
    cu.use_fill_caps = True
    sp = cu.splines.new('BEZIER'); sp.bezier_points.add(len(points) - 1)
    for bp, p in zip(sp.bezier_points, points):
        bp.co = p; bp.handle_left_type = bp.handle_right_type = 'AUTO'
    o = bpy.data.objects.new('tube', cu); bpy.context.collection.objects.link(o)
    bpy.ops.object.select_all(action='DESELECT'); o.select_set(True); bpy.context.view_layer.objects.active = o
    bpy.ops.object.convert(target='MESH'); o = active(); bpy.ops.object.shade_smooth()
    return mat(o, m)


def helix(R, h, turns, r, z0, m):
    pts = []
    n = int(turns * 24)
    for i in range(n + 1):
        t = i / n
        pts.append((R * math.cos(t * turns * 2 * math.pi), R * math.sin(t * turns * 2 * math.pi), z0 + t * h))
    cu = bpy.data.curves.new('h', 'CURVE'); cu.dimensions = '3D'; cu.bevel_depth = r; cu.bevel_resolution = 4
    sp = cu.splines.new('POLY'); sp.points.add(len(pts) - 1)
    for p, c in zip(sp.points, pts):
        p.co = (*c, 1)
    o = bpy.data.objects.new('helix', cu); bpy.context.collection.objects.link(o)
    bpy.ops.object.select_all(action='DESELECT'); o.select_set(True); bpy.context.view_layer.objects.active = o
    bpy.ops.object.convert(target='MESH'); o = active(); bpy.ops.object.shade_smooth()
    return mat(o, m)


def extrude_shape(pts2d, depth, m, z0=0.0, bevel=0.02):
    bm_ = bmesh.new()
    bot = [bm_.verts.new((x, y, z0)) for x, y in pts2d]
    bm_.faces.new(bot)
    bmesh.ops.recalc_face_normals(bm_, faces=bm_.faces)
    me = bpy.data.meshes.new('ex'); bm_.to_mesh(me)
    o = bpy.data.objects.new('ex', me); bpy.context.collection.objects.link(o)
    bpy.ops.object.select_all(action='DESELECT'); o.select_set(True); bpy.context.view_layer.objects.active = o
    s = o.modifiers.new('s', 'SOLIDIFY'); s.thickness = depth; s.offset = 1.0
    bpy.ops.object.modifier_apply(modifier='s')
    if bevel:
        b = o.modifiers.new('b', 'BEVEL'); b.width = bevel; b.segments = 3; b.limit_method = 'ANGLE'
        bpy.ops.object.modifier_apply(modifier='b')
    bpy.ops.object.shade_smooth_by_angle(angle=math.radians(35))
    if o.data.polygons and o.data.polygons[0].normal.z < -0.5 and False:
        pass
    return mat(o, m)


def pad(m='M_Cream', h=0.06, s=0.86):
    return rbox(s, s, h, 0.03, m)


def arm_shape(angles, w=0.1, reach=0.36, hub=0.12):
    """Outline of a hub with arms (Y / trident) as a polygon, angles in degrees (0 = east, 90 = north)."""
    pts = []
    for a in sorted(angles):
        r = math.radians(a)
        d = Vector((math.cos(r), math.sin(r))); p = Vector((-d.y, d.x))
        pts += [d * hub - p * w, d * reach - p * w, d * (reach + w * 0.6), d * reach + p * w, d * hub + p * w]
    pts.sort(key=lambda v: math.atan2(v.y, v.x))
    return [(v.x, v.y) for v in pts]


# ---------------- models ----------------
def m_splitter2():
    parts = [pad()]
    parts.append(extrude_shape(arm_shape([270, 150, 30]), 0.09, 'M_CyanGlow', z0=0.06, bevel=0.025))
    parts.append(cyl(0.09, 0.05, 0.15, 'M_Gold'))
    return parts


def m_trifork():
    parts = [pad()]
    parts.append(extrude_shape(arm_shape([270, 180, 90, 0], w=0.1), 0.09, 'M_CyanGlow', z0=0.06, bevel=0.025))
    parts.append(cyl(0.1, 0.05, 0.15, 'M_Gold'))
    return parts


def m_bomb():
    parts = [cyl(0.2, 0.05, 0.0, 'M_Gold', bevel=0.015)]
    parts.append(sphere(0.29, (0, 0, 0.33), 'M_BlackGloss'))
    parts.append(cyl(0.085, 0.08, 0.58, 'M_Gold', bevel=0.01))
    parts.append(tube([(0, 0, 0.64), (0.05, 0.02, 0.74), (0.14, 0.03, 0.78)], 0.018, 'M_Cream'))
    parts.append(sphere(0.045, (0.155, 0.03, 0.785), 'M_OrangeGlow', sub=2))
    for i in range(6):
        a = i * math.pi / 3
        tube([(0.155, 0.03, 0.785), (0.155 + 0.09 * math.cos(a), 0.03, 0.785 + 0.09 * math.sin(a))], 0.009, 'M_OrangeGlow')
    parts.append(sphere(0.08, (-0.11, -0.16, 0.44), 'M_Silver', sx=0.6, sy=0.25, sz=0.9))   # highlight chip
    return parts


def m_bridge(deck):
    parts = []
    for i in range(5):
        parts.append(rbox(0.94, 0.17, 0.12, 0.025, deck, z0=TILE_H - 0.12, y=-0.38 + i * 0.19))
    for x in (-0.43, 0.43):
        parts.append(rbox(0.06, 1.0, 0.08, 0.02, 'M_Gold', z0=TILE_H - 0.2, x=x))
        for y in (-0.42, -0.14, 0.14, 0.42):
            c = cyl(0.026, 0.26, TILE_H, 'M_Gold'); c.location.x += x; c.location.y += y; bpy.ops.object.transform_apply(location=True); parts.append(c)
            parts.append(sphere(0.04, (x, y, TILE_H + 0.27), 'M_Gold'))
        parts.append(tube([(x, -0.42, TILE_H + 0.23), (x, 0, TILE_H + 0.25), (x, 0.42, TILE_H + 0.23)], 0.022, 'M_Gold'))
        parts.append(tube([(x, -0.42, TILE_H + 0.12), (x, 0.42, TILE_H + 0.12)], 0.014, 'M_Gold'))
    return parts


def m_spring():
    parts = [cyl(0.3, 0.06, 0.0, 'M_Gold', bevel=0.02)]
    parts.append(helix(0.23, 0.72, 5, 0.03, 0.06, 'M_Gold'))
    p = cyl(0.28, 0.06, 0.0, 'M_Coral', bevel=0.02); p.location = (0, 0, 0.8)
    p.rotation_euler = (math.radians(-14), 0, 0); bpy.ops.object.transform_apply(location=True, rotation=True); parts.append(p)
    arrow = extrude_shape([(-0.1, -0.06), (0, 0.12), (0.1, -0.06), (0.04, -0.06), (0.04, -0.14), (-0.04, -0.14), (-0.04, -0.06)], 0.02, 'M_Ivory', z0=0.0, bevel=0.006)
    arrow.location = (0, 0, 0.86); arrow.rotation_euler = (math.radians(-14), 0, 0)
    bpy.ops.object.transform_apply(location=True, rotation=True); parts.append(arrow)
    return parts


def m_overpass():
    parts = [pad()]
    parts.append(rbox(0.3, 0.88, 0.02, 0.005, 'M_Navy', z0=0.055))
    prof = []
    for i in range(25):
        t = math.pi * i / 24
        prof.append((0.43 * math.cos(t), 0.06 + 0.5 * math.sin(t)))
    inner = [(0.33 * math.cos(math.pi * i / 24), 0.06 + 0.38 * math.sin(math.pi * i / 24)) for i in range(24, -1, -1)]
    for y in (-0.22, 0.17):
        a = extrude_shape([(x, z) for x, z in prof + inner], 0.05, 'M_Glass', bevel=0.0)
        a.rotation_euler = (math.radians(90), 0, 0); a.location = (0, y + 0.05, 0)
        bpy.ops.object.transform_apply(location=True, rotation=True); parts.append(a)
        parts.append(tube([(0.43 * math.cos(math.pi * i / 8), y + 0.025, 0.06 + 0.5 * math.sin(math.pi * i / 8)) for i in range(9)], 0.02, 'M_Gold'))
    parts.append(rbox(0.2, 0.5, 0.03, 0.01, 'M_Glass', z0=0.52))
    return parts


def m_capacitor():
    parts = [cyl(0.34, 0.1, 0.0, 'M_Gold', bevel=0.02)]
    parts.append(helix(0.13, 0.36, 9, 0.022, 0.12, 'M_Copper'))
    parts.append(cyl(0.05, 0.42, 0.1, 'M_CyanGlow'))
    bpy.ops.mesh.primitive_uv_sphere_add(segments=40, ring_count=20, radius=0.26, location=(0, 0, 0.36))
    d = active(); bpy.ops.object.shade_smooth()
    bm_ = bmesh.new(); bm_.from_mesh(d.data)
    bmesh.ops.delete(bm_, geom=[v for v in bm_.verts if v.co.z < -0.001], context='VERTS'); bm_.to_mesh(d.data)
    parts.append(mat(d, 'M_Glass'))
    parts.append(cyl(0.26, 0.26, 0.1, 'M_Glass', verts=40))
    parts.append(torus(0.39, 0.025, (0, 0, 0.11), 'M_CyanGlow', arc=270))
    return parts


def m_portal():
    parts = [cyl(0.4, 0.06, 0.0, 'M_Gold', bevel=0.02)]
    parts.append(cyl(0.34, 0.04, 0.05, 'M_Purple'))
    parts.append(torus(0.34, 0.045, (0, 0, 0.1), 'M_Purple'))
    for k, rr in enumerate((0.24, 0.15, 0.07)):
        parts.append(torus(rr, 0.018, (0, 0, 0.1), 'M_CyanGlow' if k != 1 else 'M_Ivory', arc=250, rot=(0, 0, k * 2.0)))
    return parts


def m_overdrive():
    parts = [rbox(0.62, 0.96, 0.06, 0.025, 'M_Navy')]
    for x in (-0.32, 0.32):
        parts.append(rbox(0.07, 0.98, 0.15, 0.03, 'M_Gold', x=x))
        bolt = extrude_shape([(0.02, 0.2), (-0.07, 0.0), (0.0, 0.0), (-0.04, -0.2), (0.08, 0.03), (0.01, 0.03), (0.06, 0.2)], 0.02, 'M_OrangeGlow', bevel=0.004)
        bolt.rotation_euler = (math.radians(90), 0, math.radians(90 if x > 0 else -90)); bolt.location = (x + (0.045 if x > 0 else -0.045), 0, 0.09)
        bolt.scale = (0.55, 0.55, 0.55)
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True); parts.append(bolt)
    for y in (-0.3, 0.0, 0.3):
        ch = extrude_shape([(-0.15, -0.06), (0, 0.06), (0.15, -0.06), (0.15, -0.0), (0, 0.12), (-0.15, 0.0)], 0.015, 'M_OrangeGlow', bevel=0.003)
        ch.location = (0, y, 0.06); bpy.ops.object.transform_apply(location=True); parts.append(ch)
    return parts


def m_pulse():
    parts = [pad()]
    parts.append(torus(0.17, 0.07, (0, 0, 0.5), 'M_Red', arc=180, rot=(math.radians(90), 0, 0)))
    for x in (-0.17, 0.17):
        c = cyl(0.07, 0.26, 0.24, 'M_Red', verts=24); c.location.x += x; bpy.ops.object.transform_apply(location=True); parts.append(c)
        t = cyl(0.071, 0.13, 0.11, 'M_Silver', verts=24); t.location.x += x; bpy.ops.object.transform_apply(location=True); parts.append(t)
    for s in (-1, 1):
        for k, R in enumerate((0.3, 0.38)):
            parts.append(torus(R, 0.016, (0, 0, 0.34), 'M_CyanGlow', arc=70,
                               rot=(math.radians(90), 0, math.radians(-35 if s > 0 else 145))))
    return parts


def m_turntable():
    teeth, R, r = 14, 0.42, 0.36
    pts = []
    for i in range(teeth * 4):
        a = 2 * math.pi * i / (teeth * 4)
        rad = R if i % 4 in (0, 1) else r
        pts.append((rad * math.cos(a), rad * math.sin(a)))
    parts = [extrude_shape(pts, 0.11, 'M_Gold', bevel=0.012)]
    parts.append(cyl(0.29, 0.04, 0.11, 'M_CyanGlow' if False else 'M_Ivory'))
    parts.append(torus(0.2, 0.022, (0, 0, 0.16), 'M_CyanGlow', arc=260))
    tip = cyl(0.06, 0.12, 0.0, 'M_CyanGlow', verts=16, r2=0.0)
    tip.rotation_euler = (0, math.radians(90), math.radians(260 + 90)); tip.location = (0.2 * math.cos(math.radians(260)), 0.2 * math.sin(math.radians(260)), 0.16)
    bpy.ops.object.transform_apply(location=True, rotation=True); parts.append(tip)
    parts.append(cyl(0.05, 0.05, 0.15, 'M_Gold'))
    return parts


def gem_shape(r, h_top, h_bot, sides, m, z):
    bm_ = bmesh.new()
    top = [bm_.verts.new((r * 0.62 * math.cos(2 * math.pi * i / sides), r * 0.62 * math.sin(2 * math.pi * i / sides), z + h_top)) for i in range(sides)]
    mid = [bm_.verts.new((r * math.cos(2 * math.pi * (i + 0.5) / sides), r * math.sin(2 * math.pi * (i + 0.5) / sides), z)) for i in range(sides)]
    tip = bm_.verts.new((0, 0, z - h_bot))
    bm_.faces.new(top)
    for i in range(sides):
        j = (i + 1) % sides
        bm_.faces.new([top[i], mid[i], top[j]]); bm_.faces.new([mid[i], mid[j], top[j]]); bm_.faces.new([mid[i], tip, mid[j]])
    bmesh.ops.recalc_face_normals(bm_, faces=bm_.faces)
    me = bpy.data.meshes.new('gem'); bm_.to_mesh(me)
    o = bpy.data.objects.new('gem', me); bpy.context.collection.objects.link(o)
    bpy.ops.object.select_all(action='DESELECT'); o.select_set(True); bpy.context.view_layer.objects.active = o
    return mat(o, m)


def pedestal(m):
    return [rbox(0.78, 0.78, 0.16, 0.06, m), cyl(0.27, 0.06, 0.16, 'M_Ivory', bevel=0.015),
            torus(0.26, 0.022, (0, 0, 0.22), 'M_CyanGlow' if m == 'M_Navy' else 'M_CoralGlow')]


def m_start():
    parts = pedestal('M_Navy')
    bm_ = bmesh.new()
    n, r = 6, 0.14
    ring = lambda z, rr: [bm_.verts.new((rr * math.cos(2 * math.pi * i / n), rr * math.sin(2 * math.pi * i / n), z)) for i in range(n)]
    a, b, c = ring(0.24, 0.07), ring(0.34, r), ring(0.66, r)
    tip = bm_.verts.new((0, 0, 0.86))
    bm_.faces.new(a[::-1])
    for i in range(n):
        j = (i + 1) % n
        bm_.faces.new([a[i], a[j], b[j], b[i]]); bm_.faces.new([b[i], b[j], c[j], c[i]]); bm_.faces.new([c[i], c[j], tip])
    bmesh.ops.recalc_face_normals(bm_, faces=bm_.faces)
    me = bpy.data.meshes.new('crystal'); bm_.to_mesh(me)
    o = bpy.data.objects.new('crystal', me); bpy.context.collection.objects.link(o)
    parts.append(mat(o, 'M_CyanGlow'))
    return parts


def m_goal():
    parts = pedestal('M_Coral')
    parts.append(gem_shape(0.24, 0.1, 0.24, 8, 'M_CoralGlow', 0.52))
    return parts


def m_slot():
    parts = []
    L, t = 0.4, 0.035
    for s in (-1, 1):
        for k in (-1, 1):
            parts.append(rbox(0.16, t, 0.015, 0.005, 'M_OrangeGlow', x=k * (L - 0.08), y=s * L))
            parts.append(rbox(t, 0.16, 0.015, 0.005, 'M_OrangeGlow', x=s * L, y=k * (L - 0.08)))
    parts.append(rbox(0.26, 0.06, 0.015, 0.01, 'M_OrangeGlow'))
    parts.append(rbox(0.06, 0.26, 0.015, 0.01, 'M_OrangeGlow'))
    return parts


MODELS = {
    'Join_Splitter2': m_splitter2, 'Join_TriFork': m_trifork, 'Join_Bomb': m_bomb,
    'Bridge_Blue': lambda: m_bridge('M_TileBlue'), 'Bridge_Green': lambda: m_bridge('M_TileGreen'),
    'Join_Spring': m_spring, 'Join_Overpass': m_overpass, 'Join_Capacitor': m_capacitor,
    'Join_Portal': m_portal, 'Join_Overdrive': m_overdrive, 'Join_Pulse': m_pulse,
    'Join_Turntable': m_turntable, 'Piece_Start': m_start, 'Piece_Goal': m_goal, 'Piece_Slot': m_slot,
}
for name, fn in MODELS.items():
    if ONLY and name not in ONLY:
        continue
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    parts = fn()
    o = join(parts, name)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    export_fbx([o], f'{OUT}/{name}.fbx')
    print('BUILT', name, [round(v, 3) for v in o.dimensions])
print('JOINS_DONE')

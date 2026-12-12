"""Board border kit: Border_Edge (1 tile long, modelled on the south side, extending to -Y),
Border_Corner (modelled at the south-west corner, extending to -X and -Y) and Board_Floor
(1 x 1 slab under each tile). Pivots sit on the grid boundary line / grid corner at height 0."""
import sys, os, math
sys.path.insert(0, os.path.dirname(__file__))
from kit_common import *
import bpy, bmesh

OUT = sys.argv[sys.argv.index('--out') + 1] if '--out' in sys.argv else '/home/claude/kit/out'
os.makedirs(OUT, exist_ok=True)
sc = reset()

W = 0.52          # border width
TOP = 0.46        # border top (tiles top at 0.30)
BOT = -0.45       # bottom of the board
FRAME = ('#E08A68', '#D67F5D')   # terracotta
FLOOR = '#3C7489'                # deep blue-teal seen in the gaps


def rounded_poly(pts, radii, seg=8):
    out = []
    n = len(pts)
    for i in range(n):
        p0, p1, p2 = Vector(pts[i - 1]), Vector(pts[i]), Vector(pts[(i + 1) % n])
        r = radii[i]
        if r <= 0:
            out.append(tuple(p1)); continue
        a = (p0 - p1).normalized(); b = (p2 - p1).normalized()
        ang = a.angle(b)
        d = r / math.tan(ang / 2)
        s, e = p1 + a * d, p1 + b * d
        bis = (a + b).normalized(); c = p1 + bis * (r / math.sin(ang / 2))
        a0 = math.atan2((s - c).y, (s - c).x); a1 = math.atan2((e - c).y, (e - c).x)
        da = a1 - a0
        while da > math.pi: da -= 2 * math.pi
        while da < -math.pi: da += 2 * math.pi
        for k in range(seg + 1):
            t = a0 + da * k / seg
            out.append((c.x + r * math.cos(t), c.y + r * math.sin(t)))
    return out


# profile in (outward distance u >= 0, height z); inner wall at u = 0
PROFILE = rounded_poly([(0, BOT), (0, TOP), (W, TOP), (W, BOT)], [0, 0.10, 0.20, 0.04], seg=8)


def edge_piece(name):
    bm_ = bmesh.new()
    xs = [-0.5 + i * 0.25 for i in range(5)]
    rings = [[bm_.verts.new((x, -u, z)) for (u, z) in PROFILE] for x in xs]
    n = len(PROFILE)
    for a, b in zip(rings, rings[1:]):
        for i in range(n - 1):
            bm_.faces.new([a[i], a[i + 1], b[i + 1], b[i]])
    bmesh.ops.recalc_face_normals(bm_, faces=bm_.faces)
    me = bpy.data.meshes.new(name); bm_.to_mesh(me)
    o = bpy.data.objects.new(name, me); bpy.context.collection.objects.link(o)
    return o


def corner_piece(name, steps=12):
    bm_ = bmesh.new()
    rings = []
    for k in range(steps + 1):
        t = math.pi + (math.pi / 2) * k / steps   # 180..270 degrees: towards -X, -Y
        ring = []
        for (u, z) in PROFILE:
            ring.append(bm_.verts.new((u * math.cos(t), u * math.sin(t), z)))
        rings.append(ring)
    n = len(PROFILE)
    for a, b in zip(rings, rings[1:]):
        for i in range(n - 1):
            vs = [a[i], a[i + 1], b[i + 1], b[i]]
            if len({v.co.to_tuple(5) for v in vs}) >= 3:
                try:
                    bm_.faces.new(vs)
                except ValueError:
                    pass
    bmesh.ops.remove_doubles(bm_, verts=bm_.verts, dist=1e-5)
    bmesh.ops.recalc_face_normals(bm_, faces=bm_.faces)
    me = bpy.data.meshes.new(name); bm_.to_mesh(me)
    o = bpy.data.objects.new(name, me); bpy.context.collection.objects.link(o)
    return o


def finish(o, mat):
    bpy.ops.object.select_all(action='DESELECT'); o.select_set(True); bpy.context.view_layer.objects.active = o
    bpy.ops.object.shade_smooth_by_angle(angle=math.radians(40))
    assign(o, mat)


fm = principled('mat_frame', FRAME[0], rough=0.42, coat=0.35)
noise_tint(fm, FRAME[0], FRAME[1], scale=2.0, detail=1.0)
edge = edge_piece('Border_Edge'); finish(edge, fm)
corner = corner_piece('Border_Corner'); finish(corner, fm.copy())

floor = rounded_box('Board_Floor', 1.0, 1.0, 0.0 - BOT, 0.005, 1, z0=BOT)
assign(floor, principled('mat_floor', FLOOR, rough=0.8))

models = {'Border_Edge': edge, 'Border_Corner': corner, 'Board_Floor': floor}
for i, o in enumerate(models.values()):
    o.location = (i * 4.0, 0, 0)
for n, o in models.items():
    bake_basecolor_ao(o, 512 if n != 'Board_Floor' else 128, f'{OUT}/T_{n}.png', ao_strength=0.4)
    o.location = (0, 0, 0)
    export_fbx([o], f'{OUT}/{n}.fbx')
print('BORDER_DONE')

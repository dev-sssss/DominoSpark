"""Split the Tripo group GLB into its 5 joins, decimate, measure, render each, export GLB per piece."""
import sys, os, math, time
import bpy, bmesh
from mathutils import Vector

SRC = sys.argv[sys.argv.index('--src') + 1]
OUT = sys.argv[sys.argv.index('--out') + 1]
NAMES = sys.argv[sys.argv.index('--names') + 1].split(',')
os.makedirs(OUT, exist_ok=True)
t0 = time.time()
bpy.ops.wm.read_factory_settings(use_empty=True)
sc = bpy.context.scene
bpy.ops.import_scene.gltf(filepath=SRC)
meshes = [o for o in sc.objects if o.type == 'MESH']
print('imported', len(meshes), 'meshes', sum(len(o.data.polygons) for o in meshes), 'faces', round(time.time() - t0, 1), 's')
# join into one, apply transforms
bpy.ops.object.select_all(action='DESELECT')
for o in meshes:
    o.select_set(True)
bpy.context.view_layer.objects.active = meshes[0]
if len(meshes) > 1:
    bpy.ops.object.join()
obj = bpy.context.active_object
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
# decimate to ~400k faces for speed
n0 = len(obj.data.polygons)
dec = obj.modifiers.new('d', 'DECIMATE'); dec.ratio = min(1.0, 400000 / max(1, n0))
bpy.ops.object.modifier_apply(modifier='d')
print('decimated', n0, '->', len(obj.data.polygons), round(time.time() - t0, 1), 's')
# separate loose parts
bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT')
bpy.ops.mesh.separate(type='LOOSE'); bpy.ops.object.mode_set(mode='OBJECT')
parts = [o for o in sc.objects if o.type == 'MESH']
print('loose parts', len(parts))
# long axis of the whole row
mn = Vector((1e9,) * 3); mx = Vector((-1e9,) * 3)
for o in parts:
    for c in o.bound_box:
        w = o.matrix_world @ Vector(c)
        mn = Vector(min(a, b) for a, b in zip(mn, w)); mx = Vector(max(a, b) for a, b in zip(mx, w))
size = mx - mn
axis = max(range(3), key=lambda i: size[i])
up = 2 if axis != 2 else 1
print('row size', tuple(round(v, 3) for v in size), 'axis', axis)


def centre(o):
    cs = [o.matrix_world @ Vector(c) for c in o.bound_box]
    return sum((c for c in cs), Vector()) / 8


# drop specks, then cluster by position along the row into len(NAMES) bins
parts = [o for o in parts if len(o.data.polygons) > 30]
span = size[axis] / len(NAMES)
bins = {i: [] for i in range(len(NAMES))}
for o in parts:
    i = min(len(NAMES) - 1, max(0, int((centre(o)[axis] - mn[axis]) / span)))
    bins[i].append(o)
for i, name in enumerate(NAMES):
    group = bins[i]
    if not group:
        print('EMPTY', name); continue
    bpy.ops.object.select_all(action='DESELECT')
    for o in group:
        o.select_set(True)
    bpy.context.view_layer.objects.active = group[0]
    bpy.ops.object.join()
    j = bpy.context.active_object; j.name = name
    # pivot bottom centre
    cs = [j.matrix_world @ Vector(c) for c in j.bound_box]
    lo = Vector((min(c[0] for c in cs), min(c[1] for c in cs), min(c[2] for c in cs)))
    hi = Vector((max(c[0] for c in cs), max(c[1] for c in cs), max(c[2] for c in cs)))
    piv = (lo + hi) / 2; piv[up] = lo[up]
    sc.cursor.location = piv
    bpy.ops.object.origin_set(type='ORIGIN_CURSOR')
    j.location = (0, 0, 0)
    dims = hi - lo
    print('PIECE', name, 'parts', len(group), 'faces', len(j.data.polygons), 'dims', tuple(round(v, 3) for v in dims))
# export each piece and a contact-sheet render
for name in NAMES:
    o = sc.objects.get(name)
    if o is None:
        continue
    bpy.ops.object.select_all(action='DESELECT'); o.select_set(True)
    bpy.context.view_layer.objects.active = o
    bpy.ops.export_scene.gltf(filepath=os.path.join(OUT, name + '.glb'), use_selection=True, export_format='GLB')
# render each piece
w = bpy.data.worlds.new('w'); sc.world = w; w.use_nodes = True
w.node_tree.nodes['Background'].inputs['Color'].default_value = (0.12, 0.12, 0.14, 1)
w.node_tree.nodes['Background'].inputs['Strength'].default_value = 0.6
sc.render.engine = 'CYCLES'; sc.cycles.samples = 24; sc.cycles.use_denoising = True
sc.render.resolution_x = sc.render.resolution_y = 480
sc.view_settings.view_transform = 'Standard'
bpy.ops.object.light_add(type='SUN'); s = bpy.context.active_object; s.data.energy = 2.5
s.rotation_euler = (math.radians(40), math.radians(-20), math.radians(30))
bpy.ops.object.camera_add(); cam = bpy.context.active_object; sc.camera = cam; cam.data.type = 'ORTHO'
for name in NAMES:
    for o in sc.objects:
        if o.type == 'MESH':
            o.hide_render = o.name != name
    o = sc.objects.get(name)
    if o is None:
        continue
    cs = [o.matrix_world @ Vector(c) for c in o.bound_box]
    ctr = sum(cs, Vector()) / 8
    ext = max((max(c[i] for c in cs) - min(c[i] for c in cs)) for i in range(3))
    d = Vector((1.6, -2.6, 2.4)) if up == 2 else Vector((1.6, 2.4, -2.6))
    cam.location = ctr + d.normalized() * 10
    cam.rotation_euler = (ctr - cam.location).to_track_quat('-Z', 'Y').to_euler()
    cam.data.ortho_scale = ext * 1.5
    sc.render.filepath = os.path.join(OUT, name + '.png')
    bpy.ops.render.render(write_still=True)
print('DONE', round(time.time() - t0, 1), 's')

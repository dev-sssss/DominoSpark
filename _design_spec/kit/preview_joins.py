import sys, os, math
sys.path.insert(0, os.path.dirname(__file__))
from kit_common import *
import bpy
from mathutils import Vector
OUT = '/home/claude/kit/out'
PNG = sys.argv[sys.argv.index('--png') + 1]
sc = reset()
src = open(os.path.join(os.path.dirname(__file__), 'joins.py')).read()
exec(src[src.index('P = {'):src.index('def mat(')])
TEXTURED = {'Tile_Blue': (0.5, 0.12), 'Tile_Green': (0.5, 0.12), 'Border_Edge': (0.42, 0.35),
            'Border_Corner': (0.42, 0.35), 'Board_Floor': (0.8, 0.0), 'Tile_Abyss': (0.9, 0.0)}
def tex_mat(name):
    r, c = TEXTURED[name]
    m = bpy.data.materials.new('P_' + name); m.use_nodes = True
    t = m.node_tree.nodes.new('ShaderNodeTexImage'); t.image = bpy.data.images.load(f'{OUT}/T_{name}.png')
    b = m.node_tree.nodes['Principled BSDF']
    m.node_tree.links.new(t.outputs['Color'], b.inputs['Base Color'])
    b.inputs['Roughness'].default_value = r; b.inputs['Coat Weight'].default_value = c
    return m
def load(name):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=f'{OUT}/{name}.fbx')
    objs = [o for o in bpy.data.objects if o not in before and o.type == 'MESH']
    for o in objs:
        bpy.ops.object.select_all(action='DESELECT'); o.select_set(True); bpy.context.view_layer.objects.active = o
        bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
        if name in TEXTURED:
            o.data.materials.clear(); o.data.materials.append(tex_mat(name))
        else:
            for i, slot in enumerate(o.material_slots):
                base = slot.material.name.split('.')[0]
                if base in P: o.data.materials[i] = P[base]
        o.hide_render = True
    return objs
S = {}
def put(name, x, y, rot=0.0, z=0.0):
    if name not in S: S[name] = load(name)
    for s in S[name]:
        o = s.copy(); o.data = s.data; bpy.context.collection.objects.link(o); o.hide_render = False
        o.location = (x, y, z); o.rotation_euler = (0, 0, math.radians(rot))
ITEMS = [['Piece_Start', 'Join_Splitter2', 'Join_TriFork', 'Join_Bomb', 'Join_Spring'],
         ['Bridge_Blue', 'Join_Overpass', 'Join_Capacitor', 'Join_Portal', 'Join_Overdrive'],
         ['Join_Pulse', 'Join_Turntable', 'Piece_Slot', 'Bridge_Green', 'Piece_Goal']]
ROWS, COLS = len(ITEMS), 5
hx, hy = COLS / 2, ROWS / 2
for r, row in enumerate(ITEMS):
    for c, item in enumerate(row):
        x, y = c - hx + 0.5, (ROWS - 1 - r) - hy + 0.5
        if item.startswith('Bridge'):
            put('Tile_Abyss', x, y); put(item, x, y)
        else:
            put('Board_Floor', x, y)
            put('Tile_Blue' if (c + r) % 2 == 0 else 'Tile_Green', x, y)
            put(item, x, y, 0, TILE_H)
for c in range(COLS):
    x = c - hx + 0.5; put('Border_Edge', x, -hy, 0); put('Border_Edge', x, hy, 180)
for r in range(ROWS):
    y = r - hy + 0.5; put('Border_Edge', -hx, y, -90); put('Border_Edge', hx, y, 90)
put('Border_Corner', -hx, -hy, 0); put('Border_Corner', hx, -hy, 90); put('Border_Corner', hx, hy, 180); put('Border_Corner', -hx, hy, -90)
bpy.ops.mesh.primitive_plane_add(size=80, location=(0, 0, -0.46))
assign(bpy.context.active_object, principled('ground', '#F2CDAA', rough=0.9))
w = bpy.data.worlds.new('w'); sc.world = w; w.use_nodes = True
w.node_tree.nodes['Background'].inputs['Color'].default_value = hex_rgb('#FFE7D2')
w.node_tree.nodes['Background'].inputs['Strength'].default_value = 0.9
bpy.ops.object.light_add(type='SUN', location=(0, 0, 10))
s = bpy.context.active_object; s.data.energy = 3.0; s.data.angle = math.radians(14)
s.rotation_euler = (math.radians(38), math.radians(-22), math.radians(25))
bpy.ops.object.camera_add(location=(0, -6.2, 6.4))
cam = bpy.context.active_object; sc.camera = cam
cam.rotation_euler = (Vector((0, 0.15, 0.2)) - cam.location).to_track_quat('-Z', 'Y').to_euler()
cam.data.lens = 42
sc.render.resolution_x, sc.render.resolution_y = 1500, 1000
sc.cycles.samples = 64; sc.cycles.use_denoising = True
sc.view_settings.view_transform = 'Standard'
sc.render.filepath = PNG
bpy.ops.render.render(write_still=True)
print('PREVIEW_DONE')

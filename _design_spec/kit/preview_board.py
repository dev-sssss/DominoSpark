import sys, os, math
sys.path.insert(0, os.path.dirname(__file__))
from kit_common import *
import bpy
from mathutils import Vector

OUT = '/home/claude/kit/out'
COLS = int(sys.argv[sys.argv.index('--cols') + 1]) if '--cols' in sys.argv else 7
ROWS = int(sys.argv[sys.argv.index('--rows') + 1]) if '--rows' in sys.argv else 12
PNG = sys.argv[sys.argv.index('--png') + 1] if '--png' in sys.argv else '/home/claude/kit/preview_board.png'
sc = reset()
ROUGH = {'Tile_Blue': 0.5, 'Tile_Green': 0.5, 'Border_Edge': 0.42, 'Border_Corner': 0.42, 'Board_Floor': 0.8}
COAT = {'Tile_Blue': 0.12, 'Tile_Green': 0.12, 'Border_Edge': 0.35, 'Border_Corner': 0.35}


def load(name):
    bpy.ops.import_scene.fbx(filepath=f'{OUT}/{name}.fbx')
    o = bpy.context.selected_objects[0]
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    print('IMPORTED', name, [round(v, 3) for v in o.dimensions])
    m = bpy.data.materials.new('P_' + name); m.use_nodes = True
    t = m.node_tree.nodes.new('ShaderNodeTexImage'); t.image = bpy.data.images.load(f'{OUT}/T_{name}.png')
    b = m.node_tree.nodes['Principled BSDF']
    m.node_tree.links.new(t.outputs['Color'], b.inputs['Base Color'])
    b.inputs['Roughness'].default_value = ROUGH.get(name, 0.5)
    b.inputs['Coat Weight'].default_value = COAT.get(name, 0.0)
    o.data.materials.clear(); o.data.materials.append(m)
    o.hide_render = True
    return o


S = {n: load(n) for n in ['Tile_Blue', 'Tile_Green', 'Border_Edge', 'Border_Corner', 'Board_Floor']}


def put(name, x, y, rot=0.0):
    o = S[name].copy(); o.data = S[name].data
    bpy.context.collection.objects.link(o); o.hide_render = False
    o.location = (x, y, 0); o.rotation_euler = (0, 0, math.radians(rot))
    return o


hx, hy = COLS / 2, ROWS / 2
for c in range(COLS):
    for r in range(ROWS):
        x, y = c - hx + 0.5, r - hy + 0.5
        put('Board_Floor', x, y)
        put('Tile_Blue' if (c + r) % 2 == 0 else 'Tile_Green', x, y)
for c in range(COLS):
    x = c - hx + 0.5
    put('Border_Edge', x, -hy, 0); put('Border_Edge', x, hy, 180)
for r in range(ROWS):
    y = r - hy + 0.5
    put('Border_Edge', -hx, y, -90); put('Border_Edge', hx, y, 90)
put('Border_Corner', -hx, -hy, 0); put('Border_Corner', hx, -hy, 90)
put('Border_Corner', hx, hy, 180); put('Border_Corner', -hx, hy, -90)

bpy.ops.mesh.primitive_plane_add(size=80, location=(0, 0, -0.46))
assign(bpy.context.active_object, principled('ground', '#F2CDAA', rough=0.9))
w = bpy.data.worlds.new('w'); sc.world = w; w.use_nodes = True
w.node_tree.nodes['Background'].inputs['Color'].default_value = hex_rgb('#FFE7D2')
w.node_tree.nodes['Background'].inputs['Strength'].default_value = 0.9
bpy.ops.object.light_add(type='SUN', location=(0, 0, 10))
s = bpy.context.active_object; s.data.energy = 3.0; s.data.angle = math.radians(14)
s.rotation_euler = (math.radians(38), math.radians(-22), math.radians(25))
dist = max(ROWS, COLS * 1.6) * 1.55
bpy.ops.object.camera_add(location=(0, -dist * 0.62, dist * 0.95))
cam = bpy.context.active_object; sc.camera = cam
cam.rotation_euler = (Vector((0, 0.9, 0)) - cam.location).to_track_quat('-Z', 'Y').to_euler()
cam.data.lens = 50
RX = int(sys.argv[sys.argv.index('--rx') + 1]) if '--rx' in sys.argv else 760
sc.render.resolution_x, sc.render.resolution_y = RX, int(RX * 1100 / 760)
sc.cycles.samples = 48; sc.cycles.use_denoising = True
sc.view_settings.view_transform = 'Standard'
sc.render.filepath = PNG
bpy.ops.render.render(write_still=True)
print('PREVIEW_DONE')

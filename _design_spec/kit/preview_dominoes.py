import sys, os, math
sys.path.insert(0, os.path.dirname(__file__))
from kit_common import *
import bpy
from mathutils import Vector

OUT = '/home/claude/kit/out'
MODE = sys.argv[sys.argv.index('--mode') + 1] if '--mode' in sys.argv else 'board'
PNG = sys.argv[sys.argv.index('--png') + 1]
sc = reset()
TEXTURED = {'Tile_Blue': (0.5, 0.12), 'Tile_Green': (0.5, 0.12), 'Border_Edge': (0.42, 0.35),
            'Border_Corner': (0.42, 0.35), 'Board_Floor': (0.8, 0.0)}
MATS = {'M_DominoIvory': principled('V_ivory', '#F7EFDD', rough=0.32, coat=0.35),
        'M_DominoGold': principled('V_gold', '#E3AC45', rough=0.25, metal=1.0)}


def tex_mat(name):
    r, c = TEXTURED[name]
    m = bpy.data.materials.new('P_' + name); m.use_nodes = True
    t = m.node_tree.nodes.new('ShaderNodeTexImage'); t.image = bpy.data.images.load(f'{OUT}/T_{name}.png')
    b = m.node_tree.nodes['Principled BSDF']
    m.node_tree.links.new(t.outputs['Color'], b.inputs['Base Color'])
    b.inputs['Roughness'].default_value = r; b.inputs['Coat Weight'].default_value = c
    return m


def load(name):
    """Import an FBX; returns a list of objects (a group keeps its children separate)."""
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
                if base in MATS:
                    o.data.materials[i] = MATS[base]
        o.hide_render = True
    return objs


S = {n: load(n) for n in ['Tile_Blue', 'Tile_Green', 'Border_Edge', 'Border_Corner', 'Board_Floor',
                          'Domino', 'Domino_Straight3', 'Domino_Curve3']}


def put(name, x, y, rot=0.0, z=0.0):
    for src in S[name]:
        o = src.copy(); o.data = src.data
        bpy.context.collection.objects.link(o); o.hide_render = False
        a = math.radians(rot)
        lx, ly = src.location.x, src.location.y
        o.location = (x + lx * math.cos(a) - ly * math.sin(a), y + lx * math.sin(a) + ly * math.cos(a), z + src.location.z)
        o.rotation_euler = (src.rotation_euler.x, src.rotation_euler.y, src.rotation_euler.z + a)


def board(cols, rows):
    hx, hy = cols / 2, rows / 2
    for c in range(cols):
        for r in range(rows):
            x, y = c - hx + 0.5, r - hy + 0.5
            put('Board_Floor', x, y)
            put('Tile_Blue' if (c + r) % 2 == 0 else 'Tile_Green', x, y)
    for c in range(cols):
        x = c - hx + 0.5
        put('Border_Edge', x, -hy, 0); put('Border_Edge', x, hy, 180)
    for r in range(rows):
        y = r - hy + 0.5
        put('Border_Edge', -hx, y, -90); put('Border_Edge', hx, y, 90)
    put('Border_Corner', -hx, -hy, 0); put('Border_Corner', hx, -hy, 90)
    put('Border_Corner', hx, hy, 180); put('Border_Corner', -hx, hy, -90)
    return hx, hy


T = TILE_H
if MODE == 'board':
    COLS, ROWS = 7, 12
    hx, hy = board(COLS, ROWS)
    cell = lambda c, r: (c - hx + 0.5, r - hy + 0.5)
    path = [((c, 1), 'EW') for c in range(0, 5)] + [((5, 1), ('C', 180))] + \
           [((5, r), 'NS') for r in range(2, 9)] + [((5, 9), ('C', -90))] + \
           [((c, 9), 'EW') for c in (4, 3, 2)] + [((1, 9), ('C', 90))] + [((1, 10), 'NS'), ((1, 11), 'NS')]
    for (c, r), kind in path:
        x, y = cell(c, r)
        if kind == 'NS':
            put('Domino_Straight3', x, y, 0, T)
        elif kind == 'EW':
            put('Domino_Straight3', x, y, 90, T)
        else:
            put('Domino_Curve3', x, y, kind[1], T)
    cam_loc, look, res = (0, -11.6, 17.0), (0, 0.9, 0), (760, 1100)
else:
    # three tiles in a row: single domino, straight group, curved group
    for i, (nm, rot) in enumerate([('Domino', 0), ('Domino_Straight3', 0), ('Domino_Curve3', 0)]):
        x = (i - 1) * 1.6
        put('Board_Floor', x, 0); put('Tile_Blue' if i != 1 else 'Tile_Green', x, 0)
        put(nm, x, 0, rot, T)
    cam_loc, look, res = (1.2, -4.6, 3.6), (0, 0, 0.55), (1200, 620)

bpy.ops.mesh.primitive_plane_add(size=80, location=(0, 0, -0.46))
assign(bpy.context.active_object, principled('ground', '#F2CDAA', rough=0.9))
w = bpy.data.worlds.new('w'); sc.world = w; w.use_nodes = True
w.node_tree.nodes['Background'].inputs['Color'].default_value = hex_rgb('#FFE7D2')
w.node_tree.nodes['Background'].inputs['Strength'].default_value = 0.9
bpy.ops.object.light_add(type='SUN', location=(0, 0, 10))
s = bpy.context.active_object; s.data.energy = 3.0; s.data.angle = math.radians(14)
s.rotation_euler = (math.radians(38), math.radians(-22), math.radians(25))
bpy.ops.object.camera_add(location=cam_loc)
cam = bpy.context.active_object; sc.camera = cam
cam.rotation_euler = (Vector(look) - cam.location).to_track_quat('-Z', 'Y').to_euler()
cam.data.lens = 50
sc.render.resolution_x, sc.render.resolution_y = res
sc.cycles.samples = 48; sc.cycles.use_denoising = True
sc.view_settings.view_transform = 'Standard'
sc.render.filepath = PNG
bpy.ops.render.render(write_still=True)
print('PREVIEW_DONE')

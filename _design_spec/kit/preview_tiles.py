import sys, os
sys.path.insert(0, os.path.dirname(__file__))
from kit_common import *
import bpy, math
from mathutils import Vector

OUT = '/home/claude/kit/out'
sc = reset()


def load(name):
    bpy.ops.import_scene.fbx(filepath=f'{OUT}/{name}.fbx')
    o = bpy.context.selected_objects[0]
    img = bpy.data.images.load(f'{OUT}/T_{name}.png')
    m = bpy.data.materials.new('P_' + name); m.use_nodes = True
    t = m.node_tree.nodes.new('ShaderNodeTexImage'); t.image = img
    b = m.node_tree.nodes['Principled BSDF']
    m.node_tree.links.new(t.outputs['Color'], b.inputs['Base Color'])
    b.inputs['Roughness'].default_value = 0.5
    b.inputs['Coat Weight'].default_value = 0.12 if 'Rock' not in name else 0.0
    o.data.materials.clear(); o.data.materials.append(m)
    o.hide_render = True
    return o


src = {n: load(n) for n in ['Tile_Blue', 'Tile_Green', 'Tile_Rock', 'Tile_Abyss']}
N = 6
rock = {(4, 1), (1, 4)}
abyss = {(2, 2), (3, 2)}
for x in range(N):
    for y in range(N):
        if (x, y) in abyss:
            k = 'Tile_Abyss'
        elif (x, y) in rock:
            k = 'Tile_Rock'
        else:
            k = 'Tile_Blue' if (x + y) % 2 == 0 else 'Tile_Green'
        o = src[k].copy(); o.data = src[k].data
        bpy.context.collection.objects.link(o); o.hide_render = False
        o.location = (x - (N - 1) / 2, y - (N - 1) / 2, 0)
# temporary base slab under the tiles (the border is the next step), with a hole for the abyss
base = principled('base', '#3E6F78', rough=0.8)
for x in range(N):
    for y in range(N):
        if (x, y) in abyss:
            continue
        bpy.ops.mesh.primitive_cube_add(size=1, location=(x - (N - 1) / 2, y - (N - 1) / 2, -0.35))
        c = bpy.context.active_object; c.scale = (1, 1, 0.7); assign(c, base)
# ground
bpy.ops.mesh.primitive_plane_add(size=40, location=(0, 0, -0.71))
assign(bpy.context.active_object, principled('ground', '#F0C9A4', rough=0.9))
# light
w = bpy.data.worlds.new('w'); sc.world = w; w.use_nodes = True
w.node_tree.nodes['Background'].inputs['Color'].default_value = hex_rgb('#FFE7D2')
w.node_tree.nodes['Background'].inputs['Strength'].default_value = 0.9
bpy.ops.object.light_add(type='SUN', location=(0, 0, 10))
s = bpy.context.active_object; s.data.energy = 3.2; s.data.angle = math.radians(12)
s.rotation_euler = (math.radians(40), math.radians(-25), math.radians(30))
# camera like the game: from the south, tilted
bpy.ops.object.camera_add(location=(0, -8.6, 9.4))
cam = bpy.context.active_object; sc.camera = cam
d = Vector((0, 0.2, 0)) - cam.location
cam.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
cam.data.lens = 50
sc.render.resolution_x, sc.render.resolution_y = 900, 760
sc.cycles.samples = 64
sc.cycles.use_denoising = True
sc.view_settings.view_transform = 'Standard'
sc.render.filepath = '/home/claude/kit/preview_tiles.png'
bpy.ops.render.render(write_still=True)
# close-up of each tile
print('PREVIEW_DONE')

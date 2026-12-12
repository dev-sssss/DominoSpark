import sys, os, math, random
sys.path.insert(0, os.path.dirname(__file__))
from kit_common import *
import bpy, bmesh
from mathutils import Vector, noise

OUT = sys.argv[sys.argv.index('--out') + 1] if '--out' in sys.argv else '/home/claude/kit/out'
PREVIEW_ONLY = '--nobake' in sys.argv
os.makedirs(OUT, exist_ok=True)
sc = reset()

BLUE = ('#5FB8EC', '#58B0E6')   # soft sky blue, two close shades for the hand-made tint
GREEN = ('#6BD093', '#63C78B')  # soft mint green
SIDE_DARK = 0.86                # sides are a touch darker than the top


def tile_mesh(name):
    return rounded_box(name, TILE, TILE, TILE_H, 0.07, 5)


def tinted_tile(name, pair):
    o = tile_mesh(name)
    m = principled('mat_' + name, pair[0], rough=0.55, coat=0.15)
    noise_tint(m, pair[0], pair[1], scale=1.6, detail=1.0)
    # darken sides: mix with a darker copy by facing (normal z)
    nt = m.node_tree; b = nt.nodes['Principled BSDF']
    ramp_out = b.inputs['Base Color'].links[0].from_socket
    geo = nt.nodes.new('ShaderNodeNewGeometry')
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    nt.links.new(geo.outputs['Normal'], sep.inputs['Vector'])
    mr = nt.nodes.new('ShaderNodeMapRange')
    mr.inputs['From Min'].default_value = 0.3; mr.inputs['From Max'].default_value = 0.9
    mr.inputs['To Min'].default_value = SIDE_DARK; mr.inputs['To Max'].default_value = 1.0
    nt.links.new(sep.outputs['Z'], mr.inputs['Value'])
    mul = nt.nodes.new('ShaderNodeMix'); mul.data_type = 'RGBA'; mul.blend_type = 'MULTIPLY'
    mul.inputs['Factor'].default_value = 1.0
    nt.links.new(ramp_out, mul.inputs['A'])
    nt.links.new(mr.outputs['Result'], mul.inputs['B'])
    nt.links.new(mul.outputs['Result'], b.inputs['Base Color'])
    assign(o, m)
    return o


def rock_tile(name):
    base = rounded_box(name + '_base', TILE, TILE, TILE_H, 0.07, 5)
    bm = principled('mat_rockbase', '#C9BBA4', rough=0.8)
    noise_tint(bm, '#CFC2AC', '#B9AA92', scale=6, detail=4)
    assign(base, bm)
    random.seed(4)
    rocks = []
    spots = [(-0.17, -0.12, 0.27, '#A6A39D'), (0.19, -0.1, 0.24, '#97938C'), (0.02, 0.2, 0.25, '#ACA79F')]
    for i, (x, y, r, c) in enumerate(spots):
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=4, radius=r)
        s = bpy.context.active_object
        for v in s.data.vertices:
            p = v.co.copy()
            d = 1.0 + 0.10 * noise.noise(p * 3.0 + Vector((i * 3.1, i * 1.7, 0.5))) + 0.03 * noise.noise(p * 12.0)
            v.co = Vector((p.x * d, p.y * d, p.z * d * 0.78))
        s.location = (x, y, TILE_H + r * 0.30)
        bpy.ops.object.shade_smooth()
        bpy.ops.object.transform_apply(location=True)
        rm = principled('mat_rock%d' % i, c, rough=0.75)
        noise_tint(rm, c, '#86827B', scale=5, detail=6)
        assign(s, rm)
        rocks.append(s)
    return join([base] + rocks, name)


def abyss(name):
    bm_ = bmesh.new()
    h0, h1, w = TILE_H, -0.70, 0.5
    # four inner walls facing inward + floor
    quads = [
        [(-w, -w, h1), (w, -w, h1), (w, -w, h0), (-w, -w, h0)],
        [(w, -w, h1), (w, w, h1), (w, w, h0), (w, -w, h0)],
        [(w, w, h1), (-w, w, h1), (-w, w, h0), (w, w, h0)],
        [(-w, w, h1), (-w, -w, h1), (-w, -w, h0), (-w, w, h0)],
        [(-w, -w, h1), (-w, w, h1), (w, w, h1), (w, -w, h1)],
    ]
    for q in quads:
        bm_.faces.new([bm_.verts.new(v) for v in q])
    bmesh.ops.reverse_faces(bm_, faces=bm_.faces[:4])
    me = bpy.data.meshes.new(name); bm_.to_mesh(me)
    o = bpy.data.objects.new(name, me); bpy.context.collection.objects.link(o)
    # subdivide walls so the gradient bakes smoothly
    bpy.context.view_layer.objects.active = o; o.select_set(True)
    m = principled('mat_abyss', '#0E2A33', rough=0.9)
    nt = m.node_tree; b = nt.nodes['Principled BSDF']
    tc = nt.nodes.new('ShaderNodeTexCoord'); sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    nt.links.new(tc.outputs['Object'], sep.inputs['Vector'])
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    mr = nt.nodes.new('ShaderNodeMapRange')
    mr.inputs['From Min'].default_value = h1; mr.inputs['From Max'].default_value = h0
    nt.links.new(sep.outputs['Z'], mr.inputs['Value'])
    ramp.color_ramp.elements[0].color = hex_rgb('#061316')
    ramp.color_ramp.elements[1].color = hex_rgb('#2E6A72')
    nt.links.new(mr.outputs['Result'], ramp.inputs['Fac'])
    nt.links.new(ramp.outputs['Color'], b.inputs['Base Color'])
    assign(o, m)
    return o


models = {
    'Tile_Blue': tinted_tile('Tile_Blue', BLUE),
    'Tile_Green': tinted_tile('Tile_Green', GREEN),
    'Tile_Rock': rock_tile('Tile_Rock'),
    'Tile_Abyss': abyss('Tile_Abyss'),
}

if not PREVIEW_ONLY:
    for i, o in enumerate(models.values()):
        o.location = (i * 4.0, 0, 0)
    for n, o in models.items():
        bake_basecolor_ao(o, 512, f'{OUT}/T_{n}.png', ao_strength=0.5 if n != 'Tile_Abyss' else 0.0)
        o.location = (0, 0, 0)
        export_fbx([o], f'{OUT}/{n}.fbx')
    bpy.ops.wm.save_as_mainfile(filepath=f'{OUT}/tiles_source.blend')
print('MODELS_DONE')

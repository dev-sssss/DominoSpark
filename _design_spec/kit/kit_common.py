"""Shared helpers for the Domino Spark Juicy kit (Blender 5.x, run with bpy).

Kit rules (locked):
- 1 unit = 1 tile pitch. Tiles are 0.96 x 0.96 with a 0.04 gap.
- Tile height TILE_H = 0.30. Every piece placed on a tile has its pivot at the
  bottom centre and sits at y = TILE_H.
- "North" is +Z in Unity (+Y in Blender). Rotatable pieces are modelled facing north.
- Each model gets one 1024 px base-colour texture with ambient occlusion baked in.
"""
import bpy, bmesh, math, os
from mathutils import Vector

TILE = 0.96
TILE_H = 0.30


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    sc.cycles.device = 'CPU'
    sc.unit_settings.system = 'METRIC'
    return sc


def hex_rgb(h, a=1.0):
    h = h.lstrip('#')
    c = [int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    lin = [((x + 0.055) / 1.055) ** 2.4 if x > 0.04045 else x / 12.92 for x in c]
    return (*lin, a)


def rounded_box(name, sx, sy, sz, bevel, segs=4, z0=0.0):
    bpy.ops.mesh.primitive_cube_add(size=1)
    o = bpy.context.active_object
    o.name = name
    o.scale = (sx, sy, sz)
    bpy.ops.object.transform_apply(scale=True)
    o.location = (0, 0, z0 + sz / 2)
    m = o.modifiers.new('bevel', 'BEVEL')
    m.width = bevel
    m.segments = segs
    m.limit_method = 'NONE'
    m.harden_normals = False
    bpy.ops.object.modifier_apply(modifier='bevel')
    bpy.ops.object.shade_smooth()
    bpy.ops.object.transform_apply(location=True)
    return o


def principled(name, color, rough=0.5, metal=0.0, coat=0.0, emission=None, estrength=0.0):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    b = mat.node_tree.nodes['Principled BSDF']
    b.inputs['Base Color'].default_value = hex_rgb(color) if isinstance(color, str) else color
    b.inputs['Roughness'].default_value = rough
    b.inputs['Metallic'].default_value = metal
    if coat:
        b.inputs['Coat Weight'].default_value = coat
    if emission:
        b.inputs['Emission Color'].default_value = hex_rgb(emission)
        b.inputs['Emission Strength'].default_value = estrength
    return mat


def noise_tint(mat, color_a, color_b, scale=6.0, detail=3.0):
    """Mix two close colours with noise so a flat colour gets a soft, hand-made look."""
    nt = mat.node_tree
    b = nt.nodes['Principled BSDF']
    tc = nt.nodes.new('ShaderNodeTexCoord')
    nz = nt.nodes.new('ShaderNodeTexNoise')
    nz.inputs['Scale'].default_value = scale
    nz.inputs['Detail'].default_value = detail
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    ramp.color_ramp.elements[0].position = 0.35
    ramp.color_ramp.elements[1].position = 0.65
    ramp.color_ramp.elements[0].color = hex_rgb(color_a)
    ramp.color_ramp.elements[1].color = hex_rgb(color_b)
    nt.links.new(tc.outputs['Object'], nz.inputs['Vector'])
    nt.links.new(nz.outputs['Fac'], ramp.inputs['Fac'])
    nt.links.new(ramp.outputs['Color'], b.inputs['Base Color'])
    return mat


def assign(o, mat):
    o.data.materials.clear()
    o.data.materials.append(mat)


def join(objs, name):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    o = bpy.context.active_object
    o.name = name
    return o


def smart_uv(o, margin=0.02):
    bpy.ops.object.select_all(action='DESELECT')
    o.select_set(True)
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(60), island_margin=margin)
    bpy.ops.object.mode_set(mode='OBJECT')


def bake_basecolor_ao(o, size, out_png, ao_strength=0.55, samples=48):
    """Bake (base colour x ambient occlusion) of every material on o into one texture,
    then replace o's materials with a single textured material. Returns that material."""
    sc = bpy.context.scene
    sc.cycles.samples = samples
    smart_uv(o)
    img = bpy.data.images.new(os.path.basename(out_png), size, size, alpha=False)
    # bake diffuse colour
    for mat in o.data.materials:
        nt = mat.node_tree
        n = nt.nodes.new('ShaderNodeTexImage'); n.image = img; n.name = 'BAKE'
        nt.nodes.active = n
    bpy.ops.object.select_all(action='DESELECT'); o.select_set(True); bpy.context.view_layer.objects.active = o
    sc.render.bake.use_pass_direct = False
    sc.render.bake.use_pass_indirect = False
    sc.render.bake.use_pass_color = True
    sc.render.bake.margin = 8
    bpy.ops.object.bake(type='DIFFUSE')
    col = [p for p in img.pixels]
    # bake AO into a second image
    ao = bpy.data.images.new('ao_' + os.path.basename(out_png), size, size, alpha=False)
    for mat in o.data.materials:
        mat.node_tree.nodes['BAKE'].image = ao
    bpy.ops.object.bake(type='AO')
    aop = ao.pixels[:]
    out = []
    for i in range(0, len(col), 4):
        a = aop[i]
        k = 1.0 - ao_strength * (1.0 - a)
        out += [col[i] * k, col[i + 1] * k, col[i + 2] * k, 1.0]
    img.pixels = out
    img.filepath_raw = out_png
    img.file_format = 'PNG'
    img.save()
    # single textured material
    rough = o.data.materials[0].node_tree.nodes['Principled BSDF'].inputs['Roughness'].default_value
    tm = bpy.data.materials.new('M_' + o.name)
    tm.use_nodes = True
    tex = tm.node_tree.nodes.new('ShaderNodeTexImage'); tex.image = img
    tm.node_tree.links.new(tex.outputs['Color'], tm.node_tree.nodes['Principled BSDF'].inputs['Base Color'])
    tm.node_tree.nodes['Principled BSDF'].inputs['Roughness'].default_value = rough
    o.data.materials.clear(); o.data.materials.append(tm)
    return tm


def export_fbx(objs, path):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, apply_unit_scale=True,
                             apply_scale_options='FBX_SCALE_UNITS', bake_space_transform=True,
                             axis_forward='-Z', axis_up='Y', object_types={'MESH'},
                             mesh_smooth_type='FACE', path_mode='STRIP', embed_textures=False)

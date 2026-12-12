"""Domino kit.
Domino: ivory body + gold pips. Pivot at bottom centre. Standing upright; faces (pips) point
north/south (+Y/-Y in Blender = +Z/-Z in Unity), so a run travels north-south.
Domino_Straight3: three dominoes in a row through the tile, running south to north.
Domino_Curve3: three dominoes on a quarter circle from the tile's south edge to its east edge.
In both groups every domino is its own object so it can topple on its own."""
import sys, os, math
sys.path.insert(0, os.path.dirname(__file__))
from kit_common import *
import bpy

OUT = sys.argv[sys.argv.index('--out') + 1] if '--out' in sys.argv else '/home/claude/kit/out'
os.makedirs(OUT, exist_ok=True)
sc = reset()

DW, DH, DT = 0.44, 0.80, 0.12          # width across the path, height, thickness along the path
SPACING = 0.31                          # centre-to-centre along a straight run
IVORY = principled('M_DominoIvory', '#F7EFDD', rough=0.32, coat=0.35)
GOLD = principled('M_DominoGold', '#E3AC45', rough=0.25, metal=1.0)
PIPS = {1: [(0, 0)], 2: [(-1, 1), (1, -1)], 3: [(-1, 1), (0, 0), (1, -1)], 4: [(-1, 1), (1, 1), (-1, -1), (1, -1)],
        5: [(-1, 1), (1, 1), (0, 0), (-1, -1), (1, -1)], 6: [(-1, 1), (1, 1), (-1, 0), (1, 0), (-1, -1), (1, -1)]}


def domino(name, top, bottom):
    body = rounded_box(name, DW, DT, DH, 0.035, 4)
    body.data.materials.append(IVORY)
    parts = [body]
    for side in (1, -1):
        y = side * (DT / 2 + 0.0015)
        bpy.ops.mesh.primitive_cube_add(size=1, location=(0, y, DH / 2))
        bar = bpy.context.active_object; bar.scale = (DW * 0.74, 0.006, 0.014)
        bpy.ops.object.transform_apply(scale=True); bar.data.materials.append(GOLD); parts.append(bar)
        for n, zc in ((top, DH * 0.75), (bottom, DH * 0.25)):
            for px, pz in PIPS[n]:
                bpy.ops.mesh.primitive_cylinder_add(vertices=20, radius=0.029, depth=0.006,
                                                    location=(px * 0.115, y, zc + pz * 0.1),
                                                    rotation=(math.pi / 2, 0, 0))
                p = bpy.context.active_object; bpy.ops.object.shade_smooth()
                p.data.materials.append(GOLD); parts.append(p)
    o = join(parts, name)
    bpy.ops.object.transform_apply(location=True, rotation=True)
    return o


def place(o, x, y, rot):
    o.location = (x, y, 0); o.rotation_euler = (0, 0, rot)


# single model
single = domino('Domino', 5, 3)
export_fbx([single], f'{OUT}/Domino.fbx')

bpy.ops.wm.save_as_mainfile(filepath=f'{OUT}/domino_source.blend')
print('DOMINO_DONE')

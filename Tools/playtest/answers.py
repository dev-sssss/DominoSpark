"""Render an answer sheet PNG for a playtest level (board schematic + slot table)."""
import sys, json, math
sys.path.insert(0, '/home/claude/ds/Tools')
import cairocffi as cairo
import generate_domino_levels as G
from generate_domino_levels import *  # noqa

CELL = 56
NAMES = {CAPACITOR: "Capacitor", OVERDRIVE: "Overdrive", PULSE: "Pulse", SPRING: "Spring",
         OVERPASS: "Overpass", TURNTABLE: "Turntable", FIRECRACKER: "Bomb", BOOSTER: "Booster",
         PORTAL: "Portal", PRISM: "Prism"}
SHORT = {CAPACITOR: "CAP", OVERDRIVE: "OD", PULSE: "PUL", SPRING: "SPR", OVERPASS: "OVP",
         TURNTABLE: "TT", FIRECRACKER: "B", BOOSTER: "BST", PORTAL: "P", SWITCH: "SW", GATE: "G",
         CRYSTAL: "", STARTER: "", CROWN: "K", STONE: "", CRACKED: ""}
SIDES = ["up", "right", "down", "left"]


def piece_name(k, m):
    if k == DOMINO:
        pc = popcount(m)
        return {2: "Straight" if m in (5, 10) else "Corner", 3: "Splitter", 4: "Tri-Fork"}.get(pc, "Domino")
    return NAMES.get(k, KIND_TO_CHAR[k])


def how(k, m):
    if k in (FIRECRACKER,) or (k == DOMINO and m == 15) or k == OVERPASS:
        return "any way round"
    if k == SPRING:
        return "launches " + SIDES[single_dir(m)]
    if k == TURNTABLE:
        return "first pass " + ("up-down" if m in (5,) else "left-right")
    sides = [SIDES[d] for d in range(4) if (m >> d) & 1]
    if len(sides) == 2 and m in (5, 10):
        return ("up-down" if m == 5 else "left-right")
    if len(sides) == 3:
        closed = [SIDES[d] for d in range(4) if not (m >> d) & 1][0]
        return "closed side " + closed
    return " + ".join(sides)


def hexc(h, a=1.0):
    h = h.lstrip('#')
    return tuple(int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)) + (a,)


def rrect(cr, x, y, w, h, r):
    cr.new_sub_path()
    cr.arc(x + w - r, y + r, r, -math.pi / 2, 0)
    cr.arc(x + w - r, y + h - r, r, 0, math.pi / 2)
    cr.arc(x + r, y + h - r, r, math.pi / 2, math.pi)
    cr.arc(x + r, y + r, r, math.pi, 3 * math.pi / 2)
    cr.close_path()


def text(cr, s, x, y, size, col, align="c", font="Lilita One"):
    cr.select_font_face(font)
    cr.set_font_size(size)
    xb, yb, tw, th, xa, ya = cr.text_extents(s)
    if align == "c":
        x -= tw / 2 + xb
    cr.move_to(x, y + size * 0.36)
    cr.set_source_rgba(*col)
    cr.show_text(s)


def render(path, out, subtitle):
    lvl = json.load(open(path))
    w, h = lvl["w"], lvl["h"]
    b = G.level_board(lvl)
    tray = G.level_tray(lvl)
    sol = {st["slot"]: (tray[st["tray"]][0], st["m"], st["tray"]) for st in lvl["solution"]}
    slot_cells = [s["x"] + s["y"] * w for s in lvl["slots"]]
    kind, mask, color = b.kind[:], b.mask[:], b.color[:]
    for i, c in enumerate(slot_cells):
        kind[c], mask[c] = sol[i][0], sol[i][1]

    bw, bh = w * CELL, h * CELL
    panel = 600
    W = bw + 80 + panel
    H = max(bh + 170, 200 + 70 * (len(slot_cells) + len(lvl.get("decoys", [])) + 4))
    surf = cairo.ImageSurface(cairo.FORMAT_ARGB32, W, H)
    cr = cairo.Context(surf)
    cr.set_source_rgba(*hexc("#FFF6E6")); cr.paint()
    text(cr, lvl.get("title", "LEVEL"), 40, 46, 44, hexc("#26304D"), "l")
    text(cr, subtitle, 40, 92, 24, hexc("#3A4466"), "l", "DejaVu Sans")
    ox, oy = 40, 130

    rrect(cr, ox - 14, oy - 14, bw + 28, bh + 28, 18)
    cr.set_source_rgba(*hexc("#D9885A")); cr.fill()
    for y in range(h):
        for x in range(w):
            c = x + y * w
            px, py = ox + x * CELL, oy + (h - 1 - y) * CELL
            k = kind[c]
            base = hexc("#5FB8EC") if (x + y) % 2 == 0 else hexc("#6BD093")
            if k == VOID:
                base = hexc("#1E2130")
            rrect(cr, px + 2, py + 2, CELL - 4, CELL - 4, 7)
            cr.set_source_rgba(*base); cr.fill()
            cx, cy = px + CELL / 2, py + CELL / 2
            in_slot = c in slot_cells
            arm = hexc("#E8661F") if in_slot else hexc("#FFF8EA")
            if k in (DOMINO, STARTER, CAPACITOR, OVERDRIVE, PULSE, SWITCH, GATE, TURNTABLE, OVERPASS, SPRING, PORTAL):
                m = mask[c]
                if k == OVERPASS:
                    m = 15
                for d in range(4):
                    if (m >> d) & 1:
                        dx, dy = DX[d], -DY[d]
                        cr.set_line_width(9 if in_slot else 7)
                        cr.set_line_cap(cairo.LINE_CAP_ROUND)
                        cr.move_to(cx, cy); cr.line_to(cx + dx * CELL * 0.48, cy + dy * CELL * 0.48)
                        cr.set_source_rgba(*arm); cr.stroke()
            if k == STARTER:
                cr.arc(cx, cy, 13, 0, 2 * math.pi); cr.set_source_rgba(*hexc("#2E8BEA")); cr.fill()
                text(cr, "S", cx, cy, 16, hexc("#FFFFFF"))
            elif k == CRYSTAL:
                cr.move_to(cx, cy - 15); cr.line_to(cx + 12, cy); cr.line_to(cx, cy + 15); cr.line_to(cx - 12, cy); cr.close_path()
                cr.set_source_rgba(*hexc("#FF5E5B")); cr.fill()
            elif k == STONE or k == CRACKED:
                rrect(cr, cx - 17, cy - 15, 34, 30, 6); cr.set_source_rgba(*hexc("#8D8F99")); cr.fill()
                if k == CRACKED:
                    cr.move_to(cx - 8, cy - 12); cr.line_to(cx + 2, cy); cr.line_to(cx - 4, cy + 12)
                    cr.set_line_width(3); cr.set_source_rgba(*hexc("#3B3D46")); cr.stroke()
            elif k == CROWN:
                cr.arc(cx, cy, 14, 0, 2 * math.pi); cr.set_source_rgba(*hexc("#FFC93C")); cr.fill()
            if k in SHORT and SHORT[k]:
                bg = hexc("#E8661F") if in_slot else hexc("#26304D")
                if k == FIRECRACKER:
                    bg = hexc("#E7443B") if not in_slot else bg
                if k == PORTAL:
                    bg = hexc("#8A4BEA")
                rrect(cr, cx - 21, cy - 12, 42, 24, 8); cr.set_source_rgba(*bg); cr.fill()
                lab = SHORT[k] + (str(color[c]) if k == PORTAL else "")
                text(cr, lab, cx, cy, 15, hexc("#FFFFFF"))
            if k == DOMINO and popcount(mask[c]) == 4:
                cr.arc(cx, cy, 8, 0, 2 * math.pi); cr.set_source_rgba(*arm); cr.fill()
            if in_slot:
                rrect(cr, px + 1, py + 1, CELL - 2, CELL - 2, 8)
                cr.set_line_width(4); cr.set_source_rgba(*hexc("#FFC93C")); cr.stroke()
                i = slot_cells.index(c)
                cr.arc(px + 12, py + 12, 11, 0, 2 * math.pi); cr.set_source_rgba(*hexc("#26304D")); cr.fill()
                text(cr, str(i + 1), px + 12, py + 12, 15, hexc("#FFFFFF"))

    # Answer table.
    tx, ty = ox + bw + 50, oy
    text(cr, "ANSWER", tx, ty + 6, 36, hexc("#26304D"), "l")
    ty += 60
    n = len(tray)
    for i, c in enumerate(slot_cells):
        k, m, ti = sol[i]
        rrect(cr, tx, ty - 26, panel - 40, 56, 12); cr.set_source_rgba(*hexc("#FFFFFF")); cr.fill()
        cr.arc(tx + 28, ty + 2, 17, 0, 2 * math.pi); cr.set_source_rgba(*hexc("#26304D")); cr.fill()
        text(cr, str(i + 1), tx + 28, ty + 2, 20, hexc("#FFFFFF"))
        text(cr, piece_name(k, m), tx + 58, ty - 6, 24, hexc("#E8661F"), "l")
        text(cr, "tray piece %d of %d (from left)  ·  %s" % (ti + 1, n, how(k, m)), tx + 58, ty + 16, 15,
             hexc("#3A4466"), "l", "DejaVu Sans")
        ty += 70
    dec = lvl.get("decoys", [])
    if dec:
        ty += 10
        text(cr, "DECOYS (leave in the tray)", tx, ty, 26, hexc("#8A4BEA"), "l")
        ty += 46
        for ti in dec:
            k, m = tray[ti]
            text(cr, "%s  ·  tray piece %d of %d" % (piece_name(k, m), ti + 1, n), tx + 8, ty, 20, hexc("#3A4466"), "l", "DejaVu Sans")
            ty += 38
    ty += 30
    for line in ["Board: up = top of the screen.", "Orange = the piece you place.",
                 "Gold frame + number = slot.", "S start   ◆ goal   grey = rock"]:
        text(cr, line, tx, ty, 16, hexc("#3A4466"), "l", "DejaVu Sans"); ty += 28
    surf.write_to_png(out)


if __name__ == "__main__":
    render(sys.argv[1], sys.argv[2], sys.argv[3])

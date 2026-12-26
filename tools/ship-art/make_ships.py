#!/usr/bin/env python3
"""
Draws the ship classes that came after the first approved set (game/Art/Ships), in the same style and
from the same kit of parts: hull, bells, tanks, radiators, turrets, racks, dishes, containers.

    python3 tools/ship-art/make_ships.py [folder]

Writes {name}.svg and {name}-cutaway.svg, nose right, plume left. It prints each drawing's hull share (how
much of its width is ship and not plume): copy those numbers into ShipArt.HullShare. Every drawing is
mirrored about MID, as the slots come in pairs. The first six drawings are not made here.
"""
import os
import sys

MID = 88.0
SCALE = 4
PLUME = 64  # room for the plume behind the bells

DEFS = """<linearGradient id="hs" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#cfd8e6"/><stop offset=".5" stop-color="#7f8ea6"/><stop offset="1" stop-color="#3a4558"/></linearGradient>
<linearGradient id="dk" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#7d899c"/><stop offset=".5" stop-color="#3d4656"/><stop offset="1" stop-color="#151a24"/></linearGradient>
<linearGradient id="ar" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#cdbfa6"/><stop offset=".45" stop-color="#8a7d68"/><stop offset="1" stop-color="#2e2820"/></linearGradient>
<linearGradient id="rd" x1="0" y1="1" x2="0" y2="0"><stop offset="0" stop-color="#ff7a3c" stop-opacity=".9"/><stop offset="1" stop-color="#5a2a18" stop-opacity=".8"/></linearGradient>
<linearGradient id="tk" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#eef9ff"/><stop offset=".35" stop-color="#9fd8f5"/><stop offset="1" stop-color="#1f4b63"/></linearGradient>
<linearGradient id="gr" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#d9ffe6"/><stop offset=".4" stop-color="#7fe0a8"/><stop offset="1" stop-color="#1f5a3c"/></linearGradient>"""


def n(v):
    return f"{v:.1f}".rstrip("0").rstrip(".")


def rect(x, y, w, h, fill, stroke="#aeb9cb", sw=.6, rx=0.0, extra=""):
    r = f' rx="{n(rx)}"' if rx else ""
    return f'<rect x="{n(x)}" y="{n(y)}" width="{n(w)}" height="{n(h)}"{r} fill="{fill}" stroke="{stroke}" stroke-width="{n(sw) if sw >= 1 else sw}"{extra}/>'


def path(d, fill="none", stroke="#aeb9cb", sw=.6, extra=""):
    return f'<path d="{d}" fill="{fill}" stroke="{stroke}" stroke-width="{n(sw) if sw >= 1 else sw}"{extra}/>'


def mirrored(parts):
    """Parts on the upper side, and the same again below the middle line."""
    body = "".join(parts)
    return body + f'<g transform="translate(0 {n(2 * MID)}) scale(1 -1)">{body}</g>'


def engines(x, offsets, half):
    """Bells whose throats sit at x (the stern), one per offset from the middle, each with its plume."""
    out = []
    for o in offsets:
        y = MID + o
        out.append(f'<ellipse cx="{n(x - 42)}" cy="{n(y)}" rx="34" ry="{n(half * .85)}" fill="#bfeaff" opacity=".18"/>'
                   f'<ellipse cx="{n(x - 28)}" cy="{n(y)}" rx="16" ry="{n(half * .37)}" fill="#fff" opacity=".35"/>')
    for o in offsets:
        y = MID + o
        out.append(path(f"M{n(x)} {n(y - half * .55)} L{n(x - 14)} {n(y - half * .95)} L{n(x - 14)} {n(y + half * .95)} L{n(x)} {n(y + half * .55)} Z", "url(#dk)", "#a9b3c2"))
    return "".join(out)


def hull(x0, x1, half, nose, seams=7, fill="url(#hs)", tip=0.0):
    """A long hull with a pointed nose (tip: half height of a blunt nose), and plate seams."""
    shoulder = x1 - nose
    out = [path(f"M{n(x0)} {n(MID - half)} L{n(shoulder)} {n(MID - half)} L{n(x1)} {n(MID - tip)} L{n(x1)} {n(MID + tip)} L{n(shoulder)} {n(MID + half)} L{n(x0)} {n(MID + half)} Z",
                fill, "#e6ecf5", .7, ' stroke-opacity=".35"')]
    for i in range(1, seams + 1):
        x = x0 + (shoulder - x0) * i / (seams + 1)
        out.append(path(f"M{n(x)} {n(MID - half + 1)} V{n(MID + half - 1)}", stroke="#3b4454", extra=' stroke-opacity=".55"'))
    return "".join(out)


def windows(x, y, count, step=8.0, colour="#ffe2a8"):
    return f'<g fill="{colour}">' + "".join(f'<rect x="{n(x + i * step)}" y="{n(y)}" width="{n(step / 2)}" height="2.6" rx=".8"/>' for i in range(count)) + "</g>"


def tank(x, y, w, h):
    seams = "".join(f"M{n(x + w * k)} {n(y + .5)} V{n(y + h - .5)} " for k in (.3, .5, .7))
    return rect(x, y, w, h, "url(#tk)", "#d6f3ff", .6, h / 2, ' stroke-opacity=".5"') + path(seams.strip(), stroke="#1f4b63", sw=.5, extra=' stroke-opacity=".6"')


def ball(x, y, r):
    return (f'<circle cx="{n(x)}" cy="{n(y)}" r="{n(r)}" fill="url(#tk)" stroke="#d6f3ff" stroke-opacity=".5" stroke-width=".6"/>'
            + path(f"M{n(x - r)} {n(y)} Q{n(x)} {n(y + r * .45)} {n(x + r)} {n(y)}", stroke="#1f4b63", sw=.5, extra=' stroke-opacity=".6"'))


def radiator(x, base, w, h, fins=3):
    """A swept radiator panel standing on the hull's top line at base."""
    lead = min(8.0, w * .3)
    out = [path(f"M{n(x)} {n(base)} L{n(x + lead)} {n(base - h)} L{n(x + w)} {n(base - h)} L{n(x + w)} {n(base)} Z", "url(#rd)", "#c98a6a")]
    for i in range(1, fins + 1):
        fx = x + lead + (w - lead) * i / (fins + 1)
        out.append(path(f"M{n(fx)} {n(base - 2)} V{n(base - h + 2)}", stroke="#2b1c18", extra=' stroke-opacity=".5"'))
    return "".join(out)


def turret(x, base, barrel=24.0, k=1.0):
    """A twin railgun turret on the top line at base; k scales it."""
    return (path(f"M{n(x)} {n(base)} L{n(x + 4 * k)} {n(base - 7 * k)} L{n(x + 18 * k)} {n(base - 7 * k)} L{n(x + 22 * k)} {n(base)} Z", "url(#dk)")
            + f'<rect x="{n(x + 11 * k)}" y="{n(base - 9.5 * k)}" width="{n(barrel)}" height="{n(2.4 * k)}" fill="#c3cddc"/>'
            + f'<rect x="{n(x + 11 * k)}" y="{n(base - 6 * k)}" width="{n(barrel)}" height="{n(1.8 * k)}" fill="#6f7c90"/>'
            + f'<rect x="{n(x + 11 * k + barrel - 3)}" y="{n(base - 9.5 * k)}" width="2" height="{n(2.4 * k)}" fill="#5cc8ff"/>')


def point_defence(x, base, r=5.0):
    y = base - r * .6
    return (f'<circle cx="{n(x)}" cy="{n(y)}" r="{n(r)}" fill="url(#dk)" stroke="#aeb9cb" stroke-width=".6"/>'
            + path(f"M{n(x)} {n(y)} l{n(r * 2.4)} {n(-r * 1.2)}", stroke="#c3cddc", sw=1.6))


def rack(x, base, cells=2, h=10.0):
    """A missile rack: a box with a missile in each cell."""
    out = [rect(x, base - h, cells * 12, h, "url(#dk)", "#ff9a3c", .7, 1.5, ' stroke-opacity=".6"')]
    for i in range(cells):
        mx, my = x + 2 + i * 12, base - h / 2
        out.append(path(f"M{n(mx)} {n(my - 1)} h6 l2.5 1 l-2.5 1 h-6 Z", "#d9c4a0", "none", 0))
    return "".join(out)


def armour(x0, x1, base, h, lean=8.0):
    """An armour slab along the top line."""
    seams = " ".join(f"M{n(x0 + (x1 - x0) * k)} {n(base - .5)} V{n(base - h + .5)}" for k in (.25, .5, .75))
    return (path(f"M{n(x0)} {n(base)} L{n(x0 + lean)} {n(base - h)} L{n(x1 - lean)} {n(base - h)} L{n(x1)} {n(base)} Z", "url(#ar)", "#efe3cc", .5, ' stroke-opacity=".3"')
            + path(seams, stroke="#2e2820", sw=.5, extra=' stroke-opacity=".6"'))


def dish(x, base, r=7.0, stalk=5.0, glow="#c08cff"):
    y = base - stalk
    return (path(f"M{n(x)} {n(base)} V{n(y)}", sw=1.4)
            + path(f"M{n(x - r)} {n(y)} Q{n(x)} {n(y - r)} {n(x + r)} {n(y)} Z", "#c3cddc", "#e6ecf5", .5)
            + f'<circle cx="{n(x)}" cy="{n(y - r * .45)}" r="1.6" fill="{glow}"/>')


def container(x, y, w, h, fill):
    return (rect(x, y, w, h, fill, "#0b1222", .7)
            + path(f"M{n(x + w / 3)} {n(y)} V{n(y + h)} M{n(x + w * 2 / 3)} {n(y)} V{n(y + h)}", stroke="#0b1222", sw=.5, extra=' stroke-opacity=".4"')
            + path(f"M{n(x + 1)} {n(y + 1)} H{n(x + w - 1)}", stroke="#ffffff", sw=.6, extra=' stroke-opacity=".25"'))


def cells(x, y, w, h, columns, rows, stroke="#8fd0ff"):
    """A flat sensor array: a dark panel ruled into cells."""
    lines = [f"M{n(x + w * i / columns)} {n(y)} V{n(y + h)}" for i in range(1, columns)] + [f"M{n(x)} {n(y + h * i / rows)} H{n(x + w)}" for i in range(1, rows)]
    return rect(x, y, w, h, "#1d3550", stroke, .7, 1) + path(" ".join(lines), stroke=stroke, sw=.45, extra=' stroke-opacity=".55"')


BAYS = {
    "crew": ("#e0c48f", 26), "life": ("#7fe0a8", 12), "reactor": ("#ff9a5c", 12), "fuel": ("#9fd8f5", 12), "magazine": ("#ff9a3c", 12),
    "shield": ("#5ef0d0", 26), "sensors": ("#c08cff", 12), "stores": ("#d9c4a0", 18), "cradles": ("#7fe0a8", 26), "troops": ("#e8785a", 26), "computer": ("#8fd0ff", 12),
}


def cutaway(x, bays, h=24.0):
    """The hull opened up from x: one coloured bay after another."""
    k = min(1.0, (h - 5) / 15)  # shallow openings have smaller fittings
    width = sum(BAYS[b][1] + 2 for b in bays) + 2
    top = MID - h / 2
    out = [rect(x, top, width, h, "#070b14", "#cfd8e6", .6, 2, ' stroke-opacity=".5"')]
    at = x + 2
    for b in bays:
        colour, w = BAYS[b]
        out.append(rect(at, top + 2, w, h - 4, colour, "#070b14", .8, 1.5, ' fill-opacity=".85"'))
        mid = at + w / 2
        if b in ("crew", "troops", "cradles"):
            # Decks with bunks (or seats, or cradles) in rows.
            rows = 3 if h >= 20 else 2
            for r in range(rows):
                for c in range(5):
                    out.append(f'<rect x="{n(at + 3 + c * 4.4)}" y="{n(top + 4.5 + r * (h - 8) / rows)}" width="2.8" height="2.4" rx=".6" fill="#fff6dc"/>')
        elif b == "reactor":
            out.append(f'<circle cx="{n(mid)}" cy="{n(MID)}" r="{n(4 * k)}" fill="#fff" opacity=".65"/><circle cx="{n(mid)}" cy="{n(MID)}" r="{n(1.8 * k)}" fill="#ff7a3c"/>')
        elif b == "magazine":
            for r in range(3):
                out.append(path(f"M{n(at + 2)} {n(MID - 5 + r * 4.4)} h6 l2 1 l-2 1 h-6 Z", "#5a3510", "none", 0))
        elif b == "shield":
            out.append(f'<ellipse cx="{n(mid)}" cy="{n(MID)}" rx="9" ry="5" fill="none" stroke="#0b4a40" stroke-width="1.2"/><circle cx="{n(mid)}" cy="{n(MID)}" r="2.2" fill="#fff"/>')
        elif b in ("fuel", "life"):
            out.append(rect(at + 3, top + 5, w - 6, h - 10, "#ffffff", "none", 0, 3, ' fill-opacity=".35"'))
        elif b == "stores":
            for r in range(2 if h >= 20 else 1):
                for c in range(2):
                    y = MID - 7 + r * 7.5 if h >= 20 else MID - 2.5
                    out.append(rect(at + 2.5 + c * 7, y, 6, 6 if h >= 20 else 5, "#8a5a3a", "#3a2412", .5))
        else:
            out.append(path(" ".join(f"M{n(at + 3)} {n(MID + o * k)} H{n(at + w - 3)}" for o in (-5, 0, 5)), stroke="#1c2230", sw=1.2 * k))
        at += w + 2
    return "".join(out)


# ---- The ships. Each returns (stern x, right edge, half height, body, cutaway) ----

def scout():
    """A needle with big drop tanks for its long legs, and a sensor boom for a nose."""
    top = MID - 7
    body = engines(110, [0], 11) + mirrored([tank(131, top - 10, 48, 11), path(f"M140 {n(top)} V{n(top - 2)} M170 {n(top)} V{n(top - 2)}", sw=1.6), radiator(113, top, 15, 9, 2)])
    body += hull(110, 206, 7, 22, 6) + windows(178, MID - 3.4, 3, 6)
    body += mirrored([dish(190, top + 1, 5, 4)])
    body += path(f"M206 {n(MID)} H226", stroke="#c3cddc", sw=1.8) + path(f"M212 {n(MID - 5)} V{n(MID + 5)} M218 {n(MID - 3.5)} V{n(MID + 3.5)}", sw=1)
    body += f'<circle cx="226" cy="{n(MID)}" r="2" fill="#c08cff"/>'
    return 110, 230, 20, body, cutaway(127, ["fuel", "reactor", "sensors"], 11)


def decoy_drone():
    """No crew and no windows: an engine, a bare truss, and big emitter panels that shout like warships."""
    body = engines(110, [0], 10) + rect(110, MID - 7, 24, 14, "url(#hs)", "#e6ecf5", .7, 2, ' stroke-opacity=".35"')
    top, low = MID - 4, MID + 4
    zig = " ".join(f"L{134 + 8 * i} {n(low if i % 2 else top)}" for i in range(1, 7))
    body += path(f"M134 {n(top)} H182 M134 {n(low)} H182", stroke="#aeb9cb", sw=1.4) + path(f"M134 {n(top)} {zig}", stroke="#7d899c", sw=.9)
    panels = []
    for x in (139, 161):
        panels.append(path(f"M{x + 7} {n(top)} V{n(top - 5)}", sw=1.4))
        panels.append(path(f"M{x} {n(top - 5)} L{x + 3} {n(top - 21)} L{x + 17} {n(top - 21)} L{x + 14} {n(top - 5)} Z", "#3a2a5c", "#c08cff", .8))
        panels.append(path(f"M{x + 1} {n(top - 10)} H{x + 15} M{x + 2} {n(top - 15.5)} H{x + 16} M{x + 7} {n(top - 5)} L{x + 10} {n(top - 21)}", stroke="#c08cff", sw=.5, extra=' stroke-opacity=".7"'))
        panels.append(f'<circle cx="{x + 8.5}" cy="{n(top - 13)}" r="2.2" fill="#f0e2ff"/>')
    body += mirrored(panels)
    body += tank(112, MID - 4, 18, 8)
    body += path(f"M182 {n(MID - 7)} L192 {n(MID - 7)} L200 {n(MID)} L192 {n(MID + 7)} L182 {n(MID + 7)} Z", "url(#dk)") + f'<circle cx="191" cy="{n(MID)}" r="2.6" fill="#c08cff"/>'
    cut = rect(136, MID - 6, 44, 12, "#070b14", "#cfd8e6", .6, 2, ' stroke-opacity=".5"')
    for i, colour in enumerate(("#ff9a5c", "#8fd0ff", "#c08cff")):
        cut += rect(138 + i * 13.6, MID - 4, 12.6, 8, colour, "#070b14", .8, 1.5, ' fill-opacity=".85"')
    return 110, 204, 27, body, cut


def picket():
    """A slim hull carrying two broad sensor arrays and a dish: all eyes, one small gun."""
    top = MID - 8
    body = engines(110, [0], 12) + mirrored([radiator(114, top, 18, 12, 2), path(f"M150 {n(top)} V{n(top - 6)} M172 {n(top)} V{n(top - 6)}", sw=1.6),
                                             cells(140, top - 20, 42, 14, 7, 3), dish(194, top + 1, 7, 5)])
    body += hull(110, 216, 8, 22, 6) + windows(178, MID - 4, 3, 6)
    body += path(f"M216 {n(MID)} H228", stroke="#c3cddc", sw=1.6) + f'<circle cx="228" cy="{n(MID)}" r="1.8" fill="#c08cff"/>'
    body += point_defence(204, MID - 5, 3.4)
    return 110, 232, 30, body, cutaway(132, ["reactor", "sensors", "sensors"], 13)


def supply_tender():
    """A little of everything: a pair of fuel balls, a few containers and a crane."""
    top = MID - 7
    body = engines(110, [0], 11) + mirrored([container(152, top - 13, 14, 13, "#8a5a3a"), container(167.5, top - 13, 14, 13, "#3a7a5a"),
                                             path(f"M186 {n(top)} V{n(top - 9)} L172 {n(top - 17)} L160 {n(top - 17)}", stroke="#f2c14e", sw=1.6), path(f"M160 {n(top - 17)} V{n(top - 14)}", stroke="#c3cddc", sw=.8)])
    body += hull(110, 214, 7, 18, 6) + mirrored([ball(134, MID - 12, 11), dish(196, top + 1, 4, 3, "#5cc8ff")])
    body += windows(190, MID - 3.4, 3, 5)
    return 110, 218, 27, body, cutaway(146, ["reactor", "stores"], 12)


def siege_monitor():
    """A blunt slab of armour round three pairs of heavy railguns, slow on three small bells."""
    half, top = 24, MID - 24
    body = engines(100, [-14, 0, 14], 7.5) + mirrored([radiator(106, top - 1, 24, 16)])
    # The heaviest pair runs along the hull and out past the nose.
    body += mirrored([rect(232, MID - 17, 78, 4.4, "#c3cddc", "#3b4454", .5), rect(232, MID - 11.6, 78, 2.6, "#6f7c90", "#3b4454", .4), rect(304, MID - 17, 3, 4.4, "#5cc8ff", "none", 0)])
    body += hull(100, 284, half, 26, 6, tip=13)
    body += mirrored([armour(134, 256, top + 1, 9, 10), armour(150, 240, top - 8, 5, 8), turret(158, top - 12, 38, 1.2), turret(204, top - 12, 38, 1.2), point_defence(262, top + 2, 4.6)])
    body += path(f"M258 {n(top)} L284 {n(MID - 13)} L284 {n(MID + 13)} L258 {n(MID + 24)} L264 {n(MID)} Z", "url(#ar)", "#efe3cc", .6, ' stroke-opacity=".4"')
    body += mirrored([path(f"M112 {n(MID - 14)} H250", stroke="#3b4454", sw=.8, extra=' stroke-opacity=".6"')]) + windows(214, MID - 10, 4)
    return 100, 314, 48, body, cutaway(118, ["crew", "life", "reactor", "reactor", "magazine", "magazine", "shield"], 24)


def capital():
    """The longest hull: three turret pairs, missile cells, a command tower and two rows of radiators."""
    half, top = 20, MID - 20
    body = engines(96, [-12, 0, 12], 7) + mirrored([radiator(100, top, 30, 26, 4), radiator(134, top, 24, 20)])
    body += hull(96, 392, half, 40, 10, tip=3)
    body += mirrored([armour(166, 356, top + 1, 6, 10), turret(176, top - 5, 32), turret(224, top - 5, 32), rack(272, top - 4, 3, 9), turret(312, top - 5, 32),
                      point_defence(166, top + 1, 4.4), point_defence(350, top + 1, 4.4), path(f"M108 {n(MID - 13)} H350", stroke="#3b4454", sw=.7, extra=' stroke-opacity=".6"')])
    body += tank(110, MID - 9, 50, 18)
    body += path(f"M352 {n(top)} L392 {n(MID - 3)} L392 {n(MID + 3)} L352 {n(MID + 20)} L360 {n(MID)} Z", "url(#ar)", "#efe3cc", .6, ' stroke-opacity=".4"')
    body += mirrored([windows(276, MID - 11, 9), windows(280, MID - 6, 8)])
    body += rect(286, MID - 3, 52, 6, "url(#dk)", "#aeb9cb", .6, 3) + windows(292, MID - 1.3, 5, 9, "#bfeaff")
    body += mirrored([dish(338, top - 4, 5, 4)])
    return 96, 396, 50, body, cutaway(112, ["crew", "life", "reactor", "reactor", "shield", "fuel", "magazine", "magazine", "crew"], 26)


def bulk_freighter():
    """A freighter's spine, longer, with the containers stacked two deep on each side."""
    colours = ["#8a5a3a", "#3a6a8a", "#7a7a3a", "#5a3a7a", "#3a7a5a", "#8a3a3a"]
    top = MID - 7
    body = engines(96, [-5, 5], 6) + hull(96, 360, 7, 18, 9)
    boxes = "".join(container(112 + i * 26, y, 24, 17, colours[(i * 2 + r * 3) % 6]) for i in range(8) for r, y in enumerate((top - 17, top - 35)))
    boxes += "".join(container(112 + i * 26, y, 24, 17, colours[(i * 5 + r * 2 + 3) % 6]) for i in range(8) for r, y in enumerate((MID + 7, MID + 25)))
    rails = path(f"M110 {n(top - 36)} H320 M110 {n(top - 36)} V{n(top)} M320 {n(top - 36)} V{n(top)}", stroke="#c3cddc", sw=1.4)
    body += boxes + mirrored([rails, point_defence(348, top + 1, 4)])
    body += rect(324, MID - 11, 18, 22, "url(#hs)", "#e6ecf5", .6, 2) + windows(327, MID - 7, 2, 7) + windows(327, MID + 4.4, 2, 7)
    return 96, 364, 47, body, cutaway(268, ["crew", "reactor"], 13)


def settler_ship():
    """Two fat living drums full of windows and a green dome between them, behind a landing shield."""
    top = MID - 8
    body = engines(100, [0], 13) + hull(100, 262, 8, 4, 5, tip=7) + mirrored([radiator(103, top, 16, 14, 2)])
    for x in (124, 190):
        body += rect(x, MID - 23, 42, 46, "url(#hs)", "#e6ecf5", .7, 7, ' stroke-opacity=".5"')
        body += path(f"M{x + 9} {n(MID - 22)} V{n(MID + 22)} M{x + 33} {n(MID - 22)} V{n(MID + 22)}", stroke="#3b4454", extra=' stroke-opacity=".6"')
        for y in (-17, -10, 7.4, 14.4):
            body += windows(x + 12, MID + y, 4, 5)
    body += f'<ellipse cx="178" cy="{n(MID)}" rx="9" ry="18" fill="url(#gr)" stroke="#d9ffe6" stroke-opacity=".6" stroke-width=".7"/>' + path(f"M178 {n(MID - 18)} V{n(MID + 18)} M170 {n(MID - 8)} H186 M170 {n(MID + 8)} H186", stroke="#1f5a3c", sw=.5)
    body += mirrored([path(f"M236 {n(top)} L246 {n(top - 13)} L256 {n(top - 13)}", stroke="#c3cddc", sw=1.8), path(f"M253 {n(top - 16)} V{n(top - 10)}", stroke="#c3cddc", sw=1.8), point_defence(238, top + 1, 3.6)])
    body += path(f"M260 {n(MID - 25)} Q288 {n(MID - 12)} 288 {n(MID)} Q288 {n(MID + 12)} 260 {n(MID + 25)} Q267 {n(MID)} 260 {n(MID - 25)} Z", "url(#ar)", "#efe3cc", .7, ' stroke-opacity=".5"')
    body += path(f"M268 {n(MID - 19)} Q277 {n(MID)} 268 {n(MID + 19)}", stroke="#2e2820", extra=' stroke-opacity=".6"')
    return 100, 292, 28, body, cutaway(126, ["life", "cradles", "cradles", "stores", "reactor"], 24)


def troop_ship():
    """An armoured box with drop pods racked along both flanks and a boarding clamp for a nose."""
    top = MID - 13
    body = engines(100, [-6, 6], 6.5) + mirrored([radiator(103, top, 18, 13, 2)]) + hull(100, 256, 13, 18, 6, tip=8)
    pods = []
    for i in range(7):
        x = 128 + i * 14.5
        pods.append(path(f"M{n(x)} {n(top)} V{n(top - 8)} Q{n(x + 5.5)} {n(top - 17)} {n(x + 11)} {n(top - 8)} V{n(top)} Z", "url(#dk)", "#e8785a", .7))
        pods.append(path(f"M{n(x + 1)} {n(top - 7)} H{n(x + 10)}", stroke="#e8785a", sw=1.2))
    pods.append(rect(126, top - 1.5, 104, 3, "#6f7c90", "#3b4454", .4))
    pods.append(point_defence(240, top + 2, 4))
    pods.append(path(f"M250 {n(MID - 9)} L264 {n(MID - 12)} L270 {n(MID - 5)} L264 {n(MID - 6)} L256 {n(MID - 4)} Z", "url(#ar)", "#efe3cc", .6, ' stroke-opacity=".5"'))
    body += mirrored(pods)
    body += path(f"M196 {n(top + 1.5)} L206 {n(top + 1.5)} L194 {n(MID + 11.5)} L184 {n(MID + 11.5)} Z", "#c2452f", "none", 0) + windows(212, MID - 6, 4, 6)
    return 100, 274, 30, body, cutaway(116, ["reactor", "troops", "troops", "stores"], 20)


SHIPS = {
    "supply-tender": supply_tender, "scout": scout, "decoy-drone": decoy_drone, "picket": picket, "siege-monitor": siege_monitor,
    "capital": capital, "bulk-freighter": bulk_freighter, "colony-ship": settler_ship, "troop-ship": troop_ship,
}


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "..", "..", "game", "Art", "Ships")
    for name, draw in SHIPS.items():
        stern, right, half, body, cut = draw()
        bell = stern - 14
        left = bell - PLUME
        width, height = right - left, 2 * (half + 4)
        head = (f'<svg xmlns="http://www.w3.org/2000/svg" width="{n(width * SCALE)}" height="{n(height * SCALE)}" '
                f'viewBox="{n(left)} {n(MID - half - 4)} {n(width)} {n(height)}"><defs>\n{DEFS}\n</defs>')
        for suffix, inside in (("", ""), ("-cutaway", cut)):
            with open(os.path.join(out, f"{name}{suffix}.svg"), "w", newline="\n") as f:
                f.write(head + body + inside + "</svg>\n")
        print(f'"{name}" => {(right - bell) / width:.3f}f,')


if __name__ == "__main__":
    main()

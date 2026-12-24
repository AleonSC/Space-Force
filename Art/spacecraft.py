"""
Every spacecraft and building of the game, modelled in Blender. Writes Assets/Resources/Orbital/Models/*.fbx (what Unity loads) and
Art/spacecraft.blend (to look at, or to edit by hand). See README, "3D models".

    blender -b -P Art/spacecraft.py                                   build everything from this script
    blender -b Art/spacecraft.blend -P Art/spacecraft.py -- --export  only export the .blend, after editing it by hand

Without Blender installed: pip install bpy, then python Art/spacecraft.py

Models come twice: _LOD0 for close-ups and _LOD1 for the map, where everything is a few pixels wide. The vertex colours
are the paint, with the shadows in corners baked in; their alpha is how strongly a part lights up by itself.
"""
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import bpy  # noqa: E402

from kit import DOWN, FORWARD, IDENTITY, Model, along, at, mix, shade  # noqa: E402

ART = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(ART, '..', 'Assets', 'Resources', 'Orbital', 'Models')
SINGLE = ('Fragment', 'GroundLaser', 'MoonBase')  # always about the same size on screen: only _LOD0

WHITE, GREY, DARK = (0.92, 0.94, 0.97), (0.55, 0.58, 0.62), (0.16, 0.17, 0.20)
FOIL, CELL, BRIGHT_CELL = (0.86, 0.62, 0.26), (0.10, 0.20, 0.52), (0.16, 0.38, 0.86)
ENGINE, SCORCH, STEEL = (0.30, 0.29, 0.30), (0.36, 0.33, 0.31), (0.72, 0.74, 0.78)
PAINT, AMBER, LIME, CONCRETE = (0.90, 0.36, 0.14), (0.95, 0.45, 0.12), (0.30, 0.78, 0.50), (0.62, 0.63, 0.66)
GLASS, PURE = (0.05, 0.07, 0.10), (1.0, 1.0, 1.0)
ICE, LAMP, PLOT, RED = (0.54, 0.79, 0.95), (1.0, 0.86, 0.55), (0.36, 0.37, 0.40), (1.0, 0.35, 0.25)
SIDES = (-1, 1)


def bell(m, throat, mouth, length, place, color=ENGINE, glow=0.0, light=PURE, segments=14):
    """An engine nozzle along +y from its throat, lit inside if it burns."""
    outside = [(throat + (mouth - throat) * math.sqrt(i / 3), -length * i / 3) for i in range(4)]
    if m.far:
        m.lathe([(0, -length), (mouth, -length), (throat, 0)], mix(color, light, min(1, glow)), place, segments, glow)
        return
    m.lathe(outside[::-1], color, place, segments)
    inside = [(r * 0.90, h) for r, h in outside] + [(mouth, -length)]
    m.lathe(inside, shade(color, 0.6), place, segments, 0.25 * glow)
    m.lathe([(mouth * 0.80, -length * 0.55), (0, -length * 0.50)][::-1], light if glow else DARK, place, segments, glow)


def dish(m, radius, depth, place, color, back, legs=3, feed=AMBER, glow=0.0):
    """A bowl that opens to +y, with its receiver on legs."""
    steps = 2 if m.far else 5
    bowl = [(radius * i / steps, depth * (i / steps) ** 2) for i in range(steps + 1)]
    m.lathe(bowl, back, place, 24)
    m.lathe([(r * 0.98, h + 0.02 * radius) for r, h in bowl[::-1]], color, place, 24)
    if m.far:
        return
    m.lathe([(radius * 0.98, depth + 0.02 * radius), (radius * 1.03, depth), (radius, depth - 0.01)][::-1], back, place, 24)
    focus = depth + radius * 0.55
    for i in range(legs):
        a = math.tau * (i + 0.25) / legs
        m.strut(place @ _v(radius * 0.8 * math.cos(a), depth * 0.7, radius * 0.8 * math.sin(a)), place @ _v(0, focus, 0), radius * 0.022, GREY, 4)
    m.tube(radius * 0.12, radius * 0.12, feed, place @ at(0, focus, 0), 8, glow)


def _v(x, y, z):
    from mathutils import Vector
    return Vector((x, y, z))


# ---------------------------------------------------------------------------------------------- satellites

def satellite(m, alive, solar, ion):
    """
    A foil-wrapped body, two solar wings, a dish towards the ground, a mast with a beacon. `solar` adds a brighter pair of
    wings in front of and behind the first, `ion` fuel tanks and a glowing engine. Dead ones are scorched and broken.
    """
    body, skin, cell, frame = (FOIL, WHITE, CELL, GREY) if alive else (SCORCH, GREY, DARK, ENGINE)
    m.foil((0.27, 0.30, 0.43), body)
    for x in SIDES:
        for y in SIDES:
            m.box((0.026, 0.026, 0.46), frame, at(x * 0.135, y * 0.15, 0), fine=True)
        m.box((0.02, 0.17, 0.20), skin, at(x * 0.142, 0.03, -0.06), fine=True)
        m.box((0.02, 0.08, 0.10), DARK, at(x * 0.142, -0.02, 0.13), fine=True)
    for z in SIDES:
        m.box((0.19, 0.20, 0.022), skin, at(0, 0.03, z * 0.218), fine=True)
        for x in SIDES:
            m.lathe([(0.016, 0), (0.008, 0.03)], ENGINE, at(x * 0.11, -0.12, z * 0.235, (z * 90, 0, 0)), 6, fine=True)
    m.box((0.21, 0.02, 0.32), skin, at(0, 0.162, 0.02))  # the radiator
    for i in range(6):
        m.box((0.18, 0.018, 0.010), frame, at(0, 0.178, -0.10 + i * 0.048), bevel=0, fine=True)
    m.tube(0.035, 0.09, DARK, at(-0.07, 0.17, 0.19, (55, 0, 0)), 8, fine=True)  # star tracker
    lean = (0, 0, 0) if alive else (18, 0, -14)
    m.strut((0, -0.14, 0.03), (0, -0.22, 0.03), 0.035, frame, 8)
    dish(m, 0.18, 0.055, at(0, -0.215, 0.03, lean) @ DOWN, skin, shade(skin, 0.8))
    m.strut((0.08, 0.15, -0.14), (0.08, 0.45, -0.14), 0.011, frame, 5, 0.007)
    m.ball(0.036, skin, at(0.08, 0.465, -0.14), 8, 1.0 if alive else 0.0)
    m.strut((-0.09, 0.15, -0.16), (-0.13, 0.36, -0.21), 0.006, frame, 4, 0.003, fine=True)

    light, trim, gold = (0.05, frame, (0.92, 0.72, 0.34) if alive else frame)
    light = light if alive else 0.0
    for side in SIDES:
        broken = not alive and side > 0
        m.strut((side * 0.13, 0, 0), (side * 0.25, 0, 0), 0.020, frame, 6)
        if m.far:
            m.panel(side * 0.34, side * (0.84 if broken else 1.11), -0.18, 0.18, 1, 1, cell, trim, glow=light)
        else:
            m.tube(0.03, 0.05, DARK, at(side * 0.25, 0, 0, (0, 0, 90)), 8)
            for z in SIDES:
                m.strut((side * 0.25, 0, 0), (side * 0.345, 0, z * 0.14), 0.011, frame, 4)
            for k in range(3):
                x = side * (0.34 + k * 0.26)
                if k == 2 and broken:  # the last panel hangs loose
                    m.frame = at(x, 0, 0, (6, 0, -38)) @ at(-x, 0, 0)
                lost = () if alive else ((1, 3), (0, 0), (2, 1), (2, 2)) if k == 2 else ((k, 1),)
                m.panel(x, x + side * 0.248, -0.18, 0.18, 3, 4, cell, trim, glow=light, missing=lost)
                m.frame = IDENTITY
                if k < 2:
                    for z in SIDES:
                        m.box((0.016, 0.022, 0.05), DARK, at(x + side * 0.254, 0, z * 0.11), bevel=0)
        if not solar:
            continue
        bright = BRIGHT_CELL if alive else cell
        for x in (0.46, 0.98):
            m.strut((side * x, 0, -0.60), (side * x, 0, 0.60), 0.013, gold, 5, fine=True)
        for row in SIDES:
            z = row * 0.41
            if m.far:
                m.panel(side * 0.34, side * 1.11, z - 0.18, z + 0.18, 1, 1, bright, gold, glow=0.16 if alive else 0.0)
                continue
            for k in range(3):
                if broken and k == 2 and row > 0:
                    continue
                x = side * (0.34 + k * 0.26)
                m.panel(x, x + side * 0.248, z - 0.18, z + 0.18, 3, 4, bright, gold, glow=0.16 if alive else 0.0, missing=() if alive else ((k, 2),))

    if not ion:
        return
    for side in SIDES:
        place = at(side * 0.20, 0.09, -0.11, (90, 0, 0))
        m.ball(0.092, skin, place, 14, stretch=1.35)
        m.lathe([(0.095, -0.012), (0.095, 0.012)], gold if alive else frame, place, 14, fine=True)
        m.strut((side * 0.20, 0.06, -0.22), (side * 0.06, 0, -0.30), 0.012, frame, 5, fine=True)
    m.lathe([(0.0, -0.13), (0.10, -0.13), (0.115, -0.11), (0.115, -0.02), (0.09, 0.06)], frame, at(0, 0, -0.30) @ FORWARD, 16)
    m.lathe([(0.075, -0.17), (0.10, -0.17), (0.10, -0.13), (0.075, -0.13)], skin, at(0, 0, -0.30) @ FORWARD, 16, fine=True)
    m.lathe([(0.0, -0.165), (0.076, -0.165)], PURE if alive else DARK, at(0, 0, -0.30) @ FORWARD, 16, 1.0 if alive else 0.0)
    if alive:
        m.lathe([(0, -0.52), (0.012, -0.42), (0.028, -0.31), (0.046, -0.20), (0.050, -0.165)], (0.25, 0.65, 0.95), at(0, 0, -0.30) @ FORWARD, 12, 0.9)


# ---------------------------------------------------------------------------------------------- cleanup ships

def _laser(m, trim, hull, lamp):
    """The laser of a Hunter Ship: barrel, cooling rings, muzzle, lens."""
    y = -0.015
    barrel = [(0.052, 0.36), (0.052, 0.44)]
    for i in range(4):
        z = 0.44 + i * 0.075
        barrel += [(0.052, z, DARK), (0.070, z + 0.008, trim if i == 0 else DARK), (0.070, z + 0.034, DARK), (0.052, z + 0.042, GREY)]
    if m.far:
        barrel = [(0.052, 0.36), (0.052, 0.78)]
    m.lathe(barrel + [(0.046, 0.78, hull), (0.072, 0.82, hull), (0.076, 0.90, DARK), (0.056, 0.905, DARK), (0.050, 0.88)], GREY,
            at(0, y, 0) @ FORWARD, 16)
    m.lathe([(0.052, 0.885), (0.038, 0.905), (0, 0.915)], PURE, at(0, y, 0) @ FORWARD, 12, lamp)
    for i in range(3):  # prongs that focus it
        a = math.radians(90 + 120 * i)
        c, s = math.cos(a), math.sin(a)
        m.strut((0.078 * c, y + 0.078 * s, 0.80), (0.058 * c, y + 0.058 * s, 0.975), 0.012, trim, 4, 0.005, fine=True)
    for side in SIDES:  # its capacitors
        place = at(side * 0.105, -0.045, 0) @ FORWARD
        m.lathe([(0, 0.10), (0.026, 0.115), (0.036, 0.14), (0.036, 0.20, trim), (0.036, 0.225), (0.036, 0.36), (0.022, 0.395), (0, 0.40)], GREY,
                place, 10, fine=True)
        m.strut((side * 0.105, -0.045, 0.34), (side * 0.04, y, 0.45), 0.012, DARK, 5, fine=True)


def _gun(m, trim, hull, lamp):
    """What it has before Laser Weapons: six barrels that turn, fed from a drum under the nose."""
    y = -0.015
    m.lathe([(0, 0.30), (0.075, 0.31), (0.085, 0.34), (0.085, 0.44, trim), (0.085, 0.46), (0.062, 0.49)], DARK, at(0, y, 0) @ FORWARD, 14)
    if m.far:
        m.lathe([(0.052, 0.48), (0.052, 0.96), (0, 0.96)], GREY, at(0, y, 0) @ FORWARD, 8)
    else:
        for i in range(6):
            a = math.tau * i / 6
            m.lathe([(0.0165, 0.47), (0.0165, 0.90), (0.0205, 0.91), (0.0205, 0.96), (0.012, 0.96), (0.012, 0.90)], STEEL,
                    at(0.038 * math.cos(a), y + 0.038 * math.sin(a), 0) @ FORWARD, 8)
        m.lathe([(0.014, 0.47), (0.014, 0.88), (0, 0.89)], DARK, at(0, y, 0) @ FORWARD, 6)
        for z in (0.60, 0.84):  # the clamps that hold them together
            m.lathe([(0.030, z), (0.064, z + 0.004), (0.064, z + 0.026), (0.030, z + 0.030)], DARK, at(0, y, 0) @ FORWARD, 14)
    m.tube(0.066, 0.17, GREY, at(0, -0.125, 0.20, (0, 0, 90)), 14, bevel=0.010)  # the drum, its painted band, and the belt to the breech
    m.tube(0.069, 0.030, trim, at(0, -0.125, 0.20, (0, 0, 90)), 14, fine=True)
    m.box((0.050, 0.030, 0.17), DARK, at(0, -0.105, 0.31, (-24, 0, 0)), 0.006)
    m.box((0.036, 0.036, 0.09), DARK, at(0, 0.088, 0.38), 0.008)  # the sight
    m.ball(0.017, PURE, at(0, 0.090, 0.428), 8, lamp)


def hunter(m, alive, gun=False):
    """A lean hull with swept wings, built round one long laser or gun."""
    hull, trim, cell, lamp = (WHITE, LIME, CELL, 1.0) if alive else (GREY, SCORCH, DARK, 0.0)
    seam = shade(hull, 0.35)
    m.loft([(-0.47, 0.18, 0.13, 0.04), (-0.36, 0.27, 0.20, 0.06), (-0.20, 0.29, 0.22, 0.07, seam), (-0.19, 0.29, 0.22, 0.07),
            (0.03, 0.27, 0.21, 0.07, trim), (0.055, 0.265, 0.205, 0.07), (0.24, 0.20, 0.16, 0.055, seam), (0.25, 0.195, 0.155, 0.055),
            (0.40, 0.115, 0.10, 0.035)], hull, sharp=28)
    # Spine, sensor window, belly radiator
    m.loft([(-0.44, 0.05, 0.05, 0.012, None, 0.095), (-0.36, 0.085, 0.06, 0.02, None, 0.110), (-0.05, 0.085, 0.05, 0.02, None, 0.115),
            (0.02, 0.05, 0.02, 0.008, None, 0.105)], trim)
    m.loft([(0.06, 0.10, 0.035, 0.012, None, 0.095), (0.13, 0.115, 0.035, 0.014, None, 0.086), (0.23, 0.07, 0.02, 0.008, None, 0.074)],
           GLASS, fine=True)
    for x in SIDES:
        m.box((0.022, 0.012, 0.05), PURE, at(x * 0.028, 0.106, 0.135, (8, 0, 0)), 0, glow=0.8 * lamp, fine=True)
    m.box((0.13, 0.02, 0.26), DARK, at(0, -0.112, -0.18), fine=True)
    for i in range(6):
        m.box((0.12, 0.014, 0.010), STEEL, at(0, -0.126, -0.28 + i * 0.04), bevel=0, fine=True)

    (_gun if gun else _laser)(m, trim, hull, lamp)
    for side in SIDES:
        # Swept wing: two rows of cells between a painted front edge and a flap
        short = 0.62 if not alive and side > 0 else 1.0
        root, reach, droop = 0.115, 0.62, -0.05

        def edge(u, v, s):
            """A point on the wing: u from root to tip, v from the back edge to the front."""
            front, back = 0.06 - 0.40 * u, -0.36 - 0.16 * u
            return (side * (root + reach * u), droop * u + s * (0.017 - 0.011 * u), back + (front - back) * v)
        steps = [0, short] if short == 1 else [0, short, short - 0.12]
        outline = [(u, 0) for u in steps[:2]] + ([(short - 0.16, 0.35), (short + 0.05, 0.6)] if short < 1 else []) + [(steps[-1], 1), (0, 1)]
        _wing(m, edge, outline, side, hull, shade(hull, 0.8))
        rows = 0.12, 0.84
        m.cells(lambda u, v, s: edge(0.05 + (short - 0.12) * u, rows[0] + (rows[1] - rows[0]) * v, s), 5, 2, cell, 0.09, 0.002, 0.05 * lamp,
                missing=() if alive else ((4, 1), (2, 0)))
        if short == 1:
            a, b = edge(0, 1, 0), edge(1, 1, 0)
            m.strut(a, b, 0.012, trim, 5, 0.008, fine=True)
            tip = edge(1, 0.5, 0)
            m.plate([(-0.055, -0.13), (-0.085, -0.20), (0.0, -0.14), (0.115, -0.22), (0.115, -0.13), (0.0, 0.09)], 0.018, trim,
                    at(tip[0], tip[1], tip[2], (0, 0, 90 * 1.0)), edge=shade(trim, 0.7))
            m.ball(0.014, PURE, at(tip[0], tip[1] + 0.11, tip[2] - 0.19), 6, lamp, fine=True)
        # Engines
        place = at(side * 0.085, 0, 0) @ FORWARD
        m.lathe([(0.052, -0.52, DARK), (0.064, -0.505), (0.070, -0.42), (0.066, -0.34), (0.03, -0.26)], hull, place, 14)
        bell(m, 0.040, 0.056, 0.06, at(side * 0.085, 0, -0.51) @ FORWARD, glow=lamp)
        if alive:
            m.lathe([(0, -0.76), (0.010, -0.70), (0.021, -0.63), (0.031, -0.56), (0.033, -0.53)], PURE, place, 10, 0.9)


def _wing(m, edge, outline, side, color, under):
    """A thin wing between the upper and lower surface that `edge` describes."""
    up, low = [edge(u, v, 1) for u, v in outline], [edge(u, v, -1) for u, v in outline]
    if side > 0:
        up, low = up[::-1], low[::-1]
    m.quad(up[::-1], color)
    m.quad(low, under)
    for i in range(len(up)):
        j = (i + 1) % len(up)
        m.quad((up[i], up[j], low[j], low[i]), color)


def sweeper(m, alive):
    """A stubby tug behind a wide open scoop."""
    hull, trim, cell, lamp = (WHITE, LIME, CELL, 1.0) if alive else (GREY, SCORCH, DARK, 0.0)
    seam = shade(hull, 0.35)
    m.loft([(-0.46, 0.28, 0.22, 0.07), (-0.39, 0.37, 0.31, 0.09), (-0.28, 0.38, 0.32, 0.09, seam), (-0.268, 0.38, 0.32, 0.09),
            (-0.10, 0.38, 0.32, 0.09, trim), (-0.06, 0.37, 0.31, 0.09), (0.0, 0.32, 0.27, 0.08, DARK), (0.07, 0.26, 0.22, 0.07)], hull, sharp=28)
    m.box((0.20, 0.035, 0.26), trim, at(0, 0.165, -0.25), 0.014)
    m.box((0.14, 0.03, 0.10), DARK, at(0, 0.185, -0.30), fine=True)
    for x in SIDES:  # the cabin's windows
        m.box((0.07, 0.022, 0.05), PURE if alive else GLASS, at(x * 0.055, 0.152, -0.075, (18, 0, 0)), 0.006, glow=0.7 * lamp, fine=True)
    for i in range(5):
        m.box((0.18, 0.014, 0.012), STEEL, at(0, -0.166, -0.34 + i * 0.045), bevel=0, fine=True)

    # The scoop: outside, lip, inside with its rings, and the shredder at the bottom
    n = 16
    petals = (lambda t: hull if int(t * n) % 4 < 2 else GREY)
    m.lathe([(0.15, 0.03, DARK), (0.17, 0.07), (0.25, 0.20), (0.36, 0.36), (0.455, 0.49)], petals, FORWARD, n, sharp=50)
    if m.far:
        m.lathe([(0.478, 0.50), (0.38, 0.47)], trim, FORWARD, n, 0.8 * lamp)
        m.lathe([(0.38, 0.47), (0, 0.09)], DARK, FORWARD, n)
    else:
        m.lathe([(0.455, 0.485), (0.478, 0.495), (0.478, 0.52), (0.455, 0.53), (0.435, 0.51)], trim, FORWARD, n, 0.8 * lamp)
        m.lathe([(0.44, 0.50), (0.345, 0.36, DARK), (0.335, 0.345), (0.24, 0.20, DARK), (0.23, 0.185), (0.155, 0.09)], shade(GREY, 0.7), FORWARD, n, sharp=50)
        m.lathe([(0.16, 0.095), (0.115, 0.095, trim, 0.7 * lamp), (0.10, 0.095, DARK), (0.05, 0.10, trim, 0.7 * lamp), (0, 0.13)], DARK, FORWARD, n)
        for i in range(8):  # ribs and teeth
            a = math.tau * (i + 0.5) / 8
            c, s = math.cos(a), math.sin(a)
            m.strut((0.17 * c, 0.17 * s, 0.05), (0.468 * c, 0.468 * s, 0.50), 0.014, DARK, 4, 0.010)
            m.strut((0.15 * c, 0.15 * s, 0.10), (0.05 * c, 0.05 * s, 0.115), 0.016, STEEL, 4, 0.004)
        for x in SIDES:  # the arms that hold it
            for y in SIDES:
                m.strut((x * 0.17, y * 0.12, -0.04), (x * 0.25, y * 0.20, 0.24), 0.018, STEEL, 6)
                m.tube(0.026, 0.10, DARK, along((x * 0.08, y * 0.08, 0.28), (x * 0.185, y * 0.135, 0.015)), 6)

    for side in SIDES:
        # What it has collected
        m.lathe([(0, -0.42), (0.045, -0.41), (0.066, -0.375), (0.066, -0.32, trim), (0.066, -0.29), (0.066, -0.12), (0.045, -0.085), (0, -0.075)],
                STEEL, at(side * 0.215, -0.10, 0) @ FORWARD, 12)
        # Short solar wings
        m.strut((side * 0.18, 0.03, -0.24), (side * 0.29, 0.03, -0.24), 0.018, GREY, 6, fine=True)
        broken = not alive and side > 0
        if m.far:
            m.panel(side * 0.18, side * (0.52 if broken else 0.80), -0.39, -0.09, 1, 1, cell, GREY, y=0.03, glow=0.05 * lamp)
        else:
            m.panel(side * 0.28, side * 0.53, -0.39, -0.09, 3, 4, cell, GREY, y=0.03, glow=0.05 * lamp, missing=((1, 2),) if broken else ())
            if broken:
                m.frame = at(side * 0.54, 0.03, 0, (0, 0, -50)) @ at(-side * 0.54, -0.03, 0)
            m.panel(side * 0.55, side * 0.80, -0.39, -0.09, 3, 4, cell, GREY, y=0.03, glow=0.05 * lamp, missing=((2, 0), (2, 1), (1, 3)) if broken else ())
            m.frame = IDENTITY
        # Engines
        m.lathe([(0.062, -0.50, DARK), (0.080, -0.485), (0.084, -0.42), (0.06, -0.36)], GREY, at(side * 0.10, 0, 0) @ FORWARD, 14)
        bell(m, 0.050, 0.075, 0.07, at(side * 0.10, 0, -0.49) @ FORWARD, glow=lamp)
        if alive:
            m.lathe([(0, -0.76), (0.013, -0.70), (0.028, -0.63), (0.042, -0.56), (0.045, -0.53)], PURE, at(side * 0.10, 0, 0) @ FORWARD, 10, 0.9)
    m.strut((-0.12, 0.14, -0.36), (-0.12, 0.33, -0.38), 0.010, GREY, 5, 0.005)
    m.ball(0.022, PURE, at(-0.12, 0.34, -0.38), 8, lamp)


# ---------------------------------------------------------------------------------------------- rockets

def fins(m, r, foot, color, reach=0.13, turn=0.0):
    """Four swept fins round the tail."""
    for i in range(4):
        m.plate([(r - 0.01, foot + 0.24), (r + reach, foot + 0.06), (r + reach, foot - 0.04), (r - 0.01, foot + 0.02)], 0.024, color,
                at(turn=(0, turn + 90 * i, 0)) @ at(turn=(-90, 0, 0)), edge=shade(color, 0.7), tip=0.5)


def cluster(m, spread, size, y, glow):
    """Four engine bells under a stage."""
    if m.far:
        m.tube(spread + size * 0.6, 0.12, ENGINE, at(0, y - 0.04, 0), 14, glow)
        return
    for i in range(4):
        a = math.tau * (i + 0.5) / 4
        bell(m, size * 0.55, size, 0.09, at(spread * math.cos(a), y, spread * math.sin(a)), glow=glow, segments=10)


def rocket(m, boosters=False):
    """The launcher, nose up: core stage with fins, dark interstage, second stage, fairing."""
    r = 0.11
    roll = (lambda t: PAINT if int(t * 4) % 2 else WHITE)  # the painted quarters that show it rolling
    m.lathe([(0, -0.58, ENGINE), (0.085, -0.58, ENGINE), (0.115, -0.55, DARK), (0.115, -0.51), (r, -0.50), (r, -0.36, roll), (r, -0.24),
             (r, 0.10, PAINT), (r, 0.125), (r, 0.16, DARK), (r, 0.25, STEEL), (r + 0.004, 0.25, STEEL), (r + 0.004, 0.262), (r, 0.262), (r, 0.36),
             (0.128, 0.39), (0.128, 0.50, PAINT), (0.120, 0.58, PAINT), (0.100, 0.66, PAINT), (0.066, 0.73, PAINT), (0.030, 0.775, PAINT), (0, 0.79)],
            WHITE, segments=20, sharp=40)
    fins(m, r, -0.54, PAINT)
    cluster(m, 0.052, 0.042, -0.58, 1.0)
    for x in SIDES:
        m.box((0.020, 0.62, 0.030), GREY, at(turn=(0, 22, 0)) @ at(x * 0.113, -0.08, 0), 0.006, fine=True)  # cable ducts
    for i in range(6):  # stringers on the interstage
        m.box((0.010, 0.085, 0.012), GREY, at(turn=(0, 60 * i, 0)) @ at(0.112, 0.205, 0), 0, fine=True)
    if boosters:
        for i in range(4):
            place = at(turn=(0, 45 + 90 * i, 0)) @ at(0.18, -0.26, 0)
            m.frame = place
            side_booster(m)
            m.frame = IDENTITY
            for y in (-0.44, -0.08):
                a, b = place @ _v(0, y + 0.26, 0), place @ _v(-0.10, y + 0.28, 0)
                m.strut(a, b, 0.014, DARK, 4, fine=True)


def side_booster(m):
    r = 0.065
    m.lathe([(0, -0.31, ENGINE), (0.052, -0.31, DARK), (r, -0.29, DARK), (r, -0.25), (r, -0.16, PAINT), (r, -0.13), (r, 0.20, DARK), (r, 0.215), (r, 0.29, PAINT),
             (0.056, 0.35, PAINT), (0.034, 0.41, PAINT), (0, 0.45)], WHITE, segments=14, sharp=40)
    bell(m, 0.030, 0.050, 0.085, at(0, -0.31, 0), glow=1.0, segments=12)


def core_stage(m, top, wall):
    """The first stage from its engines up to `top`, sooty towards the tail; `wall` colours it round its middle."""
    r = 0.13
    steps = 1 if m.far else 5
    soot = []
    for i in range(steps):
        k = 1 - 0.55 * (1 - i / steps) ** 1.5
        soot.append((r, -0.62 + 0.30 * i / steps, (lambda t, k=k: shade(wall(t), k))))
    m.lathe([(0, -0.72, ENGINE), (0.10, -0.72, ENGINE), (0.136, -0.68, DARK), (0.136, -0.63, DARK)] + soot + [(r, -0.32, wall)] + top, WHITE, segments=20, sharp=40)
    cluster(m, 0.060, 0.048, -0.71, 0.0)
    for x in SIDES:
        m.box((0.022, 0.90, 0.034), GREY, at(turn=(0, 22, 0)) @ at(x * 0.133, -0.10, 0), 0.006, fine=True)


def booster(m):
    """A spent core stage: open at the top where the second stage left, grid fins out."""
    painted = (lambda t: WHITE)
    m_top = [(0.13, 0.30, PAINT), (0.13, 0.33), (0.13, 0.50, DARK), (0.13, 0.70, STEEL)]
    m_top += [(0, 0.70)] if m.far else [(0.116, 0.70, DARK), (0.116, 0.54, ENGINE), (0.08, 0.50, ENGINE), (0, 0.52)]
    core_stage(m, m_top, painted)
    for i in range(4):
        turn = at(turn=(0, 45 + 90 * i, 0))
        if m.far:
            m.plate([(0.12, -0.05), (0.28, -0.05), (0.28, 0.05), (0.12, 0.05)], 0.02, DARK, turn @ at(0, 0.60, 0))
            continue
        m.box((0.05, 0.05, 0.05), GREY, turn @ at(0.145, 0.60, 0))
        for z in (-0.055, 0.055):
            m.box((0.13, 0.04, 0.010), STEEL, turn @ at(0.225, 0.60, z), 0)
        for x in (0.165, 0.2867):
            m.box((0.010, 0.04, 0.12), STEEL, turn @ at(x, 0.60, 0), 0)
        for k in range(3):
            m.box((0.008, 0.03, 0.11), GREY, turn @ at(0.195 + k * 0.03, 0.60, 0), 0)
        m.box((0.12, 0.03, 0.008), GREY, turn @ at(0.225, 0.60, 0), 0)
    fins(m, 0.13, -0.64, GREY, 0.16)


def glider(m):
    """The core stage with its wings folded out: nose along +y, back towards +z, dark heat shield below."""
    def wall(t):  # t = 0.75 is the belly
        return DARK if abs(t - 0.75) < 0.19 else WHITE
    core_stage(m, [(0.13, 0.30, wall), (0.13, 0.50, wall), (0.118, 0.62, wall), (0.092, 0.72, wall), (0.055, 0.79, DARK), (0, 0.82)], wall)
    lay = at(0, 0, 0, (-90, 0, 0))  # outlines (x, y) lie in the wing's plane, their upper side to the back
    for side in SIDES:
        wing = [(side * x, y) for x, y in ((0.08, 0.30), (0.20, 0.02), (0.36, -0.20), (0.60, -0.42), (0.62, -0.56), (0.08, -0.60))]
        m.plate(wing, 0.034, DARK, at(0, 0, -0.085) @ lay, under=WHITE, edge=DARK, tip=0.45)
        flap = [(side * x, y) for x, y in ((0.16, -0.50), (0.56, -0.475), (0.575, -0.545), (0.16, -0.585))]
        m.plate(flap, 0.040, PAINT, at(0, 0, -0.085) @ lay, tip=0.5, fine=True)
        m.box((0.022, 0.20, 0.075), PAINT, at(side * 0.61, -0.49, -0.07), 0.006)
    m.plate([(0.10, -0.26), (0.36, -0.52), (0.40, -0.66), (0.10, -0.64)], 0.030, WHITE, at(turn=(0, -90, 0)) @ lay, edge=shade(WHITE, 0.8), tip=0.5)
    m.plate([(0.16, -0.575), (0.375, -0.585), (0.392, -0.655), (0.16, -0.635)], 0.036, PAINT, at(turn=(0, -90, 0)) @ lay, tip=0.6, fine=True)


def upper_stage(m):
    """A spent second stage: tank, foil, equipment ring, one large engine."""
    r = 0.12
    m.lathe([(0, -0.33, ENGINE), (0.06, -0.325, FOIL), (r, -0.27, DARK), (r, -0.24), (r, -0.02, PAINT), (r, 0.0), (r, 0.20, FOIL), (r + 0.003, 0.20, FOIL),
             (r + 0.003, 0.29, STEEL), (0.085, 0.34, STEEL), (0.085, 0.37, DARK), (0.070, 0.37, DARK), (0.05, 0.33, DARK), (0, 0.34)], WHITE, segments=20, sharp=40)
    m.strut((0, -0.30, 0), (0, -0.37, 0), 0.035, STEEL, 8)
    bell(m, 0.034, 0.105, 0.17, at(0, -0.35, 0), segments=18)
    if m.far:
        return
    for i in range(6):
        a = math.tau * i / 6
        m.ball(0.030, FOIL if i % 2 else GREY, at(0.078 * math.cos(a), -0.325, 0.078 * math.sin(a)), 8)
    for i in range(3):
        m.box((0.05, 0.05, 0.02), DARK, at(turn=(0, 120 * i, 0)) @ at(0, 0.245, 0.128), 0.004)
    m.box((0.018, 0.44, 0.026), GREY, at(0.122, 0.0, 0), 0.005)


def fairing(m):
    """One half of the shell round a satellite during the climb: painted outside, foil inside."""
    r = 0.15
    shell = [(r, -0.34), (r, -0.30), (r, 0.12, PAINT), (r, 0.16), (0.140, 0.28), (0.115, 0.40), (0.075, 0.49), (0.030, 0.545), (0, 0.555)]
    place = at(0, 0, -0.07)
    m.lathe([p if len(p) > 2 or p[1] < 0.28 else (*p, PAINT, 0) for p in shell], WHITE, place, 14, arc=180, sharp=40)
    m.lathe([(max(0, p[0] - 0.012), p[1] - (0.012 if p[1] > 0.3 else 0)) for p in shell[::-1]], FOIL, place, 14, arc=180, sharp=40)
    if m.far:
        return
    for s in (0, 1):  # the thickness along the split
        turn = -1 if s else 1
        for a, b in zip(shell, shell[1:]):
            quad = [(turn * a[0], a[1], 0), (turn * b[0], b[1], 0), (turn * max(0, b[0] - 0.012), b[1] - (0.012 if b[1] > 0.3 else 0), 0),
                    (turn * max(0, a[0] - 0.012), a[1] - (0.012 if a[1] > 0.3 else 0), 0)]
            m.frame = place
            m.quad(quad if s else quad[::-1], GREY)
            m.frame = IDENTITY
    for y in (-0.33, -0.10, 0.14):  # frames
        m.lathe([(r - 0.012, y - 0.012), (r - 0.034, y - 0.008), (r - 0.034, y + 0.008), (r - 0.012, y + 0.012)][::-1], GREY, place, 14, arc=180)


def fragment(m):
    """A scrap of hull. There can be thousands, never seen from close by, so this is all there is to it."""
    m.box((0.50, 0.18, 0.30), (0.72, 0.42, 0.28), at(turn=(20, 35, 10)), 0, glow=0.6)
    m.box((0.28, 0.10, 0.22), (0.50, 0.46, 0.44), at(0.12, 0.08, 0, (-30, 10, 50)), 0)


def lander(m):
    """A cargo ship for the Moon: foil-wrapped tanks and an engine on four legs, the building packed on top."""
    eighth = math.pi / 8
    stage = at(turn=(0, math.degrees(eighth), 0))
    # Descent stage: eight-sided, foil below, a dark deck
    m.lathe([(0, -0.26, DARK), (0.20, -0.26, FOIL), (0.27, -0.22, lambda t: shade(FOIL, 1.0 + 0.10 * math.sin(t * 40))), (0.27, -0.05, STEEL), (0.285, -0.045, STEEL),
             (0.285, -0.015, DARK), (0, -0.015)], FOIL, stage, 8 if not m.far else 24, sharp=20)
    m.strut((0, -0.24, 0), (0, -0.30, 0), 0.05, GREY, 8)
    bell(m, 0.045, 0.115, 0.11, at(0, -0.285, 0), segments=16)
    for i in range(4):
        turn = at(turn=(0, 90 * i, 0))
        m.ball(0.088, WHITE, turn @ at(0, -0.135, 0.265), 12)
        m.lathe([(0.092, -0.010), (0.092, 0.010)], GREY, turn @ at(0, -0.135, 0.265), 12, fine=True)
        for x in SIDES:
            m.lathe([(0.018, 0), (0.008, 0.03)], ENGINE, turn @ at(x * 0.03, -0.03, 0.262, (90, 0, 0)), 6, fine=True)
        leg = at(turn=(0, 45 + 90 * i, 0))
        hip, foot = leg @ _v(0.24, -0.05, 0), leg @ _v(0.47, -0.495, 0)
        knee = hip.lerp(foot, 0.62)
        m.strut(hip, knee, 0.022, WHITE, 6)
        m.strut(knee, foot, 0.013, STEEL, 6)
        for z in SIDES:
            m.strut(leg @ _v(0.19, -0.23, z * 0.10), knee, 0.011, GREY, 5, fine=True)
        m.lathe([(0, -0.024), (0.062, -0.024), (0.078, -0.010), (0.078, -0.002), (0.03, 0.006), (0, 0.012)], FOIL, leg @ at(0.47, -0.496, 0), 12)
    # The cargo: a pressurised module in its frame, a hatch and lit windows
    m.box((0.33, 0.30, 0.33), WHITE, at(0, 0.145, 0), 0.035)
    m.box((0.342, 0.035, 0.342), FOIL, at(0, 0.215, 0), 0.008)
    for x in SIDES:
        for z in SIDES:
            m.strut((x * 0.165, -0.01, z * 0.165), (x * 0.150, 0.315, z * 0.150), 0.014, GREY, 5, fine=True)
        m.box((0.02, 0.11, 0.17), DARK, at(x * 0.166, 0.115, 0), 0.006, fine=True)
        for k in range(3):
            m.box((0.012, 0.09, 0.012), STEEL, at(x * 0.177, 0.115, (k - 1) * 0.05), 0, fine=True)
    for z in SIDES:
        m.box((0.13, 0.12, 0.016), GREY, at(0, 0.095, z * 0.166), 0.008, fine=True)
        for x in SIDES:
            m.box((0.036, 0.042, 0.014), PURE, at(x * 0.095, 0.155, z * 0.166), 0, glow=0.8)
        m.box((0.075, 0.030, 0.014), PURE, at(0, 0.115, z * 0.174), 0, glow=0.8, fine=True)
    m.box((0.23, 0.045, 0.23), GREY, at(0, 0.315, 0), 0.015)
    m.tube(0.055, 0.04, DARK, at(0, 0.35, 0), 12, fine=True)
    dish(m, 0.075, 0.022, at(-0.085, 0.385, -0.07, (30, 0, 25)), WHITE, GREY)
    m.strut((-0.085, 0.33, -0.07), (-0.085, 0.385, -0.07), 0.010, GREY, 5, fine=True)
    m.strut((0.11, 0.33, 0.08), (0.11, 0.53, 0.08), 0.009, GREY, 5, 0.006)
    m.ball(0.030, PURE, at(0.11, 0.545, 0.08), 8, 1.0)


# ---------------------------------------------------------------------------------------------- Ground Laser

def ground_laser(m, level):
    """The station without its barrel, standing on y = 0: another power dome round it with every level."""
    n = 32
    m.lathe([(0.69, -0.02, AMBER), (0.69, 0.032, AMBER), (0.655, 0.036), (0.65, 0.05), (0, 0.05)], CONCRETE, segments=n)
    m.lathe([(0.40, 0.053), (0.385, 0.053)], AMBER, segments=n, fine=True)
    for i in range(4):  # roads from the domes
        m.box((0.30, 0.012, 0.07), shade(CONCRETE, 0.6), at(turn=(0, 45 + 90 * i, 0)) @ at(0.42, 0.050, 0), 0, fine=True)
    m.lathe([(0.32, 0.04, DARK), (0.32, 0.07), (0.30, 0.08), (0.27, 0.19, shade(WHITE, 0.35)), (0.27, 0.20), (0.27, 0.225, LIME), (0.29, 0.235, LIME), (0.29, 0.26, LIME),
             (0.27, 0.265, GREY), (0, 0.27)], WHITE, segments=24, sharp=30)
    for i in range(8):
        m.box((0.03, 0.12, 0.05), GREY, at(turn=(0, 45 * i, 0)) @ at(0.292, 0.12, 0, (0, 0, 14)), 0.008, fine=True)
    for side in SIDES:  # the yoke
        m.plate([(-0.11, 0.26), (0.11, 0.26), (0.065, 0.45), (0.035, 0.49), (-0.035, 0.49), (-0.065, 0.45)], 0.06, GREY,
                at(side * 0.17, 0, 0, (0, 0, 90)) @ at(turn=(0, 90, 0)), edge=STEEL)
        m.tube(0.045, 0.035, LIME, at(side * 0.212, 0.42, 0, (0, 0, 90)), 12, fine=True, bevel=0.006)
    for i in range(level):
        m.frame = at(turn=(0, -(45 + 90 * i), 0)) @ at(0.48, 0, 0)
        m.lathe([(0.125, 0.04, GREY), (0.125, 0.10, DARK), (0.112, 0.105, DARK), (0.112, 0.125), (0.105, 0.165), (0.080, 0.21), (0.045, 0.237), (0, 0.245)], WHITE,
                segments=16, sharp=40)
        m.ball(0.024, AMBER, at(0, 0.255, 0), 8, 1.0)
        if not m.far:
            for k in range(4):
                m.box((0.030, 0.030, 0.012), PURE, at(turn=(0, 90 * k + 45, 0)) @ at(0, 0.075, 0.126), 0, glow=0.5)
        m.strut((-0.12, 0.07, 0), (-0.24, 0.10, 0), 0.020, AMBER, 6, fine=True)
        m.frame = IDENTITY


def laser_barrel(m):
    """The barrel, along +z from where it turns. Its lens is at 0.62 (GroundLaserView.BarrelLength)."""
    m.loft([(-0.24, 0.16, 0.14, 0.04), (-0.18, 0.25, 0.22, 0.06), (0.05, 0.25, 0.22, 0.06, AMBER), (0.07, 0.24, 0.21, 0.06), (0.12, 0.17, 0.16, 0.05)], WHITE, sharp=28)
    m.tube(0.055, 0.28, STEEL, at(turn=(0, 0, 90)), 12)
    for i in range(5):
        m.box((0.17, 0.016, 0.012), DARK, at(0, 0.112, -0.15 + i * 0.035), 0, fine=True)
    rings = [(0.068, 0.10)]
    if not m.far:
        for i in range(4):
            z = 0.18 + i * 0.075
            rings += [(0.068, z, DARK), (0.090, z + 0.008, AMBER if i == 0 else DARK), (0.090, z + 0.032, DARK), (0.068, z + 0.040)]
    m.lathe(rings + [(0.064, 0.48, WHITE), (0.098, 0.53, WHITE), (0.104, 0.60, DARK), (0.080, 0.605, DARK), (0.074, 0.58)], GREY, FORWARD, 18)
    m.lathe([(0.076, 0.585), (0.055, 0.612), (0, 0.63)], PURE, FORWARD, 14, 1.0)
    for i in range(3):
        a = math.radians(90 + 120 * i)
        m.strut((0.10 * math.cos(a), 0.10 * math.sin(a), 0.14), (0.10 * math.cos(a), 0.10 * math.sin(a), 0.54), 0.011, STEEL, 5, fine=True)


# ---------------------------------------------------------------------------------------------- Moon base

def plot(m):
    """The levelled ground a building stands on (its top at 0.02), deep enough to reach the Moon where it curves away."""
    n = 40
    slabs = [(lambda t, k=k: shade(PLOT, 0.95 + 0.03 * ((int(t * n) * (5 + k) + k) % 4))) for k in range(4)]
    m.lathe([(0.70, -0.108, AMBER), (0.70, 0.004, AMBER), (0.69, 0.012, AMBER), (0.665, 0.012, DARK), (0.66, 0.02, slabs[0]), (0.52, 0.02, slabs[1]),
             (0.36, 0.02, slabs[2]), (0.18, 0.02, slabs[3]), (0, 0.02)], PLOT, segments=n)
    for i in range(8):
        m.box((0.018, 0.012, 0.030), LAMP, at(turn=(0, 45 * i + 22.5, 0)) @ at(0.680, 0.017, 0), 0, glow=1.0)


def tower(m, x, z, height):
    """A drill tower: four braced legs over a drill floor, with the drill running down the middle."""
    def leg(i, t):
        w = 0.085 + (0.026 - 0.085) * t
        return x + w * (1 if i in (0, 3) else -1), 0.02 + (height - 0.02) * t, z + w * (1 if i < 2 else -1)
    bays = [0.10, 0.40, 0.67, 0.92]
    for i in range(4):
        j = (i + 1) % 4
        m.strut(leg(i, 0), leg(i, 1), 0.0105, WHITE, 4, 0.008)
        for k, t in enumerate(bays):
            m.strut(leg(i, t), leg(j, t), 0.006, GREY, 3)
            if k:
                m.strut(leg(i, bays[k - 1]), leg(j, t), 0.0050, GREY, 3)
                m.strut(leg(j, bays[k - 1]), leg(i, t), 0.0050, GREY, 3)
    m.box((0.235, 0.022, 0.235), GREY, at(x, 0.085, z), 0.005)  # drill floor
    m.box((0.12, 0.07, 0.12), DARK, at(x, 0.05, z), 0.008)
    m.strut((x, 0.09, z), (x, height, z), 0.012, STEEL, 6)
    m.box((0.058, 0.075, 0.058), AMBER, at(x, height * 0.52, z), 0.010)  # the motor that turns it
    m.box((0.085, 0.032, 0.085), AMBER, at(x, height, z), 0.008)
    m.box((0.075, 0.075, 0.060), WHITE, at(x + 0.085, 0.13, z - 0.075), 0.010)  # the driller's cabin
    m.box((0.056, 0.030, 0.006), LAMP, at(x + 0.085, 0.142, z - 0.107), 0, glow=1.0)
    m.ball(0.021, RED, at(x, height + 0.035, z), 8, 1.0)


def mast(m, x, z, height):
    """A radio mast on three wires, with a lamp."""
    m.strut((x, 0.02, z), (x, height, z), 0.014, WHITE, 6, 0.008)
    for i in range(3):
        a = math.tau * i / 3 + 0.5
        m.strut((x, height * 0.72, z), (x + 0.085 * math.cos(a), 0.02, z + 0.085 * math.sin(a)), 0.0035, GREY, 3)
    for k, w in ((0.80, 0.075), (0.90, 0.050)):
        m.box((w * 2, 0.008, 0.008), STEEL, at(x, height * k, z, (0, 40, 0)), 0)
    m.tube(0.050, 0.020, FOIL, at(x, height, z), 12)
    m.ball(0.021, PURE, at(x, height + 0.028, z), 8, 1.0)


def dome(m, x, z, size, door=0.0):
    """A habitat: a panelled dome with a band of lit windows between its ribs, and an airlock (`door`: degrees round)."""
    m.frame = at(x, 0, z, (0, door, 0), size)
    n = 16
    skin = (lambda t: WHITE if int(t * n) % 2 else shade(WHITE, 0.90))
    m.lathe([(0.55, 0.0, GREY), (0.55, 0.085, GREY), (0.52, 0.11, GREY), (0.492, 0.11, skin), (0.480, 0.17, LAMP, 1.0), (0.455, 0.255, DARK), (0.448, 0.27, skin),
             (0.375, 0.385, skin), (0.240, 0.485, skin), (0.115, 0.528, STEEL), (0.105, 0.555, STEEL), (0, 0.565)], WHITE, segments=n, sharp=30)
    for i in range(8):
        a = math.tau * (i + 0.5) / 8
        points = [(0.500 * math.cos(a), 0.11, 0.500 * math.sin(a)), (0.458 * math.cos(a), 0.27, 0.458 * math.sin(a)), (0.245 * math.cos(a), 0.488, 0.245 * math.sin(a))]
        m.strut(points[0], points[1], 0.024, GREY, 4)
        m.strut(points[1], points[2], 0.020, GREY, 4, 0.014)
    m.box((0.30, 0.27, 0.26), WHITE, at(0, 0.145, -0.56), 0.05)  # airlock
    m.box((0.31, 0.06, 0.08), FOIL, at(0, 0.255, -0.58), 0.02)
    m.box((0.17, 0.20, 0.03), DARK, at(0, 0.13, -0.69), 0.02)
    m.box((0.09, 0.075, 0.02), LAMP, at(0, 0.165, -0.708), 0, glow=1.0)
    m.frame = IDENTITY


def hut(m, x, z, w, h, d, turn=0.0):
    """A machine house: ribbed walls, a lit door, coolers on the roof."""
    m.frame = at(x, 0.02, z, (0, turn, 0))
    m.box((w, h, d), GREY, at(0, h / 2, 0), 0.012, top=STEEL)
    m.box((w + 0.008, h * 0.16, d + 0.008), AMBER, at(0, h * 0.78, 0), 0.004)
    m.box((w * 0.20, h * 0.52, 0.012), DARK, at(-w * 0.26, h * 0.27, -d / 2), 0.003)
    m.box((w * 0.34, h * 0.24, 0.012), LAMP, at(w * 0.18, h * 0.42, -d / 2), 0, glow=1.0)
    for i in range(3):
        m.box((0.012, h * 0.62, d * 0.8), shade(GREY, 0.75), at(w / 2, h * 0.34, 0) @ at(0, 0, (i - 1) * d * 0.28) @ at(turn=(0, 90, 0)), 0)
    for k in (-1, 1):
        m.tube(min(w, d) * 0.17, 0.022, DARK, at(k * w * 0.22, h + 0.010, d * 0.08), 10)
        m.tube(min(w, d) * 0.12, 0.026, STEEL, at(k * w * 0.22, h + 0.011, d * 0.08), 8)
    m.frame = IDENTITY


def tank(m, x, z):
    """Melted ice, under a white cap."""
    m.lathe([(0.066, 0.02, DARK), (0.066, 0.040, DARK), (0.056, 0.042, ICE), (0.056, 0.10, WHITE), (0.059, 0.10, WHITE), (0.059, 0.115, WHITE), (0.056, 0.115, ICE),
             (0.056, 0.175, WHITE), (0.046, 0.200, WHITE), (0.026, 0.214, STEEL), (0.012, 0.216, STEEL), (0.012, 0.232, STEEL), (0, 0.234)], ICE, at(x, 0, z), 14, sharp=40)


def pipe(m, points, radius=0.010, color=STEEL):
    for a, b in zip(points, points[1:]):
        m.strut(a, b, radius, color, 5)
    for p in points[1:-1]:
        m.box((radius * 2.6,) * 3, DARK, at(*p), 0.003)


def ice_mine(m, level):
    """A drill tower over the crater floor, tanks of melted ice, a habitat; more of everything with every level."""
    plot(m)
    tower(m, 0, 0, 0.74)
    dome(m, -0.34, 0.10, 0.30, 25)
    hut(m, 0.23, -0.27, 0.24, 0.13, 0.15)  # where the ice is melted
    # Ice goes up the belt; water comes out by the pipe
    belt = along((0.16, 0.13, -0.17), (0.055, 0.045, -0.075))
    m.box((0.050, 0.27, 0.020), DARK, belt @ at(0, 0.115, 0), 0.004)
    for k in (-1, 1):
        m.box((0.008, 0.27, 0.030), AMBER, belt @ at(k * 0.028, 0.115, 0), 0)
    for i in range(5):
        m.box((0.028, 0.032, 0.028), ICE, belt @ at(0.006 * (-1) ** i, 0.02 + i * 0.045, 0.018, (20 * i, 35 * i, 0)), 0.006)
    for i, (x, z, s) in enumerate(((0.13, 0.10, 0.052), (0.175, 0.055, 0.036), (0.10, 0.16, 0.034), (0.165, 0.135, 0.030))):
        m.box((s, s * 0.8, s), ICE, at(x, 0.02 + s * 0.3, z, (15 + 25 * i, 40 * i, 10)), s * 0.22)
    tanks = [(0.30 + (i % 3) * 0.135, -0.05 + (i // 3) * 0.155) for i in range(1 + level)]
    for x, z in tanks:
        tank(m, x, z)
    for row in (tanks[:3], tanks[3:]):
        if len(row) > 1:
            pipe(m, [(x, 0.225, z) for x, z in (row[0], row[-1])])
    pipe(m, [(0.30, 0.225, -0.05), (0.30, 0.225, -0.14), (0.30, 0.12, -0.20)])
    if level >= 2:
        tower(m, -0.08, 0.40, 0.56)
        pipe(m, [(-0.08, 0.035, 0.32), (-0.08, 0.035, 0.12), (-0.03, 0.035, 0.08)], 0.013)
    if level >= 3:
        dome(m, -0.45, -0.20, 0.22, 0)
    if level >= 4:
        tower(m, -0.19, -0.42, 0.62)
        hut(m, 0.02, -0.50, 0.16, 0.10, 0.11)
        pipe(m, [(-0.10, 0.035, -0.42), (0.02, 0.035, -0.42)], 0.013)
    if level >= 5:
        mast(m, 0.24, 0.42, 0.62)
        dome(m, -0.44, 0.38, 0.18, 60)


def solar_field(m, level):
    """Rows of panels tilted to the sun, round a mast that beams the power home. Every level adds a row and a battery."""
    plot(m)
    m.lathe([(0.075, 0.02, DARK), (0.075, 0.06, GREY), (0.050, 0.085, WHITE), (0.026, 0.12)], GREY, segments=12)
    m.strut((0, 0.10, 0), (0, 0.60, 0), 0.024, WHITE, 8, 0.015)
    for y in (0.24, 0.36, 0.48):
        m.tube(0.034, 0.016, AMBER, at(0, y, 0), 10)
    for i in range(3):
        a = math.tau * i / 3 + 0.3
        m.strut((0, 0.46, 0), (0.075 * math.cos(a), 0.02, 0.075 * math.sin(a)), 0.006, GREY, 4)
    m.box((0.05, 0.05, 0.05), DARK, at(0, 0.60, 0), 0.008)
    dish(m, 0.115, 0.036, at(0, 0.625, 0, (-32, 20, 0)), WHITE, GREY, 3, LAMP, 1.0)
    m.ball(0.017, RED, at(0.045, 0.655, 0.045), 8, 1.0)
    m.strut((0.02, 0.60, 0.02), (0.045, 0.645, 0.045), 0.005, GREY, 4)
    m.box((1.10, 0.006, 0.05), DARK, at(0, 0.022, 0), 0)  # the cable run
    for i in range(level):
        side = 1 if i % 2 == 0 else -1
        x = side * (0.165 + 0.150 * (i // 2))
        m.box((0.105, 0.085, 0.085), WHITE, at(x, 0.062, 0), 0.010)
        m.box((0.109, 0.016, 0.089), FOIL, at(x, 0.080, 0), 0.003)
        for z in SIDES:
            m.box((0.070, 0.016, 0.008), LAMP, at(x, 0.052, z * 0.043), 0, glow=1.0)
        for k in range(4):
            m.box((0.012, 0.014, 0.066), GREY, at(x - 0.033 + k * 0.022, 0.110, 0), 0)
    for z, count in ((0.185, 4), (-0.185, 4), (0.360, 3), (-0.360, 3), (0.530, 2))[:level]:
        width, tilt = 0.292, at(0, 0.120, z, (-34, 0, 0))
        m.strut((-count * width / 2 + 0.03, 0.112, z), (count * width / 2 - 0.03, 0.112, z), 0.009, STEEL, 5)
        for i in range(count):
            x = (i - (count - 1) / 2) * width
            m.frame = tilt
            m.panel(x - 0.139, x + 0.139, -0.083, 0.083, 4, 2, CELL, FOIL, y=0.006, thick=0.012, margin=0.008)
            m.frame = IDENTITY
            m.strut((x, 0.02, z), (x, 0.112, z), 0.011, GREY, 5)
            m.box((0.050, 0.014, 0.050), DARK, at(x, 0.026, z), 0.003)


def radio_dish(m, x, z, size):
    """A steerable dish: ribbed bowl, yoke, turntable."""
    height = size * 0.62
    m.lathe([(size * 0.24, 0.02, DARK), (size * 0.24, 0.036, GREY), (size * 0.20, 0.044, GREY), (size * 0.13, 0.060, WHITE), (size * 0.075, height * 0.62, GREY), (0, height * 0.64)],
            GREY, at(x, 0, z), 14, sharp=30)
    turn = at(x, height, z, (0, 24, 0))
    for side in SIDES:  # the yoke
        m.strut(turn @ _v(side * size * 0.03, -height * 0.42, 0), turn @ _v(side * size * 0.13, -size * 0.05, 0), size * 0.030, WHITE, 5)
        m.tube(size * 0.045, size * 0.04, AMBER, turn @ at(side * size * 0.135, -size * 0.05, 0, (0, 0, 90)), 10)
    bowl = turn @ at(turn=(-28, 0, 0))
    m.box((size * 0.24, size * 0.10, size * 0.16), DARK, bowl @ at(0, -size * 0.055, 0), size * 0.02)
    m.box((size * 0.10, size * 0.10, size * 0.10), AMBER, bowl @ at(0, -size * 0.13, 0), size * 0.015)
    for i in range(12):  # ribs on its back
        a = math.tau * i / 12
        c, s = math.cos(a), math.sin(a)
        m.strut(bowl @ _v(size * 0.06 * c, -size * 0.035, size * 0.06 * s), bowl @ _v(size * 0.30 * c, size * 0.042, size * 0.30 * s), size * 0.012, GREY, 3)
        m.strut(bowl @ _v(size * 0.30 * c, size * 0.042, size * 0.30 * s), bowl @ _v(size * 0.485 * c, size * 0.150, size * 0.485 * s), size * 0.012, GREY, 3)
    dish(m, size * 0.5, size * 0.18, bowl, WHITE, shade(WHITE, 0.75), 4, AMBER, 0.7)
    m.lathe([(size * 0.31, size * 0.0815), (size * 0.29, size * 0.0735)], GREY, bowl @ at(0, 0.004, 0), 24)  # a seam in the bowl
    m.ball(size * 0.030, RED, bowl @ at(0, size * 0.50, 0), 8, 1.0)


def far_side_radar(m, level):
    """A big dish in the quiet of the far side, joined by smaller ones."""
    plot(m)
    places = ((-0.44, 0.24), (0.42, -0.26), (-0.38, -0.34), (0.04, 0.50))[:level - 1]
    for x, z in ((0, 0),) + places:  # cables to the control room
        dx, dz = 0.38 - x, 0.22 - z
        m.box((math.hypot(dx, dz), 0.008, 0.022), DARK, at((x + 0.38) / 2, 0.022, (z + 0.22) / 2, (0, -math.degrees(math.atan2(dz, dx)), 0)), 0)
    radio_dish(m, 0, 0, 0.62)
    hut(m, 0.39, 0.22, 0.20, 0.11, 0.14, 0)
    mast(m, 0.50, 0.34, 0.34)
    for x, z in places:
        radio_dish(m, x, z, 0.32)


# ---------------------------------------------------------------------------------------------- export

def models():
    """File, model, and how to build it. Unity finds models by name (ShipModels.Load)."""
    for look in range(4):
        for alive in (True, False):
            yield 'Satellite', ('' if alive else 'Dead') + 'Satellite' + str(look), lambda m, a=alive, k=look: satellite(m, a, k & 1, k & 2)
    for alive in (True, False):
        yield 'HunterShip', ('' if alive else 'Dead') + 'HunterShip', lambda m, a=alive: hunter(m, a)
        yield 'GunHunterShip', ('' if alive else 'Dead') + 'GunHunterShip', lambda m, a=alive: hunter(m, a, True)
        yield 'SweeperShip', ('' if alive else 'Dead') + 'SweeperShip', lambda m, a=alive: sweeper(m, a)
    yield 'Rocket', 'Rocket', rocket
    yield 'Rocket', 'RocketWithBoosters', lambda m: rocket(m, True)
    yield 'Rocket', 'SideBooster', side_booster
    yield 'Rocket', 'Booster', booster
    yield 'Rocket', 'BoosterWings', glider
    yield 'Rocket', 'UpperStage', upper_stage
    yield 'Rocket', 'Fairing', fairing
    yield 'Fragment', 'Fragment', fragment
    yield 'CargoLander', 'CargoLander', lander
    for level in range(1, 5):
        yield 'GroundLaser', 'GroundLaser' + str(level), lambda m, n=level: ground_laser(m, n)
    yield 'GroundLaser', 'GroundLaserBarrel', laser_barrel
    for id, building in (('ice_mine', ice_mine), ('solar_field', solar_field), ('far_side_radar', far_side_radar)):  # as in GameConfig.moonBuildings
        for level in range(1, 6):
            yield 'MoonBase', id + str(level), lambda m, n=level, make=building: make(m, n)


def build():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    paint = bpy.data.materials.new('Paint')  # shows the vertex colours in Blender; Unity uses the game's own shader
    paint.use_nodes = True
    nodes = paint.node_tree
    color = nodes.nodes.new('ShaderNodeVertexColor')
    color.layer_name = 'Color'
    nodes.links.new(color.outputs['Color'], next(n for n in nodes.nodes if n.type == 'BSDF_PRINCIPLED').inputs['Base Color'])
    count = {}
    for file, name, make in models():
        folder = bpy.data.collections.get(file)
        if not folder:
            folder = bpy.data.collections.new(file)
            bpy.context.scene.collection.children.link(folder)
        for far in (False,) if file in SINGLE else (False, True):
            m = Model(name, far)
            make(m)
            o = m.finish()
            o.data.materials.append(paint)
            folder.objects.link(o)
            o.hide_render = far
        count[file] = count.get(file, 0) + 1
        # Side by side in the .blend; the export puts each back at the origin.
        for o in folder.objects:
            if o.name.startswith(name + '_LOD'):
                o.location = (2.6 * count[file], 3.0 * (len(count) - 1), -1.5 if o.name.endswith('1') else 0)


def export():
    os.makedirs(OUT, exist_ok=True)
    scene = bpy.context.view_layer.depsgraph
    for folder in bpy.context.scene.collection.children:
        bpy.ops.object.select_all(action='DESELECT')
        places = {o: o.location.copy() for o in folder.objects}
        for o in places:
            o.location = (0, 0, 0)
            o.select_set(True)
        bpy.context.view_layer.update()
        bpy.ops.export_scene.fbx(
            filepath=os.path.join(OUT, folder.name + '.fbx'), use_selection=True, object_types={'MESH'}, use_mesh_modifiers=True,
            axis_forward='-Z', axis_up='Y', bake_space_transform=True, apply_scale_options='FBX_SCALE_UNITS',
            colors_type='SRGB', mesh_smooth_type='OFF', bake_anim=False, add_leaf_bones=False)
        for o, place in places.items():
            o.location = place
        for o in places:
            if o.name.endswith('_LOD0'):
                sizes = [len(p.evaluated_get(scene).data.polygons) for p in (o, bpy.data.objects.get(o.name[:-1] + '1')) if p]
                print(f'{folder.name:12} {o.name[:-5]:20} {sizes[0]:5} triangles' + (f', {sizes[1]:4} on the map' if len(sizes) > 1 else ''))


if __name__ == '__main__':
    if '--export' not in sys.argv:
        build()
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(ART, 'spacecraft.blend'), compress=True)
    export()

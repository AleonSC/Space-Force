"""
Modelling kit for spacecraft.py: beveled boxes, turned parts, lofted hulls, plates, struts and solar panels, with colours
and baked shadows in the vertices (no textures).

Coordinates are the game's: x right, y up, z forward, as in Unity. Colours are written as seen on screen (sRGB).
Every model is built twice: up close, and far (a few pixels wide on the map), where parts marked `fine` are left out.
"""
import math
import random

import bmesh
import bpy
from mathutils import Euler, Matrix, Vector
from mathutils.bvhtree import BVHTree

X, Y, Z = Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1))
IDENTITY = Matrix.Identity(4)
# The game's axes to Blender's: ships face the front view, z is up. It mirrors, because Unity is left-handed.
TO_BLENDER = Matrix(((-1, 0, 0, 0), (0, 0, -1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))


def at(x=0.0, y=0.0, z=0.0, turn=(0, 0, 0), scale=1.0):
    """Place, turn (degrees round x, y, z) and scale."""
    turn = Euler([math.radians(a) for a in turn], 'XYZ')
    return Matrix.Translation((x, y, z)) @ turn.to_matrix().to_4x4() @ Matrix.Scale(scale, 4)


def along(direction, origin=(0, 0, 0)):
    """Turns +y to a direction."""
    return Matrix.Translation(origin) @ Y.rotation_difference(Vector(direction)).to_matrix().to_4x4()


FORWARD, BACK, DOWN = along(Z), along(-Z), along(-Y)


def shade(color, k):
    return tuple(max(0.0, min(1.0, c * k)) for c in color[:3])


def mix(a, b, t):
    return tuple(p + (q - p) * t for p, q in zip(a[:3], b[:3]))


def linear(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


class Model:
    def __init__(self, name, far=False):
        self.name, self.far = name, far
        self.bm = bmesh.new()
        self._layers(self.bm)
        self.rng = random.Random(name)
        self.frame = IDENTITY  # everything added is placed in this frame

    # ---------------------------------------------------------------- plumbing

    @staticmethod
    def _layers(bm):
        return bm.loops.layers.float_color.new('Color')

    def _paint(self, bm, face, color, glow=0.0):
        layer = bm.loops.layers.float_color['Color']
        for loop in face.loops:
            loop[layer] = (*color[:3], glow)

    def _add(self, bm, matrix, sharp=35):
        """Moves a finished part into the model; edges sharper than this stay hard."""
        limit = math.radians(sharp)
        for e in bm.edges:
            if len(e.link_faces) == 2 and e.calc_face_angle(0) > limit:
                e.smooth = False
        for f in bm.faces:
            f.smooth = True
        bm.transform(self.frame @ matrix)
        if (self.frame @ matrix).determinant() < 0:
            bmesh.ops.reverse_faces(bm, faces=bm.faces)
        mesh = bpy.data.meshes.new('part')
        bm.to_mesh(mesh)
        bm.free()
        self.bm.from_mesh(mesh)
        bpy.data.meshes.remove(mesh)

    @staticmethod
    def _simple(profile):
        """A profile without the bands that are thinner than a pixel; each stretch keeps the colour of its longest part."""
        kept = [0]
        for i in range(1, len(profile) - 1):
            if math.dist(profile[i][:2], profile[kept[-1]][:2]) > 0.05:
                kept.append(i)
        kept.append(len(profile) - 1)
        result = []
        for a, b in zip(kept, kept[1:]):
            longest = max(range(a, b), key=lambda i: math.dist(profile[i][:2], profile[i + 1][:2]))
            result.append((*profile[a][:2], *profile[longest][2:]))
        return result + [profile[-1]]

    # ---------------------------------------------------------------- parts

    def box(self, size, color, place=IDENTITY, bevel=0.012, taper=(1, 1), top=None, glow=0.0, fine=False):
        """A box round its middle. `taper` narrows its +z end (x, y); `top` is the colour of the +y face."""
        if fine and self.far:
            return
        bm = bmesh.new()
        self._layers(bm)
        bmesh.ops.create_cube(bm, size=1.0)
        for v in bm.verts:
            if v.co.z > 0:
                v.co.x *= taper[0]
                v.co.y *= taper[1]
            v.co = Vector((v.co.x * size[0], v.co.y * size[1], v.co.z * size[2]))
        for f in bm.faces:
            self._paint(bm, f, top if top and f.normal.y > 0.9 else color, glow)
        bevel = 0 if self.far else min(bevel, 0.3 * min(size))
        if bevel > 0:
            bmesh.ops.bevel(bm, geom=list(bm.edges), offset=bevel, segments=1, profile=0.5, affect='EDGES')
        self._add(bm, place, 60 if bevel > 0 else 35)

    def lathe(self, profile, color, place=IDENTITY, segments=20, glow=0.0, arc=360, fine=False, sharp=35):
        """
        Turns a profile round +y. Points are (radius, height) or (radius, height, colour, glow), whose colour holds up to
        the next point; the outside is where the profile goes up. A colour may be a function of the segment (0..1 round).
        """
        if fine and self.far:
            return
        if self.far:
            segments = 5 if segments < 14 else 6 if segments < 24 else 8
            profile = self._simple(profile)
        closed = arc == 360
        bm = bmesh.new()
        self._layers(bm)
        rings = []
        for p in profile:
            if p[0] < 1e-6:
                rings.append([bm.verts.new((0, p[1], 0))])
                continue
            count = segments if closed else segments + 1
            turns = [math.radians(arc) * i / segments for i in range(count)]
            rings.append([bm.verts.new((p[0] * math.cos(a), p[1], p[0] * math.sin(a))) for a in turns])
        for k in range(len(rings) - 1):
            low, high, p = rings[k], rings[k + 1], profile[k]
            c, g = (p[2] or color) if len(p) > 2 else color, p[3] if len(p) > 3 else glow
            for i in range(segments):
                j = (i + 1) % segments if closed else i + 1
                corners = []
                for v in (low[i % len(low)], high[i % len(high)], high[j % len(high)], low[j % len(low)]):
                    if v not in corners:
                        corners.append(v)
                if len(corners) > 2:
                    self._paint(bm, bm.faces.new(corners), c((i + 0.5) / segments) if callable(c) else c, g)
        self._add(bm, place, sharp)

    def tube(self, radius, length, color, place=IDENTITY, segments=14, glow=0.0, fine=False, bevel=0.0):
        """A capped cylinder round its middle, along +y."""
        h, b = length / 2, 0 if self.far else bevel
        profile = [(0, -h), (radius - b, -h), (radius, -h + b), (radius, h - b), (radius - b, h), (0, h)] if b else \
            [(0, -h), (radius, -h), (radius, h), (0, h)]
        self.lathe(profile, color, place, segments, glow, fine=fine, sharp=50 if b else 35)

    def ball(self, radius, color, place=IDENTITY, segments=12, glow=0.0, stretch=1.0, fine=False):
        rings = 2 if self.far else max(3, segments // 2)
        self.lathe([(radius * math.sin(math.pi * i / rings) if 0 < i < rings else 0, -radius * stretch * math.cos(math.pi * i / rings))
                    for i in range(rings + 1)], color, place, segments, glow, fine=fine, sharp=80)

    def strut(self, a, b, radius, color, sides=6, end=None, fine=False):
        """A thin rod between two points, open at the ends (they are inside other parts)."""
        if fine and self.far:
            return
        a, b = Vector(a), Vector(b)
        sides = 3 if self.far else sides
        bm = bmesh.new()
        self._layers(bm)
        rings = [[bm.verts.new((r * math.cos(math.tau * i / sides), h, r * math.sin(math.tau * i / sides))) for i in range(sides)]
                 for r, h in ((radius, 0), (radius if end is None else end, (b - a).length))]
        for i in range(sides):
            j = (i + 1) % sides
            self._paint(bm, bm.faces.new((rings[0][i], rings[1][i], rings[1][j], rings[0][j])), color)
        self._add(bm, along(b - a, a), 70)

    def loft(self, sections, color, place=IDENTITY, sharp=35, fine=False):
        """A hull through cross-sections along z: (z, width, height, chamfer[, colour[, y]]), eight-sided, closed at both ends."""
        if fine and self.far:
            return
        if self.far:  # its colour bands are thinner than a pixel
            sections = [s for i, s in enumerate(sections) if i in (0, len(sections) - 1) or len(s) < 5 or not s[4]]
        bm = bmesh.new()
        self._layers(bm)
        rings = []
        for s in sections:
            z, w, h, c = s[0], s[1] / 2, s[2] / 2, s[3]
            y = s[5] if len(s) > 5 else 0
            outline = ((w - c, h), (w, h - c), (w, c - h), (w - c, -h), (c - w, -h), (-w, c - h), (-w, h - c), (c - w, h))
            rings.append([bm.verts.new((px, py + y, z)) for px, py in outline])
        for k in range(len(rings) - 1):
            c = sections[k][4] if len(sections[k]) > 4 and sections[k][4] else color
            for i in range(8):
                j = (i + 1) % 8
                self._paint(bm, bm.faces.new((rings[k][i], rings[k + 1][i], rings[k + 1][j], rings[k][j])), c)
        self._paint(bm, bm.faces.new(rings[0]), color)
        self._paint(bm, bm.faces.new(rings[-1][::-1]), color)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        self._add(bm, place, sharp)

    def plate(self, outline, thick, color, place=IDENTITY, under=None, edge=None, fine=False, tip=1.0):
        """
        A flat part: an outline (x, z), counted either way, `thick` through y. `tip` is how thick it still is at its
        largest x. Colours: above, below and round the edge.
        """
        if fine and self.far:
            return
        far = max(abs(p[0]) for p in outline) or 1
        bm = bmesh.new()
        self._layers(bm)

        def layer(sign):
            return [bm.verts.new((x, sign * thick / 2 * (1 + (tip - 1) * abs(x) / far), z)) for x, z in outline]
        up, low = layer(1), layer(-1)
        area = sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(outline, outline[1:] + outline[:1]))
        if area > 0:
            up.reverse()
            low.reverse()
        n = len(up)
        self._paint(bm, bm.faces.new(up), color)
        self._paint(bm, bm.faces.new(low[::-1]), under or color)
        for i in range(n):
            j = (i + 1) % n
            self._paint(bm, bm.faces.new((up[j], up[i], low[i], low[j])), edge or color)
        self._add(bm, place)

    def quad(self, corners, color, glow=0.0):
        """One flat face; its corners run clockwise as seen in the game."""
        bm = bmesh.new()
        self._layers(bm)
        self._paint(bm, bm.faces.new([bm.verts.new(c) for c in corners]), color, glow)
        self._add(bm, IDENTITY)

    def cells(self, corner, columns, rows, color, gap=0.10, lift=0.004, glow=0.0, both=True, missing=()):
        """
        Solar cells on a four-sided plate. `corner(u, v, side)` gives the point at (u, v), 0..1 across and along, of the
        upper (1) or lower (-1) face.
        """
        if self.far:
            columns, rows, gap, missing = 1, 1, 0.0, ()
        for side in (1, -1) if both else (1,):
            for c in range(columns):
                for r in range(rows):
                    if (c, r) in missing:
                        continue
                    k = 1 if self.far else 0.85 + 0.3 * self.rng.random()
                    u = [(c + gap / 2) / columns, (c + 1 - gap / 2) / columns]
                    v = [(r + gap / 2) / rows, (r + 1 - gap / 2) / rows]
                    q = [Vector(corner(a, b, side)) + Y * lift * side for a, b in ((u[0], v[0]), (u[0], v[1]), (u[1], v[1]), (u[1], v[0]))]
                    outward = (q[1] - q[0]).cross(q[3] - q[0]).y * side > 0  # corners may run either way: wings come in mirrored pairs
                    self.quad(q if outward else q[::-1], shade(color, k), glow)

    def panel(self, x0, x1, z0, z1, columns, rows, cell, frame, y=0.0, thick=0.014, glow=0.0, missing=(), margin=0.012):
        """A framed solar panel lying flat, cells on both sides."""
        if self.far:
            thick, margin, cell = 0.004, 0.0, mix(cell, frame, 0.22)
        else:
            self.box((abs(x1 - x0), thick, z1 - z0), frame, at((x0 + x1) / 2, y, (z0 + z1) / 2), bevel=0)
        a, b = min(x0, x1) + margin, max(x0, x1) - margin
        self.cells(lambda u, v, s: (a + (b - a) * u, y + s * thick / 2, z0 + margin + (z1 - z0 - 2 * margin) * v),
                   columns, rows, cell, lift=0.003, glow=glow, missing=missing)

    def foil(self, size, color, place=IDENTITY, steps=(3, 3, 4), crinkle=0.006):
        """A box in crinkled foil: every facet catches the light differently."""
        if self.far:
            return self.box(size, color, place)
        bm = bmesh.new()
        self._layers(bm)
        for axis in range(3):
            u, v = (axis + 1) % 3, (axis + 2) % 3
            for side in (-1, 1):
                grid = {}
                for i in range(steps[u] + 1):
                    for j in range(steps[v] + 1):
                        p = [0.0, 0.0, 0.0]
                        p[axis], p[u], p[v] = side * size[axis] / 2, (i / steps[u] - 0.5) * size[u], (j / steps[v] - 0.5) * size[v]
                        if 0 < i < steps[u] and 0 < j < steps[v]:
                            p[axis] += self.rng.uniform(-crinkle, crinkle)
                            p[u] += self.rng.uniform(-0.2, 0.2) * size[u] / steps[u]
                            p[v] += self.rng.uniform(-0.2, 0.2) * size[v] / steps[v]
                        grid[i, j] = bm.verts.new(p)
                for i in range(steps[u]):
                    for j in range(steps[v]):
                        q = [grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]]
                        if side < 0:
                            q.reverse()
                        halves = ((q[0], q[1], q[2]), (q[0], q[2], q[3])) if (i + j) % 2 else ((q[0], q[1], q[3]), (q[1], q[2], q[3]))
                        for t in halves:
                            self._paint(bm, bm.faces.new(t), shade(color, self.rng.uniform(0.88, 1.1)))
        self._add(bm, place, 0.5)

    # ---------------------------------------------------------------- finishing

    def bake_shadows(self, reach=0.35, rays=40, darkest=0.42):
        """Darkens corners and gaps (ambient occlusion), once and for all, in the vertex colours."""
        layer = self.bm.loops.layers.float_color['Color']
        solid = [f for f in self.bm.faces if f.loops[0][layer][3] < 0.5]
        index, points = {}, []
        for f in solid:
            for v in f.verts:
                if v not in index:
                    index[v] = len(points)
                    points.append(v.co.copy())
        tree = BVHTree.FromPolygons(points, [[index[v] for v in f.verts] for f in solid])
        golden = math.pi * (3 - math.sqrt(5))
        sky = []
        for i in range(rays):  # spread evenly, more of them near the pole
            r = math.sqrt((i + 0.5) / rays)
            sky.append(Vector((r * math.cos(i * golden), r * math.sin(i * golden), math.sqrt(1 - r * r))))
        for f in solid:
            turn, middle = Z.rotation_difference(f.normal), f.calc_center_median()
            directions = [turn @ d for d in sky]
            for loop in f.loops:
                start = loop.vert.co.lerp(middle, 0.05) + f.normal * 0.003
                hidden = 0.0
                for d in directions:
                    distance = tree.ray_cast(start, d, reach)[3]
                    if distance is not None:
                        hidden += 1 - distance / reach
                k = 1 - (1 - darkest) * min(1.0, 1.5 * hidden / rays)
                r, g, b, a = loop[layer]
                loop[layer] = (r * k, g * k, b * k, a)

    def finish(self):
        """The model as a Blender object, ready to export."""
        layer = self.bm.loops.layers.float_color['Color']
        for f in self.bm.faces:
            for loop in f.loops:
                r, g, b, a = loop[layer]
                loop[layer] = (linear(r), linear(g), linear(b), a)
        self.bm.normal_update()
        self.bake_shadows()
        self.bm.transform(TO_BLENDER)
        bmesh.ops.reverse_faces(self.bm, faces=self.bm.faces)
        name = self.name + ('_LOD1' if self.far else '_LOD0')
        mesh = bpy.data.meshes.new(name)
        self.bm.to_mesh(mesh)
        self.bm.free()
        mesh.color_attributes.active_color_index = 0
        mesh.color_attributes.render_color_index = 0
        o = bpy.data.objects.new(name, mesh)
        soft = o.modifiers.new('Normals', 'WEIGHTED_NORMAL')  # flat faces stay flat, the bevels between them catch the light
        soft.keep_sharp = True
        cut = o.modifiers.new('Triangles', 'TRIANGULATE')
        cut.keep_custom_normals = True
        return o

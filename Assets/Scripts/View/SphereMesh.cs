using System;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>High-resolution UV sphere laid out like <see cref="EarthSurface"/>'s maps.</summary>
    public static class SphereMesh
    {
        /// <summary>UV sphere matching the maps' layout (u = longitude from +x toward +z, v = latitude), outward faces, tangents.</summary>
        public static Mesh Build(int segments, int rings)
        {
            var verts = new Vector3[(segments + 1) * (rings + 1)];
            var uvs = new Vector2[verts.Length];
            for (int i = 0; i <= rings; i++)
            {
                float lat = ((float)i / rings - 0.5f) * Mathf.PI;
                for (int j = 0; j <= segments; j++)
                {
                    float lon = (float)j / segments * Mathf.PI * 2;
                    verts[i * (segments + 1) + j] = new Vector3(Mathf.Cos(lat) * Mathf.Cos(lon), Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Sin(lon)) * 0.5f; // unit diameter, like Unity's sphere
                    uvs[i * (segments + 1) + j] = new Vector2((float)j / segments, (float)i / rings);
                }
            }
            var tris = new int[segments * rings * 6];
            int t = 0;
            for (int i = 0; i < rings; i++)
            for (int j = 0; j < segments; j++)
            {
                int a = i * (segments + 1) + j, b = a + 1, c = a + segments + 1, d = c + 1;
                AddTri(verts, tris, ref t, a, c, b);
                AddTri(verts, tris, ref t, b, c, d);
            }
            var mesh = new Mesh { name = "EarthSphere", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.normals = Array.ConvertAll(verts, v => v.normalized);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Adds a triangle facing outward (Unity: front face = Cross(b - a, c - a) direction).</summary>
        private static void AddTri(Vector3[] v, int[] tris, ref int t, int a, int b, int c)
        {
            Vector3 n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
            Vector3 centre = (v[a] + v[b] + v[c]) / 3f;
            if (Vector3.Dot(n, centre) < 0) (b, c) = (c, b);
            tris[t++] = a; tris[t++] = b; tris[t++] = c;
        }
    }
}

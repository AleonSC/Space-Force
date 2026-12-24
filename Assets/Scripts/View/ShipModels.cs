using System.Collections.Generic;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// The spacecraft, the Ground Laser and the Moon base, modelled in Blender (Art/spacecraft.py). Every model has a detailed
    /// version (_LOD0), and what flies a light one for the map too (_LOD1). Ships and satellites fly towards +Z, with +Y away
    /// from the Earth; rockets, stages and the lander point to +Y; buildings stand on y = 0, +Z to the north.
    /// </summary>
    public static class ShipModels
    {
        /// <summary>Where the models are, inside a Resources folder. They are found by name, whatever file they are in.</summary>
        public const string Folder = "Orbital/Models";

        /// <summary>Self light of living ships: their lamps, lens and engines glow green.</summary>
        public static readonly Color Glow = new Color(0.35f, 1.5f, 0.8f);

        /// <summary>Where the Ground Laser's barrel turns, above the ground, and how far its lens is from there.</summary>
        public const float BarrelHeight = 0.42f, BarrelLength = 0.62f;

        private static readonly Dictionary<string, Mesh> Meshes = new Dictionary<string, Mesh>();

        /// <summary>A model, or its light version for the <paramref name="map"/> if it has one.</summary>
        public static Mesh Load(string name, bool map = false)
        {
            if (Find(name, map, out var mesh)) return mesh;
            foreach (var file in Resources.LoadAll<GameObject>(Folder))
                foreach (var part in file.GetComponentsInChildren<MeshFilter>(true)) Meshes[part.name] = Read(part);
            if (Find(name, map, out mesh)) return mesh;
            Debug.LogError("[Orbital] Model missing: " + name + " in Resources/" + Folder);
            return WorldSpace.Cube;
        }

        private static bool Find(string name, bool map, out Mesh mesh) =>
            (map && Get(name + "_LOD1", out mesh)) || Get(name + "_LOD0", out mesh) || Get(name, out mesh); // Unity names a file's only object after the file

        private static bool Get(string key, out Mesh mesh) => Meshes.TryGetValue(key, out mesh) && mesh != null;

        /// <summary>A copy of an imported mesh, as it stands in its file, with its colours ready for the shader.</summary>
        private static Mesh Read(MeshFilter part)
        {
            var source = part.sharedMesh;
            var pieces = new CombineInstance[source.subMeshCount];
            for (int i = 0; i < pieces.Length; i++)
                pieces[i] = new CombineInstance { mesh = source, subMeshIndex = i, transform = part.transform.localToWorldMatrix };
            var mesh = new Mesh { name = part.name };
            mesh.CombineMeshes(pieces, true, true);
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) // files hold colours as seen on screen
            {
                var colors = mesh.colors;
                for (int i = 0; i < colors.Length; i++) colors[i] = colors[i].linear;
                mesh.colors = colors;
            }
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}

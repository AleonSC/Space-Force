using Orbital.View;
using UnityEditor;

namespace Orbital.Editor
{
    /// <summary>
    /// Import settings of the models folder: bare meshes that scripts may read (they are recoloured, and broken up in the
    /// sweep window). Their colours are in the vertices, so they come without materials.
    /// </summary>
    public sealed class ModelsImporter : AssetPostprocessor
    {
        private void OnPreprocessModel()
        {
            if (!assetPath.Contains("/Resources/" + ShipModels.Folder + "/")) return;
            var importer = (ModelImporter)assetImporter;
            importer.isReadable = true;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importTangents = ModelImporterTangents.None;
            importer.animationType = ModelImporterAnimationType.None;
            importer.importAnimation = false;
        }
    }
}

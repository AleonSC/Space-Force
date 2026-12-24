using UnityEditor;
using UnityEngine;

namespace Orbital.Editor
{
    /// <summary>
    /// The visuals are made for linear colour space (glows and blends look flat and dark in gamma), but project
    /// settings are not part of the repository. Switches the project over when it is opened; does nothing after that.
    /// Also keeps player builds from dropping the models' vertex colours, which Unity thinks are not used.
    /// </summary>
    [InitializeOnLoad]
    public static class ProjectSetup
    {
        static ProjectSetup() => EditorApplication.delayCall += Apply;

        private static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (PlayerSettings.stripUnusedMeshComponents) PlayerSettings.stripUnusedMeshComponents = false;
            if (PlayerSettings.colorSpace == ColorSpace.Linear) return;
            Debug.Log("[Orbital] Setting the project's colour space to Linear.");
            PlayerSettings.colorSpace = ColorSpace.Linear;
        }
    }
}

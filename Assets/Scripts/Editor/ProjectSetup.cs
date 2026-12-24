using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Orbital.Editor
{
    /// <summary>
    /// The project settings the game counts on, since they are not part of the repository. Applied when the project is
    /// opened; does nothing once they are right.
    /// </summary>
    [InitializeOnLoad]
    public static class ProjectSetup
    {
        static ProjectSetup() => EditorApplication.delayCall += Apply;

        private static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            // The visuals are made for linear colour space: glows and blends look flat and dark in gamma.
            if (PlayerSettings.colorSpace != ColorSpace.Linear)
            {
                Debug.Log("[Orbital] Setting the project's colour space to Linear.");
                PlayerSettings.colorSpace = ColorSpace.Linear;
            }
            KeepInstancing();
        }

        /// <summary>
        /// Builds leave out the instanced versions of shaders that no material asset uses. All materials here are made at
        /// runtime, so without this a built game would not draw satellites and debris.
        /// </summary>
        internal static void KeepInstancing()
        {
            const int keepAll = 2;
            var settings = new SerializedObject(GraphicsSettings.GetGraphicsSettings());
            var stripping = settings.FindProperty("m_InstancingStripping");
            if (stripping == null || stripping.intValue == keepAll) return;
            stripping.intValue = keepAll;
            settings.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}

using System.IO;
using UnityEditor;

namespace Orbital.Editor
{
    /// <summary>
    /// The UI is built with TextMeshPro, which needs its "TMP Essential Resources" (default font + settings)
    /// in the project. This imports them silently the first time the project is opened, so there is no
    /// manual Window > TextMeshPro > Import step. If the package cannot be found it logs what to do.
    /// </summary>
    [InitializeOnLoad]
    public static class TmpEssentialsImporter
    {
        private const string SessionKey = "Orbital.TmpEssentialsChecked";

        // TMP 3.x ships as its own package; in Unity 6 it lives inside com.unity.ugui.
        private static readonly string[] PackagePaths =
        {
            "Packages/com.unity.textmeshpro/Package Resources/TMP Essential Resources.unitypackage",
            "Packages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage",
        };

        static TmpEssentialsImporter()
        {
            if (SessionState.GetBool(SessionKey, false)) return;
            EditorApplication.delayCall += Check;
        }

        private static void Check()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            SessionState.SetBool(SessionKey, true);
            if (AssetDatabase.FindAssets("t:TMP_Settings").Length > 0) return;

            foreach (var path in PackagePaths)
            {
                // Unity resolves virtual "Packages/..." paths to the physical package cache via GetFullPath.
                string full = Path.GetFullPath(path);
                if (!File.Exists(full)) continue;
                UnityEngine.Debug.Log("[Orbital] Importing TMP Essential Resources from " + path);
                AssetDatabase.ImportPackage(full, false);
                return;
            }
            UnityEngine.Debug.LogWarning("[Orbital] TMP Essential Resources not found. " +
                                         "Use Window > TextMeshPro > Import TMP Essential Resources.");
        }
    }
}

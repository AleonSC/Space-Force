using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Orbital.Editor
{
    /// <summary>
    /// Tools > Orbital > Build Android APK: sets the project up for Android and builds <see cref="Output"/>. Needs the
    /// Android Build Support module of this Unity version. From a command line: Unity -batchmode -quit -buildTarget
    /// Android -projectPath (this folder) -executeMethod Orbital.Editor.AndroidBuild.Build
    /// </summary>
    public static class AndroidBuild
    {
        private const string Output = "Builds/Android/Orbital.apk", MainScene = "Assets/Scenes/Main.unity", PackageName = "com.orbital.launchdebris";

        [MenuItem("Tools/Orbital/Build Android APK", priority = 40)]
        public static void Build() => Run(BuildOptions.None);

        [MenuItem("Tools/Orbital/Build Android APK and Run on Phone", priority = 41)]
        public static void BuildAndRun() => Run(BuildOptions.AutoRunPlayer);

        private static void Run(BuildOptions options)
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
            {
                Fail("Unity " + Application.unityVersion + " has no Android Build Support yet. Add it in the Unity Hub: Installs > this version > Add modules > " +
                     "Android Build Support, with OpenJDK and the SDK & NDK Tools. Then restart Unity.");
                return;
            }
            if (AssetDatabase.FindAssets("t:TMP_Settings").Length == 0)
            {
                Fail("The TextMeshPro essentials are missing. Import them with Window > TextMeshPro > Import TMP Essential Resources, then build again.");
                return;
            }
            var scenes = Scenes();
            if (scenes == null) return; // cancelled
            Configure();

            Directory.CreateDirectory(Path.GetDirectoryName(Output));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes, locationPathName = Output, target = BuildTarget.Android, targetGroup = BuildTargetGroup.Android, options = options
            });
            if (report.summary.result != BuildResult.Succeeded)
            {
                Fail("The Android build did not succeed (" + report.summary.result + "). The errors are in the Console.");
                return;
            }
            Debug.Log("[Orbital] Built " + Path.GetFullPath(Output) + " (" + (report.summary.totalSize >> 20) + " MB)");
            if (!Application.isBatchMode && options == BuildOptions.None) EditorUtility.RevealInFinder(Output);
        }

        private static void Configure()
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            ProjectSetup.KeepWhatBuildsDrop();

            // 64-bit, which new phones and Google Play require. Settings made by hand are kept: package name, version, icon, signing.
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Android, ManagedStrippingLevel.Minimal);
            string id = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            if (string.IsNullOrEmpty(id) || id.Contains("DefaultCompany")) PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, PackageName);

            // Lying on its side, whichever way round, over the whole screen. The interface keeps clear of the cutout.
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToLandscapeLeft = PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.Android.renderOutsideSafeArea = true;
            PlayerSettings.Android.resizeableActivity = false;
            PlayerSettings.Android.predictiveBackSupport = false; // with it, the back button would not reach the game
            PlayerSettings.Android.optimizedFramePacing = true;

            // The glow needs colours brighter than white, in the cheapest format that has them.
            foreach (var tier in new[] { GraphicsTier.Tier1, GraphicsTier.Tier2, GraphicsTier.Tier3 })
            {
                var settings = EditorGraphicsSettings.GetTierSettings(NamedBuildTarget.Android, tier);
                settings.hdr = true;
                settings.hdrMode = CameraHDRMode.R11G11B10;
                EditorGraphicsSettings.SetTierSettings(NamedBuildTarget.Android, tier, settings);
            }
            UseOneInputBackend();
            AssetDatabase.SaveAssets();
        }

        /// <summary>Unity does not support both input backends at once on Android. The game works with either.</summary>
        private static void UseOneInputBackend()
        {
            const int newOnly = 1, both = 2;
            var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (assets.Length == 0) return;
            var settings = new SerializedObject(assets[0]);
            var handler = settings.FindProperty("activeInputHandler");
            if (handler == null || handler.intValue != both) return;
            handler.intValue = newOnly;
            settings.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[Orbital] Active Input Handling set to the Input System package: Android does not support both at once.");
        }

        /// <summary>The scenes of the build profile, or an empty one: the game builds itself in any scene. Null if the user cancels.</summary>
        private static string[] Scenes()
        {
            var listed = EditorBuildSettings.scenes.Where(s => s.enabled && File.Exists(s.path)).Select(s => s.path).ToArray();
            if (listed.Length > 0) return listed;
            if (!File.Exists(MainScene))
            {
                if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return null;
                Directory.CreateDirectory(Path.GetDirectoryName(MainScene));
                AssetDatabase.Refresh();
                EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single), MainScene);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(MainScene, true) };
            return new[] { MainScene };
        }

        private static void Fail(string message)
        {
            if (Application.isBatchMode) throw new BuildFailedException(message); // ends Unity with an error code
            Debug.LogError("[Orbital] " + message);
            EditorUtility.DisplayDialog("Android build", message, "OK");
        }
    }
}

using System.IO;
using Orbital.Core;
using Orbital.Simulation;
using UnityEditor;
using UnityEngine;

namespace Orbital.Editor
{
    /// <summary>Editor tooling: headless balance simulation, config asset creation, save reset.</summary>
    public static class BalanceSimMenu
    {
        /// <summary>
        /// Runs both scripted strategies headlessly and logs money, debris and runaway timing at
        /// 2, 5, 15 (and 30) minutes, followed by a pass/fail check of the balance targets.
        /// </summary>
        [MenuItem("Tools/Orbital/Run Balance Sim")]
        public static void RunBalanceSim()
        {
            var config = GameConfig.LoadOrCreateDefault();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var dirty = BalanceSimulator.Run(config, BalanceStrategy.IgnoreCleanup, BalanceSimulator.DefaultCheckpoints);
            var clean = BalanceSimulator.Run(config, BalanceStrategy.CleanupEarly, BalanceSimulator.DefaultCheckpoints);
            var edge = BalanceSimulator.Run(config, BalanceStrategy.RideTheEdge, BalanceSimulator.DefaultCheckpoints);
            sw.Stop();

            string report = BalanceSimulator.FormatReport(config, new[] { dirty, clean, edge });
            report += "\n" + BalanceTargets.Evaluate(dirty, clean, edge) + $"\n(simulated 3 x 30 min in {sw.ElapsedMilliseconds} ms)";
            Debug.Log(report);
        }

        [MenuItem("Tools/Orbital/Create GameConfig Asset")]
        public static void CreateConfigAsset()
        {
            const string dir = "Assets/Resources";
            const string path = dir + "/" + GameConfig.ResourcesPath + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<GameConfig>(path);
            if (existing != null)
            {
                Selection.activeObject = existing;
                Debug.Log("[Orbital] GameConfig asset already exists at " + path);
                return;
            }
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            var config = ScriptableObject.CreateInstance<GameConfig>();
            AssetDatabase.CreateAsset(config, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = config;
            Debug.Log("[Orbital] Created " + path + ". It now overrides the code defaults.");
        }

        [MenuItem("Tools/Orbital/Delete Save File")]
        public static void DeleteSave()
        {
            SaveSystem.Delete();
            Debug.Log("[Orbital] Deleted " + SaveSystem.DefaultPath);
        }

        [MenuItem("Tools/Orbital/Open Save Folder")]
        public static void OpenSaveFolder() => EditorUtility.RevealInFinder(SaveSystem.DefaultPath);
    }
}

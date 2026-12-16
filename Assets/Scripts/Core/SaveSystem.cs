using System;
using System.IO;
using UnityEngine;

namespace Orbital.Core
{
    /// <summary>
    /// JSON persistence via JsonUtility in Application.persistentDataPath.
    /// Writes go to a temp file first so a crash mid-write cannot corrupt the existing save.
    /// All IO is wrapped in try/catch: a failed save/load logs a warning and the game continues.
    /// </summary>
    public static class SaveSystem
    {
        public const string FileName = "orbital_save.json";

        public static string DefaultPath => Path.Combine(Application.persistentDataPath, FileName);

        public static string ToJson(GameState state) => JsonUtility.ToJson(state);

        public static GameState FromJson(string json) => JsonUtility.FromJson<GameState>(json);

        public static bool TrySave(GameState state, string path = null)
        {
            path = path ?? DefaultPath;
            string temp = path + ".tmp";
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(temp, ToJson(state));
                File.Copy(temp, path, true);
                File.Delete(temp);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Orbital] Save failed ({path}): {e.Message}");
                return false;
            }
        }

        /// <summary>Returns false (and a null state) if there is no save or it cannot be read/parsed.</summary>
        public static bool TryLoad(out GameState state, string path = null)
        {
            path = path ?? DefaultPath;
            state = null;
            try
            {
                if (!File.Exists(path)) return false;
                state = FromJson(File.ReadAllText(path));
                return state != null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Orbital] Load failed ({path}): {e.Message}. Starting a new game.");
                state = null;
                return false;
            }
        }

        public static void Delete(string path = null)
        {
            path = path ?? DefaultPath;
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Orbital] Could not delete save ({path}): {e.Message}");
            }
        }

        public static long NowUnixSeconds() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }
}

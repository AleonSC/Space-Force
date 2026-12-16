using Orbital.UI;
using Orbital.View;
using UnityEngine;

namespace Orbital.Core
{
    /// <summary>
    /// Builds the whole game at runtime after the first scene loads: camera, simulation, world views and UI.
    /// Works in any scene (including an empty one), so pressing Play needs no manual wiring.
    /// To opt a scene out, add a GameObject named "NoOrbitalBootstrap".
    /// </summary>
    public static class Bootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize()
        {
            if (GameObject.Find("NoOrbitalBootstrap") != null) return;
#if UNITY_2022_2_OR_NEWER
            if (Object.FindAnyObjectByType<GameController>() != null) return;
#else
            if (Object.FindObjectOfType<GameController>() != null) return;
#endif
            Application.targetFrameRate = 60;

            var config = GameConfig.LoadOrCreateDefault();

            var root = new GameObject("Orbital");
            var controller = root.AddComponent<GameController>();
            controller.Initialize(config);

            CameraRig.Create(config);

            var world = new GameObject("World");
            world.transform.SetParent(root.transform, false);
            OrbitRenderer.Create(world.transform, controller);
            for (int i = 0; i < config.shells.Length; i++)
                ShellView.Create(world.transform, controller, i);
            EffectsPool.Create(world.transform, controller);
            LaunchView.Create(world.transform, controller);

            UIController.Create(root.transform, controller);
        }
    }
}

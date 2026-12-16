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
            var fx = ParticleFx.Create(world.transform);
            var bodies = PhysicsBodies.Create(world.transform, fx);
            AsteroidField.Create(world.transform, fx);
            var shells = new ShellView[config.shells.Length];
            for (int i = 0; i < shells.Length; i++)
            {
                shells[i] = ShellView.Create(world.transform, controller, i);
                shells[i].SetEffects(bodies, fx);
            }
            var ringRadii = new float[shells.Length];
            var ringDrag = new float[shells.Length];
            for (int i = 0; i < shells.Length; i++) { ringRadii[i] = shells[i].Radius; ringDrag[i] = shells[i].DerelictDecay; }
            PhysicsBodies.SetDragProfile(ringRadii, ringDrag);
            var launches = LaunchView.Create(world.transform, controller, shells, bodies, fx);
            LaunchPreview.Create(world.transform, controller, launches);
            var collisions = CollisionView.Create(world.transform, controller, shells, bodies, fx);
            launches.SetCollisions(collisions);
            var beams = CleanupBeams.Create(world.transform, shells, fx, bodies, s => controller.Sim.Mods.cleanupRate[s]);
            VisualEventRouter.Create(world.transform, controller, shells, launches, collisions, beams, bodies, fx);

            UIController.Create(root.transform, controller);
        }
    }
}

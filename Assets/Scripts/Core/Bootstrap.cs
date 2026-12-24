using Orbital.UI;
using Orbital.View;
using UnityEngine;

namespace Orbital.Core
{
    /// <summary>
    /// Builds the whole game at runtime after the first scene loads: camera, simulation, 3D world views and UI.
    /// Works in any scene (including an empty one), so pressing Play needs no manual wiring.
    /// To opt a scene out, add a GameObject named "NoOrbitalBootstrap".
    /// </summary>
    public static class Bootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize()
        {
            if (GameObject.Find("NoOrbitalBootstrap") != null) return;
            if (Object.FindAnyObjectByType<GameController>() != null) return;
            Application.targetFrameRate = 60;
            ScreenLayout.Init();
            RenderScaler.Create();
            Build(GameConfig.LoadOrCreateDefault());
        }

        /// <summary>
        /// Starts over: deletes the save, tears down the current game (controller, world views, UI) and builds a
        /// fresh one. The camera and event system are reused.
        /// </summary>
        public static void NewGame(GameController current)
        {
            var config = current.Config;
            SaveSystem.Delete();
            var old = current.gameObject;
            old.SetActive(false); // stops its updates (and autosave) this frame; destroyed at frame end
            Object.Destroy(old);
            Build(config);
        }

        private static void Build(GameConfig config)
        {
            var root = new GameObject("Orbital");
            var controller = root.AddComponent<GameController>();
            controller.Initialize(config);

            var camera = OrbitCamera.Create(config);

            var world = new GameObject("World");
            world.transform.SetParent(root.transform, false);
            var sky = SpaceBackdrop.Create(world.transform, camera);
            MoonView.Create(world.transform, controller, camera);
            var earth = EarthView.Create(world.transform, controller, camera);
            GroundLaserView.Create(world.transform, controller, camera);
            var fx = EffectsView.Create(world.transform, controller, camera);
            var objects = ObjectsView.Create(world.transform, controller, camera, fx);
            fx.Debris = DebrisCloudView.Create(world.transform, controller, camera);
            fx.SweepCam = SweepCam.Create(world.transform, controller, camera, sky, earth, objects, fx.Debris);
            var asteroids = AsteroidView.Create(world.transform, controller, camera);
            RecoveryPreview.Create(world.transform, controller, camera, asteroids);
            LaunchPreview.Create(world.transform, controller, camera);
            MoonFlightView.Create(world.transform, controller, camera);
            LaunchCam.Create(world.transform, controller, camera);
            OrbitTracks.Create(world.transform, controller, camera);
            TrailsView.Create(world.transform, controller, camera);
            GameAudio.Create(world.transform, controller, camera.Camera);
            MusicPlayer.Create();

            UIController.Create(root.transform, controller, camera, fx.SweepCam);
        }
    }
}

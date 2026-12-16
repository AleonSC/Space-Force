using Orbital.Core;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Draws Earth and the three orbit rings. Ring colour follows shell risk (green to yellow to red);
    /// runaway rings pulse. Read-only view of the simulation.
    /// </summary>
    public sealed class OrbitRenderer : MonoBehaviour
    {
        private const int RingSegments = 128;
        /// <summary>Rings are a faint HUD guide drawn beneath everything else in the world.</summary>
        public const int RingSortingOrder = -100;
        private const float RingAlpha = 0.14f, SelectedRingAlpha = 0.3f;
        public const float EarthRadius = OrbitalMechanics.EarthRadius;

        private GameController _controller;
        private LineRenderer[] _rings;
        private Transform _earth;

        public static OrbitRenderer Create(Transform parent, GameController controller)
        {
            var go = new GameObject("OrbitRenderer");
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<OrbitRenderer>();
            view.Build(controller);
            return view;
        }

        private void Build(GameController controller)
        {
            _controller = controller;

            // Atmosphere glow behind Earth.
            var glow = NewSprite("Atmosphere", ProceduralSprites.Glow, new Color(0.35f, 0.6f, 1f, 0.55f), -2);
            glow.transform.localScale = Vector3.one * EarthRadius * 2.9f;

            var earth = NewSprite("Earth", ProceduralSprites.Earth, Color.white, 0);
            earth.transform.localScale = Vector3.one * EarthRadius * 2f;
            _earth = earth.transform;

            var shells = controller.Config.shells;
            _rings = new LineRenderer[shells.Length];
            for (int i = 0; i < shells.Length; i++)
            {
                var ringGo = new GameObject("Ring " + shells[i].name);
                ringGo.transform.SetParent(transform, false);
                var lr = ringGo.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.loop = true;
                lr.positionCount = RingSegments;
                lr.widthMultiplier = 0.025f;
                lr.sharedMaterial = ProceduralSprites.SpriteMaterial;
                lr.sortingOrder = RingSortingOrder;
                lr.numCapVertices = 0;
                float r = shells[i].ringRadius;
                for (int p = 0; p < RingSegments; p++)
                {
                    float a = p * Mathf.PI * 2f / RingSegments;
                    lr.SetPosition(p, new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0));
                }
                _rings[i] = lr;
            }
        }

        private SpriteRenderer NewSprite(string name, Sprite sprite, Color color, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.color = color;
            sr.sortingOrder = order;
            return sr;
        }

        private void Update()
        {
            var sim = _controller.Sim;
            float time = Time.unscaledTime;
            _earth.localRotation = Quaternion.Euler(0, 0, -time * 2f);

            for (int i = 0; i < _rings.Length; i++)
            {
                double risk = sim.GetRisk(i);
                Color c = ViewColors.Risk(risk, sim.Config.runawayRiskThreshold);
                float width = 0.025f;
                if (sim.State.shells[i].runaway)
                {
                    float pulse = 0.5f + 0.5f * Mathf.Sin(time * 6f);
                    width = Mathf.Lerp(0.03f, 0.07f, pulse);
                    c.a = Mathf.Lerp(0.2f, 0.45f, pulse); // still pulses red, but stays see-through
                }
                else
                {
                    c.a = i == sim.State.selectedShell ? SelectedRingAlpha : RingAlpha;
                    if (i == sim.State.selectedShell) width = 0.035f;
                }
                _rings[i].startColor = c;
                _rings[i].endColor = c;
                _rings[i].widthMultiplier = width;
            }
        }
    }
}

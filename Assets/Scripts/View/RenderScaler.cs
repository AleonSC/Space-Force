using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Phones only: draws with at most as many pixels as the game needs, and with fewer still while the phone cannot keep
    /// up. A step that does not make it clearly faster is taken back, because then something else is slow. The step that
    /// was found is remembered for the next start.
    /// </summary>
    public sealed class RenderScaler : MonoBehaviour
    {
        /// <summary>Pixels along the short side of the screen.</summary>
        private static readonly int[] Steps = { 1080, 900, 720 };
        private const string StepPref = "Orbital.RenderStep";
        /// <summary>Frames per second below which it is worth drawing less.</summary>
        private const float TooSlow = 48f;
        /// <summary>Seconds to wait after a start or a step (loading, a new picture size), and to measure for.</summary>
        private const float Settle = 6f, Measure = 5f;
        /// <summary>How much faster a step has to make it.</summary>
        private const float WorthIt = 1.1f;

        private int _step, _frames;
        private Vector2Int _native;
        private float _wait = Settle * 2f, _time, _before;
        private bool _done;

        /// <summary>Does nothing on computers and in the editor.</summary>
        public static void Create()
        {
            if (!Application.isMobilePlatform) return;
            var go = new GameObject("RenderScaler");
            DontDestroyOnLoad(go);
            var scaler = go.AddComponent<RenderScaler>();
            scaler._step = Mathf.Clamp(PlayerPrefs.GetInt(StepPref, 0), 0, Steps.Length - 1);
            scaler.Apply();
        }

        /// <summary>The whole screen, lying on its side.</summary>
        private static Vector2Int Native()
        {
            int w = Display.main.systemWidth, h = Display.main.systemHeight;
            if (w <= 0 || h <= 0) { w = Screen.width; h = Screen.height; }
            return new Vector2Int(Mathf.Max(w, h), Mathf.Min(w, h));
        }

        private void Apply()
        {
            _native = Native();
            int height = Mathf.Min(_native.y, Steps[_step]), width = Mathf.RoundToInt((float)_native.x * height / _native.y);
            if (width != Screen.width || height != Screen.height) Screen.SetResolution(width, height, FullScreenMode.FullScreenWindow);
            _wait = Mathf.Max(_wait, Settle);
            _time = _frames = 0;
        }

        private void Update()
        {
            if (Native() != _native) { Apply(); return; } // folded open or shut
            if (_done) return;
            float dt = Time.unscaledDeltaTime;
            if (dt > 0.5f) { _wait = Settle; _time = _frames = 0; return; } // loading, or back from the background
            if ((_wait -= dt) > 0f) return;
            _time += dt;
            _frames++;
            if (_time < Measure) return;
            float fps = _frames / _time;
            _time = _frames = 0;
            if (_before > 0f && fps < _before * WorthIt)
            {
                Go(_step - 1);
                _done = true;
            }
            else if (fps < TooSlow && _step < Steps.Length - 1 && _native.y > Steps[_step + 1])
            {
                _before = fps;
                Go(_step + 1);
            }
            else _before = 0f;
        }

        private void Go(int step)
        {
            _step = step;
            PlayerPrefs.SetInt(StepPref, step);
            Apply();
        }
    }
}

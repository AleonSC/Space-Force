using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// The camera's finishing touches: bloom, sun flare, filmic tone mapping, vignette and grain. It also publishes a
    /// blurred copy of the scene for the interface's glass panels, softens the view while the game is paused and
    /// carries the red alarm tint. Uses the built-in render pipeline's image-effect hook. A second camera (the sweep
    /// window's) gets the bloom, tone mapping and vignette only.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class PostFx : MonoBehaviour
    {
        private const int MaxLevels = 7, GlassLevel = 3;
        private const float FadeInTime = 1.4f;

        private static readonly int BlurTex = Shader.PropertyToID("_OrbitalBlurTex");
        private static readonly int LowerTex = Shader.PropertyToID("_LowerTex"), BloomTex = Shader.PropertyToID("_BloomTex");
        private static readonly int Fade = Shader.PropertyToID("_Fade"), Defocus = Shader.PropertyToID("_Defocus"), Fringe = Shader.PropertyToID("_Fringe");
        private static readonly int Sun = Shader.PropertyToID("_Sun"), Centre = Shader.PropertyToID("_Centre"), Alarm = Shader.PropertyToID("_Alarm");

        private Camera _camera;
        private Material _material;
        private RenderTexture _glass;
        private readonly RenderTexture[] _down = new RenderTexture[MaxLevels];
        private float _fade, _defocus;
        private bool _main;

        public static PostFx Current { get; private set; }

        /// <summary>Softens the whole view (0..1), eased: the scene behind a menu.</summary>
        public float DefocusTarget { get; set; }
        /// <summary>Colour fringing at the edges on top of the normal trace, for impacts (0..1).</summary>
        public float Kick { get; set; }
        /// <summary>Tint around the edges of the view; alpha is the strength.</summary>
        public Color AlarmTint { get; set; }
        /// <summary>Middle of the view between the panels, in viewport coordinates.</summary>
        public Vector2 ViewCentre { get; set; } = new Vector2(0.5f, 0.5f);

        public static PostFx Attach(Camera camera)
        {
            var fx = camera.GetComponent<PostFx>();
            if (fx == null) fx = camera.gameObject.AddComponent<PostFx>();
            fx._camera = camera;
            fx._main = true;
            fx._fade = 0f;
            fx.DefocusTarget = fx._defocus = 0f;
            fx.AlarmTint = Color.clear;
            Current = fx;
            if (fx._glass == null) Shader.SetGlobalTexture(BlurTex, Texture2D.blackTexture);
            return fx;
        }

        /// <summary>For a camera that draws a picture inside the interface.</summary>
        public static PostFx AttachToPicture(Camera camera)
        {
            var fx = camera.gameObject.AddComponent<PostFx>();
            fx._camera = camera;
            fx._fade = 1f;
            return fx;
        }

        private Material Mat
        {
            get
            {
                if (_material != null) return _material;
                _material = new Material(WorldSpace.GetShader("PostFx"));
                _material.SetFloat("_Scatter", 0.66f);
                _material.SetFloat("_Bloom", 0.16f);
                _material.SetFloat("_Exposure", 1.0f);
                _material.SetFloat("_Vignette", 0.42f);
                _material.SetFloat("_Grain", 0.014f);
                return _material;
            }
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            _fade = Mathf.MoveTowards(_fade, 1f, Mathf.Min(dt, 0.05f) / FadeInTime); // a slow first frame does not skip it
            _defocus = Mathf.Lerp(_defocus, DefocusTarget, 1f - Mathf.Exp(-dt * 9f));
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            var mat = Mat;
            mat.SetFloat(Fade, _fade * _fade * (3f - 2f * _fade));
            mat.SetFloat(Defocus, _defocus);
            mat.SetFloat(Fringe, 0.0022f + 0.05f * Kick * Kick);
            mat.SetVector(Sun, SunOnScreen());
            mat.SetVector(Centre, ViewCentre);
            mat.SetVector(Alarm, AlarmTint);

            var format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.DefaultHDR) ? RenderTextureFormat.DefaultHDR : RenderTextureFormat.Default;
            int w = Mathf.Max(2, source.width / 2), h = Mathf.Max(2, source.height / 2), levels = 0;
            var from = source;
            while (levels < MaxLevels && h >= 8)
            {
                var rt = _down[levels] = RenderTexture.GetTemporary(w, h, 0, format);
                rt.filterMode = FilterMode.Bilinear;
                rt.wrapMode = TextureWrapMode.Clamp;
                Graphics.Blit(from, rt, mat, levels == 0 ? 0 : 1);
                from = rt;
                levels++;
                w = Mathf.Max(2, w / 2);
                h = Mathf.Max(2, h / 2);
            }

            // Back up the chain: each level mixes in the wider blur below it.
            var up = levels > 0 ? _down[levels - 1] : source;
            for (int i = levels - 2; i >= 0; i--)
            {
                var rt = RenderTexture.GetTemporary(_down[i].width, _down[i].height, 0, format);
                rt.filterMode = FilterMode.Bilinear;
                rt.wrapMode = TextureWrapMode.Clamp;
                mat.SetTexture(LowerTex, up);
                Graphics.Blit(_down[i], rt, mat, 2);
                RenderTexture.ReleaseTemporary(up);
                RenderTexture.ReleaseTemporary(_down[i]);
                up = rt;
                if (_main && i == GlassLevel) PublishGlass(up, mat);
            }

            mat.SetTexture(BloomTex, up);
            Graphics.Blit(source, destination, mat, 3);
            if (up != source) RenderTexture.ReleaseTemporary(up);
        }

        private void PublishGlass(RenderTexture blurred, Material mat)
        {
            if (_glass == null || _glass.width != blurred.width || _glass.height != blurred.height)
            {
                ReleaseGlass();
                _glass = new RenderTexture(blurred.width, blurred.height, 0, RenderTextureFormat.Default)
                {
                    name = "OrbitalGlass", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
                };
                Shader.SetGlobalTexture(BlurTex, _glass);
            }
            Graphics.Blit(blurred, _glass, mat, 4);
        }

        /// <summary>Viewport position of the sun, how much of it is visible (not behind the Earth or far off screen), aspect.</summary>
        private Vector4 SunOnScreen()
        {
            Vector3 eye = transform.position, dir = SpaceBackdrop.SunDirection;
            Vector3 v = _camera.WorldToViewportPoint(eye + dir * 100f);
            float visible = v.z > 0f ? 1f : 0f;
            float along = Vector3.Dot(eye, dir);
            if (along < 0f)
            {
                float miss = Mathf.Sqrt(Mathf.Max(0f, eye.sqrMagnitude - along * along)); // how far from the Earth's centre its light passes
                visible *= Mathf.InverseLerp(0.995f, 1.04f, miss);
            }
            float off = Mathf.Max(Mathf.Abs(v.x - 0.5f), Mathf.Abs(v.y - 0.5f));
            visible *= Mathf.InverseLerp(0.75f, 0.5f, off);
            return new Vector4(v.x, v.y, visible, _camera.aspect);
        }

        private void ReleaseGlass()
        {
            if (_glass == null) return;
            _glass.Release();
            Destroy(_glass);
            _glass = null;
        }

        private void OnDestroy()
        {
            ReleaseGlass();
            if (_material != null) Destroy(_material);
            if (Current != this) return;
            Current = null;
            Shader.SetGlobalTexture(BlurTex, Texture2D.blackTexture);
        }
    }
}

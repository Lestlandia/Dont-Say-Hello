using UnityEngine;

namespace DontSayHello
{
    /// Full-screen glitch (tearing, colour split, grain, vignette; static is off by default) that ramps up as sanity drops.
    /// Each effect has its own strength slider (1 = the old full strength). Burst() adds a short spike from code.
    /// Put it next to PS1Camera on the player camera; it drives the PS1 presentation material.
    [RequireComponent(typeof(PS1Camera))]
    public class SanityGlitch : MonoBehaviour
    {
        [Tooltip("Sanity to read. Leave empty to find one in the scene.")]
        public Sanity sanity;
        [Tooltip("Sanity (0-100) where the glitch starts to appear.")]
        [Range(0f, 100f)] public float startSanity = 40f;
        [Tooltip("Sanity (0-100) where the glitch reaches full strength.")]
        [Range(0f, 100f)] public float fullSanity = 0f;
        [Tooltip("Shape of the ramp. >1 = stays subtle longer, then hits hard.")]
        [Range(0.3f, 4f)] public float curve = 1.8f;
        [Tooltip("How fast the effect follows sanity changes.")]
        public float smoothing = 3f;
        [Tooltip("Debug: force a glitch amount (-1 = off).")]
        [Range(-1f, 1f)] public float debugOverride = -1f;

        [Header("Effect strength (1 = old full strength)")]
        [Range(0f, 2f)] public float tearing = 0.5f;
        [Range(0f, 2f)] public float colourSplit = 0.5f;
        [Tooltip("Barely visible in monochrome.")]
        [Range(0f, 2f)] public float colourDrain = 0.5f;
        [Range(0f, 2f)] public float grain = 0.5f;
        [Tooltip("Rolling noise band + static flashes. 0 = off.")]
        [Range(0f, 2f)] public float staticNoise = 0f;
        [Range(0f, 2f)] public float vignette = 0.5f;

        public float Amount { get; private set; }
        float burstAmount, burstTimer;

        /// Short glitch spike (e.g. a scare). Uses the same effects (tearing etc.), so no static unless enabled.
        public void Burst(float seconds = 0.4f, float strength = 0.8f) { burstTimer = Mathf.Max(burstTimer, seconds); burstAmount = Mathf.Max(burstAmount, strength); }

        PS1Camera ps1;
        static readonly int ID_Glitch = Shader.PropertyToID("_Glitch");

        void Awake()
        {
            ps1 = GetComponent<PS1Camera>();
            if (sanity == null) sanity = FindAnyObjectByType<Sanity>();
        }

        void Update()
        {
            float target = 0f;
            if (debugOverride >= 0f) target = debugOverride;
            else if (sanity != null)
            {
                float t = Mathf.InverseLerp(startSanity, fullSanity, sanity.Value);
                target = Mathf.Pow(Mathf.Clamp01(t), curve);
            }
            Amount = Mathf.MoveTowards(Amount, target, smoothing * Time.deltaTime);
            if (burstTimer > 0f) burstTimer -= Time.deltaTime; else burstAmount = 0f;
            var m = ps1 != null ? ps1.PresentMaterial : null;
            if (m == null) return;
            m.SetFloat(ID_Glitch, Mathf.Max(Amount, burstAmount));
            m.SetFloat("_GlitchTear", tearing);
            m.SetFloat("_GlitchSplit", colourSplit);
            m.SetFloat("_GlitchDrain", colourDrain);
            m.SetFloat("_GlitchGrain", grain);
            m.SetFloat("_GlitchStatic", staticNoise);
            m.SetFloat("_GlitchVignette", vignette);
        }

        void OnDisable()
        {
            if (ps1 != null && ps1.PresentMaterial != null) ps1.PresentMaterial.SetFloat(ID_Glitch, 0f);
        }
    }
}

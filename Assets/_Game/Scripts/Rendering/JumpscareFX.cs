using UnityEngine;

namespace DontSayHello
{
    /// The jumpscare screen hit that goes with every stinger: about a second of extreme glitch (block displacement,
    /// tearing, ghosting, scanlines, shake) while the bright parts of the monochrome image turn RED, then it fades back.
    /// The stalker silhouette stays clean black. Triggered by StalkerAI.PlayStinger (no stinger = no effect),
    /// or the console command 'jumpscare'. Added to the main camera automatically if missing.
    [RequireComponent(typeof(PS1Camera))]
    public class JumpscareFX : MonoBehaviour
    {
        [Tooltip("Seconds until it has faded back to normal.")]
        public float duration = 1.0f;
        [Tooltip("Part of the duration at full strength before fading.")]
        [Range(0f, 1f)] public float hold = 0.2f;
        [Header("Strength")]
        [Range(0f, 2f)] public float glitch = 1f;
        [Tooltip("Blocks of the image jumping sideways.")]
        [Range(0f, 2f)] public float blocks = 1f;
        [Tooltip("How red the bright parts get (red is the only colour in the game).")]
        [Range(0f, 1f)] public float red = 1f;
        [Range(0f, 2f)] public float shake = 1f;
        [Tooltip("Dark scanlines over the image.")]
        [Range(0f, 1f)] public float scanlines = 0.5f;
        [Tooltip("Debug: hold the effect at this strength (-1 = off).")]
        [Range(-1f, 1f)] public float debugOverride = -1f;

        public float Current { get; private set; }

        float startTime = -99f, intensity;
        PS1Camera ps1;
        static readonly int ID_Jump = Shader.PropertyToID("_Jump"), ID_JumpRed = Shader.PropertyToID("_JumpRed"),
            ID_JumpBlocks = Shader.PropertyToID("_JumpBlocks"), ID_JumpShake = Shader.PropertyToID("_JumpShake"),
            ID_JumpGlitch = Shader.PropertyToID("_JumpGlitch"), ID_JumpScan = Shader.PropertyToID("_JumpScan");

        /// Fire the effect on the main camera.
        public static void Trigger(float intensity = 1f)
        {
            var cam = Camera.main;
            if (cam == null || cam.GetComponent<PS1Camera>() == null) return;
            var fx = cam.GetComponent<JumpscareFX>();
            if (fx == null) fx = cam.gameObject.AddComponent<JumpscareFX>();
            fx.Play(intensity);
        }

        public void Play(float strength = 1f)
        {
            intensity = Mathf.Max(Current, Mathf.Clamp01(strength));
            startTime = Time.unscaledTime;
        }

        void Awake() => ps1 = GetComponent<PS1Camera>();

        void LateUpdate()
        {
            float t = (Time.unscaledTime - startTime) / Mathf.Max(0.05f, duration);
            float k = t < hold ? 1f : 1f - Mathf.InverseLerp(hold, 1f, t);
            Current = t >= 1f ? 0f : intensity * k * k;
            if (debugOverride >= 0f) Current = debugOverride;
            var m = ps1 != null ? ps1.PresentMaterial : null;
            if (m == null) return;
            m.SetFloat(ID_Jump, Current);
            m.SetFloat(ID_JumpRed, red);
            m.SetFloat(ID_JumpBlocks, blocks);
            m.SetFloat(ID_JumpShake, shake);
            m.SetFloat(ID_JumpGlitch, glitch);
            m.SetFloat(ID_JumpScan, scanlines);
        }

        void OnDisable() { if (ps1 != null && ps1.PresentMaterial != null) ps1.PresentMaterial.SetFloat(ID_Jump, 0f); }
    }
}

using UnityEngine;

namespace DontSayHello
{
    /// Makes a street lamp's light visible: an additive light pool on the ground under it and a glow billboard at the head.
    /// (The PS1 shader lights per vertex, so big faces like the sidewalk boxes barely show the lamp's point light.)
    /// Both follow the lamp's Light: intensity flicker and death from LampCamp dim/hide them.
    /// Added automatically at scene start to every lamp (a point light under an object named "...Lamp..." or next to a LightZone).
    /// Sprites: Resources/Lamp/lamp_pool and Resources/Lamp/lamp_glow if present, otherwise a generated placeholder.
    /// Performance: lamps have no per-frame script of their own. LampManager (created automatically) only updates the
    /// lamps near the camera: pool + glow within Visual Radius, the real Light only within Light Radius (fog hides the rest).
    public class LampVisuals : MonoBehaviour
    {
        [Tooltip("The lamp's light. Empty = first Light in children.")]
        public Light lampLight;

        [Header("Light pool on the ground")]
        public bool pool = true;
        [Tooltip("Radius of the pool in metres.")]
        public float poolRadius = 4f;
        [Tooltip("Brightness of the pool.")]
        [Range(0f, 2f)] public float poolStrength = 0.45f;
        [Tooltip("Squash along the lamp arm (1 = circle).")]
        [Range(0.5f, 1.5f)] public float poolStretch = 1f;

        [Header("Glow at the lamp head")]
        public bool glow = true;
        [Tooltip("Glow size in metres.")]
        public float glowSize = 1.4f;
        [Range(0f, 2f)] public float glowStrength = 0.9f;
        [Tooltip("How much the fog hides the glow (lower = it shines through the fog from further away).")]
        [Range(0f, 1f)] public float glowFog = 0.55f;

        static Material poolMat, glowMat;
        static Mesh quad;
        static readonly int ColorId = Shader.PropertyToID("_BaseColor");

        Transform poolT, glowT;
        MeshRenderer poolR, glowR;
        static MaterialPropertyBlock mpb;
        float baseIntensity = 1f;
        float lastK = -1f;
        internal int index;          // registration order (low quality keeps every other light)
        internal bool near;          // managed by LampManager
        internal int stamp;
        public Light Light => lampLight;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
            AttachAll();
        }
        static void OnSceneLoaded(UnityEngine.SceneManagement.Scene s, UnityEngine.SceneManagement.LoadSceneMode m) => AttachAll();

        /// Gives every street lamp its visuals; call again after lamps are created at runtime (generated town).
        public static void AttachAll()
        {
            foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Include))
            {
                if (l.type != LightType.Point) continue;
                var root = l.transform.parent;
                if (root == null) continue;
                bool isLamp = root.name.Contains("Lamp") || root.GetComponentInChildren<LightZone>(true) != null;
                if (!isLamp || root.GetComponent<LampVisuals>() != null) continue;
                root.gameObject.AddComponent<LampVisuals>().lampLight = l;
            }
        }

        void Start()
        {
            if (lampLight == null) lampLight = GetComponentInChildren<Light>(true);
            if (lampLight == null) { enabled = false; return; }
            baseIntensity = Mathf.Max(lampLight.intensity, 0.0001f);
            if (mpb == null) mpb = new MaterialPropertyBlock();
            EnsureShared();
            if (glowMat != null) glowMat.SetFloat("_FogInfluence", glowFog);

            Vector3 lp = lampLight.transform.position;
            if (pool && GroundBelow(lp, out var groundY))
            {
                poolT = MakeQuad("Light Pool", poolMat, out poolR);
                poolT.position = new Vector3(lp.x, groundY + 0.02f, lp.z);
                // always flat on the ground (cars and other props never tilt or lift it), long axis along the lamp arm
                Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
                if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
                poolT.rotation = Quaternion.LookRotation(Vector3.down, fwd);
                poolT.localScale = new Vector3(poolRadius * 2f, poolRadius * 2f * poolStretch, 1f);
            }
            if (glow)
            {
                glowT = MakeQuad("Lamp Glow", glowMat, out glowR);
                glowT.position = lp + Vector3.up * 0.1f;
                glowT.localScale = Vector3.one * glowSize;
            }
            Apply(1f);
            LampManager.Register(this);
        }

        void OnDestroy() => LampManager.Unregister(this);

        static readonly RaycastHit[] hits = new RaycastHit[16];

        /// Height of the walkable ground under p: the highest near-flat hit that is not a prop (parked cars, benches...
        /// live in the generated "props_" meshes) and not part of a lamp or other dynamic object.
        static bool GroundBelow(Vector3 p, out float y)
        {
            y = 0f; bool found = false;
            int n = Physics.RaycastNonAlloc(p, Vector3.down, hits, 20f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var h = hits[i];
                if (h.normal.y < 0.9f || h.rigidbody != null) continue;
                if (h.collider.name.StartsWith("props_")) continue;
                if (!found || h.point.y > y) { y = h.point.y; found = true; }
            }
            return found;
        }

        Transform MakeQuad(string name, Material mat, out MeshRenderer r)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, true);
            go.GetComponent<MeshFilter>().sharedMesh = quad;
            r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return go.transform;
        }

        /// Called by LampManager every frame while the lamp is near the camera.
        internal void Tick(Vector3 camPos)
        {
            if (lampLight == null) return;
            // LampCamp flickers the intensity and sets it to 0 when the lamp dies
            float k = lampLight.gameObject.activeInHierarchy ? Mathf.Clamp01(lampLight.intensity / baseIntensity) : 0f;
            if (!Mathf.Approximately(k, lastK)) Apply(k);
            if (glowT != null && k > 0f)
            {
                var toGlow = glowT.position - camPos;   // straight under the lamp this is parallel to up: use another up vector then
                if (toGlow.sqrMagnitude > 1e-6f) glowT.rotation = Quaternion.LookRotation(toGlow, Mathf.Abs(toGlow.normalized.y) > 0.99f ? Vector3.forward : Vector3.up);
            }
        }

        /// Near: visuals follow the light again. Far: pool and glow hidden.
        internal void SetNear(bool on)
        {
            near = on;
            if (on) { lastK = -1f; return; }
            if (poolR != null) poolR.enabled = false;
            if (glowR != null) glowR.enabled = false;
        }

        void Apply(float k)
        {
            lastK = k;
            Color c = lampLight.color;
            if (poolR != null)
            {
                poolR.enabled = k > 0.001f;
                mpb.SetColor(ColorId, new Color(c.r, c.g, c.b, poolStrength * k));
                poolR.SetPropertyBlock(mpb);
            }
            if (glowR != null)
            {
                glowR.enabled = k > 0.001f;
                mpb.SetColor(ColorId, new Color(c.r, c.g, c.b, glowStrength * k));
                glowR.SetPropertyBlock(mpb);
            }
        }

        /// Copies of the lamp glow / light pool materials and the shared quad, for other light sprites (car headlights).
        public static Material NewGlowMaterial() { EnsureShared(); return glowMat != null ? new Material(glowMat) { name = "Glow copy (runtime)" } : null; }
        public static Material NewPoolMaterial() { EnsureShared(); return poolMat != null ? new Material(poolMat) { name = "Pool copy (runtime)" } : null; }
        public static Mesh SharedQuad { get { EnsureShared(); return quad; } }

        static void EnsureShared()
        {
            if (quad == null)
            {
                quad = new Mesh { name = "LampQuad" };
                quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0) };
                quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
                quad.triangles = new[] { 0, 2, 1, 2, 3, 1 };
                quad.RecalculateBounds();
            }
            if (poolMat != null && glowMat != null) return;
            var sh = Resources.Load<Shader>("PS1Additive");
            if (sh == null) sh = Shader.Find("DontSayHello/PS1 Additive");
            if (sh == null) { Debug.LogWarning("LampVisuals: PS1Additive shader missing"); return; }
            poolMat = new Material(sh) { name = "Lamp Pool (runtime)" };
            poolMat.SetTexture("_BaseMap", Resources.Load<Texture2D>("Lamp/lamp_pool") ?? Placeholder(64, 1.4f));
            poolMat.SetFloat("_FogInfluence", 1f);
            glowMat = new Material(sh) { name = "Lamp Glow (runtime)" };
            glowMat.SetTexture("_BaseMap", Resources.Load<Texture2D>("Lamp/lamp_glow") ?? Placeholder(32, 2.2f));
        }

        /// Plain soft white circle until the real sprites are approved.
        static Texture2D Placeholder(int n, float power)
        {
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "LampPlaceholder" };
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float r = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / (n * 0.5f);
                    byte v = (byte)(255f * Mathf.Pow(Mathf.Clamp01(1f - r), power));
                    px[y * n + x] = new Color32(255, 255, 255, v);
                }
            t.SetPixels32(px); t.Apply(false, true);
            return t;
        }
    }
}

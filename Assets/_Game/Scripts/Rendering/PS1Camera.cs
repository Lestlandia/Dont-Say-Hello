using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace DontSayHello
{
    /// Put this on the player's world Camera.
    /// Renders the camera into a low-res, point-filtered RenderTexture and shows it full-screen
    /// (it creates its own display camera + full-screen RawImage at runtime, nothing to set up by hand).
    /// Also sets the global values the "DontSayHello/PS1 Lit" shader uses: vertex snapping, fog, ambient.
    /// The console command "ps1" toggles the PS1 look (full-res, no snapping/affine warping) for debugging.
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public class PS1Camera : MonoBehaviour
    {
        [Header("PS1")]
        [Tooltip("Internal render resolution. Y is the vertical pixel count (PS1: 240). X is only used as a 4:3 reference; " +
                 "the actual width follows the window's aspect ratio so the image is never stretched.")]
        public Vector2Int resolution = new Vector2Int(320, 240);
        [Tooltip("Start with the PS1 look on. Console command: ps1")]
        public bool ps1Enabled = true;
        [Tooltip("Vertex snap grid as a fraction of the render resolution. Lower = chunkier wobble, higher = finer.")]
        [Range(0.1f, 2f)] public float snapScale = 1f;
        [Tooltip("Global vertex-snap (wobble) strength. Multiplies each material's 'Vertex Snap' value. 0 = off.")]
        [Range(0f, 1f)] public float snapStrength = 0.6f;
        [Tooltip("Global affine texture-warp strength. Multiplies each material's 'Affine Warp' value. 0 = perspective-correct.")]
        [Range(0f, 1f)] public float affineStrength = 0.4f;

        [Header("Fog / ambient (used by the PS1 Lit shader)")]
        [Tooltip("Sky / camera background colour (pure black by default). Use Solid Color, no skybox.")]
        public Color skyColor = Color.black;
        [Tooltip("Fog colour that distant geometry fades into. Default: dense whitish night fog. " +
                 "Darken it if far buildings look too bright against the black sky.")]
        public Color fogColor = new Color(0.784f, 0.8f, 0.816f); // #C8CCD0 pale grey-white
        [Tooltip("Distance (m) that stays clear before the fog starts to build up.")]
        public float fogStart = 12f;
        [Tooltip("How thick the fog is. The readout below shows the distances. 0.03 = street readable to ~30 m, near-white ~70 m, gone at ~85 m.")]
        [Range(0.005f, 0.15f)] public float fogDensity = 0.03f;
        [Tooltip("Multiplies the density (GameQuality sets it a bit higher on Low).")]
        public float fogDensityScale = 1f;
        [Tooltip("Height of the white fog band on the sky (0-1 of straight up). Above it the sky fades to Sky Colour; fogged objects take the same colour, so nothing sticks out of the fog.")]
        [Range(0.05f, 1f)] public float horizonBand = 0.35f;
        [Tooltip("Put the camera's far clip where the fog is ~99%, so the end of the view distance is never visible.")]
        public bool autoFarClip = true;
        [SerializeField, HideInInspector] int fogVersion;
        [Tooltip("Flat ambient light added to every PS1 Lit surface.")]
        public Color ambient = new Color(0.17f, 0.14f, 0.12f);

        [Header("Monochrome")]
        [Tooltip("Show the whole game in greyscale.")]
        public bool monochrome = true;
        [Tooltip("Greyscale levels: input brightness that becomes pure black (keep 0 so the black sky stays black).")]
        [Range(0f, 0.5f)] public float blackPoint = 0f;
        [Tooltip("Greyscale levels: input brightness that becomes pure white. Lower = brighter, harsher image.")]
        [Range(0.5f, 1f)] public float whitePoint = 1f;
        [Tooltip("Greyscale gamma. >1 = darker mids (moodier), <1 = brighter mids.")]
        [Range(0.4f, 2.5f)] public float gamma = 1.1f;

        [Header("Presentation")]
        [Tooltip("Optional. Leave empty to use Resources/PS1Present.shader.")]
        public Shader presentShader;

        public static PS1Camera Instance { get; private set; }
        /// Material on the full-screen image. SanityGlitch writes _Glitch into it.
        public Material PresentMaterial { get; private set; }
        public RenderTexture Target => rt;

        Camera worldCamera;
        Camera displayCamera;
        RawImage output;
        RenderTexture rt;

        static readonly int ID_Enabled = Shader.PropertyToID("_PS1Enabled");
        static readonly int ID_SnapRes = Shader.PropertyToID("_PS1SnapRes");
        static readonly int ID_SnapStrength = Shader.PropertyToID("_PS1SnapStrength");
        static readonly int ID_AffineStrength = Shader.PropertyToID("_PS1AffineStrength");
        static readonly int ID_FogColor = Shader.PropertyToID("_PS1FogColor");
        static readonly int ID_FogParams = Shader.PropertyToID("_PS1FogParams");
        static readonly int ID_SkyColor = Shader.PropertyToID("_PS1SkyColor");

        /// Effective fog density (with the quality scale).
        public float Density => Mathf.Max(1e-4f, fogDensity * fogDensityScale);
        /// Distance (m) where the fog reaches `amount` (0-1).
        public float FogDistance(float amount) => fogStart + Mathf.Sqrt(-Mathf.Log(1f - Mathf.Clamp(amount, 0f, 0.9999f))) / Density;
        /// Far clip: fog ~99%.
        public float FarDistance => FogDistance(0.99f) + 2f;
        Transform skyDome;

        /// Older scenes had a very dense, hard fog (0 m start, 0.065): move them to the softer default once.
        void MigrateFog()
        {
            if (fogVersion >= 2) return;
            if (Mathf.Approximately(fogStart, 0f) && Mathf.Approximately(fogDensity, 0.065f)) { fogStart = 12f; fogDensity = 0.03f; }
            fogVersion = 2;
        }
        static readonly int ID_Ambient = Shader.PropertyToID("_PS1Ambient");
        static readonly int ID_Res = Shader.PropertyToID("_Res");
        static readonly int ID_Mono = Shader.PropertyToID("_Monochrome");
        static readonly int ID_Levels = Shader.PropertyToID("_Levels");
        /// True when the game is shown in greyscale (UI can follow this).
        public static bool Monochrome => Instance == null || Instance.monochrome;

        void Awake()
        {
            Instance = this;
            MigrateFog();
            worldCamera = GetComponent<Camera>();
            worldCamera.clearFlags = CameraClearFlags.SolidColor;
            // The render texture's alpha channel marks stalker pixels (drawn glitch-free by PS1 Present).
            // HDR buffers and post-processing would drop that alpha, so keep both off on the world camera.
            worldCamera.allowHDR = false;
            worldCamera.allowMSAA = false;
            var urp = worldCamera.GetUniversalAdditionalCameraData();
            if (urp != null) Lean(urp);
            BuildDisplay();
            BuildSky();
            Apply();
            PushGlobals();
        }

        /// Sky dome behind everything: white fog at the horizon, Sky Colour (black) above. Follows the camera.
        void BuildSky()
        {
            var sh = Resources.Load<Shader>("PS1Sky");
            if (sh == null) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "[PS1 Sky Dome]";
            Destroy(go.GetComponent<Collider>());
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = new Material(sh) { name = "PS1 Sky (runtime)" };
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            go.transform.SetParent(transform, false);
            skyDome = go.transform;
        }

        void BuildDisplay()
        {
            var root = new GameObject("[PS1 Display]");
            DontDestroyOnLoad(root);

            displayCamera = root.AddComponent<Camera>();
            displayCamera.cullingMask = 0;
            displayCamera.clearFlags = CameraClearFlags.SolidColor;
            displayCamera.backgroundColor = Color.black;
            displayCamera.depth = worldCamera.depth + 10;
            displayCamera.useOcclusionCulling = false;
            displayCamera.allowHDR = false; displayCamera.allowMSAA = false;
            Lean(displayCamera.GetUniversalAdditionalCameraData());   // it only shows the low-res image: no depth/opaque copies, no shadows, no post

            var canvasGO = new GameObject("Canvas", typeof(Canvas));
            canvasGO.transform.SetParent(root.transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = -100; // HUD canvases draw above this

            var imgGO = new GameObject("PS1 Output", typeof(RectTransform), typeof(RawImage));
            imgGO.transform.SetParent(canvasGO.transform, false);
            var rect = imgGO.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
            output = imgGO.GetComponent<RawImage>();
            output.raycastTarget = false;

            var shader = presentShader != null ? presentShader : Resources.Load<Shader>("PS1Present");
            if (shader != null)
            {
                PresentMaterial = new Material(shader);
                output.material = PresentMaterial;
            }
            else Debug.LogWarning("PS1Camera: PS1Present shader not found, showing raw image.");
        }

        /// Performance: nothing the PS1 look doesn't use (depth/opaque texture copies, shadows, AA, post-processing).
        static void Lean(UniversalAdditionalCameraData d)
        {
            if (d == null) return;
            d.renderPostProcessing = false;
            d.renderShadows = false;
            d.requiresDepthOption = CameraOverrideOption.Off;
            d.requiresColorOption = CameraOverrideOption.Off;
            d.antialiasing = AntialiasingMode.None;
            d.stopNaN = false; d.dithering = false;
        }

        void OnDestroy()
        {
            if (worldCamera != null) worldCamera.targetTexture = null;
            if (rt != null) { rt.Release(); Destroy(rt); }
            if (PresentMaterial != null) Destroy(PresentMaterial);
            if (displayCamera != null) Destroy(displayCamera.transform.root.gameObject);
            if (Instance == this) Instance = null;
        }

        void OnDisable() => Shader.SetGlobalFloat(ID_Enabled, 0f);
        void OnEnable() { if (rt != null) Apply(); }

        /// Switch the PS1 look on/off from code.
        public void SetPS1(bool on)
        {
            ps1Enabled = on;
            Apply();
        }

        void Apply()
        {
            Vector2Int size = ps1Enabled ? LowResSize() : new Vector2Int(Mathf.Max(Screen.width, 16), Mathf.Max(Screen.height, 16));

            if (rt == null || rt.width != size.x || rt.height != size.y)
            {
                worldCamera.targetTexture = null;
                if (rt != null) { rt.Release(); Destroy(rt); }
                rt = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32) { name = "PS1_RT", antiAliasing = 1 };
                rt.Create();
            }
            rt.filterMode = ps1Enabled ? FilterMode.Point : FilterMode.Bilinear;
            worldCamera.targetTexture = rt;
            if (output != null) output.texture = rt;
            if (PresentMaterial != null) PresentMaterial.SetVector(ID_Res, new Vector4(rt.width, rt.height, 0, 0));

            Shader.SetGlobalFloat(ID_Enabled, ps1Enabled ? 1f : 0f);
        }

        /// Low-res target with the window's aspect ratio (fixed height), so the picture isn't stretched.
        Vector2Int LowResSize()
        {
            int h = Mathf.Max(resolution.y, 16);
            float aspect = Screen.height > 0 ? Screen.width / (float)Screen.height : 4f / 3f;
            return new Vector2Int(Mathf.Max(16, Mathf.RoundToInt(h * aspect)), h);
        }

        void PushGlobals()
        {
            float far = FarDistance;
            if (autoFarClip && !Mathf.Approximately(worldCamera.farClipPlane, far)) worldCamera.farClipPlane = far;
            if (skyDome != null)
            {
                skyDome.localPosition = Vector3.zero;
                skyDome.localScale = Vector3.one * (worldCamera.farClipPlane * 1.8f);   // radius 0.9 x far: inside the far clip
            }
            Shader.SetGlobalColor(ID_FogColor, fogColor);
            Shader.SetGlobalColor(ID_SkyColor, skyColor);
            Shader.SetGlobalVector(ID_FogParams, new Vector4(fogStart, Density, horizonBand, worldCamera.farClipPlane));
            Shader.SetGlobalColor(ID_Ambient, ambient);
            Shader.SetGlobalFloat(ID_SnapStrength, snapStrength);
            Shader.SetGlobalFloat(ID_AffineStrength, affineStrength);
            var low = LowResSize();
            Shader.SetGlobalVector(ID_SnapRes, new Vector4(low.x * snapScale, low.y * snapScale, 0, 0));
            worldCamera.backgroundColor = new Color(skyColor.r, skyColor.g, skyColor.b, 1f); // alpha 1 = not stalker
            if (PresentMaterial != null)
            {
                PresentMaterial.SetFloat(ID_Mono, monochrome ? 1f : 0f);
                PresentMaterial.SetVector(ID_Levels, new Vector4(blackPoint, whitePoint, gamma, 0f));
            }
        }

        void Update()
        {
            var want = ps1Enabled ? LowResSize() : new Vector2Int(Screen.width, Screen.height);
            if (rt.width != want.x || rt.height != want.y) Apply(); // follow window size / aspect
            PushGlobals(); // cheap; keeps Inspector tweaks live
        }

        void OnValidate()
        {
            MigrateFog();
            if (Application.isPlaying && worldCamera != null && rt != null) { Apply(); PushGlobals(); }
        }
    }
}

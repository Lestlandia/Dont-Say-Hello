using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DontSayHello
{
    /// The phone as a HUD overlay (no hand): Tab slides a phone-shaped panel with the live PhoneMap up into the
    /// bottom-right corner, away from the sanity / stamina meters (bottom-left). Works while smoking.
    /// Drawn on a canvas in front of the world camera, so it goes through the low-res PS1 render and the sanity glitch.
    /// Put on the player's Camera together with PhoneMap.
    [RequireComponent(typeof(Camera))]
    [RequireComponent(typeof(PhoneMap))]
    public class PhoneViewmodel : MonoBehaviour
    {
        [Tooltip("Start with the phone up.")]
        public bool startRaised = false;
        [Tooltip("Seconds for the slide in / out.")]
        public float raiseTime = 0.18f;

        [Header("Layout (320x240 reference pixels)")]
        [Tooltip("Gap from the bottom-right corner when up.")]
        public Vector2 margin = new Vector2(8, 8);
        [Tooltip("Bezel around the map: left/right, bottom, top.")]
        public int bezel = 3, chin = 7, forehead = 7;
        [Tooltip("Slight sway while walking.")]
        public Vector2 bobAmount = new Vector2(1, 1);
        public float bobFrequency = 0.9f;

        public bool IsRaised { get; private set; }

        PhoneMap map;
        PlayerController player;
        RectTransform root;
        float t, bobPhase, bobWeight;
        Vector2 size;

        void Start()
        {
            map = GetComponent<PhoneMap>();
            player = PlayerController.Instance;
            Build();
            IsRaised = startRaised;
            t = startRaised ? 1f : 0f;
        }

        void Build()
        {
            var cam = GetComponent<Camera>();
            var canvasGO = new GameObject("Phone Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = cam.nearClipPlane + 0.015f;   // in front of the cigarette
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(320, 240);
            scaler.matchWidthOrHeight = 1f;

            var s = map.screenSize;
            size = new Vector2(s.x + bezel * 2, s.y + chin + forehead);
            var rootGO = new GameObject("Phone", typeof(RectTransform), typeof(Image));
            rootGO.transform.SetParent(canvasGO.transform, false);
            root = (RectTransform)rootGO.transform;
            root.anchorMin = root.anchorMax = new Vector2(1f, 0f);
            root.pivot = new Vector2(1f, 0f);
            root.sizeDelta = size;
            var frame = rootGO.GetComponent<Image>();
            frame.sprite = MakeFrame((int)size.x, (int)size.y, bezel, chin, forehead); frame.raycastTarget = false;

            var screen = new GameObject("Screen", typeof(RectTransform), typeof(RawImage));
            screen.transform.SetParent(root, false);
            var sr = (RectTransform)screen.transform;
            sr.anchorMin = sr.anchorMax = Vector2.zero; sr.pivot = Vector2.zero;
            sr.anchoredPosition = new Vector2(bezel, chin); sr.sizeDelta = new Vector2(s.x, s.y);
            var raw = screen.GetComponent<RawImage>(); raw.texture = map.Texture; raw.raycastTarget = false;
        }

        public void Lower() => IsRaised = false;

        void OnDisable() { if (root != null) root.gameObject.SetActive(false); }   // e.g. the death scene

        void Update()
        {
            if (root == null) return;
            var kb = DevConsole.IsOpen ? null : Keyboard.current;
            var pad = DevConsole.IsOpen || PauseMenu.Paused ? null : Gamepad.current;
            if ((kb != null && Controls.Pressed(Controls.Act.Phone)) || (pad != null && pad.selectButton.wasPressedThisFrame))
                IsRaised = !IsRaised;

            t = Mathf.MoveTowards(t, IsRaised ? 1f : 0f, Time.deltaTime / Mathf.Max(raiseTime, 0.01f));
            root.gameObject.SetActive(t > 0.001f);
            if (t <= 0.001f) return;
            float e = 1f - (1f - t) * (1f - t);   // ease out

            float speed = player != null ? player.CurrentSpeed : 0f;
            float walk = player != null ? Mathf.Max(player.walkSpeed, 0.01f) : 3f;
            bobPhase += speed * bobFrequency * Time.deltaTime * Mathf.PI * 2f;
            bobWeight = Mathf.MoveTowards(bobWeight, Mathf.Clamp01(speed / walk), 4f * Time.deltaTime);
            Vector2 bob = new Vector2(Mathf.Sin(bobPhase * 0.5f) * bobAmount.x, -Mathf.Abs(Mathf.Cos(bobPhase * 0.5f)) * bobAmount.y) * bobWeight;

            Vector2 pos = new Vector2(-margin.x, margin.y - (size.y + margin.y) * (1f - e)) + bob;
            root.anchoredPosition = new Vector2(Mathf.Round(pos.x), Mathf.Round(pos.y));
        }

        /// Plain dark phone body: 1 px light rim (so it reads on dark streets), black bezel, speaker slit and a camera dot.
        static Sprite MakeFrame(int w, int h, int side, int bottom, int top)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "PhoneFrame" };
            var px = new Color32[w * h];
            Color32 rimHi = new Color32(96, 98, 108, 255), rimLo = new Color32(54, 56, 62, 255), body = new Color32(16, 16, 19, 255), none = new Color32(0, 0, 0, 0);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool corner = (x == 0 || x == w - 1) && (y == 0 || y == h - 1);
                    Color32 c = body;
                    if (x == 0 || y == h - 1) c = rimHi;
                    else if (x == w - 1 || y == 0) c = rimLo;
                    if (corner) c = none;
                    px[y * w + x] = c;
                }
            int sy = h - top / 2 - 1;                                  // speaker slit
            for (int x = w / 2 - 4; x <= w / 2 + 4; x++) px[sy * w + x] = new Color32(52, 54, 60, 255);
            px[sy * w + w / 2 + 8] = new Color32(70, 72, 80, 255);    // front camera
            tex.SetPixels32(px); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}

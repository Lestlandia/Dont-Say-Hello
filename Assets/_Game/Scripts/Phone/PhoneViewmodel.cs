using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DontSayHello
{
    /// The phone as a HUD overlay (no hand): Tab slides a phone-shaped panel with the live PhoneMap up into the
    /// bottom-right corner, away from the sanity / stamina meters (bottom-left). Works while smoking.
    /// Drawn on a screen overlay canvas (whole-number pixel scale, no walking sway), steady like the rest of the HUD.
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

        [Header("Battery")]
        [Tooltip("Seconds from empty to full while the phone is lowered (power bank).")]
        public float chargeSeconds = 60f;
        [Tooltip("Needs at least this much charge (0-1) to boot after it died.")]
        public float bootMinCharge = 0.2f;
        public float bootMinTime = 6f, bootMaxTime = 8f;
        [Tooltip("Vibrates once when the charge falls below this (0-1).")]
        public float lowBuzzAt = 0.15f;

        public static PhoneViewmodel Instance { get; private set; }
        public bool IsRaised { get; private set; }

        public enum Power { On, Off, Booting }
        public enum ScreenMode { Map, Black, Boot, Empty }
        /// On = map; Off = dead or shut down by a chase (the next open boots it); Booting = boot cycle running.
        public Power State { get; private set; } = Power.On;
        /// 0-1. Drains only while the phone is up and showing the map, charges only while lowered.
        public float Charge { get; private set; } = 1f;
        public float BootProgress => bootLen > 0f ? Mathf.Clamp01(bootT / bootLen) : 0f;
        public ScreenMode Mode =>
            State == Power.Booting ? ScreenMode.Boot :
            State == Power.Off ? (emptyT > 0f ? ScreenMode.Empty : ScreenMode.Black) : ScreenMode.Map;
        /// The phone can't be used during a chase (it was shut down when the chase started).
        public bool ChaseLocked { get; private set; }

        /// Incoming call screen (set by RareEvents): the caller line, or null.
        [System.NonSerialized] public string CallText;
        /// When the call was answered (Time.time), for the call timer; 0 = ringing.
        [System.NonSerialized] public float CallAnsweredAt;
        /// Raised fired each time the phone comes up with a working screen.
        public event System.Action Raised;

        PhoneMap map;
        PlayerController player;
        RectTransform root;
        float t, bobPhase, bobWeight;
        Vector2 size;
        float bootT, bootLen, emptyT, shakeT;
        bool chimed;
        AudioSource sfx;
        /// Boot chime: Audio/SFX/phone_boot (via GameAssets, so it ships in builds); code-made chime if the file is missing.
        public static AudioClip BootChimeClip() { var ga = GameAssets.Get(); return ga != null && ga.phoneBoot != null ? ga.phoneBoot : ProcAudio.BootChime; }
        Texture2D chargeTex;
        int chargeDrawn = -1;
        RawImage chargeImage;
        /// The phone's own copy of the game picture's look (Resources/PhonePresent.shader): the overlay canvas skips the
        /// PS1 Present pass, so frame, screen and charging icon get the monochrome, levels, glitch and jumpscare here.
        Material lookMat;
        static readonly int ID_Mono = Shader.PropertyToID("_Monochrome"), ID_Levels = Shader.PropertyToID("_Levels"), ID_Scale = Shader.PropertyToID("_PixelScale");
        static readonly int[] Copied = { Shader.PropertyToID("_Glitch"), Shader.PropertyToID("_GlitchTear"), Shader.PropertyToID("_GlitchGrain"),
            Shader.PropertyToID("_Jump"), Shader.PropertyToID("_JumpRed"), Shader.PropertyToID("_JumpShake"), Shader.PropertyToID("_JumpScan") };

        void Awake() { Instance = this; }
        void OnDestroy() { if (Instance == this) Instance = null; if (chargeTex != null) Destroy(chargeTex); if (lookMat != null) Destroy(lookMat); }

        void Start()
        {
            map = GetComponent<PhoneMap>();
            player = PlayerController.Instance;
            Build();
            IsRaised = startRaised;
            t = startRaised ? 1f : 0f;
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false; sfx.spatialBlend = 0f; sfx.ignoreListenerPause = false;
            DevConsole.Register("battery <0-100>", "Set the phone battery", a =>
            {
                if (Instance == null) return;
                if (a.Length > 0 && float.TryParse(a[0], out float v)) Instance.Charge = Mathf.Clamp01(v / 100f);
                DevConsole.Print($"Battery {Instance.Charge * 100f:0}% ({Instance.State})");
            });
            DevConsole.Register("phoneboot", "Shut the phone down; the next open runs the boot cycle", a =>
            {
                if (Instance == null) return;
                Instance.ShutDown(false);
                DevConsole.Print("Phone off. Open it to boot.");
            });
        }

        /// Turn the phone off (battery died or a chase started). The next open runs the boot cycle.
        public void ShutDown(bool sound)
        {
            if (State != Power.Off && sound && sfx != null) sfx.PlayOneShot(ProcAudio.PowerOff, 0.8f);
            State = Power.Off;
            IsRaised = false;
            bootT = 0f;
        }

        /// The phone finished rebooting in your pocket (an incoming call wakes it). False = not enough charge.
        public bool PowerOnQuiet()
        {
            if (State == Power.On) return true;
            if (IsRaised || ChaseLocked || Charge < bootMinCharge) return false;
            State = Power.On; bootT = 0f;
            return true;
        }

        /// Destination switched: a soft tick; nothing to switch to: a dull double blip.
        public void Click(bool ok)
        {
            if (sfx == null) return;
            var clip = ok
                ? ProcAudio.Make("PhoneTick", 0.05f, (t, i) => Mathf.Sin(2f * Mathf.PI * 1800f * t) * Mathf.Clamp01(t / 0.003f) * Mathf.Clamp01((0.05f - t) / 0.04f) * 0.2f)
                : ProcAudio.Make("PhoneNope", 0.2f, (t, i) => (t < 0.07f || (t > 0.12f && t < 0.19f) ? Mathf.Sin(2f * Mathf.PI * 330f * t) : 0f) * 0.18f);
            sfx.PlayOneShot(clip, 0.8f);
        }

        /// Vibrate: buzz sound and a little shake.
        public void Buzz(float volume = 0.7f)
        {
            if (sfx != null) sfx.PlayOneShot(ProcAudio.Buzz, volume);
            shakeT = 0.6f;
        }

        void TryRaise()
        {
            if (ChaseLocked || Blackout.Active) return;
            IsRaised = true;
            if (State == Power.Off)
            {
                if (Charge >= bootMinCharge) { State = Power.Booting; bootT = 0f; bootLen = Random.Range(bootMinTime, bootMaxTime); chimed = false; }
                else emptyT = 1.6f;   // shows the empty battery, then goes back down
            }
            else if (State == Power.On) Raised?.Invoke();
        }

        CanvasScaler scaler;
        /// Screen pixels per phone pixel: the old 240-unit-high canvas, rounded to a whole number.
        static int PhoneScale => Mathf.Max(1, Mathf.RoundToInt(Screen.height / 240f));

        void Build()
        {
            var cam = GetComponent<Camera>();
            var canvasGO = new GameObject("Phone Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            // a plain screen overlay like the HUD (Alexander, Dec 10: it jittered while walking): not hung in front of the
            // head-bobbing camera and not through the low-res PS1 pass any more. Whole-number scale of a 240-unit-high
            // screen, so its pixels stay crisp; above the game picture, below the HUD and the subtitles.
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            canvas.pixelPerfect = true;
            scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = PhoneScale;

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
            var lookShader = Resources.Load<Shader>("PhonePresent");
            if (lookShader != null) lookMat = new Material(lookShader) { name = "Phone look (runtime)" };
            else Debug.LogWarning("PhoneViewmodel: PhonePresent shader not found, the phone is drawn without the monochrome pass.");
            frame.material = lookMat;

            var screen = new GameObject("Screen", typeof(RectTransform), typeof(RawImage));
            screen.transform.SetParent(root, false);
            var sr = (RectTransform)screen.transform;
            sr.anchorMin = sr.anchorMax = Vector2.zero; sr.pivot = Vector2.zero;
            sr.anchoredPosition = new Vector2(bezel, chin); sr.sizeDelta = new Vector2(s.x, s.y);
            var raw = screen.GetComponent<RawImage>(); raw.texture = map.Texture; raw.raycastTarget = false; raw.material = lookMat;

            chargeTex = new Texture2D(15, 9, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "ChargeIcon" };
            // the charging icon: on the same screen-fixed canvas (not under the phone, which slides away), bottom right,
            // 15 x 9 phone pixels, with the phone's look material so it goes grey and glitches with the rest
            var icon = new GameObject("Charging icon", typeof(RectTransform), typeof(RawImage));
            icon.transform.SetParent(canvasGO.transform, false);
            var ir = (RectTransform)icon.transform;
            ir.anchorMin = ir.anchorMax = new Vector2(1f, 0f); ir.pivot = new Vector2(1f, 0f);
            ir.anchoredPosition = new Vector2(-margin.x, margin.y); ir.sizeDelta = new Vector2(15f, 9f);
            chargeImage = icon.GetComponent<RawImage>(); chargeImage.texture = chargeTex; chargeImage.raycastTarget = false; chargeImage.material = lookMat;
            icon.SetActive(false);
        }

        bool chargeShown;

        /// Same look as the game picture this frame (monochrome, levels, sanity glitch, jumpscare).
        void SyncLook()
        {
            if (lookMat == null) return;
            lookMat.SetFloat(ID_Mono, PS1Camera.Monochrome ? 1f : 0f);
            lookMat.SetFloat(ID_Scale, PhoneScale);
            var pm = PS1Camera.Instance != null ? PS1Camera.Instance.PresentMaterial : null;
            if (pm == null) { foreach (int id in Copied) lookMat.SetFloat(id, 0f); return; }
            foreach (int id in Copied) if (pm.HasProperty(id)) lookMat.SetFloat(id, pm.GetFloat(id));
            if (pm.HasProperty(ID_Levels)) lookMat.SetVector(ID_Levels, pm.GetVector(ID_Levels));
        }

        public void Lower() => IsRaised = false;

        void OnDisable()
        {
            if (root != null) root.gameObject.SetActive(false);
            chargeShown = false;
            if (chargeImage != null) chargeImage.gameObject.SetActive(false);
        }   // e.g. the death scene

        void Update()
        {
            if (root == null) return;
            var kb = DevConsole.IsOpen ? null : Keyboard.current;
            var pad = DevConsole.IsOpen || PauseMenu.Paused ? null : Gamepad.current;
            if ((kb != null && Controls.Pressed(Controls.Act.Phone)) || (pad != null && pad.selectButton.wasPressedThisFrame))
            {
                if (IsRaised) IsRaised = false; else TryRaise();
            }
            UpdatePower();
            UpdateChargeIcon();
            SyncLook();
            if (chargeImage != null)
            {
                bool showIcon = chargeShown && (GameSession.Instance == null || GameSession.Instance.CanPause);   // dying / won / cutscene: no icon
                if (chargeImage.gameObject.activeSelf != showIcon) chargeImage.gameObject.SetActive(showIcon);
            }

            t = Mathf.MoveTowards(t, IsRaised ? 1f : 0f, Time.deltaTime / Mathf.Max(raiseTime, 0.01f));
            root.gameObject.SetActive(t > 0.001f);
            if (t <= 0.001f) return;
            float e = 1f - (1f - t) * (1f - t);   // ease out

            float speed = player != null ? player.CurrentSpeed : 0f;
            float walk = player != null ? Mathf.Max(player.walkSpeed, 0.01f) : 3f;
            bobPhase += speed * bobFrequency * Time.deltaTime * Mathf.PI * 2f;
            bobWeight = Mathf.MoveTowards(bobWeight, Mathf.Clamp01(speed / walk), 4f * Time.deltaTime);
            Vector2 bob = Vector2.zero;   // no walking sway: it's a screen overlay, steady like the HUD (bobAmount kept for old scenes)
            if (scaler != null && scaler.scaleFactor != PhoneScale) scaler.scaleFactor = PhoneScale;

            if (shakeT > 0f) { shakeT -= Time.deltaTime; bob += new Vector2(Mathf.Sin(Time.time * 90f), Mathf.Cos(Time.time * 77f)) * (shakeT > 0.3f || shakeT < 0.24f ? 1f : 0f); }
            Vector2 pos = new Vector2(-margin.x, margin.y - (size.y + margin.y) * (1f - e)) + bob;
            float k = PhoneScale;   // the raise/lower slide moves in single screen pixels (smooth), the phone itself stays on whole phone pixels at rest
            root.anchoredPosition = new Vector2(Mathf.Round(pos.x * k) / k, Mathf.Round(pos.y * k) / k);
        }

        void UpdatePower()
        {
            if (PauseMenu.Paused) return;
            float dt = Time.deltaTime;
            // a chase shuts the phone down and keeps it down until the chase is over
            var ai = StalkerAI.Instance;
            bool chase = ai != null && ai.State == StalkerState.Chase;
            if (chase && !ChaseLocked) ShutDown(IsRaised);
            ChaseLocked = chase;

            if (IsRaised)
            {
                if (State == Power.On)
                {
                    float before = Charge;
                    Charge = Mathf.Max(0f, Charge - dt / Mathf.Max(1f, Difficulty.BatterySeconds));
                    if (before > lowBuzzAt && Charge <= lowBuzzAt && Charge > 0f) Buzz();
                    if (Charge <= 0f) { ShutDown(true); HUD.ShowMessage("The battery died.", 2f); }
                }
                else if (State == Power.Booting)
                {
                    bootT += dt;
                    if (!chimed && BootProgress > 0.22f) { chimed = true; if (sfx != null) sfx.PlayOneShot(BootChimeClip(), 0.7f); }
                    if (bootT >= bootLen)
                    {
                        State = Power.On;
                        if (map != null) { map.PlanNow(); map.ShowRecalculating(); }
                        Raised?.Invoke();
                    }
                }
                else if (emptyT > 0f)
                {
                    emptyT -= dt;
                    if (emptyT <= 0f) IsRaised = false;
                }
            }
            else
            {
                if (State == Power.Booting) State = Power.Off;   // put away mid-boot: starts over next time
                emptyT = 0f;
                Charge = Mathf.Min(1f, Charge + dt / Mathf.Max(1f, chargeSeconds));
            }
        }

        /// Small battery-with-a-bolt in the bottom-right corner while the phone is down and charging.
        void UpdateChargeIcon()
        {
            if (chargeTex == null) return;
            bool show = !IsRaised && t <= 0.001f && Charge < 0.999f;
            chargeShown = show;
            if (!show) return;
            int level = Mathf.Clamp(Mathf.FloorToInt(Charge * 9f), 0, 8);
            bool blink = ((int)(Time.time * 1.5f) & 1) == 0;
            int key = level * 2 + (blink ? 1 : 0);
            if (key == chargeDrawn) return;
            chargeDrawn = key;
            const int W = 15, H = 9;
            var px = new Color32[W * H];
            Color32 rim = new Color32(200, 202, 208, 255), dark = new Color32(10, 10, 12, 255), fill = new Color32(150, 152, 160, 255), none = new Color32(0, 0, 0, 0);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    Color32 c = none;
                    bool body = x <= 12;
                    if (body) c = (x == 0 || x == 12 || y == 0 || y == H - 1) ? rim : dark;
                    if (x == 13 && y >= 3 && y <= 5) c = rim;                  // nub
                    if (body && x >= 2 && x <= 10 && y >= 2 && y <= 6 && x - 2 < level) c = fill;
                    px[y * W + x] = c;
                }
            if (blink)   // lightning bolt
            {
                int[,] bolt = { { 7, 7 }, { 6, 6 }, { 7, 6 }, { 5, 5 }, { 6, 5 }, { 5, 4 }, { 6, 4 }, { 7, 4 }, { 6, 3 }, { 7, 3 }, { 5, 2 }, { 6, 2 }, { 5, 1 } };
                for (int i = 0; i < bolt.GetLength(0); i++) px[bolt[i, 1] * W + bolt[i, 0]] = new Color32(255, 255, 255, 255);
            }
            chargeTex.SetPixels32(px); chargeTex.Apply(false);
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

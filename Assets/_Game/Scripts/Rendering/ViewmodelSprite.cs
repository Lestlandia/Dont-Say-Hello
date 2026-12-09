using UnityEngine;
using UnityEngine.UI;

namespace DontSayHello
{
    /// The cigarette in your mouth while smoking (no hands): comes up from the bottom centre of the screen, slightly angled,
    /// lit at the tip. The ember glows brighter on each drag, smoke wisps rise from it, an exhale puff follows each drag,
    /// it burns down over the cigarette, and simply disappears when it's done.
    /// Drawn on a canvas in front of the world camera, so it goes through the low-res PS1 render and the glitch.
    /// The pixel cigarette is generated in code for now (placeholder art). Put on the player's Camera.
    [RequireComponent(typeof(Camera))]
    public class ViewmodelSprite : MonoBehaviour
    {
        [Tooltip("Player to read smoking from. Empty = PlayerController.Instance.")]
        public PlayerController player;

        [Header("Layout (320x240 reference pixels, from the bottom centre)")]
        [Tooltip("Where the filter end sits (at the lips, just below the screen edge).")]
        public Vector2 mouthOffset = new Vector2(10, -6);
        [Tooltip("Angle of the cigarette (degrees, negative = leaning right).")]
        public float angle = -14f;
        [Tooltip("Optional sprite for the whole cigarette (filter at the bottom). Empty = generated pixel cigarette.")]
        public Sprite cigaretteSprite;
        [Tooltip("Slides up from below this far when it appears / down when it's gone.")]
        public float appearDistance = 40f;
        public float appearTime = 0.25f;

        [Header("Bob")]
        public Vector2 bobAmount = new Vector2(1.5f, 1.5f);
        public float bobFrequency = 0.9f;

        [Header("Smoke")]
        [Tooltip("Wisps per second rising from the ember.")]
        public float wispRate = 3f;
        [Tooltip("Lighter click at the start.")]
        public bool lighterSound = true;
        [Range(0f, 1f)] public float lighterVolume = 0.5f;

        const int CigW = 7, CigH = 56, FilterH = 15;
        Smoking smoking;
        RectTransform root, emberRT, flameRT;
        Image paper, filterImg, ember, flame;
        readonly Image[] puffs = new Image[14];
        readonly Vector2[] puffVel = new Vector2[14];
        readonly float[] puffLife = new float[14], puffMax = new float[14], puffGrow = new float[14];
        float shown, bobPhase, bobWeight, wispTimer;
        bool wasLighting;
        AudioSource click;

        void Start()
        {
            if (player == null) player = PlayerController.Instance;
            if (player != null) smoking = player.GetComponent<Smoking>();
            if (smoking != null) smoking.Exhaled += Exhale;
            Build();
            click = gameObject.AddComponent<AudioSource>();
            click.playOnAwake = false; click.spatialBlend = 0f; click.clip = MakeClick();
        }

        void OnDestroy() { if (smoking != null) smoking.Exhaled -= Exhale; }

        void Build()
        {
            var cam = GetComponent<Camera>();
            var canvasGO = new GameObject("Cigarette Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = cam.nearClipPlane + 0.02f;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(320, 240);
            scaler.matchWidthOrHeight = 1f;

            // smoke puffs behind the cigarette
            var puffTex = MakePuff();
            for (int i = 0; i < puffs.Length; i++)
            {
                puffs[i] = NewImage("Smoke", canvasGO.transform, Sprite.Create(puffTex, new Rect(0, 0, puffTex.width, puffTex.height), new Vector2(0.5f, 0.5f), 100f));
                puffs[i].rectTransform.anchorMin = puffs[i].rectTransform.anchorMax = new Vector2(0.5f, 0f);
                puffs[i].enabled = false;
            }

            var rootGO = new GameObject("Cigarette", typeof(RectTransform));
            rootGO.transform.SetParent(canvasGO.transform, false);
            root = (RectTransform)rootGO.transform;
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0f);
            root.pivot = new Vector2(0.5f, 0f);
            root.sizeDelta = new Vector2(CigW, CigH);

            Sprite cig = cigaretteSprite != null ? cigaretteSprite : MakeCigarette();
            // paper part burns down (filled from the bottom), filter stays
            paper = NewImage("Paper", root, cig);
            Fill(paper.rectTransform);
            paper.type = Image.Type.Filled; paper.fillMethod = Image.FillMethod.Vertical; paper.fillOrigin = (int)Image.OriginVertical.Bottom;

            var emberTex = MakeEmber();
            ember = NewImage("Ember", root, Sprite.Create(emberTex, new Rect(0, 0, emberTex.width, emberTex.height), new Vector2(0.5f, 0.5f), 100f));
            emberRT = ember.rectTransform;
            emberRT.anchorMin = emberRT.anchorMax = new Vector2(0.5f, 0f); emberRT.pivot = new Vector2(0.5f, 0.5f);
            emberRT.sizeDelta = new Vector2(emberTex.width, emberTex.height);

            var flameTex = MakeFlame();
            flame = NewImage("Flame", root, Sprite.Create(flameTex, new Rect(0, 0, flameTex.width, flameTex.height), new Vector2(0.5f, 0f), 100f));
            flameRT = flame.rectTransform;
            flameRT.anchorMin = flameRT.anchorMax = new Vector2(0.5f, 0f); flameRT.pivot = new Vector2(0.5f, 0f);
            flameRT.sizeDelta = new Vector2(flameTex.width, flameTex.height);
            root.gameObject.SetActive(false);
        }

        void Update()
        {
            if (root == null) return;
            bool on = smoking != null && smoking.IsSmoking;
            shown = Mathf.MoveTowards(shown, on ? 1f : 0f, Time.deltaTime / Mathf.Max(appearTime, 0.01f));
            root.gameObject.SetActive(shown > 0.001f && (on || shown > 0f));
            UpdatePuffs();
            if (shown <= 0.001f) { wasLighting = false; return; }
            if (!on) { root.gameObject.SetActive(false); shown = 0f; return; }   // done: it simply disappears

            // bob with walking
            float speed = player != null ? player.CurrentSpeed : 0f;
            float walk = player != null ? Mathf.Max(player.walkSpeed, 0.01f) : 3f;
            bobPhase += speed * bobFrequency * Time.deltaTime * Mathf.PI * 2f;
            bobWeight = Mathf.MoveTowards(bobWeight, Mathf.Clamp01(speed / walk), 4f * Time.deltaTime);
            Vector2 bob = new Vector2(Mathf.Sin(bobPhase * 0.5f) * bobAmount.x, -Mathf.Abs(Mathf.Cos(bobPhase * 0.5f)) * bobAmount.y) * bobWeight;
            float e = shown * shown * (3f - 2f * shown);
            Vector2 p = mouthOffset + new Vector2(0f, -appearDistance * (1f - e)) + bob;
            root.anchoredPosition = new Vector2(Mathf.Round(p.x), Mathf.Round(p.y));
            root.localRotation = Quaternion.Euler(0f, 0f, angle);

            // burn down
            float burn = smoking.Remaining;
            float paperLen = CigH - FilterH;
            float topY = FilterH + paperLen * (0.35f + 0.65f * burn);     // never burns into the last third
            paper.fillAmount = topY / CigH;
            emberRT.anchoredPosition = new Vector2(0f, Mathf.Round(topY));

            bool lighting = smoking.Phase == SmokePhase.Lighting;
            if (lighting && !wasLighting && lighterSound && click.clip != null) click.PlayOneShot(click.clip, lighterVolume);
            wasLighting = lighting;

            // ember: dark until the flame catches it, then a dull glow that flares on drags
            float glow;
            if (lighting)
            {
                float t = smoking.PhaseT;
                glow = Mathf.Clamp01((t - 0.35f) / 0.5f) * 0.8f;
                flame.enabled = t > 0.12f && t < 0.9f;
                flameRT.anchoredPosition = new Vector2(Random.Range(-1, 2), topY - 1 + Random.Range(0, 2));
                flameRT.localScale = new Vector3(1f, Random.Range(0.8f, 1.15f), 1f);
            }
            else
            {
                flame.enabled = false;
                glow = 0.45f + 0.55f * smoking.DragGlow + Random.Range(-0.05f, 0.05f);
            }
            float g = Mathf.Clamp01(glow);
            ember.color = new Color(Mathf.Lerp(0.25f, 1f, g), Mathf.Lerp(0.2f, 0.85f, g * g), Mathf.Lerp(0.18f, 0.6f, g * g * g), 1f);

            // thin wisps off the tip
            if (!lighting)
            {
                wispTimer -= Time.deltaTime * wispRate * (1f + smoking.DragGlow);
                if (wispTimer <= 0f) { wispTimer = 1f; Wisp(); }
            }
        }

        Vector2 EmberScreenPos()
        {
            // ember position in canvas coords (root is anchored bottom centre)
            Vector2 local = new Vector2(0f, emberRT.anchoredPosition.y);
            Vector2 rotated = (Vector2)(Quaternion.Euler(0f, 0f, angle) * local);
            return root.anchoredPosition + rotated;
        }

        void Wisp()
        {
            int i = FreePuff(); if (i < 0) return;
            puffs[i].rectTransform.anchoredPosition = EmberScreenPos() + new Vector2(Random.Range(-1f, 1f), 2f);
            puffVel[i] = new Vector2(Random.Range(-2f, 3f), Random.Range(9f, 14f));
            puffMax[i] = puffLife[i] = Random.Range(1.2f, 2f); puffGrow[i] = Random.Range(4f, 7f);
            puffs[i].rectTransform.sizeDelta = new Vector2(4, 4);
            puffs[i].color = new Color(0.8f, 0.8f, 0.8f, 0.35f);
            puffs[i].enabled = true;
        }

        /// Exhale: a few bigger puffs from just below the screen centre, drifting up and out.
        void Exhale()
        {
            if (root == null) return;
            for (int n = 0; n < 4; n++)
            {
                int i = FreePuff(); if (i < 0) return;
                puffs[i].rectTransform.anchoredPosition = new Vector2(Random.Range(-10f, 14f), Random.Range(4f, 14f));
                puffVel[i] = new Vector2(Random.Range(-8f, 10f), Random.Range(14f, 24f));
                puffMax[i] = puffLife[i] = Random.Range(1.4f, 2.2f); puffGrow[i] = Random.Range(18f, 30f);
                puffs[i].rectTransform.sizeDelta = new Vector2(10, 10);
                puffs[i].color = new Color(0.85f, 0.85f, 0.85f, 0.4f);
                puffs[i].enabled = true;
            }
        }

        int FreePuff() { for (int i = 0; i < puffs.Length; i++) if (!puffs[i].enabled) return i; return -1; }

        void UpdatePuffs()
        {
            for (int i = 0; i < puffs.Length; i++)
            {
                if (!puffs[i].enabled) continue;
                puffLife[i] -= Time.deltaTime;
                if (puffLife[i] <= 0f) { puffs[i].enabled = false; continue; }
                var r = puffs[i].rectTransform;
                puffVel[i] *= 1f - 0.6f * Time.deltaTime;
                r.anchoredPosition += puffVel[i] * Time.deltaTime + new Vector2(Mathf.Sin(Time.time * 2f + i) * 3f * Time.deltaTime, 0f);
                r.sizeDelta += Vector2.one * puffGrow[i] * Time.deltaTime;
                var c = puffs[i].color; c.a = Mathf.Min(c.a, 0.4f * puffLife[i] / puffMax[i]); puffs[i].color = c;
            }
        }

        // ------------------------------------------------------------------ generated placeholder art

        static Image NewImage(string name, Transform parent, Sprite s)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>(); img.sprite = s; img.raycastTarget = false;
            return img;
        }
        static void Fill(RectTransform r) { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero; }

        static Texture2D Tex(int w, int h, string name) =>
            new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = name };

        /// 7x56: filter (bottom 15 px, warm tan with speckles), white paper above, a thin seam line, outline.
        static Sprite MakeCigarette()
        {
            var t = Tex(CigW, CigH, "Cigarette");
            var px = new Color32[CigW * CigH];
            Color32 outl = new Color32(40, 34, 30, 255);
            for (int y = 0; y < CigH; y++)
                for (int x = 0; x < CigW; x++)
                {
                    Color32 c;
                    bool edge = x == 0 || x == CigW - 1;
                    if (y < FilterH)
                    {
                        c = x <= 2 ? new Color32(214, 158, 96, 255) : x <= 4 ? new Color32(190, 136, 80, 255) : new Color32(160, 112, 66, 255);
                        if ((x * 7 + y * 13) % 11 == 0) c = new Color32(150, 100, 58, 255);
                        if (y == FilterH - 1) c = new Color32(230, 214, 170, 255);       // gold ring
                    }
                    else
                    {
                        c = x <= 2 ? new Color32(246, 246, 240, 255) : x <= 4 ? new Color32(226, 226, 220, 255) : new Color32(196, 196, 190, 255);
                        if (x == 4 && y % 2 == 0) c = new Color32(212, 212, 206, 255); // seam
                    }
                    if (edge) c = outl;
                    px[y * CigW + x] = c;
                }
            t.SetPixels32(px); t.Apply();
            return Sprite.Create(t, new Rect(0, 0, CigW, CigH), new Vector2(0.5f, 0f), 100f);
        }

        /// Burning tip: grey ash rim around a bright core; tinted by colour for the glow.
        static Texture2D MakeEmber()
        {
            const int w = 7, h = 4;
            var t = Tex(w, h, "Ember");
            string[] rows = { ".aaaaa.", "awwwwwa", "aWWWWWa", ".aaaaa." };   // top to bottom
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    char ch = rows[h - 1 - y][x];
                    px[y * w + x] = ch == 'a' ? new Color32(110, 104, 100, 255) : ch == 'w' ? new Color32(255, 200, 150, 255) : ch == 'W' ? new Color32(255, 255, 230, 255) : new Color32(0, 0, 0, 0);
                }
            t.SetPixels32(px); t.Apply();
            return t;
        }

        static Texture2D MakeFlame()
        {
            const int w = 5, h = 9;
            var t = Tex(w, h, "Flame");
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float cx = Mathf.Abs(x - 2) / 2.5f, k = y / (float)h;
                    float a = 1f - cx - k * 0.9f;
                    px[y * w + x] = a <= 0f ? new Color32(0, 0, 0, 0) : a > 0.5f ? new Color32(255, 250, 220, 255) : new Color32(255, 170, 60, 220);
                }
            t.SetPixels32(px); t.Apply();
            return t;
        }

        static Texture2D MakePuff()
        {
            const int n = 8;
            var t = Tex(n, n, "Smoke");
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = new Vector2(x - 3.5f, y - 3.5f).magnitude / 4f;
                    bool on = d < 0.95f && !(d > 0.6f && ((x + y) & 1) == 0);    // dithered edge
                    px[y * n + x] = on ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
                }
            t.SetPixels32(px); t.Apply();
            return t;
        }

        static AudioClip MakeClick()
        {
            const int rate = 22050; int n = rate / 4;
            var data = new float[n]; var rng = new System.Random(11);
            for (int i = 0; i < n; i++)
            {
                float tt = i / (float)rate;
                float flick = Mathf.Exp(-tt * 90f) * ((float)rng.NextDouble() * 2f - 1f);                       // wheel scrape
                float catchUp = tt > 0.06f ? Mathf.Exp(-(tt - 0.06f) * 12f) * ((float)rng.NextDouble() * 2f - 1f) * 0.25f : 0f;   // gas whoosh
                data[i] = (flick + catchUp) * 0.6f;
            }
            var c = AudioClip.Create("LighterClick", n, 1, rate, false); c.SetData(data, 0); return c;
        }
    }
}

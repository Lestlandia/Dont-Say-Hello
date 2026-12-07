using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DontSayHello
{
    /// Test HUD: sanity bar, stamina bar, cigarettes, interact prompt and centre messages.
    /// The console command "hud" toggles a debug overlay with movement mode, noise values, rates, FPS and a short event log.
    /// Builds its own overlay canvas at runtime. Put on any GameObject (e.g. an empty "HUD").
    [DisallowMultipleComponent]
    public class HUD : MonoBehaviour
    {
        [Tooltip("Player to read from. Empty = PlayerController.Instance.")]
        public PlayerController player;
        [Tooltip("Show sanity / stamina bars and cigarette count.")]
        public bool showBars = true;
        [Tooltip("Show the debug overlay at start. Console command: hud")]
        public bool showDebug = false;
        [Tooltip("Optional font. Empty = Unity's built-in LegacyRuntime font.")]
        public Font font;
        [Tooltip("Text scale multiplier.")]
        [Range(0.5f, 3f)] public float scale = 1f;

        static HUD instance;
        static readonly Queue<string> log = new Queue<string>();

        Sanity sanity;
        Stamina stamina;
        Smoking smoking;
        NoiseEmitter noise;
        Interactor interactor;

        RectTransform barsRoot;
        Image sanityFill, staminaFill, staminaMaxMark;
        Text cigText, promptText, messageText, debugText;
        float messageTimer;
        float fps;

        /// Show a message in the centre of the screen for a few seconds.
        public static void ShowMessage(string text, float seconds = 2f)
        {
            if (instance == null) { Debug.Log(text); return; }
            instance.messageText.text = text;
            instance.messageTimer = seconds;
            Log(text);
        }

        /// Add a line to the debug overlay's event log.
        public static void Log(string text)
        {
            log.Enqueue($"{Time.time,7:0.0}  {text}");
            while (log.Count > 8) log.Dequeue();
        }

        void Awake()
        {
            instance = this;
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Build();
        }

        void Start()
        {
            if (player == null) player = PlayerController.Instance;
            if (player != null)
            {
                sanity = player.GetComponent<Sanity>();
                stamina = player.GetComponent<Stamina>();
                smoking = player.GetComponent<Smoking>();
                noise = player.GetComponent<NoiseEmitter>();
                interactor = player.GetComponent<Interactor>();
            }
        }

        void OnDestroy() { if (instance == this) instance = null; }

        void Build()
        {
            var canvasGO = new GameObject("HUD Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720) / scale;
            scaler.matchWidthOrHeight = 1f;
            var root = canvasGO.transform;

            // Bars, bottom left
            barsRoot = NewRect("Bars", root, new Vector2(0, 0), new Vector2(0, 0), new Vector2(24, 24), new Vector2(260, 80));
            sanityFill = Bar("Sanity", barsRoot, 52, new Color(0.88f, 0.88f, 0.88f));
            staminaFill = Bar("Stamina", barsRoot, 30, new Color(0.6f, 0.6f, 0.6f));
            staminaMaxMark = NewImage("MaxMark", staminaFill.transform.parent, Color.white);
            var mr = staminaMaxMark.rectTransform;
            mr.anchorMin = new Vector2(1, 0); mr.anchorMax = new Vector2(1, 1); mr.sizeDelta = new Vector2(2, 0);
            cigText = NewText("Cigs", barsRoot, 18, TextAnchor.LowerLeft);
            cigText.rectTransform.pivot = Vector2.zero;
            Place(cigText.rectTransform, new Vector2(0, 0), new Vector2(0, 0), Vector2.zero, new Vector2(260, 24));

            // Interaction prompt, centre-low
            promptText = NewText("Prompt", root, 20, TextAnchor.MiddleCenter);
            Place(promptText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -60), new Vector2(600, 30));

            // Message, upper centre
            messageText = NewText("Message", root, 30, TextAnchor.MiddleCenter);
            Place(messageText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 120), new Vector2(1000, 50));

            // Debug overlay, top left
            debugText = NewText("Debug", root, 15, TextAnchor.UpperLeft);
            debugText.rectTransform.pivot = new Vector2(0, 1);
            Place(debugText.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(16, -16), new Vector2(560, 400));

            // Crosshair dot
            var dot = NewImage("Crosshair", root, new Color(1, 1, 1, 0.5f));
            Place(dot.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(3, 3));
        }

        void Update()
        {
            fps = Mathf.Lerp(fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-4f), 0.05f);

            barsRoot.gameObject.SetActive(showBars);
            if (showBars)
            {
                if (sanity != null) sanityFill.rectTransform.anchorMax = new Vector2(sanity.Normalized, 1);
                if (stamina != null)
                {
                    staminaFill.rectTransform.anchorMax = new Vector2(stamina.Current / stamina.baseMax, 1);
                    var mr = staminaMaxMark.rectTransform;
                    float m = stamina.Max / stamina.baseMax;
                    mr.anchorMin = new Vector2(m, 0); mr.anchorMax = new Vector2(m, 1);
                    staminaFill.color = stamina.Exhausted ? new Color(0.3f, 0.3f, 0.3f) : new Color(0.6f, 0.6f, 0.6f);
                }
                // only rebuild the string when it changes (no garbage every frame)
                int cigKey = smoking == null ? -1 : smoking.cigarettes * 1000 + (smoking.IsSmoking ? 1 + Mathf.RoundToInt(smoking.Progress01 * 100f) : 0);
                if (cigKey != lastCigKey)
                {
                    lastCigKey = cigKey;
                    cigText.text = smoking != null
                        ? $"Cigarettes: {smoking.cigarettes}" + (smoking.IsSmoking ? $"   (smoking {smoking.Progress01 * 100f:0}%)" : "   [F] smoke")
                        : "";
                }
            }

            string prompt = interactor != null && interactor.Current != null ? interactor.Current.Prompt : "";
            if (prompt != lastPrompt) { lastPrompt = prompt; promptText.text = prompt; }

            messageTimer -= Time.deltaTime;
            var mc = messageText.color; mc.a = Mathf.Clamp01(messageTimer); messageText.color = mc;

            debugText.gameObject.SetActive(showDebug);
            debugTimer -= Time.unscaledDeltaTime;
            if (showDebug && debugTimer <= 0f) { debugTimer = 0.25f; debugText.text = BuildDebug(); }   // 4x a second is plenty
        }
        int lastCigKey = int.MinValue; string lastPrompt; float debugTimer;

        string BuildDebug()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"<b>DEBUG</b>  (console: hud)   quality {GameQuality.Current}");
            sb.AppendLine(PerfStats.Line());
            if (player != null) sb.AppendLine($"Mode: {player.Mode}   Speed: {player.CurrentSpeed:0.0} m/s");
            if (noise != null) sb.AppendLine($"Step noise: {noise.LastNoise:0.0}   Steps: {noise.StepCount}");
            var l = NoiseListener.Closest;
            if (l != null && player != null)
            {
                float d = Vector3.Distance(player.transform.position, l.transform.position);
                sb.AppendLine($"Listener '{l.name}': {l.Level:0.0}/{l.maxLevel:0}  {Meter(l.Normalized)}  ({d:0.0} m{(d > l.hearingRadius ? ", out of range" : "")})");
            }
            if (sanity != null) sb.AppendLine($"Sanity: {sanity.Value:0.0}  rate {sanity.CurrentRate:+0.00;-0.00;0}/s");
            if (stamina != null) sb.AppendLine($"Stamina: {stamina.Current:0}/{stamina.Max:0}{(stamina.Exhausted ? "  EXHAUSTED" : "")}");
            if (smoking != null) sb.AppendLine($"Smoking: {smoking.Phase} {smoking.PhaseT:0.00}");
            var st = StalkerAI.Instance;
            if (st != null)
                sb.AppendLine($"Stalker: {st.State} ({st.Encounter})  dist {(st.Active ? st.DistanceToPlayer.ToString("0.0") + " m" : "-")}  seen: {(st.IsSeen ? "YES" : "no")}");
            if (st != null)
                sb.AppendLine($"Give up: out of his sight {(st.State == StalkerState.Chase ? st.LosLostTimer.ToString("0.0") : "-")}/{st.losLostDelay:0.0}s  chance {st.despawnChance:0%}  over {st.giveUpDistance:0} m  last roll: {st.LastGiveUpRoll}");
            var dir = StalkerDirector.Instance;
            if (dir != null)
            {
                string mode = dir.useAlleyRolls ? $"spawn point rolls {dir.alleyChance:0%} within {dir.alleyRadius:0} m, cooldown {dir.CooldownLeft:0}s" : $"legacy timer, next roll {dir.TimeToNextRoll:0}s  chance {dir.LastChance:0%}";
                sb.AppendLine($"Director: {(dir.directorEnabled ? (dir.Suspended ? "suspended (scripted)" : "on") : "OFF")}  {mode}  last: {dir.LastType}");
                foreach (var r in dir.RecentRolls) sb.AppendLine("  roll " + r);
            }
            if (st != null || dir != null) sb.AppendLine("Console (^ key): spawn [glimpse|deeper|emerge]  chase  despawn  reset  director  help");
            var ps1 = PS1Camera.Instance;
            if (ps1 != null)
            {
                var g = ps1.GetComponent<SanityGlitch>();
                sb.AppendLine($"PS1: {(ps1.ps1Enabled ? "on" : "off")} (ps1)   Glitch: {(g != null ? g.Amount : 0f):0.00}");
            }
            sb.AppendLine();
            foreach (var line in log) sb.AppendLine(line);
            return sb.ToString();
        }

        static string Meter(float t)
        {
            int n = Mathf.Clamp(Mathf.RoundToInt(t * 10), 0, 10);
            return "[" + new string('#', n) + new string('.', 10 - n) + "]";
        }

        // ---------- UI helpers ----------

        Image Bar(string label, RectTransform parent, float y, Color color)
        {
            var bg = NewImage(label + " BG", parent, new Color(0, 0, 0, 0.55f));
            bg.rectTransform.pivot = Vector2.zero;
            Place(bg.rectTransform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(70, y), new Vector2(180, 14));
            var fill = NewImage(label, bg.transform, color);
            var r = fill.rectTransform;
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero; r.pivot = Vector2.zero;
            var t = NewText(label + " Label", parent, 16, TextAnchor.MiddleLeft);
            t.text = label;
            t.rectTransform.pivot = Vector2.zero;
            Place(t.rectTransform, Vector2.zero, Vector2.zero, new Vector2(0, y - 4), new Vector2(70, 22));
            return fill;
        }

        Text NewText(string name, Transform parent, int size, TextAnchor anchor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Outline));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = font; t.fontSize = size; t.alignment = anchor; t.color = Color.white;
            t.raycastTarget = false; t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow;
            go.GetComponent<Outline>().effectColor = new Color(0, 0, 0, 0.8f);
            return t;
        }

        static Image NewImage(string name, Transform parent, Color c)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = c; img.raycastTarget = false;
            return img;
        }

        static RectTransform NewRect(string name, Transform parent, Vector2 aMin, Vector2 aMax, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = go.GetComponent<RectTransform>();
            r.pivot = Vector2.zero;
            Place(r, aMin, aMax, pos, size);
            return r;
        }

        static void Place(RectTransform r, Vector2 aMin, Vector2 aMax, Vector2 pos, Vector2 size)
        {
            r.anchorMin = aMin; r.anchorMax = aMax; r.anchoredPosition = pos; r.sizeDelta = size;
        }
    }
}

using UnityEngine;
using UnityEngine.UI;

namespace DontSayHello
{
    /// Doom-style 2D hand at the bottom of the screen. It is drawn on a canvas in front of the world camera,
    /// so it goes through the low-res PS1 render and the glitch. Bobs while walking and plays smoking frames.
    /// Put on the player's Camera. Leave the sprite slots empty to use generated placeholder frames.
    [RequireComponent(typeof(Camera))]
    public class ViewmodelSprite : MonoBehaviour
    {
        [Tooltip("Player to read movement / smoking from. Empty = PlayerController.Instance.")]
        public PlayerController player;

        [Header("Frames (empty = Sprites/Resources/Hands images, else generated placeholders)")]
        [Tooltip("Hand at rest.")]
        public Sprite idle;
        [Tooltip("Lighter frames (looped, e.g. flame flicker).")]
        public Sprite[] lighter;
        [Tooltip("Drag frames (played across the drag, e.g. ember glowing brighter).")]
        public Sprite[] drag;
        [Tooltip("Exhale frames (played across the exhale).")]
        public Sprite[] exhale;
        [Tooltip("Taking a cigarette out of the pack and putting it in the mouth (played across the phase).")]
        public Sprite[] takeOut;
        [Tooltip("Taking the cigarette out of the mouth.")]
        public Sprite[] grab;
        [Tooltip("Flicking the butt away.")]
        public Sprite[] throwAway;
        [Tooltip("Frames per second for looped frame sets (lighter).")]
        public float loopFps = 8f;

        [Header("Layout (in 320x240 reference pixels)")]
        [Tooltip("Size of the hand sprite on screen.")]
        public Vector2 size = new Vector2(150, 150);
        [Tooltip("Resting position, measured from the bottom centre of the screen.")]
        public Vector2 restOffset = new Vector2(70, -10);
        [Tooltip("Where the hand moves while lighting / dragging (raised towards the face).")]
        public Vector2 raisedOffset = new Vector2(30, 25);
        [Tooltip("Where the hand waits when you're not smoking (below the screen = hidden).")]
        public Vector2 hiddenOffset = new Vector2(70, -170);
        [Tooltip("Off = the hand is only on screen while smoking.")]
        public bool showWhenIdle = false;

        [Header("Bob")]
        [Tooltip("Bob size in reference pixels at walking speed.")]
        public Vector2 bobAmount = new Vector2(6, 5);
        [Tooltip("Bob cycles per metre walked.")]
        public float bobFrequency = 0.9f;

        Image image;
        RectTransform rect;
        Smoking smoking;
        float bobPhase;
        float bobWeight;
        Vector2 currentOffset;

        void Start()
        {
            if (player == null) player = PlayerController.Instance;
            if (player != null) smoking = player.GetComponent<Smoking>();
            BuildCanvas();
            MakePlaceholdersIfMissing();
            currentOffset = showWhenIdle ? restOffset : hiddenOffset;
        }

        void BuildCanvas()
        {
            var cam = GetComponent<Camera>();
            var canvasGO = new GameObject("Viewmodel Canvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = cam.nearClipPlane + 0.02f;
            canvas.pixelPerfect = false;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(320, 240);
            scaler.matchWidthOrHeight = 1f;

            var go = new GameObject("Hand", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(canvasGO.transform, false);
            rect = go.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.sizeDelta = size;
            image = go.GetComponent<Image>();
            image.raycastTarget = false;
            image.preserveAspect = true;
        }

        void Update()
        {
            if (image == null) return;
            float speed = player != null ? player.CurrentSpeed : 0f;
            float walk = player != null ? Mathf.Max(player.walkSpeed, 0.01f) : 3f;

            // Bob
            bobPhase += speed * bobFrequency * Time.deltaTime * Mathf.PI * 2f;
            bobWeight = Mathf.MoveTowards(bobWeight, Mathf.Clamp01(speed / walk), 4f * Time.deltaTime);
            Vector2 bob = new Vector2(Mathf.Sin(bobPhase * 0.5f) * bobAmount.x, -Mathf.Abs(Mathf.Cos(bobPhase * 0.5f)) * bobAmount.y) * bobWeight;

            // Frame + pose
            Sprite frame = idle;
            Vector2 target = showWhenIdle ? restOffset : hiddenOffset;
            if (smoking != null && smoking.IsSmoking)
            {
                switch (smoking.Phase)
                {
                    case SmokePhase.TakeOut:
                        frame = PickProgress(takeOut, smoking.PhaseT); target = restOffset; break;
                    case SmokePhase.Grab:
                        frame = PickProgress(grab, smoking.PhaseT); target = restOffset; break;
                    case SmokePhase.Throw:
                        frame = PickProgress(throwAway, smoking.PhaseT); target = smoking.PhaseT < 0.5f ? restOffset : hiddenOffset; break;
                    case SmokePhase.Lighter:
                        frame = PickLoop(lighter); target = raisedOffset; break;
                    case SmokePhase.Drag:
                        frame = PickProgress(drag, smoking.PhaseT); target = raisedOffset; break;
                    case SmokePhase.Exhale:
                        frame = PickProgress(exhale, smoking.PhaseT); target = Vector2.Lerp(raisedOffset, restOffset, 0.6f); break;
                }
            }
            currentOffset = Vector2.Lerp(currentOffset, target, 1f - Mathf.Exp(-8f * Time.deltaTime));

            image.sprite = frame;
            rect.sizeDelta = size;
            Vector2 pos = currentOffset + bob;
            rect.anchoredPosition = new Vector2(Mathf.Round(pos.x), Mathf.Round(pos.y)); // snap to whole pixels
        }

        Sprite PickLoop(Sprite[] set)
        {
            if (set == null || set.Length == 0) return idle;
            return set[(int)(Time.time * loopFps) % set.Length];
        }

        Sprite PickProgress(Sprite[] set, float t)
        {
            if (set == null || set.Length == 0) return idle;
            return set[Mathf.Clamp((int)(t * set.Length), 0, set.Length - 1)];
        }

        // ---------- Placeholder art ----------

        /// Hand frames from Sprites/Resources/Hands/hand_<name>.png (the photo-based hand). Null if missing.
        static Sprite LoadHand(string name)
        {
            var tex = Resources.Load<Texture2D>("Hands/hand_" + name);
            if (tex == null) return null;
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0f), 100f);
        }

        static Sprite[] LoadHandSet(params string[] names)
        {
            var list = new System.Collections.Generic.List<Sprite>();
            foreach (var n in names) { var sp = LoadHand(n); if (sp != null) list.Add(sp); }
            return list.Count > 0 ? list.ToArray() : null;
        }

        void MakePlaceholdersIfMissing()
        {
            // 1) the hand images in Resources/Hands
            if (idle == null) idle = LoadHand("idle");
            if (lighter == null || lighter.Length == 0) lighter = LoadHandSet("lighter0", "lighter1");
            if (drag == null || drag.Length == 0) drag = LoadHandSet("drag0", "drag1", "drag2");
            if (exhale == null || exhale.Length == 0) exhale = LoadHandSet("exhale0", "exhale1", "exhale2");
            Debug.Log(idle != null ? $"[ViewmodelSprite] Hand frames loaded from Resources/Hands ({idle.texture.width}x{idle.texture.height})." : "[ViewmodelSprite] No hand images in Resources/Hands, using generated placeholders.");
            // 2) generated placeholders for anything still missing
            if (idle == null) idle = PlaceholderHands.Make(PlaceholderHands.Pose.Idle, 0);
            if (lighter == null || lighter.Length == 0)
                lighter = new[] { PlaceholderHands.Make(PlaceholderHands.Pose.Lighter, 0), PlaceholderHands.Make(PlaceholderHands.Pose.Lighter, 1) };
            if (drag == null || drag.Length == 0)
                drag = new[] { PlaceholderHands.Make(PlaceholderHands.Pose.Drag, 0), PlaceholderHands.Make(PlaceholderHands.Pose.Drag, 1), PlaceholderHands.Make(PlaceholderHands.Pose.Drag, 2) };
            if (exhale == null || exhale.Length == 0)
                exhale = new[] { PlaceholderHands.Make(PlaceholderHands.Pose.Exhale, 0), PlaceholderHands.Make(PlaceholderHands.Pose.Exhale, 1), PlaceholderHands.Make(PlaceholderHands.Pose.Exhale, 2) };
        }
    }
}

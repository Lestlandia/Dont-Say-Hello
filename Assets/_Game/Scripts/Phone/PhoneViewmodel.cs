using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DontSayHello
{
    /// Doom-style phone held in the left hand at the bottom-left of the screen (the cigarette hand is the right).
    /// Tab raises / lowers it with a short animation; it bobs while walking. The screen shows PhoneMap's texture.
    /// Drawn on a canvas in front of the world camera, so it goes through the low-res PS1 render.
    /// Put on the player's Camera together with PhoneMap.
    [RequireComponent(typeof(Camera))]
    [RequireComponent(typeof(PhoneMap))]
    public class PhoneViewmodel : MonoBehaviour
    {
        [Tooltip("Key that raises / lowers the phone.")]
        public Key toggleKey = Key.Tab;
        [Tooltip("Start with the phone raised.")]
        public bool startRaised = false;
        [Tooltip("Seconds for the raise / lower animation.")]
        public float raiseTime = 0.35f;

        [Header("Layout (in 320x240 reference pixels, from the bottom-left corner)")]
        [Tooltip("Position when raised.")]
        public Vector2 raisedOffset = new Vector2(16, -8);
        [Tooltip("Position when lowered (off screen).")]
        public Vector2 loweredOffset = new Vector2(10, -150);

        [Header("Bob")]
        public Vector2 bobAmount = new Vector2(3, 3);
        public float bobFrequency = 0.9f;

        [Header("Art (empty = generated placeholder)")]
        [Tooltip("Hand + phone sprite. The screen rect below is where the map is drawn on top of it.")]
        public Sprite handSprite;
        [Tooltip("Screen area inside the sprite, in sprite pixels (x, y, width, height from the bottom-left).")]
        public RectInt screenRect = new RectInt(16, 26, 52, 92);

        public bool IsRaised { get; private set; }

        PhoneMap map;
        PlayerController player;
        RectTransform root;
        float t; // 0 lowered .. 1 raised
        float bobPhase, bobWeight;

        void Start()
        {
            map = GetComponent<PhoneMap>();
            player = PlayerController.Instance;
            if (handSprite == null) handSprite = PlaceholderPhone.Make(out screenRect);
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
            canvas.planeDistance = cam.nearClipPlane + 0.015f; // just in front of the cigarette hand
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(320, 240);
            scaler.matchWidthOrHeight = 1f;

            var rootGO = new GameObject("Phone", typeof(RectTransform));
            rootGO.transform.SetParent(canvasGO.transform, false);
            root = rootGO.GetComponent<RectTransform>();
            root.anchorMin = root.anchorMax = Vector2.zero;
            root.pivot = Vector2.zero;
            var size = handSprite.rect.size;
            root.sizeDelta = size;

            var hand = new GameObject("Hand", typeof(RectTransform), typeof(Image));
            hand.transform.SetParent(root, false);
            var hr = hand.GetComponent<RectTransform>();
            hr.anchorMin = Vector2.zero; hr.anchorMax = Vector2.one; hr.offsetMin = hr.offsetMax = Vector2.zero;
            var img = hand.GetComponent<Image>();
            img.sprite = handSprite; img.raycastTarget = false;

            var screen = new GameObject("Screen", typeof(RectTransform), typeof(RawImage));
            screen.transform.SetParent(root, false);
            var sr = screen.GetComponent<RectTransform>();
            sr.anchorMin = sr.anchorMax = Vector2.zero; sr.pivot = Vector2.zero;
            sr.anchoredPosition = new Vector2(screenRect.x, screenRect.y);
            sr.sizeDelta = new Vector2(screenRect.width, screenRect.height);
            var raw = screen.GetComponent<RawImage>();
            raw.texture = map.Texture; raw.raycastTarget = false;
        }

        /// Put the phone away (e.g. when you start smoking).
        public void Lower() => IsRaised = false;

        Smoking smokingRef;
        bool SmokingNow()
        {
            if (smokingRef == null && PlayerController.Instance != null) smokingRef = PlayerController.Instance.GetComponent<Smoking>();
            return smokingRef != null && smokingRef.IsSmoking;
        }

        void Update()
        {
            if (root == null) return;
            var kb = DevConsole.IsOpen ? null : Keyboard.current;
            var pad = DevConsole.IsOpen ? null : Gamepad.current;
            if ((kb != null && toggleKey != Key.None && kb[toggleKey].wasPressedThisFrame) || (pad != null && pad.selectButton.wasPressedThisFrame))
                IsRaised = !IsRaised;
            if (IsRaised && SmokingNow()) IsRaised = false; // hands are busy smoking

            t = Mathf.MoveTowards(t, IsRaised ? 1f : 0f, Time.deltaTime / Mathf.Max(raiseTime, 0.01f));
            float e = t * t * (3f - 2f * t);
            root.gameObject.SetActive(t > 0.001f);

            float speed = player != null ? player.CurrentSpeed : 0f;
            float walk = player != null ? Mathf.Max(player.walkSpeed, 0.01f) : 3f;
            bobPhase += speed * bobFrequency * Time.deltaTime * Mathf.PI * 2f;
            bobWeight = Mathf.MoveTowards(bobWeight, Mathf.Clamp01(speed / walk), 4f * Time.deltaTime);
            Vector2 bob = new Vector2(Mathf.Sin(bobPhase * 0.5f + 1f) * bobAmount.x, -Mathf.Abs(Mathf.Cos(bobPhase * 0.5f + 1f)) * bobAmount.y) * bobWeight;

            Vector2 pos = Vector2.Lerp(loweredOffset, raisedOffset, e) + bob;
            root.anchoredPosition = new Vector2(Mathf.Round(pos.x), Mathf.Round(pos.y));
            root.localRotation = Quaternion.Euler(0f, 0f, (1f - e) * 12f); // tilts in while raising
        }
    }
}

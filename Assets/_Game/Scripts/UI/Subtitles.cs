using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DontSayHello
{
    /// Simple monochrome subtitles, bottom centre above the HUD, in the game's pixel font (no portraits, no names).
    /// Anyone can queue lines: Subtitles.Say("Hello?", 1.5f); Subtitles.Say("...", 2f, Subtitles.Dim);
    /// Lines play one after another. Creates itself the first time it's used; you can also put it on a GameObject
    /// to change the look. Console: "hello" plays the first-encounter lines, "say <text>" any line.
    public class Subtitles : MonoBehaviour
    {
        public static Subtitles Instance
        {
            get
            {
                if (instance == null) instance = new GameObject("Subtitles").AddComponent<Subtitles>();
                return instance;
            }
        }
        static Subtitles instance;

        public static readonly Color Bright = new Color(0.92f, 0.92f, 0.9f), Dim = new Color(0.6f, 0.6f, 0.58f);

        [Tooltip("Optional font (e.g. Fonts/mousetrap.ttf). Empty = the built-in 3x5 pixel font.")]
        public Font font;
        [Tooltip("Font size at 720p when a font is set.")]
        public int fontSize = 26;
        [Tooltip("Screen pixels per font pixel at 720p (the font is 5 pixels tall).")]
        public float pixelScale = 4f;
        [Tooltip("Distance of the line from the bottom of the screen at 720p.")]
        public float bottomOffset = 120f;
        [Tooltip("Fade in/out time (s).")]
        public float fade = 0.12f;

        /// A line is showing or waiting.
        public static bool Busy => instance != null && (instance.queue.Count > 0 || instance.showing);

        struct Line { public string text; public float seconds; public Color color; }
        readonly Queue<Line> queue = new Queue<Line>();
        bool showing;
        RawImage image;
        Text text;
        CanvasGroup group;
        Texture2D tex;

        public static void Say(string text, float seconds = 2f) => Say(text, seconds, Bright);

        public static void Say(string text, float seconds, Color color)
        {
            var s = Instance;
            s.queue.Enqueue(new Line { text = text, seconds = Mathf.Max(0.2f, seconds), color = color });
            if (!s.showing) s.StartCoroutine(s.Run());
        }

        public static void Clear()
        {
            if (instance == null) return;
            instance.queue.Clear();
            instance.StopAllCoroutines();
            instance.showing = false;
            if (instance.group != null) instance.group.alpha = 0f;
        }

        public static IEnumerator WaitUntilDone() { while (Busy) yield return null; }

        void Awake()
        {
            if (instance != null && instance != this) { Destroy(this); return; }
            instance = this;
            Build();
        }

        void OnDestroy() { if (instance == this) instance = null; if (tex != null) Destroy(tex); }

        void Build()
        {
            var canvasGO = new GameObject("Subtitles Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 101;   // above the HUD
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 1f;
            group = canvasGO.GetComponent<CanvasGroup>();
            group.alpha = 0f; group.interactable = false; group.blocksRaycasts = false;

            if (GameAssets.Get() != null && GameAssets.Get().font != null) font = GameAssets.Resolve(font);
            if (font != null)
            {
                var tgo = new GameObject("Line", typeof(RectTransform), typeof(Text), typeof(Outline));
                tgo.transform.SetParent(canvasGO.transform, false);
                text = tgo.GetComponent<Text>();
                text.font = font; text.fontSize = fontSize; text.alignment = TextAnchor.LowerCenter; text.raycastTarget = false;
                text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Overflow;
                tgo.GetComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.85f);
                var trt = text.rectTransform;
                trt.anchorMin = trt.anchorMax = new Vector2(0.5f, 0f);
                trt.pivot = new Vector2(0.5f, 0f);
                trt.anchoredPosition = new Vector2(0f, bottomOffset);
                trt.sizeDelta = new Vector2(900f, fontSize * 3f);
                return;
            }
            var go = new GameObject("Line", typeof(RectTransform), typeof(RawImage));
            go.transform.SetParent(canvasGO.transform, false);
            image = go.GetComponent<RawImage>();
            image.raycastTarget = false;
            var rt = image.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, bottomOffset);
        }

        IEnumerator Run()
        {
            showing = true;
            while (queue.Count > 0)
            {
                var line = queue.Dequeue();
                Render(line.text, line.color);
                for (float t = 0f; t < line.seconds; t += Time.unscaledDeltaTime)
                {
                    float a = Mathf.Min(1f, t / Mathf.Max(0.01f, fade), (line.seconds - t) / Mathf.Max(0.01f, fade));
                    group.alpha = Mathf.Clamp01(a);
                    yield return null;
                }
                group.alpha = 0f;
                yield return new WaitForSecondsRealtime(0.15f);
            }
            showing = false;
        }

        /// Draws the text with a 1-pixel black outline into a small point-filtered texture.
        void Render(string line, Color color)
        {
            if (text != null) { text.text = line; text.color = color; return; }
            RenderPixels(line, color);
        }

        void RenderPixels(string text, Color color)
        {
            int w = Mathf.Max(1, PixelFont.Width(text)) + 2, h = PixelFont.MtRows + 2;
            if (tex == null || tex.width != w || tex.height != h)
            {
                if (tex != null) Destroy(tex);
                tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            }
            var px = new Color32[w * h];
            var shadow = new Color32(0, 0, 0, 220);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (dx != 0 || dy != 0) PixelFont.Draw(px, w, h, text, 1 + dx, h - 2 + dy, shadow);
            PixelFont.Draw(px, w, h, text, 1, h - 2, color);
            tex.SetPixels32(px);
            tex.Apply();
            image.texture = tex;
            image.rectTransform.sizeDelta = new Vector2(w, h) * pixelScale;
        }
    }
}

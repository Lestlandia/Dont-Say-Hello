using UnityEngine;
using UnityEngine.UI;

namespace DontSayHello
{
    /// A pixel-art meter: icon + frame + a row of blocks that fill it (Alexander's HUD art in Sprites/Resources/Hud).
    /// All sizes are in art pixels; the HUD canvas scales them by a whole number so pixels stay square.
    /// Blocks simply switch off one by one as the value drops (no flashing or fading by default).
    public class BlockMeter : MonoBehaviour
    {
        [Header("Art")]
        public Sprite icon, frame, block;

        [Header("Layout (art pixels)")]
        [Tooltip("Number of blocks. 0 = as many as fit in the frame's inside.")]
        public int blockCount = 0;
        [Tooltip("Inside of the frame where blocks go: left, bottom, right, top border thickness.")]
        public Vector4 frameBorder = new Vector4(2, 2, 2, 2);
        [Tooltip("Width of one block. 0 = the sprite's own width (4). Wider blocks are 9-sliced so the 1px bevel stays 1px.")]
        public int blockWidth = 8;
        [Tooltip("Gap between blocks.")]
        public int spacing = 0;
        [Tooltip("Gap between icon and frame.")]
        public int iconGap = 0;
        [Tooltip("Fill from the right instead of the left.")]
        public bool rightToLeft = false;

        [Header("Fill")]
        [Tooltip("Round a partly filled block up (true) or down (false). Ignored when partialAlpha is on.")]
        public bool roundUp = true;
        [Tooltip("Show the partly filled last block faded in proportion.")]
        public bool partialAlpha = false;
        [Tooltip("Below this fraction the filled blocks blink. 0 = never.")]
        [Range(0f, 1f)] public float lowWarning = 0f;
        public float blinkSpeed = 4f;
        [Tooltip("Flash time of a block that just turned on / off. 0 = no flash/fade.")]
        public float popTime = 0f;
        [Tooltip("Brightness of blocks that are filled.")]
        public Color onColor = Color.white;
        [Tooltip("Blocks above the current maximum (e.g. stamina capped by low sanity).")]
        public Color lockedColor = new Color(1f, 1f, 1f, 0.12f);
        [Tooltip("Tint when dimmed (e.g. exhausted).")]
        public Color dimColor = new Color(0.45f, 0.45f, 0.45f, 1f);

        Image[] blocks;
        float[] pop;          // >0 flashing on, <0 fading off
        bool[] wasOn;
        bool built;

        public Vector2 Size { get; private set; }

        public void Build()
        {
            if (built) return;
            built = true;
            var rt = (RectTransform)transform;
            float ix = 0f;
            if (icon != null)
            {
                var ic = Img("Icon", icon);
                Px(ic.rectTransform, 0, 0, icon.rect.width, icon.rect.height);
                ix = icon.rect.width + iconGap;
            }
            Vector2 fs = frame != null ? frame.rect.size : new Vector2(192, 32);
            if (frame != null) Px(Img("Frame", frame).rectTransform, ix, 0, fs.x, fs.y);

            float innerW = fs.x - frameBorder.x - frameBorder.z, innerH = fs.y - frameBorder.y - frameBorder.w;
            float bw = blockWidth > 0 ? blockWidth : (block != null ? block.rect.width : 4f), bh = block != null ? block.rect.height : innerH;
            int n = blockCount > 0 ? blockCount : Mathf.Max(1, Mathf.FloorToInt((innerW + spacing) / (bw + spacing)));
            float used = n * bw + (n - 1) * spacing;
            float x0 = ix + frameBorder.x + Mathf.Floor((innerW - used) * 0.5f);
            float y0 = frameBorder.y + Mathf.Floor((innerH - bh) * 0.5f);

            blocks = new Image[n]; pop = new float[n]; wasOn = new bool[n];
            for (int i = 0; i < n; i++)
            {
                int slot = rightToLeft ? n - 1 - i : i;
                var b = Img("Block " + i, block);
                Px(b.rectTransform, x0 + slot * (bw + spacing), y0, bw, bh);
                b.color = Color.clear;
                blocks[i] = b;
            }
            Size = new Vector2(ix + fs.x, Mathf.Max(fs.y, icon != null ? icon.rect.height : 0));
            rt.sizeDelta = Size;
        }

        /// value and cap are 0..1 of the full meter (cap = current maximum, 1 = no cap). dim = greyed out.
        public void Set(float value, float cap = 1f, bool dim = false)
        {
            if (!built) Build();
            value = Mathf.Clamp01(value); cap = Mathf.Clamp01(cap);
            int n = blocks.Length;
            float f = value * n;
            int full = partialAlpha ? Mathf.FloorToInt(f) : (roundUp ? Mathf.CeilToInt(f - 0.001f) : Mathf.FloorToInt(f + 0.001f));
            int capN = Mathf.CeilToInt(cap * n - 0.001f);
            bool low = value > 0f && value <= lowWarning;
            float blink = low ? 0.55f + 0.45f * Mathf.Cos(Time.unscaledTime * blinkSpeed * Mathf.PI * 2f) : 1f;

            for (int i = 0; i < n; i++)
            {
                bool on = i < full;
                float partial = (partialAlpha && i == full) ? f - full : 0f;
                if (on != wasOn[i]) { pop[i] = popTime <= 0f ? 0f : (on ? popTime : -popTime); wasOn[i] = on; }

                Color c;
                if (on || partial > 0f)
                {
                    c = dim ? dimColor : onColor;
                    c.a *= on ? blink : partial;
                    if (pop[i] > 0f) c = Color.Lerp(c, Color.white * 1.5f, pop[i] / popTime);   // flash on
                }
                else if (pop[i] < 0f) { c = dim ? dimColor : onColor; c.a = -pop[i] / popTime * 0.8f; }  // fade off
                else c = i < capN ? Color.clear : lockedColor;

                if (pop[i] != 0f)
                {
                    pop[i] = pop[i] > 0f ? Mathf.Max(0f, pop[i] - Time.unscaledDeltaTime) : Mathf.Min(0f, pop[i] + Time.unscaledDeltaTime);
                }
                if (blocks[i].color != c) blocks[i].color = c;   // only touch the canvas when something changes
            }
        }

        Image Img(string name, Sprite s)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(transform, false);
            var img = go.GetComponent<Image>();
            img.sprite = s; img.raycastTarget = false;
            img.type = s != null && s.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            if (s == null) img.color = new Color(0.5f, 0.5f, 0.5f);
            return img;
        }

        static void Px(RectTransform r, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = Vector2.zero; r.pivot = Vector2.zero;
            r.anchoredPosition = new Vector2(x, y); r.sizeDelta = new Vector2(w, h);
        }

        /// Load a sprite from Resources (works whether the png is imported as Sprite or as plain Texture).
        public static Sprite Load(string path)
        {
            var s = Resources.Load<Sprite>(path);
            if (s != null) return s;
            var t = Resources.Load<Texture2D>(path);
            if (t == null) { Debug.LogWarning("BlockMeter: missing Resources/" + path); return null; }
            t.filterMode = FilterMode.Point;
            var border = path.EndsWith("bloock") ? Vector4.one : Vector4.zero;   // keep the block's 1px bevel when stretched
            return Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        }
    }
}

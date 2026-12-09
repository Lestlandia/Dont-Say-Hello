using UnityEngine;

namespace DontSayHello
{
    /// Shared look for the menus: black, mousetrap, grey text, white when hovered.
    public static class MenuGUI
    {
        static Texture2D black, white;
        static GUIStyle title, text, button, small;

        public static float U => Mathf.Max(1f, Screen.height / 720f);

        public static void Black(float alpha = 1f)
        {
            if (black == null) { black = new Texture2D(1, 1); black.SetPixel(0, 0, Color.black); black.Apply(); }
            var c = GUI.color; GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), black);
            GUI.color = c;
        }

        static GUIStyle Make(int size, TextAnchor a, Color col, bool wrap = false)
            => new GUIStyle { font = GameAssets.GameFont, fontSize = Mathf.RoundToInt(size * U), alignment = a, wordWrap = wrap, richText = false, normal = { textColor = col } };

        public static GUIStyle Title => title != null && title.fontSize == Mathf.RoundToInt(64 * U) ? title : title = Make(64, TextAnchor.MiddleCenter, new Color(0.85f, 0.85f, 0.85f));
        public static GUIStyle Text => text != null && text.fontSize == Mathf.RoundToInt(22 * U) ? text : text = Make(22, TextAnchor.UpperLeft, new Color(0.75f, 0.75f, 0.75f), true);
        public static GUIStyle Small => small != null && small.fontSize == Mathf.RoundToInt(16 * U) ? small : small = Make(16, TextAnchor.MiddleCenter, new Color(0.45f, 0.45f, 0.45f));
        public static GUIStyle Button
        {
            get
            {
                if (button != null && button.fontSize == Mathf.RoundToInt(30 * U)) return button;
                button = Make(30, TextAnchor.MiddleCenter, new Color(0.55f, 0.55f, 0.55f));
                button.hover.textColor = Color.white; button.active.textColor = new Color(0.8f, 0.8f, 0.8f);
                return button;
            }
        }

        /// A centred text button at row y (in 720p units). "Back" plays the back sound.
        public static bool Item(float y, string label)
        {
            float u = U, w = 420f * u, h = 44f * u;
            var r = new Rect((Screen.width - w) * 0.5f, y * u, w, h);
            bool hot = keyMode ? counter == nav : r.Contains(Event.current.mousePosition);
            return Btn(r, hot ? "> " + label + " <" : label, Button, label == "Back", label);
        }

        /// GUI.Button with hover / select / back sounds (Resources/UI/ui_hover, ui_select, ui_back).
        /// Highlighted (mouse over it, or picked with the keys / pad): inverted, black text on a light bar, instantly
        /// (IMGUI ignores hover colours on styles without a background). nav = false: the keys skip it.
        public static bool Btn(Rect r, string label, GUIStyle st, bool back = false, string soundId = null, bool nav = true)
        {
            int idx = nav ? counter++ : -1; Track();
            bool mouseOver = r.Contains(Event.current.mousePosition);
            bool hot = keyMode ? idx >= 0 && idx == MenuGUI.nav : mouseOver;
            LastHot = hot;
            if (hot) HotBar(r);
            if (hot) st = new GUIStyle(st) { normal = { textColor = Color.black, background = st.normal.background }, hover = { textColor = Color.black }, active = { textColor = Color.black } };
            if (!keyMode && Event.current.type == EventType.Repaint && mouseOver)
            {
                string id = (soundId ?? label) + r.y.ToString("0");
                if (id != hovered) { hovered = id; Play("UI/ui_hover", 0.6f); }
                hoverFrame = Time.frameCount;
            }
            else if (Event.current.type == EventType.Repaint && hovered != null && Time.frameCount - hoverFrame > 1) hovered = null;
            bool hit = GUI.Button(r, label, st);
            if (!hit && hot && keyMode && confirm) { confirm = false; hit = true; }
            if (hit) Play(back ? "UI/ui_back" : "UI/ui_select", 0.9f);
            return hit;
        }

        /// The light bar behind a highlighted entry.
        public static void HotBar(Rect r)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (white == null) { white = new Texture2D(1, 1); white.SetPixel(0, 0, Color.white); white.Apply(); }
            var c = GUI.color; GUI.color = new Color(0.85f, 0.85f, 0.85f, 1f);
            GUI.DrawTexture(r, white);
            GUI.color = c;
        }

        // ------------------------------------------------------------------ keyboard / gamepad navigation
        // Arrows / WASD / d-pad / left stick move the highlight, Enter / Space / pad South confirm, left / right change
        // a value row, Esc / pad East go back. Moving the mouse hands the highlight back to the mouse.

        static int counter, frameMax, lastCount, nav, inputFrame = -1, swallowFrame = -1;
        static bool keyMode, confirm, back; static int lr;
        /// Was the last Btn drawn highlighted (for labels drawn over it).
        public static bool LastHot { get; private set; }

        /// Call at the top of every menu OnGUI (every event): numbers the entries and reads the keys once per frame.
        public static void Begin()
        {
            counter = 0;
            if (Time.frameCount == inputFrame) return;
            inputFrame = Time.frameCount;
            lastCount = Mathf.Max(frameMax, 0); frameMax = 0;
            confirm = back = false; lr = 0;
            var kb = UnityEngine.InputSystem.Keyboard.current; var pad = UnityEngine.InputSystem.Gamepad.current; var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse != null && mouse.delta.ReadValue().sqrMagnitude > 1f) keyMode = false;
            if (Controls.Rebinding || Time.frameCount - Controls.LastRebindEndFrame <= 1 || Time.frameCount == swallowFrame) return;   // that key was for the rebind / the pause
            bool text = GUIUtility.keyboardControl != 0;   // typing a seed: letters are text
            bool up = false, down = false, left = false, right = false;
            if (kb != null)
            {
                up = kb.upArrowKey.wasPressedThisFrame || (!text && kb.wKey.wasPressedThisFrame);
                down = kb.downArrowKey.wasPressedThisFrame || (!text && kb.sKey.wasPressedThisFrame);
                left = kb.leftArrowKey.wasPressedThisFrame || (!text && kb.aKey.wasPressedThisFrame);
                right = kb.rightArrowKey.wasPressedThisFrame || (!text && kb.dKey.wasPressedThisFrame);
                confirm = kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || (!text && kb.spaceKey.wasPressedThisFrame);
                back = kb.escapeKey.wasPressedThisFrame;
            }
            if (pad != null)
            {
                up |= pad.dpad.up.wasPressedThisFrame || pad.leftStick.up.wasPressedThisFrame;
                down |= pad.dpad.down.wasPressedThisFrame || pad.leftStick.down.wasPressedThisFrame;
                left |= pad.dpad.left.wasPressedThisFrame || pad.leftStick.left.wasPressedThisFrame;
                right |= pad.dpad.right.wasPressedThisFrame || pad.leftStick.right.wasPressedThisFrame;
                confirm |= pad.buttonSouth.wasPressedThisFrame;
                back |= pad.buttonEast.wasPressedThisFrame;
            }
            if (up || down || left || right || confirm)
            {
                if (!keyMode) { keyMode = true; GUIUtility.keyboardControl = 0; up = down = left = right = confirm = false; Play("UI/ui_hover", 0.6f); }   // first press just shows the highlight
            }
            if (!keyMode) confirm = false;
            int n = Mathf.Max(lastCount, 1);
            nav = Mathf.Clamp(nav, 0, n - 1);
            if (up) { nav = (nav - 1 + n) % n; Play("UI/ui_hover", 0.6f); }
            if (down) { nav = (nav + 1) % n; Play("UI/ui_hover", 0.6f); }
            lr = left ? -1 : right ? 1 : 0;
        }

        /// Called after each entry is numbered; remembers how many there are for wrapping.
        static void Track() { if (counter > frameMax) frameMax = counter; }

        /// A value row ("<  Volume 80%  >"): one stop for the keys; left / right while it is highlighted give -1 / +1.
        public static int ValueRow(Rect r, out bool hot)
        {
            int idx = counter++; Track();
            hot = keyMode && idx == nav;
            if (hot) HotBar(r);
            if (hot && lr != 0) { int d = lr; lr = 0; Play("UI/ui_select", 0.7f); return d; }
            return 0;
        }

        /// Esc / pad East this frame (once). Menus use it to go back a page.
        public static bool Back()
        {
            if (!back) return false;
            back = false; Play("UI/ui_back", 0.9f);
            return true;
        }

        /// Ignore the keys for the rest of this frame (the Esc that just opened the pause menu).
        public static void SwallowThisFrame() { swallowFrame = Time.frameCount; confirm = back = false; lr = 0; }

        /// Start a new page with the first entry highlighted.
        public static void ResetNav() { nav = 0; }

        static string hovered; static int hoverFrame;
        static AudioSource sfx;
        static readonly System.Collections.Generic.Dictionary<string, AudioClip> clips = new System.Collections.Generic.Dictionary<string, AudioClip>();

        /// Plays a UI sound (2D, unaffected by pause / time scale; the volume option applies through AudioListener.volume).
        public static void Play(string path, float vol)
        {
            if (!clips.TryGetValue(path, out var c)) clips[path] = c = Resources.Load<AudioClip>(path);
            if (c == null) return;
            if (sfx == null)
            {
                var go = new GameObject("UI sounds") { hideFlags = HideFlags.HideAndDontSave };
                Object.DontDestroyOnLoad(go);
                sfx = go.AddComponent<AudioSource>();
                sfx.spatialBlend = 0f; sfx.ignoreListenerPause = true; sfx.playOnAwake = false;
            }
            sfx.PlayOneShot(c, vol);
        }

        public static void Centered(float y, float h, string s, GUIStyle st)
            => GUI.Label(new Rect(0, y * U, Screen.width, h * U), s, st);

        public static void FreeCursor() { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }

        public static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}

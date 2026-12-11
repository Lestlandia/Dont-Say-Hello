using UnityEngine;

namespace DontSayHello
{
    /// Shared look for the menus: black, mousetrap, grey text, white when hovered.
    public static class MenuGUI
    {
        static Texture2D black, white;
        static GUIStyle title, text, button, small;

        public static float U => Mathf.Max(1f, Screen.height / 720f);
        /// Centre line of the menu items (screen pixels); negative = the middle of the screen. The main menu puts its
        /// column on the left, over the street backdrop.
        public static float ColumnX = -1f;
        public static float CX => ColumnX >= 0f ? ColumnX : Screen.width * 0.5f;
        /// Text over a live scene (main menu backdrop): light text with a 1-px dark outline, so fog and snow never wash it out.
        public static bool Outlined;
        public static readonly Color Lit = new Color(225f / 255f, 226f / 255f, 230f / 255f), Ink = new Color(10f / 255f, 10f / 255f, 12f / 255f);

        /// GUI.Label, outlined and brightened while Outlined is on.
        public static void Label(Rect r, string s, GUIStyle st)
        {
            if (!Outlined) { GUI.Label(r, s, st); return; }
            if (Event.current.type == EventType.Repaint)
            {
                var o = new GUIStyle(st) { normal = { textColor = Ink, background = null } };
                float k = Mathf.Max(1f, Mathf.Round(U));
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++)
                        if (dx != 0 || dy != 0) GUI.Label(new Rect(r.x + dx * k, r.y + dy * k, r.width, r.height), s, o);
            }
            var b = new GUIStyle(st) { normal = { textColor = Bright(st.normal.textColor), background = st.normal.background } };
            GUI.Label(r, s, b);
        }
        static Color Bright(Color c) => Color.Lerp(c, Lit, 0.65f);

        static Texture2D glareTex;
        public static void White(float alpha)
        {
            if (glareTex == null) { glareTex = new Texture2D(1, 1); glareTex.SetPixel(0, 0, new Color(0.92f, 0.94f, 1f)); glareTex.Apply(); }
            var c = GUI.color; GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), glareTex);
            GUI.color = c;
        }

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
        /// The in-game subtitle look (Subtitles), for lines drawn over a black screen.
        public static GUIStyle Subtitle => subtitle != null && subtitle.fontSize == Mathf.RoundToInt(26 * U) ? subtitle : subtitle = Make(26, TextAnchor.LowerCenter, Subtitles.Bright, true);
        static GUIStyle subtitle;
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

        /// A text button like Item, w units wide, centred dx units right of the column centre (720p units): two side by side.
        public static bool ItemAt(float dx, float y, float w, string label)
        {
            float u = U;
            var r = new Rect(CX + (dx - w * 0.5f) * u, y * u, w * u, 44f * u);
            bool hot = keyMode ? counter == nav : r.Contains(MousePos);
            return Btn(r, hot ? "> " + label + " <" : label, Button, label == "Back", label);
        }

        /// A centred text button at row y (in 720p units). "Back" plays the back sound.
        public static bool Item(float y, string label)
        {
            float u = U, w = 420f * u, h = 44f * u;
            var r = new Rect(CX - w * 0.5f, y * u, w, h);
            bool hot = keyMode ? counter == nav : r.Contains(MousePos);
            return Btn(r, hot ? "> " + label + " <" : label, Button, label == "Back", label);
        }

        /// GUI.Button with hover / select / back sounds (Resources/UI/ui_hover, ui_select, ui_back).
        /// Highlighted (mouse over it, or picked with the keys / pad): inverted, black text on a light bar, instantly
        /// (IMGUI ignores hover colours on styles without a background). nav = false: the keys skip it.
        public static bool Btn(Rect r, string label, GUIStyle st, bool back = false, string soundId = null, bool nav = true)
        {
            int idx = nav ? counter++ : -1; Track();
            bool mouseOver = r.Contains(MousePos);
            bool hot = keyMode ? idx >= 0 && idx == MenuGUI.nav : mouseOver;
            LastHot = hot;
            if (hot) HotBar(r);
            if (hot) st = new GUIStyle(st) { normal = { textColor = Color.black, background = st.normal.background }, hover = { textColor = Color.black }, active = { textColor = Color.black } };
            else if (Outlined)
            {
                // the outline behind, the label itself brighter (the button below draws it)
                if (Event.current.type == EventType.Repaint)
                {
                    var o = new GUIStyle(st) { normal = { textColor = Ink, background = null } };
                    float k = Mathf.Max(1f, Mathf.Round(U));
                    for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++)
                            if (dx != 0 || dy != 0) GUI.Label(new Rect(r.x + dx * k, r.y + dy * k, r.width, r.height), label, o);
                }
                st = new GUIStyle(st) { normal = { textColor = Bright(st.normal.textColor), background = st.normal.background }, hover = { textColor = Lit }, active = { textColor = Lit } };
            }
            if (!keyMode && Event.current.type == EventType.Repaint && mouseOver)
            {
                string id = (soundId ?? label) + r.y.ToString("0");
                if (id != hovered) { hovered = id; Play("UI/ui_hover", 0.6f); }
                hoverFrame = Time.frameCount;
            }
            else if (Event.current.type == EventType.Repaint && hovered != null && Time.frameCount - hoverFrame > 1) hovered = null;
            bool hit = GUI.Button(r, label, st);   // IMGUI click: same coordinates as the drawn rect on every platform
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
        /// The highlight follows the keys / pad (not the mouse).
        public static bool KeyMode => keyMode;
        static Vector2 keyMouseAt;

        /// The mouse in GUI coordinates, from IMGUI itself (so hover and click always agree with the drawn rects).
        public static Vector2 MousePos => Event.current.mousePosition;
        /// Was the last Btn drawn highlighted (for labels drawn over it).
        public static bool LastHot { get; private set; }

        /// Call at the top of every menu OnGUI (every event): numbers the entries and reads the keys once per frame.
        public static void Begin()
        {
            counter = 0;
            LastBeginFrame = Time.frameCount;
            if (pacer == null)
            {
                var go = new GameObject("Menu frame pacer") { hideFlags = HideFlags.HideAndDontSave };
                Object.DontDestroyOnLoad(go);
                pacer = go.AddComponent<Pacer>();
            }
            if (Time.frameCount == inputFrame) return;
            inputFrame = Time.frameCount;
            lastCount = Mathf.Max(frameMax, 0); frameMax = 0;
            rowsLast.Clear(); rowsLast.AddRange(rowsBuilding); rowsBuilding.Clear();   // the card rows drawn last frame
            confirm = back = false; lr = 0;
            var kb = UnityEngine.InputSystem.Keyboard.current; var pad = UnityEngine.InputSystem.Gamepad.current; var mouse = UnityEngine.InputSystem.Mouse.current;
            // any real mouse movement hands the highlight back to the mouse (summed, so slow moves at high FPS count too)
            if (mouse != null)
            {
                Vector2 mp = mouse.position.ReadValue();
                if (!keyMode) keyMouseAt = mp;
                else if ((mp - keyMouseAt).sqrMagnitude > 9f || mouse.leftButton.wasPressedThisFrame) keyMode = false;
            }
            if (Controls.Rebinding || Time.frameCount - Controls.LastRebindEndFrame <= 1 || Time.frameCount == swallowFrame || DevConsole.BlocksInput) return;   // ...or for the console   // that key was for the rebind / the pause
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
            if (up) { nav = StepVertical(nav, -1, n); Play("UI/ui_hover", 0.6f); }
            if (down) { nav = StepVertical(nav, 1, n); Play("UI/ui_hover", 0.6f); }
            lr = left ? -1 : right ? 1 : 0;
        }

        /// Frame of the last MenuGUI.Begin (a menu is being drawn). DisplaySettings caps menus to the monitor's rate.
        public static int LastBeginFrame { get; private set; } = -100;
        static Pacer pacer;
        sealed class Pacer : MonoBehaviour { void Update() => DisplaySettings.UpdateFrameLimit(); }

        /// Called after each entry is numbered; remembers how many there are for wrapping.
        static void Track() { if (counter > frameMax) frameMax = counter; }

        /// A value row ("<  Volume 80%  >"): one stop for the keys; left / right while it is highlighted give -1 / +1.
        public static int ValueRow(Rect r, out bool hot)
        {
            int idx = counter++; Track();
            hot = keyMode ? idx == nav : r.Contains(MousePos);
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

        /// Start a new page with the first entry (or entry `first`) highlighted.
        public static void ResetNav(int first = 0) { nav = first; }

        /// Index the next entry will get (a card row notes where it starts).
        public static int NextIndex => counter;

        /// A row of `count` entries from index `first` (cards or buttons side by side): left / right move the key highlight
        /// along it; up / down leave the row (to the entry before / after it), and coming into a row lands on its
        /// `picked` entry (the chosen card), else on its first.
        public static void RowNav(int first, int count, int picked = -1)
        {
            bool known = false;
            foreach (var rw in rowsBuilding) if (rw.first == first) { known = true; break; }
            if (!known) rowsBuilding.Add(new NavRow { first = first, count = count, picked = picked });
            if (!keyMode || lr == 0 || nav < first || nav >= first + count) return;
            int to = Mathf.Clamp(nav + lr, first, first + count - 1);
            lr = 0;
            if (to != nav) { nav = to; Play("UI/ui_hover", 0.6f); }
        }

        struct NavRow { public int first, count, picked; }
        static readonly System.Collections.Generic.List<NavRow> rowsBuilding = new System.Collections.Generic.List<NavRow>(), rowsLast = new System.Collections.Generic.List<NavRow>();

        static int RowAt(int idx)
        {
            for (int r = 0; r < rowsLast.Count; r++) if (idx >= rowsLast[r].first && idx < rowsLast[r].first + rowsLast[r].count) return r;
            return -1;
        }

        /// Up / down: one entry, or out of a whole row; into a row = its picked entry.
        static int StepVertical(int from, int dir, int n)
        {
            int r = RowAt(from);
            int to = r < 0 ? from + dir : dir > 0 ? rowsLast[r].first + rowsLast[r].count : rowsLast[r].first - 1;
            to = ((to % n) + n) % n;
            int r2 = RowAt(to);
            if (r2 >= 0 && r2 != r)
            {
                var row = rowsLast[r2];
                to = row.picked >= row.first && row.picked < row.first + row.count ? row.picked : row.first;
            }
            return Mathf.Clamp(to, 0, n - 1);
        }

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
            => Label(new Rect(CX - Screen.width * 0.5f, y * U, Screen.width, h * U), s, st);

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

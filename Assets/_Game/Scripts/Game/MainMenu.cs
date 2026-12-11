using UnityEngine;
using UnityEngine.SceneManagement;

namespace DontSayHello
{
    /// Title screen: Start Game (town size + optional seed), Options, Credits, Exit, in a column on the left over a live
    /// street (MenuBackdrop: one fixed street, slowly swaying view). Loads the seeded city scene.
    public class MainMenu : MonoBehaviour
    {
        public string cityScene = "City_Seeded";
        enum Page { Main, Size, Options, Credits, Warning }
        Page page;
        static bool warned;   // the viewer discretion screen shows once per launch
        float warningAt;

        void Start()
        {
            MenuGUI.FreeCursor();
            if (!warned) { page = Page.Warning; warningAt = Time.unscaledTime; }
            gameObject.AddComponent<MenuBackdrop>();   // its camera is the main camera
            if (Camera.main == null)
            {
                var cam = new GameObject("Menu camera").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black; cam.cullingMask = 0;
                cam.gameObject.AddComponent<AudioListener>();
            }
        }

        void Update()
        {
            if (page != Page.Warning || Time.unscaledTime - warningAt < 0.8f) return;
            var kb = UnityEngine.InputSystem.Keyboard.current; var ms = UnityEngine.InputSystem.Mouse.current; var pad = UnityEngine.InputSystem.Gamepad.current;
            bool any = (kb != null && kb.anyKey.wasPressedThisFrame) || (ms != null && (ms.leftButton.wasPressedThisFrame || ms.rightButton.wasPressedThisFrame))
                       || (pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame));
            if (!any) return;
            warned = true; page = Page.Main;
            MenuGUI.ResetNav(); MenuGUI.SwallowThisFrame();
        }

        void Warning()
        {
            float u = MenuGUI.U, w = Mathf.Min(Screen.width - 80f * u, 900f * u), x = (Screen.width - w) * 0.5f;
            var head = new GUIStyle(MenuGUI.Title) { fontSize = Mathf.RoundToInt(44 * u) };
            GUI.Label(new Rect(0, 90 * u, Screen.width, 60 * u), "VIEWER DISCRETION ADVISED", head);
            var body = new GUIStyle(MenuGUI.Text) { alignment = TextAnchor.UpperCenter, wordWrap = true, fontSize = Mathf.RoundToInt(21 * u) };
            GUI.Label(new Rect(x, 190 * u, w, 360 * u),
                "This game is based on true events.\n\n" +
                "It contains jumpscares, loud sudden sounds, flashing and glitching visual effects, blood and violence, stalking, smoking, and references to domestic abuse.\n\n" +
                "Some players may experience seizures when exposed to flashing images. If you have a history of epilepsy or seizures, consult a doctor before playing.\n\n" +
                "Play with headphones. Play in the dark. Don't say hello.", body);
            float blink = 0.45f + 0.35f * Mathf.Sin(Time.unscaledTime * 2.5f);
            var key = new GUIStyle(MenuGUI.Small) { fontSize = Mathf.RoundToInt(20 * u) };
            key.normal.textColor = new Color(0.8f, 0.8f, 0.8f, Time.unscaledTime - warningAt < 0.8f ? 0f : blink);
            GUI.Label(new Rect(0, 620 * u, Screen.width, 40 * u), "Press any key", key);
        }

        void OnGUI()
        {
            MenuGUI.ColumnX = -1f; MenuGUI.Outlined = false;
            if (page == Page.Warning || !MenuBackdrop.Ready) MenuGUI.Black();
            if (page == Page.Warning) { Warning(); return; }   // no menu keys here (they would switch the menu to key mode)
            if (page == Page.Options) MenuGUI.Black(0.82f);   // the long option lists stay in the middle, over a dimmed street
            else
            {
                Shade();
                MenuGUI.ColumnX = Mathf.Max(300f * MenuGUI.U, Screen.width * 0.25f);
                MenuGUI.Outlined = MenuBackdrop.Ready;
            }
            MenuGUI.Begin();
            MenuGUI.Centered(page == Page.Main ? 140 : 72, 90, "Don't Say Hello", MenuGUI.Title);   // higher on every sub-page: nothing under it overlaps
            if ((page == Page.Size || page == Page.Credits) && MenuGUI.Back()) { page = Page.Main; MenuGUI.ResetNav(); }
            switch (page)
            {
                case Page.Main:
                    if (MenuGUI.Item(330, "Start Game")) { page = Page.Size; LoadSize(); MenuGUI.ResetNav((int)Difficulty.Current); }   // keys start on the picked difficulty
                    if (MenuGUI.Item(390, "Options")) { OptionsMenu.Open(); page = Page.Options; MenuGUI.ResetNav(); }
                    if (MenuGUI.Item(450, "Credits")) { page = Page.Credits; MenuGUI.ResetNav(); }
                    if (MenuGUI.Item(510, "Exit Game")) MenuGUI.Quit();
                    break;
                case Page.Size:
                    tip = null;
                    MenuGUI.Centered(172, 22, "Difficulty", MenuGUI.Small);
                    DifficultyCards(198);
                    MenuGUI.Centered(308, 22, "Size of the town", MenuGUI.Small);
                    SizeCards(332);
                    SeedField(482);
                    // the cards only pick; this starts the run with the picked difficulty, size and the seed field
                    MenuGUI.RowNav(MenuGUI.NextIndex, 2, MenuGUI.NextIndex);   // down from the sizes lands on Start Game
                    if (MenuGUI.ItemAt(-150f, 602, 280f, "Start Game")) Begin(CityRuntime.Size);
                    if (MenuGUI.ItemAt(150f, 602, 280f, "Back")) { page = Page.Main; MenuGUI.ResetNav(); }
                    break;
                case Page.Credits:
                    Credits();
                    break;
                case Page.Options:
                    if (OptionsMenu.Draw()) page = Page.Main;
                    break;
            }
            if (page == Page.Size) Tooltip();
            var ver = new GUIStyle(MenuGUI.Small) { alignment = TextAnchor.LowerRight };
            MenuGUI.Outlined = MenuBackdrop.Ready;   // over the street, also on the options page
            MenuGUI.Label(new Rect(0, 0, Screen.width - 16 * MenuGUI.U, Screen.height - 12 * MenuGUI.U), "beta " + Application.version, ver);
            MenuGUI.ColumnX = -1f; MenuGUI.Outlined = false;   // the pause and options menus elsewhere stay centred
        }

        // ------------------------------------------------------------------ Start Game page: difficulty cards, sizes, tooltip

        string tipTitle; string[] tip; Vector2 tipAnchor;   // anchor: where the tooltip goes when the keys drive the menu
        GUIStyle cardStyle, cardName, sizeName, tipHead, tipLine;
        Texture2D pixel;

        /// Restless / Insomniac / Incubus side by side: face + name; the picked one framed, the highlighted one inverted.
        void DifficultyCards(float y)
        {
            float u = MenuGUI.U, cw = 128f * u, ch = 98f * u, gap = 14f * u, x0 = MenuGUI.CX - (3f * cw + 2f * gap) * 0.5f;
            int k = Mathf.Max(1, Mathf.RoundToInt(2f * u)), line = Mathf.Max(1, Mathf.RoundToInt(u));
            if (cardStyle == null) cardStyle = new GUIStyle();
            if (cardName == null || cardName.fontSize != Mathf.RoundToInt(22 * u))
                cardName = new GUIStyle(MenuGUI.Button) { fontSize = Mathf.RoundToInt(22 * u), alignment = TextAnchor.MiddleCenter };
            MenuGUI.RowNav(MenuGUI.NextIndex, 3, MenuGUI.NextIndex + (int)Difficulty.Current);
            int tallest = 0;
            for (int i = 0; i < 3; i++) tallest = Mathf.Max(tallest, MenuIcons.FaceHeight((Difficulty.Level)i));
            for (int i = 0; i < 3; i++)
            {
                var l = (Difficulty.Level)i;
                var r = new Rect(Mathf.Round(x0 + i * (cw + gap)), Mathf.Round(y * u), Mathf.Round(cw), Mathf.Round(ch));
                if (MenuGUI.Btn(r, "", cardStyle, false, Difficulty.Names[i])) Difficulty.Set(l);
                bool hot = MenuGUI.LastHot, sel = Difficulty.Current == l;
                if (hot) { tipTitle = Difficulty.Names[i]; tip = TipText(Difficulty.Names[i]) ?? Difficulty.Describe(l); tipAnchor = new Vector2(KeyTipX, r.y); }
                if (Event.current.type != EventType.Repaint) continue;
                if (sel && !hot) Frame(r, line, MenuGUI.Lit);
                // all faces stand on one line; the tallest (Incubus' horns) starts 7 units below the card top
                MenuIcons.DrawFace(l, r.center.x, r.y + 7f * u + tallest * k, k);
                var nr = new Rect(r.x, r.yMax - 28f * u, r.width, 24f * u);
                if (hot) { var st = new GUIStyle(cardName) { normal = { textColor = Color.black } }; GUI.Label(nr, Difficulty.Names[i], st); }
                else
                {
                    var st = new GUIStyle(cardName) { normal = { textColor = sel ? MenuGUI.Lit : new Color(0.62f, 0.62f, 0.64f) } };
                    MenuGUI.Label(nr, Difficulty.Names[i], st);
                }
            }
        }

        static readonly string[] SizeNames = { "Small", "Medium", "Big", "Giant", "Gargantuan" };

        /// Small .. Gargantuan side by side: town icon + name; the picked one framed, the highlighted one inverted. A click
        /// (or Enter / A) only picks the size, like the difficulty cards; the Start Game button starts the run.
        /// All five towns at one whole-pixel scale (the biggest at which the largest fits), standing on one line: the
        /// town grows from card to card.
        void SizeCards(float y)
        {
            const float IconArea = 96f;   // units of height for the towns
            float u = MenuGUI.U, cw = 104f * u, ch = (6f + IconArea + 32f) * u, gap = 8f * u, rowW = 5f * cw + 4f * gap, x0 = MenuGUI.CX - rowW * 0.5f;
            var max = MenuIcons.TownMax();
            int k = Mathf.Max(1, Mathf.FloorToInt(Mathf.Min(IconArea * u / max.y, (cw - 8f * u) / max.x)));
            if (cardStyle == null) cardStyle = new GUIStyle();
            if (sizeName == null || sizeName.fontSize > Mathf.RoundToInt(20 * u) || sizeTextU != u)
            {
                // one size for all five names: the biggest at which the longest still fits its card
                sizeTextU = u;
                sizeName = new GUIStyle(MenuGUI.Button) { fontSize = Mathf.RoundToInt(20 * u), alignment = TextAnchor.MiddleCenter };
                while (sizeName.fontSize > 8 && sizeName.CalcSize(new GUIContent("Gargantuan")).x > cw - 8f * u) sizeName.fontSize--;
            }
            int line = Mathf.Max(1, Mathf.RoundToInt(u));
            MenuGUI.RowNav(MenuGUI.NextIndex, 5, MenuGUI.NextIndex + (int)CityRuntime.Size);
            for (int i = 0; i < 5; i++)
            {
                var size = (CityRuntime.MapSize)i;
                var r = new Rect(Mathf.Round(x0 + i * (cw + gap)), Mathf.Round(y * u), Mathf.Round(cw), Mathf.Round(ch));
                if (MenuGUI.Btn(r, "", cardStyle, false, SizeNames[i])) SaveSize(size);
                bool hot = MenuGUI.LastHot, sel = CityRuntime.Size == size;
                if (hot) { tipTitle = SizeNames[i]; tip = TipText(SizeNames[i]) ?? SizeTip(size); tipAnchor = new Vector2(KeyTipX, r.y); }
                if (Event.current.type != EventType.Repaint) continue;
                if (sel && !hot) Frame(r, line, MenuGUI.Lit);
                var icon = MenuIcons.Town(i);
                float iw = icon.width * k, ih = icon.height * k, baseline = Mathf.Round(r.y + (6f + IconArea) * u);
                GUI.DrawTexture(new Rect(Mathf.Round(r.center.x - iw * 0.5f), baseline - ih, iw, ih), icon);
                var nr = new Rect(r.x, r.yMax - 26f * u, r.width, 22f * u);
                if (hot) { var st = new GUIStyle(sizeName) { normal = { textColor = Color.black } }; GUI.Label(nr, SizeNames[i], st); }
                else MenuGUI.Label(nr, SizeNames[i], new GUIStyle(sizeName) { normal = { textColor = sel ? MenuGUI.Lit : new Color(0.62f, 0.62f, 0.64f) } });
            }
        }
        float sizeTextU;

        /// Key / pad tooltips stand right of the widest card row (the sizes), so they never cover a card.
        static float KeyTipX => MenuGUI.CX + (5f * 104f + 4f * 8f) * 0.5f * MenuGUI.U + 14f * MenuGUI.U;

        static string[] SizeTip(CityRuntime.MapSize size)
        {
            float km = DontSayHello.EditorTools.City.CitySeedPlan.RouteTarget((int)size) / 1000f;
            int minutes = new[] { 10, 15, 20, 30, 45 }[(int)size];
            var lines = new System.Collections.Generic.List<string> { $"Walk to the office: about {km:0.##} km", $"About {minutes} minutes if you don't get lost" };
            if (size == CityRuntime.MapSize.Giant) lines.Add("Takes longer to build");
            if (size == CityRuntime.MapSize.Gargantuan) lines.Add("Takes much longer to build");
            return lines.ToArray();
        }

        /// Resources/MenuTooltips.txt: "[Name]" then its lines (# = comment). Missing entry = the built-in text.
        static System.Collections.Generic.Dictionary<string, string[]> tipTexts;
        static string[] TipText(string name)
        {
            if (tipTexts == null)
            {
                tipTexts = new System.Collections.Generic.Dictionary<string, string[]>();
                var ta = Resources.Load<TextAsset>("MenuTooltips");
                if (ta != null)
                {
                    string key = null; var cur = new System.Collections.Generic.List<string>();
                    void Flush() { if (key != null) { while (cur.Count > 0 && cur[cur.Count - 1].Length == 0) cur.RemoveAt(cur.Count - 1); if (cur.Count > 0) tipTexts[key] = cur.ToArray(); } cur = new System.Collections.Generic.List<string>(); }
                    foreach (var raw in ta.text.Replace("\r", "").Split('\n'))
                    {
                        var ln = raw.TrimEnd();
                        if (ln.StartsWith("#")) continue;
                        if (ln.StartsWith("[") && ln.EndsWith("]")) { Flush(); key = ln.Substring(1, ln.Length - 2).Trim(); continue; }
                        if (key != null && (ln.Length > 0 || cur.Count > 0)) cur.Add(ln);
                    }
                    Flush();
                }
            }
            return tipTexts.TryGetValue(name, out var t) ? t : null;
        }

        /// Dark panel with a 1-px outline next to the mouse (or next to the picked item when the keys / pad drive the menu).
        void Tooltip()
        {
            if (tip == null || Event.current.type != EventType.Repaint) return;
            float u = MenuGUI.U, pad = 10f * u;
            int line = Mathf.Max(1, Mathf.RoundToInt(u));
            if (tipLine == null || tipLine.fontSize != Mathf.RoundToInt(17 * u))
            {
                tipLine = new GUIStyle { font = GameAssets.GameFont, fontSize = Mathf.RoundToInt(17 * u), alignment = TextAnchor.UpperLeft, normal = { textColor = MenuGUI.Lit } };
                tipHead = new GUIStyle(tipLine) { fontSize = Mathf.RoundToInt(21 * u) };
            }
            float w = tipHead.CalcSize(new GUIContent(tipTitle)).x, lh = Mathf.Ceil(tipLine.lineHeight + 3f * u), hh = Mathf.Ceil(tipHead.lineHeight + 6f * u);
            foreach (var s in tip) w = Mathf.Max(w, tipLine.CalcSize(new GUIContent(GlitchText.Clean(s))).x);   // tags and glitches never resize it
            w = Mathf.Ceil(w + 2f * pad); float h = Mathf.Ceil(hh + tip.Length * lh + 2f * pad);
            Vector2 p;
            if (MenuGUI.KeyMode) p = tipAnchor;
            else
            {
                p = MenuGUI.MousePos + new Vector2(18f * u, 20f * u);
                if (p.x + w > Screen.width - 8f * u) p.x = MenuGUI.MousePos.x - 14f * u - w;   // flip to the left of the cursor
            }
            p.x = Mathf.Round(Mathf.Clamp(p.x, 8f * u, Screen.width - w - 8f * u));
            p.y = Mathf.Round(Mathf.Clamp(p.y, 8f * u, Screen.height - h - 8f * u));
            var box = new Rect(p.x, p.y, w, h);
            Fill(box, new Color(MenuGUI.Ink.r, MenuGUI.Ink.g, MenuGUI.Ink.b, 0.94f));
            Frame(box, line, new Color(0.55f, 0.55f, 0.58f));
            GUI.Label(new Rect(p.x + pad, p.y + pad, w, hh), tipTitle, tipHead);
            for (int i = 0; i < tip.Length; i++) GlitchText.Draw(new Rect(p.x + pad, p.y + pad + hh + i * lh, w, lh), tip[i], tipLine, MenuGUI.Lit);
        }

        void Fill(Rect r, Color c)
        {
            if (pixel == null) { pixel = new Texture2D(1, 1); pixel.SetPixel(0, 0, Color.white); pixel.Apply(); }
            var keep = GUI.color; GUI.color = c; GUI.DrawTexture(r, pixel); GUI.color = keep;
        }
        void Frame(Rect r, float t, Color c)
        {
            Fill(new Rect(r.x, r.y, r.width, t), c); Fill(new Rect(r.x, r.yMax - t, r.width, t), c);
            Fill(new Rect(r.x, r.y, t, r.height), c); Fill(new Rect(r.xMax - t, r.y, t, r.height), c);
        }

        /// Dark band behind the menu column, fading out towards the middle of the screen (the street stays visible).
        void Shade()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (shadeTex == null)
            {
                shadeTex = new Texture2D(64, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                // solid behind the column, then a soft fall-off into the street
                for (int x = 0; x < 64; x++) { float k = Mathf.Clamp01((x / 63f - 0.55f) / 0.45f); shadeTex.SetPixel(x, 0, new Color(0f, 0f, 0f, 0.86f * (1f - k * k * (3f - 2f * k)))); }
                shadeTex.Apply();
            }
            GUI.DrawTexture(new Rect(0, 0, Mathf.Max(720f * MenuGUI.U, Screen.width * 0.62f), Screen.height), shadeTex);
        }
        Texture2D shadeTex;

        /// Resources/Credits.txt (edit the text there), centred.
        void Credits()
        {
            if (creditsText == null) { var ta = Resources.Load<TextAsset>("Credits"); creditsText = ta != null ? ta.text.Trim() : "A game by Alexander \"LEST\" Brunner"; }
            var st = new GUIStyle(MenuGUI.Text) { alignment = TextAnchor.UpperCenter, fontSize = Mathf.RoundToInt(18 * MenuGUI.U) };
            MenuGUI.Label(new Rect(MenuGUI.CX - 450f * MenuGUI.U, 215 * MenuGUI.U, 900f * MenuGUI.U, 400 * MenuGUI.U), creditsText, st);
            if (MenuGUI.Item(630, "Back")) { page = Page.Main; MenuGUI.ResetNav(); }
        }
        string creditsText;

        string seedText = "";

        /// Optional seed: empty = random; a number is used as it is, any other text is hashed to a number.
        void SeedField(float y)
        {
            float u = MenuGUI.U, w = 420f * u, h = 40f * u, x = MenuGUI.CX - w * 0.5f;
            MenuGUI.Centered(y, 26f, "Seed (leave empty for a random town)", MenuGUI.Small);
            if (fieldStyle == null || fieldStyle.fontSize != Mathf.RoundToInt(26 * u))
            {
                fieldStyle = new GUIStyle(MenuGUI.Button) { fontSize = Mathf.RoundToInt(26 * u), alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip };
                fieldStyle.normal.background = fieldStyle.focused.background = fieldStyle.hover.background = Frame();
                fieldStyle.border = new RectOffset(2, 2, 2, 2);
                fieldStyle.normal.textColor = fieldStyle.focused.textColor = fieldStyle.hover.textColor = new Color(0.85f, 0.85f, 0.85f);
            }
            GUI.SetNextControlName("seed");
            string t = GUI.TextField(new Rect(x, (y + 28f) * u, w, h), seedText, 24, fieldStyle);
            if (t != seedText) { MenuGUI.Play(t.Length > seedText.Length ? "UI/ui_hover" : "UI/ui_back", 0.5f); seedText = t; }
            if (seedText.Trim().Length > 0)
                MenuGUI.Centered(y + 70f, 20f, $"= seed {SeedFromText(seedText)}", MenuGUI.Small);
        }
        GUIStyle fieldStyle; Texture2D frameTex;

        Texture2D Frame()
        {
            if (frameTex != null) return frameTex;
            frameTex = new Texture2D(16, 16) { filterMode = FilterMode.Point };
            for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++)
                    frameTex.SetPixel(x, y, x == 0 || y == 0 || x == 15 || y == 15 ? new Color(0.45f, 0.45f, 0.45f) : new Color(0.06f, 0.06f, 0.06f));
            frameTex.Apply();
            return frameTex;
        }

        /// Same text = same seed on every machine (FNV-1a, not string.GetHashCode which changes per run).
        public static int SeedFromText(string text)
        {
            text = text.Trim();
            if (int.TryParse(text, out int n)) return Mathf.Abs(n);
            uint h = 2166136261;
            foreach (char ch in text.ToLowerInvariant()) { h ^= ch; h *= 16777619; }
            return (int)(h % 999999u) + 1;
        }

        const string SizePref = "dsh_size";
        /// The last picked town size (Small if none), like the difficulty.
        static void LoadSize() { try { CityRuntime.Size = (CityRuntime.MapSize)Mathf.Clamp(PlayerPrefs.GetInt(SizePref, 0), 0, 4); } catch { } }
        static void SaveSize(CityRuntime.MapSize s)
        {
            CityRuntime.Size = s;
            try { PlayerPrefs.SetInt(SizePref, (int)s); PlayerPrefs.Save(); } catch { }
        }

        void Begin(CityRuntime.MapSize size)
        {
            SaveSize(size);
            CityRuntime.Size = size;
            CityRuntime.NextSeed = seedText.Trim().Length > 0 ? SeedFromText(seedText) : (int?)null;
            CityRuntime.SeedText = seedText.Trim().Length > 0 && !int.TryParse(seedText.Trim(), out _) ? seedText.Trim() : null;
            CityRuntime.ShowIntro = true;
            SceneManager.LoadScene(cityScene);
        }

    }
}

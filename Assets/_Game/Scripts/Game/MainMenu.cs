using UnityEngine;
using UnityEngine.SceneManagement;

namespace DontSayHello
{
    /// Title screen: Start Game (town size + optional seed), Options, Exit. Loads the seeded city scene.
    public class MainMenu : MonoBehaviour
    {
        public string cityScene = "City_Seeded";
        enum Page { Main, Size, Options, Credits }
        Page page;

        void Start()
        {
            MenuGUI.FreeCursor();
            if (Camera.main == null)
            {
                var cam = new GameObject("Menu camera").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black; cam.cullingMask = 0;
                cam.gameObject.AddComponent<AudioListener>();
            }
        }

        void OnGUI()
        {
            MenuGUI.Begin();
            MenuGUI.Black();
            MenuGUI.Centered(140, 90, "Don't Say Hello", MenuGUI.Title);
            if ((page == Page.Size || page == Page.Credits) && MenuGUI.Back()) { page = Page.Main; MenuGUI.ResetNav(); }
            switch (page)
            {
                case Page.Main:
                    if (MenuGUI.Item(330, "Start Game")) { page = Page.Size; MenuGUI.ResetNav(); }
                    if (MenuGUI.Item(390, "Options")) { OptionsMenu.Open(); page = Page.Options; MenuGUI.ResetNav(); }
                    if (MenuGUI.Item(450, "Credits")) { page = Page.Credits; MenuGUI.ResetNav(); }
                    if (MenuGUI.Item(510, "Exit Game")) MenuGUI.Quit();
                    break;
                case Page.Size:
                    MenuGUI.Centered(222, 40, "Pick the size of the town", MenuGUI.Small);
                    if (MenuGUI.Item(262, "Small")) Begin(CityRuntime.MapSize.Small);
                    if (MenuGUI.Item(310, "Medium")) Begin(CityRuntime.MapSize.Medium);
                    if (MenuGUI.Item(358, "Big")) Begin(CityRuntime.MapSize.Big);
                    if (MenuGUI.Item(406, "Giant")) Begin(CityRuntime.MapSize.Giant);
                    if (MenuGUI.Item(454, "Gargantuan")) Begin(CityRuntime.MapSize.Gargantuan);
                    SeedField(522);
                    if (MenuGUI.Item(610, "Back")) { page = Page.Main; MenuGUI.ResetNav(); }
                    break;
                case Page.Credits:
                    Credits();
                    break;
                case Page.Options:
                    if (OptionsMenu.Draw()) page = Page.Main;
                    break;
            }
            var ver = new GUIStyle(MenuGUI.Small) { alignment = TextAnchor.LowerRight };
            GUI.Label(new Rect(0, 0, Screen.width - 16 * MenuGUI.U, Screen.height - 12 * MenuGUI.U), "v" + Application.version, ver);
        }

        /// Resources/Credits.txt (edit the text there), centred.
        void Credits()
        {
            if (creditsText == null) { var ta = Resources.Load<TextAsset>("Credits"); creditsText = ta != null ? ta.text.Trim() : "A game by Alexander"; }
            var st = new GUIStyle(MenuGUI.Text) { alignment = TextAnchor.UpperCenter, fontSize = Mathf.RoundToInt(18 * MenuGUI.U) };
            GUI.Label(new Rect(0, 215 * MenuGUI.U, Screen.width, 400 * MenuGUI.U), creditsText, st);
            if (MenuGUI.Item(630, "Back")) { page = Page.Main; MenuGUI.ResetNav(); }
        }
        string creditsText;

        string seedText = "";

        /// Optional seed: empty = random; a number is used as it is, any other text is hashed to a number.
        void SeedField(float y)
        {
            float u = MenuGUI.U, w = 420f * u, h = 40f * u, x = (Screen.width - w) * 0.5f;
            GUI.Label(new Rect(0, y * u, Screen.width, 26f * u), "Seed (leave empty for a random town)", MenuGUI.Small);
            if (fieldStyle == null || fieldStyle.fontSize != Mathf.RoundToInt(26 * u))
            {
                fieldStyle = new GUIStyle(MenuGUI.Button) { fontSize = Mathf.RoundToInt(26 * u), alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip };
                fieldStyle.normal.background = fieldStyle.focused.background = fieldStyle.hover.background = Frame();
                fieldStyle.normal.textColor = fieldStyle.focused.textColor = fieldStyle.hover.textColor = new Color(0.85f, 0.85f, 0.85f);
            }
            GUI.SetNextControlName("seed");
            string t = GUI.TextField(new Rect(x, (y + 28f) * u, w, h), seedText, 24, fieldStyle);
            if (t != seedText) { MenuGUI.Play(t.Length > seedText.Length ? "UI/ui_hover" : "UI/ui_back", 0.5f); seedText = t; }
            if (seedText.Trim().Length > 0)
                GUI.Label(new Rect(0, (y + 70f) * u, Screen.width, 20f * u), $"= seed {SeedFromText(seedText)}", MenuGUI.Small);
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

        void Begin(CityRuntime.MapSize size)
        {
            CityRuntime.Size = size;
            CityRuntime.NextSeed = seedText.Trim().Length > 0 ? SeedFromText(seedText) : (int?)null;
            CityRuntime.SeedText = seedText.Trim().Length > 0 && !int.TryParse(seedText.Trim(), out _) ? seedText.Trim() : null;
            CityRuntime.ShowIntro = true;
            SceneManager.LoadScene(cityScene);
        }

    }
}

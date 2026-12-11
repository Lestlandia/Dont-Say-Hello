using UnityEngine;

namespace DontSayHello
{
    /// Build-safe references to assets that scripts otherwise find through the editor's AssetDatabase
    /// (music, stingers, footsteps, the snow material). Lives at Assets/_Game/Resources/GameAssets.asset
    /// and is refreshed automatically by the editor (on script reload and before every build),
    /// so builds get the same audio as Play mode. Menu: Tools > Don't Say Hello > Refresh Game Assets.
    public class GameAssets : ScriptableObject
    {
        public AudioClip[] preChase = new AudioClip[0];
        public AudioClip[] chase = new AudioClip[0];
        public AudioClip[] postChase = new AudioClip[0];
        public AudioClip[] stingers = new AudioClip[0];
        public AudioClip[] footsteps = new AudioClip[0];
        [Tooltip("Audio/SFX/end_door: opening the office door (win).")]
        public AudioClip officeDoor;
        [Tooltip("Audio/SFX/blinds_close: the blinds coming down (win).")]
        public AudioClip blindsClose;
        [Tooltip("Audio/SFX/phone_boot: the phone's boot chime (Game Boy style). Code-made chime as fallback.")]
        public AudioClip phoneBoot;
        [Tooltip("Audio/SFX/phone_ring: the unknown-number ringtone (O du lieber Augustin, loops). Code-made ring as fallback.")]
        public AudioClip phoneRing;
        [Tooltip("Audio/SFX/doggo: the dog behind the gate (rare event), six barks. Code-made barks as fallback.")]
        public AudioClip dogBark;
        public Material snowMaterial;
        [Tooltip("The game's one font (Fonts/mousetrap.ttf). Used by the HUD, subtitles, prompts, signs and the console.")]
        public Font font;
        [Tooltip("The town's materials (copied from City_Seeded's CityRuntime): the main menu's street backdrop uses them.")]
        public Material[] cityMats = new Material[0];
        public Material lampMetal, lampHead, signBoard;
        [Tooltip("Sprites/Graffiti: the doodle and blush masks of the alley spray pieces (Resources/Graffiti.txt says which).")]
        public Texture2D[] graffitiMasks = new Texture2D[0];
        [Tooltip("Sprites/Menu/incubus_head.png: Alexander's Incubus head (point, as it is) for the difficulty card.")]
        public Texture2D incubusHead;
        [Tooltip("Sprites/Menu/incubus_eye.png: the photo eye drawn (faded, mirrored) on the Incubus head. Readable.")]
        public Texture2D incubusEye;
        [Tooltip("Sprites/Menu/incubus_eye_anim.png: 64 frames (8 x 8) of the eye film, played on the Incubus card while it is picked. Readable.")]
        public Texture2D incubusEyeAnim;
        [Tooltip("Sprites/Menu/size_iso_*.png: the town-size card icons, Small .. Gargantuan (point, as they are).")]
        public Texture2D[] sizeIcons = new Texture2D[0];
        [Tooltip("Sprites/CrimsonStag/crimson_stag_label.png: the label wrapped round the Crimson Stag energy drink can (point, 128 x 64).")]
        public Texture2D crimsonStagLabel;

        static GameAssets cached;
        static bool tried;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { cached = null; tried = false; gameFont = null; }

        static Font gameFont;
        static bool hooked;
        /// The global game font, pixel-crisp (point-filtered atlas). Falls back to Unity's built-in font.
        public static Font GameFont
        {
            get
            {
                if (gameFont == null)
                {
                    var ga = Get();
                    gameFont = ga != null && ga.font != null ? ga.font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                    // fill the atlas up front at the sign size so it rarely has to rebuild mid-game
                    gameFont.RequestCharactersInTexture("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789äöüÄÖÜß.,:;!?'-()[]/ ", 48);
                    Crisp(gameFont);
                    if (!hooked) { hooked = true; Font.textureRebuilt += f => { if (f == gameFont) { Crisp(f); Debug.Log($"[Fonts] game font atlas rebuilt ({f.material.mainTexture.width}x{f.material.mainTexture.height}) at frame {Time.frameCount}: every sign regenerates its text"); } }; }
                }
                return gameFont;
            }
        }
        /// The font to use for a text: the given one only if it is a real choice; empty or Unity's built-in font
        /// (older scenes saved LegacyRuntime/Arial everywhere) -> the game font.
        public static Font Resolve(Font f) => f == null || IsBuiltin(f) ? GameFont : f;
        public static bool IsBuiltin(Font f) => f != null && (f.name == "LegacyRuntime" || f.name == "Arial");

        /// Runtime check: logs every text in the loaded scenes that does not use the game font.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void CheckFonts()
        {
            var ga = Get(); if (ga == null || ga.font == null) return;
            var go = new GameObject("Font check (runtime)") { hideFlags = HideFlags.HideAndDontSave };
            go.AddComponent<FontCheck>();
        }
        class FontCheck : MonoBehaviour
        {
            System.Collections.IEnumerator Start()
            {
                yield return null; yield return null;   // labels and the HUD build their text in OnEnable / Start
                int bad = 0;
                foreach (var t in FindObjectsByType<TextMesh>(FindObjectsSortMode.None)) if (t.font != GameFont) { bad++; Debug.LogWarning($"[Fonts] TextMesh '{t.name}' uses {(t.font ? t.font.name : "no font")}", t); }
                foreach (var t in FindObjectsByType<UnityEngine.UI.Text>(FindObjectsSortMode.None)) if (t.font != GameFont) { bad++; Debug.LogWarning($"[Fonts] UI Text '{t.name}' uses {(t.font ? t.font.name : "no font")}", t); }
                if (bad == 0) Debug.Log("[Fonts] All texts use the game font.");
                Destroy(gameObject);
            }
        }

        static void Crisp(Font f) { if (f != null && f.material != null && f.material.mainTexture != null) f.material.mainTexture.filterMode = FilterMode.Point; }

        /// The asset, or null if it does not exist (then scripts fall back to placeholders).
        public static GameAssets Get()
        {
            if (!tried) { tried = true; cached = Resources.Load<GameAssets>("GameAssets"); }
            return cached;
        }

        public static bool Empty(AudioClip[] a) => a == null || a.Length == 0 || a[0] == null;
    }
}

using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DontSayHello.EditorTools
{
    /// Keeps Resources/GameAssets.asset in sync with the audio folders so builds have music, stingers and footsteps,
    /// and makes sure the first scene in the build is a game scene (not the empty template SampleScene).
    [InitializeOnLoad]
    public class GameAssetsBuilder : IPreprocessBuildWithReport
    {
        const string AssetPath = "Assets/_Game/Resources/GameAssets.asset";
        const string SnowMatPath = "Assets/_Game/Materials/Snow.mat";
        const string MainScene = "Assets/_Game/Scenes/AITestScene.unity";
        const string TemplateScene = "Assets/Scenes/SampleScene.unity";

        static GameAssetsBuilder()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                Refresh(false);
                FixSceneList();
                DesktopGraphics();
            };
        }

        /// D3D12 crashed at start under Proton (AMD RDNA4), and the Windows build on OpenGL crashes under Proton too.
        /// Windows: Direct3D 11 (DXVK under Proton), OpenGL Core as fallback. Linux: OpenGL Core, Vulkan as fallback.
        public static void DesktopGraphics()
        {
            Set(BuildTarget.StandaloneWindows64, UnityEngine.Rendering.GraphicsDeviceType.Direct3D11, UnityEngine.Rendering.GraphicsDeviceType.OpenGLCore);
            Set(BuildTarget.StandaloneLinux64, UnityEngine.Rendering.GraphicsDeviceType.OpenGLCore, UnityEngine.Rendering.GraphicsDeviceType.Vulkan);
        }
        static void Set(BuildTarget t, params UnityEngine.Rendering.GraphicsDeviceType[] want)
        {
            var cur = PlayerSettings.GetGraphicsAPIs(t);
            if (!PlayerSettings.GetUseDefaultGraphicsAPIs(t) && cur.Length == want.Length && System.Linq.Enumerable.SequenceEqual(cur, want)) return;
            PlayerSettings.SetUseDefaultGraphicsAPIs(t, false);
            PlayerSettings.SetGraphicsAPIs(t, want);
            Debug.Log($"[Build] {t} graphics: {string.Join(", ", want)}");
        }

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            Refresh(true);
            var first = report.summary.platform; // just for the log
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).ToArray();
            if (scenes.Length == 0 || scenes[0].path == TemplateScene)
                Debug.LogWarning("[Build] The first scene in the build is " + (scenes.Length == 0 ? "missing" : TemplateScene) +
                                 ". Put " + MainScene + " first in File > Build Profiles > Scene List.");
            Debug.Log($"[Build] GameAssets refreshed for {first}.");
        }

        [MenuItem("Tools/Don't Say Hello/Refresh Game Assets")]
        static void RefreshMenu() { Refresh(true); FixSceneList(); }

        const string FontPath = "Assets/_Game/Fonts/mousetrap.ttf";
        /// The global font, imported hinted-raster (no anti-aliasing) so it stays pixel-crisp.
        static Font GameFont()
        {
            if (AssetImporter.GetAtPath(FontPath) is TrueTypeFontImporter ti && ti.fontRenderingMode != FontRenderingMode.HintedRaster)
            {
                ti.fontRenderingMode = FontRenderingMode.HintedRaster;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Font>(FontPath);
        }

        static void Refresh(bool log)
        {
            var ga = AssetDatabase.LoadAssetAtPath<GameAssets>(AssetPath);
            if (ga == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
                AssetDatabase.Refresh();
                ga = ScriptableObject.CreateInstance<GameAssets>();
                AssetDatabase.CreateAsset(ga, AssetPath);
            }

            var music = Clips("Assets/_Game/Audio/Music", null);
            ga.preChase = music.Where(c => N(c).StartsWith("idle_pre")).ToArray();
            ga.chase = music.Where(c => N(c).StartsWith("chase")).ToArray();
            ga.postChase = music.Where(c => N(c).StartsWith("idle_post")).ToArray();
            ga.stingers = Clips("Assets/_Game/Audio/SFX", "stinger").Where(c => N(c).StartsWith("stinger")).ToArray();
            ga.footsteps = Clips("Assets/_Game/Audio/SFX/Footsteps", null).ToArray();
            ga.officeDoor = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_Game/Audio/SFX/end_door.ogg");
            ga.blindsClose = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_Game/Audio/SFX/blinds_close.ogg");
            ga.phoneBoot = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_Game/Audio/SFX/phone_boot.ogg");
            ga.phoneRing = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_Game/Audio/SFX/phone_ring.ogg");
            ga.dogBark = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_Game/Audio/SFX/doggo.ogg");
            ga.snowMaterial = SnowMaterial();
            ga.font = GameFont();
            CityMats(ga);
            ga.graffitiMasks = GraffitiMasks();
            ga.incubusHead = MenuSprite("Assets/_Game/Sprites/Menu/incubus_head.png", FilterMode.Point, false);
            ga.incubusEye = MenuSprite("Assets/_Game/Sprites/Menu/incubus_eye.png", FilterMode.Bilinear, true);
            ga.incubusEyeAnim = MenuSprite("Assets/_Game/Sprites/Menu/incubus_eye_anim.png", FilterMode.Bilinear, true);
            ga.sizeIcons = new[] { "small", "medium", "big", "giant", "gargantuan" }.Select(n => MenuSprite($"Assets/_Game/Sprites/Menu/size_iso_{n}.png", FilterMode.Point, false)).ToArray();
            ga.crimsonStagLabel = MenuSprite("Assets/_Game/Sprites/CrimsonStag/crimson_stag_label.png", FilterMode.Point, false);

            EditorUtility.SetDirty(ga);
            AssetDatabase.SaveAssetIfDirty(ga);
            if (log)
                Debug.Log($"[GameAssets] music {ga.preChase.Length}/{ga.chase.Length}/{ga.postChase.Length}, " +
                          $"stingers {ga.stingers.Length}, footsteps {ga.footsteps.Length}, door {(ga.officeDoor != null ? "ok" : "missing")}, blinds {(ga.blindsClose != null ? "ok" : "missing")}, boot chime {(ga.phoneBoot != null ? "ok" : "missing")}, ringtone {(ga.phoneRing != null ? "ok" : "missing")}, dog {(ga.dogBark != null ? "ok" : "missing")}, snow {(ga.snowMaterial != null ? "ok" : "missing")}, town materials {ga.cityMats.Length}, graffiti masks {ga.graffitiMasks.Length}, incubus head {(ga.incubusHead != null ? "ok" : "missing")}, eye {(ga.incubusEye != null ? "ok" : "missing")}, eye film {(ga.incubusEyeAnim != null ? ga.incubusEyeAnim.width + "x" + ga.incubusEyeAnim.height : "missing")}, size icons {ga.sizeIcons.Count(t => t != null)}, crimson stag label {(ga.crimsonStagLabel != null ? "ok" : "missing")}");
        }

        /// A menu sprite as it is: uncompressed, no mips, full size (NPOT kept), the given filter; readable if the
        /// runtime reads its pixels.
        static Texture2D MenuSprite(string path, FilterMode filter, bool readable)
        {
            if (AssetImporter.GetAtPath(path) is TextureImporter ti && (ti.isReadable != readable || ti.textureCompression != TextureImporterCompression.Uncompressed || ti.mipmapEnabled || !ti.sRGBTexture
                || ti.filterMode != filter || ti.npotScale != TextureImporterNPOTScale.None || ti.wrapMode != TextureWrapMode.Clamp || ti.textureType != TextureImporterType.Default || !ti.alphaIsTransparency))
            {
                ti.textureType = TextureImporterType.Default; ti.isReadable = readable; ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.mipmapEnabled = false; ti.sRGBTexture = true; ti.filterMode = filter; ti.npotScale = TextureImporterNPOTScale.None;
                ti.wrapMode = TextureWrapMode.Clamp; ti.alphaIsTransparency = true;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        const string GraffitiDir = "Assets/_Game/Sprites/Graffiti";
        /// The spray masks, imported readable and uncompressed (the pieces are composed from their pixels at runtime).
        static Texture2D[] GraffitiMasks()
        {
            var list = new List<Texture2D>();
            if (!AssetDatabase.IsValidFolder(GraffitiDir)) return list.ToArray();
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { GraffitiDir }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetImporter.GetAtPath(path) is TextureImporter ti && (!ti.isReadable || ti.textureCompression != TextureImporterCompression.Uncompressed || ti.mipmapEnabled || ti.sRGBTexture || ti.filterMode != FilterMode.Point))
                {
                    ti.isReadable = true; ti.textureCompression = TextureImporterCompression.Uncompressed; ti.mipmapEnabled = false;
                    ti.sRGBTexture = false; ti.filterMode = FilterMode.Point; ti.npotScale = TextureImporterNPOTScale.None;
                    ti.SaveAndReimport();
                }
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (t != null) list.Add(t);
            }
            list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return list.ToArray();
        }

        const string CityScene = "Assets/_Game/Scenes/City_Seeded.unity";
        /// The town's materials, read (text only, the scene is never opened) from the CityRuntime in City_Seeded, in the
        /// same order (CM): the main menu's street backdrop builds with exactly the materials the game uses.
        static void CityMats(GameAssets ga)
        {
            if (!File.Exists(CityScene)) return;
            var lines = File.ReadAllLines(CityScene);
            int i = System.Array.FindIndex(lines, l => l.StartsWith("  cityMats:"));
            if (i < 0) return;
            var mats = new List<Material>();
            int k = i + 1;
            for (; k < lines.Length && lines[k].StartsWith("  - "); k++) mats.Add(Ref(lines[k]));
            ga.cityMats = mats.ToArray();
            Material Field(string name) { for (int j = k; j < lines.Length && j < k + 20; j++) if (lines[j].StartsWith("  " + name + ":")) return Ref(lines[j]); return null; }
            ga.lampMetal = Field("metal"); ga.lampHead = Field("lampHead"); ga.signBoard = Field("signBoard");
        }
        static Material Ref(string line)
        {
            var m = System.Text.RegularExpressions.Regex.Match(line, "guid: ([0-9a-f]{32})");
            return m.Success ? AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(m.Groups[1].Value)) : null;
        }

        static string N(Object o) => o.name.ToLowerInvariant();

        static List<AudioClip> Clips(string folder, string search)
        {
            var list = new List<AudioClip>();
            if (!AssetDatabase.IsValidFolder(folder)) return list;
            foreach (var guid in AssetDatabase.FindAssets((search != null ? search + " " : "") + "t:AudioClip", new[] { folder }))
            {
                var c = AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(guid));
                if (c != null) list.Add(c);
            }
            list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return list;
        }

        /// A saved snow material, so the URP particle shader (and its transparent variant) is included in builds.
        static Material SnowMaterial()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(SnowMatPath);
            if (m != null) return m;
            m = SnowFollower.MakeMaterial();
            if (m == null) return null;
            var tex = m.GetTexture("_BaseMap") as Texture2D;
            Directory.CreateDirectory(Path.GetDirectoryName(SnowMatPath));
            AssetDatabase.CreateAsset(m, SnowMatPath);
            if (tex != null) { tex.hideFlags = HideFlags.HideInHierarchy; AssetDatabase.AddObjectToAsset(tex, m); }
            AssetDatabase.SaveAssets();
            return m;
        }

        /// The template SampleScene was scene 0, so builds opened an empty scene. Put the game scene first.
        static void FixSceneList()
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            var firstEnabled = scenes.FirstOrDefault(s => s.enabled);
            if (firstEnabled != null && firstEnabled.path != TemplateScene) return;
            if (!File.Exists(MainScene)) return;

            scenes.RemoveAll(s => s.path == MainScene);
            foreach (var s in scenes) if (s.path == TemplateScene) s.enabled = false;
            scenes.Insert(0, new EditorBuildSettingsScene(MainScene, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            Debug.Log("[Build] Scene list fixed: " + MainScene + " is now the first scene, SampleScene disabled.");
        }
    }
}

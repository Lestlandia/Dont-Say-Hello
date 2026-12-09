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
            };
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
            ga.snowMaterial = SnowMaterial();
            ga.font = GameFont();

            EditorUtility.SetDirty(ga);
            AssetDatabase.SaveAssetIfDirty(ga);
            if (log)
                Debug.Log($"[GameAssets] music {ga.preChase.Length}/{ga.chase.Length}/{ga.postChase.Length}, " +
                          $"stingers {ga.stingers.Length}, footsteps {ga.footsteps.Length}, door {(ga.officeDoor != null ? "ok" : "missing")}, blinds {(ga.blindsClose != null ? "ok" : "missing")}, snow {(ga.snowMaterial != null ? "ok" : "missing")}");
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

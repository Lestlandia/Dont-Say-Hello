using System.Collections.Generic;
using System.IO;
using DontSayHello.EditorTools.City;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DontSayHello.EditorTools
{
    /// Menu: Don't Say Hello > City From Image...
    /// 1. Make a town on donjon.bin.sh (Fantasy Town generator), untick "Label Map", press "Save Map" (PNG).
    /// 2. Put the PNG in Assets/_Game/Maps/Source (or use "Import PNG..."), pick it here, press Analyse.
    /// 3. Check the preview (colours -> classes, scale), optionally click start / destination, press Build Scene.
    public class CityFromImageWindow : EditorWindow
    {
        const string SourceDir = "Assets/_Game/Maps/Source";

        Texture2D source;
        CityImportProfile profile;
        CityData data;
        Texture2D preview;
        Editor profileEditor;
        Vector2 scroll;
        int clickMode; // 0 none, 1 start, 2 destination
        string status = "";
        Color32[] pixels; int pw, ph;

        [MenuItem("Don't Say Hello/City From Image...", priority = 20)]
        static void Open() => GetWindow<CityFromImageWindow>("City From Image").minSize = new Vector2(420, 500);

        void OnDisable() { if (profileEditor != null) DestroyImmediate(profileEditor); if (preview != null) DestroyImmediate(preview); }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox("donjon.bin.sh > Fantasy Town: untick 'Label Map', then 'Save Map'. Import the PNG here, Analyse, check the preview, Build Scene.", MessageType.None);

            using (new EditorGUILayout.HorizontalScope())
            {
                var t = (Texture2D)EditorGUILayout.ObjectField("Town map (PNG)", source, typeof(Texture2D), false);
                if (t != source) { source = t; data = null; pixels = null; LoadProfile(); }
                if (GUILayout.Button("Import PNG...", GUILayout.Width(100))) ImportPng();
            }
            if (source == null) { EditorGUILayout.EndScrollView(); return; }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(data == null ? "Analyse" : "Analyse again", GUILayout.Height(26))) Analyse();
                GUI.enabled = data != null;
                if (GUILayout.Button("Build Scene", GUILayout.Height(26))) EditorApplication.delayCall += Build;   // outside OnGUI: an error must not break the window layout
                GUI.enabled = true;
            }
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.Info);

            if (profile != null)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Colours -> what they are", EditorStyles.boldLabel);
                bool changed = false;
                foreach (var s in profile.palette)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var c = EditorGUILayout.ColorField(GUIContent.none, s.color, false, false, false, GUILayout.Width(50));
                        if (!c.Equals((Color)s.color)) { s.color = c; changed = true; }
                        var k = (CityClass)EditorGUILayout.EnumPopup(s.cls, GUILayout.Width(100));
                        if (k != s.cls) { s.cls = k; changed = true; }
                        GUILayout.Label($"#{s.color.r:x2}{s.color.g:x2}{s.color.b:x2}  {(pixels != null ? 100f * s.count / pixels.Length : 0f):0.0}%");
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("+ colour", GUILayout.Width(80))) { profile.palette.Add(new CityImportProfile.Swatch { color = Color.magenta, cls = CityClass.Open }); changed = true; }
                    if (GUILayout.Button("Reset to donjon colours", GUILayout.Width(170)) && EnsurePixels()) { profile.palette = CityAnalysis.AutoPalette(pw, ph, pixels, out _); changed = true; }
                }
                if (changed) EditorUtility.SetDirty(profile);

                EditorGUILayout.Space();
                if (profileEditor == null || profileEditor.target != profile) { if (profileEditor != null) DestroyImmediate(profileEditor); profileEditor = Editor.CreateEditor(profile); }
                profileEditor.OnInspectorGUI();
            }

            if (preview != null)
            {
                EditorGUILayout.Space();
                clickMode = GUILayout.Toolbar(clickMode, new[] { "Look", "Click: START", "Click: DESTINATION", "Click: FIRST ENCOUNTER" });
                if (profile != null && profile.firstEncounterPixel.x >= 0 && GUILayout.Button("First encounter: back to automatic", GUILayout.Width(240)))
                { profile.firstEncounterPixel = new Vector2(-1, -1); EditorUtility.SetDirty(profile); MakePreview(); }
                float w = position.width - 30f;
                float h = w * preview.height / preview.width;
                var r = GUILayoutUtility.GetRect(w, h, GUILayout.ExpandWidth(false));
                EditorGUI.DrawPreviewTexture(r, preview, null, ScaleMode.ScaleToFit);
                var e = Event.current;
                if (clickMode > 0 && e.type == EventType.MouseDown && r.Contains(e.mousePosition))
                {
                    var crop = data.crop;
                    var px = new Vector2(crop.xMin + (e.mousePosition.x - r.x) / r.width * crop.width,
                                         crop.yMin + (1f - (e.mousePosition.y - r.y) / r.height) * crop.height);
                    if (clickMode == 1) profile.startPixel = px; else if (clickMode == 2) profile.destinationPixel = px; else profile.firstEncounterPixel = px;
                    EditorUtility.SetDirty(profile);
                    clickMode = 0;
                    Analyse();
                    e.Use();
                }
                EditorGUILayout.LabelField("Preview: grey = streets, white outline = blocks, orange outline = odd-shaped (irregular) block, built with its houses as drawn, red = wall, blue = water, cyan = bridges, green outline = open square that becomes a park, green dot = start, magenta = destination, yellow = first encounter (manual; automatic = a corner on the route, logged when you build)", EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.EndScrollView();
        }

        void ImportPng()
        {
            string path = EditorUtility.OpenFilePanel("donjon town map", "", "png");
            if (string.IsNullOrEmpty(path)) return;
            EnsureFolder(SourceDir);
            string dest = $"{SourceDir}/{Path.GetFileName(path)}";
            if (File.Exists(dest) && !EditorUtility.DisplayDialog("Import", $"{dest} exists. Replace it?", "Replace", "Cancel")) return;
            File.Copy(path, dest, true);
            AssetDatabase.ImportAsset(dest);
            var imp = (TextureImporter)AssetImporter.GetAtPath(dest);
            if (imp != null) { imp.textureType = TextureImporterType.Default; imp.mipmapEnabled = false; imp.filterMode = FilterMode.Point; imp.textureCompression = TextureImporterCompression.Uncompressed; imp.npotScale = TextureImporterNPOTScale.None; imp.SaveAndReimport(); }
            source = AssetDatabase.LoadAssetAtPath<Texture2D>(dest);
            data = null; pixels = null;
            LoadProfile();
        }

        void LoadProfile()
        {
            profile = null;
            if (source == null) return;
            string texPath = AssetDatabase.GetAssetPath(source);
            string path = $"{Path.GetDirectoryName(texPath).Replace('\\', '/')}/{Path.GetFileNameWithoutExtension(texPath)}_profile.asset";
            profile = AssetDatabase.LoadAssetAtPath<CityImportProfile>(path);
            if (profile == null)
            {
                profile = CreateInstance<CityImportProfile>();
                profile.source = source;
                AssetDatabase.CreateAsset(profile, path);
            }
            if (profile.palette.Count == 0 && EnsurePixels())
            {
                profile.palette = CityAnalysis.AutoPalette(pw, ph, pixels, out _);
                EditorUtility.SetDirty(profile);
            }
        }

        /// Reads the PNG file directly, so the texture does not need Read/Write enabled and is never resized/compressed.
        bool EnsurePixels()
        {
            if (pixels != null) return true;
            string path = AssetDatabase.GetAssetPath(source);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) { status = "Can't read the image file."; return false; }
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!t.LoadImage(File.ReadAllBytes(path))) { DestroyImmediate(t); status = "Not a PNG/JPG."; return false; }
            pixels = t.GetPixels32(); pw = t.width; ph = t.height;
            DestroyImmediate(t);
            return true;
        }

        AnalysisParams Params(string env) => new AnalysisParams
        {
            palette = profile.palette, tolerance = profile.tolerance, metresPerPixel = profile.metresPerPixel,
            targetBlockSize = profile.targetBlockSize, cropMargin = profile.cropMargin,
            startPixel = profile.startPixel, destinationPixel = profile.destinationPixel, environment = env,
        };

        void Analyse()
        {
            if (!EnsurePixels() || profile == null) return;
            CityAnalysis.AutoPalette(pw, ph, pixels, out string env); // environment name only
            data = CityAnalysis.Analyze(pw, ph, pixels, Params(env));
            status = string.Join("\n", data.log);
            if (data.blocks.Count == 0) status += "\nNo city blocks found - check the colours (streets must be 'Road').";
            MakePreview();
            Repaint();
        }

        void MakePreview()
        {
            if (preview != null) DestroyImmediate(preview);
            var crop = data.crop;
            int w = crop.width, h = crop.height;
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var k = data.At(crop.xMin + x, crop.yMin + y);
                    Color32 c = k switch
                    {
                        CityClass.Road => new Color32(150, 150, 150, 255),
                        CityClass.Water => new Color32(50, 70, 200, 255),
                        CityClass.Wall => new Color32(200, 40, 40, 255),
                        CityClass.Building => new Color32(70, 70, 80, 255),
                        _ => new Color32(25, 28, 25, 255),
                    };
                    if (data.blockOf[(crop.yMin + y) * data.W + crop.xMin + x] >= 0 && k != CityClass.Building) c = new Color32(45, 48, 45, 255);
                    px[y * w + x] = c;
                }
            void P(Vector2 p, Color32 c) { int x = (int)p.x - crop.xMin, y = (int)p.y - crop.yMin; if (x >= 0 && y >= 0 && x < w && y < h) px[y * w + x] = c; }
            void L(Vector2 a, Vector2 b, Color32 c) { float l = (b - a).magnitude; for (float s = 0; s <= l; s += 0.5f) P(Vector2.Lerp(a, b, l < 1e-4f ? 0 : s / l), c); }
            foreach (var b in data.blocks) for (int i = 0; i < b.hull.Count; i++) L(b.hull[i], b.hull[(i + 1) % b.hull.Count], b.Irregular ? new Color32(200, 150, 60, 255) : new Color32(230, 230, 230, 255));
            foreach (var e in data.roads.edges) if (e.bridge || e.connector) for (int i = 1; i < e.pts.Count; i++) L(e.pts[i - 1], e.pts[i], new Color32(0, 230, 230, 255));
            foreach (var t in data.towers) for (int k = 0; k < 24; k++) P(new Vector2(t.x, t.y) + new Vector2(Mathf.Cos(k * 0.26f), Mathf.Sin(k * 0.26f)) * t.z, new Color32(255, 80, 80, 255));
            // open squares that will become parks (green)
            if (data.mpp > 0f)
                foreach (var mo in data.monuments)
                {
                    var hs = CityMesher.SquareOutline(data, data.mpp, new Vector2(mo.x, mo.y));
                    for (int i = 0; i < hs.Count; i++) { L(hs[i], hs[(i + 1) % hs.Count], new Color32(60, 230, 90, 255)); L(hs[i] + Vector2.one, hs[(i + 1) % hs.Count] + Vector2.one, new Color32(60, 230, 90, 255)); }
                }
            if (data.mpp > 0f)
                foreach (var sq in CityMesher.PlazaParks(data, data.mpp, new List<Block>()))
                    for (int i = 0; i < sq.hull.Count; i++) { var a = sq.hull[i]; var b = sq.hull[(i + 1) % sq.hull.Count]; L(a, b, new Color32(60, 230, 90, 255)); L(a + Vector2.one, b + Vector2.one, new Color32(60, 230, 90, 255)); }
            void Mark(Vector2 p, Color32 c) { for (int dy = -4; dy <= 4; dy++) for (int dx = -4; dx <= 4; dx++) if (dx * dx + dy * dy <= 16) P(p + new Vector2(dx, dy), c); }
            if (data.start.x >= 0) Mark(data.start, new Color32(40, 255, 40, 255));
            if (data.destination.x >= 0) Mark(data.destination, new Color32(255, 40, 255, 255));
            if (profile != null && profile.firstEncounterPixel.x >= 0) Mark(profile.firstEncounterPixel, new Color32(255, 220, 0, 255));
            preview = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
            preview.SetPixels32(px);
            preview.Apply();
        }

        void Build()
        {
            string name = MakeSafe(Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(source)));
            string scenePath = $"Assets/_Game/Scenes/City_{name}.unity";
            if (File.Exists(scenePath) && !EditorUtility.DisplayDialog("Build city", $"{scenePath} already exists. Rebuild and overwrite it?", "Rebuild", "Cancel")) return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            AssetDatabase.SaveAssets();
            status = string.Join("\n", data.log) + "\n\nBuilt " + scenePath + ":\n" + TestSceneBuilder.BuildCity(profile, data, name);
            // the new scene replaced the old one; profile/data stay valid
            Repaint();
        }

        /// Batch mode: Unity -batchmode -projectPath ... -executeMethod DontSayHello.EditorTools.CityFromImageWindow.BuildFromCommandLine -cityImage Assets/_Game/Maps/Source/town.png -quit
        public static void BuildFromCommandLine()
        {
            var args = System.Environment.GetCommandLineArgs();
            string img = null;
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-cityImage") img = args[i + 1];
            var w = CreateInstance<CityFromImageWindow>();
            w.source = AssetDatabase.LoadAssetAtPath<Texture2D>(img);
            if (w.source == null) throw new System.Exception("City: -cityImage not found: " + img);
            w.LoadProfile();
            w.Analyse();
            Debug.Log(w.status);
            string name = MakeSafe(Path.GetFileNameWithoutExtension(img));
            Debug.Log("[City] " + TestSceneBuilder.BuildCity(w.profile, w.data, name));
            DestroyImmediate(w);
        }

        static string MakeSafe(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in s) sb.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_');
            return sb.Length > 0 ? sb.ToString() : "Town";
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}

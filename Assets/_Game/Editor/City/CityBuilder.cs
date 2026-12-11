using System.Collections.Generic;
using System.IO;
using DontSayHello.EditorTools.City;
using static DontSayHello.EditorTools.City.CityMesher;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace DontSayHello.EditorTools
{
    /// Builds a playable scene from an analysed donjon town (see CityAnalysis / CityFromImageWindow).
    public static partial class TestSceneBuilder
    {
        public const string CityGeneratedDir = "Assets/_Game/Maps/Generated";
        static Material[] cityMats;
        //                                         Asph  Grnd  Side  Curb  FacA  FacB  Plas  Roof   Stone Water  Door  Fence Wood  Bark  Metal Brick Conc  Graf  ShopA ShopB Tower Slab  CarA  CarB  Poster
        static readonly bool[] CityCollides = { true, true, true, true, true, true, true, false, true, false, true, true, true, true, true, true, true, true, true, true, true, true, true, true, true, true, false, false };
        static Quaternion SafeLook(Vector3 v) => v.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(v) : Quaternion.identity;
        static bool Collides(int mi) => mi >= 0 && mi < CityCollides.Length && CityCollides[mi];   // new materials default to no collider

        // ------------------------------------------------------------------ entry

        public static string BuildCity(CityImportProfile prof, CityData d, string name)
        {
            EnsureFolder(MatDir); EnsureFolder(TexDir); EnsureFolder("Assets/_Game/Scenes"); EnsureFolder(CityGeneratedDir);
            MakeMaterials();
            MakeAIMaterials();
            MakeCityMaterials();

            string scenePath = $"Assets/_Game/Scenes/City_{name}.unity";
            string meshDir = $"{CityGeneratedDir}/{name}";
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(meshDir);
            EnsureFolder(meshDir);
            SetupEnvironment();

            var prm = Params(prof);
            if (d.start.x >= 0) prm.avoidPoint = (d.start - new Vector2(d.crop.xMin, d.crop.yMin)) * d.mpp;
            var root = Group($"City {name}");
            try
            {
                EditorUtility.DisplayProgressBar("City From Image", "Building geometry", 0.2f);
                CityMesher.PreloadStreetNames();
                var c = CityMesher.Generate(d, prm);
                Vector2 size = c.size;
                var spawnRoot = Group("Stalker Spawn Points", root);
                foreach (var sp in c.spawns)
                {
                    var go = new GameObject($"Spawn {sp.kind}");
                    go.transform.SetParent(spawnRoot, false);
                    go.transform.SetPositionAndRotation(new Vector3(sp.pos.x, CityMesher.Slab, sp.pos.y), SafeLook(new Vector3(sp.forward.x, 0f, sp.forward.y)));
                    var p = go.AddComponent<StalkerSpawnPoint>();
                    p.kind = (SpawnKind)(int)sp.kind;
                    p.depth = sp.depth;
                    p.stalkerAlley = c.stalkerAlleyMouths.Contains(sp.pos);
                }
                var lampRoot = Group("Street Lamps", root);
                foreach (var l in c.lamps) Lamp(lampRoot, l.pos, l.yaw, true);
                foreach (var m in c.machines)
                    CigaretteMachine.Create(new Vector3(m.pos.x, CityMesher.Slab, m.pos.y), SafeLook(new Vector3(m.outward.x, 0f, m.outward.y)), root);
                Boundary(root, size);

                EditorUtility.DisplayProgressBar("City From Image", "Saving meshes", 0.75f);
                int verts = WriteChunks(c.chunks, root, meshDir, name);
                var propRoot = Group("Street Props (hidden on low quality)", root);
                propRoot.gameObject.AddComponent<QualityDetail>();
                if (prm.vienna) root.gameObject.AddComponent<WaterFlow>().water = cityMats[(int)CM.Water];
                verts += WriteChunks(c.props, propRoot, meshDir, name, "props_");
                var labelRoot = Group("Signs and labels", root);
                foreach (var lb in c.labels) Label(labelRoot, lb.text, lb.pos, lb.yaw, lb.lineHeight);
                foreach (var sg in c.signs)
                {
                    var sgo = Group($"Street sign {sg.text}", labelRoot);
                    sgo.SetPositionAndRotation(sg.pos, Quaternion.Euler(0f, sg.yaw, 0f));
                    Box("Plate", sgo, new Vector3(0f, 0f, 0.02f), new Vector3(Mathf.Max(1.2f, sg.text.Length * 0.11f), 0.3f, 0.03f), mSignBoard, false, true);
                    Label(sgo, sg.text, sg.pos + sgo.forward * -0.01f + Vector3.up * 0.0f, sg.yaw, 0.16f);
                }
                // invisible walls: the town wall outline (you never leave the town) and the river edges (you never enter the water)
                var barrierRoot = Group("Barriers (invisible)", root);
                void Barrier(Vector2 a, Vector2 b, float thick, float y0, float y1)
                {
                    float len = (b - a).magnitude; if (len < 0.05f) return;
                    var go = new GameObject("Barrier");
                    go.transform.SetParent(barrierRoot, false);
                    var mid = (a + b) * 0.5f;
                    go.transform.SetPositionAndRotation(new Vector3(mid.x, (y0 + y1) * 0.5f, mid.y), SafeLook(new Vector3(b.x - a.x, 0f, b.y - a.y)));
                    go.AddComponent<BoxCollider>().size = new Vector3(thick, y1 - y0, len + thick);
                    go.isStatic = true;
                }
                if (c.boundary != null)
                    for (int i = 0; i < c.boundary.Count; i++) Barrier(c.boundary[i], c.boundary[(i + 1) % c.boundary.Count], 2f, -10f, 40f);
                foreach (var rb in c.riverBarriers) Barrier(rb.a, rb.b, 0.3f, -4f, 2.2f);
                // along the viaduct itself (same pieces it's built from): <= 20 m boxes, overlapping, as thick as the viaduct
                float vw = Mathf.Max(1f, prof.viaductWidth);
                foreach (var ws in c.wallSegs)
                {
                    float wl = (ws.b - ws.a).magnitude; if (wl < 0.05f) continue;
                    var wd = (ws.b - ws.a) / wl;
                    int pieces = Mathf.Max(1, Mathf.CeilToInt(wl / 20f));
                    for (int q = 0; q < pieces; q++)
                        Barrier(ws.a + wd * (wl * q / pieces - 0.5f), ws.a + wd * (wl * (q + 1) / pieces + 0.5f), vw, -10f, 40f);
                }
                // check: a player-sized capsule pushed across the wall every metre must always hit something
                {
                    Physics.SyncTransforms();
                    int tests = 0, leaks = 0; Vector3 firstLeak = default;
                    foreach (var ws in c.wallSegs)
                    {
                        float wl = (ws.b - ws.a).magnitude; if (wl < 0.05f) continue;
                        var wd = (ws.b - ws.a) / wl; var wn = new Vector2(wd.y, -wd.x);
                        for (float t = 0f; t <= wl; t += 1f)
                        {
                            var p = ws.a + wd * t;
                            foreach (float side in new[] { 1f, -1f })
                            {
                                var from = p + wn * side * (vw * 0.5f + 3f);
                                Vector3 f3 = new Vector3(from.x, 0.5f, from.y), dir = new Vector3(-wn.x * side, 0f, -wn.y * side);
                                tests++;
                                if (!Physics.CapsuleCast(f3, f3 + Vector3.up * 1.0f, 0.35f, dir, vw + 6f, ~0, QueryTriggerInteraction.Ignore))
                                { if (leaks == 0) firstLeak = f3; leaks++; }
                            }
                        }
                    }
                    if (leaks > 0) Debug.LogError($"[City] Town wall check: {leaks} of {tests} capsule tests got through the wall (first near {firstLeak}).");
                    else Debug.Log($"[City] Town wall check: 0 of {tests} capsule tests got through the wall.");
                }
                foreach (var li in c.lights) PointLight(labelRoot, "Kiosk light", li.pos, new Color(1f, 0.85f, 0.6f), li.intensity, li.range);

                EditorUtility.DisplayProgressBar("City From Image", "Player, stalker, phone", 0.9f);
                var startW = c.W(d.start.x >= 0 ? d.start : new Vector2(d.crop.center.x, d.crop.center.y));
                var destW = c.W(d.destination.x >= 0 ? d.destination : d.start);
                var safe = CitySafeDoor(c, root, destW);
                Vector2 look = destW - startW;
                float yaw = look.sqrMagnitude > 1f ? Mathf.Atan2(look.x, look.y) * Mathf.Rad2Deg : 0f;
                var player = BuildPlayer(new Vector3(startW.x, 0.3f, startW.y), yaw);
                var checkpoint = new GameObject("Checkpoint (respawn)");
                checkpoint.transform.SetPositionAndRotation(new Vector3(startW.x, 0.3f, startW.y), Quaternion.Euler(0f, yaw, 0f));

                var stalkerGO = new GameObject("Stalker");
                stalkerGO.transform.position = new Vector3(destW.x, 0.15f, destW.y) + new Vector3(0f, 0f, 3f);
                stalkerGO.AddComponent<StalkerBillboard>();
                var ai = stalkerGO.AddComponent<StalkerAI>();
                ai.checkpoint = checkpoint.transform;
                var director = new GameObject("Stalker Director");
                director.AddComponent<StalkerDirector>().stalker = ai;
                { int off = 0; foreach (var l in c.lamps) if (!CityMesher.OnSlab(c, new Vector2(l.pos.x, l.pos.z))) off++;
                  if (off > 0) Debug.LogWarning($"[City] {off} lamp posts are not on a sidewalk."); }
                if (!string.IsNullOrEmpty(c.normalReport)) Debug.LogWarning("[City] Inward-facing triangles (winding vs normal) per material: " + c.normalReport);
                else Debug.Log("[City] Normal check: all generated faces point outward.");
                if (c.hasEncounter)
                {
                    // the real corner: he stands here first; nothing else happens until this encounter is done
                    var enc = new GameObject("First Encounter (drag to move him)");
                    enc.transform.SetPositionAndRotation(new Vector3(c.encounterPos.x, CityMesher.Slab, c.encounterPos.y),
                        SafeLook(new Vector3(c.encounterFacing.x, 0f, c.encounterFacing.y)));
                    enc.AddComponent<ScriptedEncounter>().stalker = ai;
                    Debug.Log($"[City] First encounter at {c.encounterPos} ({c.encounterNote})");
                }
                else Debug.LogWarning($"[City] No first encounter placed: {c.encounterNote}");

                var baker = new GameObject("NavMesh (runtime bake)");
                baker.AddComponent<NavMeshRuntimeBaker>().bounds =
                    new Bounds(new Vector3(size.x / 2f, 8f, size.y / 2f), new Vector3(size.x + 4f, 30f, size.y + 4f));

                new GameObject("HUD").AddComponent<HUD>();
                var snow = new GameObject("Snow");
                var sf = snow.AddComponent<SnowFollower>();
                sf.material = MakeSnowMaterial();
                sf.target = player.transform;

                var map = player.GetComponentInChildren<PhoneMap>();
                // only streets you can actually walk to from the start: the road-graph component containing the start,
                // without pieces that end up in the water (except bridges) or inside buildings
                var streets = new List<Vector4>();
                var comp = d.roads.Components(out _);
                int startComp = -1; float sbest = float.MaxValue;
                for (int i = 0; i < d.roads.nodes.Count; i++)
                {
                    float q = (d.roads.nodes[i] - d.start).sqrMagnitude;
                    if (q < sbest) { sbest = q; startComp = comp[i]; }
                }
                int dropped = 0;
                foreach (var e in d.roads.edges)
                {
                    if (startComp >= 0 && comp[e.a] != startComp) { dropped++; continue; }
                    for (int i = 1; i < e.pts.Count; i++)
                    {
                        Vector2 a = c.W(e.pts[i - 1]), b = c.W(e.pts[i]), mid = (a + b) * 0.5f;
                        if ((!e.bridge && d.At(c.Px(mid)) == CityClass.Water) || CityMesher.InsideBuildingLine(c, mid) || !CityMesher.InTown(c, mid, -3f)) { dropped++; continue; }
                        streets.Add(new Vector4(a.x, a.y, b.x, b.y));
                    }
                }
                // park paths: gate -> centre, and the gate joined to the nearest street (that segment is split there)
                foreach (var pp in c.parkPaths)
                {
                    int bi = -1; float bd = 25f; Vector2 bq = default;
                    for (int si = 0; si < streets.Count; si++)
                    {
                        Vector2 a = new Vector2(streets[si].x, streets[si].y), b = new Vector2(streets[si].z, streets[si].w), ab = b - a;
                        float t = Mathf.Clamp01(Vector2.Dot(pp.a - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
                        var q = a + ab * t; float dd = (q - pp.a).magnitude;
                        if (dd < bd) { bd = dd; bi = si; bq = q; }
                    }
                    if (bi < 0) continue;
                    var sg = streets[bi];
                    streets[bi] = new Vector4(sg.x, sg.y, bq.x, bq.y);
                    streets.Add(new Vector4(bq.x, bq.y, sg.z, sg.w));
                    streets.Add(new Vector4(bq.x, bq.y, pp.a.x, pp.a.y));
                    streets.Add(new Vector4(pp.a.x, pp.a.y, pp.b.x, pp.b.y));
                }
                Debug.Log($"[City] Phone map: {streets.Count} street segments reachable from the start, {dropped} left out (disconnected, water or inside buildings).");
                map.player = player.transform;
                map.streets = streets.ToArray();
                map.destination = safe;

                EditorSceneManager.SaveScene(scene, scenePath);
                AddToBuildSettings(scenePath);
                AssetDatabase.SaveAssets();
                Selection.activeGameObject = player;
                string report = $"{c.blocks.Count} blocks, {c.buildings} buildings, {c.lamps.Count} lamps, {c.machines.Count} cigarette machines, {c.spawns.Count} stalker spawn points, {d.bridges.Count} bridges, {verts / 1000}k vertices. Size {size.x:0} x {size.y:0} m. First encounter: {(c.hasEncounter ? c.encounterNote : "none, " + c.encounterNote)}.";
                Debug.Log($"[City] Built {scenePath}: {report}");
                return report;
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        static CityBuildParams Params(CityImportProfile p) => p.ToBuildParams();

        public const string MenuScenePath = "Assets/_Game/Scenes/MainMenu.unity";

        /// Title screen (Start Game -> Small / Medium / Big town, Options, Exit); first scene of the build.
        [MenuItem("Don't Say Hello/Build Main Menu Scene", priority = 21)]
        public static void BuildMenuScene()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (!System.IO.File.Exists(SeededScenePath)) BuildSeededScene();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cam = new GameObject("Menu camera").AddComponent<Camera>();
            cam.tag = "MainCamera"; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black; cam.cullingMask = 0;
            cam.gameObject.AddComponent<AudioListener>();
            new GameObject("Main Menu").AddComponent<MainMenu>();
            EditorSceneManager.SaveScene(scene, MenuScenePath);
            // menu first, the generated town second
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            list.RemoveAll(x => x.path == MenuScenePath || x.path == SeededScenePath);
            list.Insert(0, new EditorBuildSettingsScene(SeededScenePath, true));
            list.Insert(0, new EditorBuildSettingsScene(MenuScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log($"[Menu] Built {MenuScenePath} (first scene in Build Settings).");
        }


        // ------------------------------------------------------------------ seeded city (built at game start)

        public const string SeededScenePath = "Assets/_Game/Scenes/City_Seeded.unity";

        [MenuItem("Don't Say Hello/Build Seeded City Scene", priority = 20)]
        public static void BuildSeededFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildSeededScene();
        }

        /// The scene holds no city: CityRuntime generates a new one from a random seed every time it starts.
        /// Batch: Unity -batchmode -executeMethod DontSayHello.EditorTools.TestSceneBuilder.BuildSeededScene -quit
        public static void BuildSeededScene()
        {
            EnsureFolder(MatDir); EnsureFolder(TexDir); EnsureFolder("Assets/_Game/Scenes");
            MakeMaterials();
            MakeAIMaterials();
            MakeCityMaterials();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SetupEnvironment();

            var game = new GameObject("Game (switched on when the city is built)");
            var player = BuildPlayer(new Vector3(0f, 0.3f, 0f), 0f);
            player.transform.SetParent(game.transform, true);
            var checkpoint = new GameObject("Checkpoint (respawn)");
            checkpoint.transform.SetParent(game.transform, false);
            var stalkerGO = new GameObject("Stalker");
            stalkerGO.transform.SetParent(game.transform, false);
            stalkerGO.AddComponent<StalkerBillboard>();
            var ai = stalkerGO.AddComponent<StalkerAI>();
            ai.checkpoint = checkpoint.transform;
            var director = new GameObject("Stalker Director");
            director.transform.SetParent(game.transform, false);
            director.AddComponent<StalkerDirector>().stalker = ai;
            var baker = new GameObject("NavMesh (runtime bake)");
            baker.transform.SetParent(game.transform, false);
            var bk = baker.AddComponent<NavMeshRuntimeBaker>();
            var hud = new GameObject("HUD"); hud.transform.SetParent(game.transform, false); hud.AddComponent<HUD>();
            var snow = new GameObject("Snow"); snow.transform.SetParent(game.transform, false);
            var sf = snow.AddComponent<SnowFollower>();
            sf.material = MakeSnowMaterial();
            sf.target = player.transform;
            game.SetActive(false);

            var gen = new GameObject("City Generator (seeded)").AddComponent<CityRuntime>();
            gen.gameRoot = game; gen.player = player.transform; gen.checkpoint = checkpoint.transform; gen.stalker = ai; gen.baker = bk;
            gen.cityMats = (Material[])cityMats.Clone();
            gen.metal = mMetal; gen.lampHead = mLampHead; gen.signBoard = mSignBoard; gen.safeDoor = mSafeDoor;

            EditorSceneManager.SaveScene(scene, SeededScenePath);
            AddToBuildSettings(SeededScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[City] Built {SeededScenePath}. Press Play: a new town is generated every start (console: seed, regen [seed]).");
        }


        static void MakeCityMaterials()
        {
            var shader = Shader.Find("DontSayHello/PS1 Lit");
            var facade = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/Facade.asset");
            var plasterTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/Plaster.asset");
            var roofTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/Roof.asset");
            var stoneTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/Stone.asset");
            var curbTex = StreetTex("curb_granite_128x32") ?? AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/Curb.asset");
            var doorTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/Door.asset");
            cityMats = new Material[(int)CM.Count];
            // ground UVs are world/10 m. Flat ground gets almost no affine warp (big quads bent the texture into wavy seams),
            // and mipmapped textures (no moire at grazing angles)
            cityMats[(int)CM.Asphalt] = Mat("City Asphalt", shader, StreetTex("road_asphalt_128") ?? Tex("CityAsphalt", Mipped(NoiseTex(new Color(0.16f, 0.16f, 0.17f), 0.05f, 11, true))), Color.white, new Vector2(4, 4), null, GroundAffine);
            cityMats[(int)CM.Ground] = Mat("City Ground", shader, Tex("CityGround", Mipped(NoiseTex(new Color(0.20f, 0.19f, 0.17f), 0.07f, 17, true))), Color.white, new Vector2(4, 4), null, GroundAffine);
            // Viennese sidewalk: grey asphalt, a little lighter than the road, with faint patch seams, no fine tile grid
            cityMats[(int)CM.Sidewalk] = Mat("City Sidewalk", shader, StreetTex("sidewalk_asphalt_128") ?? Tex("CitySidewalk", SidewalkTex()), Color.white, new Vector2(4, 4), null, GroundAffine);
            cityMats[(int)CM.Curb] = Mat("City Curb", shader, curbTex, new Color(0.56f, 0.56f, 0.58f), Vector2.one, null, GroundAffine);   // granite edge   // white read as an overbright strip
            cityMats[(int)CM.FacadeA] = Mat("City Facade A", shader, facade, Color.white, Vector2.one, null, BigFaceAffine);
            cityMats[(int)CM.FacadeB] = Mat("City Facade B", shader, facade, new Color(0.86f, 0.84f, 0.8f), Vector2.one, null, BigFaceAffine);
            cityMats[(int)CM.Plaster] = Mat("City Plaster", shader, plasterTex, new Color(0.8f, 0.8f, 0.78f), Vector2.one, null, BigFaceAffine);
            cityMats[(int)CM.Roof] = Mat("City Roof", shader, roofTex, Color.white, Vector2.one, null, BigFaceAffine);
            cityMats[(int)CM.Stone] = Mat("City Stone", shader, stoneTex, new Color(0.75f, 0.74f, 0.7f), Vector2.one, null, BigFaceAffine);
            cityMats[(int)CM.Water] = Mat("City Water", shader, Tex("RiverWater", WaterTex()), new Color(0.42f, 0.45f, 0.5f), Vector2.one);   // brighter: in the dark the old tint read as black ground
            cityMats[(int)CM.Door] = Mat("City Door", shader, doorTex, new Color(0.55f, 0.5f, 0.45f), Vector2.one);
            cityMats[(int)CM.Fence] = mFence;
            cityMats[(int)CM.Wood] = Mat("City Bench Wood", shader, AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/Wood.asset"), Color.white, Vector2.one);
            cityMats[(int)CM.Bark] = Mat("City Bark", shader, AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/Wood.asset"), new Color(0.35f, 0.33f, 0.32f), Vector2.one);
            cityMats[(int)CM.Metal] = mMetal;
            cityMats[(int)CM.Brick] = Mat("City Brick", shader, Tex("Brick", BrickTex()), Color.white, Vector2.one, null, BigFaceAffine);
            var concrete = Tex("Concrete", NoiseTex(new Color(0.5f, 0.5f, 0.49f), 0.06f, 61, true));
            cityMats[(int)CM.Concrete] = Mat("City Concrete", shader, concrete, Color.white, Vector2.one, null, BigFaceAffine);
            cityMats[(int)CM.Graffiti] = Mat("City Graffiti", shader, Tex("Graffiti", GraffitiTex()), Color.white, Vector2.one, null, BigFaceAffine);
            cityMats[(int)CM.ShopA] = Mat("City Shop Window", shader, Tex("ShopWindow", ShopTex(false)), Color.white, Vector2.one, null, BigFaceAffine);
            cityMats[(int)CM.ShopB] = Mat("City Shop Shutter", shader, Tex("ShopShutter", ShopTex(true)), Color.white, Vector2.one, null, BigFaceAffine);
            cityMats[(int)CM.Tower] = Mat("City Tower", shader, Tex("TowerGrid", TowerTex()), Color.white, Vector2.one, null, BigFaceAffine);
            cityMats[(int)CM.Slab] = Mat("City Gemeindebau", shader, Tex("Gemeindebau", SlabTex()), Color.white, Vector2.one, null, BigFaceAffine);
            var car = Tex("CarPaint", NoiseTex(new Color(0.3f, 0.3f, 0.32f), 0.03f, 67, false));
            cityMats[(int)CM.CarA] = Mat("City Car A", shader, car, Color.white, Vector2.one);
            cityMats[(int)CM.CarB] = Mat("City Car B", shader, car, new Color(0.55f, 0.55f, 0.55f), Vector2.one);
            cityMats[(int)CM.Poster] = Mat("City Posters", shader, Tex("Posters", PosterTex()), Color.white, Vector2.one);
            cityMats[(int)CM.Shrub] = Mat("City Evergreen Shrubs", shader, null, new Color(0.11f, 0.13f, 0.11f), Vector2.one);
            cityMats[(int)CM.Grass] = Mat("City Dead Grass", shader, null, new Color(0.30f, 0.29f, 0.26f), Vector2.one);
            cityMats[(int)CM.Dark] = Mat("City Glass and Tyres", shader, null, new Color(0.07f, 0.075f, 0.08f), Vector2.one);
            // Gründerzeit facade (tall windows) replaces the generic one for the city
            var gz = Tex("FacadeGruenderzeit", GruenderzeitTex());
            cityMats[(int)CM.FacadeA] = Mat("City Facade A", shader, gz, new Color(0.95f, 0.93f, 0.88f), Vector2.one, null, BigFaceAffine);
            cityMats[(int)CM.FacadeB] = Mat("City Facade B", shader, gz, new Color(0.78f, 0.76f, 0.72f), Vector2.one, null, BigFaceAffine);
        }

        // ------------------------------------------------------------------ misc

        static void Boundary(Transform parent, Vector2 size)
        {
            var g = Group("Map Boundary (invisible)", parent);
            void B(Vector3 pos, Vector3 s) { var go = new GameObject("Boundary"); go.transform.SetParent(g, false); go.transform.position = pos; go.AddComponent<BoxCollider>().size = s; }
            B(new Vector3(size.x / 2, 10f, -1f), new Vector3(size.x + 4, 20f, 2f));
            B(new Vector3(size.x / 2, 10f, size.y + 1f), new Vector3(size.x + 4, 20f, 2f));
            B(new Vector3(-1f, 10f, size.y / 2), new Vector3(2f, 20f, size.y + 4));
            B(new Vector3(size.x + 1f, 10f, size.y / 2), new Vector3(2f, 20f, size.y + 4));
        }

        /// A green-lit SAFE door on the facade nearest to the destination; returns the phone's route target.
        static Transform CitySafeDoor(CityCtx c, Transform root, Vector2 dest)
        {
            var g = Group("SAFE door", root);
            Vector2 best = dest, outw = Vector2.up; float bd = 40f; bool found = false;
            foreach (var f in c.fronts)
            {
                if ((f.b - f.a).magnitude < 6f) continue;
                var e = f.b - f.a; float t = Mathf.Clamp(Vector2.Dot(dest - f.a, e) / e.sqrMagnitude, 0.25f, 0.75f);
                var q = f.a + e * t;
                float dd = (q - dest).magnitude;
                if (dd < bd) { bd = dd; best = q; outw = f.outward; found = true; }
            }
            float yaw = Mathf.Atan2(-outw.x, -outw.y) * Mathf.Rad2Deg; // door faces the street: viewer looks against 'outw'
            var rot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 P(Vector2 p, float y) => new Vector3(p.x, y, p.y);
            if (found)
            {
                var door = Box("Safe Door", g, P(best + outw * 0.07f, CityMesher.Slab + 1.1f), new Vector3(1.2f, 2.2f, 0.12f), mSafeDoor);
                door.transform.rotation = rot;
            }
            else Sign(g, P(best, 0f), yaw, "SAFE");
            Label(g, "SAFE", P(best + outw * 0.2f, CityMesher.Slab + 2.6f), yaw, 0.35f);
            PointLight(g, "Door light", P(best + outw * 1f, 2.9f), new Color(0.6f, 1f, 0.7f), 4f, 6f);
            var zone = new GameObject("Safe Zone");
            zone.transform.SetParent(g, false);
            zone.transform.SetPositionAndRotation(P(best + outw * 1.6f, 1.5f), rot);
            var bc = zone.AddComponent<BoxCollider>();
            bc.isTrigger = true; bc.size = new Vector3(3f, 3f, 3f);
            zone.AddComponent<SafeZone>();
            var target = new GameObject("Safe Door (phone destination)");
            target.transform.SetParent(g, false);
            target.transform.position = P(best + outw * 1.6f, CityMesher.Slab);
            return target.transform;
        }

        // ------------------------------------------------------------------ city textures (64x64, monochrome-friendly)

        static Texture2D Paint(System.Func<int, int, Color> f)
        {
            var t = NewTex();
            for (int y = 0; y < T; y++) for (int x = 0; x < T; x++) t.SetPixel(x, y, f(x, y));
            t.Apply();
            return t;
        }

        static float H(int x, int y, int s) { unchecked { int h = x * 374761393 + y * 668265263 + s * 982451653; h = (h ^ (h >> 13)) * 1274126177; return (h & 0xffff) / 65535f; } }

        /// One window bay of a Gründerzeit facade (3 m x one storey): tall window, sill, lintel cap.
        const float GroundAffine = 0.12f;

        /// Same texture with mipmaps (point-filtered mips: no shimmering streaks on far ground).
        static Texture2D Mipped(Texture2D src)
        {
            var t = new Texture2D(src.width, src.height, TextureFormat.RGBA32, true);
            t.SetPixels(src.GetPixels()); t.Apply(true);
            return t;
        }

        /// 2.5 m of sidewalk asphalt: mid grey, sparse light grit, one faint repair seam.
        static Texture2D SidewalkTex()
        {
            var t = new Texture2D(T, T, TextureFormat.RGBA32, true);
            for (int y = 0; y < T; y++)
                for (int x = 0; x < T; x++)
                {
                    float n = H(x, y, 31) * 0.035f + H(x / 4, y / 4, 32) * 0.03f;
                    float v = 0.27f + n;
                    if (H(x, y, 33) > 0.97f) v += 0.08f;                  // grit
                    if (x == 40 && y > 6 && y < 58) v -= 0.05f;           // patch seam
                    if (y == 6 && x > 40) v -= 0.05f;
                    t.SetPixel(x, y, new Color(v, v, v * 1.02f));
                }
            t.Apply(true);
            return t;
        }

        static Texture2D GruenderzeitTex() => Paint((x, y) =>
        {
            float n = H(x, y, 1) * 0.05f;
            var plaster = new Color(0.62f + n, 0.6f + n, 0.56f + n);
            bool win = x >= 22 && x < 42 && y >= 12 && y < 52;
            if (win) { bool frame = x == 22 || x == 41 || y == 12 || y == 51 || x == 31 || x == 32 || y == 36; return frame ? new Color(0.35f, 0.33f, 0.3f) : new Color(0.05f, 0.05f, 0.06f); }
            if (y >= 9 && y < 12 && x >= 19 && x < 45) return plaster * 0.75f;          // sill
            if (y >= 53 && y < 58 && x >= 19 && x < 45) return plaster * (y == 57 ? 0.7f : 1.15f); // lintel cap
            if (x < 2 || x >= 62) return plaster * 0.9f;                                  // pilaster edge
            return plaster;
        });

        static Texture2D ShopTex(bool shutter) => Paint((x, y) =>
        {
            float n = H(x, y, 2) * 0.04f;
            if (y >= 54) return new Color(0.2f + n, 0.2f + n, 0.2f + n);                   // fascia (sign band)
            if (x < 3 || x >= 61 || y < 4) return new Color(0.3f + n, 0.29f + n, 0.28f + n);
            if (shutter) return (y / 3) % 2 == 0 ? new Color(0.42f + n, 0.42f + n, 0.42f + n) : new Color(0.28f, 0.28f, 0.28f);
            bool frame = x == 31 || x == 32 || y == 4 || y == 53;
            return frame ? new Color(0.25f, 0.25f, 0.25f) : new Color(0.04f + n * 0.5f, 0.045f, 0.05f);
        });

        static Texture2D TowerTex() => Paint((x, y) =>
        {
            int cx = x / 16, cy = y / 16; int lx = x % 16, ly = y % 16;
            if (lx < 2 || ly < 3) return new Color(0.5f, 0.5f, 0.5f);                      // concrete grid
            bool lit = H(cx, cy, 5) > 0.82f;
            return lit ? new Color(0.75f, 0.73f, 0.65f) : new Color(0.07f, 0.075f, 0.085f) + Color.white * (H(x, y, 6) * 0.03f);
        });

        static Texture2D SlabTex() => Paint((x, y) =>
        {
            float n = H(x, y, 3) * 0.05f;
            var c = new Color(0.55f + n, 0.55f + n, 0.53f + n);
            bool win = (x >= 10 && x < 28 || x >= 36 && x < 54) && y >= 20 && y < 46;
            if (win) return (x == 19 || x == 45) ? c * 0.6f : new Color(0.06f, 0.06f, 0.07f);
            if (y < 3) return c * 0.85f;
            return c;
        });

        static Texture2D BrickTex() => Paint((x, y) =>
        {
            int row = y / 8; int ox = (row % 2) * 8;
            bool mortar = y % 8 == 0 || (x + ox) % 16 == 0;
            float n = H((x + ox) / 16, row, 4) * 0.12f + H(x, y, 9) * 0.04f;
            return mortar ? new Color(0.5f, 0.49f, 0.46f) : new Color(0.32f + n, 0.24f + n * 0.8f, 0.2f + n * 0.7f);
        });

        /// Dark water with soft long ripples (scrolled slowly by WaterFlow).
        static Texture2D WaterTex() => Paint((x, y) =>
        {
            float n = 0.45f + 0.35f * H(x / 8, y / 2, 21) + 0.15f * H(x / 3, y, 22) + 0.05f * Mathf.Sin(y * 0.8f + x * 0.1f);
            return new Color(n * 0.9f, n * 0.95f, n);
        });

        static Texture2D GraffitiTex()
        {
            var t = Paint((x, y) => { float n = H(x, y, 10) * 0.06f; return new Color(0.48f + n, 0.48f + n, 0.47f + n); });
            var r = new System.Random(5);
            for (int s = 0; s < 7; s++)
            {
                float shade = r.NextDouble() < 0.5 ? 0.12f : 0.85f;
                float x0 = r.Next(T), y0 = r.Next(10, 40), ang = (float)r.NextDouble() * 6.28f;
                for (int k = 0; k < 60; k++)
                {
                    ang += ((float)r.NextDouble() - 0.5f) * 1.2f;
                    x0 += Mathf.Cos(ang) * 1.4f; y0 = Mathf.Clamp(y0 + Mathf.Sin(ang) * 1.4f, 4, 50);
                    for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                            t.SetPixel(((int)x0 + dx + T) % T, (int)y0 + dy, new Color(shade, shade, shade));
                }
            }
            t.Apply();
            return t;
        }

        static Texture2D PosterTex() => Paint((x, y) =>
        {
            int px = x / 16, py = y / 21;
            float b = H(px, py, 12);
            bool border = x % 16 == 0 || y % 21 == 0;
            return border ? new Color(0.2f, 0.2f, 0.2f) : new Color(0.3f + b * 0.6f, 0.3f + b * 0.6f, 0.3f + b * 0.55f) * (H(x / 4, y / 4, 13) > 0.7f ? 0.6f : 1f);
        });

        static int WriteChunks(ChunkSet set, Transform root, string dir, string name, string prefix = "")
        {
            // one mesh file per 256 m region keeps every file small enough for git hosting
            var containers = new Dictionary<(int, int), Mesh>();
            var groups = new Dictionary<(int, int), Transform>();
            int verts = 0;
            foreach (var kv in set.chunks)
            {
                var (cx, cz, mi) = kv.Key;
                var md = kv.Value;
                if (md.t.Count == 0) continue;
                if (!groups.TryGetValue((cx, cz), out var grp)) groups[(cx, cz)] = grp = Group($"{prefix}Chunk {cx},{cz}", root);
                var mesh = new Mesh { name = $"{name} {cx},{cz} {(CM)mi}" };
                if (md.v.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(md.v); mesh.SetNormals(md.n); mesh.SetUVs(0, md.uv); mesh.SetTriangles(md.t, 0);
                mesh.RecalculateBounds();
                var region = (Mathf.FloorToInt(cx / 4f), Mathf.FloorToInt(cz / 4f));
                if (!containers.TryGetValue(region, out var container))
                {
                    containers[region] = container = new Mesh { name = $"{name} region {region.Item1},{region.Item2}" };
                    AssetDatabase.CreateAsset(container, $"{dir}/{name}_{prefix}r{region.Item1}_{region.Item2}.asset");
                }
                AssetDatabase.AddObjectToAsset(mesh, container);
                verts += md.v.Count;
                var go = new GameObject(prefix + ((CM)mi).ToString());   // "props_..." = street furniture (lamp pools ignore it)
                go.transform.SetParent(grp, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = cityMats[mi];
                r.shadowCastingMode = ShadowCastingMode.Off;
                if (Collides(mi)) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
            AssetDatabase.SaveAssets();
            return verts;
        }
    }
}

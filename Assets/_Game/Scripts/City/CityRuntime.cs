using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using DontSayHello.EditorTools;
using DontSayHello.EditorTools.City;
using static DontSayHello.EditorTools.City.CityMesher;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DontSayHello
{
    /// Builds a new town from a random seed when the scene starts (black loading screen meanwhile), then switches on
    /// the gameplay objects (player, stalker, HUD, NavMesh bake), which wait under 'gameRoot' (inactive in the scene).
    /// Console: "seed" prints the seed, "regen [seed|random] [size]" builds a new town.
    [DefaultExecutionOrder(-2000)]
    public class CityRuntime : MonoBehaviour
    {
        public enum MapSize { Small, Medium, Big, Giant, Gargantuan }

        /// Set before loading the scene (menu / console). null = random.
        public static int? NextSeed;
        public static MapSize Size = MapSize.Small;
        /// The words typed as the seed (null = a number or random); shown with the seed.
        public static string SeedText;
        public static int CurrentSeed { get; private set; }
        public static string SeedLabel => SeedText != null ? $"{CurrentSeed} (\"{SeedText}\")" : CurrentSeed.ToString();
        public static CityMesher.CityCtx LastCity { get; private set; }
        public static float LastGenerationSeconds { get; private set; }
        /// Show the backstory (Resources/Intro.txt) while the town is generated; set by the main menu.
        public static bool ShowIntro;
        string introText;
        bool waitKey, seedTyped;
        /// Shown on the loading screen when a typed seed gives a town that failed the checks.
        public static string SeedWarning { get; private set; }
        GameObject encounterObj;
        PhoneMap phoneMap;

        [Header("Gameplay objects (inactive until the town is built)")]
        public GameObject gameRoot;
        public Transform player, checkpoint;
        public StalkerAI stalker;
        public NavMeshRuntimeBaker baker;

        [Header("Materials (filled by the scene builder)")]
        public Material[] cityMats;
        bool groundMatsReady;

        /// The scene still points at the old test-scene ground materials (asphalt tiled 4x5, sidewalk 3x10: stretched,
        /// and full affine warp). The meshes now carry world planar UVs (CityGroundUV), so give the street surfaces
        /// runtime copies with square tiling and only a trace of affine warp. Assets on disk stay untouched.
        public const float GroundAffine = 0.1f;
        void PrepareGroundMats()
        {
            if (groundMatsReady || cityMats == null) return;
            groundMatsReady = true;
            cityMats = StreetMats(cityMats);
        }
        /// Copy of the town materials with the street surfaces prepared as above (the main menu backdrop uses it too).
        public static Material[] StreetMats(Material[] src)
        {
            var mats = (Material[])src.Clone();
            foreach (var cm in new[] { CM.Asphalt, CM.Sidewalk, CM.Ground, CM.Curb })
            {
                int i = (int)cm;
                if (i >= mats.Length || mats[i] == null) continue;
                var m = new Material(mats[i]) { name = mats[i].name + " (street)" };
                float tiling = cm == CM.Curb ? 1f : CityMesher.GroundTexTiling;
                if (m.HasProperty("_BaseMap")) m.SetTextureScale("_BaseMap", new Vector2(tiling, tiling));
                // curb: v = y / CurbTexHeight; shift so the texture's top row sits on the curb top (y = Slab)
                if (cm == CM.Curb && m.HasProperty("_BaseMap")) m.SetTextureOffset("_BaseMap", new Vector2(0f, 1f - Slab / CityMesher.CurbTexHeight));
                if (m.HasProperty("_AffineAmount")) m.SetFloat("_AffineAmount", GroundAffine);
                // the approved granite is darker than the old curb noise: the old 0.56 tint turned the curb face black
                if (cm == CM.Curb && m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(0.92f, 0.92f, 0.94f));
                mats[i] = m;
            }
            return mats;
        }
        public Material metal, lampHead, signBoard, safeDoor;

        [Tooltip("Town build settings; empty = defaults.")]
        public CityImportProfile profile;

        string status = "Generating the city";
        static bool shadersWarm;
        /// 0..1 while the town loads (shown by the loading screen's bar).
        public float LoadProgress;
        bool loading = true;
        Camera loadCam;
        Texture2D black;
        GUIStyle style;

        static readonly bool[] Collides = { true, true, true, true, true, true, true, false, true, false, true, true, true, true, true, true, true, true, true, true, true, true, true, true, true, true, false, false };
        public static bool DoesCollide(int mi) => mi >= 0 && mi < Collides.Length && Collides[mi];
        static Quaternion SafeLook(Vector3 v) => v.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(v) : Quaternion.identity;

        void Awake()
        {
            if (gameRoot != null) gameRoot.SetActive(false);
            RunState.Reset();   // nothing from the last run (first sighting, music, blackout timers, stats...)
            seedTyped = NextSeed.HasValue;
            if (!seedTyped) SeedText = null;
            CurrentSeed = NextSeed ?? new System.Random().Next(1, 1000000);
            NextSeed = null;
            if (ShowIntro) { var ta = Resources.Load<TextAsset>("Intro"); introText = ta != null ? ta.text.Trim() : null; }
            var cg = new GameObject("Loading camera");
            loadCam = cg.AddComponent<Camera>();
            cg.AddComponent<AudioListener>();
            loadCam.clearFlags = CameraClearFlags.SolidColor; loadCam.backgroundColor = Color.black; loadCam.cullingMask = 0;
            DevConsole.Register("seed", "Print the seed of this town", a => DevConsole.Print($"Seed {SeedLabel} ({Size}), built in {LastGenerationSeconds:0.0} s"));
            DevConsole.Register("packs [tp]", "List the cigarette packs on the ground; 'packs tp' takes you to the nearest", a =>
            {
                var pl = FindAnyObjectByType<PlayerController>();
                LoosePack best = null; float bd = float.MaxValue;
                foreach (var lp in LoosePack.All) { float dd = pl != null ? (lp.transform.position - pl.transform.position).magnitude : 0f; if (dd < bd) { bd = dd; best = lp; } }
                DevConsole.Print($"{LoosePack.All.Count} packs left{(best != null ? $", nearest {bd:0} m away ({best.count} cig)" : "")}");
                if (a.Length > 0 && a[0] == "tp" && best != null && pl != null)
                {
                    var cc = pl.GetComponent<CharacterController>(); if (cc != null) cc.enabled = false;
                    pl.transform.position = best.transform.position + best.transform.right * 1.2f + Vector3.up * 0.3f;
                    if (cc != null) cc.enabled = true;
                }
            });
            CrimsonStag.RegisterCommands();
            DevConsole.Register("regen [seed|random] [small|medium|big|giant|gargantuan]", "Build a new town (random or given seed, optional size)", a =>
            {
                NextSeed = a.Length > 0 && int.TryParse(a[0], out int s) ? s : (int?)null;
                SeedText = null;
                if (a.Length > 0 && NextSeed == null && a[0] != "random" && a[0] != "-" && System.Enum.TryParse<MapSize>(a[0], true, out var s0)) Size = s0;
                if (a.Length > 1 && System.Enum.TryParse<MapSize>(a[1], true, out var sz)) Size = sz;
                DevConsole.Close();
                Time.timeScale = 1f;
                var sc = SceneManager.GetActiveScene();
#if UNITY_EDITOR
                UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(sc.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
                SceneManager.LoadScene(sc.buildIndex);
#endif
            });
        }

        IEnumerator Start()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            SeedWarning = null;
            CityStreamer streamer = null;
            CityData d = null; CityMesher.CityCtx c = null; float tAttempt = 0f, tGen = 0f, tNav = 0f, tReady = 0f; int verts = 0, blocked = 0; string walkNote = "";
            for (int attempt = 0; ; attempt++)
            {
            tAttempt = (float)sw.Elapsed.TotalSeconds;
            Debug.Log($"[City] Seed {CurrentSeed} ({Size})");
            var prof = profile != null ? Instantiate(profile) : ScriptableObject.CreateInstance<CityImportProfile>();
            prof.seed = CurrentSeed;
            var prm = prof.ToBuildParams();
            int seed = CurrentSeed; var size = Size;
            d = null; c = null; System.Exception err = null; bool streaming = false;
            LoadProgress = 0.02f;
            yield return null;   // show the loading screen first
            CityMesher.PreloadStreetNames();   // Resources only load on the main thread; the plan below runs on a worker
            var task = Task.Run(() =>
            {
                try
                {
                    var plan = CitySeedPlan.Make(seed, (int)size);
                    LoadProgress = 0.15f;
                    d = CitySeedPlan.Analyse(plan);
                    LoadProgress = 0.3f;
                    if (d.start.x >= 0) prm.avoidPoint = (d.start - new Vector2(d.crop.xMin, d.crop.yMin)) * d.mpp;
                    // the town-wide data only; the geometry is streamed in regions around the player (CityStreamer).
                    // Traced maps with a raster river can't be cut into regions: those are built whole as before.
                    c = CityMesher.Plan(d, prm);
                    streaming = CityMesher.CanStream(c);
                    if (!streaming) c = CityMesher.Generate(d, prm);
                }
                catch (System.Exception e) { err = e; }
            });
            while (!task.IsCompleted) { if (LoadProgress < 0.38f && LoadProgress >= 0.3f) LoadProgress = Mathf.Min(0.38f, LoadProgress + Time.unscaledDeltaTime * 0.02f); yield return null; }
            LoadProgress = 0.4f;
            if (err != null) { Debug.LogException(err); status = "Could not build the city (see log). Seed " + seed; yield break; }
            foreach (var l in d.log) Debug.Log("[City] " + l);
            tGen = (float)sw.Elapsed.TotalSeconds;

            var root = new GameObject($"City (seed {seed})").transform;
            PrepareGroundMats();
            bool valid; string why;
            if (streaming)
            {
                // a town that fails the plan checks (start/office) is rerolled before anything is built
                valid = CityMesher.Validate(c, out why);
                if (!valid && !seedTyped && attempt < 6)
                {
                    Debug.LogWarning($"[City] Seed {seed} rejected, trying another: {why}");
                    Destroy(root.gameObject);
                    CurrentSeed = new System.Random(seed * 7 + attempt + System.Environment.TickCount).Next(1, 1000000);
                    yield return null;
                    continue;
                }
                status = "Building the streets";
                yield return null;
                streamer = gameObject.AddComponent<CityStreamer>();
                streamer.Init(c, this, root, NavSettings());
                streamer.target = player;
                BuildObjects(c, d, root, prof, streamer);
                Graffiti.Prewarm();   // every piece's texture now, not the first time one comes into view mid-game
                if (prm.vienna && cityMats != null && cityMats.Length > (int)CM.Water) root.gameObject.AddComponent<WaterFlow>().water = cityMats[(int)CM.Water];
                LastGenerationSeconds = (float)sw.Elapsed.TotalSeconds;
                // everything the camera can see from the start (86 m far clip + a margin), then the NavMesh around it
                var startW = c.W(d.start.x >= 0 ? d.start : new Vector2(d.crop.center.x, d.crop.center.y));
                float tb = (float)sw.Elapsed.TotalSeconds;
                yield return streamer.InitialLoad(startW, 150f, p => { LoadProgress = 0.4f + 0.6f * p; status = p < 0.85f ? "Building the streets" : "Finding the way"; });
                tNav = streamer.LastNavSeconds;
                verts = (int)streamer.LoadedVertices;
                // compile every shader variant now, under the loading screen: on OpenGL a variant is otherwise compiled the
                // first time something new is drawn (new lamps, signs, the car...), a 100-400 ms freeze in the middle of play
                if (!shadersWarm)
                {
                    shadersWarm = true; status = "Finding the way";
                    var ws = System.Diagnostics.Stopwatch.StartNew();
                    Shader.WarmupAllShaders();
                    Debug.Log($"[City] shader warm-up {ws.ElapsedMilliseconds} ms");
                }
                tReady = (float)sw.Elapsed.TotalSeconds;
                // bridges and park gates inside the loaded area must be walkable (the rest is built later, on the way)
                blocked = WalkCheck(c, out walkNote, streamer.NavRect);
                Debug.Log($"[City] Streaming: {streamer.LoadedRegions} regions around the start in {tReady - tb:0.0} s (NavMesh {tNav:0.0} s), "
                    + $"{verts / 1000}k vertices; seams: {streamer.TJunctionsLeft} T-junctions left, street holes {streamer.StreetHoles}/{streamer.StreetSamples}");
            }
            else
            {
                status = "Building the streets";
                yield return null;
                var chunkRoot = new GameObject("Chunks").transform; chunkRoot.SetParent(root, false);
                verts = 0;
                foreach (var r in WriteChunks(c.chunks, chunkRoot, "")) { verts += r; if (sw.ElapsedMilliseconds % 4 == 0) yield return null; }
                var propRoot = new GameObject("Street Props (hidden on low quality)").transform; propRoot.SetParent(root, false);
                propRoot.gameObject.AddComponent<QualityDetail>();
                foreach (var r in WriteChunks(c.props, propRoot, "props_")) verts += r;
                if (prm.vienna && cityMats != null && cityMats.Length > (int)CM.Water) root.gameObject.AddComponent<WaterFlow>().water = cityMats[(int)CM.Water];
                yield return null;

                status = "Lighting the lamps";
                yield return null;
                BuildObjects(c, d, root, prof, null);
                StaticBatchingUtility.Combine(chunkRoot.gameObject);
                LastGenerationSeconds = (float)sw.Elapsed.TotalSeconds;

                // checks: start/office sane, every bridge and park gate walkable (NavMesh baked now, not after the key press)
                status = "Finding the way";
                yield return null;
                Physics.SyncTransforms();
                float tb = (float)sw.Elapsed.TotalSeconds;
                if (baker != null) baker.Bake();
                tNav = (float)sw.Elapsed.TotalSeconds - tb;
                tReady = (float)sw.Elapsed.TotalSeconds;
                valid = CityMesher.Validate(c, out why);
                blocked = WalkCheck(c, out walkNote);
            }
            if (valid && blocked == 0) break;
            string fail = valid ? walkNote : why;
            if (seedTyped || attempt >= 6)
            {
                Debug.LogWarning($"[City] Seed {seed} failed the checks, playing it anyway: {fail}");
                if (seedTyped) SeedWarning = $"Seed {seed} makes a flawed town ({(valid ? blocked + " blocked crossings" : why)}). Playing it anyway.";
                break;
            }
            Debug.LogWarning($"[City] Seed {seed} rejected, trying another: {fail}");
            status = "Generating the city";
            Destroy(root.gameObject);
            if (streamer != null) { Destroy(streamer); streamer = null; }
            if (encounterObj != null) Destroy(encounterObj);
            CurrentSeed = new System.Random(seed * 7 + attempt + System.Environment.TickCount).Next(1, 1000000);
            yield return null;
            }

            if (ShowIntro)
            {
                status = "Press any key to begin";
                waitKey = true;
                yield return null;
                while (!AnyKey()) yield return null;
                waitKey = false;
                ShowIntro = false;
            }
            status = "Starting";
            yield return null;
            // streamed town: the streamer owns the NavMesh (the baker would bake the whole scene when it wakes up)
            if (streamer != null && baker != null) { DestroyImmediate(baker); baker = null; }
            if (phoneMap != null) phoneMap.Prepare();   // street graph + building buckets under the loading screen, not in the first frames of play
            gameRoot.SetActive(true);   // NavMesh bake, player, stalker, HUD
            if (PlayerController.Instance != null) { var pc = PlayerController.Instance; pc.Teleport(pc.transform.position, pc.transform.rotation); }   // safe start spot: never half inside a wall
            LampVisuals.AttachAll();                         // lamps were made after the scene loaded
            GameQuality.Apply(GameQuality.Current, false);   // PS1 camera, snow and lamp count exist only now
            GameStats.Reset();   // again: startTime = now, after the town was built
            Difficulty.Apply();
            var session = gameObject.AddComponent<GameSession>();
            session.player = player; session.stalker = stalker;
            gameObject.AddComponent<RareEvents>();
            gameObject.AddComponent<CarEvent>();
            gameObject.AddComponent<Blackout>();
            LastCity = c;
            if (blocked > 0) Debug.LogWarning("[City] Walk check: " + walkNote); else Debug.Log("[City] Walk check: " + walkNote);
            float total = tReady;
            LoadProgress = 1f;
            Debug.Log($"[City] Seed {CurrentSeed} ({Size}): generated in {tGen - tAttempt:0.0} s, built in {LastGenerationSeconds - tGen:0.0} s, NavMesh {tNav:0.0} s, ready after {total:0.0} s (incl. rerolls). "
                + $"{c.blocks.Count} blocks, {c.buildings} buildings, {c.lamps.Count} lamps, {d.bridges.Count} bridges, {verts / 1000}k vertices, size {c.size.x:0} x {c.size.y:0} m.");
            LastGenerationSeconds = total;
            loading = false;
            if (loadCam != null) Destroy(loadCam.gameObject);
        }

        IEnumerable<int> WriteChunks(ChunkSet set, Transform root, string prefix)
        {
            var groups = new Dictionary<(int, int), Transform>();
            foreach (var kv in set.chunks)
            {
                var (cx, cz, mi) = kv.Key;
                var md = kv.Value;
                if (md.t.Count == 0) continue;
                if (!groups.TryGetValue((cx, cz), out var grp))
                {
                    grp = new GameObject($"{prefix}Chunk {cx},{cz}").transform; grp.SetParent(root, false);
                    groups[(cx, cz)] = grp;
                }
                var mesh = new Mesh { name = $"{cx},{cz} {(CM)mi}" };
                if (md.v.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(md.v); mesh.SetNormals(md.n); mesh.SetUVs(0, md.uv); mesh.SetTriangles(md.t, 0);
                mesh.RecalculateBounds();
                var go = new GameObject(prefix + ((CM)mi).ToString());   // "props_..." = street furniture (lamp pools ignore it)
                go.transform.SetParent(grp, false);
                go.isStatic = true;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = cityMats != null && mi < cityMats.Length ? cityMats[mi] : null;
                r.shadowCastingMode = ShadowCastingMode.Off;
                if (DoesCollide(mi)) go.AddComponent<MeshCollider>().sharedMesh = mesh;
                yield return md.v.Count;
            }
        }

        /// streamer != null: the town streams; lamps, labels, signs and kiosk lights come with their region, and the
        /// spawn points (all made here) are switched on by the streamer once their region is loaded and on the NavMesh.
        void BuildObjects(CityMesher.CityCtx c, CityData d, Transform root, CityImportProfile prof, CityStreamer streamer)
        {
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
                if (streamer != null) streamer.RegisterSpawn(p);
            }
            var lampRoot = Group("Street Lamps", root);
            if (streamer == null) foreach (var l in c.lamps) Lamp(lampRoot, l.pos, l.yaw);
            var packRoot = Group("Cigarette packs", root);
            for (int i = 0; i < c.packs.Count; i++)
                LoosePack.Create(new Vector3(c.packs[i].pos.x, CityMesher.Slab + 0.01f, c.packs[i].pos.y), c.packs[i].yaw, c.packs[i].count, i, packRoot);
            for (int i = 0; i < c.benchPacks.Count; i++)   // one on a bench in every U court
                LoosePack.Create(c.benchPacks[i].pos, c.benchPacks[i].yaw, c.benchPacks[i].count, c.packs.Count + i, packRoot, true);
            var drinkRoot = Group("Crimson Stag cans", root);
            foreach (var dk in c.drinks) CrimsonStag.Create(dk.pos, dk.yaw, drinkRoot);   // in 40% of the stalker alleys
            foreach (var m in c.machines)
                CigaretteMachine.Create(new Vector3(m.pos.x, CityMesher.Slab, m.pos.y), SafeLook(new Vector3(m.outward.x, 0f, m.outward.y)), root);

            var labelRoot = Group("Signs and labels", root);
            if (streamer == null)
            {
                foreach (var lb in c.labels) Label(labelRoot, lb.text, lb.pos, lb.yaw, lb.lineHeight);
                foreach (var sg in c.signs) MakeSign(labelRoot, sg.pos, sg.yaw, sg.text);
                foreach (var li in c.lights) MakeKioskLight(labelRoot, li.pos, li.intensity, li.range);
                foreach (var gf in c.graffiti) Graffiti.Create(labelRoot, gf.pos, gf.yaw, gf.pick);
            }

            // invisible walls: town wall (you never leave), river edges (you never enter the water), map edge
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
            float vw = Mathf.Max(1f, prof.viaductWidth);
            foreach (var ws in c.wallSegs)
            {
                float wl = (ws.b - ws.a).magnitude; if (wl < 0.05f) continue;
                var wd = (ws.b - ws.a) / wl;
                int pieces = Mathf.Max(1, Mathf.CeilToInt(wl / 20f));
                for (int q = 0; q < pieces; q++)
                    Barrier(ws.a + wd * (wl * q / pieces - 0.5f), ws.a + wd * (wl * (q + 1) / pieces + 0.5f), vw, -10f, 40f);
            }
#if UNITY_EDITOR
            // check: a player-sized capsule pushed across the viaduct every 2 m must always hit something (whole town built only)
            if (streamer == null)
            {
                Physics.SyncTransforms();
                int tests = 0, leaks = 0;
                foreach (var ws in c.wallSegs)
                {
                    float wl = (ws.b - ws.a).magnitude; if (wl < 0.05f) continue;
                    var wd = (ws.b - ws.a) / wl; var wn = new Vector2(wd.y, -wd.x);
                    for (float t = 0f; t <= wl; t += 2f)
                        foreach (float side in new[] { 1f, -1f })
                        {
                            var from = ws.a + wd * t + wn * side * (vw * 0.5f + 3f);
                            Vector3 f3 = new Vector3(from.x, 0.5f, from.y), dir = new Vector3(-wn.x * side, 0f, -wn.y * side);
                            tests++;
                            if (!Physics.CapsuleCast(f3, f3 + Vector3.up, 0.35f, dir, vw + 6f, ~0, QueryTriggerInteraction.Ignore)) leaks++;
                        }
                }
                if (leaks > 0) Debug.LogError($"[City] Town wall check: {leaks} of {tests} capsule tests got through the wall.");
                else Debug.Log($"[City] Town wall check: 0 of {tests} capsule tests got through the wall.");
            }
#endif
            Vector2 size = c.size;
            Barrier(new Vector2(-1f, -1f), new Vector2(size.x + 1f, -1f), 2f, -10f, 40f);
            Barrier(new Vector2(size.x + 1f, -1f), new Vector2(size.x + 1f, size.y + 1f), 2f, -10f, 40f);
            Barrier(new Vector2(size.x + 1f, size.y + 1f), new Vector2(-1f, size.y + 1f), 2f, -10f, 40f);
            Barrier(new Vector2(-1f, size.y + 1f), new Vector2(-1f, -1f), 2f, -10f, 40f);

            // player, checkpoint, safe door, first encounter
            var startW = c.W(d.start.x >= 0 ? d.start : new Vector2(d.crop.center.x, d.crop.center.y));
            var destW = c.W(d.destination.x >= 0 ? d.destination : d.start);
            var safe = SafeDoor(c, root, destW);
            Vector2 look = destW - startW;
            float yaw = look.sqrMagnitude > 1f ? Mathf.Atan2(look.x, look.y) * Mathf.Rad2Deg : 0f;
            if (player != null) player.SetPositionAndRotation(new Vector3(startW.x, 0.3f, startW.y), Quaternion.Euler(0f, yaw, 0f));
            if (checkpoint != null) checkpoint.SetPositionAndRotation(new Vector3(startW.x, 0.3f, startW.y), Quaternion.Euler(0f, yaw, 0f));
            if (stalker != null) stalker.transform.position = new Vector3(destW.x, 0.15f, destW.y) + new Vector3(0f, 0f, 3f);
            if (baker != null) baker.bounds = new Bounds(new Vector3(size.x / 2f, 8f, size.y / 2f), new Vector3(size.x + 4f, 30f, size.y + 4f));
            if (c.hasEncounter && gameRoot != null)
            {
                var enc = encounterObj = new GameObject("First Encounter");
                enc.transform.SetParent(gameRoot.transform, false);   // starts together with the player
                enc.transform.SetPositionAndRotation(new Vector3(c.encounterPos.x, CityMesher.Slab, c.encounterPos.y),
                    SafeLook(new Vector3(c.encounterFacing.x, 0f, c.encounterFacing.y)));
                enc.AddComponent<ScriptedEncounter>().stalker = stalker;
                Debug.Log($"[City] First encounter at {c.encounterPos} ({c.encounterNote})");
            }
            else Debug.LogWarning($"[City] No first encounter placed: {c.encounterNote}");
            if (streamer == null) Debug.Log("[City] " + c.seamReport);
            { int off = 0; foreach (var l in c.lamps) if (!CityMesher.OnSlab(c, new Vector2(l.pos.x, l.pos.z))) off++;
              if (off > 0) Debug.LogWarning($"[City] {off} lamp posts are not on a sidewalk."); }
            if (!string.IsNullOrEmpty(c.normalReport)) Debug.LogWarning("[City] Inward-facing triangles per material: " + c.normalReport);

            // phone map: streets reachable from the start (no water except bridges, not inside buildings, inside the town) + park paths
            var map = player != null ? player.GetComponentInChildren<PhoneMap>(true) : null;
            phoneMap = map;
            if (map != null)
            {
                var streets = new List<Vector4>();
                var comp = d.roads.Components(out _);
                int startComp = -1; float sbest = float.MaxValue;
                for (int i = 0; i < d.roads.nodes.Count; i++)
                {
                    float q = (d.roads.nodes[i] - d.start).sqrMagnitude;
                    if (q < sbest) { sbest = q; startComp = comp[i]; }
                }
                var names = new List<string>();
                var maybe = new List<Vector4>();   // cut by the water / building-line test: the phone keeps them if the NavMesh says they're walkable
                for (int ei = 0; ei < d.roads.edges.Count; ei++)
                {
                    var e = d.roads.edges[ei];
                    string nm = c.streetNames != null && c.streetNames.TryGetValue(ei, out var sn) ? sn : "";
                    if (startComp >= 0 && comp[e.a] != startComp) continue;
                    for (int i = 1; i < e.pts.Count; i++)
                    {
                        Vector2 a = c.W(e.pts[i - 1]), b = c.W(e.pts[i]), mid = (a + b) * 0.5f;
                        if (!CityMesher.InTown(c, mid, -3f)) continue;
                        if ((!e.bridge && d.At(c.Px(mid)) == CityClass.Water) || CityMesher.InsideBuildingLine(c, mid)) { maybe.Add(new Vector4(a.x, a.y, b.x, b.y)); continue; }
                        streets.Add(new Vector4(a.x, a.y, b.x, b.y)); names.Add(e.bridge ? "Bridge" : nm);
                    }
                }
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
                    streets.Add(new Vector4(bq.x, bq.y, sg.z, sg.w)); names.Add(names[bi]);
                    streets.Add(new Vector4(bq.x, bq.y, pp.a.x, pp.a.y)); names.Add("Park");
                    streets.Add(new Vector4(pp.a.x, pp.a.y, pp.b.x, pp.b.y)); names.Add("Park");
                }
                map.player = player;
                map.streets = streets.ToArray();
                map.buildings = c.footprints.ToArray();   // the real building outlines (no more made-up block pattern)
                map.streetNames = names.ToArray();
                map.maybeStreets = maybe.ToArray();
                map.destination = safe;
            }
        }

        /// Every bridge and every park gate must be walkable: a NavMesh path from street to street across each,
        /// and nothing solid across the way at knee height. Returns how many are blocked.
        /// only: check just the crossings with both ends inside this area (streamed town: the part with a NavMesh).
        public static int WalkCheck(CityCtx c, out string note, Rect? only = null)
        {
            int bad = 0, n = 0; var sb = new System.Text.StringBuilder();
            var path = new UnityEngine.AI.NavMeshPath();
            bool Walk(Vector2 a, Vector2 b, string what)
            {
                if (only.HasValue && (!only.Value.Contains(a) || !only.Value.Contains(b))) return true;
                n++;
                Vector3 A = new Vector3(a.x, 0.3f, a.y), B = new Vector3(b.x, 0.3f, b.y);
                bool ok = UnityEngine.AI.NavMesh.SamplePosition(A, out var ha, 2f, ~0) && UnityEngine.AI.NavMesh.SamplePosition(B, out var hb, 2f, ~0)
                    && UnityEngine.AI.NavMesh.CalculatePath(ha.position, hb.position, ~0, path) && path.status == UnityEngine.AI.NavMeshPathStatus.PathComplete
                    && PathLength(path) < (b - a).magnitude * 1.6f + 6f;
                string hit = "";
                var dir = B - A; 
                if (Physics.SphereCast(A + Vector3.up * 0.4f, 0.3f, dir.normalized, out var rh, dir.magnitude, ~0, QueryTriggerInteraction.Ignore)) hit = rh.collider.name;
                if (!ok || hit != "") { if (!ok) bad++; sb.Append($" {what} at {(a + b) * 0.5f:F0}{(ok ? "" : " NO PATH")}{(hit != "" ? " hits " + hit : "")};"); }
                return ok;
            }
            foreach (var bs in c.bridgeSegs)
            {
                var d = (bs.b - bs.a).normalized;
                Walk(bs.a - d * 5f, bs.b + d * 5f, "bridge");
            }
            foreach (var pp in c.parkPaths)
            {
                var d = (pp.a - pp.b).normalized;
                Walk(pp.a + d * 4f, pp.b, "park gate");
            }
            note = $"{n - bad} of {n} bridges / park gates walkable." + sb;
            return bad;
        }

        static float PathLength(UnityEngine.AI.NavMeshPath p) { float l = 0f; for (int i = 1; i < p.corners.Length; i++) l += (p.corners[i] - p.corners[i - 1]).magnitude; return l; }

        /// A green-lit SAFE door on the facade nearest to the destination; returns the phone's route target.
        Transform SafeDoor(CityMesher.CityCtx c, Transform root, Vector2 dest)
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
            float yaw = Mathf.Atan2(-outw.x, -outw.y) * Mathf.Rad2Deg;
            var rot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 P(Vector2 p, float y) => new Vector3(p.x, y, p.y);
            // the office entrance: a real door set into the facade (frame, lintel, step, door leaf, handle), an
            // "OFFICE" plate and a lamp above it. [E] on the door starts the win sequence.
            Vector2 side = new Vector2(outw.y, -outw.x);
            var frameMat = metal != null ? metal : safeDoor;
            if (found)
            {
                float y0 = CityMesher.Slab;
                Vector2 c0 = best + outw * 0.04f;
                Box("Door frame left", g, P(c0 - side * 0.68f, y0 + 1.2f), new Vector3(0.14f, 2.4f, 0.22f), frameMat).transform.rotation = rot;
                Box("Door frame right", g, P(c0 + side * 0.68f, y0 + 1.2f), new Vector3(0.14f, 2.4f, 0.22f), frameMat).transform.rotation = rot;
                Box("Door lintel", g, P(c0, y0 + 2.47f), new Vector3(1.5f, 0.16f, 0.24f), frameMat).transform.rotation = rot;
                Box("Door step", g, P(best + outw * 0.25f, y0 + 0.06f), new Vector3(1.6f, 0.12f, 0.5f), frameMat).transform.rotation = rot;
                var leaf = Box("Office door", g, P(best + outw * 0.02f, y0 + 1.16f), new Vector3(1.2f, 2.3f, 0.08f), safeDoor);
                leaf.transform.rotation = rot;
                leaf.AddComponent<OfficeDoor>();
                Box("Door handle", g, P(best + outw * 0.09f + side * 0.45f, y0 + 1.05f), new Vector3(0.14f, 0.03f, 0.05f), frameMat, false).transform.rotation = rot;
                Box("Door window", g, P(best + outw * 0.065f, y0 + 1.75f), new Vector3(0.5f, 0.5f, 0.02f), lampHead != null ? lampHead : safeDoor, false).transform.rotation = rot;
                // plate + lamp
                Box("Office plate", g, P(best + outw * 0.06f + side * 1.15f, y0 + 1.75f), new Vector3(0.6f, 0.2f, 0.03f), signBoard, false).transform.rotation = rot;
                Label(g, "OFFICE", P(best + outw * 0.085f + side * 1.15f, y0 + 1.75f), yaw, 0.12f);
                Box("Door lamp", g, P(best + outw * 0.25f, y0 + 2.75f), new Vector3(0.35f, 0.12f, 0.3f), lampHead, false).transform.rotation = rot;
            }
            PointLight(g, "Door light", P(best + outw * 1f, 2.9f), new Color(1f, 0.85f, 0.6f), 3f, 6f);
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

        // ------------------------------------------------------------------ small builders (same as the editor scene builder)

        static Transform Group(string name, Transform parent)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            return go.transform;
        }

        static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Material mat, bool collider = true, bool local = false)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            if (local) go.transform.localPosition = pos; else go.transform.position = pos;
            go.transform.localScale = size;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.Off;
            if (!collider) Destroy(go.GetComponent<Collider>());
            return go;
        }

        static readonly Color Sodium = new Color(1f, 0.6f, 0.25f);

        Transform Lamp(Transform parent, Vector3 basePos, float yaw)
        {
            var g = Group("Sodium Lamp", parent);
            g.SetPositionAndRotation(basePos, Quaternion.Euler(0f, yaw, 0f));
            var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.name = "Pole";
            pole.transform.SetParent(g, false);
            pole.transform.localPosition = new Vector3(0f, 2.75f, 0f);
            pole.transform.localScale = new Vector3(0.14f, 2.75f, 0.14f);
            pole.GetComponent<MeshRenderer>().sharedMaterial = metal;
            pole.layer = 2;   // Ignore Raycast: thin poles never hide the stalker
            Box("Arm", g, new Vector3(0f, 5.45f, 0.6f), new Vector3(0.08f, 0.08f, 1.2f), metal, false, true);
            Box("Head", g, new Vector3(0f, 5.35f, 1.15f), new Vector3(0.35f, 0.15f, 0.6f), lampHead, false, true);
            var lightGO = new GameObject("Light");
            lightGO.transform.SetParent(g, false);
            lightGO.transform.localPosition = new Vector3(0f, 5.1f, 1.15f);
            var l = lightGO.AddComponent<Light>();
            l.type = LightType.Point; l.color = Sodium; l.range = 12f; l.intensity = 24f; l.shadows = LightShadows.None;
            var zone = new GameObject("Light Zone");
            zone.transform.SetParent(g, false);
            zone.transform.localPosition = new Vector3(0f, 1f, 1.15f);
            var sc = zone.AddComponent<SphereCollider>();
            sc.isTrigger = true; sc.radius = 3.5f;
            zone.AddComponent<LightZone>().ratePerSecond = 1.5f;
            return g;
        }

        // ---- used by CityStreamer for the objects of a region
        public Material MaterialFor(int mi) => cityMats != null && mi < cityMats.Length ? cityMats[mi] : null;
        public void MakeLamp(Transform parent, Vector3 basePos, float yaw, bool visuals)
        {
            var g = Lamp(parent, basePos, yaw);
            if (visuals) g.gameObject.AddComponent<LampVisuals>().lampLight = g.GetComponentInChildren<Light>(true);
        }
        public void MakeLabel(Transform parent, string text, Vector3 pos, float yaw, float lineHeight) => Label(parent, text, pos, yaw, lineHeight);
        public void MakeSign(Transform parent, Vector3 pos, float yaw, string text)
        {
            var sgo = Group($"Street sign {text}", parent);
            sgo.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            Box("Plate", sgo, new Vector3(0f, 0f, 0.02f), new Vector3(Mathf.Max(1.2f, text.Length * 0.11f), 0.3f, 0.03f), signBoard, false, true);
            Label(sgo, text, pos + sgo.forward * -0.01f, yaw, 0.16f);
        }
        public void MakeKioskLight(Transform parent, Vector3 pos, float intensity, float range) => PointLight(parent, "Kiosk light", pos, new Color(1f, 0.85f, 0.6f), intensity, range);

        /// The agent settings of the scene's NavMeshRuntimeBaker (the streamer builds its NavMesh with them).
        UnityEngine.AI.NavMeshBuildSettings NavSettings()
        {
            var st = UnityEngine.AI.NavMesh.GetSettingsByID(0);
            st.agentRadius = baker != null ? baker.agentRadius : 0.35f;
            st.agentHeight = baker != null ? baker.agentHeight : 1.9f;
            st.agentSlope = baker != null ? baker.maxSlope : 40f;
            st.agentClimb = baker != null ? baker.stepHeight : 0.35f;
            // 0.2 m voxels instead of the default radius/3 (~0.12 m): about a third of the work per rebuild. The finer
            // default stalled the main thread ~200 ms every time the streamed NavMesh moved with you.
            st.overrideVoxelSize = true; st.voxelSize = 0.2f;
            return st;
        }

        static void PointLight(Transform parent, string name, Vector3 pos, Color col, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point; l.color = col; l.intensity = intensity; l.range = range; l.shadows = LightShadows.None;
        }

        static void Label(Transform parent, string text, Vector3 pos, float viewerYaw, float lineHeight)
        {
            var go = new GameObject($"Label '{text}'");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, viewerYaw, 0f));
            var wl = go.AddComponent<WorldLabel>();
            wl.Set(text, lineHeight);
        }

        static bool AnyKey()
        {
            var k = UnityEngine.InputSystem.Keyboard.current; var m = UnityEngine.InputSystem.Mouse.current; var g = UnityEngine.InputSystem.Gamepad.current;
            return (k != null && k.anyKey.wasPressedThisFrame) || (m != null && m.leftButton.wasPressedThisFrame) || (g != null && g.buttonSouth.wasPressedThisFrame);
        }

        // ------------------------------------------------------------------ loading screen

        void OnGUI()
        {
            if (!loading) return;
            if (black == null) { black = new Texture2D(1, 1); black.SetPixel(0, 0, Color.black); black.Apply(); }
            GUI.depth = -1000;
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), black);
            if (style == null)
                style = new GUIStyle { font = GameAssets.GameFont, fontSize = Mathf.Max(16, Screen.height / 30), alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(0.8f, 0.8f, 0.8f) } };
            if (!string.IsNullOrEmpty(introText))
            {
                float u = MenuGUI.U, w = Mathf.Min(Screen.width - 64f * u, 900f * u);
                GUI.Label(new Rect((Screen.width - w) * 0.5f, 90f * u, w, Screen.height - 220f * u), introText, MenuGUI.Text);
                string st = waitKey ? status : status + new string('.', (int)(Time.unscaledTime * 2f) % 4);
                GUI.Label(new Rect(0, Screen.height - 110f * u, Screen.width, 40f * u), st, MenuGUI.Small);
                if (SeedWarning != null) GUI.Label(new Rect(0, Screen.height - 74f * u, Screen.width, 30f * u), SeedWarning, MenuGUI.Small);
                return;
            }
            LoadingScreen.Draw(status, LoadProgress, waitKey, $"Seed {SeedLabel}", SeedWarning);
        }
    }
}

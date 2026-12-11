using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DontSayHello.EditorTools.City;
using static DontSayHello.EditorTools.City.CityMesher;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;

namespace DontSayHello
{
    /// Streams the generated town around the player: the town is cut into regions of 2 x 2 chunks (128 m). Regions within
    /// Load Radius are built on worker threads (CityMesher.BuildRegion, crack-free against their neighbours), uploaded on the
    /// main thread a few meshes per frame (colliders cooked off the main thread), and dropped again beyond Unload Radius.
    /// Lamps, labels, street signs and kiosk lights come and go with their region; spawn points are town-wide but only
    /// active while their region is loaded and covered by the NavMesh, which is rebuilt around the player
    /// (NavMeshBuilder.UpdateNavMeshDataAsync) whenever new regions arrive or the player has moved Nav Recenter metres.
    public class CityStreamer : MonoBehaviour
    {
        public const int RegionChunks = 2;
        public static float RegionSize => RegionChunks * ChunkSize;

        [Tooltip("Regions closer than this (m, to the nearest point of the region) are built.")]
        public float loadRadius = 200f;
        [Tooltip("Regions further than this are unloaded.")]
        public float unloadRadius = 300f;
        [Tooltip("Half size of the NavMesh area around the player (m).")]
        public float navHalf = 190f;
        [Tooltip("The NavMesh is rebuilt when the player is this far from its centre (m).")]
        public float navRecenter = 60f;
        [Tooltip("Main-thread time per frame for uploading meshes (ms).")]
        public float uploadBudgetMs = 3f;
        /// The upload budget while playing (ms per frame); hold and the loading screen raise it for a while and always come back to this.
        public float playBudgetMs = 3f;

        public static CityStreamer Instance { get; private set; }
        public Transform target;
        public int LoadedRegions { get; private set; }
        public long LoadedVertices { get; private set; }
        public int TJunctionsLeft { get; private set; }
        public int StreetHoles { get; private set; }
        public int StreetSamples { get; private set; }
        public float LastNavSeconds { get; private set; }
        public bool NavReady => navDone;

        enum State { Queued, Building, Built, Uploading, Loaded }

        class Region
        {
            public Vector2Int key;
            public RectInt chunks;
            public Rect rect;
            public State state;
            public volatile bool cancelled;
            public CityCtx result;
            public GameObject root;
            public readonly List<Mesh> meshes = new List<Mesh>();
            public readonly List<(MeshFilter mf, Mesh mesh)> colliders = new List<(MeshFilter, Mesh)>();
            public IEnumerator<bool> upload;
            public Task cook;
            public long verts;
            public int navStamp = -1;      // nav build that saw this region loaded
            public readonly List<StalkerSpawnPoint> spawns = new List<StalkerSpawnPoint>();
        }

        CityCtx plan;
        CityRuntime rt;
        Transform cityRoot;
        int nrx, nrz;
        readonly Dictionary<Vector2Int, Region> regions = new Dictionary<Vector2Int, Region>();
        readonly Dictionary<Vector2Int, List<(StalkerSpawnPoint p, Vector2 at)>> spawnsByRegion = new Dictionary<Vector2Int, List<(StalkerSpawnPoint, Vector2)>>();
        readonly HashSet<Vector2Int> spawnRegionsOn = new HashSet<Vector2Int>();   // regions with at least one spawn point switched on
        readonly List<Vector2Int> spawnScratch = new List<Vector2Int>();
        readonly List<Region> uploadQueue = new List<Region>();

        // workers
        readonly List<Region> pending = new List<Region>();
        readonly Queue<Region> finished = new Queue<Region>();
        readonly object gate = new object();
        Thread[] workers;
        volatile bool stopping;
        Vector2 focus;   // read by the workers (nearest job first)

        // NavMesh
        NavMeshData navData;
        NavMeshDataInstance navInstance;
        NavMeshBuildSettings navSettings;
        AsyncOperation navOp;
        int navStamp, navStampRunning = -1;
        Rect navRect, navRectRunning;
        Vector2 navCentre = new Vector2(1e9f, 1e9f);
        bool navDirty, navDone;
        float navStarted;
        readonly List<NavMeshBuildSource> sources = new List<NavMeshBuildSource>();
        readonly List<NavMeshBuildMarkup> noMarkups = new List<NavMeshBuildMarkup>();

        float nextScan;

        // ------------------------------------------------------------------ hold: build somewhere else first (blackout teleports)
        bool holding; Vector2 holdAt; float holdRadius;
        /// Build everything within `radius` of `at` (and the NavMesh around it) while the player is still elsewhere:
        /// those regions are not unloaded, the workers and the NavMesh go there first. Uploads run fast (the screen is black).
        public void Hold(Vector2 at, float radius)
        {
            holding = true; holdAt = at; holdRadius = radius;
            uploadBudgetMs = Mathf.Max(playBudgetMs, 25f);
            focus = at;
            foreach (var key in KeysWithin(at, radius)) Request(key);
            if (navOp == null) navDirty = true;
        }
        public void ReleaseHold() { if (!holding) return; holding = false; uploadBudgetMs = playBudgetMs; }   // never a raised budget left behind (a hold started during the loading screen kept 40 ms after it)
        /// Every region within `radius` of `at` is on screen-ready (meshes + colliders) and a finished NavMesh covers it.
        public bool IsReady(Vector2 at, float radius)
        {
            foreach (var key in KeysWithin(at, radius))
            {
                if (!regions.TryGetValue(key, out var r) || r.state != State.Loaded) return false;
                if (r.navStamp < 0 || navOp != null && r.navStamp == navStampRunning) return false;   // NavMesh not built over it yet
            }
            if (navOp != null || !navDone) return false;
            var inner = new Rect(navRect.xMin + 30f, navRect.yMin + 30f, navRect.width - 60f, navRect.height - 60f);
            return inner.Contains(at);
        }
        /// Static helper for headless checks: the region keys a radius touches.
        public int RegionsWithin(Vector2 at, float radius) { int n = 0; foreach (var _ in KeysWithin(at, radius)) n++; return n; }

        static byte[] gcBallast;
        public void Init(CityCtx plan, CityRuntime rt, Transform cityRoot, NavMeshBuildSettings settings)
        {
            Instance = this;
            this.plan = plan; this.rt = rt; this.cityRoot = cityRoot;
            // every letter any sign of this town will need, in the font atlas now (loading screen): a letter first needed
            // mid-game rebuilds the atlas and makes every label in the town regenerate its text in one frame
            var chars = new HashSet<char>();
            foreach (var lb in plan.labels) foreach (char ch in lb.text) chars.Add(ch);
            foreach (var sg in plan.signs) foreach (char ch in sg.text) chars.Add(ch);
            var all = new System.Text.StringBuilder(chars.Count); foreach (char ch in chars) all.Append(ch);
            GameAssets.GameFont.RequestCharactersInTexture(all.ToString(), 48);
            navSettings = settings;
            nrx = Mathf.CeilToInt(plan.size.x / RegionSize); nrz = Mathf.CeilToInt(plan.size.y / RegionSize);
            navData = new NavMeshData(0);
            navInstance = NavMesh.AddNavMeshData(navData);
            // GC ballast: the region builders allocate a lot of short-lived data, and with a ~40 MB heap the (stop-the-world)
            // collector ran dozens of times a second right after a blackout jump: 300-500 ms frozen frames. The collector runs
            // when the bytes allocated since the last run reach a fraction of the heap size, so a big pointer-free array (never
            // scanned, never touched) makes it run far less often without making a single run any slower.
            if (gcBallast == null) gcBallast = new byte[256 * 1024 * 1024];
            int n = Mathf.Clamp(System.Environment.ProcessorCount - 2, 1, 6);
            workers = new Thread[n];
            for (int i = 0; i < n; i++)
            {
                workers[i] = new Thread(Work) { IsBackground = true, Name = "City region builder " + i, Priority = System.Threading.ThreadPriority.BelowNormal };
                workers[i].Start();
            }
        }

        /// Spawn points are made town-wide by CityRuntime; the streamer switches them on with their region.
        public void RegisterSpawn(StalkerSpawnPoint p)
        {
            p.active = false;
            var at = new Vector2(p.transform.position.x, p.transform.position.z);   // spawn points never move
            var k = KeyOf(at);
            if (!spawnsByRegion.TryGetValue(k, out var l)) spawnsByRegion[k] = l = new List<(StalkerSpawnPoint, Vector2)>();
            l.Add((p, at));
        }

        public static Vector2Int KeyOf(Vector2 w) => new Vector2Int(Mathf.FloorToInt(w.x / RegionSize), Mathf.FloorToInt(w.y / RegionSize));

        /// Builds everything within `radius` of `at`, then the NavMesh around it. progress: 0..1.
        bool initialLoading;
        public IEnumerator InitialLoad(Vector2 at, float radius, System.Action<float> progress)
        {
            focus = at;
            uploadBudgetMs = 40f; initialLoading = true;   // loading screen: upload as fast as possible
            var want = new List<Region>();
            foreach (var key in KeysWithin(at, radius)) want.Add(Request(key));
            while (true)
            {
                Pump(at);
                int done = 0; foreach (var r in want) if (r.state == State.Loaded) done++;
                progress?.Invoke(0.85f * done / Mathf.Max(1, want.Count));
                if (done == want.Count) break;
                yield return null;
            }
            // NavMesh over the loaded area (synchronously awaited here)
            StartNav(at);
            while (navOp != null && !navOp.isDone) { progress?.Invoke(0.85f + 0.15f * navOp.progress); yield return null; }
            FinishNav();
            progress?.Invoke(1f);
            uploadBudgetMs = holding ? Mathf.Max(playBudgetMs, 25f) : playBudgetMs; initialLoading = false;
        }

        /// The area the NavMesh covers now (world x/z).
        public Rect NavRect => navRect;

        // dropped regions are destroyed a little per frame (one big Destroy of every old region right after a blackout
        // teleport stalled a visible frame for 200-500 ms)
        readonly Queue<Region> destroyQueue = new Queue<Region>();
        [Tooltip("Main-thread time per frame for destroying unloaded regions (ms).")]
        public float destroyBudgetMs = 1.5f;
        readonly System.Diagnostics.Stopwatch frameSw = new System.Diagnostics.Stopwatch();

        void Update()
        {
            if (plan == null) return;
            frameSw.Restart(); double tScan = 0, tDestroy = 0, tPump = 0, tNav = 0;
            if (!holding && !initialLoading && uploadBudgetMs != playBudgetMs) { Debug.Log($"[CityStreamer] upload budget was {uploadBudgetMs:0} ms while playing: back to {playBudgetMs:0}"); uploadBudgetMs = playBudgetMs; }
            // a blackout builds the next place fast only while the screen is black: during a flash you see the game,
            // and 25 ms of uploads there were 30-45 ms frames (Player.log)
            if (holding) uploadBudgetMs = Blackout.ScreenBlack ? Mathf.Max(playBudgetMs, 25f) : Mathf.Max(playBudgetMs, 6f);
            Vector2 p = target != null ? new Vector2(target.position.x, target.position.z) : focus;
            focus = holding ? holdAt : p;   // workers: the held spot first
            if (Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 0.3f;
                foreach (var key in KeysWithin(p, loadRadius)) if (!regions.ContainsKey(key)) Request(key);
                var drop = new List<Region>();
                foreach (var r in regions.Values) if (DistToRect(p, r.rect) > unloadRadius && !(holding && DistToRect(holdAt, r.rect) <= holdRadius + 40f)) drop.Add(r);
                foreach (var r in drop) Unload(r);
            }
            tScan = frameSw.Elapsed.TotalMilliseconds;
            for (int i = zombies.Count - 1; i >= 0; i--)
                if (zombies[i].cook.IsCompleted) { destroyQueue.Enqueue(zombies[i]); zombies.RemoveAt(i); }
            // at least one region per frame; more while the screen is black (holding)
            double dBudget = holding ? Mathf.Max(destroyBudgetMs, 6f) : destroyBudgetMs;
            double d0 = frameSw.Elapsed.TotalMilliseconds;
            while (destroyQueue.Count > 0) { DestroyRegion(destroyQueue.Dequeue()); if (frameSw.Elapsed.TotalMilliseconds - d0 >= dBudget) break; }
            tDestroy = frameSw.Elapsed.TotalMilliseconds - d0;
            Vector2 navAt = holding ? holdAt : p;
            if (holding && navOp == null && !navDirty)   // a held region arrived after the last build: build again over it
                foreach (var key in KeysWithin(holdAt, holdRadius)) if (regions.TryGetValue(key, out var hr) && hr.state == State.Loaded && hr.navStamp < 0) { navDirty = true; break; }
            double p0 = frameSw.Elapsed.TotalMilliseconds;
            Pump(navAt);
            tPump = frameSw.Elapsed.TotalMilliseconds - p0;
            // NavMesh: rebuild when new regions arrived inside its area, or when the player walked away from its centre
            double n0 = frameSw.Elapsed.TotalMilliseconds;
            if (navOp == null && (navDirty || (navAt - navCentre).magnitude > navRecenter)) StartNav(navAt);
            if (navOp != null && navOp.isDone) FinishNav();
            tNav = frameSw.Elapsed.TotalMilliseconds - n0;
            double total = frameSw.Elapsed.TotalMilliseconds;
            if (total > 20.0) Debug.Log($"[CityStreamer] slow frame {total:0} ms: scan/unload {tScan:0.0}, destroy {tDestroy:0.0} ({destroyQueue.Count} queued), upload {tPump:0.0} (budget {uploadBudgetMs:0}), navmesh {tNav:0.0}{(holding ? ", holding" : "")}");
        }

        IEnumerable<Vector2Int> KeysWithin(Vector2 p, float radius)
        {
            var list = new List<(float, Vector2Int)>();
            int x0 = Mathf.Max(0, Mathf.FloorToInt((p.x - radius) / RegionSize)), x1 = Mathf.Min(nrx - 1, Mathf.FloorToInt((p.x + radius) / RegionSize));
            int z0 = Mathf.Max(0, Mathf.FloorToInt((p.y - radius) / RegionSize)), z1 = Mathf.Min(nrz - 1, Mathf.FloorToInt((p.y + radius) / RegionSize));
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float d = DistToRect(p, RectOf(new Vector2Int(x, z)));
                    if (d <= radius) list.Add((d, new Vector2Int(x, z)));
                }
            list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            foreach (var e in list) yield return e.Item2;
        }

        static Rect RectOf(Vector2Int k) => new Rect(k.x * RegionSize, k.y * RegionSize, RegionSize, RegionSize);
        static float DistToRect(Vector2 p, Rect r)
        {
            float dx = Mathf.Max(r.xMin - p.x, 0f, p.x - r.xMax), dz = Mathf.Max(r.yMin - p.y, 0f, p.y - r.yMax);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        Region Request(Vector2Int key)
        {
            if (regions.TryGetValue(key, out var have)) return have;
            var r = new Region { key = key, chunks = new RectInt(key.x * RegionChunks, key.y * RegionChunks, RegionChunks, RegionChunks), rect = RectOf(key), state = State.Queued };
            regions[key] = r;
            lock (gate) { pending.Add(r); Monitor.Pulse(gate); }
            return r;
        }

        // ------------------------------------------------------------------ worker threads

        void Work()
        {
            while (!stopping)
            {
                Region job = null;
                lock (gate)
                {
                    while (!stopping && pending.Count == 0) Monitor.Wait(gate, 500);
                    if (stopping) return;
                    float best = float.MaxValue; int bi = -1;
                    var f = focus;
                    for (int i = 0; i < pending.Count; i++)
                    {
                        float d = DistToRect(f, pending[i].rect);
                        if (d < best) { best = d; bi = i; }
                    }
                    if (bi < 0) continue;
                    job = pending[bi]; pending.RemoveAt(bi);
                    job.state = State.Building;
                }
                if (job.cancelled) continue;
                CityCtx res = null;
                try { res = BuildRegion(plan, job.chunks); }
                catch (System.Exception e) { Debug.LogException(e); }
                job.result = res;
                lock (gate) finished.Enqueue(job);
            }
        }

        // ------------------------------------------------------------------ main thread: upload

        void Pump(Vector2 p)
        {
            lock (gate)
                while (finished.Count > 0)
                {
                    var r = finished.Dequeue();
                    if (r.cancelled || r.result == null) continue;
                    r.state = State.Built;
                    uploadQueue.Add(r);
                }
            // nearest first
            uploadQueue.Sort((a, b) => DistToRect(p, a.rect).CompareTo(DistToRect(p, b.rect)));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < uploadQueue.Count && sw.Elapsed.TotalMilliseconds < uploadBudgetMs;)
            {
                var r = uploadQueue[i];
                if (r.cancelled) { uploadQueue.RemoveAt(i); continue; }
                if (r.upload == null) { r.state = State.Uploading; r.upload = Upload(r).GetEnumerator(); }
                bool more = true;
                while (sw.Elapsed.TotalMilliseconds < uploadBudgetMs && (more = r.upload.MoveNext()) && r.upload.Current) { }
                if (!more) { r.upload = null; uploadQueue.RemoveAt(i); continue; }
                if (!r.upload.Current) i++;   // waiting (collider cooking): look at the next region
            }
        }

        /// Upload steps; yields true = did work (continue if there's time), false = waiting for a background task.
        IEnumerable<bool> Upload(Region r)
        {
            var c = r.result;
            r.root = new GameObject($"Region {r.key.x},{r.key.y}");
            r.root.transform.SetParent(cityRoot, false);
            var chunkRoot = r.root.transform;
            var propRoot = new GameObject("Street Props (hidden on low quality)").transform; propRoot.SetParent(r.root.transform, false);
            propRoot.gameObject.AddComponent<QualityDetail>();
            long verts = 0;
            foreach (var (set, parent, prefix) in new[] { (c.chunks, chunkRoot, ""), (c.props, propRoot, "props_") })
                foreach (var kv in set.chunks)
                {
                    var md = kv.Value;
                    if (md.t.Count == 0) continue;
                    var (cx, cz, mi) = kv.Key;
                    var mesh = new Mesh { name = $"{cx},{cz} {(CM)mi}" };
                    if (md.v.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                    mesh.SetVertices(md.v); mesh.SetNormals(md.n); mesh.SetUVs(0, md.uv); mesh.SetTriangles(md.t, 0);
                    mesh.RecalculateBounds();
                    var go = new GameObject(prefix + ((CM)mi).ToString());   // "props_..." = street furniture (lamp pools ignore it)
                    go.transform.SetParent(parent, false);
                    go.isStatic = true;
                    var mf = go.AddComponent<MeshFilter>(); mf.sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = rt.MaterialFor(mi);
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    r.meshes.Add(mesh);
                    if (CityRuntime.DoesCollide(mi)) r.colliders.Add((mf, mesh));
                    verts += md.v.Count;
                    yield return true;
                }
            // cook the colliders off the main thread, then attach them (cheap once cooked)
            var ids = new List<EntityId>(); foreach (var (mf, mesh) in r.colliders) ids.Add(mesh.GetEntityId());
            r.cook = Task.Run(() => { foreach (var id in ids) Physics.BakeMesh(id, false); });
            while (!r.cook.IsCompleted) yield return false;
            foreach (var (mf, mesh) in r.colliders) { if (mf != null) mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh; yield return true; }   // one per step: the upload budget slices them
            // lamps, labels, signs, kiosk lights of this region
            var objs = new GameObject("Lamps and signs").transform; objs.SetParent(r.root.transform, false);
            bool In(Vector3 p) => p.x >= r.rect.xMin && p.x < r.rect.xMax && p.z >= r.rect.yMin && p.z < r.rect.yMax;
            // one object per step (the upload budget slices them): a region has dozens of lamps and plates
            foreach (var l in plan.lamps) if (In(l.pos)) { rt.MakeLamp(objs, l.pos, l.yaw, true); yield return true; }
            foreach (var lb in plan.labels) if (In(lb.pos)) { rt.MakeLabel(objs, lb.text, lb.pos, lb.yaw, lb.lineHeight); yield return true; }
            foreach (var sg in plan.signs) if (In(sg.pos)) { rt.MakeSign(objs, sg.pos, sg.yaw, sg.text); yield return true; }
            foreach (var li in plan.lights) if (In(li.pos)) { rt.MakeKioskLight(objs, li.pos, li.intensity, li.range); yield return true; }
            foreach (var gf in plan.graffiti) if (In(gf.pos)) { Graffiti.Create(objs, gf.pos, gf.yaw, gf.pick); yield return true; }
            Physics.SyncTransforms();
            LoadedVertices += verts; r.verts = verts;
            LoadedRegions++;
            TJunctionsLeft += c.tjLeft; StreetHoles += c.streetHoles; StreetSamples += c.streetSamples;
            if (c.streetHoles > 0 || c.tjLeft > 20) Debug.Log($"[City] Region {r.key}: {c.seamReport}");
            if (!string.IsNullOrEmpty(c.normalReport)) Debug.LogWarning($"[City] Region {r.key}: inward-facing triangles {c.normalReport}");
            foreach (var kv in c.chunks.chunks) MeshData.Return(kv.Value);   // copied into Meshes: back to the pool for the next region
            foreach (var kv in c.props.chunks) MeshData.Return(kv.Value);
            r.result = null;   // the meshes are on the GPU side now
            r.state = State.Loaded;
            if (navRect.width > 0f && navRect.Overlaps(r.rect)) navDirty = true; else if (navRect.width <= 0f) navDirty = true;
            yield return true;
        }

        readonly List<Region> zombies = new List<Region>();   // unloaded while their colliders were still cooking

        void Unload(Region r)
        {
            r.cancelled = true;
            regions.Remove(r.key);
            lock (gate) pending.Remove(r);
            uploadQueue.Remove(r);
            if (spawnsByRegion.TryGetValue(r.key, out var sp)) foreach (var (p, _) in sp) if (p != null) p.active = false;
            if (r.state == State.Loaded) { LoadedRegions--; LoadedVertices -= r.verts; }
            if (r.cook != null && !r.cook.IsCompleted) zombies.Add(r); else destroyQueue.Enqueue(r);
        }

        void DestroyRegion(Region r)
        {
            if (r.root != null) Destroy(r.root);
            foreach (var m in r.meshes) if (m != null) Destroy(m);
            r.meshes.Clear();
            r.result = null; r.upload = null;
        }

        // ------------------------------------------------------------------ NavMesh

        void StartNav(Vector2 centre)
        {
            navDirty = false;
            navCentre = centre;
            navRectRunning = new Rect(centre.x - navHalf, centre.y - navHalf, navHalf * 2f, navHalf * 2f);
            var b = new Bounds(new Vector3(centre.x, 8f, centre.y), new Vector3(navHalf * 2f, 30f, navHalf * 2f));
            NavMeshBuilder.CollectSources(b, ~0, NavMeshCollectGeometry.PhysicsColliders, 0, noMarkups, sources);
            // like NavMeshRuntimeBaker: no triggers (lamp light zones, safe zone...), not the player
            var player = PlayerController.Instance != null ? PlayerController.Instance.transform : null;
            sources.RemoveAll(s =>
            {
                var col = s.component as Collider;
                return col == null ? false : col.isTrigger || (player != null && col.transform.IsChildOf(player));
            });
            navStampRunning = ++navStamp;
            foreach (var r in regions.Values) if (r.state == State.Loaded && r.navStamp < 0) r.navStamp = navStampRunning;
            navStarted = Time.realtimeSinceStartup;
            navOp = NavMeshBuilder.UpdateNavMeshDataAsync(navData, navSettings, sources, b);
        }

        void FinishNav()
        {
            navOp = null;
            navRect = navRectRunning;
            navDone = true;
            LastNavSeconds = Time.realtimeSinceStartup - navStarted;
            var inner = new Rect(navRect.xMin + 8f, navRect.yMin + 8f, navRect.width - 16f, navRect.height - 16f);
            // spawn points: on only in loaded regions the finished build had seen, and inside its area. Only the regions
            // under the new NavMesh and the ones that had points on before are looked at: going through every spawn point
            // of a Gargantuan town took 15 ms on every NavMesh rebuild (every few seconds while walking).
            spawnScratch.Clear(); spawnScratch.AddRange(spawnRegionsOn); spawnRegionsOn.Clear();
            foreach (var k in spawnScratch) SetSpawns(k, inner);
            int x0 = Mathf.FloorToInt(navRect.xMin / RegionSize), x1 = Mathf.FloorToInt(navRect.xMax / RegionSize);
            int z0 = Mathf.FloorToInt(navRect.yMin / RegionSize), z1 = Mathf.FloorToInt(navRect.yMax / RegionSize);
            for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) SetSpawns(new Vector2Int(x, z), inner);
        }

        void SetSpawns(Vector2Int key, Rect inner)
        {
            if (!spawnsByRegion.TryGetValue(key, out var list)) return;
            regions.TryGetValue(key, out var r);
            bool regionOk = r != null && r.state == State.Loaded && r.navStamp >= 0 && r.navStamp <= navStampRunning;
            bool any = false;
            foreach (var (p, at) in list)
            {
                if (p == null) continue;
                bool on = regionOk && inner.Contains(at);
                p.active = on; any |= on;
            }
            if (any) spawnRegionsOn.Add(key);
        }

        void OnDestroy()
        {
            stopping = true;
            lock (gate) Monitor.PulseAll(gate);
            if (navInstance.valid) NavMesh.RemoveNavMeshData(navInstance);
            foreach (var r in regions.Values) foreach (var m in r.meshes) if (m != null) Destroy(m);
            while (destroyQueue.Count > 0) DestroyRegion(destroyQueue.Dequeue());
            foreach (var r in zombies) foreach (var m in r.meshes) if (m != null) Destroy(m);
            if (Instance == this) Instance = null;
        }
    }
}

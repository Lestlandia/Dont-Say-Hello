using System.Collections.Generic;
using System.Threading.Tasks;
using DontSayHello.EditorTools;
using DontSayHello.EditorTools.City;
using UnityEngine;
using UnityEngine.Rendering;
using CM = DontSayHello.EditorTools.City.CityMesher.CM;

namespace DontSayHello
{
    /// The main menu's backdrop: one fixed street of one fixed town (seed Seed), always the same, seen from a camera at
    /// eye height that slowly sways left and right. Only what that camera can ever see is built: the triangles inside
    /// the swept view, up to where the fog hides everything, facing the camera. No colliders (except the ground under
    /// the lamp pools), no NavMesh, no streaming, no stalker, no events: snow, fog and the lamps.
    /// Built on a worker thread the first time (about half a second, under the warning / a black screen), then kept
    /// for the rest of the launch, so coming back to the menu is instant. Added by MainMenu.
    public class MenuBackdrop : MonoBehaviour
    {
        public const int Seed = 10;
        /// Sway: degrees each way, seconds for one full left-right-left cycle.
        public static float SwayDegrees = 8f, SwayPeriod = 20f;
        public const float EyeHeight = 1.65f;
        public const float FieldOfView = 62f;       // as the player camera
        const float MaxAspect = 2.4f;               // the cut covers windows up to 21:9
        const float PitchDegrees = 1.5f;            // a little below the horizon
        /// Thinner fog than in the game (12 m / 0.03): the near street reads clearly, the far end still fades out.
        public static float FogStart = 20f, FogDensity = 0.022f;

        /// True once the street is on screen (the menu draws black until then).
        public static bool Ready { get; private set; }

        class Piece { public int mi; public Vector3[] v, n; public Vector2[] uv; public int[] t; }
        class Vignette
        {
            public Vector3 eye; public float yaw;
            public readonly List<Piece> pieces = new List<Piece>();
            public readonly List<(Vector3 pos, float yaw)> lamps = new List<(Vector3, float)>();
            public readonly List<(Vector3 pos, float yaw, string text)> signs = new List<(Vector3, float, string)>();
            public readonly List<(Vector3 pos, float yaw, string text, float lh)> labels = new List<(Vector3, float, string, float)>();
            public readonly List<(Vector3 pos, float intensity, float range)> lights = new List<(Vector3, float, float)>();
            public string note;
        }
        static Vignette cache;
        static Task<Vignette> job;

        Camera cam;
        Transform root;
        readonly List<Object> owned = new List<Object>();
        bool built;
        float swayT0;

        void Awake()
        {
            Ready = false;
            var go = new GameObject("Menu camera") { tag = "MainCamera" };
            go.transform.SetParent(transform, false);
            cam = go.AddComponent<Camera>();
            cam.fieldOfView = FieldOfView; cam.nearClipPlane = 0.1f;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
            go.AddComponent<AudioListener>();
            var ps1 = go.AddComponent<PS1Camera>();
            ps1.fogStart = FogStart; ps1.fogDensity = FogDensity;
        }

        void Start()
        {
            var ps1 = PS1Camera.Instance;
            // the far edge: where the fog is complete at the normal density (Low quality's denser fog sees less)
            float far = ps1 != null ? ps1.fogStart + Mathf.Sqrt(-Mathf.Log(0.01f)) / Mathf.Max(1e-4f, ps1.fogDensity) + 2f : 90f;
            if (cache == null && job == null)
            {
                var prof = ScriptableObject.CreateInstance<CityImportProfile>();
                prof.seed = Seed;
                var prm = prof.ToBuildParams();
                Destroy(prof);
                CityMesher.PreloadStreetNames();   // Resources load on the main thread only
                float halfH = Mathf.Atan(Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad) * MaxAspect) * Mathf.Rad2Deg;
                float half = halfH + SwayDegrees + 4f;
                job = Task.Run(() => Make(prm, far, half));
            }
        }

        void Update()
        {
            if (!built)
            {
                if (cache == null && job != null && job.IsCompleted)
                {
                    if (job.IsFaulted) { Debug.LogException(job.Exception); job = null; enabled = false; return; }
                    cache = job.Result; job = null;
                }
                if (cache == null) return;
                Build(cache);
                built = true; Ready = true; swayT0 = Time.unscaledTime;
            }
            float t = Time.unscaledTime - swayT0;
            float yaw = cache.yaw + SwayDegrees * Mathf.Sin(t * 2f * Mathf.PI / Mathf.Max(1f, SwayPeriod));
            cam.transform.SetPositionAndRotation(cache.eye, Quaternion.Euler(PitchDegrees, yaw, 0f));
        }

        void OnDestroy()
        {
            Ready = false;
            foreach (var o in owned) if (o != null) Destroy(o);
        }

        // ------------------------------------------------------------------ main thread: meshes and objects

        void Build(Vignette vg)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            root = new GameObject("Menu street").transform;
            root.SetParent(transform, false);
            var ga = GameAssets.Get();
            Material[] mats = ga != null && ga.cityMats != null && ga.cityMats.Length > 0 ? CityRuntime.StreetMats(ga.cityMats) : new Material[0];
            for (int i = 0; i < mats.Length; i++) if (ga != null && mats[i] != null && mats[i] != ga.cityMats[i]) owned.Add(mats[i]);
            int verts = 0;
            foreach (var p in vg.pieces)
            {
                var mesh = new Mesh { name = "Menu " + (CM)p.mi };
                if (p.v.Length > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.vertices = p.v; mesh.normals = p.n; mesh.uv = p.uv; mesh.triangles = p.t;
                mesh.RecalculateBounds();
                owned.Add(mesh);
                var go = new GameObject(((CM)p.mi).ToString());
                go.transform.SetParent(root, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = p.mi < mats.Length ? mats[p.mi] : null;
                r.shadowCastingMode = ShadowCastingMode.Off;
                // the lamps put their light pool on the ground they find below them (a ray): only the ground collides
                if (p.mi == (int)CM.Asphalt || p.mi == (int)CM.Sidewalk || p.mi == (int)CM.Curb || p.mi == (int)CM.Ground)
                    go.AddComponent<MeshCollider>().sharedMesh = mesh;
                verts += p.v.Length;
            }
            foreach (var l in vg.lamps) Lamp(l.pos, l.yaw, ga);
            foreach (var s in vg.signs) Sign(s.pos, s.yaw, s.text, ga);
            foreach (var lb in vg.labels) Label(root, lb.text, lb.pos, lb.yaw, lb.lh);
            foreach (var li in vg.lights)
            {
                var lg = new GameObject("Kiosk light"); lg.transform.SetParent(root, false); lg.transform.position = li.pos;
                var l = lg.AddComponent<Light>(); l.type = LightType.Point; l.color = new Color(1f, 0.85f, 0.6f); l.intensity = li.intensity; l.range = li.range; l.shadows = LightShadows.None;
            }

            // snow over the street in front of the camera (the sway sweeps the whole box)
            var anchor = new GameObject("Snow anchor").transform;
            anchor.SetParent(root, false);
            var fwd = Quaternion.Euler(0f, vg.yaw, 0f) * Vector3.forward;
            anchor.position = vg.eye + fwd * 14f - Vector3.up * EyeHeight;
            var snowGO = new GameObject("Snow");
            snowGO.transform.SetParent(root, false);
            var snow = snowGO.AddComponent<SnowFollower>();
            snow.target = anchor; snow.area = new Vector3(36f, 1f, 32f);
            if (ga != null && ga.snowMaterial != null) snow.material = ga.snowMaterial;

            GameQuality.Apply(GameQuality.Current, false);   // PS1 resolution, fog and snow density as in the game
            Debug.Log($"[Menu] backdrop: seed {Seed}, {vg.note}, {verts / 1000f:0.0}k vertices, {vg.lamps.Count} lamps, built in {sw.ElapsedMilliseconds} ms");
        }

        static readonly Color Sodium = new Color(1f, 0.6f, 0.25f);

        void Lamp(Vector3 basePos, float yaw, GameAssets ga)
        {
            var g = new GameObject("Sodium Lamp").transform;
            g.SetParent(root, false);
            g.SetPositionAndRotation(basePos, Quaternion.Euler(0f, yaw, 0f));
            Material metal = ga != null ? ga.lampMetal : null, head = ga != null ? ga.lampHead : null;
            Part(PrimitiveType.Cylinder, g, new Vector3(0f, 2.75f, 0f), new Vector3(0.14f, 2.75f, 0.14f), metal);
            Part(PrimitiveType.Cube, g, new Vector3(0f, 5.45f, 0.6f), new Vector3(0.08f, 0.08f, 1.2f), metal);
            Part(PrimitiveType.Cube, g, new Vector3(0f, 5.35f, 1.15f), new Vector3(0.35f, 0.15f, 0.6f), head);
            var lg = new GameObject("Light");
            lg.transform.SetParent(g, false);
            lg.transform.localPosition = new Vector3(0f, 5.1f, 1.15f);
            var l = lg.AddComponent<Light>();
            l.type = LightType.Point; l.color = Sodium; l.range = 12f; l.intensity = 24f; l.shadows = LightShadows.None;
            g.gameObject.AddComponent<LampVisuals>().lampLight = l;   // glow and light pool, steady (no flicker here)
        }

        void Sign(Vector3 pos, float yaw, string text, GameAssets ga)
        {
            var g = new GameObject($"Street sign {text}").transform;
            g.SetParent(root, false);
            g.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            Part(PrimitiveType.Cube, g, new Vector3(0f, 0f, 0.02f), new Vector3(Mathf.Max(1.2f, text.Length * 0.11f), 0.3f, 0.03f), ga != null ? ga.signBoard : null);
            Label(g, text, pos + g.forward * -0.01f, yaw, 0.16f);
        }

        static void Part(PrimitiveType type, Transform parent, Vector3 local, Vector3 scale, Material m)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local; go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            if (m != null) r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
        }

        static void Label(Transform parent, string text, Vector3 pos, float yaw, float lineHeight)
        {
            var go = new GameObject($"Label '{text}'");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            go.AddComponent<WorldLabel>().Set(text, lineHeight);
        }

        // ------------------------------------------------------------------ worker thread: the town plan, the view, the cut

        /// Test hook (editor probe): builds the vignette of a seed and describes it.
        public static string Probe(int seed, CityBuildParams prm, float far, float halfAngle)
        {
            var vg = Make(prm, far, halfAngle, seed);
            int v = 0; foreach (var p in vg.pieces) v += p.v.Length;
            return $"{vg.note}, {v} vertices, {vg.lamps.Count} lamps, {vg.signs.Count} signs, {vg.labels.Count} labels";
        }

        static Vignette Make(CityBuildParams prm, float far, float halfAngle, int seed = Seed)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var plan = CitySeedPlan.Make(seed, 0);
            var d = CitySeedPlan.Analyse(plan);
            var c = CityMesher.Plan(d, prm);
            long tPlan = sw.ElapsedMilliseconds;
            var vg = new Vignette();
            Vector2 eye = PickView(c, d, far, out float yaw, out string why);
            vg.eye = new Vector3(eye.x, EyeHeight + CityMesher.Slab * 0.5f, eye.y);
            vg.yaw = yaw;
            var wedge = Wedge(eye, yaw, halfAngle, far);

            // the 64 m chunks under the wedge
            Vector2 mn = wedge[0], mx = wedge[0];
            foreach (var q in wedge) { mn = Vector2.Min(mn, q); mx = Vector2.Max(mx, q); }
            int cx0 = Mathf.FloorToInt(mn.x / CityMesher.ChunkSize), cz0 = Mathf.FloorToInt(mn.y / CityMesher.ChunkSize);
            int cx1 = Mathf.FloorToInt(mx.x / CityMesher.ChunkSize), cz1 = Mathf.FloorToInt(mx.y / CityMesher.ChunkSize);
            var region = CityMesher.BuildRegion(c, new RectInt(cx0, cz0, cx1 - cx0 + 1, cz1 - cz0 + 1));
            long tRegion = sw.ElapsedMilliseconds;

            // keep only the triangles inside the wedge; big opaque surfaces also only when they face the camera
            var eye3 = vg.eye;
            var byMat = new Dictionary<int, (List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t)>();
            int kept = 0, total = 0;
            var tri = new Vector2[3];
            foreach (var set in new[] { region.chunks, region.props })
                foreach (var kv in set.chunks)
                {
                    int mi = kv.Key.Item3; var md = kv.Value;
                    bool cull = mi <= (int)CM.Door && mi != (int)CM.Water || mi == (int)CM.Brick || mi == (int)CM.Concrete || mi == (int)CM.ShopA || mi == (int)CM.ShopB || mi == (int)CM.Tower;
                    if (!byMat.TryGetValue(mi, out var o)) byMat[mi] = o = (new List<Vector3>(), new List<Vector3>(), new List<Vector2>(), new List<int>());
                    var remap = new Dictionary<int, int>();
                    for (int i = 0; i + 2 < md.t.Count; i += 3)
                    {
                        total++;
                        int a = md.t[i], b = md.t[i + 1], e = md.t[i + 2];
                        Vector3 pa = md.v[a], pb = md.v[b], pe = md.v[e];
                        tri[0] = new Vector2(pa.x, pa.z); tri[1] = new Vector2(pb.x, pb.z); tri[2] = new Vector2(pe.x, pe.z);
                        if (!Overlap(tri, wedge)) continue;
                        if (cull)
                        {
                            Vector3 nrm = md.n[a] + md.n[b] + md.n[e], ctr = (pa + pb + pe) / 3f;
                            if (Vector3.Dot(nrm, eye3 - ctr) < -0.05f) continue;
                        }
                        foreach (int idx in new[] { a, b, e })
                        {
                            if (!remap.TryGetValue(idx, out int ni)) { ni = o.v.Count; o.v.Add(md.v[idx]); o.n.Add(md.n[idx]); o.uv.Add(md.uv[idx]); remap[idx] = ni; }
                            o.t.Add(ni);
                        }
                        kept++;
                    }
                }
            foreach (var kv in byMat)
                if (kv.Value.t.Count > 0)
                    vg.pieces.Add(new Piece { mi = kv.Key, v = kv.Value.v.ToArray(), n = kv.Value.n.ToArray(), uv = kv.Value.uv.ToArray(), t = kv.Value.t.ToArray() });
            foreach (var set in new[] { region.chunks, region.props }) foreach (var kv in set.chunks) MeshData.Return(kv.Value);

            bool Near(Vector3 p, float r) => Overlap(new[] { new Vector2(p.x - r, p.z - r), new Vector2(p.x + r, p.z - r), new Vector2(p.x + r, p.z + r) }, wedge)
                                          || Overlap(new[] { new Vector2(p.x - r, p.z - r), new Vector2(p.x + r, p.z + r), new Vector2(p.x - r, p.z + r) }, wedge);
            foreach (var l in c.lamps) if (Near(l.pos, 12f)) vg.lamps.Add(l);
            foreach (var s in c.signs) if (Near(s.pos, 1f)) vg.signs.Add(s);
            foreach (var lb in c.labels) if (Near(lb.pos, 1f)) vg.labels.Add((lb.pos, lb.yaw, lb.text, lb.lineHeight));
            foreach (var li in c.lights) if (Near(li.pos, li.range)) vg.lights.Add(li);
            vg.note = $"view {why}, plan {tPlan} ms, region {tRegion - tPlan} ms, cut {sw.ElapsedMilliseconds - tRegion} ms, kept {kept}/{total} triangles";
            return vg;
        }

        /// The view: a spot on a street with the longest open run ahead (up to the fog), houses on both sides and lamps
        /// in sight. Same seed, same spot, every time.
        static Vector2 PickView(CityMesher.CityCtx c, CityData d, float far, out float bestYaw, out string why)
        {
            bool Road(Vector2 w) => d.At(c.Px(w)) == CityClass.Road;
            bool Bldg(Vector2 w) => d.At(c.Px(w)) == CityClass.Building;
            Vector2 best = c.size * 0.5f; bestYaw = 0f; float bestScore = -1f; why = "fallback";
            for (float y = 60f; y < c.size.y - 60f; y += 10f)
                for (float x = 60f; x < c.size.x - 60f; x += 10f)
                {
                    var w = new Vector2(x, y);
                    if (!Road(w) || !CityMesher.InTown(c, w, 30f)) continue;
                    for (int k = 0; k < 36; k++)
                    {
                        float yaw = k * 10f;
                        var dir = new Vector2(Mathf.Sin(yaw * Mathf.Deg2Rad), Mathf.Cos(yaw * Mathf.Deg2Rad));
                        var side = new Vector2(dir.y, -dir.x);
                        int run = 0;
                        while (run < far && Road(w + dir * (run + 1))) run++;
                        if (run < 55) continue;
                        int sides = 0;
                        for (int s = 6; s <= Mathf.Min(run, 66); s += 6)
                            foreach (float sg in new[] { -1f, 1f })
                                for (int o = 3; o <= 16; o++)
                                {
                                    var q = w + dir * s + side * (sg * o);
                                    if (Road(q)) continue;
                                    if (Bldg(q)) sides++;
                                    break;
                                }
                        int lamps = 0;
                        foreach (var l in c.lamps)
                        {
                            var to = new Vector2(l.pos.x, l.pos.z) - w;
                            float dist = to.magnitude;
                            if (dist > 8f && dist < 55f && Vector2.Angle(to, dir) < 35f) lamps++;
                        }
                        float score = Mathf.Min(run, far) + 3f * sides + 8f * Mathf.Min(lamps, 4);
                        if (score > bestScore) { bestScore = score; best = w; bestYaw = yaw; why = $"({x:0}, {y:0}) yaw {yaw:0}, open {run} m, {sides} house sides, {lamps} lamps ahead"; }
                    }
                }
            return best;
        }

        static Vector2[] Wedge(Vector2 eye, float yaw, float half, float far)
        {
            const int n = 10;
            var pts = new Vector2[n + 2];
            float step = 2f * half / n, r = far / Mathf.Cos(step * 0.5f * Mathf.Deg2Rad);
            // a little behind the eye so the near plane's corners are inside too
            var back = new Vector2(Mathf.Sin(yaw * Mathf.Deg2Rad), Mathf.Cos(yaw * Mathf.Deg2Rad));
            pts[0] = eye - back * 0.5f;
            for (int i = 0; i <= n; i++)
            {
                float a = (yaw - half + step * i) * Mathf.Deg2Rad;
                pts[i + 1] = eye + new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * r;
            }
            return pts;
        }

        /// Two convex polygons overlap (separating axis test, either winding).
        static bool Overlap(Vector2[] a, Vector2[] b) => !Separated(a, b) && !Separated(b, a);
        static bool Separated(Vector2[] a, Vector2[] b)
        {
            for (int i = 0; i < a.Length; i++)
            {
                var e = a[(i + 1) % a.Length] - a[i];
                var ax = new Vector2(-e.y, e.x);
                if (ax.sqrMagnitude < 1e-10f) continue;
                float amin = float.MaxValue, amax = float.MinValue, bmin = float.MaxValue, bmax = float.MinValue;
                foreach (var p in a) { float v = Vector2.Dot(p, ax); amin = Mathf.Min(amin, v); amax = Mathf.Max(amax, v); }
                foreach (var p in b) { float v = Vector2.Dot(p, ax); bmin = Mathf.Min(bmin, v); bmax = Mathf.Max(bmax, v); }
                if (amax < bmin || bmax < amin) return true;
            }
            return false;
        }
    }
}

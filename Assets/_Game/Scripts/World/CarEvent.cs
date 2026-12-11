using System.Collections.Generic;
using UnityEngine;
using DontSayHello.EditorTools.City;

namespace DontSayHello
{
    /// The car event (added to the generated town by CityRuntime). Stand in the middle of the street for long enough
    /// (Difficulty.CarRoadSeconds of the last 25 s on the asphalt; normal crossings stay far below) and a roll
    /// (Difficulty.CarChance) may send a car: it starts 50-90 m away by road in a side street, out of view, turns into
    /// your street and comes towards you. It honks while you stay on the road ahead; step onto the sidewalk and it
    /// passes. Stay in its path and it hits you (GameSession.DieByCar). 90 s cooldown after a car or a failed roll.
    /// Only after the first chase, never during an encounter, a blackout or at the office. Independent of the director.
    /// Console: "car" (meter and state), "spawn car" (force one).
    public class CarEvent : MonoBehaviour
    {
        public static CarEvent Instance { get; private set; }

        [Tooltip("Road time is counted over this many seconds.")]
        public float window = 25f;
        public float cooldown = 90f;
        [Tooltip("Spawn distance by road (metres).")]
        public float minRoad = 50f, maxRoad = 90f;
        [Tooltip("No car within this distance of the office door.")]
        public float officeAvoid = 40f;

        readonly RoadMeter meter = new RoadMeter();
        DriveGraph graph; Vector4[] graphFor;
        MovingCar car;
        float nextAllowed, retryUntil = -1f, retryAt;
        string last = "none yet";
        System.Random rng;
        OfficeDoor office; bool officeLooked;

        public bool PlayerOnRoad => meter.OnRoad;
        public float RoadSeconds => meter.Seconds(Time.time, window);
        public MovingCar Car => car;

        void Awake() { Instance = this; }
        void OnDestroy() { if (Instance == this) Instance = null; }

        void Start()
        {
            rng = new System.Random(CityRuntime.CurrentSeed * 97 + 13);
            DevConsole.Register("car", "Car event: road-time meter, state, last result", a => DevConsole.Print(Instance != null ? Instance.Status() : "No car event in this scene."));
        }

        public string Status()
        {
            string st = car != null ? car.StateLine() : retryUntil > 0f ? "rolled, looking for a corner" : Time.time < nextAllowed ? $"cooldown {nextAllowed - Time.time:0}s" : "idle";
            return $"Car: road {RoadSeconds:0.0}/{Difficulty.CarRoadSeconds:0} s of {window:0} s{(PlayerOnRoad ? " (on road)" : "")}  chance {Difficulty.CarChance:0%}  {st}  last: {last}";
        }

        /// The HUD debug line.
        public static string DebugLine => Instance != null ? Instance.Status() : "";

        void Update()
        {
            var pc = PlayerController.Instance;
            if (pc == null) return;
            meter.Sample(Time.time, RoadUnder(pc.transform.position));
            if (car != null) return;

            if (retryUntil > 0f)
            {
                if (!Allowed(pc, out string why2)) { retryUntil = -1f; nextAllowed = Time.time + 20f; last = "rolled, then " + why2; return; }
                if (Time.time < retryAt) return;
                retryAt = Time.time + 1f;
                if (TrySpawn(pc, out string res)) { retryUntil = -1f; nextAllowed = Time.time + cooldown; last = res; }
                else if (Time.time > retryUntil) { retryUntil = -1f; nextAllowed = Time.time + 20f; last = "rolled, no corner: " + res; HUD.Log("Car: no corner out of view (" + res + ")"); }
                return;
            }
            if (Time.time < nextAllowed || RoadSeconds < Difficulty.CarRoadSeconds) return;
            if (!Allowed(pc, out _)) return;
            float roll = (float)rng.NextDouble();
            if (roll >= Difficulty.CarChance)
            {
                nextAllowed = Time.time + cooldown; last = $"roll failed ({roll:0.00} >= {Difficulty.CarChance:0.00})";
                HUD.Log($"Car roll failed ({roll:0.00})");
                return;
            }
            HUD.Log($"Car roll ok ({roll:0.00})");
            retryUntil = Time.time + 8f; retryAt = 0f;
        }

        bool Allowed(PlayerController pc, out string why)
        {
            why = "";
            if (!RunState.EventsUnlocked) { why = "before the first chase"; return false; }
            var st = StalkerAI.Instance;
            if (st != null && st.Active) { why = "stalker out"; return false; }
            if (Blackout.Protected) { why = "blackout"; return false; }
            if (ScriptedEncounter.AnyActive || RareEvents.Busy) { why = "another event"; return false; }
            if (GameSession.Instance != null && !GameSession.Instance.CanPause) { why = "not playing"; return false; }
            if (OfficeDistance(pc.transform.position) < officeAvoid) { why = "at the office"; return false; }
            return true;
        }

        float OfficeDistance(Vector3 p)
        {
            if (!officeLooked) { officeLooked = true; office = FindAnyObjectByType<OfficeDoor>(); }
            if (office == null) return float.MaxValue;
            var d = office.transform.position - p; d.y = 0f; return d.magnitude;
        }

        /// Console: send a car now (ignores the meter, roll, cooldown and gates; still needs a valid corner).
        public string ForceSpawn()
        {
            var pc = PlayerController.Instance;
            if (pc == null) return "No player.";
            if (car != null) return "A car is already out: " + car.StateLine();
            if (TrySpawn(pc, out string res)) { nextAllowed = Time.time + cooldown; last = res + " (forced)"; return "Car: " + res; }
            return "No car: " + res;
        }

        bool TrySpawn(PlayerController pc, out string result)
        {
            var map = pc.GetComponentInChildren<PhoneMap>(true);
            if (map == null) map = FindAnyObjectByType<PhoneMap>();
            if (map == null || map.streets == null || map.streets.Length == 0) { result = "no street list"; return false; }
            if (graph == null || graphFor != map.streets) { graph = DriveGraph.Build(map.streets, map.streetNames); graphFor = map.streets; }
            Vector3 pp = pc.transform.position;
            var p2 = new Vector2(pp.x, pp.z);
            CarRoute route; string why;
            bool ok = CarPlanner.Plan(graph, p2, s => SpawnOk(s, pp, true), rng, minRoad, maxRoad, out route, out why);
            bool relaxed = false;
            if (!ok) { ok = CarPlanner.Plan(graph, p2, s => SpawnOk(s, pp, false), rng, minRoad, maxRoad, out route, out why); relaxed = ok; }
            if (!ok) { result = why; return false; }
            // the whole drive line must be clear of parked cars and props: try a few more routes before giving up
            float lane = PickLane(route, pp.y, out float round, out int fails, out string block);
            for (int tries = 0; fails > 0 && tries < 6; tries++)
            {
                if (!CarPlanner.Plan(graph, p2, s => SpawnOk(s, pp, !relaxed), rng, minRoad, maxRoad, out var r2, out _)) continue;
                float l2 = PickLane(r2, pp.y, out float rd2, out int f2, out string b2);
                if (f2 < fails) { route = r2; lane = l2; round = rd2; fails = f2; block = b2; }
            }
            if (fails > 0) { result = $"no lane clear of parked cars ({block})"; return false; }
            car = MovingCar.Create(route, lane, round, Difficulty.CarStreetKmh / 3.6f, rng);
            string exitTxt = route.exitArc >= 0f ? $"turns off {route.exitArc - route.playerArc:0} m past you ({route.exitAngle:0} deg)" : "no turn past you (leaves out of view)";
            result = $"spawned {route.playerArc:0} m away by road, turn {route.turnAngle:0} deg, {exitTxt}, lane {lane:0.0} m, corners {round:0} m (clear){(relaxed ? ", in frustum but hidden" : "")}";
            HUD.Log("Car " + result);
            return true;
        }

        /// Out of the camera's view and hidden behind something (strict), or just hidden (relaxed); on loaded asphalt,
        /// at least 25 m from you, not at the office.
        bool SpawnOk(Vector2 s, Vector3 player, bool strict)
        {
            if ((s - new Vector2(player.x, player.z)).magnitude < 25f) return false;
            if (OfficeDistance(new Vector3(s.x, player.y, s.y)) < officeAvoid) return false;
            if (!GroundAt(s, player.y, out float y, out string what) || what != "Asphalt") return false;
            var b = new Bounds(new Vector3(s.x, y + 0.8f, s.y), new Vector3(4.8f, 1.6f, 4.8f));
            var cam = Camera.main;
            if (cam == null) return true;
            bool inFrustum = GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(cam), b);
            if (!Hidden(cam.transform.position, b)) return false;
            return !strict || !inFrustum;
        }

        /// Every probe point of the box is blocked from the eye by something solid.
        public static bool Hidden(Vector3 eye, Bounds b)
        {
            var c = b.center; var e = b.extents;
            var pts = new[] { c, c + new Vector3(e.x, e.y, e.z), c + new Vector3(-e.x, e.y, -e.z), c + new Vector3(e.x, e.y, -e.z), c + new Vector3(-e.x, e.y, e.z),
                              c + new Vector3(0f, e.y + 0.4f, 0f) };
            foreach (var p in pts)
                if (!Physics.Linecast(eye, p, out var h, ~0, QueryTriggerInteraction.Ignore) || IsPlayer(h.collider)) return false;
            return true;
        }

        public static bool Visible(Camera cam, Bounds b) =>
            cam != null && GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(cam), b) && !Hidden(cam.transform.position, b);

        static bool IsPlayer(Collider c) => c != null && c.GetComponentInParent<PlayerController>() != null;

        /// The right-hand lane offset that keeps the car clear of parked cars, posts and the sidewalk on the stretch it
        /// drives (largest offset with the fewest blocked samples).
        /// The lane offset (m right of the street centre line) whose whole drive line is clear: no parked car, kiosk,
        /// lamp post or wall in the car's body box anywhere from the spawn to the end of the route, and all four wheels on
        /// asphalt. Samples every 0.5 m; ground that isn't loaded counts as blocked (can't be checked = not driven).
        /// bestFails = blocked samples on the best offset (0 = clear; anything else: don't spawn on this route).
        /// Corners are rounded as wide as the street allows (the car takes them at full speed): 9 m first, down to 3 m.
        public static readonly float[] Rounds = { 9f, 7f, 5f, 3f };
        public static float PickLane(CarRoute route, float yHint, out float round, out int bestFails, out string firstBlock)
        {
            float best = 0f; bestFails = int.MaxValue; firstBlock = ""; round = 3f;
            foreach (float rd in Rounds)
            {
                float l = PickLane(route, yHint, rd, out int f, out string b);
                if (f < bestFails) { best = l; bestFails = f; firstBlock = b; round = rd; }
                if (f == 0) break;
            }
            return best;
        }

        public static float PickLane(CarRoute route, float yHint, float round, out int bestFails, out string firstBlock)
        {
            float best = 0f; bestFails = int.MaxValue; firstBlock = "";
            foreach (float off in new[] { 1.5f, 1.2f, 0.9f, 0.6f, 0.3f, 0f, -0.3f })
            {
                var path = new CarPath(CarPlanner.Lane(route.pts, off, round));
                int fails = 0; string block = "";
                for (float s = 0f; s <= path.Length + 0.01f; s += 0.5f)   // 0.5 m: at a corner the body's ends swing out between samples
                {
                    string why = LaneBlocked(path, Mathf.Min(s, path.Length), yHint);
                    if (why == null) continue;
                    fails++; if (block == "") block = $"{why} at {s:0} m";
                    if (fails > 8) break;   // hopeless offset: next
                }
                if (fails < bestFails) { bestFails = fails; best = off; firstBlock = block; }
                if (fails == 0) break;
            }
            return best;
        }

        static readonly Collider[] laneHits = new Collider[16];
        /// null = the car's body fits here; otherwise what's in the way.
        public static string LaneBlocked(CarPath path, float s, float yHint)
        {
            var p = path.At(s); var d = path.Dir(s);
            if (!GroundAt(p, yHint, out float gy, out string what)) return "not loaded";
            if (what != "Asphalt") return "off the road (" + what + ")";
            var rot = Quaternion.LookRotation(new Vector3(d.x, 0f, d.y));
            // body box from 0.3 m above the road (clears the curb lip) to roof height, a little wider/longer than the car
            int n = Physics.OverlapBoxNonAlloc(new Vector3(p.x, gy + 1.0f, p.y), new Vector3(1.1f, 0.7f, 2.6f), laneHits, rot, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var col = laneHits[i];
                if (IsPlayer(col) || col.GetComponentInParent<MovingCar>() != null || col.GetComponentInParent<StalkerAI>() != null) continue;
                return col.name;
            }
            var r = CarPlanner.Right(d);
            foreach (var k in new[] { r * 0.9f + d * 2f, -r * 0.9f + d * 2f, r * 0.9f - d * 2f, -r * 0.9f - d * 2f })
                if (GroundAt(p + k, gy, out _, out string w2) && w2 != "Asphalt") return "wheel off the road (" + w2 + ")";
            return null;
        }

        static readonly RaycastHit[] hits = new RaycastHit[16];

        /// The walkable ground under a point: the highest near-flat hit that isn't street furniture or a person.
        public static bool GroundAt(Vector2 p, float yHint, out float y, out string what)
        {
            y = yHint; what = "";
            int n = Physics.RaycastNonAlloc(new Vector3(p.x, yHint + 12f, p.y), Vector3.down, hits, 30f, ~0, QueryTriggerInteraction.Ignore);
            float top = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                var h = hits[i];
                if (h.normal.y < 0.6f || h.collider.name.StartsWith("props_") || IsPlayer(h.collider) || h.collider.GetComponentInParent<MovingCar>() != null) continue;
                if (h.point.y > top) { top = h.point.y; what = h.collider.name; }
            }
            if (top == float.MinValue) return false;
            y = top; return true;
        }

        /// On the carriageway: asphalt under your feet (the sidewalk, curb, park ground and bridge decks don't count).
        public static bool RoadUnder(Vector3 feet)
        {
            if (!GroundAt(new Vector2(feet.x, feet.z), feet.y - 10f, out float y, out string what)) return false;
            if (what != "Asphalt" || Mathf.Abs(y - feet.y) > 1.2f) return false;
            var c = CityRuntime.LastCity;
            if (c != null)
            {
                var q = new Vector2(feet.x, feet.z);
                foreach (var s in c.bridgeSegs) if (Poly.DistToSeg(q, s.a, s.b) < 5f) return false;
            }
            return true;
        }

        public void Forget(MovingCar c) { if (car == c) car = null; }
    }

    /// One car of the car event: the parked-car model with white headlights (light, beams, ground pool, glows) and grey
    /// tail lights, engine/horn/screech sounds, driven by a CarBrain along its route. Despawns once it has passed you
    /// and is out of view (or got too far away). GameSession.DieByCar takes it over when it hits you.
    public class MovingCar : MonoBehaviour
    {
        public CarBrain brain;
        public CarRoute route;
        public float laneOffset;
        public bool Controlled { get; private set; }   // the death sequence moves it
        AudioSource engine, horn, screech;
        Transform[] glows;
        Vector2 lastPlayer; bool havePlayer;
        float groundY, doneT, aliveT;
        string lastEvent = "";
        Bounds localBounds;

        public Vector3 Forward { get { var d = brain.path.Dir(brain.S); return new Vector3(d.x, 0f, d.y); } }
        public Vector3 FrontCentre => transform.position + Forward * brain.halfLen + Vector3.up * 0.6f;
        public float S => brain.S;
        public float Speed => brain.V;

        public string StateLine() => $"car {brain.state}{(brain.Passed ? " passed" : "")}  {brain.V * 3.6f:0} km/h  s {brain.S:0}/{brain.path.Length:0} (turn {brain.turnArc:0})  {lastEvent}";

        public static MovingCar Create(CarRoute route, float laneOffset, float round, float streetSpeed, System.Random rng)
        {
            var go = new GameObject("Car (event)");
            var mc = go.AddComponent<MovingCar>();
            mc.route = route; mc.laneOffset = laneOffset;
            mc.brain = new CarBrain(new CarPath(CarPlanner.Lane(route.pts, laneOffset, round)), route.turnArc) { vStreet = streetSpeed, exitArc = route.exitArc };
            int variant = rng.Next(2);   // hatchback or sedan
            mc.Build(variant, rng.NextDouble() < 0.5 ? CityMesher.CM.CarA : CityMesher.CM.CarB);
            mc.groundY = PlayerController.Instance != null ? PlayerController.Instance.transform.position.y : 0f;
            mc.PoseAt(0f);
            return mc;
        }

        void Build(int variant, CityMesher.CM paint)
        {
            var (bodyMd, darkMd, len, width) = CityMesher.CarModel(variant, paint);
            brain.halfLen = len * 0.5f; brain.halfWidth = width * 0.5f;
            var rt = FindAnyObjectByType<CityRuntime>();
            var mesh = new Mesh { name = "Event car" };
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>();
            v.AddRange(bodyMd.v); n.AddRange(bodyMd.n); uv.AddRange(bodyMd.uv);
            int off = v.Count;
            if (darkMd != null) { v.AddRange(darkMd.v); n.AddRange(darkMd.n); uv.AddRange(darkMd.uv); }
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetUVs(0, uv);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(bodyMd.t, 0);
            var dt = new List<int>(); if (darkMd != null) foreach (int i in darkMd.t) dt.Add(i + off);
            mesh.SetTriangles(dt, 1);
            mesh.RecalculateBounds();
            localBounds = mesh.bounds;
            var body = new GameObject("Body", typeof(MeshFilter), typeof(MeshRenderer));
            body.transform.SetParent(transform, false);
            body.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = body.GetComponent<MeshRenderer>();
            mr.sharedMaterials = new[] { rt != null ? rt.MaterialFor((int)paint) : null, rt != null ? rt.MaterialFor((int)CityMesher.CM.Dark) : null };
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            float hl = len * 0.5f, hw = width * 0.5f;
            // headlights: two real spot lights (lit per pixel by PS1 Lit, so they light the road, walls and you)
            foreach (float sx in new[] { -1f, 1f })
            {
                var lightGo = new GameObject("Headlight");
                lightGo.transform.SetParent(transform, false);
                lightGo.transform.localPosition = new Vector3(sx * (hw - 0.28f), 0.68f, hl + 0.12f);
                lightGo.transform.localRotation = Quaternion.Euler(4f, sx * 1.5f, 0f);
                var l = lightGo.AddComponent<Light>();
                l.type = LightType.Spot; l.range = 28f; l.spotAngle = 42f; l.innerSpotAngle = 18f; l.intensity = 9f;
                l.color = new Color(1f, 0.98f, 0.94f); l.shadows = LightShadows.None;
                l.renderMode = LightRenderMode.ForcePixel;   // never dropped for a lamp
                // emissive headlight face
                var face = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(face.GetComponent<Collider>());
                face.name = "Headlight face"; face.transform.SetParent(transform, false);
                face.transform.localPosition = new Vector3(sx * (hw - 0.28f), 0.68f, hl + 0.03f);
                face.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);   // quad faces -Z: turn it to face forward
                face.transform.localScale = new Vector3(0.34f, 0.16f, 1f);
                var fr = face.GetComponent<MeshRenderer>(); fr.sharedMaterial = FaceMaterial(); fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            var quad = LampVisuals.SharedQuad;
            var glowMat = LampVisuals.NewGlowMaterial();
            var tailMat = LampVisuals.NewGlowMaterial();
            var beamMat = LampVisuals.NewGlowMaterial();
            var g = new List<Transform>();
            if (glowMat != null)
            {
                glowMat.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.8f)); glowMat.SetFloat("_FogInfluence", 0.4f);
                tailMat.SetColor("_BaseColor", new Color(0.55f, 0.55f, 0.55f, 0.6f)); tailMat.SetFloat("_FogInfluence", 0.7f);   // grey, never red
                beamMat.SetTexture("_BaseMap", BeamTexture()); beamMat.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.06f)); beamMat.SetFloat("_FogInfluence", 0.6f);
                foreach (float sx in new[] { -1f, 1f })
                {
                    g.Add(Sprite3D("Headlight glow", glowMat, quad, new Vector3(sx * (hw - 0.28f), 0.68f, hl + 0.08f), Quaternion.identity, Vector3.one * 0.7f));
                    g.Add(Sprite3D("Tail light", tailMat, quad, new Vector3(sx * (hw - 0.25f), 0.78f, -hl - 0.05f), Quaternion.identity, Vector3.one * 0.32f));
                    var beam = new GameObject("Headlight beam", typeof(MeshFilter), typeof(MeshRenderer));
                    beam.transform.SetParent(transform, false);
                    beam.transform.localPosition = new Vector3(sx * (hw - 0.28f), 0.68f, hl + 0.05f);
                    beam.transform.localRotation = Quaternion.Euler(5f, sx * 2f, 0f);
                    beam.GetComponent<MeshFilter>().sharedMesh = BeamMesh();
                    var br = beam.GetComponent<MeshRenderer>(); br.sharedMaterial = beamMat; br.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
            glows = g.ToArray();

            engine = Source(true, 3f, 75f, 0.55f); engine.clip = ProcAudio.CarEngine; engine.Play();
            horn = Source(false, 6f, 130f, 0.9f);
            screech = Source(true, 6f, 130f, 0.85f); screech.clip = ProcAudio.CarScreech;
        }

        static Material faceMat;
        static Material FaceMaterial()
        {
            if (faceMat != null) return faceMat;
            var sh = Shader.Find("DontSayHello/PS1 Lit");
            faceMat = new Material(sh) { name = "Headlight face (runtime)" };
            faceMat.SetColor("_BaseColor", Color.white); faceMat.SetColor("_EmissionColor", new Color(1.4f, 1.4f, 1.35f));
            faceMat.SetFloat("_Unlit", 1f);
            return faceMat;
        }

        Transform Sprite3D(string name, Material m, Mesh quad, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos; go.transform.localRotation = rot; go.transform.localScale = scale;
            go.GetComponent<MeshFilter>().sharedMesh = quad;
            var r = go.GetComponent<MeshRenderer>(); r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            return go.transform;
        }

        AudioSource Source(bool loop, float min, float max, float vol)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false; s.loop = loop; s.spatialBlend = 1f; s.rolloffMode = AudioRolloffMode.Linear;
            s.minDistance = min; s.maxDistance = max; s.volume = vol; s.dopplerLevel = 0.4f;
            return s;
        }

        static Mesh beamMesh; static Texture2D beamTex;

        /// An open 8-sided cone 13 m long, 0.12 m -> 2.1 m radius; v runs along it.
        static Mesh BeamMesh()
        {
            if (beamMesh != null) return beamMesh;
            const int K = 8; const float L = 13f, r0 = 0.12f, r1 = 2.1f;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            for (int i = 0; i <= K; i++)
            {
                float a = i * Mathf.PI * 2f / K;
                var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a) * 0.55f, 0f);   // flatter than wide
                v.Add(dir * r0); uv.Add(new Vector2(i / (float)K, 0f));
                v.Add(dir * r1 + Vector3.forward * L); uv.Add(new Vector2(i / (float)K, 1f));
            }
            for (int i = 0; i < K; i++) { int a = i * 2; t.AddRange(new[] { a, a + 1, a + 2, a + 2, a + 1, a + 3 }); }
            beamMesh = new Mesh { name = "Headlight beam" };
            beamMesh.SetVertices(v); beamMesh.SetUVs(0, uv); beamMesh.SetTriangles(t, 0); beamMesh.RecalculateBounds();
            return beamMesh;
        }

        static Texture2D BeamTexture()
        {
            if (beamTex != null) return beamTex;
            beamTex = new Texture2D(4, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "Beam" };
            var px = new Color32[4 * 64];
            for (int y = 0; y < 64; y++) { byte a = (byte)(255f * Mathf.Pow(1f - y / 63f, 1.8f)); for (int x = 0; x < 4; x++) px[y * 4 + x] = new Color32(255, 255, 255, a); }
            beamTex.SetPixels32(px); beamTex.Apply(false, true);
            return beamTex;
        }

        /// Puts the car at arc length s on its drive line, on the ground.
        public void PoseAt(float s)
        {
            var p = brain.path.At(s); var d = brain.path.Dir(s);
            if (CarEvent.GroundAt(p, groundY, out float y, out _)) groundY = y;
            transform.SetPositionAndRotation(new Vector3(p.x, groundY, p.y), Quaternion.LookRotation(new Vector3(d.x, 0f, d.y)));
        }

        public Bounds WorldBounds => new Bounds(transform.position + Vector3.up * 0.8f, new Vector3(brain.halfLen * 2f + 0.4f, 1.7f, brain.halfLen * 2f + 0.4f));

        void Update()
        {
            aliveT += Time.deltaTime;
            if (Controlled) { Billboards(); return; }
            var pc = PlayerController.Instance;
            if (pc == null || Blackout.Active || (GameSession.Instance != null && !GameSession.Instance.CanPause && !Controlled)) { Despawn("not playing"); return; }
            var pp = pc.transform.position; var p1 = new Vector2(pp.x, pp.z);
            if (!havePlayer) { lastPlayer = p1; havePlayer = true; }
            bool onRoad = CarEvent.Instance != null && CarEvent.Instance.PlayerOnRoad;
            bool levelOk = Mathf.Abs(pp.y - groundY) < 2f;   // you on a bridge above it can't be hit
            var ev = brain.Step(Time.deltaTime, levelOk ? lastPlayer : p1 + Vector2.one * 1e4f, levelOk ? p1 : p1 + Vector2.one * 1e4f, onRoad);
            lastPlayer = p1;
            if (ev.honk) { horn.PlayOneShot(ProcAudio.CarHonk(false)); lastEvent = "honk"; }
            if (ev.longHonk) { horn.PlayOneShot(ProcAudio.CarHonk(true)); lastEvent = "stopped, long honk"; }
            if (ev.screechOn) { screech.time = 0f; screech.Play(); lastEvent = "screech"; HUD.Log("Car: brakes (screech)"); }
            if (ev.screechOff) { screech.Stop(); lastEvent = "brakes off"; }
            PoseAt(brain.S);
            engine.pitch = 0.7f + Mathf.Clamp01(brain.V / 14f) * 0.75f;
            Billboards();
            if (ev.hit)
            {
                HUD.Log($"Car: hit you at {ev.hitSpeed * 3.6f:0} km/h");
                if (GameSession.Instance != null && GameSession.Instance.DieByCar(this, ev.hitSpeed)) return;
                Despawn("hit, but no death allowed now"); return;
            }
            // leave: passed you and out of view, or at the end of its road out of view (or after 8 s more), or too far away
            var cam = Camera.main;
            float dist = Vector2.Distance(p1, new Vector2(transform.position.x, transform.position.z));
            bool seen = CarEvent.Visible(cam, WorldBounds);
            // never drives past the end of its planned road (that's where buildings start): it's round the exit corner by then;
            // if you can still see it there, it's gone the moment you can't (or once the fog has it)
            if (brain.state == CarBrain.State.Done)
            {
                doneT += Time.deltaTime;
                if (!seen || dist > 45f || doneT > 1.5f) { Despawn("end of its road"); return; }
            }
            if (brain.AfterExit && !seen) { Despawn("turned off and out of view"); return; }
            if (brain.Passed && !seen && dist > 45f) { Despawn("passed you, lost in the fog"); return; }
            if (!seen && dist > 150f) { Despawn("too far"); return; }
            if (aliveT > 90f && !seen) Despawn("timeout");
        }

        void Billboards()
        {
            var cam = Camera.main; if (cam == null || glows == null) return;
            foreach (var g in glows) if (g != null) g.rotation = cam.transform.rotation;
        }

        // ---- the death sequence drives it from here
        public void TakeOver() { Controlled = true; }
        public void StopScreech() { if (screech != null) screech.Stop(); }
        public void EngineOff() { if (engine != null) engine.Stop(); }
        public void PlayScreech() { if (screech != null && !screech.isPlaying) screech.Play(); }

        public void Despawn(string why)
        {
            HUD.Log("Car gone: " + why);
            if (CarEvent.Instance != null) CarEvent.Instance.Forget(this);
            Destroy(gameObject);
        }
    }
}

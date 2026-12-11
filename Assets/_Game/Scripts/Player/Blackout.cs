using System.Collections;
using UnityEngine;
using UnityEngine.AI;

namespace DontSayHello
{
    /// Zero sanity = you black out (not a game over). The screen flashes in and out of black while you run on your own,
    /// then you wake up slumped against a wall somewhere else in town: never closer to the office (by walking distance)
    /// than where you blacked out, never near him. Cigarette gone, phone off (boot cycle), sanity back to 25, any chase over,
    /// and a minute in which nothing can lower sanity. Console: "blackout". Added to generated towns by CityRuntime.
    public class Blackout : MonoBehaviour
    {
        public float wakeSanity = 25f;
        [Tooltip("After waking, sanity can't go down for this long (s).")]
        public float graceSeconds = 60f;
        public float runSeconds = 5f;

        public static bool Active { get; private set; }
        static float protectUntil, nextAllowed;
        /// No blackout before this time (the stare lunge's hold and first seconds of its chase).
        public static float NoBlackoutUntil;
        [Tooltip("After the grace, this long (s) before another blackout can happen.")]
        public float cooldownSeconds = 120f;
        /// Blacked out, or within the wake-up grace minute: no director spawns, no rare events.
        public static bool Protected => Active || Time.time < protectUntil;

        float black;          // 0-1 overlay
        static Blackout running;
        /// The blackout has the screen fully black right now (the streamer may spend more time on uploads then).
        public static bool ScreenBlack => Active && running != null && running.black >= 0.99f;
        bool dots;
        AudioSource breath;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Active = false; protectUntil = 0f; nextAllowed = 0f; NoBlackoutUntil = 0f; }
        /// A new run: no grace or cooldown left over from the last one (RunState.Reset).
        public static void ResetRun() => ResetStatics();

        void Start()
        {
            DevConsole.Register("blackout", "Black out now (as if sanity hit 0)", a =>
            {
                var b = FindAnyObjectByType<Blackout>();
                if (b == null || Active) { DevConsole.PrintError("Can't black out now"); return; }
                DevConsole.Close();
                b.StartCoroutine(b.Run());
                DevConsole.Print("Blacking out...");
            });
        }

        void OnDestroy() { Active = false; var p = PlayerController.Instance; if (p != null) p.forcedRun = false; }

        void Update()
        {
            if (Active) return;
            var p = PlayerController.Instance; if (p == null) return;
            if (GameSession.Instance == null || !GameSession.Instance.CanPause) return;
            if (!RunState.EventsUnlocked) return;   // no blackout before the first chase (it would take the first encounter away)
            var s = p.GetComponent<Sanity>();
            if (s == null || s.Value > 0.01f || Time.time < s.noDrainUntil || CrimsonStag.Active) return;   // no blackout while a Crimson Stag is working
            // not a free escape: after one blackout, the next can only come 2 minutes after the grace ends
            // (otherwise every chase at low sanity ended in a blackout that removed him, and he could never catch you)
            if (Time.time < nextAllowed || Time.time < NoBlackoutUntil) return;
            StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            var p = PlayerController.Instance; if (p == null) yield break;
            Active = true; running = this;
            GameStats.blackouts++;
            HUD.Log("Blackout");
            Vector3 from = p.transform.position;
            var smoke = p.GetComponent<Smoking>(); if (smoke != null) smoke.Cancel();
            if (PhoneViewmodel.Instance != null) PhoneViewmodel.Instance.ShutDown(false);
            var glitch = FindAnyObjectByType<SanityGlitch>();
            // he loses you in the confusion: no dying while you can't control yourself
            var ai0 = StalkerAI.Instance;
            if (ai0 != null && ai0.Active) ai0.Despawn();

            if (breath == null) { breath = gameObject.AddComponent<AudioSource>(); breath.spatialBlend = 0f; breath.loop = true; breath.playOnAwake = false; }
            breath.clip = p.chaseBreathing != null ? p.chaseBreathing : ProcAudio.Breathing;
            breath.volume = 0.9f; breath.pitch = 1.1f; breath.Play();

            // flashes: black / a second of yourself running blind. Every flash is a different street somewhere else in
            // town (Alexander: "so the streets change, signifying you've been running a long time"). The next place is
            // built while you see the current one; a dark phase stretches until it is ready (never holes or a frozen frame).
            var map = FindAnyObjectByType<PhoneMap>();
            var streamer = CityStreamer.Instance;
            Vector3? office = map != null && map.destination != null ? map.destination.position : (Vector3?)null;
            var used = new System.Collections.Generic.List<string>();
            var flashSpots = new System.Collections.Generic.List<Vector3>();
            Vector3 last = from;
            p.forcedPath = RunPath(p.transform.position, p.transform.forward);
            p.forcedRun = true;
            float t = 0f, stretched = 0f;
            int flashes = 0;
            bool dark = true;
            bool haveNext = PickFlash(map, last, used, office, out var next);
            if (haveNext && streamer != null) streamer.Hold(next.XZ, readyRadius);
            while (t < runSeconds)
            {
                float seg = dark ? Random.Range(0.35f, 0.9f) : Random.Range(0.25f, 0.7f);
                float e = 0f;
                if (dark)
                {
                    while (e < seg) { e += Time.deltaTime; t += Time.deltaTime; black = 1f; yield return null; }
                    if (haveNext)
                    {
                        float w = 0f;
                        while (streamer != null && !streamer.IsReady(next.XZ, readyRadius) && w < maxStretch) { w += Time.deltaTime; black = 1f; yield return null; }
                        stretched += w;
                        if (streamer == null || streamer.IsReady(next.XZ, readyRadius))
                        {
                            if (PlaceAt(p, next)) { last = next.pos; used.Add(next.name); flashSpots.Add(p.transform.position); flashes++; }
                        }
                        else Debug.LogWarning($"[Blackout] Flash spot {next.pos:F0} not built after {maxStretch:0}s: showing the current street again");
                        if (streamer != null) streamer.ReleaseHold();
                        haveNext = false;
                    }
                }
                else
                {
                    // you, running somewhere new; meanwhile the next place is built
                    haveNext = t + seg < runSeconds && PickFlash(map, last, used, office, out next);
                    if (haveNext && streamer != null) streamer.Hold(next.XZ, readyRadius);
                    if (glitch != null) glitch.Burst(seg, 0.7f);
                    while (e < seg) { e += Time.deltaTime; t += Time.deltaTime; black = Mathf.Lerp(0.6f, 0f, e / 0.1f); yield return null; }
                }
                dark = !dark;
                if (GameSession.Instance == null || !GameSession.Instance.CanPause) { if (streamer != null) streamer.ReleaseHold(); End(p); yield break; }   // caught while blind
            }
            if (streamer != null) streamer.ReleaseHold();
            p.forcedRun = false;
            black = 1f;
            breath.Stop();

            // out cold: wake at a street 50-260 m from where it started, never closer to the office (by street)
            var ai = StalkerAI.Instance;
            if (ai != null && ai.Active) ai.Despawn();
            float wakeStarted = Time.time;
            Vector3 to = p.transform.position; Quaternion rot = p.transform.rotation;
            bool woke = false;
            for (int tries = 0; tries < 4 && !woke; tries++)
            {
                if (!PickWake(map, from, office, out var wc)) break;
                if (streamer != null)
                {
                    streamer.Hold(new Vector2(wc.x, wc.z), readyRadius);
                    float w = 0f;
                    while (!streamer.IsReady(new Vector2(wc.x, wc.z), readyRadius) && w < maxStretch) { w += Time.deltaTime; if (Time.time - wakeStarted > 0.8f) dots = true; yield return null; }
                }
                woke = FinishWakeSpot(wc, out to, out rot);
            }
            if (!woke)
            {
                // never closer to the office than where it started: the farthest flash spot (by street) or the start itself
                var fb = WakeFallback(map, from, office, flashSpots);
                if (streamer != null)
                {
                    streamer.Hold(new Vector2(fb.x, fb.z), readyRadius);
                    float w = 0f;
                    while (!streamer.IsReady(new Vector2(fb.x, fb.z), readyRadius) && w < maxStretch) { w += Time.deltaTime; dots = Time.time - wakeStarted > 0.8f; yield return null; }
                }
                if (!FinishWakeSpot(fb, out to, out rot)) { to = fb + Vector3.up * 0.3f; rot = p.transform.rotation; }
                Debug.LogWarning($"[Blackout] No wake spot in range: waking at {(fb == from ? "where it started" : "the flash spot farthest from the office")}");
            }
            while (Time.time - wakeStarted < 0.8f) yield return null;
            dots = true;
            float dotsFrom = Time.time;
            while (Time.time - dotsFrom < 1.6f) yield return null;
            dots = false;
            p.Teleport(to, rot);
            if (streamer != null) streamer.ReleaseHold();
            Debug.Log($"[Blackout] {flashes} flashes on different streets ({string.Join(", ", used)}), black stretched {stretched:0.0}s for loading; woke at {to:F0}, {Vector3.Distance(to, from):0} m from where it started");
            p.Slump(0.55f, 2.2f);
            var s = p.GetComponent<Sanity>();
            if (s != null) { s.Set(wakeSanity); s.noDrainUntil = Time.time + graceSeconds; }
            protectUntil = Time.time + graceSeconds;
            nextAllowed = protectUntil + cooldownSeconds;
            if (map != null) map.PlanNow();

            // come to: fade in while the camera rises
            float f = 0f;
            while (f < 2f) { f += Time.deltaTime; black = 1f - Mathf.SmoothStep(0f, 1f, f / 2f); yield return null; }
            End(p);
        }

        void End(PlayerController p)
        {
            black = 0f; dots = false;
            if (p != null) { p.forcedRun = false; p.forcedPath = null; }
            if (breath != null) breath.Stop();
            Active = false;
        }

        [Header("Flashes: a different street every time")]
        [Tooltip("Each flash is at least this far (m) from the last one.")]
        public float flashMinDistance = 150f;
        [Tooltip("Never within this distance (m) of the office.")]
        public float officeAvoid = 80f;
        [Tooltip("This much around a flash / wake spot must be built (meshes, colliders, NavMesh) before the screen comes back (m).")]
        public float readyRadius = 110f;
        [Tooltip("A dark phase waits at most this long (s) for the next place to be built.")]
        public float maxStretch = 20f;

        public struct FlashSpot { public Vector3 pos, dir; public string name; public Vector2 XZ => new Vector2(pos.x, pos.z); }

        /// A random named street (no bridge, park path or unnamed bit), far from the last flash, not on a street you already
        /// saw this blackout, away from the office and the river. dir = along the street.
        bool PickFlash(PhoneMap map, Vector3 last, System.Collections.Generic.List<string> used, Vector3? office, out FlashSpot spot)
        {
            spot = default;
            if (map == null || map.streets == null || map.streets.Length == 0) return false;
            return PickFlashPure(map.streets, map.streetNames, last, used, office, flashMinDistance, officeAvoid, InWater, new System.Random(Random.Range(0, int.MaxValue)), out spot);
        }

        static bool InWater(Vector2 q)
        {
            var c = CityRuntime.LastCity;
            if (c == null || c.d == null) return false;
            foreach (var o in new[] { Vector2.zero, new Vector2(12f, 0f), new Vector2(-12f, 0f), new Vector2(0f, 12f), new Vector2(0f, -12f) })
                if (c.d.At(c.Px(q + o)) == DontSayHello.EditorTools.CityClass.Water) return true;
            return false;
        }

        /// Pure (tested headless on generated towns).
        public static bool PickFlashPure(Vector4[] streets, string[] names, Vector3 last, System.Collections.Generic.List<string> used, Vector3? office,
            float minDist, float officeAvoid, System.Func<Vector2, bool> inWater, System.Random rng, out FlashSpot spot)
        {
            spot = default;
            for (int i = 0; i < 300; i++)
            {
                bool relaxed = i >= 200;   // a small town: allow 2/3 of the distance and a street seen two flashes ago
                int k = rng.Next(streets.Length);
                string nm = names != null && k < names.Length ? names[k] : "";
                if (string.IsNullOrEmpty(nm) || nm == "Bridge" || nm == "Park") continue;
                if (relaxed ? used.Count > 0 && used[used.Count - 1] == nm : used.Contains(nm)) continue;
                Vector2 a = new Vector2(streets[k].x, streets[k].y), b = new Vector2(streets[k].z, streets[k].w);
                if ((b - a).magnitude < 14f) continue;
                Vector2 m = Vector2.Lerp(a, b, 0.25f + (float)rng.NextDouble() * 0.5f);
                Vector3 m3 = new Vector3(m.x, last.y, m.y);
                if (Flat(m3 - last).magnitude < (relaxed ? minDist * 0.66f : minDist)) continue;
                if (office != null && Flat(m3 - office.Value).magnitude < officeAvoid) continue;
                if (inWater != null && inWater(m)) continue;
                Vector2 dir = (b - a).normalized * (rng.Next(2) == 0 ? 1f : -1f);
                spot = new FlashSpot { pos = m3, dir = new Vector3(dir.x, 0f, dir.y), name = nm };
                return true;
            }
            return false;
        }

        /// Onto the NavMesh at the spot (the player's safe-spot logic clears walls), facing along the street, running on.
        bool PlaceAt(PlayerController p, FlashSpot s)
        {
            if (!NavMesh.SamplePosition(s.pos, out var hit, 3f, NavMesh.AllAreas)) { Debug.Log($"[Blackout] Flash spot {s.pos:F0}: no NavMesh"); return false; }
            p.Teleport(hit.position + Vector3.up * 0.3f, Quaternion.LookRotation(s.dir, Vector3.up));
            p.forcedPath = RunPath(p.transform.position, s.dir);
            return true;
        }

        /// A street point 50-260 m from where the blackout started, at least as far from the office by street
        /// (PhoneMap's street graph; works anywhere, unlike a NavMesh path in a streamed town).
        bool PickWake(PhoneMap map, Vector3 from, Vector3? office, out Vector3 c) =>
            PickWakePure(map, from, office, InWater, new System.Random(Random.Range(0, int.MaxValue)), out c);

        /// None of those: the flash spot farthest from the office by street, if it isn't closer than `from`; else `from`.
        public static Vector3 WakeFallback(PhoneMap map, Vector3 from, Vector3? office, System.Collections.Generic.List<Vector3> flashes)
        {
            if (map == null || office == null) return from;
            float fromLen = map.StreetDistance(from, office.Value), best = fromLen; Vector3 at = from;
            foreach (var f in flashes) { float l = map.StreetDistance(f, office.Value); if (l > best) { best = l; at = f; } }
            return at;
        }

        /// Pure (tested headless): a street point 50-260 m from `from` (then 30-400 m, then any distance), not on a bridge
        /// or in the river, and at least as far from the office along the streets as `from`.
        public static bool PickWakePure(PhoneMap map, Vector3 from, Vector3? office, System.Func<Vector2, bool> inWater, System.Random rng, out Vector3 c)
        {
            c = from;
            if (map == null || map.streets == null || map.streets.Length == 0) return false;
            float fromLen = office != null ? map.StreetDistance(from, office.Value) : -1f;
            for (int pass = 0; pass < 3; pass++)
                for (int i = 0; i < 200; i++)
                {
                    int k = rng.Next(map.streets.Length);
                    string nm = map.streetNames != null && k < map.streetNames.Length ? map.streetNames[k] : "";
                    if (nm == "Bridge") continue;
                    var sg = map.streets[k];
                    Vector3 q = Vector3.Lerp(new Vector3(sg.x, from.y, sg.y), new Vector3(sg.z, from.y, sg.w), (float)rng.NextDouble());
                    float d = Flat(q - from).magnitude;
                    if (pass == 0 && (d < 50f || d > 260f)) continue;   // the rule
                    if (pass == 1 && (d < 30f || d > 400f)) continue;   // widened
                    if (inWater != null && inWater(new Vector2(q.x, q.z))) continue;
                    if (office != null && fromLen >= 0f)
                    {
                        float len = map.StreetDistance(q, office.Value);
                        if (len < 0f || len < fromLen) continue;
                    }
                    c = q; return true;
                }
            return false;
        }

        /// On the NavMesh near c, pushed against the nearest wall, facing away from it (slumped against a wall).
        static bool FinishWakeSpot(Vector3 c, out Vector3 pos, out Quaternion rot)
        {
            pos = c; rot = Quaternion.identity;
            if (!NavMesh.SamplePosition(c, out var hit, 3f, NavMesh.AllAreas)) return false;
            Vector3 best = hit.position, away = Vector3.forward; float bestD = 9f;
            for (int k = 0; k < 8; k++)
            {
                Vector3 dir = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
                if (Physics.Raycast(hit.position + Vector3.up * 0.8f, dir, out var w, bestD, ~0, QueryTriggerInteraction.Ignore) && w.collider.GetComponent<CharacterController>() == null)
                { bestD = w.distance; best = w.point - dir * 0.55f; away = -dir; }
            }
            if (bestD < 9f && NavMesh.SamplePosition(new Vector3(best.x, hit.position.y, best.z), out var h2, 1f, NavMesh.AllAreas)) pos = h2.position;
            else pos = hit.position;
            pos.y += 0.3f;
            rot = Quaternion.LookRotation(away, Vector3.up);
            return true;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// A walkable path 25-45 m ahead (prefers roughly where you're facing).
        static Vector3[] RunPath(Vector3 from, Vector3 fwd)
        {
            if (!NavMesh.SamplePosition(from, out var start, 3f, NavMesh.AllAreas)) return null;
            for (int i = 0; i < 24; i++)
            {
                float spread = i < 12 ? 70f : 180f;
                Vector3 dir = Quaternion.Euler(0f, Random.Range(-spread, spread), 0f) * new Vector3(fwd.x, 0f, fwd.z).normalized;
                if (!NavMesh.SamplePosition(from + dir * Random.Range(25f, 45f), out var end, 4f, NavMesh.AllAreas)) continue;
                var path = new NavMeshPath();
                if (!NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete || path.corners.Length < 2) continue;
                return path.corners;
            }
            return null;
        }

        static float PathLength(Vector3 a, Vector3 b)
        {
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(a, b, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
            {
                if (!NavMesh.SamplePosition(a, out var ha, 3f, NavMesh.AllAreas) || !NavMesh.SamplePosition(b, out var hb, 4f, NavMesh.AllAreas)) return -1f;
                if (!NavMesh.CalculatePath(ha.position, hb.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) return -1f;
            }
            float len = 0f;
            for (int i = 1; i < path.corners.Length; i++) len += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            return len;
        }

        void OnGUI()
        {
            if (black <= 0.001f && !dots) return;
            GUI.depth = -50;
            MenuGUI.Black(black);
            if (dots) MenuGUI.Centered(320, 80, "...", MenuGUI.Title);
        }
    }
}

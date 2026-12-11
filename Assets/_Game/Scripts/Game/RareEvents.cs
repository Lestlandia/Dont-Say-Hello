using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using DontSayHello.EditorTools.City;

namespace DontSayHello
{
    /// Rare, seeded events in a generated town: each town gets 2-3 of the five (some may come twice).
    /// Only after the scripted first encounter, never while he is out (chase, shadowing, waiting...), never two at once.
    ///  Passer-by  - a grey stranger walks toward you; [E] asks him for help; he can't, and hurries off.
    ///  Window     - a window lights up with someone standing in it and snaps off when you look at it (rarely: him).
    ///  Call       - "Unknown number" calls; answering (open the phone) = breathing or your own footsteps. Both cost sanity.
    ///  Dog        - a dog barks hard behind a gate (Audio/SFX/doggo.ogg) and stops dead mid-bark, then silence; he is placed nearby, out of view.
    ///  Lamps      - lamps switch on one by one down a dark street off your route, leading to a dead end. He may wait there.
    /// Console: "event <passerby|window|call|dog|lamps>", "events".
    public class RareEvents : MonoBehaviour
    {
        public enum Kind { PasserBy, Window, Call, Dog, Lamps }

        public static RareEvents Instance { get; private set; }

        readonly List<Kind> queue = new List<Kind>();
        System.Random rng;
        float timer = -1f, lastChaseEnd = -99f;
        int tries;
        string failReason = "";
        readonly List<Kind> planned = new List<Kind>(), fired = new List<Kind>(), retried = new List<Kind>();
        readonly List<string> failed = new List<string>();
        bool running;
        Coroutine current;
        readonly List<GameObject> spawned = new List<GameObject>();

        /// An event is playing right now (the director spawns nothing meanwhile).
        public static bool Busy => Instance != null && Instance.running;

        void Awake() { Instance = this; }
        void OnDestroy() { if (Instance == this) Instance = null; Cleanup(); }

        void Start()
        {
            rng = new System.Random(CityRuntime.CurrentSeed * 31 + 7);
            var all = new List<Kind> { Kind.PasserBy, Kind.Window, Kind.Call, Kind.Dog, Kind.Lamps };
            for (int i = all.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (all[i], all[j]) = (all[j], all[i]); }
            int count = 2 + rng.Next(2);
            for (int i = 0; i < count; i++)
            {
                queue.Add(all[i]);
                if ((all[i] == Kind.Window || all[i] == Kind.Call) && rng.NextDouble() < 0.3) queue.Add(all[i]);   // once or twice
            }
            for (int i = queue.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (queue[i], queue[j]) = (queue[j], queue[i]); }
            planned.AddRange(queue);
            DevConsole.Register("event <passerby|window|call|dog|lamps>", "Force a rare event now", a =>
            {
                if (Instance == null || a.Length == 0) { DevConsole.Print("event passerby|window|call|dog|lamps"); return; }
                Kind k;
                switch (a[0].ToLowerInvariant())
                {
                    case "passerby": case "passer": k = Kind.PasserBy; break;
                    case "window": k = Kind.Window; break;
                    case "call": k = Kind.Call; break;
                    case "dog": k = Kind.Dog; break;
                    case "lamps": case "lamp": k = Kind.Lamps; break;
                    default: DevConsole.PrintError("Unknown event " + a[0]); return;
                }
                DevConsole.Print(Instance.Force(k));
            });
            DevConsole.Register("events", "List the rare events planned for this town", a =>
            {
                if (Instance == null) return;
                DevConsole.Print($"Planned: {string.Join(", ", Instance.planned)}. Fired: {(Instance.fired.Count == 0 ? "none" : string.Join(", ", Instance.fired))}. " +
                                 $"Failed: {(Instance.failed.Count == 0 ? "none" : string.Join(", ", Instance.failed))}. Still to come: {(Instance.queue.Count == 0 ? "none" : string.Join(", ", Instance.queue))}. " +
                                 $"{(Instance.running ? "One is running." : Instance.timer >= 0f ? $"Next in {Instance.timer:0} s (when allowed)." : "Waiting for the first encounter.")}");
            });
        }

        public string Force(Kind k)
        {
            if (running) { StopCurrent(); }
            failReason = ""; return Launch(k) ? $"{k}: started" : $"{k}: can't right now ({(failReason == "" ? "no good spot" : failReason)})";
        }

        // ------------------------------------------------------------------ scheduling

        bool Allowed()
        {
            if (GameSession.Instance == null || !GameSession.Instance.CanPause) return false;
            if (!RunState.EventsUnlocked || ScriptedEncounter.AnyActive || Blackout.Protected) return false;
            var ai = StalkerAI.Instance;
            if (ai != null && ai.State != StalkerState.Dormant) return false;
            return Time.time - lastChaseEnd > 15f;
        }

        void Update()
        {
            var ai = StalkerAI.Instance;
            bool chase = ai != null && ai.State == StalkerState.Chase;
            if (chase) { lastChaseEnd = Time.time; if (running) StopCurrent(); }
            if (running || queue.Count == 0 || !RunState.EventsUnlocked) return;
            if (timer < 0f) timer = 30f + (float)rng.NextDouble() * 30f;
            // the timer runs whenever you're playing (it used to stop whenever the stalker was out, which with frequent
            // encounters meant it almost never reached zero); when it's up, the event waits for a quiet moment
            if (GameSession.Instance != null && GameSession.Instance.CanPause && timer > 0f) timer -= Time.deltaTime;
            if (timer > 0f || !Allowed()) return;
            var k = queue[0];
            failReason = "";
            if (Launch(k)) { queue.RemoveAt(0); tries = 0; fired.Add(k); timer = 50f + (float)rng.NextDouble() * 50f; return; }
            if (++tries < 4) { timer = 6f; return; }
            // couldn't happen here: try it again later once, then swap in an event this town hasn't had
            failed.Add($"{k} ({(failReason == "" ? "no spot" : failReason)})");
            queue.RemoveAt(0); tries = 0; timer = 10f;
            if (!retried.Contains(k)) { retried.Add(k); queue.Add(k); }
            else
            {
                var spare = new List<Kind> { Kind.PasserBy, Kind.Window, Kind.Call, Kind.Dog, Kind.Lamps };
                spare.RemoveAll(x => planned.Contains(x) || x == k);
                if (spare.Count > 0) { var s = spare[rng.Next(spare.Count)]; planned.Add(s); queue.Add(s); }
            }
        }

        bool Launch(Kind k)
        {
            IEnumerator e = null;
            switch (k)
            {
                case Kind.PasserBy: e = PasserBy(); break;
                case Kind.Window: e = Window(); break;
                case Kind.Call: e = Call(); break;
                case Kind.Dog: e = Dog(); break;
                case Kind.Lamps: e = Lamps(); break;
            }
            // each coroutine yields false straight away if it can't find a spot
            if (!e.MoveNext() || (e.Current is bool ok && !ok)) { Cleanup(); return false; }
            running = true;
            HUD.Log("Rare event: " + k);
            current = StartCoroutine(Run(e));
            return true;
        }

        IEnumerator Run(IEnumerator e)
        {
            yield return e;
            Cleanup();
            running = false; current = null;
        }

        void StopCurrent()
        {
            if (current != null) StopCoroutine(current);
            current = null; running = false;
            var vm = PhoneViewmodel.Instance;
            if (vm != null) vm.CallText = null;
            if (callSrc != null) callSrc.Stop();
            NoiseEmitter.OnNoise -= EchoStep;
            if (passer != null) { spawned.Remove(passer.gameObject); StartCoroutine(Hurry(passer)); passer = null; }
            if (lampsRoot != null) StartCoroutine(FadeLamps(lampsRoot)); lampsRoot = null;
            Cleanup();
        }

        void Cleanup()
        {
            foreach (var g in spawned) if (g != null) Destroy(g);
            spawned.Clear();
        }

        // ------------------------------------------------------------------ helpers

        static Transform Player => PlayerController.Instance != null ? PlayerController.Instance.transform : null;
        static Camera Cam => Camera.main;
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        /// Point is on screen with a clear line from the camera.
        static bool InView(Vector3 p)
        {
            var cam = Cam; if (cam == null) return false;
            var vp = cam.WorldToViewportPoint(p);
            if (vp.z <= 0f || vp.x < -0.05f || vp.x > 1.05f || vp.y < -0.05f || vp.y > 1.05f) return false;
            Vector3 c = cam.transform.position, d = p - c;
            return !Physics.Raycast(c, d.normalized, d.magnitude - 0.3f, ~0, QueryTriggerInteraction.Ignore);
        }

        static bool PersonInView(Vector3 feet) => InView(feet + Vector3.up * 1.7f) || InView(feet + Vector3.up * 0.9f) || InView(feet + Vector3.up * 0.1f);

        static void Hurt(float sanity)
        {
            var p = Player; if (p == null) return;
            var s = p.GetComponent<Sanity>(); if (s != null) s.Add(-sanity);
        }

        AudioSource Source3D(Vector3 pos, string name)
        {
            var go = new GameObject(name); go.transform.position = pos;
            spawned.Add(go);
            var a = go.AddComponent<AudioSource>();
            a.spatialBlend = 1f; a.rolloffMode = AudioRolloffMode.Linear; a.minDistance = 3f; a.maxDistance = 60f; a.playOnAwake = false;
            return a;
        }

        // ------------------------------------------------------------------ a) passer-by

        Transform passer;

        IEnumerator PasserBy()
        {
            var p = Player; var map = FindAnyObjectByType<PhoneMap>();
            if (p == null) { yield return false; yield break; }
            // somewhere ahead on your route, out of view
            Vector3? from = null;
            var route = map != null ? map.CurrentRoute : null;
            var cands = new List<Vector3>();
            if (route != null && route.Count >= 2)
            {
                float walked = 0f;
                for (int i = 1; i < route.Count && walked < 60f; i++)
                {
                    float seg = Vector3.Distance(route[i - 1], route[i]);
                    for (float t = 0f; t < seg; t += 2f)
                    {
                        float dist = walked + t;
                        if (dist > 22f && dist < 45f) cands.Add(Vector3.Lerp(route[i - 1], route[i], t / Mathf.Max(seg, 0.01f)));
                    }
                    walked += seg;
                }
            }
            for (int i = 0; i < 8; i++) { float ang = R(0f, 360f); cands.Add(p.position + Quaternion.Euler(0f, ang, 0f) * Vector3.forward * R(24f, 34f)); }
            foreach (var c in cands)
            {
                if (!NavMesh.SamplePosition(c, out var hit, 2f, NavMesh.AllAreas)) continue;
                if (PersonInView(hit.position)) continue;
                var path = new NavMeshPath();
                if (!NavMesh.CalculatePath(hit.position, p.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                from = hit.position; break;
            }
            if (from == null) { failReason = "no out-of-view street spot for him"; yield return false; yield break; }
            yield return true;

            var go = new GameObject("Passer-by");
            spawned.Add(go);
            go.transform.position = from.Value;
            var look = go.AddComponent<StalkerBillboard>();
            look.color = new Color(0.36f, 0.36f, 0.37f); look.edgeNoise = 0.05f; look.height = 1.82f; look.fogInfluence = 0.5f;
            var agent = go.AddComponent<NavMeshAgent>();
            agent.radius = 0.3f; agent.height = 1.8f; agent.speed = 1.35f; agent.acceleration = 6f; agent.angularSpeed = 360f;
            agent.updateRotation = false; agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance; agent.autoBraking = true; agent.stoppingDistance = 2.2f;
            var ask = go.AddComponent<AskForHelp>();
            passer = go.transform;
            var steps = Source3D(from.Value, "Passer-by steps"); steps.transform.SetParent(go.transform, true); steps.maxDistance = 20f;
            var stepClips = StalkerAI.Instance != null ? StalkerAI.Instance.footstepsBehind : null;

            float life = 0f, stepT = 0f;
            bool passing = false;
            Vector3 away = Vector3.zero;
            while (life < 75f)
            {
                life += Time.deltaTime;
                p = Player; if (p == null) yield break;
                float d = Vector3.Distance(go.transform.position, p.position);
                if (ask.Asked) break;
                if (!passing)
                {
                    agent.SetDestination(p.position);
                    if (d < 2.6f || life > 50f)
                    {
                        // walk on past you, give him a moment to be asked
                        if (life > 50f || ask.Waited > 3.5f)
                        {
                            passing = true;
                            agent.stoppingDistance = 0.3f;
                            Vector3 dir = go.transform.position - p.position; dir.y = 0f;
                            away = p.position - dir.normalized * 35f;
                            if (NavMesh.SamplePosition(away, out var h2, 8f, NavMesh.AllAreas)) away = h2.position;
                            agent.SetDestination(away);
                        }
                        else ask.Waited += Time.deltaTime;
                    }
                }
                else if (d > 30f && !PersonInView(go.transform.position)) break;
                stepT -= Time.deltaTime;
                if (stepClips != null && stepClips.Length > 0 && agent.velocity.magnitude > 0.4f && stepT <= 0f)
                { stepT = 0.6f; steps.pitch = R(1.05f, 1.2f); steps.PlayOneShot(stepClips[rng.Next(stepClips.Length)], 0.35f); }
                yield return null;
            }
            if (ask.Asked)
            {
                agent.isStopped = true;
                Subtitles.Say("Please, someone's following me...", 2.4f, Subtitles.Bright);
                yield return new WaitForSeconds(2.6f);
                Subtitles.Say("I... I can't help you, sorry.", 2.4f, Subtitles.Dim);
                yield return new WaitForSeconds(1.2f);
                // back off a few steps, then hurry away
                agent.isStopped = false; agent.speed = 0.8f; agent.stoppingDistance = 0.1f; agent.updatePosition = true;
                p = Player;
                Vector3 back = go.transform.position - p.position; back.y = 0f; back = back.normalized;
                agent.SetDestination(go.transform.position + back * 2f);
                yield return new WaitForSeconds(1.4f);
                passer = null;
                spawned.Remove(go);
                yield return Hurry(go.transform);
            }
            passer = null;
        }

        IEnumerator Hurry(Transform t)
        {
            if (t == null) yield break;
            var agent = t.GetComponent<NavMeshAgent>();
            var p = Player;
            if (agent != null && p != null)
            {
                agent.isStopped = false; agent.speed = 3.4f; agent.stoppingDistance = 0.3f;
                Vector3 dir = t.position - p.position; dir.y = 0f;
                Vector3 to = t.position + dir.normalized * 45f;
                if (NavMesh.SamplePosition(to, out var h, 10f, NavMesh.AllAreas)) agent.SetDestination(h.position);
            }
            var ask = t.GetComponent<AskForHelp>(); if (ask != null) Destroy(ask);
            float life = 0f;
            while (t != null && life < 30f)
            {
                life += Time.deltaTime;
                p = Player;
                if (p != null && Vector3.Distance(t.position, p.position) > 28f && !PersonInView(t.position)) break;
                yield return null;
            }
            if (t != null) Destroy(t.gameObject);
        }

        /// The [E] prompt on the passer-by.
        class AskForHelp : MonoBehaviour, IProximityInteractable
        {
            public bool Asked;
            public float Waited;
            public string Prompt => $"{Controls.Tag(Controls.Act.Interact)} Ask for help";
            public bool Available => !Asked;
            public Vector3 Point => transform.position + Vector3.up * 1.5f;
            public float Reach => 3.6f;
            public void Interact(GameObject player) { Asked = true; }
            void OnEnable() { Interactor.Proximity.Add(this); }
            void OnDisable() { Interactor.Proximity.Remove(this); }
        }

        // ------------------------------------------------------------------ b) lit window

        IEnumerator Window()
        {
            var p = Player; var c = CityRuntime.LastCity; var cam = Cam;
            if (p == null || c == null || cam == null) { yield return false; yield break; }
            // a window off to the side of your view (not where you're looking), 16-32 m away, facing you
            var best = new List<(Vector3 pos, Vector3 outward, float w, float h)>();
            Vector3 fwd = cam.transform.forward; fwd.y = 0f; fwd.Normalize();
            foreach (var ww in c.windowWalls)
            {
                Vector2 mid = (ww.a + ww.b) * 0.5f;
                float md = Vector2.Distance(mid, new Vector2(p.position.x, p.position.z));
                if (md > 60f) continue;
                float len = (ww.b - ww.a).magnitude; if (len < 2f) continue;
                Vector2 d = (ww.b - ww.a) / len, o = new Vector2(d.y, -d.x);
                int cols = Mathf.RoundToInt(len / ww.tile), floors = Mathf.FloorToInt(ww.h / ww.storey + 0.01f);
                for (int i = 0; i < cols; i++)
                    for (int k = 1; k < floors && k <= 3; k++)
                    {
                        Vector2 q = ww.a + d * ((i + 0.5f) * ww.tile);
                        Vector3 pos = new Vector3(q.x, (k + 0.5f) * ww.storey, q.y) + new Vector3(o.x, 0f, o.y) * 0.03f;
                        Vector3 to = pos - cam.transform.position;
                        float dist = to.magnitude;
                        if (dist < 16f || dist > 32f) continue;
                        Vector3 flat = to; flat.y = 0f;
                        if (Vector3.Dot(new Vector3(o.x, 0f, o.y), -flat.normalized) < 0.35f) continue;   // facing you
                        float ang = Vector3.Angle(fwd, flat);
                        if (ang < 22f || ang > 55f) continue;                                                // in the corner of your eye
                        if (!InView(pos)) continue;
                        best.Add((pos, new Vector3(o.x, 0f, o.y), ww.tile * 20f / 64f, ww.storey * 40f / 64f));
                    }
            }
            if (best.Count == 0) { failReason = "no window facing you"; yield return false; yield break; }
            var win = best[rng.Next(best.Count)];
            bool him = rng.NextDouble() < 0.25;
            yield return true;

            var root = new GameObject("Lit window"); spawned.Add(root);
            root.transform.SetPositionAndRotation(win.pos, Quaternion.LookRotation(-win.outward));
            var pane = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(pane.GetComponent<Collider>());
            pane.transform.SetParent(root.transform, false);
            pane.transform.localScale = new Vector3(win.w, win.h, 1f);
            var paneMat = LitMat(new Color(0.9f, 0.82f, 0.62f), new Color(1.1f, 0.9f, 0.55f));
            pane.GetComponent<MeshRenderer>().sharedMaterial = paneMat;
            var fig = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(fig.GetComponent<Collider>());
            fig.transform.SetParent(root.transform, false);
            float fw = win.w * 1.05f, fh = fw * 68f / 64f;
            fig.transform.localPosition = new Vector3(0f, -win.h * 0.5f + fh * 0.5f + win.h * 0.12f, -0.01f);
            fig.transform.localScale = new Vector3(fw, fh, 1f);
            var figTex = Bust(him);
            Material figMat;
            if (him)
            {
                var sh = Resources.Load<Shader>("PS1ShadowPerson");
                figMat = new Material(sh);
                figMat.SetColor("_Color", Color.black); figMat.SetFloat("_EdgeNoise", 0.6f); figMat.SetFloat("_FlickerFps", 12f);
                figMat.SetFloat("_FogInfluence", 0.4f); figMat.SetVector("_TexSize", new Vector4(64, 68, 0, 0)); figMat.SetTexture("_MainTex", figTex);
            }
            else
            {
                figMat = LitMat(new Color(0.02f, 0.02f, 0.02f), Color.black);
                figMat.SetTexture("_BaseMap", figTex);
                if (figMat.HasProperty("_AlphaClip")) figMat.SetFloat("_AlphaClip", 1f);
                if (figMat.HasProperty("_Cutoff")) figMat.SetFloat("_Cutoff", 0.5f);
            }
            fig.GetComponent<MeshRenderer>().sharedMaterial = figMat;
            var lightGO = new GameObject("Window light"); lightGO.transform.SetParent(root.transform, false);
            lightGO.transform.localPosition = new Vector3(0f, 0f, -0.8f);
            var l = lightGO.AddComponent<Light>(); l.type = LightType.Point; l.range = 6f; l.intensity = 3f; l.color = new Color(1f, 0.85f, 0.6f); l.shadows = LightShadows.None;
            var click = Source3D(win.pos, "Window click"); click.transform.SetParent(root.transform, true);
            click.PlayOneShot(ProcAudio.LampOn, 0.5f);

            float life = 0f, lookT = 0f;
            while (life < 25f)
            {
                life += Time.deltaTime;
                cam = Cam; if (cam == null) yield break;
                Vector3 to = win.pos - cam.transform.position;
                if (to.magnitude > 45f) break;
                if (Vector3.Angle(cam.transform.forward, to) < 11f && InView(win.pos)) { lookT += Time.deltaTime; if (lookT > 0.12f) break; }
                else lookT = 0f;
                yield return null;
            }
            // snap off
            pane.SetActive(false); fig.SetActive(false); l.enabled = false;
            click.PlayOneShot(ProcAudio.PowerOff, 0.3f);
            if (him && lookT > 0f && StalkerAI.Instance != null) { StalkerAI.Instance.PlayStinger(); Hurt(6f); }
            Destroy(paneMat, 3f); Destroy(figMat, 3f); Destroy(figTex, 3f);
            yield return new WaitForSeconds(1.5f);
        }

        /// Head and shoulders, cut from the shadow person's idle frame (64 x 68).
        static Texture2D Bust(bool him)
        {
            var full = StalkerSprites.Make(StalkerSprites.Pose.Idle, 0, 2);
            var src = full.GetPixels32();
            const int W = 64, H = 68, y0 = StalkerSprites.H - H;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) px[y * W + x] = src[(y + y0) * StalkerSprites.W + x];
            Destroy(full);
            var t = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = him ? "WindowShadow" : "WindowPerson" };
            t.SetPixels32(px); t.Apply();
            return t;
        }

        static Material LitMat(Color c, Color emission)
        {
            var sh = Shader.Find("DontSayHello/PS1 Lit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh);
            m.SetColor("_BaseColor", c);
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission);
            if (m.HasProperty("_AffineAmount")) m.SetFloat("_AffineAmount", 0f);
            return m;
        }

        // ------------------------------------------------------------------ c) phone call

        AudioSource callSrc;

        /// The ringtone: Audio/SFX/phone_ring (via GameAssets, ships in builds); the code-made ring if it's missing.
        public static AudioClip RingClip() { var ga = GameAssets.Get(); return ga != null && ga.phoneRing != null ? ga.phoneRing : ProcAudio.Ring; }

        IEnumerator Call()
        {
            var vm = PhoneViewmodel.Instance;
            if (vm == null || vm.ChaseLocked) { failReason = "no phone / chase"; yield return false; yield break; }
            // after a chase the phone is off until you raise it: an incoming call wakes it (if the battery has 20 %)
            if (vm.State != PhoneViewmodel.Power.On && !vm.PowerOnQuiet()) { failReason = $"phone off with {vm.Charge:0%} battery (needs 20 %)"; yield return false; yield break; }
            bool steps = rng.NextDouble() < 0.5;
            yield return true;

            if (callSrc == null) { callSrc = gameObject.AddComponent<AudioSource>(); callSrc.spatialBlend = 0f; callSrc.playOnAwake = false; }
            vm.CallText = "UNKNOWN NUMBER"; vm.CallAnsweredAt = 0f;
            var ringClip = RingClip();   // from bar 1 at every call, looped until answered or given up
            callSrc.clip = ringClip; callSrc.loop = true; callSrc.volume = ringClip == ProcAudio.Ring ? 0.55f : 0.45f; callSrc.time = 0f; callSrc.Play();
            bool answered = false;
            System.Action onRaise = () => answered = true;
            vm.Raised += onRaise;
            float ring = 0f, buzz = 0f;
            while (ring < 13f && !answered)
            {
                if (vm.IsRaised && vm.State == PhoneViewmodel.Power.On && ring > 0.8f) answered = true;   // already up: picks up
                if (vm.State != PhoneViewmodel.Power.On && !vm.IsRaised && vm.Charge <= 0f) break;
                buzz -= Time.deltaTime; if (buzz <= 0f) { buzz = 2f; vm.Buzz(0.5f); }
                ring += Time.deltaTime;
                yield return null;
            }
            vm.Raised -= onRaise;
            callSrc.Stop();
            if (!answered)
            {
                vm.CallText = null;
                Hurt(3f);
                HUD.Log("Call ignored");
                yield break;
            }
            vm.CallAnsweredAt = Time.time;
            Hurt(6f);
            if (steps) NoiseEmitter.OnNoise += EchoStep;
            else { callSrc.clip = ProcAudio.Breathing; callSrc.loop = true; callSrc.volume = 0.6f; callSrc.Play(); }
            float t = 0f;
            while (t < 10f && vm.IsRaised && vm.State == PhoneViewmodel.Power.On) { t += Time.deltaTime; yield return null; }
            NoiseEmitter.OnNoise -= EchoStep;
            callSrc.Stop();
            callSrc.PlayOneShot(ProcAudio.PowerOff, 0.4f);   // line goes dead
            vm.CallText = null;
        }

        /// Your footsteps, through the phone, a beat late.
        void EchoStep(Vector3 pos, float loud)
        {
            var p = Player; if (p == null || (pos - p.position).sqrMagnitude > 4f) return;
            var clips = StalkerAI.Instance != null ? StalkerAI.Instance.footstepsBehind : null;
            if (clips == null || clips.Length == 0 || callSrc == null) return;
            StartCoroutine(Late(clips[rng.Next(clips.Length)], Mathf.Clamp(loud, 0.3f, 1f) * 0.55f));
        }

        IEnumerator Late(AudioClip c, float vol)
        {
            yield return new WaitForSeconds(0.14f);
            if (callSrc != null) { callSrc.pitch = R(0.9f, 1f); callSrc.PlayOneShot(c, vol); callSrc.pitch = 1f; }
        }

        // ------------------------------------------------------------------ d) dog

        /// doggo.ogg: six barks (0.28-0.40, 0.52-0.66, 0.78-0.90, 1.04-1.18, 1.32-1.44, 1.66-1.80 s). Where a 25 ms fade can
        /// start in the quiet gap after bark 1..5 and still end before the next bark, even a frame late.
        static readonly float[] DogGapFade = { 0.45f, 0.715f, 0.97f, 1.22f, 1.585f };

        IEnumerator Dog()
        {
            var p = Player; var c = CityRuntime.LastCity;
            if (p == null) { yield return false; yield break; }
            // a spot by a facade 9-18 m to your side or behind, inside the block (behind a gate)
            Vector3? spot = null;
            if (c != null)
            {
                var cands = new List<Vector3>();
                foreach (var f in c.fronts)
                {
                    Vector2 mid = (f.a + f.b) * 0.5f;
                    Vector3 w = new Vector3(mid.x, 1f, mid.y) - new Vector3(f.outward.x, 0f, f.outward.y) * 1.5f;
                    float d = Vector3.Distance(new Vector3(w.x, p.position.y, w.z), p.position);
                    if (d > 9f && d < 18f) cands.Add(w);
                }
                if (cands.Count > 0) spot = cands[rng.Next(cands.Count)];
            }
            if (spot == null) spot = p.position + Quaternion.Euler(0f, R(60f, 300f), 0f) * p.forward * 12f + Vector3.up;
            yield return true;

            var src = Source3D(spot.Value, "Dog"); src.maxDistance = 70f; src.minDistance = 4f;
            var ga = GameAssets.Get(); var bark = ga != null ? ga.dogBark : null;
            if (bark != null)
            {
                // Audio/SFX/doggo.ogg: six hard barks in 1.8 s, then a quiet tail. Once through, then again, and it stops
                // after the 2nd-5th bark: in the gap after that bark, never in the middle of one (Alexander: "it shouldnt cut
                // off mid bark"). Then silence.
                src.clip = bark; src.loop = false;
                src.pitch = R(0.95f, 1.05f); src.Play();
                yield return new WaitForSeconds(1.85f / src.pitch + R(0.25f, 0.6f));
                if (src == null) yield break;
                src.pitch = R(0.95f, 1.05f); src.Play();
                float stopAt = DogGapFade[1 + rng.Next(4)];
                while (src != null && src.isPlaying && src.time < stopAt) yield return null;   // clip time: right whatever the pitch
                if (src == null) yield break;
                float v0 = src.volume;
                for (float e = 0f; e < 0.025f && src != null; e += Time.unscaledDeltaTime) { src.volume = v0 * (1f - e / 0.025f); yield return null; }
                if (src == null) yield break;
                src.Stop(); src.volume = v0;
            }
            else
            {
                int barks = 6 + rng.Next(4);   // fallback: code-made barks
                for (int i = 0; i < barks; i++)
                {
                    src.pitch = R(0.92f, 1.08f);
                    src.PlayOneShot(ProcAudio.Bark(rng.Next(3)), 1f);
                    if (rng.NextDouble() < 0.3) { yield return new WaitForSeconds(0.17f); src.PlayOneShot(ProcAudio.Bark(rng.Next(3)), 0.9f); }
                    yield return new WaitForSeconds(R(0.32f, 0.6f));
                }
            }
            // then silence (no whine: Alexander, "no whine")
            Hurt(2f);
            yield return new WaitForSeconds(2.7f);
            // ...and he is near, out of view
            var ai = StalkerAI.Instance;
            if (ai != null && ai.State == StalkerState.Dormant)
            {
                for (int i = 0; i < 14; i++)
                {
                    Vector3 q = spot.Value + Quaternion.Euler(0f, R(0f, 360f), 0f) * Vector3.forward * R(4f, 12f);
                    if (!NavMesh.SamplePosition(q, out var h, 3f, NavMesh.AllAreas)) continue;
                    float d = Vector3.Distance(h.position, p.position);
                    if (d < 13f || d > 30f) continue;
                    if (ai.BeginWaiting(h.position)) { HUD.Log("Dog: he waits nearby"); break; }
                }
            }
            yield return new WaitForSeconds(1f);
        }

        // ------------------------------------------------------------------ e) guiding lamps

        GameObject lampsRoot;

        IEnumerator Lamps()
        {
            var p = Player; var map = FindAnyObjectByType<PhoneMap>(); var c = CityRuntime.LastCity;
            if (p == null || map == null || map.streets == null || map.streets.Length == 0) { yield return false; yield break; }
            var chain = FindDarkStreet(p.position, map, c);
            if (chain == null) { failReason = "no dead-end street chain nearby"; yield return false; yield break; }
            yield return true;

            lampsRoot = new GameObject("Guiding lamps"); var root = lampsRoot;
            // a lamp every ~9 m from the junction to the end, hanging over the street on a cable (Viennese style)
            var points = new List<Vector3>();
            float acc = 4f;
            for (int i = 1; i < chain.Count; i++)
            {
                Vector3 a = chain[i - 1], b = chain[i]; float seg = Vector3.Distance(a, b);
                while (acc <= seg) { points.Add(Vector3.Lerp(a, b, acc / seg)); acc += 9f; }
                acc -= seg;
            }
            if (points.Count == 0 || Vector3.Distance(points[points.Count - 1], chain[chain.Count - 1]) > 4f) points.Add(chain[chain.Count - 1]);
            var head = LitMat(new Color(0.2f, 0.2f, 0.2f), Color.black);
            var glow = LitMat(new Color(1f, 0.7f, 0.4f), new Color(1.2f, 0.7f, 0.3f));
            var lights = new List<(Light l, Renderer r, Vector3 pos)>();
            foreach (var pt in points)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube); Destroy(g.GetComponent<Collider>());
                g.name = "Lamp"; g.transform.SetParent(root.transform, false);
                g.transform.position = new Vector3(pt.x, 6f, pt.z); g.transform.localScale = new Vector3(0.4f, 0.16f, 0.4f);
                var r = g.GetComponent<MeshRenderer>(); r.sharedMaterial = head; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var lg = new GameObject("Light"); lg.transform.SetParent(g.transform, false); lg.transform.position = new Vector3(pt.x, 5.6f, pt.z);
                var l = lg.AddComponent<Light>(); l.type = LightType.Point; l.color = new Color(1f, 0.6f, 0.25f); l.range = 11f; l.intensity = 0f; l.shadows = LightShadows.None;
                lights.Add((l, r, pt));
            }
            // the end of the street: he may be waiting there
            bool wait = rng.NextDouble() < 0.5;
            Vector3 end = chain[chain.Count - 1];

            // wait for you to come near the start
            float t = 0f;
            while (Vector3.Distance(Player.position, chain[0]) > 22f) { t += Time.deltaTime; if (t > 40f) { yield return FadeLamps(root); lampsRoot = null; Destroy(head); Destroy(glow); yield break; } yield return null; }
            var hum = Source3D(chain[0], "Lamp hum");
            for (int i = 0; i < lights.Count; i++)
            {
                lights[i].l.intensity = 22f; lights[i].r.sharedMaterial = glow;
                hum.transform.position = new Vector3(lights[i].pos.x, 5.6f, lights[i].pos.z);
                hum.PlayOneShot(ProcAudio.LampOn, 0.9f);
                yield return new WaitForSeconds(0.9f);
            }
            if (wait && StalkerAI.Instance != null && StalkerAI.Instance.State == StalkerState.Dormant)
            {
                Vector3 back = (chain[chain.Count - 1] - chain[chain.Count - 2]); back.y = 0f;
                Vector3 at = end + back.normalized * 1.5f;
                // if (StalkerAI.Instance.BeginFrozen(at, EncounterType.Glimpse)) HUD.Log("Lamps: he waits at the end");   // GLIMPSE disabled (Alexander, Dec 10)
            }
            // stay lit while you're around
            t = 0f;
            while (t < 70f && Vector3.Distance(Player.position, end) < 70f) { t += Time.deltaTime; yield return null; }
            yield return FadeLamps(root);
            lampsRoot = null;
            Destroy(head); Destroy(glow);
        }

        IEnumerator FadeLamps(GameObject root)
        {
            if (root == null) yield break;
            var ls = root.GetComponentsInChildren<Light>();
            for (int i = ls.Length - 1; i >= 0; i--) { if (ls[i] != null) ls[i].enabled = false; yield return new WaitForSeconds(0.15f); }
            Destroy(root);
        }

        /// A street chain off your route, without lamps, leading from near you to a dead end (or the far end of the chain).
        List<Vector3> FindDarkStreet(Vector3 me, PhoneMap map, CityMesher.CityCtx c)
        {
            var key = new System.Func<Vector2, (int, int)>(v => (Mathf.RoundToInt(v.x * 2f), Mathf.RoundToInt(v.y * 2f)));
            var adj = new Dictionary<(int, int), List<Vector2>>();
            var pos = new Dictionary<(int, int), Vector2>();
            foreach (var s in map.streets)
            {
                Vector2 a = new Vector2(s.x, s.y), b = new Vector2(s.z, s.w);
                if ((a - b).sqrMagnitude < 0.01f) continue;
                var ka = key(a); var kb = key(b);
                if (!adj.TryGetValue(ka, out var la)) adj[ka] = la = new List<Vector2>();
                if (!adj.TryGetValue(kb, out var lb)) adj[kb] = lb = new List<Vector2>();
                la.Add(b); lb.Add(a); pos[ka] = a; pos[kb] = b;
            }
            var route = map.CurrentRoute;
            bool OnRoute(Vector2 q)
            {
                if (route == null) return false;
                for (int i = 1; i < route.Count; i++)
                {
                    Vector2 a = new Vector2(route[i - 1].x, route[i - 1].z), b = new Vector2(route[i].x, route[i].z);
                    Vector2 ab = b - a; float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
                    if ((a + ab * t - q).sqrMagnitude < 36f) return true;
                }
                return false;
            }
            bool Dark(Vector2 q)
            {
                if (c == null) return true;
                foreach (var l in c.lamps) if ((new Vector2(l.pos.x, l.pos.z) - q).sqrMagnitude < 36f) return false;   // no lamp right over it
                return true;
            }
            Vector2 me2 = new Vector2(me.x, me.z);
            var options = new List<List<Vector2>>();
            foreach (var kv in adj)
            {
                if (kv.Value.Count != 1) continue;                      // dead end
                Vector2 endP = pos[kv.Key];
                float dme = Vector2.Distance(endP, me2);
                if (dme < 20f || dme > 160f) continue;
                // walk back to the junction
                var chain = new List<Vector2> { endP };
                Vector2 prev = endP, cur = kv.Value[0];
                float len = Vector2.Distance(prev, cur);
                chain.Add(cur);
                int guard = 0;
                while (adj.TryGetValue(key(cur), out var nb) && nb.Count == 2 && guard++ < 40)
                {
                    Vector2 next = (nb[0] - prev).sqrMagnitude < 0.05f ? nb[1] : nb[0];
                    len += Vector2.Distance(cur, next); prev = cur; cur = next; chain.Add(cur);
                }
                if (len < 15f || len > 160f) continue;
                Vector2 junction = chain[chain.Count - 1];
                if (Vector2.Distance(junction, me2) > 70f) continue;
                bool ok = true;
                int lit = 0;
                for (int i = 0; i < chain.Count - 1 && ok; i++) { Vector2 m = (chain[i] + chain[i + 1]) * 0.5f; if (OnRoute(m)) ok = false; else if (!Dark(m)) lit++; }
                if (lit > (chain.Count - 1) / 2) ok = false;   // mostly dark
                if (!ok) continue;
                chain.Reverse();   // junction -> dead end
                options.Add(chain);
            }
            // seeded towns have almost no dead-end streets: then any side street off a junction near you (junction -> next junction)
            if (options.Count == 0)
                foreach (var kv in adj)
                {
                    if (kv.Value.Count < 3) continue;
                    Vector2 junction = pos[kv.Key];
                    float dj = Vector2.Distance(junction, me2);
                    if (dj < 10f || dj > 70f) continue;
                    foreach (var first in kv.Value)
                    {
                        var chain = new List<Vector2> { junction, first };
                        Vector2 prev = junction, cur = first; float len = Vector2.Distance(junction, first); int guard = 0;
                        while (adj.TryGetValue(key(cur), out var nb) && nb.Count == 2 && guard++ < 40)
                        {
                            Vector2 next = (nb[0] - prev).sqrMagnitude < 0.05f ? nb[1] : nb[0];
                            len += Vector2.Distance(cur, next); prev = cur; cur = next; chain.Add(cur);
                        }
                        if (len < 25f || len > 160f) continue;
                        if (Vector2.Distance(cur, me2) < Vector2.Distance(junction, me2)) continue;   // leads away from you
                        bool ok = true; int lit = 0;
                        for (int i = 0; i < chain.Count - 1 && ok; i++) { Vector2 m = (chain[i] + chain[i + 1]) * 0.5f; if (OnRoute(m)) ok = false; else if (!Dark(m)) lit++; }
                        if (ok && lit <= (chain.Count - 1) / 2) options.Add(chain);
                    }
                }
            if (options.Count == 0) return null;
            var pick = options[rng.Next(options.Count)];
            var res = new List<Vector3>();
            foreach (var v in pick)
            {
                Vector3 w = new Vector3(v.x, 0.2f, v.y);
                if (NavMesh.SamplePosition(w, out var h, 3f, NavMesh.AllAreas)) w = h.position;
                res.Add(w);
            }
            return res;
        }
    }
}

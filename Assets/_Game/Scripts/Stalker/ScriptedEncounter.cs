using UnityEngine;

namespace DontSayHello
{
    /// The real corner: he stands Frozen at this point (looking into the street). The first sighting is silent.
    /// Once you've seen him, looked away (for `lookAwayTime`) and look at him AGAIN, he chases you at once, at any distance.
    /// If you walk further than `releaseDistance` without looking back, he starts following you unseen meanwhile.
    /// Nothing else happens before it: until the first encounter is DONE (the chase starts, or it ends some other way)
    /// the director, echo steps, shadowing, waiting-ahead, lamp camping and the phone's ghost dot are all off
    /// (see FirstEncounterDone). The console command "reset" resets it and that flag.
    /// While he stands there you can walk up and say hello ([E] within `helloReach` m): "Hello?" ... "...". Once.
    /// Put it on an empty GameObject where he should stand (generated cities place one on the route; drag it to move him).
    public class ScriptedEncounter : MonoBehaviour
    {
        public static bool AnyActive => activeCount > 0;
        static int activeCount, gating;
        static bool firstDone;

        /// False until the first (scripted) encounter has resolved. Every other scare waits for this.
        /// True in scenes without a gating ScriptedEncounter.
        public static bool FirstEncounterDone => gating == 0 || firstDone;
        /// Is there a first encounter in this scene that holds everything else back (RunState.EventsUnlocked)?
        public static bool Gating => gating > 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { activeCount = 0; gating = 0; firstDone = false; }
        /// A new run: the first encounter has to happen again (activeCount/gating follow OnEnable/OnDisable). RunState.Reset.
        public static void ResetRun() { firstDone = false; }

        [Tooltip("The stalker. Empty = StalkerAI.Instance.")]
        public StalkerAI stalker;
        [Tooltip("Start the encounter when the scene starts.")]
        public bool startOnPlay = true;
        [Tooltip("You must have seen him before he can follow you.")]
        public bool requireSighting = true;
        [Tooltip("He starts following once you're this far from his corner (and not looking at him).")]
        public float releaseDistance = 16f;
        [Tooltip("Looking at him again after the first sighting starts the chase immediately (any distance).")]
        public bool chaseOnSecondLook = true;
        [Tooltip("You must have looked away this long (s) before the next look counts, so the first glance doesn't trigger it.")]
        public float lookAwayTime = 0.5f;
        [Tooltip("Nothing else (director, echo, lamp camping, ghost dot) happens until this encounter is done.")]
        public bool blocksEverythingUntilDone = true;
        [Header("Two-minute rule")]
        [Tooltip("After this many seconds of actually moving (not standing, console closed) without having met him, " +
                 "he is placed ahead of you on your phone route: at the next corner you're about to turn (out of view, " +
                 "near a lamp), or at the edge of the fog beside a wall. 0 = off (only the placed spot).")]
        public float firstEncounterMoveTime = 90f;
        [Tooltip("If you haven't seen him (on screen, in line of sight) this many seconds after he was placed, he is quietly placed again ahead on your route. 0 = off.")]
        public float unseenReplaceTime = 45f;
        public float UnseenTimer { get; private set; }
        [Tooltip("Corners this far ahead along the route are used (m).")]
        public Vector2 aheadRange = new Vector2(20f, 45f);
        public float MoveTimer { get; private set; }
        public bool DynamicallyPlaced { get; private set; }
        /// For the HUD debug overlay.
        public static string DebugLine { get; private set; } = "";

        [Header("Say hello")]
        [Tooltip("Walk up to him and press E: you say \"Hello?\", he says \"...\". He doesn't react. Once per encounter.")]
        public bool allowHello = true;
        [Tooltip("How close you must be (m).")]
        public float helloReach = 3f;
        [Tooltip("Sanity lost after his \"...\" (0 = none).")]
        public float helloSanityLoss = 3f;

        [Header("Staring him down")]
        [Tooltip("Looking at him without a break this long (s) makes him lunge: chase at close range, stinger, big sanity hit.")]
        public float stareLimit = 6f;
        [Tooltip("Extra sanity lost per second while you stare (ramps up to this).")]
        public float stareDrain = 6f;
        [Tooltip("Sanity lost when he lunges.")]
        public float lungeSanityLoss = 25f;
        [Tooltip("He lands this far in front of you (m).")]
        public float lungeDistance = 5f;
        public float StareTime { get; private set; }
        float glitchTimer;

        public bool Running { get; private set; }
        public bool Released { get; private set; }
        /// Armed but not standing anywhere yet: his spot had no NavMesh (the generator's spot is often far out, beyond the
        /// streamed area) or isn't on the route the phone is showing. He appears there once you come near along the
        /// phone's route, or the two-minute rule places him ahead of you on it. The encounter never just ends unseen.
        public bool Pending { get; private set; }
        float pendingCheck;
        bool seen; float awayTimer;

        void Start()
        {
            if (stalker == null) stalker = StalkerAI.Instance;
            if (startOnPlay) Begin();
        }

        void OnEnable() { if (blocksEverythingUntilDone) gating++; }

        void OnDisable()
        {
            SetRunning(false);
            if (blocksEverythingUntilDone) gating--;
        }

        void Awake()
        {
            if (allowHello && GetComponent<SayHello>() == null) gameObject.AddComponent<SayHello>();
        }

        public void Begin()
        {
            if (stalker == null) return;
            stalker.Despawn();
            Pending = !stalker.BeginFrozen(transform.position, EncounterType.Scripted);
            if (Pending) Debug.Log($"[ScriptedEncounter] Armed at {transform.position}, not spawned yet (no NavMesh there or out of the streamed area)");
            seen = false; Released = false; awayTimer = 0f; StareTime = 0f;
            firstDone = false;
            var hello = GetComponent<SayHello>();
            if (hello != null) hello.ResetHello();
            SetRunning(true);
            HUD.Log("Scripted encounter: he's on the corner");
        }

        public void ResetEncounter()
        {
            HUD.ShowMessage("Scripted encounter reset", 1f);
            Begin();
        }

        void SetRunning(bool on)
        {
            if (on == Running) return;
            Running = on;
            activeCount += on ? 1 : -1;
            if (!on && !firstDone) { firstDone = true; HUD.Log(RunState.FirstChaseStarted ? "First encounter done: everything else is unlocked" : "First encounter done (everything else still waits for the first chase)"); }
        }

        void Update()
        {
            if (!Running || stalker == null) { DebugLine = Running ? "" : (firstDone ? "First encounter: done" : ""); return; }
            UpdateMoveTimer();
            if (Pending) { UpdatePending(); return; }
            if (stalker.Encounter != EncounterType.Scripted || !stalker.Active) { SetRunning(false); return; }

            var p = PlayerController.Instance;
            if (p == null) return;
            if (chaseOnSecondLook && seen && (stalker.State == StalkerState.Frozen || stalker.State == StalkerState.FollowUnseen))
            {
                if (!stalker.IsSeen) awayTimer += Time.deltaTime;
                else if (awayTimer >= lookAwayTime)
                {
                    HUD.Log("Scripted encounter: you looked again, CHASE");
                    stalker.ForceChase();   // plays the chase stinger
                    SetRunning(false);
                    return;
                }
                else awayTimer = 0f;
            }
            if (stalker.IsSeen) seen = true;

            // staring him down: sanity drains harder and the screen glitches more, until he lunges
            if (stalker.IsSeen && stalker.State == StalkerState.Frozen)
            {
                StareTime += Time.deltaTime;
                float k = Mathf.Clamp01(StareTime / Mathf.Max(stareLimit, 0.1f));
                var san = p.GetComponent<Sanity>();
                if (san != null) san.Add(-stareDrain * k * k * Time.deltaTime);
                glitchTimer -= Time.deltaTime;
                if (k > 0.25f && glitchTimer <= 0f)
                {
                    glitchTimer = Mathf.Lerp(0.9f, 0.25f, k);
                    var g = FindAnyObjectByType<SanityGlitch>();
                    if (g != null) g.Burst(Mathf.Lerp(0.1f, 0.35f, k), Mathf.Lerp(0.2f, 0.9f, k));
                }
                if (StareTime >= stareLimit)
                {
                    HUD.Log("Scripted encounter: you stared too long, LUNGE");
                    if (san != null) san.Add(-Mathf.Min(lungeSanityLoss, Mathf.Max(0f, san.Value - 10f)));   // -25, but not straight into a blackout (that would take him away)
                    stalker.Lunge(lungeDistance);   // chase + stinger + jumpscare
                    SetRunning(false);
                    return;
                }
            }
            else StareTime = 0f;

            if (!Released && stalker.State == StalkerState.Frozen && (seen || !requireSighting) && !stalker.IsSeen
                && Vector3.Distance(p.transform.position, transform.position) > releaseDistance)
            {
                Released = true;
                stalker.StartFollowing();
                HUD.Log("Scripted encounter: he's following");
            }
        }

        // ------------------------------------------------------------------ two-minute rule

        void UpdateMoveTimer()
        {
            var p = PlayerController.Instance;
            if (p == null || seen) { DebugLine = seen ? "First encounter: seen" : ""; return; }
            bool ticking = !DevConsole.IsOpen && Time.timeScale > 0f;
            // not seen yet (on screen + line of sight): after unseenReplaceTime he quietly moves ahead on your route again
            if (ticking) UnseenTimer += Time.deltaTime;
            if (!DynamicallyPlaced && firstEncounterMoveTime > 0f && ticking && p.CurrentSpeed > 0.6f) MoveTimer += Time.deltaTime;
            DebugLine = DynamicallyPlaced
                ? $"First encounter: placed ahead, unseen {UnseenTimer:0}/{unseenReplaceTime:0} s"
                : $"First encounter: moving {MoveTimer:0}/{firstEncounterMoveTime:0} s, unseen {UnseenTimer:0}/{unseenReplaceTime:0} s";
            bool moveRule = !DynamicallyPlaced && firstEncounterMoveTime > 0f && MoveTimer >= firstEncounterMoveTime;
            bool unseenRule = unseenReplaceTime > 0f && UnseenTimer >= unseenReplaceTime;
            if (!moveRule && !unseenRule) return;
            if (stalker != null && stalker.IsSeen) return;   // never move him while he's on screen
            if (moveRule && !unseenRule && Vector3.Distance(p.transform.position, transform.position) < aheadRange.y + 10f) { DynamicallyPlaced = true; return; }
            if (!PlaceAhead()) UnseenTimer = unseenReplaceTime - 3f;   // retry in a few seconds
        }

        /// Not spawned yet: appear at the placed spot once it's near and on the route the phone shows (OFFICE or CIGS),
        /// with NavMesh under it. Otherwise the two-minute rule (UpdateMoveTimer) places him ahead on that route.
        void UpdatePending()
        {
            if (!Running || !Pending) return;
            pendingCheck -= Time.deltaTime;
            if (pendingCheck > 0f) return;
            pendingCheck = 1f;
            var p = PlayerController.Instance; if (p == null || stalker == null || stalker.IsSeen) return;
            Vector3 spot = transform.position;
            float d = Flat(spot - p.transform.position).magnitude;
            if (d > aheadRange.y + 60f || d < aheadRange.x) return;          // streamed and not right on top of you
            var map = FindAnyObjectByType<PhoneMap>();
            if (map != null && map.CurrentRoute != null && map.CurrentRoute.Count >= 2)
            {
                // on the route the phone shows, ahead of you
                float best = float.MaxValue; var r = map.CurrentRoute;
                for (int i = 1; i < r.Count; i++) best = Mathf.Min(best, DistToSeg(Flat(spot), Flat(r[i - 1]), Flat(r[i])));
                if (best > 15f) return;
            }
            if (!stalker.BeginFrozen(spot, EncounterType.Scripted)) return;
            Pending = false;
            UnseenTimer = 0f;
            HUD.Log("Scripted encounter: he's on the corner");
            Debug.Log($"[ScriptedEncounter] Spawned at the armed spot {spot}");
        }
        static float DistToSeg(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a; float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
            return (a + ab * t - p).magnitude;
        }

        /// Puts him ahead of the player on the phone route (console: "first place").
        public bool PlaceAhead()
        {
            var p = PlayerController.Instance;
            if (p == null || stalker == null) return false;
            var cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : p.transform.position + Vector3.up * 1.6f;
            if (TryFindSpot(p, eye, out var pos, out var face, out string how))
            {
                transform.SetPositionAndRotation(pos, face.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(face) : transform.rotation);
                EnsureLamp(pos, face);
                DynamicallyPlaced = true;
                Begin();
                MoveTimer = firstEncounterMoveTime;
                UnseenTimer = 0f;
                if (Pending) { UnseenTimer = unseenReplaceTime - 3f; Debug.Log("[ScriptedEncounter] Placed-ahead spot refused the spawn, trying again in a few seconds"); return false; }
                HUD.Log($"First encounter placed ahead ({how})");
                Debug.Log($"[ScriptedEncounter] Placed ahead at {pos} ({how})");
                return true;
            }
            Debug.Log("[ScriptedEncounter] No spot ahead found, trying again in a few seconds");
            MoveTimer = firstEncounterMoveTime - 3f;
            return false;
        }

        bool TryFindSpot(PlayerController p, Vector3 eye, out Vector3 pos, out Vector3 face, out string how)
        {
            pos = face = Vector3.zero; how = "";
            var map = FindAnyObjectByType<PhoneMap>();
            var route = new System.Collections.Generic.List<Vector3>();
            if (map != null) { map.PlanNow(); foreach (var q in map.CurrentRoute) route.Add(q); }
            if (route.Count < 2)
            {
                // no route: straight ahead along where you're walking
                Vector3 fwd = p.Velocity.sqrMagnitude > 0.5f ? p.Velocity : p.transform.forward; fwd.y = 0f; fwd.Normalize();
                route.Add(p.transform.position); route.Add(p.transform.position + fwd * 120f);
            }
            route[0] = p.transform.position;

            // 1) the next corner of the route 20-45 m ahead: a few metres into the street you turn into, on the inside of the turn
            float walked = 0f;
            for (int i = 1; i < route.Count - 1; i++)
            {
                walked += Flat(route[i] - route[i - 1]).magnitude;
                if (walked < aheadRange.x) continue;
                if (walked > aheadRange.y + 20f) break;
                Vector3 dIn = Flat(route[i] - route[i - 1]).normalized, dOut = Flat(route[i + 1] - route[i]).normalized;
                float turn = Vector3.SignedAngle(dIn, dOut, Vector3.up);
                if (Mathf.Abs(turn) < 35f) continue;
                float segLen = Flat(route[i + 1] - route[i]).magnitude;
                Vector3 inside = Vector3.Cross(Vector3.up, dOut) * (turn > 0f ? 1f : -1f);   // turning right -> right side
                foreach (float along in new[] { 10f, 14f, 7f })
                {
                    if (along > segLen - 2f) continue;
                    foreach (var side in new[] { inside, -inside })
                        if (WallSpot(route[i] + dOut * along, side, eye, out pos, out face)) { how = $"corner {walked:0} m ahead"; return true; }
                }
            }
            // 2) further along the route, at the edge of the fog, beside a wall
            var ps1 = PS1Camera.Instance;
            float edge = ps1 != null ? Mathf.Clamp(ps1.FogDistance(0.75f), 30f, 70f) : 50f;
            walked = 0f;
            for (int i = 1; i < route.Count; i++)
            {
                Vector3 a = route[i - 1], b = route[i]; float l = Flat(b - a).magnitude;
                if (walked + l >= edge)
                {
                    Vector3 dir = Flat(b - a).normalized;
                    Vector3 at = a + dir * (edge - walked);
                    Vector3 side = Vector3.Cross(Vector3.up, dir);
                    if (WallSpot(at, side, eye, out pos, out face) || WallSpot(at, -side, eye, out pos, out face)) { how = $"edge of the fog, {edge:0} m ahead"; return true; }
                    edge += 6f;   // try a bit further
                    if (edge > 90f) break;
                }
                walked += l;
            }
            return false;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// From a street point, find the wall on `side` and a spot just in front of it on the ground, out of the player's view.
        bool WallSpot(Vector3 street, Vector3 side, Vector3 eye, out Vector3 pos, out Vector3 face)
        {
            pos = face = Vector3.zero;
            Vector3 origin = new Vector3(street.x, eye.y, street.z);
            if (!Physics.Raycast(origin, side, out var wall, 14f, ~0, QueryTriggerInteraction.Ignore)) return false;
            if (Mathf.Abs(wall.normal.y) > 0.3f) return false;
            Vector3 p = wall.point + wall.normal * 0.6f;
            if (!Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out var ground, 6f, ~0, QueryTriggerInteraction.Ignore)) return false;
            p = ground.point;
            if (UnityEngine.AI.NavMesh.SamplePosition(p, out var nh, 1.5f, UnityEngine.AI.NavMesh.AllAreas)) p = nh.position;
            if (Physics.CheckCapsule(p + Vector3.up * 0.5f, p + Vector3.up * 1.6f, 0.3f, ~0, QueryTriggerInteraction.Ignore)) return false;
            // must be hidden from the player right now
            if (!Physics.Linecast(eye, p + Vector3.up * 1.5f, ~0, QueryTriggerInteraction.Ignore)) return false;
            pos = p;
            face = Flat(wall.normal).normalized;   // facing the street, back to the wall
            return true;
        }

        void EnsureLamp(Vector3 pos, Vector3 face)
        {
            foreach (var lv in FindObjectsByType<LampVisuals>(FindObjectsSortMode.None))
                if ((lv.transform.position - pos).sqrMagnitude < 9f * 9f) return;
            var go = new GameObject("First Encounter Light");
            go.transform.position = pos + face * 1.2f + Vector3.up * 4.8f;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point; l.range = 10f; l.intensity = 1.6f; l.color = new Color(1f, 0.72f, 0.4f); l.shadows = LightShadows.None;
        }

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(0f, 0f, 0f, 0.8f);
            Gizmos.DrawWireCube(transform.position + Vector3.up, new Vector3(0.6f, 2f, 0.6f));
            Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.25f);
            Gizmos.DrawWireSphere(transform.position, releaseDistance);
        }
    }
}

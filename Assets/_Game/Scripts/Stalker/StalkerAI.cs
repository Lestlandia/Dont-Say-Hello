using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;

namespace DontSayHello
{
    public enum StalkerState { Dormant, Frozen, FollowUnseen, Chase, Lost, Caught, Waiting, Shadowing }
    public enum EncounterType { None, Scripted, Glimpse, Deeper, Crossing, Behind, Emerge, WaitAhead, Shadow, Echo, LampCamp, StepOut, RightBehind }

    /// The stalker's brain. Put it on the shadow person (next to StalkerBillboard). Uses a NavMeshAgent
    /// (added automatically) so he never walks through buildings; the scene needs a NavMesh
    /// (NavMeshRuntimeBaker builds one at Play).
    ///
    /// States:
    ///  Dormant      - hidden, waiting for the StalkerDirector or a ScriptedEncounter.
    ///  Frozen       - stands dead still (the corner, an alley mouth...). Never moves while seen.
    ///                 Deeper / Emerge: seen for Seen Chase Delay -> Chase (per-variant flags). Glimpse: vanishes when you look away.
    ///  FollowUnseen - closes in ONLY while you're not looking; freezes the instant you see him.
    ///                 If you look back and he's within Chase Trigger Distance -> Chase.
    ///  Chase        - runs at you even while watched. Rubber-banded speed: tense but escapable.
    ///  Waiting      - stands in the middle of the street ahead of you. Looking doesn't make him vanish;
    ///                 only coming within Wait Approach Radius starts the chase.
    ///  Shadowing    - walks along the other side of the street at your pace, never closing in. Crossing towards
    ///                 him or staring too long starts the chase; after a while he walks off and is gone.
    ///  Lost         - you escaped (far + out of sight, or reached a SafeZone): he fades out -> Dormant.
    ///  Caught       - he touched you: sanity crash, respawn at the checkpoint, onCaught fires.
    [RequireComponent(typeof(StalkerBillboard))]
    [DisallowMultipleComponent]
    public class StalkerAI : MonoBehaviour
    {
        public static StalkerAI Instance { get; private set; }

        [Header("Follow unseen")]
        [Tooltip("Walking speed while closing in unseen (m/s).")]
        public float followSpeed = 4f;
        [Tooltip("He stops closing in at this distance behind you (m).")]
        public float followDistance = 7f;
        [Tooltip("Seeing him closer than this while he follows starts the chase (m).")]
        public float chaseTriggerDistance = 16f;

        [Header("Chase (rubber band)")]
        [Tooltip("Speed when he's close (player sprint = 6, walk = 3). Sprinting pulls away from him.")]
        public float chaseSpeedNear = 5.0f;
        [Tooltip("Speed when he's far behind and can see you, so he keeps up.")]
        public float chaseSpeedFar = 6.3f;
        [Tooltip("Speed when he has lost line of sight (searching). Breaking line of sight around corners is how you escape.")]
        public float chaseSpeedNoSight = 4.2f;
        [Tooltip("Distance (m) at which he uses the 'far' speed.")]
        public float chaseFarDistance = 18f;
        [Tooltip("Closer than this = caught (m).")]
        public float catchDistance = 1.1f;
        [Header("Giving up")]
        [Tooltip("Each time you break his line of sight during a chase, this is the chance (0-1) that he gives up. One roll per break.")]
        [Range(0f, 1f)] public float despawnChance = 0.333f;
        [Tooltip("His line of sight must be broken this long (s) before it counts as a break (stops poles/edges from causing rolls).")]
        public float losLostDelay = 1f;
        [Tooltip("He always gives up when you get further away than this (m).")]
        public float giveUpDistance = 30f;
        [Tooltip("How long (s) he takes to dissolve into the fog when he gives up.")]
        public float fadeOutTime = 1.2f;

        [Header("Director encounters (alley / doorway / corner)")]
        [Tooltip("Glimpse: chase once you've seen him? (off = he vanishes when you look away)")]
        public bool glimpseChases = false;
        [Tooltip("Deeper: chase once you've seen him (any distance)?")]
        public bool deeperChases = true;
        [Tooltip("Emerge: chase once you've seen him (any distance)?")]
        public bool emergeChases = true;
        [Tooltip("You must see him this long (s) before he runs, so you register him first.")]
        public float seenChaseDelay = 0.5f;

        [Header("Waiting ahead (middle of the street)")]
        [Tooltip("Coming closer than this (with a clear line to him) starts the chase (m).")]
        public float waitApproachRadius = 12f;
        [Tooltip("He quietly vanishes (while you're not looking) once you're this far away (m)...")]
        public float waitVanishDistance = 70f;
        [Tooltip("...or after this long (s).")]
        public float waitMaxLifetime = 180f;

        [Header("Shadowing (other side of the street)")]
        [Tooltip("How far behind level with you he walks (m).")]
        public float shadowLag = 3f;
        [Tooltip("Getting this close to him (crossing over) starts the chase (m).")]
        public float shadowChaseDistance = 6f;
        [Tooltip("Looking at him this long without a break (s) starts the chase.")]
        public float shadowStareTime = 4f;
        [Tooltip("How long he shadows you before walking off (s, random between).")]
        public float shadowMinDuration = 30f, shadowMaxDuration = 60f;
        [Tooltip("Play a stinger when you first notice him shadowing (the chase always gets one).")]
        public bool shadowStingerOnSight = false;

        [Tooltip("Alley encounters you never spotted vanish once you're this far away (m).")]
        public float unseenVanishDistance = 45f;

        [Header("Look detection")]
        [Tooltip("Max distance at which you can see him (match the fog, ~30-35 m).")]
        public float sightDistance = 34f;
        [Tooltip("Spawn guard: a spot counts as in view if any body point is inside the screen plus this border (viewport units).")]
        [Range(0f, 0.3f)] public float spawnScreenPad = 0.04f;
        [Tooltip("Seconds on screen before it counts as a sighting (0 = the first frame with enough pixels). New name, so the old 0.12 s saved in the scene no longer applies.")]
        public float sightHold = 0f;
        [Tooltip("He counts as seen as soon as this many pixels of his silhouette are on screen (at the game's low render resolution), not hidden by walls.")]
        public int seenPixels = 3;
        [Tooltip("What blocks line of sight (walls, parked cars...). 'Ignore Raycast' objects never block.")]
        public LayerMask occluders = Physics.DefaultRaycastLayers;
        [Tooltip("Colliders thinner than this (m, e.g. lamp poles, sign posts) never hide him.")]
        public float thinOccluderSize = 0.5f;

        [Header("Sanity")]
        [Tooltip("Sanity lost per second while you can see him.")]
        public float seenDrain = 2f;
        [Tooltip("Sanity lost per second during a chase.")]
        public float chaseDrain = 3.5f;
        [Tooltip("Sanity lost when he catches you.")]
        public float caughtSanityLoss = 40f;

        [Header("Respawn")]
        [Tooltip("Where you respawn when caught. Empty = where the player started.")]
        public Transform checkpoint;
        [Tooltip("Message when caught.")]
        public string caughtMessage = "...";

        [Header("Audio (empty = generated placeholder)")]
        [Tooltip("Jumpscare stingers. One is picked at random (never the same twice in a row). Empty in the editor = filled from Assets/_Game/Audio/SFX/stinger*.")]
        public AudioClip[] stingers;
        [Tooltip("Play a stinger when you spot him in an encounter.")]
        public bool stingerOnSpotted = true;
        [Tooltip("Play a stinger when the chase starts.")]
        public bool stingerOnChaseStart = true;
        [Range(0f, 1f)] public float stingerVolume = 0.9f;
        [Tooltip("Footsteps behind you while he follows unseen.")]
        public AudioClip[] footstepsBehind;
        [Tooltip("Use generated placeholder sounds when the slots above are empty.")]
        public bool usePlaceholderAudio = true;

        [Header("Events")]
        public UnityEvent onSpotted;
        public UnityEvent onChaseStart;
        public UnityEvent onCaught;
        public UnityEvent onLost;

        public StalkerState State { get; private set; } = StalkerState.Dormant;
        public EncounterType Encounter { get; private set; }
        public bool EverSeen => everSeen;
        public bool IsSeen { get; private set; }
        public float DistanceToPlayer { get; private set; }
        public bool Active => State != StalkerState.Dormant;

        StalkerBillboard look;
        NavMeshAgent agent;
        AudioSource stingerSrc, stepSrc;
        float seenTimer, unseenTimer, stateTimer, stepTimer, seenFor, chaseStuckTimer, chaseRepath, reachCheck;
        bool lastReach = true;
        bool losRolled;
        /// Seconds his line of sight to you has been broken (chase only).
        public float LosLostTimer => unseenTimer;
        /// Result of the last give-up roll, for the debug overlay.
        public string LastGiveUpRoll { get; private set; } = "-";
        bool spottedThisEncounter, everSeen, stungThisEncounter, silentEncounter;
        Vector3 moveTarget; bool hasMoveTarget;
        Vector3 playerStart; Quaternion playerStartRot;
        bool chaseOnProximity; float proximityTrigger;

        void Awake()
        {
            Instance = this;
#if UNITY_EDITOR
            AutoFillStingers();
#endif
            if (GameAssets.Empty(stingers) && GameAssets.Get() != null && !GameAssets.Empty(GameAssets.Get().stingers))
                stingers = GameAssets.Get().stingers;   // builds
            look = GetComponent<StalkerBillboard>();
            stingerSrc = gameObject.AddComponent<AudioSource>();
            stingerSrc.playOnAwake = false; stingerSrc.spatialBlend = 0f;
            stepSrc = gameObject.AddComponent<AudioSource>();
            stepSrc.playOnAwake = false; stepSrc.spatialBlend = 1f; stepSrc.minDistance = 2f; stepSrc.maxDistance = 30f;
            if (usePlaceholderAudio)
            {
                if (stingers == null || stingers.Length == 0) stingers = new[] { StalkerAudio.MakeStinger() };
                if (footstepsBehind == null || footstepsBehind.Length == 0) footstepsBehind = new[] { StalkerAudio.MakeStep(1), StalkerAudio.MakeStep(2) };
            }
            look.SetVisible(false);
            // no hitches on his first appearance: audio decoded now, not on the first stinger
            AudioPrewarm.Load(stingers);
            AudioPrewarm.Load(footstepsBehind);
        }

        void Start()
        {
            var p = PlayerController.Instance;
            if (p != null) { playerStart = p.transform.position; playerStartRot = p.transform.rotation; }
            Agent().enabled = false;          // create the NavMeshAgent now instead of on the first spawn
            StartCoroutine(PrewarmLook());
        }

        /// Renders him once into a tiny offscreen texture at load, so the GPU builds his shader's pipeline now
        /// instead of stalling the frame he first appears (alley glimpse, jumpscare).
        System.Collections.IEnumerator PrewarmLook()
        {
            yield return null;   // the billboard builds its quad in Start
            var main = Camera.main;
            if (main == null || look == null || Active) yield break;
            var go = new GameObject("Stalker prewarm camera");
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(main);
            var rt = new RenderTexture(16, 16, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            go.transform.position = transform.position + transform.forward * 3f + Vector3.up * 1.2f;
            go.transform.LookAt(transform.position + Vector3.up * 1f);
            look.SetVisible(true);
            cam.Render();
            if (!Active) look.SetVisible(false);
            cam.targetTexture = null;
            Destroy(go);
            rt.Release(); Destroy(rt);
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        // ================================================================ public API (director / scripted)

        /// Appear at a spot and stand still (Glimpse, Deeper, Scripted corner).
        public bool BeginFrozen(Vector3 position, EncounterType type)
        {
            if (!Spawn(position, type)) return false;
            SetState(StalkerState.Frozen);
            return true;
        }

        /// Appear and follow unseen (Behind).
        public bool BeginFollow(Vector3 position, EncounterType type)
        {
            if (!Spawn(position, type)) return false;
            SetState(StalkerState.FollowUnseen);
            return true;
        }

        /// Appear and walk to a point, ignoring the player (Crossing), then vanish. If `thenFreeze`, stand there instead (Emerge).
        public bool BeginWalk(Vector3 from, Vector3 to, EncounterType type, bool thenFreeze, float proximityChase = 0f)
        {
            if (!Spawn(from, type)) return false;
            SetState(StalkerState.Frozen);
            moveTarget = to; hasMoveTarget = true;
            freezeAfterWalk = thenFreeze;
            chaseOnProximity = proximityChase > 0f; proximityTrigger = proximityChase;
            return true;
        }
        bool freezeAfterWalk;

        /// Stand in the middle of the street ahead of you (Waiting ahead).
        public bool BeginWaiting(Vector3 position)
        {
            if (!Spawn(position, EncounterType.WaitAhead)) return false;
            SetState(StalkerState.Waiting);
            return true;
        }

        /// Walk along the other side of the street (line a-b = the street's centre line).
        public bool BeginShadow(Vector3 position, Vector3 streetA, Vector3 streetB)
        {
            if (!Spawn(position, EncounterType.Shadow)) return false;
            shadowA = streetA; shadowB = streetB;
            shadowDuration = Random.Range(shadowMinDuration, shadowMaxDuration);
            shadowLeaving = false; shadowLeaveTimer = 0f;
            SetState(StalkerState.Shadowing);
            return true;
        }
        Vector3 shadowA, shadowB, shadowLeaveDir; float shadowDuration, shadowLeaveTimer; bool shadowLeaving;

        /// Step Out: hidden just inside a spawn point until ReleaseStepOut(), then he walks out across your path at walking pace.
        /// The moment you see him: stinger + jumpscare, he stops for 0.5-1 s, then the chase starts.
        public bool BeginStepOut(Vector3 hidden, Vector3 to)
        {
            if (!Spawn(hidden, EncounterType.StepOut)) return false;
            SetState(StalkerState.Frozen);
            stepOutTo = to; StepOutPhase = 0; stepOutPause = 0f; stepOutSpottedEarly = false;
            return true;
        }
        /// 0 = hiding, 1 = walking out, 2 = seen (pause before the chase).
        public int StepOutPhase { get; private set; }
        public void ReleaseStepOut(Vector3? to = null) { if (Active && Encounter == EncounterType.StepOut && StepOutPhase == 0) { if (to.HasValue) stepOutTo = to.Value; StepOutPhase = 1; } }
        Vector3 stepOutTo; float stepOutPause, catchGraceUntil; bool stepOutSpottedEarly;
        /// While he walks out: keep steering him to this spot (the director keeps it in front of you).
        public void SetStepOutTarget(Vector3 to) { if (StepOutPhase == 1) stepOutTo = to; }

        void UpdateStepOut()
        {
            var a = Agent();
            // spotted inside the alley from far away (looking straight down it): he stays frozen while watched and never
            // vanishes (no Glimpse rule in Step Out: it works on its own); he still steps out when you come close (the
            // director's 4-8 m release, or seen from 7-12 m below)
            if (StepOutPhase == 0 && IsSeen && DistanceToPlayer > 12f) { a.isStopped = true; return; }
            // walking out: the scare waits until he's right in front of you (or has stopped in your path)
            // seen inside from 7-12 m: no reveal yet, he steps straight out into your path and the scare comes up close
            if (StepOutPhase == 0 && IsSeen && DistanceToPlayer > 7f) { StepOutPhase = 1; HUD.Log("Step Out: seen inside, stepping out"); }
            bool outInFront = StepOutPhase == 1 && (DistanceToPlayer < 7f || (!a.pathPending && a.remainingDistance < 0.5f));
            if (IsSeen && (StepOutPhase == 0 || outInFront))
            {
                StepOutPhase = 2; stepOutPause = Random.Range(0.5f, 1f);
                noLoseUntil = Time.time + stepOutPause + 3.5f;   // he stays: no give-up roll and no blackout right after the scare
                Blackout.NoBlackoutUntil = Mathf.Max(Blackout.NoBlackoutUntil, noLoseUntil);
                a.isStopped = true; a.velocity = Vector3.zero;
                if (!stungThisEncounter && DistanceToPlayer < 3f) { stungThisEncounter = true; PlayStinger(); }   // right in your face but cut by the screen edge: still the scare
                HUD.Log("Step Out: seen");
                return;
            }
            if (StepOutPhase == 1)
            {
                a.speed = 4f; a.isStopped = false;   // quick steps: he has to land right in front of you
                a.SetDestination(stepOutTo);
                if (!a.pathPending && a.remainingDistance < 0.3f) a.isStopped = true;   // out in the open: stands until you look
                if (Flat(transform.position - PlayerController.Instance.transform.position).magnitude < graceHoldDistance + 0.25f) { a.isStopped = true; a.velocity = Vector3.zero; KeepOffPlayer(a, PlayerController.Instance.transform.position, graceHoldDistance); }   // never through you
                return;
            }
            if (StepOutPhase == 2)
            {
                a.isStopped = true;
                KeepOffPlayer(a, PlayerController.Instance.transform.position, graceHoldDistance);   // you keep walking: he stays in front, never inside the camera
                stepOutPause -= Time.deltaTime;
                if (stepOutPause <= 0f) { catchGraceUntil = Time.time + 1f; StartChase(); }   // 1 s to turn and run: he starts 3-5 m away
                return;
            }
            a.isStopped = true;
        }

        /// Switch a frozen stalker to following unseen (used by ScriptedEncounter when you walk away).
        public void StartFollowing() { if (State == StalkerState.Frozen) SetState(StalkerState.FollowUnseen); }

        public void ForceChase()
        {
            if (State == StalkerState.Dormant)
            {
                var p = PlayerController.Instance;
                if (p == null) return;
                // behind you, out of view; never at your own position (the old fallback put him on top of you)
                bool ok = false;
                // straight behind first, then fanning out to the sides; snapped onto the NavMesh (behind you is often a building)
                foreach (float ang in new[] { 0f, 25f, -25f, 50f, -50f, 80f, -80f })
                {
                    foreach (float dist in new[] { 20f, 28f, 36f, 14f })
                    {
                        Vector3 q = p.transform.position - Quaternion.Euler(0f, ang, 0f) * p.transform.forward * dist;
                        if (!NavMesh.SamplePosition(q, out var h, 6f, NavMesh.AllAreas) || !Reaches(h.position, p.transform.position)) continue;
                        if (Spawn(h.position, EncounterType.Behind)) { ok = true; break; }
                    }
                    if (ok) break;
                }
                if (!ok) return;
            }
            StartChase();
        }

        // ---------------------------------------------------------------- Right Behind (you look back: he is right there)

        [Header("Right Behind (look back: he's at breathing distance)")]
        [Tooltip("Right Behind: how long he stays in your face before the chase starts (s).")] public float rightBehindHold = 0.8f;
        [Tooltip("Right Behind: the keep-off distance while he holds (m); you can't walk into his sprite.")] public float rightBehindKeepOff = 0.65f;
        [Tooltip("Right Behind: sanity lost at the reveal (never straight into a blackout).")] public float rightBehindSanityLoss = 25f;
        [Tooltip("Right Behind: if your turn never lands on him within this time, he's quietly removed unseen (s).")] public float rightBehindRevealTimeout = 1.5f;
        float rightBehindSpawnedAt;
        AudioSource breathSrc;

        /// Placed mid-turn, out of view, 0.6-0.8 m behind your back (the director checks the spot). Close breath at once;
        /// when your view lands on him: stinger + red hit + sanity loss, he holds ~1 s in your face, then the chase
        /// (1 s no-catch grace, no give-up roll for the first seconds). Never vanishes once seen.
        public bool BeginRightBehind(Vector3 position)
        {
            if (Active) return false;
            if (!NavMesh.SamplePosition(position, out var hit, 0.3f, NavMesh.AllAreas)) { LastRejected = $"RightBehind at {position:F0}: no NavMesh"; return false; }
            if (CanPlayerSee(hit.position)) { LastRejected = $"RightBehind at {position:F0}: in your view"; return false; }
            Encounter = EncounterType.RightBehind;
            spottedThisEncounter = false; everSeen = false; prevSeen = false; seenFor = 0f; silentEncounter = false;
            stungThisEncounter = true;   // the reveal plays its own (forced) stinger; no second one from the 'fully visible' rule
            seenTimer = 0f; unseenTimer = 0f; nextSightAt = 0f; nextFullCheckAt = 0f; shadowRepath = 0f;
            hasMoveTarget = false; chaseOnProximity = false;
            var a = Agent(); a.enabled = true;
            if (!a.Warp(hit.position)) transform.position = hit.position;
            a.isStopped = true; a.velocity = Vector3.zero;
            look.ResetMotion();
            look.SetVisible(true);
            SetState(StalkerState.Frozen);
            rightBehindSpawnedAt = Time.time;
            if (breathSrc == null) { breathSrc = gameObject.AddComponent<AudioSource>(); breathSrc.playOnAwake = false; breathSrc.spatialBlend = 0.6f; breathSrc.minDistance = 1f; breathSrc.maxDistance = 6f; breathSrc.loop = false; }
            breathSrc.clip = ProcAudio.Breathing; breathSrc.volume = 1f; breathSrc.pitch = 0.85f; breathSrc.time = 0f; breathSrc.Play();   // placeholder clip (procedural)
            Debug.Log($"[StalkerAI] Right Behind: placed {Flat(hit.position - PlayerController.Instance.transform.position).magnitude:0.00} m behind you");
            return true;
        }

        void UpdateRightBehind(Vector3 pp)
        {
            var a = Agent(); a.isStopped = true; a.velocity = Vector3.zero;
            KeepOffPlayer(a, pp, rightBehindKeepOff);
            if (IsSeen)
            {
                PlayStinger();   // forced: at this distance his sprite is partly off screen, so the 'fully visible' rule would never fire
                var san = PlayerController.Instance.GetComponent<Sanity>();
                if (san != null) san.Add(-Mathf.Min(rightBehindSanityLoss, Mathf.Max(0f, san.Value - 10f)));   // like the stare lunge: not straight into a blackout
                lungeHoldUntil = Time.time + rightBehindHold;
                noLoseUntil = lungeHoldUntil + 3.5f;
                Blackout.NoBlackoutUntil = Mathf.Max(Blackout.NoBlackoutUntil, lungeHoldUntil + lungeNoBlackout);
                HUD.Log("Right Behind: seen");
                Debug.Log($"[StalkerAI] Right Behind: seen at {DistanceToPlayer:0.00} m, chase in {rightBehindHold:0.0}s");
                return;
            }
            if (Time.time - rightBehindSpawnedAt > rightBehindRevealTimeout)
            {
                HUD.Log("Right Behind: you didn't turn far enough, removed unseen");
                Debug.Log("[StalkerAI] Right Behind: never seen, removed unseen");
                if (breathSrc != null) breathSrc.Stop();
                Despawn();
            }
        }

        /// Jump at you (first-encounter stare punishment): he is suddenly right in your face (~1 m in front, filling the view),
        /// stinger + red jumpscare, holds there ~1 s, then the chase starts from that spot with a 1 s no-catch grace.
        /// Nothing removes him during the hold and the first seconds of that chase (no give-up roll, no blackout).
        public void Lunge(float toDistance)
        {
            var p = PlayerController.Instance;
            if (p == null || State == StalkerState.Dormant) { ForceChase(); return; }
            Vector3 pp = p.transform.position;
            Vector3 fwd = Flat(p.transform.forward); if (fwd.sqrMagnitude < 1e-4f) fwd = Flat(transform.position - pp);
            fwd.Normalize();
            Vector3 at = pp + fwd * lungeFaceDistance;
            if (!NavMesh.SamplePosition(at, out var hit, 0.8f, NavMesh.AllAreas) || Flat(hit.position - pp).magnitude < 0.7f)
            {
                Vector3 dir = Flat(transform.position - pp).normalized;   // fallback: on his own line towards you
                at = pp + dir * (lungeFaceDistance + 0.2f);
                if (!NavMesh.SamplePosition(at, out hit, 1.2f, NavMesh.AllAreas)) hit.position = at;
            }
            var a = Agent(); if (!a.Warp(hit.position)) transform.position = hit.position;
            a.isStopped = true; a.velocity = Vector3.zero;
            look.ResetMotion();
            hasMoveTarget = false; chaseOnProximity = false;
            PlayStinger();   // + red jumpscare
            lungeHoldUntil = Time.time + lungeHold;
            noLoseUntil = lungeHoldUntil + 2.5f;
            Blackout.NoBlackoutUntil = lungeHoldUntil + lungeNoBlackout;   // staring + the lunge leave sanity near 0: a blackout now would take him away
            Debug.Log($"[StalkerAI] Lunge: {Flat(transform.position - pp).magnitude:0.0} m in front of you, chase in {lungeHold:0.0}s");
        }
        /// He has no collider, so the player can walk straight into him; at under ~0.5 m the camera is inside his sprite
        /// and he seems to vanish. Keep him at least `min` metres off, pushed back along your line to him.
        void KeepOffPlayer(NavMeshAgent a, Vector3 pp, float min)
        {
            Vector3 d = Flat(transform.position - pp);
            float dist = d.magnitude;
            if (dist >= min) return;
            Vector3 dir = dist > 0.05f ? d / dist : Flat(PlayerController.Instance.transform.forward).normalized;
            Vector3 want = pp + dir * min;
            if (NavMesh.SamplePosition(want, out var h, 0.6f, NavMesh.AllAreas) && Flat(h.position - pp).magnitude > dist)
            { if (a.enabled && a.isOnNavMesh) a.Warp(h.position); else transform.position = h.position; }
        }

        [Tooltip("Stare lunge: how far in front of you he lands (m).")] public float lungeFaceDistance = 1.0f;
        [Tooltip("Stare lunge: how long he stays in your face before the chase starts (s).")] public float lungeHold = 1.0f;
        [Tooltip("Stare lunge: no-catch grace when the chase starts (s): he runs at once, this is the time to turn and run (0.5 s was a certain death from 1 m).")] public float lungeTurnGrace = 1f;   // renamed from lungeChaseGrace: a cached build kept that one at its old 0.5 s
        [Tooltip("Stare lunge: no blackout for this long after the chase starts (s), even at 0 sanity.")] public float lungeNoBlackout = 12f;
        float lungeHoldUntil = -1f, noLoseUntil = -1f;
        public bool LungeHolding => lungeHoldUntil > 0f;

        /// Player reached a SafeZone.
        public void PlayerSafe() { if (State == StalkerState.Chase || State == StalkerState.FollowUnseen || State == StalkerState.Shadowing || State == StalkerState.Waiting) { LastGiveUpRoll = "safe zone"; noLoseUntil = -1f; Lose(); } }

        public void Despawn()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (State != StalkerState.Dormant) Debug.Log($"[StalkerAI] despawn ({State}, {Encounter})\n{System.Environment.StackTrace}");
#endif
            lungeHoldUntil = -1f; noLoseUntil = -1f;
            if (breathSrc != null && breathSrc.isPlaying) breathSrc.Stop();
            SetState(StalkerState.Dormant);
            Encounter = EncounterType.None;
            look.SetVisible(false);
            look.SetDissolve(0f);
            if (agent != null) agent.enabled = false;
            hasMoveTarget = false; chaseOnProximity = false;
        }

        // ================================================================ update

        void Update()
        {
            var player = PlayerController.Instance;
            if (player == null || State == StalkerState.Dormant) { IsSeen = false; return; }
            Vector3 pp = player.transform.position;
            DistanceToPlayer = Vector3.Distance(transform.position, pp);
            stateTimer += Time.deltaTime;

            UpdateSight();
            bool justSeen = IsSeen && !prevSeen;
            prevSeen = IsSeen;
            if (IsSeen) everSeen = true;
            if (justSeen && !spottedThisEncounter && State != StalkerState.Chase)
            {
                spottedThisEncounter = true;
                GameStats.sightings++;
                // the very first time you ever see him (standing still) is silent; the first chase start still gets one
                if (!everSpottedGlobal) { everSpottedGlobal = true; silentEncounter = true; }
                HUD.Log($"Stalker spotted ({Encounter})");
                onSpotted?.Invoke();
            }
            // the sighting stinger waits until you can see him fully (whole sprite on screen, ~90% unhidden, at any
            // distance, fog ignored); the 3-pixel 'seen' above still drives everything else
            if (!stungThisEncounter && everSeen && !silentEncounter && State != StalkerState.Chase && stingerOnSpotted
                && (Encounter != EncounterType.Shadow || shadowStingerOnSight) && FullyVisibleThrottled())
            {
                stungThisEncounter = true; PlayStinger(); HUD.Log($"Stinger: fully visible ({Encounter})");
            }

            var sanity = player.GetComponent<Sanity>();
            if (sanity != null)
            {
                if (State == StalkerState.Chase) sanity.Add(-chaseDrain * Time.deltaTime);
                else if (IsSeen) sanity.Add(-seenDrain * Time.deltaTime);
            }

            if (Encounter == EncounterType.RightBehind && State == StalkerState.Frozen && lungeHoldUntil <= 0f) { UpdateRightBehind(pp); return; }
            if (lungeHoldUntil > 0f)
            {
                var la = Agent(); la.isStopped = true; la.velocity = Vector3.zero;
                KeepOffPlayer(la, pp, Encounter == EncounterType.RightBehind ? rightBehindKeepOff : lungeFaceDistance);   // walking into him must not take you through him (he has no collider)
                if (Time.time >= lungeHoldUntil) { lungeHoldUntil = -1f; catchGraceUntil = Time.time + lungeTurnGrace; if (breathSrc != null) breathSrc.Stop(); StartChase(); Debug.Log("[StalkerAI] Lunge: chase"); }
                return;
            }
            // Deeper / Emerge: being seen = chase. Glimpse just vanishes when you look away; the scripted corner has its own rule.
            seenFor = IsSeen ? seenFor + Time.deltaTime : 0f;
            if (ChasesWhenSeen(Encounter) && (State == StalkerState.Frozen || State == StalkerState.FollowUnseen)
                && seenFor >= seenChaseDelay)
            {
                StartChase();
                return;
            }

            if (Encounter == EncounterType.StepOut && State == StalkerState.Frozen) { UpdateStepOut(); return; }

            switch (State)
            {
                case StalkerState.Frozen: UpdateFrozen(pp); break;
                case StalkerState.FollowUnseen: UpdateFollow(pp); break;
                case StalkerState.Waiting: UpdateWaiting(pp); break;
                case StalkerState.Shadowing: UpdateShadow(player, pp); break;
                case StalkerState.Chase: UpdateChase(player, pp); break;
                case StalkerState.Lost:
                    // gave up: stand still and dissolve into the fog
                    look.SetDissolve(Mathf.Clamp01(stateTimer / Mathf.Max(fadeOutTime, 0.01f)));
                    if (stateTimer >= fadeOutTime) Despawn();
                    break;
            }
        }
        bool prevSeen;

        void UpdateFrozen(Vector3 pp)
        {
            if (hasMoveTarget)
            {
                // scripted walk (Crossing / Emerge): moves even while seen
                Agent().speed = 1.5f;
                Agent().isStopped = false;
                Agent().SetDestination(moveTarget);
                if (!agent.pathPending && agent.remainingDistance < 0.4f)
                {
                    hasMoveTarget = false;
                    agent.isStopped = true;
                    if (!freezeAfterWalk) { Despawn(); return; }
                }
                return;
            }
            if (agent != null && agent.enabled) agent.isStopped = true;

            if (chaseOnProximity && DistanceToPlayer < proximityTrigger && IsSeen) { StartChase(); return; }

            // Glimpse / Deeper / Emerge: once you've seen him and look away, he's gone.
            bool vanishOnLookAway = Encounter == EncounterType.Glimpse || Encounter == EncounterType.Deeper || Encounter == EncounterType.Emerge;
            if (vanishOnLookAway && everSeen && !IsSeen) { Despawn(); return; }
            // never spotted: give up once you've walked well past (or after a long time)
            if (vanishOnLookAway && !everSeen && (DistanceToPlayer > unseenVanishDistance || stateTimer > 120f)) { Despawn(); return; }
        }

        void UpdateWaiting(Vector3 pp)
        {
            if (agent != null && agent.enabled) agent.isStopped = true;
            if (DistanceToPlayer < waitApproachRadius && ClearLine(transform.position + Vector3.up * 1.6f, pp + Vector3.up * 1.6f)) { StartChase(); return; }
            if (!IsSeen && (DistanceToPlayer > waitVanishDistance || stateTimer > waitMaxLifetime)) Despawn();
        }

        void UpdateShadow(PlayerController player, Vector3 pp)
        {
            var a = Agent();
            if (DistanceToPlayer < shadowChaseDistance || seenFor >= shadowStareTime) { StartChase(); return; }

            Vector3 d = Flat(shadowB - shadowA); float len = d.magnitude; d /= Mathf.Max(len, 0.01f);
            Vector3 n = new Vector3(d.z, 0f, -d.x);
            Vector3 rel = Flat(pp - shadowA);
            float along = Vector3.Dot(rel, d), lateral = Vector3.Dot(rel, n);
            Vector3 walkDir = Vector3.Dot(Flat(player.transform.forward), d) >= 0f ? d : -d;

            if (!shadowLeaving && (stateTimer > shadowDuration || Mathf.Abs(lateral) > 14f || along < -6f || along > len + 6f))
            {
                // he turns off and walks away; gone once you're not looking
                shadowLeaving = true; shadowLeaveDir = Random.value < 0.5f ? walkDir : n * -Mathf.Sign(lateral == 0f ? 1f : lateral);
            }
            if (shadowLeaving)
            {
                shadowLeaveTimer += Time.deltaTime;
                a.speed = 1.6f; a.isStopped = false;
                shadowRepath -= Time.deltaTime;
                if (shadowRepath <= 0f) { shadowRepath = 0.2f; a.SetDestination(SampleNav(transform.position + shadowLeaveDir * 6f, transform.position)); }
                if ((!IsSeen && shadowLeaveTimer > 1.5f) || shadowLeaveTimer > 20f) Despawn();
                return;
            }

            // mirror you across the street's centre line, a little behind
            float mirrored = -Mathf.Sign(lateral == 0f ? 1f : lateral) * Mathf.Max(Mathf.Abs(lateral), 4f);
            Vector3 target = shadowA + d * along + n * mirrored - walkDir * shadowLag;
            target.y = pp.y;
            target = SampleNav(target, transform.position);
            float gap = Flat(target - transform.position).magnitude;
            if (gap > 0.5f)
            {
                a.isStopped = false;
                a.speed = Mathf.Clamp(player.CurrentSpeed * 1.05f + gap * 0.4f, 0.8f, 7f);   // matches your pace, catches up if behind
                // re-plan 10x a second (it was every frame, which at high fps meant hundreds of path queries a second)
                shadowRepath -= Time.deltaTime;
                if (shadowRepath <= 0f || !a.hasPath || Flat(a.destination - target).sqrMagnitude > 1f) { shadowRepath = 0.1f; a.SetDestination(target); }
            }
            else { a.isStopped = true; a.velocity = Vector3.zero; }
        }

        void UpdateFollow(Vector3 pp)
        {
            var a = Agent();
            if (IsSeen)
            {
                a.isStopped = true;
                a.velocity = Vector3.zero;
                if (DistanceToPlayer < chaseTriggerDistance && stateTimer > 0.5f) StartChase();
                return;
            }
            a.speed = followSpeed;
            if (DistanceToPlayer > followDistance)
            {
                a.isStopped = false;
                a.SetDestination(pp);
                // footsteps behind you
                stepTimer -= Time.deltaTime;
                if (stepTimer <= 0f && footstepsBehind != null && footstepsBehind.Length > 0 && a.velocity.magnitude > 0.5f)
                {
                    stepTimer = 0.55f;
                    stepSrc.pitch = Random.Range(0.85f, 1.0f);
                    stepSrc.PlayOneShot(footstepsBehind[Random.Range(0, footstepsBehind.Length)], 0.8f);
                }
            }
            else a.isStopped = true;
        }

        void UpdateChase(PlayerController player, Vector3 pp)
        {
            var a = Agent();
            bool lineToPlayer = DistanceToPlayer < sightDistance && ClearLine(transform.position + Vector3.up * 1.6f, pp + Vector3.up * 1.6f);
            float t = Mathf.InverseLerp(4f, chaseFarDistance, DistanceToPlayer);
            a.speed = lineToPlayer ? Mathf.Lerp(chaseSpeedNear, chaseSpeedFar, t) : chaseSpeedNoSight;
            a.isStopped = false;
            // re-plan 5x a second, not every frame: a path that takes more than a frame (long or partial) would stay
            // 'pending' forever and he would stand still
            chaseRepath -= Time.deltaTime;
            if (chaseRepath <= 0f || (!a.pathPending && !a.hasPath)) { chaseRepath = 0.2f; a.SetDestination(pp); }

            // Catch: any contact from any side once the grace is over (no facing / back rule). Horizontal distance
            // every frame, plus a swept test of this frame's movement (his and yours) so nobody tunnels through.
            bool armed = !Blackout.Active && Time.time >= catchGraceUntil;
            if (armed && Touching(pp)) { Caught(player); return; }
            if (!armed && Flat(transform.position - pp).magnitude < graceHoldDistance)
            {
                // grace (after the lunge / Step Out): he holds right in your face instead of running through you,
                // and backs off if you walk into him, so he never ends up inside the camera (= vanishes)
                a.isStopped = true; a.velocity = Vector3.zero;
                KeepOffPlayer(a, pp, graceHoldDistance - 0.15f);
            }
            lastHim = transform.position; lastYou = pp; sweepValid = true;
            UpdateChaseStuck(a, pp); if (State != StalkerState.Chase) return;

            // Give up: one roll each time you break his line of sight (for losLostDelay seconds), or when you're far enough away.
            if (lineToPlayer) { unseenTimer = 0f; losRolled = false; }
            else
            {
                unseenTimer += Time.deltaTime;
                if (!losRolled && unseenTimer >= losLostDelay)
                {
                    losRolled = true;
                    float r = Random.value;
                    bool giveUp = r < despawnChance;
                    LastGiveUpRoll = $"{(giveUp ? "GAVE UP" : "keeps chasing")} ({r:0.00} vs {despawnChance:0.00})";
                    HUD.Log("Stalker roll: " + LastGiveUpRoll);
                    if (giveUp) { Lose(); return; }
                }
            }
            if (DistanceToPlayer > giveUpDistance) { LastGiveUpRoll = $"GAVE UP (over {giveUpDistance:0} m)"; Lose(); }
        }

        Vector3 lastHim, lastYou; bool sweepValid;
        [Tooltip("During the no-catch grace he stops this close to you (m) instead of running through you.")]
        public float graceHoldDistance = 1.25f;

        /// In reach: within catchDistance horizontally now, or at any moment of this frame's relative movement.
        bool Touching(Vector3 pp)
        {
            if (Mathf.Abs(transform.position.y - pp.y) >= 1.5f) return false;
            Vector3 r1 = Flat(transform.position - pp);
            if (r1.magnitude < catchDistance) return true;
            if (!sweepValid) return false;
            Vector3 r0 = Flat(lastHim - lastYou), dr = r1 - r0;
            if (dr.magnitude > 6f) return false;   // a warp / teleport, not movement
            float t = Mathf.Clamp01(-Vector3.Dot(r0, dr) / Mathf.Max(dr.sqrMagnitude, 1e-6f));
            return (r0 + dr * t).magnitude < catchDistance;
        }

        static NavMeshPath reachPath;
        /// True if an agent standing at 'from' can walk all the way to the player.
        static bool Reaches(Vector3 from, Vector3 playerPos)
        {
            if (!NavMesh.SamplePosition(playerPos, out var ph, 3f, NavMesh.AllAreas)) return false;
            if (reachPath == null) reachPath = new NavMeshPath();
            return NavMesh.CalculatePath(from, ph.position, NavMesh.AllAreas, reachPath) && reachPath.status == NavMeshPathStatus.PathComplete;
        }

        /// Chase without a full path (spawned on a separate patch of NavMesh, or cut off): once unseen, move him to a reachable spot
        /// behind you, out of view; if there is none, he gives up.
        void UpdateChaseStuck(NavMeshAgent a, Vector3 pp)
        {
            reachCheck -= Time.deltaTime;
            if (reachCheck <= 0f) { reachCheck = 0.5f; lastReach = Reaches(transform.position, pp); }
            bool stalled = a.velocity.sqrMagnitude < 0.04f && DistanceToPlayer > catchDistance + 1.5f;
            chaseStuckTimer = (!lastReach || stalled) ? chaseStuckTimer + Time.deltaTime : 0f;
            if (chaseStuckTimer < 1.5f || IsSeen) return;
            chaseStuckTimer = 0f;
            var p = PlayerController.Instance; if (p == null) return;
            foreach (float ang in new[] { 0f, 30f, -30f, 60f, -60f, 100f, -100f })
                foreach (float dist in new[] { 18f, 26f, 12f })
                {
                    Vector3 q = pp - Quaternion.Euler(0f, ang, 0f) * p.transform.forward * dist;
                    if (!NavMesh.SamplePosition(q, out var h, 4f, NavMesh.AllAreas) || !Reaches(h.position, pp)) continue;
                    if (ClearLine(h.position + Vector3.up * 1.6f, pp + Vector3.up * 1.6f) && Vector3.Angle(p.transform.forward, h.position - pp) < 70f) continue;   // never pop up in view
                    a.Warp(h.position);
                    HUD.Log($"Stalker: no path to you, repositioned {dist:0} m behind"); Debug.Log($"[StalkerAI] no path to you: repositioned {dist:0} m behind");
                    return;
                }
            LastGiveUpRoll = "GAVE UP (no path to you)";
            Lose();
        }

        void StartChase()
        {
            sweepValid = false;
            RunState.FirstChaseStarted = true;   // unlocks everything else (RunState.EventsUnlocked)
            SetState(StalkerState.Chase); chaseStuckTimer = 0f; chaseRepath = 0f; reachCheck = 0f; lastReach = true;
            GameStats.chases++;
            unseenTimer = 0f; losRolled = false;
            hasMoveTarget = false;
            if (stingerOnChaseStart && Time.time - lastStingerTime > 2f) PlayStinger();
            HUD.Log("Stalker: CHASE");
            onChaseStart?.Invoke();
        }

        void Lose()
        {
            if (Time.time < noLoseUntil) { Debug.Log($"[StalkerAI] give-up blocked right after the lunge ({LastGiveUpRoll})"); return; }
            Debug.Log($"[StalkerAI] lost you: {LastGiveUpRoll}");
            SetState(StalkerState.Lost);
            if (agent != null && agent.enabled) agent.isStopped = true;
            HUD.Log("Stalker: lost you");
            onLost?.Invoke();
        }

        void Caught(PlayerController player)
        {
            SetState(StalkerState.Caught);
            if (GameSession.Active) { onCaught?.Invoke(); GameSession.Instance.Die(); return; }   // generated town: death + game over
            var sanity = player.GetComponent<Sanity>();
            if (sanity != null) sanity.Add(-caughtSanityLoss);
            HUD.ShowMessage(caughtMessage, 3f);
            HUD.Log("Stalker: caught you");
            onCaught?.Invoke();
            if (checkpoint != null) player.Teleport(checkpoint.position, checkpoint.rotation);
            else player.Teleport(playerStart, playerStartRot);
            Despawn();
        }

        // ================================================================ helpers

        [Header("Spawn guard")]
        [Tooltip("He never appears closer than this to you (any encounter). Lamp camping uses 8 m.")]
        public float minSpawnDistance = 10f;
        /// Last placement the guard refused, with the reason (debug overlay).
        public static string LastRejected { get; private set; } = "";
        /// Every refused placement (type, reason), for the director's rejection counts.
        public static System.Action<EncounterType, string> OnRejected;

        /// The one check every placement goes through: on the NavMesh, far enough from you, and not in your view
        /// right now (frustum + line of sight to his head/feet). Fails = no spawn (never a fallback near you).
        public bool ValidSpawn(ref Vector3 position, EncounterType type, out string why)
        {
            why = "";
            if (NavMesh.SamplePosition(position, out var hit, 2f, NavMesh.AllAreas)) position = hit.position;
            else { why = "no NavMesh"; return false; }
            var p = PlayerController.Instance;
            if (p == null) return true;
            float min = type == EncounterType.LampCamp ? 8f : minSpawnDistance;
            Vector3 d = position - p.transform.position; d.y = 0f;
            if (d.magnitude < min) { why = $"too close ({d.magnitude:0.0} m < {min:0} m)"; return false; }
            // the scripted corner checks its own hiding spot (and is placed at scene start)
            if (type != EncounterType.Scripted && CanPlayerSee(position)) { why = $"in your view ({d.magnitude:0} m)"; return false; }
            return true;
        }

        bool Spawn(Vector3 position, EncounterType type)
        {
            if (!ValidSpawn(ref position, type, out string why))
            {
                LastRejected = $"{type} at {position:F0}: {why}";
                Debug.Log($"[StalkerAI] Spawn refused: {LastRejected}");
                OnRejected?.Invoke(type, why);
                return false;
            }
            Encounter = type;
            spottedThisEncounter = false; everSeen = false; prevSeen = false; seenFor = 0f; stungThisEncounter = false; silentEncounter = false;
            seenTimer = 0f; unseenTimer = 0f; nextSightAt = 0f; nextFullCheckAt = 0f; shadowRepath = 0f;
            hasMoveTarget = false; chaseOnProximity = false;
            var a = Agent();
            a.enabled = true;
            if (!a.Warp(position)) transform.position = position;
            look.ResetMotion();
            look.SetVisible(true);
            return true;
        }

        void SetState(StalkerState s)
        {
            State = s;
            stateTimer = 0f;
        }

        NavMeshAgent Agent()
        {
            if (agent == null)
            {
                agent = gameObject.AddComponent<NavMeshAgent>();
                agent.radius = 0.35f;
                agent.height = look.height;
                agent.acceleration = 20f;
                agent.angularSpeed = 720f;
                agent.stoppingDistance = 0.2f;
                agent.autoBraking = false;
                agent.updateRotation = false; // the billboard handles facing
            }
            if (!agent.enabled) agent.enabled = true;
            return agent;
        }

        static Vector3 SampleNav(Vector3 wanted, Vector3 fallback)
        {
            return NavMesh.SamplePosition(wanted, out var hit, 6f, NavMesh.AllAreas) ? hit.position : fallback;
        }

        bool ChasesWhenSeen(EncounterType t) =>
            (t == EncounterType.Glimpse && glimpseChases) || (t == EncounterType.Deeper && deeperChases) || (t == EncounterType.Emerge && emergeChases);

        // ---------- stingers ----------

        static bool everSpottedGlobal;
        static int lastStingerIndex = -1;
        float lastStingerTime = -99f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { everSpottedGlobal = false; lastStingerIndex = -1; }
        /// A new run: the first sighting is silent again (RunState.Reset).
        public static void ResetRun() { everSpottedGlobal = false; }
        /// Console unlock_postchase: as if he had been spotted already this run (no silent first sighting).
        public static void MarkSpottedOnce() { everSpottedGlobal = true; }

        /// Random stinger, never the same one twice in a row.
        public void PlayStinger()
        {
            if (stingers == null || stingers.Length == 0) return;
            int i = Random.Range(0, stingers.Length);
            if (stingers.Length > 1 && i == lastStingerIndex) i = (i + 1 + Random.Range(0, stingers.Length - 1)) % stingers.Length;
            lastStingerIndex = i; lastStingerTime = Time.time;
            if (stingers[i] == null) return;
            stingerSrc.PlayOneShot(stingers[i], stingerVolume);
            JumpscareFX.Trigger();   // every stinger comes with the red jumpscare hit
            HUD.Log("Stinger: " + stingers[i].name);
        }

#if UNITY_EDITOR
        void Reset() { AutoFillStingers(); }

        void AutoFillStingers()
        {
            if (stingers != null && stingers.Length > 0 && stingers[0] != null) return;
            var list = new System.Collections.Generic.List<AudioClip>();
            foreach (var guid in UnityEditor.AssetDatabase.FindAssets("stinger t:AudioClip", new[] { "Assets/_Game/Audio/SFX" }))
                list.Add(UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid)));
            if (list.Count > 0) stingers = list.ToArray();
        }
#endif

        // ---------- look detection ----------

        // The look tests cast rays against the town's colliders, so they run at a fixed rate (not every frame: at a few
        // hundred fps that was hundreds of rays a frame whenever he was on screen) and the result is held in between.
        const float SightInterval = 1f / 30f, FullCheckInterval = 1f / 15f;
        float nextSightAt, nextFullCheckAt, shadowRepath; bool sightCached, fullCached;

        void UpdateSight()
        {
            if (Time.time >= nextSightAt)
            {
                nextSightAt = Time.time + SightInterval;
                sightCached = look.Visible && SeenPixels(seenPixels) >= seenPixels;
            }
            bool visible = look.Visible && sightCached;
            seenTimer = visible ? seenTimer + Time.deltaTime : 0f;
            IsSeen = visible && seenTimer >= sightHold;
        }

        [Header("Stinger: full visibility")]
        [Tooltip("Share of his silhouette that must be unhidden (visible / full silhouette, so it does not depend on resolution).")]
        [Range(0.5f, 1f)] public float stingerVisibleShare = 0.9f;
        bool FullyVisibleThrottled()
        {
            if (Time.time >= nextFullCheckAt) { nextFullCheckAt = Time.time + FullCheckInterval; fullCached = FullyVisible(); }
            return fullCached;
        }

        static readonly Vector3[] quadCorners = new Vector3[4];
        static void FillCorners(Vector3 B, Vector3 right, float w, float h)
        {
            quadCorners[0] = B - right * w * 0.5f; quadCorners[1] = B + right * w * 0.5f;
            quadCorners[2] = quadCorners[0] + Vector3.up * h; quadCorners[3] = quadCorners[1] + Vector3.up * h;
        }

        /// A hit that doesn't hide him: triggers, the player, his own parts.
        bool IgnoredHit(Collider col)
        {
            if (col.isTrigger || col.transform.IsChildOf(transform)) return true;
            var pc = PlayerController.Instance;
            return pc != null ? col.transform.IsChildOf(pc.transform) : col.GetComponentInParent<PlayerController>() != null;
        }

        /// Fully visible for the stinger, at any distance he is drawn: the whole sprite inside the view (no screen edge
        /// cuts it) and at least stingerVisibleShare of its silhouette not hidden by walls. Distance and fog don't
        /// matter; he only has to be inside the far clip. All ratios, so resolution and aspect ratio don't matter.
        public bool FullyVisible()
        {
            var cam = Camera.main;
            if (cam == null || look == null || !look.Visible) return false;
            Vector3 camPos = cam.transform.position, B = transform.position;
            Vector3 toCam = camPos - B; toCam.y = 0f;
            if (toCam.sqrMagnitude < 1e-4f) return false;
            float dist = Vector3.Distance(camPos, B + Vector3.up * look.height * 0.5f);
            if (dist > cam.farClipPlane) return false;
            Vector3 f = -toCam.normalized, right = Vector3.Cross(Vector3.up, f);
            float w = look.height * 0.5f, h = look.height;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            FillCorners(B, right, w, h);
            foreach (var cn in quadCorners)
            {
                var vp = cam.WorldToViewportPoint(cn);
                if (vp.z <= cam.nearClipPlane || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) return false;   // cut by an edge / behind
                x0 = Mathf.Min(x0, vp.x); x1 = Mathf.Max(x1, vp.x); y0 = Mathf.Min(y0, vp.y); y1 = Mathf.Max(y1, vp.y);
            }
            // silhouette samples on a grid over the sprite (same count at any resolution): unhidden / all
            var tex = look.CurrentFrame; bool readable = tex != null && tex.isReadable;
            var plane = new Plane(f, B);
            int all = 0, open = 0;
            const int G = 14;
            for (int gy = 0; gy < G * 2; gy++)
                for (int gx = 0; gx < G; gx++)
                {
                    float u = (gx + 0.5f) / G, v = (gy + 0.5f) / (G * 2);
                    if (readable && tex.GetPixelBilinear(u, v).a < 0.5f) continue;
                    all++;
                    Vector3 p = B + right * (u - 0.5f) * w + Vector3.up * v * h;
                    Vector3 d = p - camPos; float len = d.magnitude;
                    int n = Physics.RaycastNonAlloc(new Ray(camPos, d / len), pixHits, len - 0.05f, occluders, QueryTriggerInteraction.Ignore);
                    bool blocked = false;
                    for (int i = 0; i < n && !blocked; i++)
                    {
                        var col = pixHits[i].collider;
                        if (IgnoredHit(col)) continue;
                        blocked = true;
                    }
                    if (!blocked) open++;
                    // early out: too many hidden already
                    if (all - open > (1f - stingerVisibleShare) * G * G * 2 + 2) return false;
                }
            return all > 0 && open >= all * stingerVisibleShare;
        }

        static readonly RaycastHit[] pixHits = new RaycastHit[16];
        /// Pixel-accurate visibility: how many pixels of his silhouette the camera shows right now (up to `need`), at the
        /// camera's real render size (the PS1 low-res target), tested against the walls with one ray per pixel.
        /// Large on screen = sampled with a stride (then plenty of pixels are visible anyway).
        public int SeenPixels(int need)
        {
            var cam = Camera.main;
            if (cam == null || look == null) return 0;
            Vector3 camPos = cam.transform.position, B = transform.position;
            Vector3 toCam = camPos - B; toCam.y = 0f;
            if (toCam.sqrMagnitude < 1e-4f) return 0;
            Vector3 f = -toCam.normalized, right = Vector3.Cross(Vector3.up, f);
            float w = look.height * 0.5f, h = look.height;
            if (Vector3.Distance(camPos, B) > cam.farClipPlane) return 0;
            // screen bounds of the sprite quad
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue; int front = 0;
            FillCorners(B, right, w, h);
            foreach (var cn in quadCorners)
            {
                var sp = cam.WorldToScreenPoint(cn);
                if (sp.z <= cam.nearClipPlane) continue;
                front++;
                x0 = Mathf.Min(x0, sp.x); x1 = Mathf.Max(x1, sp.x); y0 = Mathf.Min(y0, sp.y); y1 = Mathf.Max(y1, sp.y);
            }
            if (front == 0) return 0;
            if (front < 4) { x0 = 0; y0 = 0; x1 = cam.pixelWidth; y1 = cam.pixelHeight; }   // partly behind the camera: test the whole screen
            int px0 = Mathf.Max(0, Mathf.FloorToInt(x0)), px1 = Mathf.Min(cam.pixelWidth - 1, Mathf.CeilToInt(x1));
            int py0 = Mathf.Max(0, Mathf.FloorToInt(y0)), py1 = Mathf.Min(cam.pixelHeight - 1, Mathf.CeilToInt(y1));
            if (px1 < px0 || py1 < py0) return 0;
            int nx = px1 - px0 + 1, ny = py1 - py0 + 1;
            int stride = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(nx * ny / 500f)));
            var tex = look.CurrentFrame;
            var plane = new Plane(f, B);
            int lit = 0;
            for (int y = py1; y >= py0; y -= stride)   // head first: it's the part least often behind cars / fences
                for (int x = px0; x <= px1; x += stride)
                {
                    var ray = cam.ScreenPointToRay(new Vector3(x + 0.5f, y + 0.5f, 0f));
                    if (!plane.Raycast(ray, out float t) || t > cam.farClipPlane) continue;
                    Vector3 p = ray.GetPoint(t) - B;
                    float u = Vector3.Dot(p, right) / w + 0.5f, v = p.y / h;
                    if (u < 0f || u > 1f || v < 0f || v > 1f) continue;
                    if (tex != null && tex.isReadable && tex.GetPixelBilinear(u, v).a < 0.5f) continue;   // between his legs, beside his head...
                    int n = Physics.RaycastNonAlloc(ray, pixHits, t - 0.05f, occluders, QueryTriggerInteraction.Ignore);
                    bool blocked = false;
                    for (int i = 0; i < n && !blocked; i++)
                    {
                        var col = pixHits[i].collider;
                        if (IgnoredHit(col)) continue;
                        blocked = true;
                    }
                    if (!blocked && (lit += stride * stride) >= need) return lit;   // a strided sample stands for stride x stride pixels
                }
            return lit;
        }

        static readonly Vector2[] bodyPoints =
        {
            new Vector2(0f, 0.93f),   // head
            new Vector2(0f, 0.6f),    // chest
            new Vector2(-0.2f, 0.75f),// left shoulder (offsets in metres sideways, height as fraction)
            new Vector2(0.2f, 0.75f), // right shoulder
            new Vector2(0f, 0.12f),   // feet
        };

        /// True if the player camera can see a person-sized thing standing at `feet`.
        /// Checks head, chest, both shoulders and feet; any one visible counts.
        public bool CanPlayerSee(Vector3 feet, float height = 1.9f)
        {
            var cam = Camera.main;
            if (cam == null) return false;
            Vector3 camPos = cam.transform.position;
            Vector3 side = Vector3.Cross(Vector3.up, feet - camPos); side.y = 0f;
            side = side.sqrMagnitude > 1e-4f ? side.normalized : Vector3.right;
            // the whole screen out to the far clip (same limits as the pixel check), plus a small margin outside the edges,
            // so a spawn is never placed where the stinger check would see him at once
            if (Vector3.Distance(camPos, feet + Vector3.up * height * 0.5f) > cam.farClipPlane) return false;
            foreach (var bp in bodyPoints)
            {
                Vector3 p = feet + side * bp.x + Vector3.up * (height * bp.y);
                Vector3 vp = cam.WorldToViewportPoint(p);
                if (vp.z <= 0f || vp.x < -spawnScreenPad || vp.x > 1f + spawnScreenPad || vp.y < -spawnScreenPad || vp.y > 1f + spawnScreenPad) continue;
                if (ClearLine(camPos, p)) return true;
            }
            return false;
        }

        static readonly RaycastHit[] lineHits = new RaycastHit[32];
        bool ClearLine(Vector3 a, Vector3 b)
        {
            var dir = b - a;
            int n = Physics.RaycastNonAlloc(a, dir.normalized, lineHits, dir.magnitude, occluders, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var h = lineHits[i];
                if (IgnoredHit(h.collider)) continue; // lamp light zones, dark zones, safe zones, the player, himself
                var sz = h.collider.bounds.size;
                if (Mathf.Max(sz.x, sz.z) < thinOccluderSize) continue; // lamp poles, posts
                return false;
            }
            return true;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        void OnDrawGizmos()
        {
            if (!Application.isPlaying || State == StalkerState.Dormant) return;
            var cam = Camera.main;
            if (cam == null) return;
            Gizmos.color = IsSeen ? Color.red : (State == StalkerState.Chase ? new Color(1f, 0.5f, 0f) : Color.grey);
            Gizmos.DrawLine(cam.transform.position, transform.position + Vector3.up * look.height * 0.55f);
            if (agent != null && agent.enabled && agent.hasPath)
            {
                Gizmos.color = Color.magenta;
                var c = agent.path.corners;
                for (int i = 1; i < c.Length; i++) Gizmos.DrawLine(c[i - 1], c[i]);
            }
        }
    }
}

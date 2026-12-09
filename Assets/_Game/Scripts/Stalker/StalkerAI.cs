using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;

namespace DontSayHello
{
    public enum StalkerState { Dormant, Frozen, FollowUnseen, Chase, Lost, Caught, Waiting, Shadowing }
    public enum EncounterType { None, Scripted, Glimpse, Deeper, Crossing, Behind, Emerge, WaitAhead, Shadow, Echo, LampCamp }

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
        [Tooltip("He counts as seen when within this angle (degrees) of the view centre...")]
        [Range(5f, 90f)] public float viewAngle = 34f;
        [Tooltip("...and inside the camera frustum, ignoring this border of the screen (0-0.4).")]
        [Range(0f, 0.4f)] public float screenMargin = 0.06f;
        [Tooltip("Seconds on screen before it counts as a sighting.")]
        public float seenTime = 0.12f;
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
        float seenTimer, unseenTimer, stateTimer, stepTimer, seenFor;
        bool losRolled;
        /// Seconds his line of sight to you has been broken (chase only).
        public float LosLostTimer => unseenTimer;
        /// Result of the last give-up roll, for the debug overlay.
        public string LastGiveUpRoll { get; private set; } = "-";
        bool spottedThisEncounter, everSeen;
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
                foreach (float dist in new[] { 20f, 28f, 36f, 14f })
                    if (Spawn(p.transform.position - p.transform.forward * dist, EncounterType.Behind)) { ok = true; break; }
                if (!ok) return;
            }
            StartChase();
        }

        /// Player reached a SafeZone.
        public void PlayerSafe() { if (State == StalkerState.Chase || State == StalkerState.FollowUnseen || State == StalkerState.Shadowing || State == StalkerState.Waiting) Lose(); }

        public void Despawn()
        {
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
                if (!everSpottedGlobal) everSpottedGlobal = true;
                else if (stingerOnSpotted && (Encounter != EncounterType.Shadow || shadowStingerOnSight)) PlayStinger();
                HUD.Log($"Stalker spotted ({Encounter})");
                onSpotted?.Invoke();
            }

            var sanity = player.GetComponent<Sanity>();
            if (sanity != null)
            {
                if (State == StalkerState.Chase) sanity.Add(-chaseDrain * Time.deltaTime);
                else if (IsSeen) sanity.Add(-seenDrain * Time.deltaTime);
            }

            // Deeper / Emerge: being seen = chase. Glimpse just vanishes when you look away; the scripted corner has its own rule.
            seenFor = IsSeen ? seenFor + Time.deltaTime : 0f;
            if (ChasesWhenSeen(Encounter) && (State == StalkerState.Frozen || State == StalkerState.FollowUnseen)
                && seenFor >= seenChaseDelay)
            {
                StartChase();
                return;
            }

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
                a.SetDestination(SampleNav(transform.position + shadowLeaveDir * 6f, transform.position));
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
                a.SetDestination(target);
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
            a.SetDestination(pp);

            if (Flat(transform.position - pp).magnitude < catchDistance && Mathf.Abs(transform.position.y - pp.y) < 1.5f) { Caught(player); return; }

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

        void StartChase()
        {
            SetState(StalkerState.Chase);
            GameStats.chases++;
            unseenTimer = 0f; losRolled = false;
            hasMoveTarget = false;
            if (stingerOnChaseStart && Time.time - lastStingerTime > 2f) PlayStinger();
            HUD.Log("Stalker: CHASE");
            onChaseStart?.Invoke();
        }

        void Lose()
        {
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
                return false;
            }
            Encounter = type;
            spottedThisEncounter = false; everSeen = false; prevSeen = false; seenFor = 0f;
            seenTimer = 0f; unseenTimer = 0f;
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

        void UpdateSight()
        {
            bool visible = look.Visible && CanPlayerSee(transform.position, look.height);
            seenTimer = visible ? seenTimer + Time.deltaTime : 0f;
            IsSeen = seenTimer >= seenTime;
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
            if (Vector3.Distance(camPos, feet + Vector3.up * height * 0.5f) > sightDistance) return false;
            foreach (var bp in bodyPoints)
            {
                Vector3 p = feet + side * bp.x + Vector3.up * (height * bp.y);
                Vector3 toP = p - camPos;
                if (Vector3.Angle(cam.transform.forward, toP) > viewAngle) continue;
                Vector3 vp = cam.WorldToViewportPoint(p);
                if (vp.z <= 0f || vp.x < screenMargin || vp.x > 1f - screenMargin || vp.y < 0f || vp.y > 1f) continue;
                if (ClearLine(camPos, p)) return true;
            }
            return false;
        }

        bool ClearLine(Vector3 a, Vector3 b)
        {
            var dir = b - a;
            var hits = Physics.RaycastAll(a, dir.normalized, dir.magnitude, occluders, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                if (h.collider.isTrigger) continue; // lamp light zones, dark zones, safe zones...
                if (h.collider.GetComponentInParent<PlayerController>() != null) continue;
                if (h.collider.transform.IsChildOf(transform)) continue;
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

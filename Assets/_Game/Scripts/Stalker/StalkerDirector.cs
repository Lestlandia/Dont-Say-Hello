using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DontSayHello
{
    /// Decides when and where the stalker shows up.
    /// Default (spawn point rolls): every StalkerSpawnPoint (alley mouth, doorway, corner) rolls ONCE when you
    /// walk towards it: it must be within `alleyRadius`, ahead of you (within `aheadAngle`), you must be getting closer,
    /// and you must not be able to see the spot. With `alleyChance` (1 in 10) he is placed there before you can look,
    /// as a Glimpse / Deeper / Emerge encounter (what the point's kind allows). After a roll that point waits until
    /// you've left its radius and `alleyCooldown` has passed; the same point is never used twice in a row; rolls are at
    /// least `minSecondsBetweenRolls` apart; after an encounter nothing rolls for `cooldown` seconds.
    /// One stalker at a time; no rolls during a chase or a ScriptedEncounter.
    /// The old timer-based director is still here behind `useLegacyTimer` (off).
    /// Debug: use the dev console (^ key): spawn, chase, reset, director.
    /// Put it on any GameObject in the scene (needs a StalkerAI in the scene).
    public class StalkerDirector : MonoBehaviour
    {
        public static StalkerDirector Instance { get; private set; }

        [Tooltip("The stalker. Empty = StalkerAI.Instance.")]
        public StalkerAI stalker;
        [Tooltip("Director on at start. Console command: director")]
        public bool directorEnabled = true;

        [Header("Spawn point rolls (default)")]
        [Tooltip("Roll per spawn point when you approach it. Off = use the legacy timer (if enabled).")]
        public bool useAlleyRolls = true;
        [Tooltip("Chance (0-1) that he's at a spawn point you approach. 0.1 = 1 in 10.")]
        [Range(0f, 1f)] public float alleyChance = 0.2f;
        [Tooltip("Pity: every missed roll adds this much (0.04 = +4 points) to the next roll's chance; reset when he appears.")]
        [Range(0f, 0.5f)] public float pityStep = 0.06f;
        [Tooltip("Pity cap: the chance never goes above this (0.5 = 50%).")]
        [Range(0f, 1f)] public float pityMax = 0.6f;
        [Tooltip("At 0 sanity this much is added to the alley chance (scales linearly). 0 = off.")]
        [Range(0f, 1f)] public float alleyLowSanityBonus = 0f;
        [Tooltip("A spawn point rolls when you come within this distance (m) of it.")]
        public float alleyRadius = 25f;
        [Tooltip("A spawn point can't roll again for this long (s), and not before you've left its radius.")]
        public float alleyCooldown = 60f;
        [Tooltip("Only roll for points ahead of you: max angle between where you look and the point (degrees).")]
        [Range(30f, 180f)] public float aheadAngle = 100f;
        [Tooltip("Only roll while you are walking towards the point (getting closer).")]
        public bool requireApproach = true;
        [Tooltip("At least this many seconds between two rolls, so passing several points at once doesn't stack the odds.")]
        public float minSecondsBetweenRolls = 4f;

        [Header("Encounter mix (what happens when a roll hits)")]
        [Tooltip("Weight: an encounter at the spawn point that rolled (Glimpse / Deeper / Emerge).")]
        public float pointWeight = 3f;
        [Tooltip("Weight: Step Out - he hides just inside the point and walks out across your path when you get close and look at it.")]
        public float stepOutWeight = 3f;
        [Tooltip("Step Out: he walks out when you are walking towards the point and this close (m); you don't have to look at it.")]
        public float stepOutMin = 4f, stepOutMax = 8f;
        [Tooltip("Dry spell: after this many seconds of moving without any encounter, one is forced (difficulty sets it). 0 = off.")]
        public float drySpellSeconds = 60f;
        [Tooltip("Weight: Waiting ahead - he stands in the middle of the street ahead of you, on your route.")]
        public float waitAheadWeight = 1f;
        [Tooltip("Waiting ahead: if you haven't seen him (on screen, in line of sight) after this many seconds, he is quietly placed again further ahead. 0 = off.")]
        public float waitAheadUnseenReplace = 45f;
        public float WaitUnseenTimer { get; private set; }
        [Tooltip("Weight: Shadowing - he walks along the other side of the street at your pace.")]
        public float shadowWeight = 1f;
        [Tooltip("Weight: Echo - only footsteps behind you that copy yours.")]
        public float echoWeight = 1f;
        [Tooltip("Weight: Right Behind - armed silently; the next time you look back while walking he is right behind you (difficulty sets it).")]
        public float rightBehindWeight = 1.5f;
        [Tooltip("Right Behind: armed for this long; no look-back in time = disarmed quietly (s).")]
        public float rightBehindArmTime = 60f;
        [Tooltip("Right Behind: its own cooldown after it fired (s), on top of the director's.")]
        public float rightBehindCooldown = 60f;
        [Tooltip("Right Behind: a look-back = the camera ends up this far (deg) from the way you've been walking. He's placed when the turn passes Spawn Angle (the spot behind you is still out of view then); if the turn stops short of seeing him, he's removed unseen.")]
        public float lookBackAngle = 140f, lookBackSpawnAngle = 60f;
        [Tooltip("Right Behind: the turn must happen within this time (s), so slowly looking around doesn't count.")]
        public float lookBackWindow = 0.4f;
        [Tooltip("Right Behind: how far (deg) the camera must have turned within Look Back Window: a real snap round, not a slow look. " +
                 "Measured over the window (not per frame), so it works the same at 60 and 2000 fps.")]
        public float lookBackSnap = 55f;
        [Tooltip("Right Behind: how far behind your back he stands (m).")]
        public Vector2 rightBehindDistance = new Vector2(0.6f, 0.8f);
        [Tooltip("Waiting ahead: how far ahead he's placed (m). Keep the minimum beyond the stalker's sight distance (fog) so he never pops in.")]
        public float waitAheadMin = 36f, waitAheadMax = 52f;

        [Header("Legacy timer director (off by default)")]
        public bool useLegacyTimer = false;
        [Tooltip("Legacy only: also allow the Crossing and Behind encounter types.")]
        public bool allowCrossingAndBehind = false;

        [Header("Timing (legacy)")]
        [Tooltip("Seconds between rolls (random between min and max). Low sanity shortens it.")]
        public float minInterval = 30f;
        public float maxInterval = 90f;
        [Tooltip("No new encounter for this long after one ends (s). Applies to spawn point rolls too.")]
        public float cooldown = 15f;

        [Header("Chance per roll (legacy, 0-1)")]
        public float baseChance = 0.25f;
        [Tooltip("Added per minute since the last encounter.")]
        public float chancePerMinute = 0.15f;
        [Tooltip("Story progress 0-1 (set this from your game). Adds up to this much chance.")]
        [Range(0f, 1f)] public float progress = 0f;
        public float progressChance = 0.3f;
        [Tooltip("At 0 sanity this much chance is added (scales linearly).")]
        public float lowSanityChance = 0.35f;

        [Header("Spawn rules")]
        public float minSpawnDistance = 15f;
        public float maxSpawnDistance = 40f;
        [Tooltip("Never closer than this, even for 'Behind' (m).")]
        public float hardMinDistance = 10f;

        [Header("Encounter weights")]
        public float glimpseWeight = 3f;   // GLIMPSE disabled (Alexander, Dec 10): no longer used (kept so scenes keep their value)
        public float deeperWeight = 2f;
        public float crossingWeight = 1.5f;
        public float behindWeight = 1f;
        public float emergeWeight = 1f;
        [Tooltip("Emerge: seeing him closer than this starts a chase (m).")]
        public float emergeChaseDistance = 9f;

        [Header("Warning")]
        [Tooltip("Flicker the nearest lamp before he appears.")]
        public bool lampFlickerWarning = false;
        public float flickerSeconds = 1.6f;
        public float flickerSearchRadius = 14f;

        public float TimeToNextRoll { get; private set; }
        public float LastChance { get; private set; }
        public EncounterType LastType { get; private set; }
        /// Nothing rolls while the scripted encounter runs, nor before it has happened at all.
        public bool Suspended => ScriptedEncounter.AnyActive || !RunState.EventsUnlocked || Blackout.Protected || RareEvents.Busy;

        StalkerSpawnPoint[] points;
        class AlleyState { public bool inside, pending; public float lastRoll = -9999f, prevDist = -1f, approach; public string why = ""; }
        readonly Dictionary<StalkerSpawnPoint, AlleyState> alleys = new Dictionary<StalkerSpawnPoint, AlleyState>();
        StalkerSpawnPoint lastUsed;
        /// Missed rolls since he last appeared (pity).
        public int Misses { get; private set; }
        /// Chance the next roll would have right now.
        public float CurrentChance => Mathf.Clamp(alleyChance + pityStep * Misses + alleyLowSanityBonus * (1f - SanityNow()), 0f, Mathf.Max(pityMax, alleyChance));
        public void ResetPity() => Misses = 0;
        float lastAnyRoll = -9999f;
        /// Dev console: draw every spawn point on screen (green = could roll/spawn now).
        public static bool ShowPoints;
        public float CooldownLeft => Mathf.Max(0f, cooldownTimer);
        public int PointCount => points != null ? points.Length : 0;
        readonly List<string> recentRolls = new List<string>();
        /// Last few alley roll results (newest first), for the debug overlay.
        public IReadOnlyList<string> RecentRolls => recentRolls;
        float sinceLast, cooldownTimer;
        bool spawning;

        // ---- dry spell + rejection log
        /// Seconds you've been moving since the last encounter (a dry spell forces one at drySpellSeconds).
        public float DryTimer { get; private set; }
        float dryRetryAt, lastEncounterEnd = -9999f; bool wasActive;
        int hits, failedHits, dryForced, stepOuts;
        readonly Dictionary<string, int> rejections = new Dictionary<string, int>();
        void Count(string key) { rejections.TryGetValue(key, out int n); rejections[key] = n + 1; }
        void OnGuardRejected(EncounterType t, string why)
        {
            int cut = why.IndexOf(" ("); Count($"guard refused {t}: {(cut > 0 ? why.Substring(0, cut) : why)}");
        }
        void OnEnable() { StalkerAI.OnRejected += OnGuardRejected; }
        void OnDisable() { StalkerAI.OnRejected -= OnGuardRejected; }
        /// Rejection counts, most first (console "director").
        public IEnumerable<string> RejectionLines()
        {
            var l = new List<KeyValuePair<string, int>>(rejections);
            l.Sort((a, b) => b.Value.CompareTo(a.Value));
            foreach (var kv in l) yield return $"{kv.Value,4}x  {kv.Key}";
        }

        // ---- Step Out (armed: he hides at the point until you come close and look at it)
        StalkerSpawnPoint stepOutPoint; float stepOutArmedAt;

        void Awake() { Instance = this; useGUILayout = false; if (GetComponent<EchoSteps>() == null) gameObject.AddComponent<EchoSteps>(); if (GetComponent<LampCamp>() == null) gameObject.AddComponent<LampCamp>(); }

        PhoneMap Map => map != null ? map : (map = FindAnyObjectByType<PhoneMap>());
        PhoneMap map;

        void Start()
        {
            if (stalker == null) stalker = StalkerAI.Instance;
            points = FindObjectsByType<StalkerSpawnPoint>();
            TimeToNextRoll = Random.Range(minInterval, maxInterval);
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        void Update()
        {
            if (stalker == null) return;

            // Waiting ahead, never seen: move him to a new spot ahead every waitAheadUnseenReplace seconds (only while off screen)
            if (stalker.Active && stalker.Encounter == EncounterType.WaitAhead && stalker.State == StalkerState.Waiting && !stalker.EverSeen && waitAheadUnseenReplace > 0f)
            {
                if (!DevConsole.IsOpen) WaitUnseenTimer += Time.deltaTime;
                if (WaitUnseenTimer >= waitAheadUnseenReplace && !stalker.IsSeen)
                {
                    WaitUnseenTimer = 0f;
                    if (!TryFree(EncounterType.WaitAhead)) WaitUnseenTimer = waitAheadUnseenReplace - 3f;
                    else HUD.Log("Waiting ahead: unseen, placed again");
                }
            }
            else WaitUnseenTimer = 0f;

            UpdateStepOut();
            UpdateRightBehind();

            bool active = stalker.Active || EchoSteps.Active || RightBehindArmed;
            if (wasActive && !active) lastEncounterEnd = Time.time;
            wasActive = active;
            bool blocked = active || !directorEnabled || Suspended || spawning;
            UpdateDrySpell(blocked);
            if (stalker.Active || EchoSteps.Active || Suspended) { sinceLast = 0f; cooldownTimer = cooldown; }
            else cooldownTimer -= Time.deltaTime;   // ticks in every mode (it used to only tick for the legacy timer)
            alleyTick += Time.deltaTime;
            if (useAlleyRolls && alleyTick >= 0.1f) { UpdateAlleys(blocked, alleyTick); alleyTick = 0f; }   // 10x a second: each check casts rays
            if (blocked || !useLegacyTimer) return;

            sinceLast += Time.deltaTime;
            if (cooldownTimer > 0f) return;

            float sanity01 = SanityNow();
            TimeToNextRoll -= Time.deltaTime * Mathf.Lerp(1.8f, 1f, sanity01); // low sanity = faster rolls
            LastChance = Chance(sanity01);
            if (TimeToNextRoll > 0f) return;

            TimeToNextRoll = Random.Range(minInterval, maxInterval);
            if (Random.value <= LastChance) TryEncounter(false);
            else HUD.Log($"Director: roll failed ({LastChance:0%})");
        }

        float alleyTick;

        void UpdateAlleys(bool blocked, float dt)
        {
            var player = PlayerController.Instance;
            if (player == null || points == null) return;
            Vector3 pp = player.transform.position;
            foreach (var pt in points)
            {
                if (pt == null || !pt.active) continue;
                if (!alleys.TryGetValue(pt, out var st)) alleys[pt] = st = new AlleyState();
                float d = Vector3.Distance(pt.Mouth, pp);
                // smoothed approach speed (m/s, positive = getting closer)
                if (st.prevDist >= 0f && dt > 0f) st.approach = Mathf.Lerp(st.approach, (st.prevDist - d) / dt, 0.5f);
                st.prevDist = d;
                bool inside = d < alleyRadius;
                if (inside && !st.inside) { st.pending = Time.time - st.lastRoll >= alleyCooldown; st.why = ""; } // just walked in
                if (!inside && st.pending && st.inside && !blocked && st.why != "") Count("point passed without a roll: " + st.why);
                if (!inside) st.pending = false;
                st.inside = inside;

                if (!st.pending || blocked || cooldownTimer > 0f) continue;
                if (Time.time - lastAnyRoll < minSecondsBetweenRolls) continue;
                if (d < hardMinDistance) { st.pending = false; if (st.why != "" && !blocked) Count("point passed without a roll: got within " + hardMinDistance.ToString("0") + " m first (" + st.why + ")"); continue; } // too close, he'd pop in
                if (pt == lastUsed) { st.pending = false; continue; }                      // never the same point twice in a row
                if (!RollConditions(pt, player, st, out st.why)) continue;                 // wait: behind you / not approaching / in view

                st.pending = false;
                st.lastRoll = lastAnyRoll = Time.time;
                float chance = CurrentChance;
                float r = Random.value;
                bool hit = r < chance;
                string res = $"{pt.name}: {(hit ? "HIT" : "miss")} ({r:0.00} vs {chance:0.00})";
                recentRolls.Insert(0, res);
                if (recentRolls.Count > 4) recentRolls.RemoveAt(recentRolls.Count - 1);
                HUD.Log("Spawn roll " + res);
                Debug.Log("[StalkerDirector] Spawn roll " + res);
                if (!hit) Misses++;
                if (hit)
                {
                    int missesBefore = Misses;
                    Misses = 0; hits++;
                    lastUsed = pt;
                    var type = PickHitType(pt);
                    if (type == EncounterType.RightBehind) { ArmRightBehind(false); recentRolls[0] += " -> RightBehind (armed)"; return; }
                    if (type == EncounterType.StepOut)
                    {
                        var alley = pt.stalkerAlley ? pt : AlleyAhead(alleyRadius + 10f);
                        if (alley != null && Flat(alley.Mouth - player.transform.position).magnitude > stepOutMax + 2f && ArmStepOut(alley)) { recentRolls[0] += " -> StepOut" + (alley != pt ? " (alley ahead)" : ""); return; }
                        Count(alley == null ? "step out: no stalker alley ahead" : "step out: alley too close or no hiding spot");
                        type = EncounterType.None;
                    }
                    if (type != EncounterType.None && TryFree(type)) { recentRolls[0] += " -> " + type; return; }
                    type = pt.RandomType();
                    recentRolls[0] += " -> " + type;
                    if (!Launch(type, pt, pt.Mouth))
                    {
                        failedHits++;
                        Misses = missesBefore + 1;   // nothing happened: keep the pity
                        recentRolls[0] += " FAILED (all fallbacks)";
                        Debug.Log("[StalkerDirector] Hit wasted: spawn guard refused the point and every fallback");
                    }
                    return;
                }
                return; // one roll per frame at most
            }
        }

        /// None = an encounter at the point; otherwise one of the free encounter types, by weight.
        EncounterType PickHitType(StalkerSpawnPoint pt = null)
        {
            float rbw = RightBehindReady ? rightBehindWeight : 0f;
            // GLIMPSE disabled (Alexander, Dec 10): the point weight loses Glimpse's old share (1/3 at alleys, 1/2 elsewhere),
            // so that share is spread proportionally over Deeper, Emerge, Step Out, Waiting ahead, Shadow and Echo.
            float pw = pointWeight * (pt != null ? pt.NonGlimpseShare : 0.6f);
            float total = pw + stepOutWeight + waitAheadWeight + shadowWeight + echoWeight + rbw;
            if (total <= 0f) return EncounterType.None;
            float r = Random.value * total;
            if ((r -= pw) < 0f) return EncounterType.None;
            if ((r -= rbw) < 0f) return EncounterType.RightBehind;
            if ((r -= stepOutWeight) < 0f) return EncounterType.StepOut;
            if ((r -= waitAheadWeight) < 0f) return EncounterType.WaitAhead;
            if ((r -= shadowWeight) < 0f) return EncounterType.Shadow;
            return EncounterType.Echo;
        }

        /// Waiting ahead / Shadow / Echo: placed relative to you, not at a spawn point. False = no valid place.
        bool TryFree(EncounterType type)
        {
            var player = PlayerController.Instance; if (player == null || stalker == null) return false;
            Vector3 pp = player.transform.position;
            Vector3 fwd = player.transform.forward; fwd.y = 0f; fwd.Normalize();
            if (type == EncounterType.Echo)
            {
                var echo = GetComponent<EchoSteps>(); if (echo == null) return false;
                LastType = type; echo.Begin();
                Debug.Log("[StalkerDirector] Spawn Echo (footsteps behind you)");
                return true;
            }
            var streets = Map != null ? Map.streets : null;
            if (type == EncounterType.WaitAhead)
            {
                Vector3 best = default; float bestScore = float.MaxValue; bool found = false;
                Vector3? dest = Map != null && (Map.destination != null || Map.TargetMachine != null) ? Map.TargetPosition : (Vector3?)null;   // wherever the phone routes (office or cigarettes)
                void Consider(Vector3 c)
                {
                    c.y = pp.y;
                    Vector3 to = c - pp; to.y = 0f; float dist = to.magnitude;
                    if (dist < waitAheadMin || dist > waitAheadMax) return;
                    float ang = Vector3.Angle(fwd, to); if (ang > 55f) return;
                    if (dest.HasValue)
                    {
                        Vector3 td = dest.Value - pp; td.y = 0f;
                        if (td.magnitude > 20f && Vector3.Dot(to.normalized, td.normalized) < 0.2f) return;   // keep it on the way to the destination
                    }
                    if (!UnityEngine.AI.NavMesh.SamplePosition(c, out var h, 2f, UnityEngine.AI.NavMesh.AllAreas)) return;
                    if (stalker.CanPlayerSee(h.position)) return;
                    if (ang < bestScore) { bestScore = ang; best = h.position; found = true; }
                }
                if (streets != null && streets.Length > 0)
                    foreach (var sg in streets)
                    {
                        Vector3 a = new Vector3(sg.x, 0f, sg.y), b = new Vector3(sg.z, 0f, sg.w);
                        float len = Vector3.Distance(a, b);
                        for (float t = 0f; t <= len; t += 3f) Consider(Vector3.Lerp(a, b, t / Mathf.Max(len, 0.01f)));
                    }
                else for (float dd = waitAheadMin; dd <= waitAheadMax; dd += 4f) Consider(pp + fwd * dd);
                if (!found) { Debug.Log("[StalkerDirector] WaitAhead: FAILED, no street spot ahead out of view"); return false; }
                LastType = type;
                Debug.Log($"[StalkerDirector] Spawn WaitAhead in the street at {best}");
                return stalker.BeginWaiting(best);
            }
            if (type == EncounterType.Shadow)
            {
                if (streets == null || streets.Length == 0) { Debug.Log("[StalkerDirector] Shadow: FAILED, PhoneMap has no streets"); return false; }
                // the street you're on
                Vector4 seg = default; float bestLat = 9f; bool on = false;
                foreach (var sg in streets)
                {
                    Vector3 a = new Vector3(sg.x, 0f, sg.y), b = new Vector3(sg.z, 0f, sg.w);
                    Vector3 d = b - a; float len = d.magnitude; if (len < 1f) continue; d /= len;
                    Vector3 rel = pp - a; rel.y = 0f;
                    float along = Vector3.Dot(rel, d); if (along < 0f || along > len) continue;
                    float lat = Mathf.Abs(Vector3.Dot(rel, new Vector3(d.z, 0f, -d.x)));
                    if (lat < bestLat) { bestLat = lat; seg = sg; on = true; }
                }
                if (!on) { Debug.Log("[StalkerDirector] Shadow: FAILED, you're not on a street"); return false; }
                Vector3 A = new Vector3(seg.x, 0f, seg.y), B = new Vector3(seg.z, 0f, seg.w);
                Vector3 dir = (B - A).normalized, n = new Vector3(dir.z, 0f, -dir.x);
                Vector3 r2 = pp - A; r2.y = 0f;
                float al = Vector3.Dot(r2, dir), la = Vector3.Dot(r2, n);
                Vector3 walk = Vector3.Dot(fwd, dir) >= 0f ? dir : -dir;
                float mirrored = -Mathf.Sign(la == 0f ? 1f : la) * Mathf.Max(Mathf.Abs(la), 4f);
                foreach (float lag in new[] { 4f, 7f, 10f, 13f })
                {
                    Vector3 c = A + dir * al + n * mirrored - walk * lag; c.y = pp.y;
                    if (!UnityEngine.AI.NavMesh.SamplePosition(c, out var h, 2f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                    if (stalker.CanPlayerSee(h.position)) continue;
                    LastType = type;
                    if (!stalker.BeginShadow(h.position, A, B)) continue;   // refused by the spawn guard: try the next spot
                    Debug.Log($"[StalkerDirector] Spawn Shadow across the street at {h.position}");
                    return true;
                }
                Debug.Log("[StalkerDirector] Shadow: FAILED, no spot across the street out of view");
                return false;
            }
            return false;
        }

        /// Ahead of you, you're walking towards it, and you can't see the spot.
        bool RollConditions(StalkerSpawnPoint pt, PlayerController player, AlleyState st, out string why)
        {
            Vector3 to = pt.Mouth - player.transform.position; to.y = 0f;
            Vector3 fwd = player.transform.forward; fwd.y = 0f;
            if (to.sqrMagnitude > 0.01f && Vector3.Angle(fwd, to) > aheadAngle) { why = "behind you"; return false; }
            if (requireApproach && st != null && st.approach < 0.3f) { why = "not walking towards it"; return false; }
            if (pt.requireOutOfView && (stalker.CanPlayerSee(pt.Mouth) || stalker.CanPlayerSee(pt.Deep))) { why = "in view"; return false; }
            why = "ok"; return true;
        }

        /// For the console / markers: could this point roll right now, and if not, why.
        public bool PointStatus(StalkerSpawnPoint pt, out string why)
        {
            var player = PlayerController.Instance;
            if (pt == null || player == null || stalker == null) { why = "-"; return false; }
            if (!pt.active) { why = "inactive"; return false; }
            float d = Vector3.Distance(pt.Mouth, player.transform.position);
            if (d >= alleyRadius) { why = $"{d:0} m, too far"; return false; }
            if (d < hardMinDistance) { why = $"{d:0} m, too close"; return false; }
            if (pt == lastUsed) { why = "used last"; return false; }
            alleys.TryGetValue(pt, out var st);
            if (st != null && !st.pending) { why = Time.time - st.lastRoll < alleyCooldown ? "rolled already" : "leave its radius first"; return false; }
            if (!RollConditions(pt, player, st, out why)) return false;
            why = $"{d:0} m, ready"; return true;
        }

        /// One-line state for the console.
        public string StatusLine()
        {
            string state = !directorEnabled ? "OFF" : Suspended ? "suspended (scripted encounter)" : stalker != null && stalker.Active ? $"waiting, stalker active ({stalker.State})" : cooldownTimer > 0f ? $"cooldown {cooldownTimer:0}s" : "ready";
            int ready = 0; if (points != null) foreach (var p in points) if (PointStatus(p, out _)) ready++;
            return $"Mix when a roll hits: point {pointWeight:0.#}, step out {stepOutWeight:0.#}, waiting ahead {waitAheadWeight:0.#}, shadow {shadowWeight:0.#}, echo {echoWeight:0.#}.{(EchoSteps.Active ? " Echo playing." : "")} " + $"Director {state}. Mode: {(useAlleyRolls ? $"spawn point rolls {alleyChance:0%} within {alleyRadius:0} m" : "legacy timer")}{(useLegacyTimer ? " + legacy timer" : "")}. " +
                   $"Next roll chance {CurrentChance:0%} ({Misses} misses since he last appeared). {PointCount} points, {ready} ready to roll now. Next roll possible in {Mathf.Max(0f, minSecondsBetweenRolls - (Time.time - lastAnyRoll)):0}s. Last used: {(lastUsed != null ? lastUsed.name : "-")}, last type: {LastType}. " +
                   $"Odds {alleyChance:0%} + {pityStep:0%} per miss (max {pityMax:0%}), cooldown {cooldown:0}s ({CooldownLeft:0}s left). " +
                   $"Since last encounter: {(lastEncounterEnd < 0f ? "-" : $"{Time.time - lastEncounterEnd:0}s")}, moving {DryTimer:0}/{drySpellSeconds:0}s (dry spell forces one). " +
                   $"Hits {hits}, wasted {failedHits}, dry spells forced {dryForced}, step outs {stepOuts}{(stepOutPoint != null ? " (one armed)" : "")}. " +
                   RightBehindLine + ".";
        }

        void OnGUI()
        {
            if (!ShowPoints || points == null) return;
            var cam = Camera.main; if (cam == null) return;
            var style = new GUIStyle(GUI.skin.label) { font = GameAssets.GameFont, fontSize = 12 };
            foreach (var pt in points)
            {
                if (pt == null) continue;
                Vector3 v = cam.WorldToViewportPoint(pt.Mouth + Vector3.up * 1.2f);
                if (v.z <= 0f || v.x < 0f || v.x > 1f || v.y < 0f || v.y > 1f) continue;
                bool ok = PointStatus(pt, out var why);
                style.normal.textColor = ok ? Color.green : new Color(0.75f, 0.75f, 0.75f);
                var p = new Vector2(v.x * Screen.width, (1f - v.y) * Screen.height);
                GUI.Label(new Rect(p.x - 6, p.y - 8, 20, 20), "+", style);
                GUI.Label(new Rect(p.x + 8, p.y - 8, 300, 20), $"{pt.kind}: {why}", style);
            }
        }

        float Chance(float sanity01) =>
            Mathf.Clamp01(baseChance + chancePerMinute * (sinceLast / 60f) + progressChance * progress + lowSanityChance * (1f - sanity01));

        static float SanityNow()
        {
            var p = PlayerController.Instance;
            var s = p != null ? p.GetComponent<Sanity>() : null;
            return s != null ? s.Normalized : 1f;
        }

        /// Force an encounter now (null = random type). Used by the dev console.
        public bool Force(EncounterType? t)
        {
            if (t == EncounterType.RightBehind)
            {
                if (stalker.Active) stalker.Despawn();
                ArmRightBehind(true);
                HUD.ShowMessage(rbArmed ? "Right Behind armed: look back while walking" : "Right Behind: can't arm now", 1.5f);
                return rbArmed;
            }
            bool ok = t == EncounterType.StepOut ? ForceStepOut() : TryEncounter(true, t);
            if (ok) HUD.ShowMessage($"Forced: {LastType}", 1.5f);
            else HUD.ShowMessage("No alley out of view in range", 1.5f);
            return ok;
        }

        // ================================================================ encounters

        /// Pick a type + spawn point and start an encounter. `forced` ignores the cooldown and suspension.
        public bool TryEncounter(bool forced) => TryEncounter(forced, null);

        /// Same, with a fixed encounter type (null = random).
        public bool TryEncounter(bool forced, EncounterType? fixedType)
        {
            var player = PlayerController.Instance;
            if (stalker == null || player == null || spawning) return false;
            if (stalker.Active)
            {
                if (!forced) return false;
                stalker.Despawn();
            }

            if (fixedType == EncounterType.WaitAhead || fixedType == EncounterType.Shadow || fixedType == EncounterType.Echo)
            {
                if (EchoSteps.Active) GetComponent<EchoSteps>().Stop();
                return TryFree(fixedType.Value);
            }
            var type = fixedType ?? (useAlleyRolls && !useLegacyTimer ? EncounterType.None : PickType());
            Vector3 pp = player.transform.position;

            if (type == EncounterType.Behind)
            {
                Vector3 behind = pp - player.transform.forward * Random.Range(minSpawnDistance, minSpawnDistance + 8f);
                if (UnityEngine.AI.NavMesh.SamplePosition(behind, out var hit, 5f, UnityEngine.AI.NavMesh.AllAreas)
                    && Vector3.Distance(hit.position, pp) >= hardMinDistance && !stalker.CanPlayerSee(hit.position))
                {
                    if (Launch(type, null, hit.position)) return true;
                }
                // type = EncounterType.Glimpse; // fall back   // GLIMPSE disabled (Alexander, Dec 10)
                type = EncounterType.None;     // fall back: whatever a spawn point allows
            }

            var candidates = new List<StalkerSpawnPoint>();
            foreach (var pt in points)
            {
                if (pt == null || !pt.active) continue;
                float d = Vector3.Distance(pt.Mouth, pp);
                if (d < Mathf.Max(minSpawnDistance, hardMinDistance) || d > maxSpawnDistance) continue;
                if (pt.requireOutOfView && stalker.CanPlayerSee(pt.Mouth)) continue;
                if (type != EncounterType.None && !pt.Allows(type)) continue;
                if (pt.requireOutOfView && (type == EncounterType.Deeper || type == EncounterType.Emerge || type == EncounterType.None) && stalker.CanPlayerSee(pt.Deep)) continue;
                candidates.Add(pt);
            }
            if (candidates.Count > 1) candidates.Remove(lastUsed);                     // not the same point twice in a row
            if (candidates.Count == 0)
            {
                // if (type == EncounterType.None) type = EncounterType.Glimpse;   // GLIMPSE disabled (Alexander, Dec 10)
                HUD.Log($"Director: no valid spawn point for {type}");
                Count($"no spawn point {Mathf.Max(minSpawnDistance, hardMinDistance):0}-{maxSpawnDistance:0} m away out of view ({type})");
                Debug.Log($"[StalkerDirector] {type}: FAILED, no spawn point {Mathf.Max(minSpawnDistance, hardMinDistance):0}-{maxSpawnDistance:0} m away that is out of view{(type == EncounterType.Deeper ? " (deep spot also out of view)" : "")}.");
                return false;
            }
            StalkerSpawnPoint chosen;
            if (forced)
            {
                // forced: nearest out-of-view point, preferring ones ahead of you
                chosen = null; float best = float.MaxValue;
                Vector3 fwd = player.transform.forward; fwd.y = 0f;
                foreach (var c in candidates)
                {
                    Vector3 to = c.Mouth - pp; to.y = 0f;
                    float score = to.magnitude + (Vector3.Angle(fwd, to) > aheadAngle ? 1000f : 0f);
                    if (score < best) { best = score; chosen = c; }
                }
            }
            else chosen = candidates[Random.Range(0, candidates.Count)];
            if (type == EncounterType.None) type = chosen.RandomType();
            return Launch(type, chosen, chosen.Mouth);
        }

        EncounterType PickType()
        {
            float cw = allowCrossingAndBehind ? crossingWeight : 0f, bw = allowCrossingAndBehind ? behindWeight : 0f;
            // GLIMPSE disabled (Alexander, Dec 10) (legacy timer pick)
            float total = /* glimpseWeight + */ deeperWeight + cw + bw + emergeWeight;
            float r = Random.value * total;
            // if ((r -= glimpseWeight) < 0f) return EncounterType.Glimpse;
            if ((r -= deeperWeight) < 0f) return EncounterType.Deeper;
            if ((r -= cw) < 0f) return EncounterType.Crossing;
            if ((r -= bw) < 0f) return EncounterType.Behind;
            return EncounterType.Emerge;
        }

        /// Start an encounter at a point. If the spawn guard refuses the spot, fall back: the mouth instead of the deep spot,
        /// another point out of view, then waiting ahead / shadow / echo. False = nothing could be placed.
        bool Launch(EncounterType type, StalkerSpawnPoint pt, Vector3 pos)
        {
            LastType = type;
            if (pt != null) lastUsed = pt;
            HUD.Log($"Director: {type}");
            Vector3 at = pt == null ? pos : type == EncounterType.Deeper || type == EncounterType.Emerge ? pt.Deep : pt.Mouth;
            Debug.Log($"[StalkerDirector] Spawn {type} at {(pt != null ? pt.name : "behind player")} pos {at}" + (type == EncounterType.Emerge ? $", walking out to {pt.StepOut}" : ""));
            if (lampFlickerWarning && type != EncounterType.Behind) { StartCoroutine(LaunchRoutine(type, pt, pos)); return true; }
            if (StartAt(type, pt, pos)) return true;
            return Fallback(type, pt);
        }

        bool StartAt(EncounterType type, StalkerSpawnPoint pt, Vector3 pos)
        {
            switch (type)
            {
                // case EncounterType.Glimpse: return stalker.BeginFrozen(pt.Mouth, type);   // GLIMPSE disabled (Alexander, Dec 10)
                case EncounterType.Deeper: return stalker.BeginFrozen(pt.Deep, type);
                case EncounterType.Crossing: return pt.crossTo != null && stalker.BeginWalk(pt.Mouth, pt.crossTo.Mouth, type, false);
                case EncounterType.Emerge: return stalker.BeginWalk(pt.Deep, pt.StepOut, type, true, emergeChaseDistance);
                case EncounterType.Behind: return stalker.BeginFollow(pos, type);
            }
            return false;
        }

        bool Fallback(EncounterType type, StalkerSpawnPoint pt)
        {
            // GLIMPSE disabled (Alexander, Dec 10): no more "Glimpse at the mouth instead of the deep spot" fallback
            // if (pt != null && type != EncounterType.Glimpse && StartAt(EncounterType.Glimpse, pt, pt.Mouth)) { LastType = EncounterType.Glimpse; Count("fallback used: mouth instead of deep spot"); return true; }
            var player = PlayerController.Instance;
            if (player != null && points != null)
            {
                Vector3 pp = player.transform.position;
                var list = new List<StalkerSpawnPoint>();
                foreach (var o in points)
                {
                    if (o == null || o == pt || !o.active) continue;
                    float d = Vector3.Distance(o.Mouth, pp);
                    if (d < Mathf.Max(minSpawnDistance, hardMinDistance) || d > maxSpawnDistance || stalker.CanPlayerSee(o.Mouth)) continue;
                    list.Add(o);
                }
                for (int i = 0; i < list.Count && i < 6; i++)
                {
                    var o = list[Random.Range(0, list.Count)];
                    var t = o.RandomType();
                    // if (StartAt(t, o, o.Mouth) || StartAt(t = EncounterType.Glimpse, o, o.Mouth)) { LastType = t; lastUsed = o; Count("fallback used: another spawn point"); return true; }   // GLIMPSE disabled (Alexander, Dec 10)
                    if (StartAt(t, o, o.Mouth)) { LastType = t; lastUsed = o; Count("fallback used: another spawn point"); return true; }
                }
            }
            foreach (var t in new[] { EncounterType.WaitAhead, EncounterType.Shadow, EncounterType.Echo })
                if (TryFree(t)) { Count("fallback used: " + t); return true; }
            return false;
        }

        IEnumerator LaunchRoutine(EncounterType type, StalkerSpawnPoint pt, Vector3 pos)
        {
            spawning = true;
            yield return Flicker(pos);
            spawning = false;
            if (!StartAt(type, pt, pos)) Fallback(type, pt);
        }

        // ================================================================ dry spell

        void UpdateDrySpell(bool blocked)
        {
            var p = PlayerController.Instance;
            if (stalker.Active || EchoSteps.Active || stepOutPoint != null || RightBehindArmed) { DryTimer = 0f; return; }
            if (blocked || drySpellSeconds <= 0f || p == null) return;
            if (p.CurrentSpeed > 0.6f && !DevConsole.IsOpen) DryTimer += Time.deltaTime;
            if (DryTimer < drySpellSeconds || cooldownTimer > 0f || Time.time < dryRetryAt) return;
            // forced: an encounter at a point out of view, or waiting ahead / shadow / echo (same mix as a hit)
            var type = PickHitType();
            if (type == EncounterType.RightBehind) { ArmRightBehind(false); dryForced++; Misses = 0; DryTimer = 0f; HUD.Log("Director: dry spell, armed Right Behind"); return; }
            bool ok = type == EncounterType.None || type == EncounterType.StepOut ? TryEncounter(false, null) : TryFree(type);
            if (!ok) ok = TryEncounter(false, null) || TryFree(EncounterType.WaitAhead) || TryFree(EncounterType.Shadow) || TryFree(EncounterType.Echo);
            if (!ok) { dryRetryAt = Time.time + 3f; Count("dry spell: nothing could be placed (retrying)"); return; }
            dryForced++; Misses = 0; DryTimer = 0f;
            HUD.Log($"Director: dry spell, forced {LastType}");
            Debug.Log($"[StalkerDirector] Dry spell ({drySpellSeconds:0}s moving without an encounter): forced {LastType}");
        }

        // ================================================================ right behind

        bool rbArmed, rbForced; float rbArmedAt, rbNextAllowed = -1f, rbRetryAt, rbSampleT;
        int rightBehinds;
        readonly List<(float t, Vector3 pos, float yaw)> rbHist = new List<(float, Vector3, float)>();
        OfficeDoor officeDoor; bool officeLooked;

        public bool RightBehindArmed => rbArmed;
        bool RightBehindReady => !rbArmed && Time.time >= rbNextAllowed;
        public string RightBehindLine => rbArmed ? $"Right Behind ARMED ({Mathf.Max(0f, rightBehindArmTime - (Time.time - rbArmedAt)):0}s left: look back while walking)"
            : Time.time < rbNextAllowed ? $"Right Behind cooldown {rbNextAllowed - Time.time:0}s (fired {rightBehinds}x)" : $"Right Behind ready (weight {rightBehindWeight:0.#}, fired {rightBehinds}x)";

        void ArmRightBehind(bool forced)
        {
            // never during a chase (or its fade-out), another encounter or a blackout (Alexander: "never during a chase")
            if (MustDisarm(stalker.Active, EchoSteps.Active, Blackout.Active)) { Count("right behind: not armed (encounter or blackout on)"); return; }
            rbArmed = true; rbForced = forced; rbArmedAt = Time.time; rbRetryAt = 0f; rbHist.Clear();
            LastType = EncounterType.RightBehind;
            HUD.Log("Right Behind: armed");
            Debug.Log($"[StalkerDirector] Right Behind armed{(forced ? " (console)" : "")}: fires on your next look-back within {rightBehindArmTime:0}s");
        }

        void DisarmRightBehind(string why)
        {
            rbArmed = false; rbHist.Clear();
            HUD.Log("Right Behind: " + why);
            Debug.Log("[StalkerDirector] Right Behind disarmed: " + why);
        }

        void UpdateRightBehind()
        {
            if (!rbArmed) return;
            // a chase / another encounter / a blackout started while armed: disarm for good, so it can't fire right after it
            if (MustDisarm(stalker.Active, EchoSteps.Active, Blackout.Active)) { DisarmRightBehind(stalker.Active ? $"disarmed: {stalker.Encounter} ({stalker.State}) started" : EchoSteps.Active ? "disarmed: echo started" : "disarmed: blackout"); return; }
            if (DevConsole.IsOpen) { rbArmedAt += Time.deltaTime; return; }   // the console pauses the clock
            if (Time.time - rbArmedAt > rightBehindArmTime) { DisarmRightBehind("you didn't look back in time"); return; }
            var p = PlayerController.Instance; var cam = Camera.main;
            if (p == null || cam == null) return;
            Vector3 pp = p.transform.position;
            float yaw = cam.transform.eulerAngles.y;
            // 20 samples a second of where you are and where you look (not per frame: 1000+ fps would mean thousands)
            if (Time.time - rbSampleT >= 0.05f) { rbSampleT = Time.time; rbHist.Add((Time.time, pp, yaw)); }
            while (rbHist.Count > 0 && Time.time - rbHist[0].t > 1.6f) rbHist.RemoveAt(0);
            if (Time.time < rbRetryAt) return;
            if (!LookBackStarted(pp, yaw, cam.transform.forward, out Vector3 heading)) return;
            if (!RightBehindAllowedNow(p, out string gate)) { rbRetryAt = Time.time + 1f; Blocked(gate); return; }
            if (!RightBehindSpot(pp, heading, out Vector3 spot, out string why))
            {
                rbRetryAt = Time.time + 1f;   // no spot: skip this turn, stays armed, no cooldown
                Count("right behind: " + why);
                Blocked(why);
                return;
            }
            if (!stalker.BeginRightBehind(spot)) { rbRetryAt = Time.time + 1f; Count("right behind: spawn refused"); Blocked("spawn refused: " + StalkerAI.LastRejected); return; }
            rbArmed = false; rbHist.Clear(); rightBehinds++;
            rbNextAllowed = Time.time + rightBehindCooldown;
            LastType = EncounterType.RightBehind;
            HUD.Log("Right Behind: you looked back");
        }

        /// A look-back happened but Right Behind couldn't fire: say why on the debug HUD (and the log).
        void Blocked(string why)
        {
            HUD.Log("Right Behind: look-back blocked (" + why + ")");
            Debug.Log("[StalkerDirector] Right Behind: look-back, but blocked (" + why + ")");
        }

        /// The gates: walking or running, no chase or other encounter, after the first chase, not lighting a cigarette,
        /// no blackout, not near the office, game running.
        public bool RightBehindAllowedNow(PlayerController p, out string why)
        {
            var sm = p.GetComponent<Smoking>();
            if (!officeLooked) { officeLooked = true; officeDoor = FindAnyObjectByType<OfficeDoor>(); }
            float office = officeDoor != null ? Flat(officeDoor.transform.position - p.transform.position).magnitude : float.MaxValue;
            return RightBehindGate(directorEnabled, stalker.Active || EchoSteps.Active || spawning, Blackout.Active || Blackout.Protected,
                RunState.EventsUnlocked, Suspended, GameSession.Instance == null || GameSession.Instance.CanPause, p.CurrentSpeed,
                sm != null && sm.Phase == SmokePhase.Lighting, office, rbForced, out why);
        }

        /// Never while the stalker is out at all (any encounter, a chase, its fade-out), never in a blackout.
        public static bool MustDisarm(bool stalkerActive, bool echoActive, bool blackout) => stalkerActive || echoActive || blackout;

        /// Pure gate (tested headless): may a look-back fire Right Behind now?
        public static bool RightBehindGate(bool directorOn, bool encounterOn, bool blackout, bool unlocked, bool suspended, bool playing,
            float speed, bool lighting, float officeDist, bool forced, out string why)
        {
            why = "";
            if (!directorOn && !forced) { why = "director off"; return false; }
            if (encounterOn) { why = "a chase or another encounter is on"; return false; }
            if (blackout) { why = "blackout"; return false; }
            if (!unlocked && !forced) { why = "waiting for the first chase"; return false; }
            if (suspended && !forced) { why = "director suspended (scripted / rare event)"; return false; }
            if (!playing) { why = "not playing"; return false; }
            if (speed < 1.0f) { why = "not walking"; return false; }
            if (lighting) { why = "lighting a cigarette"; return false; }
            if (officeDist < 25f) { why = "at the office"; return false; }
            return true;
        }

        /// A fast turn away from the way you've been walking: the camera is past Spawn Angle from your heading and
        /// turned that far (most of it) within Look Back Window. heading = where you came from -> to (last ~1 s).
        bool LookBackStarted(Vector3 pp, float yaw, Vector3 camFwd, out Vector3 heading) =>
            LookBack(rbHist, Time.time, pp, yaw, camFwd, lookBackSpawnAngle, lookBackWindow, lookBackSnap, out heading);

        /// Pure (tested headless). hist = (time, position, camera yaw) samples, oldest first.
        public static bool LookBack(List<(float t, Vector3 pos, float yaw)> hist, float now, Vector3 pp, float yaw, Vector3 camFwd,
            float spawnAngle, float window, out Vector3 heading) => LookBack(hist, now, pp, yaw, camFwd, spawnAngle, window, spawnAngle * 0.75f, out heading);

        /// snap = degrees the camera must have turned within `window` (oldest sample inside the window -> now).
        public static bool LookBack(List<(float t, Vector3 pos, float yaw)> hist, float now, Vector3 pp, float yaw, Vector3 camFwd,
            float spawnAngle, float window, float snap, out Vector3 heading)
        {
            heading = Vector3.zero;
            if (hist.Count < 4) return false;
            Vector3 past = hist[0].pos;
            foreach (var h in hist) if (now - h.t <= 1.1f) { past = h.pos; break; }
            heading = Flat(pp - past);
            if (heading.magnitude < 1.2f) return false;   // you haven't really been going anywhere
            heading.Normalize();
            float off = Vector3.Angle(Flat(camFwd), heading);
            if (off < spawnAngle) return false;
            float oldYaw = yaw;
            foreach (var h in hist) if (now - h.t <= window) { oldYaw = h.yaw; break; }
            return Mathf.Abs(Mathf.DeltaAngle(oldYaw, yaw)) >= snap;   // a real snap round, not a slow look
        }

        static readonly Collider[] rbOverlap = new Collider[16];
        /// 0.6-0.8 m behind your back (opposite your heading), on the NavMesh, reachable in a straight line from you
        /// (no wall or prop in between) and with room for his body (no collider in his capsule).
        public bool RightBehindSpot(Vector3 pp, Vector3 heading, out Vector3 spot, out string why)
        {
            var player = PlayerController.Instance;
            if (!RightBehindSpotCore(pp, heading, Random.Range(rightBehindDistance.x, rightBehindDistance.y), rightBehindDistance.y + 0.2f,
                player != null ? player.transform : null, stalker.transform, out spot, out why)) return false;
            if (stalker.CanPlayerSee(spot)) { why = "already in view"; return false; }
            return true;
        }

        /// Pure (tested headless on the towns): `dist` behind your back (opposite heading), on the NavMesh, reachable in a
        /// straight line on the NavMesh, nothing solid between your chest/eyes and his body, and room for his body.
        public static bool RightBehindSpotCore(Vector3 pp, Vector3 heading, float dist, float maxDist, Transform ignoreA, Transform ignoreB, out Vector3 spot, out string why)
        {
            spot = Vector3.zero; why = "";
            if (!UnityEngine.AI.NavMesh.SamplePosition(pp, out var me, 1.0f, UnityEngine.AI.NavMesh.AllAreas)) { why = "you're off the NavMesh"; return false; }
            Vector3 want = me.position - heading * dist;
            if (!UnityEngine.AI.NavMesh.SamplePosition(want, out var h, 0.25f, UnityEngine.AI.NavMesh.AllAreas)) { why = "no ground behind you"; return false; }
            if (UnityEngine.AI.NavMesh.Raycast(me.position, h.position, out _, UnityEngine.AI.NavMesh.AllAreas)) { why = "wall or edge behind you"; return false; }
            float d = Flat(h.position - me.position).magnitude;
            if (d < 0.45f || d > maxDist) { why = $"spot {d:0.00} m away"; return false; }
            if (Mathf.Abs(h.position.y - me.position.y) > 0.5f) { why = "height step behind you"; return false; }
            if (!Physics.Raycast(h.position + Vector3.up * 1.0f, Vector3.down, out var gh, 1.6f, ~0, QueryTriggerInteraction.Ignore) || Mathf.Abs(gh.point.y - h.position.y) > 0.4f)
            { why = "no solid ground under him"; return false; }
            // his body from 0.1 m up: a curb, bollard or step right where he'd stand counts as blocked too
            int n = Physics.OverlapCapsuleNonAlloc(h.position + Vector3.up * 0.32f, h.position + Vector3.up * 1.6f, 0.22f, rbOverlap, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = rbOverlap[i];
                if (c == null || (ignoreA != null && c.transform.IsChildOf(ignoreA)) || (ignoreB != null && c.transform.IsChildOf(ignoreB))) continue;
                why = $"blocked by {c.name}"; return false;
            }
            foreach (float y in new[] { 0.9f, 1.5f })   // a pole / sign / thin wall between you and him
                if (Physics.Linecast(me.position + Vector3.up * y, h.position + Vector3.up * y, out var lh, ~0, QueryTriggerInteraction.Ignore)
                    && !(ignoreA != null && lh.transform.IsChildOf(ignoreA)) && !(ignoreB != null && lh.transform.IsChildOf(ignoreB)))
                { why = $"{lh.collider.name} between you"; return false; }
            spot = h.position;
            return true;
        }

        // ================================================================ step out

        Vector3 stepOutHeading; float stepOutReleasedAt;

        /// 3-5 m ahead of you on your line of travel (on the NavMesh, never closer than 3 m).
        Vector3 InYourPath(Vector3 pp)
        {
            Vector3 h = stepOutHeading == Vector3.zero ? Vector3.forward : stepOutHeading;
            float along = Mathf.Clamp(Vector3.Dot(stepOutPoint.Mouth - pp, h), 3f, 5f);
            Vector3 target = pp + h * along;
            if (UnityEngine.AI.NavMesh.SamplePosition(target, out var hit, 1.5f, UnityEngine.AI.NavMesh.AllAreas))
            {
                Vector3 off = hit.position - pp; off.y = 0f;
                if (off.magnitude >= 3f) target = hit.position;
                else target = pp + h * 3f;
            }
            return target;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        bool ArmStepOut(StalkerSpawnPoint pt)
        {
            if (pt == null || !pt.stalkerAlley || pt.kind != SpawnKind.AlleyMouth) return false;   // only the cluttered dead-end stalker alleys, never doorways
            Vector3 fwd = pt.transform.forward; fwd.y = 0f; fwd.Normalize();
            Vector3 to = pt.Mouth + fwd * 3.5f;
            if (UnityEngine.AI.NavMesh.SamplePosition(to, out var h, 2.5f, UnityEngine.AI.NavMesh.AllAreas)) to = h.position; else to = pt.StepOut;
            foreach (float back in new[] { 2.5f, 4f, 6f, pt.depth })
            {
                Vector3 hide = pt.Mouth - fwd * Mathf.Min(back, Mathf.Max(pt.depth, 2.5f));
                if (stalker.CanPlayerSee(hide)) continue;
                if (!stalker.BeginStepOut(hide, to)) continue;
                stepOutPoint = pt; stepOutArmedAt = Time.time;
                LastType = EncounterType.StepOut; lastUsed = pt;
                Debug.Log($"[StalkerDirector] Step Out armed at {pt.name}: hiding {back:0.#} m inside, will walk out to {to}");
                return true;
            }
            return false;
        }

        /// Console: arm a Step Out at the nearest suitable point ahead of you (16-40 m, hiding spot out of view).
        bool ForceStepOut()
        {
            var player = PlayerController.Instance; if (player == null || points == null) return false;
            if (stalker.Active) stalker.Despawn();
            if (EchoSteps.Active) GetComponent<EchoSteps>().Stop();
            Vector3 pp = player.transform.position, fwd = player.transform.forward; fwd.y = 0f;
            foreach (var o in AlleysAhead(60f)) if (ArmStepOut(o)) return true;
            return false;
        }

        /// Stalker alleys (cluttered dead ends) ahead of you, nearest first: within maxDist, more than stepOutMax + 2 m away.
        List<StalkerSpawnPoint> AlleysAhead(float maxDist)
        {
            var player = PlayerController.Instance; var list = new List<StalkerSpawnPoint>();
            if (player == null || points == null) return list;
            Vector3 pp = player.transform.position, fwd = player.Velocity; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.25f) { fwd = player.transform.forward; fwd.y = 0f; }
            foreach (var o in points)
            {
                if (o == null || !o.active || !o.stalkerAlley) continue;
                Vector3 t = o.Mouth - pp; t.y = 0f; float d = t.magnitude;
                if (d < stepOutMax + 2f || d > maxDist || Vector3.Angle(fwd, t) > 60f) continue;
                list.Add(o);
            }
            list.Sort((a, b) => Flat(a.Mouth - pp).sqrMagnitude.CompareTo(Flat(b.Mouth - pp).sqrMagnitude));
            return list;
        }
        StalkerSpawnPoint AlleyAhead(float maxDist) { var l = AlleysAhead(maxDist); return l.Count > 0 ? l[0] : null; }

        void UpdateStepOut()
        {
            if (stepOutPoint == null) return;
            if (!stalker.Active || stalker.Encounter != EncounterType.StepOut) { stepOutPoint = null; return; }
            if (stalker.StepOutPhase == 2) { stepOuts++; stepOutPoint = null; return; }
            var player = PlayerController.Instance; if (player == null) return;
            Vector3 pp = player.transform.position;
            Vector3 to = stepOutPoint.Mouth - pp; to.y = 0f;
            float d = to.magnitude;
            Vector3 fwd = player.transform.forward; fwd.y = 0f;
            // where you're going (not where you look)
            Vector3 vel = player.Velocity; vel.y = 0f;
            if (vel.sqrMagnitude > 0.25f) stepOutHeading = vel.normalized; else if (stepOutHeading == Vector3.zero) stepOutHeading = fwd.normalized;
            if (stalker.StepOutPhase == 1) { if (stepOutReleasedAt < stepOutArmedAt) stepOutReleasedAt = Time.time; if (Time.time - stepOutReleasedAt < 3f) stalker.SetStepOutTarget(InYourPath(pp)); return; }   // keep him landing in front of you (then he just stands there)
            if (d >= stepOutMin && d <= stepOutMax && vel.sqrMagnitude > 0.25f && Vector3.Angle(stepOutHeading, to) < 30f)
            {
                stalker.ReleaseStepOut(InYourPath(pp));
                stepOutReleasedAt = Time.time;
                Debug.Log($"[StalkerDirector] Step Out: stepping into your path at {d:0} m");
                return;
            }
            // you went somewhere else entirely, or took too long: gone
            if ((d > alleyRadius + 10f || Time.time - stepOutArmedAt > 45f) && !stalker.IsSeen)
            {
                Count("step out: you never came along (despawned)");
                stalker.Despawn(); stepOutPoint = null;
            }
        }

        IEnumerator Flicker(Vector3 near)
        {
            Light best = null; float bestD = flickerSearchRadius;
            foreach (var l in FindObjectsByType<Light>())
            {
                if (l.type == LightType.Directional || !l.enabled) continue;
                float d = Vector3.Distance(l.transform.position, near);
                if (d < bestD) { bestD = d; best = l; }
            }
            if (best == null) yield break;
            float baseI = best.intensity, t = 0f;
            while (t < flickerSeconds)
            {
                best.intensity = Random.value < 0.45f ? baseI * Random.Range(0f, 0.25f) : baseI;
                float wait = Random.Range(0.04f, 0.14f);
                t += wait;
                yield return new WaitForSeconds(wait);
            }
            best.intensity = baseI;
        }
    }
}

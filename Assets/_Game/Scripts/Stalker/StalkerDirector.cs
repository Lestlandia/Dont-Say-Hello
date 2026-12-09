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
        [Range(0f, 1f)] public float alleyChance = 0.1f;
        [Tooltip("Pity: every missed roll adds this much (0.04 = +4 points) to the next roll's chance; reset when he appears.")]
        [Range(0f, 0.5f)] public float pityStep = 0.04f;
        [Tooltip("Pity cap: the chance never goes above this (0.5 = 50%).")]
        [Range(0f, 1f)] public float pityMax = 0.5f;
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
        [Tooltip("Weight: Waiting ahead - he stands in the middle of the street ahead of you, on your route.")]
        public float waitAheadWeight = 1f;
        [Tooltip("Waiting ahead: if you haven't seen him (on screen, in line of sight) after this many seconds, he is quietly placed again further ahead. 0 = off.")]
        public float waitAheadUnseenReplace = 45f;
        public float WaitUnseenTimer { get; private set; }
        [Tooltip("Weight: Shadowing - he walks along the other side of the street at your pace.")]
        public float shadowWeight = 1f;
        [Tooltip("Weight: Echo - only footsteps behind you that copy yours.")]
        public float echoWeight = 1f;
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
        public float cooldown = 25f;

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
        public float glimpseWeight = 3f;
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
        public bool Suspended => ScriptedEncounter.AnyActive || !ScriptedEncounter.FirstEncounterDone;

        StalkerSpawnPoint[] points;
        class AlleyState { public bool inside, pending; public float lastRoll = -9999f, prevDist = -1f, approach; }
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

            bool blocked = stalker.Active || EchoSteps.Active || !directorEnabled || Suspended || spawning;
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
                if (inside && !st.inside) st.pending = Time.time - st.lastRoll >= alleyCooldown; // just walked in
                if (!inside) st.pending = false;
                st.inside = inside;

                if (!st.pending || blocked || cooldownTimer > 0f) continue;
                if (Time.time - lastAnyRoll < minSecondsBetweenRolls) continue;
                if (d < hardMinDistance) { st.pending = false; continue; }                 // too close, he'd pop in
                if (pt == lastUsed) { st.pending = false; continue; }                      // never the same point twice in a row
                if (!RollConditions(pt, player, st, out _)) continue;                      // wait: behind you / not approaching / in view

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
                    Misses = 0;
                    lastUsed = pt;
                    var type = PickHitType();
                    if (type != EncounterType.None && TryFree(type)) { recentRolls[0] += " -> " + type; return; }
                    type = pt.RandomType();
                    recentRolls[0] += " -> " + type;
                    Launch(type, pt, pt.Mouth);
                    return;
                }
                return; // one roll per frame at most
            }
        }

        /// None = an encounter at the point; otherwise one of the free encounter types, by weight.
        EncounterType PickHitType()
        {
            float total = pointWeight + waitAheadWeight + shadowWeight + echoWeight;
            if (total <= 0f) return EncounterType.None;
            float r = Random.value * total;
            if ((r -= pointWeight) < 0f) return EncounterType.None;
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
                Vector3? dest = Map != null && Map.destination != null ? Map.destination.position : (Vector3?)null;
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
            return $"Mix when a roll hits: point {pointWeight:0.#}, waiting ahead {waitAheadWeight:0.#}, shadow {shadowWeight:0.#}, echo {echoWeight:0.#}.{(EchoSteps.Active ? " Echo playing." : "")} " + $"Director {state}. Mode: {(useAlleyRolls ? $"spawn point rolls {alleyChance:0%} within {alleyRadius:0} m" : "legacy timer")}{(useLegacyTimer ? " + legacy timer" : "")}. " +
                   $"Next roll chance {CurrentChance:0%} ({Misses} misses since he last appeared). {PointCount} points, {ready} ready to roll now. Next roll possible in {Mathf.Max(0f, minSecondsBetweenRolls - (Time.time - lastAnyRoll)):0}s. Last used: {(lastUsed != null ? lastUsed.name : "-")}, last type: {LastType}.";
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
            bool ok = TryEncounter(true, t);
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
                    Launch(type, null, hit.position);
                    return true;
                }
                type = EncounterType.Glimpse; // fall back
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
                if (type == EncounterType.None) type = EncounterType.Glimpse;
                HUD.Log($"Director: no valid spawn point for {type}");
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
            Launch(type, chosen, chosen.Mouth);
            return true;
        }

        EncounterType PickType()
        {
            float cw = allowCrossingAndBehind ? crossingWeight : 0f, bw = allowCrossingAndBehind ? behindWeight : 0f;
            float total = glimpseWeight + deeperWeight + cw + bw + emergeWeight;
            float r = Random.value * total;
            if ((r -= glimpseWeight) < 0f) return EncounterType.Glimpse;
            if ((r -= deeperWeight) < 0f) return EncounterType.Deeper;
            if ((r -= cw) < 0f) return EncounterType.Crossing;
            if ((r -= bw) < 0f) return EncounterType.Behind;
            return EncounterType.Emerge;
        }

        void Launch(EncounterType type, StalkerSpawnPoint pt, Vector3 pos)
        {
            LastType = type;
            if (pt != null) lastUsed = pt;
            HUD.Log($"Director: {type}");
            Vector3 at = pt == null ? pos : type == EncounterType.Deeper || type == EncounterType.Emerge ? pt.Deep : pt.Mouth;
            Debug.Log($"[StalkerDirector] Spawn {type} at {(pt != null ? pt.name : "behind player")} pos {at}" + (type == EncounterType.Emerge ? $", walking out to {pt.StepOut}" : ""));
            StartCoroutine(LaunchRoutine(type, pt, pos));
        }

        IEnumerator LaunchRoutine(EncounterType type, StalkerSpawnPoint pt, Vector3 pos)
        {
            spawning = true;
            if (lampFlickerWarning && type != EncounterType.Behind) yield return Flicker(pos);
            spawning = false;
            switch (type)
            {
                case EncounterType.Glimpse: stalker.BeginFrozen(pt.Mouth, type); break;
                case EncounterType.Deeper: stalker.BeginFrozen(pt.Deep, type); break;
                case EncounterType.Crossing: stalker.BeginWalk(pt.Mouth, pt.crossTo.Mouth, type, false); break;
                case EncounterType.Emerge: stalker.BeginWalk(pt.Deep, pt.StepOut, type, true, emergeChaseDistance); break;
                case EncounterType.Behind: stalker.BeginFollow(pos, type); break;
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

using UnityEngine;
using UnityEngine.AI;

namespace DontSayHello
{
    /// Punishes camping under a street lamp to regain sanity.
    ///   - stand in the same LightZone for `warnAfter` s: the lamp starts to buzz and flicker, worse and worse
    ///   - the flicker has no sanity effect: the lamp still heals as usual
    ///   - at `dieAfter` s it goes out for `darkTime` s: the buzz cuts out, silence. Staying in its pool (or within
    ///     `deadPoolRange` m of the lamp) drains sanity steeply (Difficulty.LampDeadDrain: 4 / 6 / 9 per second),
    ///     instead of the normal dark drain. Leaving it stops that at once.
    ///   - he is never involved (Alexander, Dec 10): no spawn, no chase, no stinger.
    /// Stepping out of the light only resets the timer after `resetAfterOut` s outside (so hopping out and back in doesn't help).
    /// Added automatically next to the StalkerDirector. Console: lampcamp
    public class LampCamp : MonoBehaviour
    {
        [Header("Timing (seconds)")]
        public bool campingEnabled = true;
        [Tooltip("Continuous time in the same lamp before it starts to buzz and flicker.")]
        public float warnAfter = 20f;
        [Tooltip("Time in the same lamp before it dies.")]
        public float dieAfter = 35f;
        [Tooltip("How long the lamp stays dead.")]
        public float darkTime = 30f;
        [Tooltip("Time outside the light before the camping timer resets.")]
        public float resetAfterOut = 10f;
        [Tooltip("Lower sanity = the lamp gives up sooner (timers x this at 0 sanity).")]
        [Range(0.3f, 1f)] public float timeScaleAtZeroSanity = 0.7f;

        [Header("When it dies")]
        [Tooltip("Old: sanity drain per second in the dead lamp's pool. Now Difficulty.LampDeadDrain (4 / 6 / 9), replacing the dark drain.")]
        public float darkDrain = 1.5f;
        [Tooltip("The steep drain applies within this distance of the dead lamp (m), or inside its pool if that is bigger.")]
        public float deadPoolRange = 6f;
        [Tooltip("He appears this far from you, at the edge of the dark.")]
        public float appearMin = 8f, appearMax = 12f;
        [Tooltip("Still standing in the dead lamp's pool this long after he appears = chase.")]
        public float stayChaseTime = 5f;
        [Tooltip("Looking at him this long = chase.")]
        public float stareChaseTime = 3f;
        [Tooltip("He also needs the director's cooldown to be over (otherwise only the lamp dies).")]
        public bool respectDirectorCooldown = true;

        [Header("Lamp")]
        [Tooltip("Buzz volume at full flicker.")]
        [Range(0f, 1f)] public float buzzVolume = 0.35f;

        // state
        LightZone campZone;
        float campTime, outTime;
        LightZone deadZone; Light deadLight; float deadLightBase, deadTimer, deadRadius; Vector3 deadCenter;
        Light flickerLight; float flickerBase = -1f;
        AudioSource buzz; float flickerWait;
        bool hisTurn; float stayTimer, stareTimer;

        public float CampTime => campTime;
        public string Status => deadZone != null ? $"lamp dead {deadTimer:0}s{(inDeadPool ? $" (in its pool: -{Difficulty.LampDeadDrain:0}/s)" : "")}" :
            campZone != null ? $"camping {campTime:0}/{Scaled(dieAfter):0}s" : "-";

        void Awake()
        {
            buzz = new GameObject("Lamp Buzz").AddComponent<AudioSource>();
            buzz.transform.SetParent(transform, false);
            buzz.clip = MakeBuzz(); buzz.loop = true; buzz.playOnAwake = false;
            buzz.spatialBlend = 1f; buzz.minDistance = 2f; buzz.maxDistance = 25f; buzz.volume = 0f;
        }

        float SanityK()
        {
            var p = PlayerController.Instance;
            var s = p != null ? p.GetComponent<Sanity>() : null;
            return s != null ? Mathf.Lerp(timeScaleAtZeroSanity, 1f, s.Normalized) : 1f;
        }
        float Scaled(float t) => t * SanityK();

        void Update()
        {
            var p = PlayerController.Instance;
            if (p == null) return;
            var sanity = p.GetComponent<Sanity>();

            if (deadZone != null) { UpdateDead(p, sanity); return; }
            // nothing at all (no flicker, buzz, lamp death) before the first encounter has happened
            if (!RunState.EventsUnlocked) { StopFlicker(); campZone = null; campTime = 0f; return; }
            if (!campingEnabled || sanity == null) { StopFlicker(); return; }

            var here = sanity.CurrentLight;
            if (here != null)
            {
                if (here != campZone) { StopFlicker(); campZone = here; campTime = 0f; }
                outTime = 0f;
                campTime += Time.deltaTime;
            }
            else if (campZone != null)
            {
                outTime += Time.deltaTime;
                if (outTime >= resetAfterOut) { campZone = null; campTime = 0f; StopFlicker(); }
            }

            if (campZone == null) return;
            float warn = Scaled(warnAfter), die = Scaled(dieAfter);
            if (campTime >= die) { Kill(campZone); return; }
            if (campTime >= warn) Flicker(campZone, Mathf.InverseLerp(warn, die, campTime));   // only flicker + buzz: no sanity effect (Alexander)
            else StopFlicker();
        }

        // ---------------------------------------------------------------- flicker / buzz

        static Light LampLight(LightZone z)
        {
            var root = z.transform.parent != null ? z.transform.parent : z.transform;
            return root.GetComponentInChildren<Light>();
        }

        void Flicker(LightZone z, float k)
        {
            var l = LampLight(z);
            if (l != flickerLight) { StopFlicker(); flickerLight = l; flickerBase = l != null ? l.intensity : -1f; }
            flickerWait -= Time.deltaTime;
            if (flickerWait > 0f) return;
            flickerWait = Random.Range(0.04f, 0.13f);   // not every frame (frame-rate independent)
            if (flickerLight != null)
            {
                // drop-outs get more frequent and longer as k goes 0 -> 1
                bool drop = Random.value < Mathf.Lerp(0.02f, 0.35f, k);
                float target = drop ? flickerBase * Random.Range(0f, 0.3f) : flickerBase * Random.Range(0.85f, 1f);
                flickerLight.intensity = target;
                buzz.transform.position = flickerLight.transform.position;
            }
            if (!buzz.isPlaying) buzz.Play();
            buzz.volume = buzzVolume * Mathf.Lerp(0.25f, 1f, k) * (Random.value < 0.1f ? 0.3f : 1f);
            buzz.pitch = 1f + Random.Range(-0.03f, 0.03f);
        }

        void StopFlicker()
        {
            if (flickerLight != null && flickerBase >= 0f) flickerLight.intensity = flickerBase;
            flickerLight = null; flickerBase = -1f;
            if (buzz != null && buzz.isPlaying) buzz.Stop();
        }

        // ---------------------------------------------------------------- lamp death

        void Kill(LightZone z)
        {
            StopFlicker();
            deadZone = z;
            deadLight = LampLight(z);
            deadLightBase = deadLight != null ? deadLight.intensity : 0f;
            if (deadLight != null) { deadLight.enabled = false; deadLight.intensity = 0f; }   // 0 also hides LampVisuals (pool + glow)
            var sc = z.GetComponent<SphereCollider>();
            deadCenter = sc != null ? z.transform.TransformPoint(sc.center) : z.transform.position;
            deadRadius = sc != null ? sc.radius * Mathf.Max(z.transform.lossyScale.x, z.transform.lossyScale.z) : 3.5f;
            z.gameObject.SetActive(false);   // no more regen (re-activating later fires OnTriggerEnter again)
            deadTimer = darkTime;
            campZone = null; campTime = 0f; outTime = 0f;
            stayTimer = 0f; stareTimer = 0f;
            HUD.Log("Lamp died (camping)");
            // the buzz has just cut out (StopFlicker): silence. No stinger, no red hit (stingers are for him only).
            var glitch = FindAnyObjectByType<SanityGlitch>();
            if (glitch != null) glitch.Burst(0.4f, 0.7f);   // short monochrome glitch (the sanity glitch, not the red jumpscare)

            /* LAMP CAMP stalker disabled (Alexander, Dec 10)
            var st = StalkerAI.Instance;
            var dir = StalkerDirector.Instance;
            bool free = st != null && !st.Active && !EchoSteps.Active && !ScriptedEncounter.AnyActive
                        && (dir == null || (dir.directorEnabled && (!respectDirectorCooldown || dir.CooldownLeft <= 0f)));
            hisTurn = false;
            if (free && FindSpot(out var spot))
            {
                st.BeginFrozen(spot, EncounterType.LampCamp);
                hisTurn = true;
                Debug.Log($"[LampCamp] Lamp died, stalker at the edge of the dark {spot}");
            }
            else Debug.Log("[LampCamp] Lamp died" + (free ? ", no spot for him" : ", stalker busy / on cooldown"));
            if (st != null) st.PlayStinger();
            */
            hisTurn = false;
            Debug.Log($"[LampCamp] Lamp died at {deadCenter:F0}: steep drain {Difficulty.LampDeadDrain:0}/s within {Mathf.Max(deadRadius + 0.5f, deadPoolRange):0.0} m for {darkTime:0}s");
        }

        bool inDeadPool;
        /// Pure (tested headless): seconds from `from` sanity to 0 at the steep drain.
        public static float SecondsToEmpty(float from, float drainPerSecond) => drainPerSecond <= 0f ? float.PositiveInfinity : from / drainPerSecond;

        void UpdateDead(PlayerController p, Sanity sanity)
        {
            Vector3 pp = p.transform.position;
            bool inPool = Flat(pp - deadCenter).magnitude <= Mathf.Max(deadRadius + 0.5f, deadPoolRange);
            inDeadPool = inPool;
            if (inPool && sanity != null) sanity.OverrideRate(-Difficulty.LampDeadDrain, "dead lamp");   // replaces the dark drain

            /* LAMP CAMP stalker disabled (Alexander, Dec 10)
            var st = StalkerAI.Instance;
            if (hisTurn && st != null)
            {
                if (st.Encounter != EncounterType.LampCamp || st.State != StalkerState.Frozen) hisTurn = false;   // chasing / gone
                else
                {
                    stayTimer = inPool ? stayTimer + Time.deltaTime : 0f;
                    stareTimer = st.IsSeen ? stareTimer + Time.deltaTime : 0f;
                    if (stayTimer >= stayChaseTime || stareTimer >= stareChaseTime) { st.ForceChase(); hisTurn = false; }
                    else if (!inPool && !st.IsSeen && Flat(pp - deadCenter).magnitude > deadRadius + 3f) { st.Despawn(); hisTurn = false; }
                }
            }
            */

            deadTimer -= Time.deltaTime;
            if (deadTimer <= 0f) Revive();
        }

        void Revive()
        {
            if (deadLight != null) { deadLight.enabled = true; deadLight.intensity = deadLightBase; }
            if (deadZone != null) deadZone.gameObject.SetActive(true);
            // LAMP CAMP stalker disabled (Alexander, Dec 10)
            // var st = StalkerAI.Instance;
            // // still standing there when the light comes back: looked at = he comes for you, otherwise gone
            // if (hisTurn && st != null && st.Encounter == EncounterType.LampCamp && st.State == StalkerState.Frozen)
            // { if (st.IsSeen) st.ForceChase(); else st.Despawn(); }
            inDeadPool = false;
            deadZone = null; deadLight = null; hisTurn = false;
            HUD.Log("Lamp back on");
        }

        bool FindSpot(out Vector3 spot)
        {
            var p = PlayerController.Instance; var st = StalkerAI.Instance;
            Vector3 pp = p.transform.position;
            spot = Vector3.zero;
            bool haveAny = false;
            Vector3 any = Vector3.zero;
            float start = Random.value * 360f;
            for (int i = 0; i < 16; i++)
            {
                float ang = start + i * 22.5f;
                float d = Random.Range(appearMin, appearMax);
                Vector3 want = pp + Quaternion.Euler(0f, ang, 0f) * Vector3.forward * d;
                if (!NavMesh.SamplePosition(want, out var hit, 2.5f, NavMesh.AllAreas)) continue;
                float hd = Flat(hit.position - pp).magnitude;
                if (hd < appearMin * 0.75f || Flat(hit.position - deadCenter).magnitude < deadRadius + 1f) continue;
                // he should be visible from where you stand (clear line), just not in view right now
                if (Physics.Linecast(hit.position + Vector3.up * 1.6f, pp + Vector3.up * 1.6f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (!haveAny) { haveAny = true; any = hit.position; }
                if (!st.CanPlayerSee(hit.position)) { spot = hit.position; return true; }
            }
            spot = any;
            return haveAny;
        }

        /// Console: kill the lamp you stand under, or the nearest one.
        public string Force()
        {
            if (deadZone != null) { Revive(); return "Lamp was dead, revived it."; }
            var p = PlayerController.Instance; if (p == null) return "No player.";
            var s = p.GetComponent<Sanity>();
            var z = s != null ? s.CurrentLight : null;
            if (z == null)
            {
                float best = float.MaxValue;
                foreach (var lz in FindObjectsByType<LightZone>())
                {
                    float d = Vector3.Distance(lz.transform.position, p.transform.position);
                    if (d < best) { best = d; z = lz; }
                }
            }
            if (z == null) return "No LightZone in the scene.";
            bool prev = respectDirectorCooldown; respectDirectorCooldown = false;
            Kill(z);
            respectDirectorCooldown = prev;
            return $"Lamp killed: stay within {Mathf.Max(deadRadius + 0.5f, deadPoolRange):0} m of it and sanity drops {Difficulty.LampDeadDrain:0}/s.";
        }

        void OnDisable() { StopFlicker(); if (deadZone != null) Revive(); }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// Sodium lamp ballast hum: 100 Hz buzz with harmonics and a bit of crackle.
        static AudioClip MakeBuzz()
        {
            const int rate = 22050; int n = rate;   // 1 s loop (100 Hz fits exactly)
            var data = new float[n];
            var rng = new System.Random(3);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float s = Mathf.Sin(2f * Mathf.PI * 100f * t) * 0.5f + Mathf.Sin(2f * Mathf.PI * 200f * t) * 0.3f
                        + Mathf.Sin(2f * Mathf.PI * 300f * t) * 0.15f + Mathf.Sin(2f * Mathf.PI * 500f * t) * 0.08f;
                s = Mathf.Clamp(s * 1.6f, -0.8f, 0.8f);                 // a bit of clipping = buzz
                if (rng.NextDouble() < 0.002) s += (float)(rng.NextDouble() * 2 - 1) * 0.8f;   // crackle
                data[i] = s * 0.5f;
            }
            var clip = AudioClip.Create("LampBuzz", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}

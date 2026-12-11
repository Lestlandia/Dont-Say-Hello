using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// 0-100 sanity. LightZone / DarkZone triggers add a per-second rate while the player is inside,
    /// Smoking adds to it directly. Put on the player root (the object with the CharacterController).
    [DisallowMultipleComponent]
    public class Sanity : MonoBehaviour
    {
        public const float MaxValue = 100f;

        [Tooltip("Sanity at scene start.")]
        [Range(0f, MaxValue)] public float startValue = 70f;
        [Tooltip("Rate applied when no zone affects the player (per second).")]
        public float baseRate = 0f;
        [Tooltip("Darkness: per second while you're not in a lamp's light pool or any other zone (scaled by difficulty). " +
                 "The generated towns have no DarkZone volumes, so this is their darkness drain.")]
        public float darkRate = -0.6f;

        public float Value { get; private set; }
        public float Normalized => Value / MaxValue;
        public float CurrentRate { get; private set; }

        readonly HashSet<SanityZone> zones = new HashSet<SanityZone>();

        void Awake() => Value = startValue;

        public void EnterZone(SanityZone z) => zones.Add(z);
        public void ExitZone(SanityZone z) => zones.Remove(z);

        /// The lamp light pool the player is standing in, or null.
        public LightZone CurrentLight
        {
            get { foreach (var z in zones) if (z is LightZone l && l != null && l.isActiveAndEnabled) return l; return null; }
        }

        /// During the post-blackout grace minute and while a Crimson Stag works nothing lowers sanity (darkness, seeing him,
        /// chases...); gains still count.
        public void Add(float amount)
        {
            if (amount < 0f && (Time.time < noDrainUntil || CrimsonStag.Active)) return;
            Value = Mathf.Clamp(Value + amount, 0f, MaxValue);
        }

        /// What the zones are doing right now: "lit", "dark zone", "dark" (between lamps) or "cutscene".
        public string Source { get; private set; } = "";
        /// No sanity loss from zones / darkness until this time (after waking from a blackout).
        [System.NonSerialized] public float noDrainUntil;

        /// Set sanity directly (blackout wake-up).
        public void Set(float v) => Value = Mathf.Clamp(v, 0f, MaxValue);

        void Start()
        {
            DevConsole.Register("sanity [0-100]", "Show sanity and what is changing it (optionally set it)", a =>
            {
                var s = PlayerController.Instance != null ? PlayerController.Instance.GetComponent<Sanity>() : null;
                if (s == null) { DevConsole.PrintError("No player"); return; }
                if (a.Length > 0 && float.TryParse(a[0], out float v)) s.Value = Mathf.Clamp(v, 0f, MaxValue);
                var ai = StalkerAI.Instance;
                string chase = ai == null ? "" : ai.State == StalkerState.Chase ? $", chase {-ai.chaseDrain:0.0}/s" : ai.IsSeen ? $", seeing him {-ai.seenDrain:0.0}/s" : "";
                DevConsole.Print($"Sanity {s.Value:0.0}: {s.Source} {s.CurrentRate:+0.00;-0.00;0}/s{chase} ({Difficulty.Name})");
            });
        }

        float overrideRate; int overrideFrame = -10; string overrideSource;
        /// For this frame (and the next, whatever the script order): use this rate instead of the light / dark rate.
        /// LampCamp: the flickering lamp you camp under, and its dead pool.
        public void OverrideRate(float ratePerSecond, string source) { overrideRate = ratePerSecond; overrideSource = source; overrideFrame = Time.frameCount; }

        void Update()
        {
            float rate = baseRate;
            zones.RemoveWhere(z => z == null || !z.isActiveAndEnabled);
            bool lit = false, darkZone = false;
            foreach (var z in zones) { rate += z.ratePerSecond; if (z is LightZone) lit = true; else if (z.ratePerSecond < 0f) darkZone = true; }
            bool playing = GameSession.Instance == null || GameSession.Instance.CanPause;   // test scenes have no session
            if (!playing) { Source = "cutscene"; CurrentRate = 0f; return; }
            if (lit) Source = "lit";
            else if (darkZone) Source = "dark zone";
            else { Source = "dark"; rate += darkRate * Difficulty.ChaseSanityDrain; }
            if (Time.frameCount - overrideFrame <= 1) { rate = overrideRate; Source = overrideSource; }   // replaces, never adds
            if (Time.time < noDrainUntil) { rate = Mathf.Max(rate, 0f); Source += " (grace)"; }
            else if (CrimsonStag.Active) { rate = Mathf.Max(rate, 0f); Source += " (Crimson Stag)"; }
            CurrentRate = rate;
            Add(rate * Time.deltaTime);
        }
    }
}

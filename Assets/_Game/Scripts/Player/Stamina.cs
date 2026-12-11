using UnityEngine;

namespace DontSayHello
{
    /// Drains while sprinting, refills otherwise. Max stamina shrinks with low sanity (if a Sanity is present).
    /// While a Crimson Stag works (CrimsonStag.Active) the bar stays full.
    /// Put on the player next to PlayerController.
    [RequireComponent(typeof(PlayerController))]
    [DisallowMultipleComponent]
    public class Stamina : MonoBehaviour
    {
        [Tooltip("Max stamina at full sanity.")]
        public float baseMax = 100f;
        [Tooltip("Fraction of baseMax available at 0 sanity.")]
        [Range(0f, 1f)] public float maxAtZeroSanity = 0.6f;
        [Tooltip("Sanity (0-100) below which max stamina starts to shrink. Above it you always have the full bar.")]
        [Range(0f, 100f)] public float sanityPenaltyBelow = 40f;
        [Tooltip("Stamina lost per second while sprinting.")]
        public float drainPerSecond = 9f;
        [Tooltip("Stamina regained per second when not sprinting.")]
        public float regenPerSecond = 24f;
        [Tooltip("Seconds after sprinting before regen starts.")]
        public float regenDelay = 0.5f;
        [Tooltip("After running dry, sprint is locked until stamina is back above this.")]
        public float recoverThreshold = 15f;

        public float Current { get; private set; }
        public float Max { get; private set; }
        /// Set stamina directly (dev console).
        public void Set(float v) => Current = Mathf.Clamp(v, 0f, Max > 0f ? Max : baseMax);
        public bool Exhausted { get; private set; }
        public bool CanSprint => !Exhausted && Current > 0f;

        PlayerController player;
        Sanity sanity;
        float regenTimer;

        void Awake()
        {
            player = GetComponent<PlayerController>();
            sanity = GetComponent<Sanity>();
            Max = baseMax;
            Current = baseMax;
        }

        void Update()
        {
            float sv = sanity != null ? sanity.Value : Sanity.MaxValue;
            float t = sanityPenaltyBelow > 0f ? Mathf.Clamp01(sv / sanityPenaltyBelow) : 1f;
            Max = baseMax * Mathf.Lerp(maxAtZeroSanity, 1f, t);

            if (CrimsonStag.Active)
            {
                // a Crimson Stag: the full bar (low sanity can't shrink it) and sprinting costs nothing
                Max = baseMax; Current = Max; Exhausted = false; regenTimer = 0f;
                return;
            }
            if (player != null && player.Mode == MoveMode.Sprint)
            {
                Current -= drainPerSecond * Time.deltaTime;
                regenTimer = regenDelay;
                if (Current <= 0f) { Current = 0f; Exhausted = true; }
            }
            else
            {
                regenTimer -= Time.deltaTime;
                if (regenTimer <= 0f) Current += regenPerSecond * Time.deltaTime;
            }

            Current = Mathf.Clamp(Current, 0f, Max);
            if (Exhausted && Current >= Mathf.Min(recoverThreshold, Max)) Exhausted = false;
        }
    }
}

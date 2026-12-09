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

        public void Add(float amount) => Value = Mathf.Clamp(Value + amount, 0f, MaxValue);

        void Update()
        {
            float rate = baseRate;
            zones.RemoveWhere(z => z == null || !z.isActiveAndEnabled);
            foreach (var z in zones) rate += z.ratePerSecond;
            CurrentRate = rate;
            Add(rate * Time.deltaTime);
        }
    }
}

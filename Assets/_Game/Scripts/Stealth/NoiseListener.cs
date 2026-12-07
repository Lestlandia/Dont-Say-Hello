using UnityEngine;
using UnityEngine.Events;

namespace DontSayHello
{
    /// Someone listening (e.g. behind the caretakers' door). Accumulates nearby footstep / creak noise with decay.
    /// When the level reaches max: shows the alert line, fires onAlerted and teleports the player to resetPoint.
    /// Put on an empty GameObject at the listener's position (no collider needed).
    public class NoiseListener : MonoBehaviour
    {
        [Tooltip("Noise from further away than this is ignored. Closer noise counts more (linear falloff).")]
        public float hearingRadius = 10f;
        [Tooltip("Level at which the listener reacts.")]
        public float maxLevel = 40f;
        [Tooltip("Level lost per second.")]
        public float decayPerSecond = 3f;
        [Tooltip("Seconds after an alert during which noise is ignored.")]
        public float cooldownAfterAlert = 2f;

        [Header("Alert")]
        [Tooltip("Message shown when the listener reacts.")]
        public string alertLine = "Hello? Who's there?";
        [Tooltip("Where the player is sent on alert (e.g. the start of the corridor). Empty = no reset.")]
        public Transform resetPoint;
        [Tooltip("Hook up anything else here (sounds, door opening...).")]
        public UnityEvent onAlerted;

        public float Level { get; private set; }
        public float Normalized => Level / maxLevel;
        public static NoiseListener Closest { get; private set; }

        float cooldown;

        void OnEnable() => NoiseEmitter.OnNoise += Hear;
        void OnDisable() => NoiseEmitter.OnNoise -= Hear;

        void Hear(Vector3 pos, float loudness)
        {
            if (cooldown > 0f) return;
            float d = Vector3.Distance(pos, transform.position);
            if (d > hearingRadius) return;
            float falloff = 1f - d / hearingRadius;
            Level = Mathf.Min(maxLevel, Level + loudness * falloff);
            if (Level >= maxLevel) Alert();
        }

        void Alert()
        {
            cooldown = cooldownAfterAlert;
            HUD.ShowMessage(alertLine, 3f);
            onAlerted?.Invoke();
            if (resetPoint != null)
            {
                var p = PlayerController.Instance;
                if (p != null) p.Teleport(resetPoint.position, resetPoint.rotation);
            }
            Level = 0f;
        }

        void Update()
        {
            cooldown -= Time.deltaTime;
            Level = Mathf.Max(0f, Level - decayPerSecond * Time.deltaTime);

            // Track the listener nearest to the player for the debug HUD.
            var p = PlayerController.Instance != null ? PlayerController.Instance.transform : null;
            if (p == null) return;
            if (Closest == null || Closest == this ||
                Vector3.Distance(p.position, transform.position) < Vector3.Distance(p.position, Closest.transform.position))
                Closest = this;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.5f, 0f, 0.4f);
            Gizmos.DrawWireSphere(transform.position, hearingRadius);
        }
    }
}

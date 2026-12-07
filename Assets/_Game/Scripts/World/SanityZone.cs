using UnityEngine;

namespace DontSayHello
{
    /// Base for trigger volumes that change sanity while the player stands inside.
    /// Use LightZone (raises) or DarkZone (lowers) on your objects, or this directly for a custom rate.
    [RequireComponent(typeof(Collider))]
    public class SanityZone : MonoBehaviour
    {
        [Tooltip("Sanity per second while the player is inside. Positive raises, negative lowers. Overlapping zones add up.")]
        public float ratePerSecond = 1f;

        protected virtual void Reset()
        {
            var c = GetComponent<Collider>();
            if (c != null) c.isTrigger = true;
        }

        void OnTriggerEnter(Collider other)
        {
            var s = other.GetComponentInParent<Sanity>();
            if (s != null) s.EnterZone(this);
        }

        void OnTriggerExit(Collider other)
        {
            var s = other.GetComponentInParent<Sanity>();
            if (s != null) s.ExitZone(this);
        }

        void OnDisable()
        {
            var p = PlayerController.Instance;
            if (p != null && p.TryGetComponent(out Sanity s)) s.ExitZone(this);
        }

        protected virtual Color GizmoColor => ratePerSecond >= 0 ? new Color(1f, 0.9f, 0.4f, 0.25f) : new Color(0.2f, 0.1f, 0.4f, 0.35f);

        void OnDrawGizmos()
        {
            var c = GetComponent<Collider>();
            if (c == null) return;
            Gizmos.color = GizmoColor;
            Gizmos.DrawCube(c.bounds.center, c.bounds.size);
        }
    }
}

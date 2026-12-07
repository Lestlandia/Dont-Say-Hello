using UnityEngine;

namespace DontSayHello
{
    /// Reaching this trigger ends a chase (e.g. in front of a safe door). Add a trigger collider + SafeZone.
    [RequireComponent(typeof(Collider))]
    public class SafeZone : MonoBehaviour
    {
        [Tooltip("Message shown when you reach it during a chase.")]
        public string message = "Safe.";

        void Reset() => GetComponent<Collider>().isTrigger = true;

        void OnTriggerEnter(Collider other)
        {
            if (other.GetComponentInParent<PlayerController>() == null) return;
            var s = StalkerAI.Instance;
            if (s != null && (s.State == StalkerState.Chase || s.State == StalkerState.FollowUnseen))
            {
                s.PlayerSafe();
                HUD.ShowMessage(message, 2f);
            }
        }

        void OnDrawGizmos()
        {
            var c = GetComponent<Collider>();
            if (c == null) return;
            Gizmos.color = new Color(0.2f, 1f, 0.4f, 0.25f);
            Gizmos.DrawCube(c.bounds.center, c.bounds.size);
        }
    }
}

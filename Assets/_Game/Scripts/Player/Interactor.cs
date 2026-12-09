using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DontSayHello
{
    public interface IInteractable
    {
        string Prompt { get; }
        void Interact(GameObject player);
    }

    /// An interactable without a collider (e.g. the stalker): offered when you're within Reach and look roughly at Point.
    /// Register in OnEnable / unregister in OnDisable via Interactor.Proximity.
    public interface IProximityInteractable : IInteractable
    {
        bool Available { get; }
        Vector3 Point { get; }
        float Reach { get; }
    }

    /// Raycasts from the camera; E interacts with whatever IInteractable is in front.
    /// Put on the player. Your own interactables just implement IInteractable on a MonoBehaviour with a collider.
    [DisallowMultipleComponent]
    public class Interactor : MonoBehaviour
    {
        [Tooltip("Camera to aim from. Empty = first child Camera.")]
        public Camera cam;
        [Tooltip("Reach in metres.")]
        public float range = 2.5f;
        [Tooltip("Collider-less interactables (IProximityInteractable) count if they are within this angle of where you look.")]
        public float proximityAngle = 20f;

        public static readonly List<IProximityInteractable> Proximity = new List<IProximityInteractable>();

        void Awake() { if (cam == null) cam = GetComponentInChildren<Camera>(); }

        public IInteractable Current { get; private set; }

        void Update()
        {
            Current = null;
            if (cam == null) return;
            var ray = new Ray(cam.transform.position, cam.transform.forward);
            if (Physics.Raycast(ray, out var hit, range, ~0, QueryTriggerInteraction.Ignore))
                Current = hit.collider.GetComponentInParent<IInteractable>();
            if (Current == null) Current = FindProximity(hit.collider != null ? hit.distance : float.MaxValue);

            var kb = DevConsole.IsOpen ? null : Keyboard.current;
            var pad = DevConsole.IsOpen || PauseMenu.Paused ? null : Gamepad.current;
            bool pressed = (kb != null && Controls.Pressed(Controls.Act.Interact)) || (pad != null && pad.buttonWest.wasPressedThisFrame);
            if (pressed && Current != null) Current.Interact(gameObject);
        }

        IInteractable FindProximity(float wallDist)
        {
            Vector3 eye = cam.transform.position, fwd = cam.transform.forward;
            IInteractable best = null; float bestAngle = proximityAngle;
            foreach (var p in Proximity)
            {
                if (p == null || !p.Available) continue;
                Vector3 to = p.Point - eye;
                float d = to.magnitude;
                if (d > p.Reach || d > wallDist + 0.5f) continue;
                float ang = Vector3.Angle(fwd, to);
                if (ang > bestAngle) continue;
                if (Physics.Linecast(eye, p.Point, ~0, QueryTriggerInteraction.Ignore)) continue;
                best = p; bestAngle = ang;
            }
            return best;
        }
    }
}

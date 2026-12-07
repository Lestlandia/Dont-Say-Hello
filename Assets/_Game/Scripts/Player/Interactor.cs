using UnityEngine;
using UnityEngine.InputSystem;

namespace DontSayHello
{
    public interface IInteractable
    {
        string Prompt { get; }
        void Interact(GameObject player);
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
        [Tooltip("Key that interacts.")]
        public Key interactKey = Key.E;

        void Awake() { if (cam == null) cam = GetComponentInChildren<Camera>(); }

        public IInteractable Current { get; private set; }

        void Update()
        {
            Current = null;
            if (cam == null) return;
            var ray = new Ray(cam.transform.position, cam.transform.forward);
            if (Physics.Raycast(ray, out var hit, range, ~0, QueryTriggerInteraction.Ignore))
                Current = hit.collider.GetComponentInParent<IInteractable>();

            var kb = DevConsole.IsOpen ? null : Keyboard.current;
            var pad = DevConsole.IsOpen ? null : Gamepad.current;
            bool pressed = (kb != null && kb[interactKey].wasPressedThisFrame) || (pad != null && pad.buttonWest.wasPressedThisFrame);
            if (pressed && Current != null) Current.Interact(gameObject);
        }
    }
}

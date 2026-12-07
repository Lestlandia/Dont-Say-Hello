using UnityEngine;
using UnityEngine.InputSystem;

namespace DontSayHello
{
    public enum SmokePhase { None, TakeOut, Lighter, Grab, Drag, Exhale, Throw }

    /// Press F to smoke (~11 s): take one out of the pack, into the mouth, light it, a few drags, flick the butt away.
    /// Raises sanity a lot over the action and uses one cigarette. You can still walk and sprint
    /// (PlayerController.smokingSlowsYou). Lowers the phone and blocks it while smoking.
    /// Put on the player next to Sanity.
    [RequireComponent(typeof(Sanity))]
    [DisallowMultipleComponent]
    public class Smoking : MonoBehaviour
    {
        [Tooltip("Cigarettes at scene start.")]
        public int cigarettes = 3;
        [Tooltip("Most cigarettes the player can carry.")]
        public int maxCigarettes = 10;
        [Tooltip("Total sanity gained over one cigarette.")]
        public float sanityGain = 60f;
        [Tooltip("Key that starts smoking.")]
        public Key smokeKey = Key.F;

        [Header("Timeline (seconds)")]
        [Tooltip("Pack up, pull one out, put it in the mouth.")]
        public float takeOutTime = 1.8f;
        [Tooltip("Flicking the lighter.")]
        public float lighterTime = 1.6f;
        [Tooltip("Taking the cigarette out of the mouth.")]
        public float grabTime = 0.6f;
        [Tooltip("One drag (ember glows).")]
        public float dragTime = 1.6f;
        [Tooltip("One exhale.")]
        public float exhaleTime = 1.6f;
        [Tooltip("Drag + exhale repeats this many times.")]
        [Min(1)] public int drags = 2;
        [Tooltip("Flicking the butt away.")]
        public float throwTime = 1.0f;

        public bool IsSmoking => Phase != SmokePhase.None;
        public SmokePhase Phase { get; private set; }
        public float Progress01 => totalTime > 0f ? Mathf.Clamp01(elapsed / totalTime) : 0f;
        /// 0..1 within the current phase (used by the viewmodel).
        public float PhaseT { get; private set; }

        Sanity sanity;
        float elapsed;
        float totalTime;

        void Awake() => sanity = GetComponent<Sanity>();

        bool Seg(ref float e, float len, SmokePhase phase)
        {
            if (e < len) { Phase = phase; PhaseT = e / Mathf.Max(len, 0.01f); return true; }
            e -= len; return false;
        }

        public void AddCigarettes(int n) => cigarettes = Mathf.Clamp(cigarettes + n, 0, maxCigarettes);

        public bool TryStart()
        {
            if (IsSmoking || cigarettes <= 0) return false;
            cigarettes--;
            elapsed = 0f;
            totalTime = takeOutTime + lighterTime + grabTime + (dragTime + exhaleTime) * drags + throwTime;
            Phase = SmokePhase.TakeOut;
            var phone = FindAnyObjectByType<PhoneViewmodel>();
            if (phone != null) phone.Lower();
            return true;
        }

        void Update()
        {
            var kb = DevConsole.IsOpen ? null : Keyboard.current;
            var pad = DevConsole.IsOpen ? null : Gamepad.current;
            bool pressed = (kb != null && kb[smokeKey].wasPressedThisFrame) || (pad != null && pad.buttonNorth.wasPressedThisFrame);
            if (pressed && !IsSmoking && !TryStart() && cigarettes <= 0)
                HUD.ShowMessage("No cigarettes left.", 1.5f);

            if (!IsSmoking) return;

            elapsed += Time.deltaTime;
            if (sanity != null) sanity.Add(sanityGain / totalTime * Time.deltaTime);

            if (elapsed >= totalTime) { Phase = SmokePhase.None; PhaseT = 0f; return; }

            float e = elapsed;
            if (Seg(ref e, takeOutTime, SmokePhase.TakeOut)) return;
            if (Seg(ref e, lighterTime, SmokePhase.Lighter)) return;
            if (Seg(ref e, grabTime, SmokePhase.Grab)) return;
            float loop = (dragTime + exhaleTime) * drags;
            if (e < loop)
            {
                float t = e % (dragTime + exhaleTime);
                if (t < dragTime) { Phase = SmokePhase.Drag; PhaseT = t / dragTime; }
                else { Phase = SmokePhase.Exhale; PhaseT = (t - dragTime) / exhaleTime; }
                return;
            }
            e -= loop;
            Phase = SmokePhase.Throw; PhaseT = Mathf.Clamp01(e / Mathf.Max(throwTime, 0.01f));
        }
    }
}

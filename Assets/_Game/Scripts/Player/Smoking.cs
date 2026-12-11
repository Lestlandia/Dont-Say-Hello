using UnityEngine;
using UnityEngine.InputSystem;

namespace DontSayHello
{
    public enum SmokePhase { None, Lighting, Smoking }

    /// Press F to smoke one cigarette (~11 s): it appears lit in your mouth, burns down while you take a few drags,
    /// and simply disappears when it's done. No hands. Raises sanity over the whole time and uses one cigarette.
    /// It caps your speed at 1.6 m/s and blocks sprinting until it's finished (PlayerController.slowWhileSmoking, on by default).
    /// You can still use the phone.
    /// The cigarette itself is drawn by ViewmodelSprite on the camera. Put on the player next to Sanity.
    [RequireComponent(typeof(Sanity))]
    [DisallowMultipleComponent]
    public class Smoking : MonoBehaviour
    {
        [Tooltip("Cigarettes at scene start.")]
        public int cigarettes = 3;
        [Tooltip("Most cigarettes the player can carry (at least a full 20-pack from a machine plus the 3 you start with).")]
        public int maxCigarettes = 40;
        [Tooltip("Total sanity gained over one cigarette.")]
        public float sanityGain = 60f;

        [Header("Timing (seconds)")]
        [Tooltip("Lighting it (lighter click, flame at the tip, ember catches).")]
        public float lightTime = 1.2f;
        [Tooltip("Burning down after it's lit.")]
        public float smokeTime = 10f;
        [Tooltip("A drag (ember glows brighter) every this many seconds, followed by an exhale.")]
        public float dragInterval = 3.4f;
        [Tooltip("How long one drag lasts.")]
        public float dragTime = 1.1f;

        public bool IsSmoking => Phase != SmokePhase.None;
        public SmokePhase Phase { get; private set; }
        public float Progress01 => TotalTime > 0f ? Mathf.Clamp01(elapsed / TotalTime) : 0f;
        /// 0..1 within the current phase.
        public float PhaseT { get; private set; }
        /// 0..1 how strongly the ember glows right now (drags).
        public float DragGlow { get; private set; }
        /// 1 = full cigarette, 0 = burnt down to the filter.
        public float Remaining => Phase == SmokePhase.Smoking ? 1f - PhaseT : 1f;
        /// Fires right after each drag (the viewmodel puffs smoke).
        public event System.Action Exhaled;
        public float TotalTime => lightTime + smokeTime;

        Sanity sanity;
        float elapsed;
        int dragsDone;

        void Awake()
        {
            sanity = GetComponent<Sanity>();
            maxCigarettes = Mathf.Max(maxCigarettes, 23); // older scenes saved 10, which would eat most of a machine pack
        }

        /// Drop the cigarette (blackout). It's gone, not refunded.
        public void Cancel() { Phase = SmokePhase.None; PhaseT = 0f; DragGlow = 0f; elapsed = 0f; }

        public void AddCigarettes(int n) => cigarettes = Mathf.Clamp(cigarettes + n, 0, maxCigarettes);

        public bool TryStart()
        {
            if (IsSmoking || cigarettes <= 0) return false;
            cigarettes--;
            GameStats.cigarettes++;
            elapsed = 0f; dragsDone = 0; DragGlow = 0f;
            Phase = SmokePhase.Lighting; PhaseT = 0f;
            return true;
        }

        void Update()
        {
            var kb = DevConsole.IsOpen ? null : Keyboard.current;
            var pad = DevConsole.IsOpen || PauseMenu.Paused ? null : Gamepad.current;
            bool pressed = (kb != null && Controls.Pressed(Controls.Act.Smoke)) || (pad != null && pad.buttonNorth.wasPressedThisFrame);
            if (pressed && !IsSmoking && !TryStart() && cigarettes <= 0)
                HUD.ShowMessage("No cigarettes left.", 1.5f);

            if (!IsSmoking) return;

            elapsed += Time.deltaTime;
            if (sanity != null) sanity.Add(sanityGain / TotalTime * Time.deltaTime);

            if (elapsed >= TotalTime) { Phase = SmokePhase.None; PhaseT = 0f; DragGlow = 0f; return; }   // gone
            if (elapsed < lightTime) { Phase = SmokePhase.Lighting; PhaseT = elapsed / Mathf.Max(lightTime, 0.01f); return; }

            Phase = SmokePhase.Smoking;
            float s = elapsed - lightTime;
            PhaseT = s / Mathf.Max(smokeTime, 0.01f);
            // drags: first one right after lighting, then every dragInterval
            float inCycle = s % Mathf.Max(dragInterval, 0.1f);
            int cycle = Mathf.FloorToInt(s / Mathf.Max(dragInterval, 0.1f));
            DragGlow = inCycle < dragTime ? Mathf.Sin(inCycle / dragTime * Mathf.PI) : 0f;
            if (inCycle >= dragTime && cycle >= dragsDone && s + 0.3f < smokeTime) { dragsDone = cycle + 1; Exhaled?.Invoke(); }
        }
    }
}

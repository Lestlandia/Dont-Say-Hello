using UnityEngine;

namespace DontSayHello
{
    /// Everything that belongs to one run and lives in statics (so it would survive a scene reload).
    /// Called when a town starts (CityRuntime.Awake), whichever way you got there: main menu, Back to Menu, regen.
    /// Per-run state on scene objects (sanity, cigarettes, phone, director, machines) is rebuilt with the scene.
    public static class RunState
    {
        /// Has the stalker chased you yet this run? Until then only the scripted first encounter (and the chase it leads to)
        /// can happen: no director spawns, Echo, rare events, lamp camping, ghost dot or blackouts.
        public static bool FirstChaseStarted;
        /// Everything except the first encounter may happen. True in scenes without a gating first encounter.
        public static bool EventsUnlocked => FirstChaseStarted || !ScriptedEncounter.Gating;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { FirstChaseStarted = false; }

        public static void Reset()
        {
            FirstChaseStarted = false;
            StalkerAI.ResetRun();             // first sighting of the run is silent
            ScriptedEncounter.ResetRun();
            MusicDirector.SetEscaped(false);  // music back to the pre-chase idle
            MusicDirector.Forced = null;      // the win sequence forces Silent
            Blackout.ResetRun();
            PauseMenu.ResetRun();
            GameStats.Reset();
            CrimsonStag.ResetRun();   // no cans in the pocket, no buzz left over from the last town
        }
    }
}

using UnityEngine;

namespace DontSayHello
{
    /// Restless / Insomniac / Incubus. Picked on the Start Game screen (saved), read by the systems at the start of a town.
    public static class Difficulty
    {
        public enum Level { Restless, Insomniac, Incubus }
        public static readonly string[] Names = { "Restless", "Insomniac", "Incubus" };

        public static Level Current = Level.Insomniac;
        public static string Name => Names[(int)Current];

        static float Pick(float restless, float insomniac, float incubus) =>
            Current == Level.Restless ? restless : Current == Level.Incubus ? incubus : insomniac;

        /// Seconds of map viewing on a full battery.
        public static float BatterySeconds => Pick(40f, 25f, 15f);
        public static int StartingCigarettes => (int)Pick(5, 3, 1);
        /// Multiplier on the number of loose packs on the ground.
        public static float PackMultiplier => Pick(1.5f, 1f, 0.5f);
        /// Chance that he waits at an alley spawn point you pass (the pity steps scale with it).
        public static float AlleyChance => Pick(1f / 8f, 1f / 5f, 1f / 3f);
        /// Seconds of moving without any encounter before the director forces one.
        public static float DrySpellSeconds => Pick(90f, 60f, 40f);
        /// Chance he gives up each time you break his line of sight in a chase.
        public static float GiveUpChance => Pick(0.5f, 1f / 3f, 0.2f);
        public static float ChaseSanityDrain => Pick(0.7f, 1f, 1.4f);
        public static bool GhostDot => Current != Level.Incubus;
        /// Lamp camping: sanity per second while you stay in (or near) the pool of the lamp that died on you.
        public static float LampDeadDrain => Pick(4f, 6f, 9f);
        /// Weight of Right Behind in the director's mix when a roll hits (armed; fires on your next look-back).
        public static float RightBehindWeight => Pick(1f, 1.5f, 2f);
        /// Car event: seconds on the road (out of the last 25) before a car may come, the chance per try, its speed in the street.
        public static float CarRoadSeconds => Pick(16f, 12f, 9f);
        public static float CarChance => Pick(1f / 3f, 0.5f, 2f / 3f);
        public static float CarStreetKmh => Pick(52f, 58f, 64f);

        /// His chase speed as fractions of your sprint (near behind you / far but seeing you). Insomniac = the scene's tuning.
        public static float ChaseNear => Pick(0.60f, 0.67f, 0.76f);
        public static float ChaseFar => Pick(0.80f, 0.84f, 0.86f);

        /// Short lines for the menu tooltip, with the real values of that level.
        public static string[] Describe(Level l)
        {
            var keep = Current; Current = l;
            try
            {
                return new[]
                {
                    $"Phone map: {BatterySeconds:0} s per battery",
                    $"Start with {StartingCigarettes} cigarette{(StartingCigarettes == 1 ? "" : "s")}",
                    $"Cigarette packs: x{PackMultiplier:0.#}",
                    $"His chase: {ChaseNear * 100f:0}-{ChaseFar * 100f:0}% of your sprint",
                    $"Waits in an alley: 1 in {Mathf.RoundToInt(1f / AlleyChance)}",
                    $"Gives up when he loses you: {GiveUpChance * 100f:0}%",
                    $"Ghost dot on the map: {(GhostDot ? "yes" : "no")}",
                };
            }
            finally { Current = keep; }
        }

        public static void Set(Level l)
        {
            Current = l;
            try { PlayerPrefs.SetInt("dsh_difficulty", (int)Current); PlayerPrefs.Save(); } catch { }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Load() { try { Current = (Level)Mathf.Clamp(PlayerPrefs.GetInt("dsh_difficulty", 1), 0, 2); } catch { } }

        public static void Step(int d)
        {
            Current = (Level)(((int)Current + d + 3) % 3);
            try { PlayerPrefs.SetInt("dsh_difficulty", (int)Current); PlayerPrefs.Save(); } catch { }
        }

        /// Set the scene's stalker, director and player up for the current difficulty (called once when a town starts).
        static StalkerAI appliedTo; static StalkerDirector dirAppliedTo;

        public static void Apply()
        {
            var ai = StalkerAI.Instance != null ? StalkerAI.Instance : Object.FindAnyObjectByType<StalkerAI>();
            var player = PlayerController.Instance;
            if (ai != null && ai != appliedTo)   // once per scene ("regen" builds a new town in the same scene)
            {
                appliedTo = ai;
                ai.despawnChance = GiveUpChance;
                ai.chaseDrain *= ChaseSanityDrain;
                float sprint = player != null ? player.sprintSpeed : 7.5f;
                // fractions of your sprint (7.5 m/s): near = close behind you, far = far behind but sees you, hidden = lost sight.
                // Insomniac keeps the scene's tuning (5.0 / 6.3 / 4.2 = 0.67 / 0.84 / 0.56). Every level stays above your walk (3 m/s).
                switch (Current)
                {
                    case Level.Restless:
                        ai.chaseSpeedNear = sprint * ChaseNear; ai.chaseSpeedFar = sprint * ChaseFar; ai.chaseSpeedNoSight = sprint * 0.50f; break;
                    case Level.Incubus:    // still slower than your sprint: a full stamina bar gains ~14 m, corners do the rest
                        ai.chaseSpeedNear = sprint * ChaseNear; ai.chaseSpeedFar = sprint * ChaseFar; ai.chaseSpeedNoSight = sprint * 0.62f; break;
                }
            }
            var dir = Object.FindAnyObjectByType<StalkerDirector>();
            if (dir != null && dir != dirAppliedTo)
            {
                dir.alleyChance = AlleyChance;
                dir.pityStep = 0.06f; dir.pityMax = 0.6f;   // +6 points per miss, capped at 60%
                dir.cooldown = 15f;
                dir.drySpellSeconds = DrySpellSeconds;
                dir.rightBehindWeight = RightBehindWeight;
                dirAppliedTo = dir;
            }
            if (player != null)
            {
                var smoke = player.GetComponent<Smoking>();
                if (smoke != null) smoke.cigarettes = StartingCigarettes;
            }
        }
    }
}

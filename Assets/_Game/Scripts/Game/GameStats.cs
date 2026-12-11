using UnityEngine;

namespace DontSayHello
{
    /// Numbers for the game over screen. Reset when a town starts.
    public static class GameStats
    {
        public static float startTime, distance;
        public static int cigarettes, chases, sightings, found, blackouts, drinks;   // drinks = Crimson Stag cans drunk
        /// Shown on the game over screen ("Stabbed", "Hit by a car").
        public static string causeOfDeath = "";

        public static void Reset() { startTime = Time.time; distance = 0f; cigarettes = 0; chases = 0; sightings = 0; found = 0; blackouts = 0; drinks = 0; causeOfDeath = ""; }
        public static float Survived => Time.time - startTime;
    }

    /// Volume, mouse sensitivity, fullscreen (saved). Quality lives in GameQuality.
    public static class GameSettings
    {
        public static float Volume = 1f, Sensitivity = 1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Load()
        {
            try { Volume = PlayerPrefs.GetFloat("dsh_volume", 1f); Sensitivity = PlayerPrefs.GetFloat("dsh_sens", 1f); } catch { }
            AudioListener.volume = Volume;
        }

        public static void Save()
        {
            AudioListener.volume = Volume;
            try { PlayerPrefs.SetFloat("dsh_volume", Volume); PlayerPrefs.SetFloat("dsh_sens", Sensitivity); PlayerPrefs.Save(); } catch { }
        }
    }
}

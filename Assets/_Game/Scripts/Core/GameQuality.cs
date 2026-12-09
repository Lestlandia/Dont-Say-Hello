using UnityEngine;

namespace DontSayHello
{
    /// Quality presets (console: quality low | medium | high). Remembered between sessions.
    ///   low    - "potato": 180-line render, a third of the snow, every other street lamp off, slightly denser fog (shorter view distance)
    ///   medium - 240-line render, two thirds of the snow, all lamps
    ///   high   - 240-line render, full snow, all lamps, full view distance
    public static class GameQuality
    {
        public enum Level { Low, Medium, High }
        public static Level Current { get; private set; } = Level.High;
        public static float SnowFactor => Current == Level.Low ? 0.35f : Current == Level.Medium ? 0.65f : 1f;
        const string Key = "dsh_quality";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void ApplySaved()
        {
            int v = (int)Level.High;
            try { v = PlayerPrefs.GetInt(Key, (int)Level.High); } catch { }
            Apply((Level)Mathf.Clamp(v, 0, 2), false);
        }

        public static void Apply(Level level, bool save = true)
        {
            Current = level;
            if (save) { try { PlayerPrefs.SetInt(Key, (int)level); PlayerPrefs.Save(); } catch { } }

            var ps1 = PS1Camera.Instance;
            if (ps1 != null)
            {
                ps1.resolution = new Vector2Int(ps1.resolution.x, level == Level.Low ? 180 : 240);
                ps1.SetPS1(ps1.ps1Enabled);
                // the view distance follows the fog (PS1Camera puts the far clip where the fog is ~99%); Low has slightly denser fog = less to draw
                ps1.fogDensityScale = level == Level.Low ? 1.2f : 1f;
            }
            var snow = Object.FindAnyObjectByType<SnowFollower>();
            if (snow != null) snow.SetDensity(SnowFactor);

            // every other point light off on low (street lamps); all on otherwise
            int i = 0;
            // (street lamps with LampVisuals are switched by LampManager: near ones only, every other one on low)
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            {
                if (l.type != LightType.Point) continue;
                if (l.GetComponentInParent<LampVisuals>() != null) continue;
                l.enabled = level != Level.Low || (i++ % 2 == 0);
            }
            LampManager.Refresh();
            DisplaySettings.ApplyFrameRate();   // VSync / FPS cap from Options > Display
            Debug.Log($"[GameQuality] {level}");
        }
    }
}

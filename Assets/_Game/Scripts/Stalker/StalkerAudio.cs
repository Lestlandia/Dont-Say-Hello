using UnityEngine;

namespace DontSayHello
{
    /// Generated placeholder sounds for the stalker until real audio is added.
    public static class StalkerAudio
    {
        public static AudioClip MakeStinger()
        {
            const int rate = 22050;
            int n = (int)(rate * 1.6f);
            var data = new float[n];
            var rng = new System.Random(3);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float env = Mathf.Min(1f, t * 40f) * Mathf.Exp(-t * 2.2f);
                float tone = Mathf.Sin(2 * Mathf.PI * 55f * t) * 0.5f + Mathf.Sin(2 * Mathf.PI * 58.3f * t) * 0.4f
                             + Mathf.Sin(2 * Mathf.PI * 233f * t) * 0.15f * Mathf.Exp(-t * 5f);
                float noise = (float)(rng.NextDouble() * 2 - 1) * Mathf.Exp(-t * 6f) * 0.5f;
                data[i] = Mathf.Clamp((tone + noise) * env, -1f, 1f) * 0.8f;
            }
            var clip = AudioClip.Create("Stinger (placeholder)", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// Heavier, duller step than the player's, for "someone walking behind you".
        public static AudioClip MakeStep(int seed)
        {
            const int rate = 22050;
            int n = rate / 8;
            var data = new float[n];
            var rng = new System.Random(seed * 31);
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float env = Mathf.Exp(-i / (rate * 0.02f));
                float noise = (float)(rng.NextDouble() * 2 - 1);
                lp += (noise - lp) * 0.12f;
                data[i] = (lp * 1.6f + Mathf.Sin(i * 0.02f) * 0.3f) * env;
            }
            var clip = AudioClip.Create("Step behind (placeholder)", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}

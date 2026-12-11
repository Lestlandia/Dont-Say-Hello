using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// Small generated sounds (phone buzz, ring, breathing; dog barks only as a fallback for Audio/SFX/doggo.ogg), made once and cached by name.
    public static class ProcAudio
    {
        const int Rate = 22050;
        static readonly Dictionary<string, AudioClip> cache = new Dictionary<string, AudioClip>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => cache.Clear();

        /// f(time in seconds, sample index) -> -1..1
        public static AudioClip Make(string name, float seconds, System.Func<float, int, float> f, int seed = 1)
        {
            if (cache.TryGetValue(name, out var c) && c != null) return c;
            int n = Mathf.Max(1, Mathf.RoundToInt(seconds * Rate));
            var data = new float[n];
            Random.State old = Random.state;
            Random.InitState(seed);
            for (int i = 0; i < n; i++) data[i] = Mathf.Clamp(f(i / (float)Rate, i), -1f, 1f);
            Random.state = old;
            c = AudioClip.Create(name, n, 1, Rate, false);
            c.SetData(data, 0);
            cache[name] = c;
            return c;
        }

        static float Env(float t, float len, float attack = 0.01f, float release = 0.04f) =>
            Mathf.Clamp01(t / attack) * Mathf.Clamp01((len - t) / release);

        /// Phone vibration: two short low rattles.
        public static AudioClip Buzz => Make("Buzz", 0.62f, (t, i) =>
        {
            float k = t < 0.25f ? t : t - 0.36f;
            if (k < 0f || k > 0.25f) return 0f;
            float s = Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 165f * t)) * 0.5f + Mathf.Sin(2f * Mathf.PI * 82f * t) * 0.5f;
            return s * Env(k, 0.25f) * (0.6f + 0.4f * Mathf.Sin(2f * Mathf.PI * 31f * t)) * 0.35f;
        });

        /// Screen dying: short falling blip.
        public static AudioClip PowerOff => Make("PowerOff", 0.25f, (t, i) => Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(900f, 180f, t / 0.25f) * t) * Env(t, 0.25f) * 0.18f);

        /// Boot logo: two soft rising tones.
        public static AudioClip BootChime => Make("BootChime", 0.5f, (t, i) =>
        {
            float a = t < 0.22f ? Mathf.Sin(2f * Mathf.PI * 660f * t) * Env(t, 0.22f, 0.01f, 0.1f) : 0f;
            float b = t > 0.18f ? Mathf.Sin(2f * Mathf.PI * 990f * t) * Env(t - 0.18f, 0.32f, 0.01f, 0.25f) : 0f;
            return (a + b) * 0.12f;
        });

        /// Phone ringtone: plain electronic double trill, 2 s per cycle (loop it).
        public static AudioClip Ring => Make("Ring", 2f, (t, i) =>
        {
            bool on = (t < 0.4f) || (t > 0.55f && t < 0.95f);
            if (!on) return 0f;
            float trill = (Mathf.Repeat(t * 20f, 1f) < 0.5f) ? 880f : 1100f;
            float k = t < 0.4f ? t : t - 0.55f;
            return Mathf.Sign(Mathf.Sin(2f * Mathf.PI * trill * t)) * 0.08f * Env(k, 0.4f, 0.005f, 0.02f);
        });

        /// Slow breathing through a phone line: filtered noise swelling in and out, with line hiss. Loop it.
        public static AudioClip Breathing => Make("Breathing", 4.4f, NoiseFn((t) =>
        {
            float ph = Mathf.Repeat(t, 2.2f);
            float inh = ph < 1.1f ? Mathf.Sin(ph / 1.1f * Mathf.PI) : 0f;
            float exh = ph >= 1.1f ? Mathf.Sin((ph - 1.1f) / 1.1f * Mathf.PI) * 0.8f : 0f;
            return 0.04f + 0.5f * Mathf.Pow(inh + exh, 1.5f);
        }, 0.12f), 7);

        /// One hard bark: noisy, pitched burst.
        public static AudioClip Bark(int variant) => Make("Bark" + variant, 0.32f, (t, i) =>
        {
            float f0 = Mathf.Lerp(520f, 260f, t / 0.32f) * (1f + variant * 0.07f);
            float tone = Mathf.Sin(2f * Mathf.PI * f0 * t) + 0.6f * Mathf.Sin(2f * Mathf.PI * f0 * 2.03f * t) + 0.3f * Mathf.Sign(Mathf.Sin(2f * Mathf.PI * f0 * 0.5f * t));
            float noise = Random.value * 2f - 1f;
            float env = Mathf.Clamp01(t / 0.012f) * Mathf.Exp(-t * 11f);
            return (tone * 0.55f + noise * 0.45f) * env * 0.55f;
        }, 11 + variant);

        /// A dog's high whine, falling and fading out.
        public static AudioClip Whine => Make("Whine", 1.8f, (t, i) =>
        {
            float f0 = 1150f + 160f * Mathf.Sin(t * 9f) - t * 220f;
            float env = Mathf.Clamp01(t / 0.15f) * Mathf.Clamp01((1.8f - t) / 0.9f);
            return (Mathf.Sin(2f * Mathf.PI * f0 * t) * 0.7f + Mathf.Sin(2f * Mathf.PI * f0 * 2f * t) * 0.2f) * env * 0.16f;
        });

        /// A single lamp coming on: click + short ballast hum.
        public static AudioClip LampOn => Make("LampOn", 0.6f, (t, i) =>
        {
            float click = t < 0.015f ? (Random.value * 2f - 1f) * (1f - t / 0.015f) : 0f;
            float hum = Mathf.Sin(2f * Mathf.PI * 100f * t) * 0.5f + Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 50f * t)) * 0.15f;
            return click * 0.6f + hum * 0.12f * Mathf.Clamp01((0.6f - t) / 0.4f) * Mathf.Clamp01(t / 0.05f);
        }, 23);

        // ---- car event (placeholders until real recordings are approved)

        /// Car horn: two detuned buzzy tones (~420 / 530 Hz), 0.55 s; longHonk = 1.4 s.
        public static AudioClip CarHonk(bool longHonk) => Make(longHonk ? "CarHonkLong" : "CarHonk", longHonk ? 1.4f : 0.55f, (t, i) =>
        {
            float len = longHonk ? 1.4f : 0.55f;
            float a = Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 420f * t)) * 0.5f + Mathf.Sin(2f * Mathf.PI * 840f * t) * 0.2f;
            float b = Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 530f * t)) * 0.4f + Mathf.Sin(2f * Mathf.PI * 1060f * t) * 0.15f;
            return (a + b) * 0.22f * Env(t, len, 0.012f, 0.06f);
        });

        /// Engine hum, loop: low harmonics of a ~38 Hz firing tone with a little rough noise (pitch it with speed).
        public static AudioClip CarEngine => Make("CarEngine", 2f, NoiseEngine(), 31);

        static System.Func<float, int, float> NoiseEngine()
        {
            float y = 0f;
            return (t, i) =>
            {
                float f = 38f;   // whole cycles in 2 s: loops cleanly
                float tone = Mathf.Sin(2f * Mathf.PI * f * t) * 0.55f + Mathf.Sin(2f * Mathf.PI * f * 2f * t) * 0.3f
                           + Mathf.Sin(2f * Mathf.PI * f * 3f * t) * 0.15f + Mathf.Sin(2f * Mathf.PI * f * 0.5f * t) * 0.2f;
                y += ((Random.value * 2f - 1f) - y) * 0.08f;
                float puls = 0.75f + 0.25f * Mathf.Sin(2f * Mathf.PI * 19f * t);
                return (tone * puls + y * 0.9f) * 0.32f;
            };
        }

        /// Tyres locking up, loop: a wavering squeal (~1.4-1.9 kHz) over hissing noise.
        public static AudioClip CarScreech => Make("CarScreech", 1.5f, ScreechFn(), 37);

        static System.Func<float, int, float> ScreechFn()
        {
            float y = 0f, ph = 0f, ph2 = 0f;
            return (t, i) =>
            {
                float f = 1650f + 220f * Mathf.Sin(2f * Mathf.PI * 4f * t) + 90f * Mathf.Sin(2f * Mathf.PI * 11.3f * t);
                ph += 2f * Mathf.PI * f / Rate; ph2 += 2f * Mathf.PI * f * 1.51f / Rate;
                y += ((Random.value * 2f - 1f) - y) * 0.45f;
                float squeal = Mathf.Sin(ph) * 0.5f + Mathf.Sin(ph2) * 0.18f;
                float edge = Mathf.Clamp01(t / 0.03f) * Mathf.Clamp01((1.5f - t) / 0.03f);   // smooth loop seam
                return (squeal * 0.6f + y * 0.35f) * 0.3f * edge;
            };
        }

        /// The hit: a deep body thud, a metal crunch and windscreen glass breaking, then nothing.
        public static AudioClip CarImpact => Make("CarImpact", 1.3f, (t, i) =>
        {
            float thud = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(95f, 45f, Mathf.Clamp01(t / 0.25f)) * t) * Mathf.Exp(-t * 9f);
            float crunch = (Random.value * 2f - 1f) * Mathf.Exp(-t * 14f) * 0.8f
                         + Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 233f * t + Mathf.Sin(2f * Mathf.PI * 71f * t) * 3f)) * Mathf.Exp(-t * 10f) * 0.25f;
            float gt = t - 0.05f;
            float glass = gt > 0f ? ((Random.value * 2f - 1f) * (Random.value < 0.08f ? 1f : 0.25f)) * Mathf.Exp(-gt * 5f) * 0.55f
                                    + Mathf.Sin(2f * Mathf.PI * 3900f * t) * Mathf.Exp(-gt * 18f) * 0.15f : 0f;
            return (thud * 0.9f + crunch * 0.6f + glass) * 0.7f;
        }, 41);

        /// Hit by the car (placeholder): a very loud crash. Body slam + bonnet metal crumpling + windscreen glass, soft-clipped hot.
        public static AudioClip CarCrash => Make("CarCrash", 2.2f, (t, i) =>
        {
            float slam = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(110f, 38f, Mathf.Clamp01(t / 0.35f)) * t) * Mathf.Exp(-t * 6f);
            float noise = Random.value * 2f - 1f;
            float metal = noise * Mathf.Exp(-t * 7f) * 0.9f
                        + Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 187f * t + Mathf.Sin(2f * Mathf.PI * 53f * t) * 5f)) * Mathf.Exp(-t * 5f) * 0.35f
                        + Mathf.Sin(2f * Mathf.PI * 611f * t + Mathf.Sin(2f * Mathf.PI * 13f * t) * 2f) * Mathf.Exp(-t * 3.5f) * 0.18f;   // panel ring
            float gt = t - 0.04f;
            float glass = gt > 0f ? noise * (Random.value < 0.12f ? 1f : 0.2f) * Mathf.Exp(-gt * 3.2f) * 0.8f
                                    + Mathf.Sin(2f * Mathf.PI * 4300f * t) * Mathf.Exp(-gt * 12f) * 0.25f : 0f;
            float tail = t > 0.5f ? noise * (Random.value < 0.02f ? 0.6f : 0f) * Mathf.Exp(-(t - 0.5f) * 2.5f) : 0f;   // shards still falling
            float x = slam * 1.6f + metal + glass + tail;
            return (float)System.Math.Tanh(x * 1.8f) * 0.98f;
        }, 47);

        /// After the crash (placeholder): faint high ringing in the ears, loops.
        public static AudioClip EarRing => Make("EarRing", 3f, (t, i) =>
            (Mathf.Sin(2f * Mathf.PI * 6200f * t) * 0.7f + Mathf.Sin(2f * Mathf.PI * 6213f * t) * 0.3f) * 0.05f);

        /// Waking up after the crash (placeholder): slow, muffled heartbeat (lub-dub every 1.4 s), loops.
        public static AudioClip SlowHeartbeat => Make("SlowHeartbeat", 1.4f, (t, i) =>
        {
            float a = t < 0.18f ? Mathf.Sin(2f * Mathf.PI * 52f * t) * Mathf.Sin(Mathf.PI * t / 0.18f) : 0f;
            float t2 = t - 0.28f;
            float b = t2 > 0f && t2 < 0.15f ? Mathf.Sin(2f * Mathf.PI * 44f * t2) * Mathf.Sin(Mathf.PI * t2 / 0.15f) * 0.7f : 0f;
            return (a + b) * 0.8f;
        }, 53);

        /// Landing hard on the asphalt: short dull thud.
        public static AudioClip BodyThud => Make("BodyThud", 0.45f, (t, i) =>
        {
            float thud = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(80f, 40f, t / 0.45f) * t) * Mathf.Exp(-t * 12f);
            float slap = (Random.value * 2f - 1f) * Mathf.Exp(-t * 40f) * 0.5f;
            return (thud + slap) * 0.6f;
        }, 43);

        static System.Func<float, int, float> NoiseFn(System.Func<float, float> amp, float lowpass)
        {
            float y = 0f, y2 = 0f;
            return (t, i) =>
            {
                float x = Random.value * 2f - 1f;
                y += (x - y) * lowpass; y2 += (y - y2) * 0.5f;
                return (y2 * 3.5f * amp(t)) + (Random.value * 2f - 1f) * 0.012f;
            };
        }
    }
}

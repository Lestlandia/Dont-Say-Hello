using UnityEngine;

namespace DontSayHello
{
    /// Floorboard that creaks: a noise spike for nearby NoiseListeners when the player steps on it.
    /// Add a BoxCollider set to Is Trigger (a bit taller than the board) and this component.
    [RequireComponent(typeof(Collider))]
    public class CreakyBoard : MonoBehaviour
    {
        [Tooltip("Noise emitted when stepped on.")]
        public float loudness = 18f;
        [Tooltip("Multiplier when the player is creeping.")]
        [Range(0f, 1f)] public float creepMultiplier = 0.5f;
        [Tooltip("Optional creak sound. Empty = generated placeholder.")]
        public AudioClip creakClip;

        AudioSource source;
        AudioClip creak;

        void Reset() => GetComponent<Collider>().isTrigger = true;

        void Awake()
        {
            source = gameObject.AddComponent<AudioSource>();
            source.spatialBlend = 1f;
            source.playOnAwake = false;
            creak = creakClip != null ? creakClip : MakeCreak();
        }

        void OnTriggerEnter(Collider other)
        {
            var p = other.GetComponentInParent<PlayerController>();
            if (p == null) return;
            float loud = p.Mode == MoveMode.Creep ? loudness * creepMultiplier : loudness;
            NoiseEmitter.Emit(transform.position, loud);
            source.PlayOneShot(creak, 0.9f);
            HUD.Log($"Creak! +{loud:0}");
        }

        static AudioClip MakeCreak()
        {
            const int rate = 22050;
            int n = (int)(rate * 0.5f);
            var data = new float[n];
            float phase = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float freq = 180f + 90f * Mathf.Sin(t * 9f) + 40f * Mathf.Sin(t * 37f);
                phase += freq / rate;
                float saw = (phase % 1f) * 2f - 1f;
                float env = Mathf.Sin(Mathf.PI * t / 0.5f);
                data[i] = saw * env * 0.35f;
            }
            var clip = AudioClip.Create("Creak", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}

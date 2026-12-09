using System;
using UnityEngine;

namespace DontSayHello
{
    /// Emits a noise event per footstep. Creeping is quiet, sprinting is loud.
    /// Any NoiseListener in range picks it up. Also plays a random footstep sound (Audio/SFX/Footsteps).
    /// Put on the player next to PlayerController.
    [RequireComponent(typeof(PlayerController))]
    [DisallowMultipleComponent]
    public class NoiseEmitter : MonoBehaviour
    {
        /// position, loudness
        public static event Action<Vector3, float> OnNoise;

        [Header("Loudness per step")]
        [Tooltip("Noise per step while creeping.")]
        public float creepLoudness = 1f;
        [Tooltip("Noise per step while walking.")]
        public float walkLoudness = 4f;
        [Tooltip("Noise per step while sprinting.")]
        public float sprintLoudness = 10f;

        [Header("Stride length (m)")]
        [Tooltip("Distance between steps while creeping.")]
        public float creepStride = 0.55f;
        [Tooltip("Distance between steps while walking.")]
        public float walkStride = 0.8f;
        [Tooltip("Distance between steps while sprinting.")]
        public float sprintStride = 1.3f;

        [Header("Audio")]
        [Tooltip("Play footstep sounds.")]
        public bool playFootsteps = true;
        [Tooltip("Footstep clips, one picked at random per step (never the same twice in a row). Empty in the editor = filled from Assets/_Game/Audio/SFX/Footsteps. Still empty = generated placeholder.")]
        public AudioClip[] footstepClips;
        [Range(0f, 1f)] public float creepVolume = 0.25f;
        [Range(0f, 1f)] public float walkVolume = 0.5f;
        [Range(0f, 1f)] public float sprintVolume = 0.75f;
        [Tooltip("Random pitch change per step (0.05 = +-5%).")]
        [Range(0f, 0.3f)] public float pitchVariation = 0.05f;
        [Tooltip("Random volume change per step (0.15 = +-15%).")]
        [Range(0f, 0.5f)] public float volumeVariation = 0.15f;

        /// Last emitted step loudness, fades out for the debug HUD.
        public float LastNoise { get; private set; }
        public int StepCount { get; private set; }
        /// 0..1 progress towards the next footfall (0 = foot just landed). Used by the camera bob.
        public float StepProgress { get; private set; }

        PlayerController player;
        AudioSource source;
        AudioClip stepClip;
        CharacterController cc;
        float distance;
        int lastClip = -1;

        void Awake()
        {
            player = GetComponent<PlayerController>();
            cc = GetComponent<CharacterController>();
#if UNITY_EDITOR
            AutoFill();
#endif
            if (GameAssets.Empty(footstepClips) && GameAssets.Get() != null && !GameAssets.Empty(GameAssets.Get().footsteps))
                footstepClips = GameAssets.Get().footsteps;   // builds
            AudioPrewarm.Load(footstepClips);   // decode now, not on the first step (running cycles through all of them)
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            stepClip = MakeStepClip();
        }

        void OnDisable() { if (source != null) source.Stop(); }

        public static void Emit(Vector3 position, float loudness) => OnNoise?.Invoke(position, loudness);

        void Update()
        {
            LastNoise = Mathf.MoveTowards(LastNoise, 0f, 8f * Time.deltaTime);
            // no steps when standing, or when the controller is switched off (cutscenes: its speed would stay frozen)
            if (player == null || !player.enabled || player.Mode == MoveMode.Idle || player.CurrentSpeed < 0.2f) return;
            if (cc != null && !cc.isGrounded) return;   // no steps in the air

            distance += player.CurrentSpeed * Time.deltaTime;
            float stride, loud, vol;
            switch (player.Mode)
            {
                case MoveMode.Creep: stride = creepStride; loud = creepLoudness; vol = creepVolume; break;
                case MoveMode.Sprint: stride = sprintStride; loud = sprintLoudness; vol = sprintVolume; break;
                default: stride = walkStride; loud = walkLoudness; vol = walkVolume; break;
            }

            StepProgress = Mathf.Clamp01(distance / Mathf.Max(stride, 0.01f));
            if (distance >= stride)
            {
                distance = 0f;
                StepProgress = 0f;
                StepCount++;
                LastNoise = loud;
                Emit(transform.position, loud);
                var clip = PickClip();
                if (playFootsteps && clip != null)
                {
                    // a chase makes the steps harder and a bit higher (panic)
                    float panic = player.ChaseIntensity;
                    source.pitch = 1f + UnityEngine.Random.Range(-pitchVariation, pitchVariation) + panic * 0.05f;
                    float v = vol * (1f + UnityEngine.Random.Range(-volumeVariation, volumeVariation)) * (1f + panic * 0.25f);
                    source.PlayOneShot(clip, Mathf.Clamp01(v));
                }
            }
        }

        AudioClip PickClip()
        {
            if (footstepClips == null || footstepClips.Length == 0) return stepClip;
            int i = UnityEngine.Random.Range(0, footstepClips.Length);
            if (footstepClips.Length > 1 && i == lastClip) i = (i + 1 + UnityEngine.Random.Range(0, footstepClips.Length - 1)) % footstepClips.Length;
            lastClip = i;
            return footstepClips[i] != null ? footstepClips[i] : stepClip;
        }

#if UNITY_EDITOR
        void Reset() { AutoFill(); }

        void AutoFill()
        {
            if (footstepClips != null && footstepClips.Length > 0 && footstepClips[0] != null) return;
            var list = new System.Collections.Generic.List<AudioClip>();
            foreach (var guid in UnityEditor.AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/_Game/Audio/SFX/Footsteps" }))
                list.Add(UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid)));
            list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            if (list.Count > 0) footstepClips = list.ToArray();
        }
#endif

        static AudioClip MakeStepClip()
        {
            const int rate = 22050;
            int n = rate / 12;
            var data = new float[n];
            var rng = new System.Random(7);
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float env = Mathf.Exp(-i / (rate * 0.012f));
                float noise = (float)(rng.NextDouble() * 2 - 1);
                lp += (noise - lp) * 0.25f; // soft "crunch" in snow
                data[i] = lp * env;
            }
            var clip = AudioClip.Create("Step", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}

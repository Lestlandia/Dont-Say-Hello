using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// Background music driven by the stalker:
    ///   PreChase  - from the start until he chases you for the first time
    ///   Chase     - whenever he is chasing you
    ///   PostChase - every calm moment after you have outrun him once (never back to PreChase)
    /// Tracks loop and crossfade. If a group has several clips one is picked at random.
    /// Added automatically at runtime when no MusicDirector is in the scene.
    public class MusicDirector : MonoBehaviour
    {
        public enum MusicState { Silent, PreChase, Chase, PostChase }

        public static MusicDirector Instance { get; private set; }

        [Header("Tracks (empty in the editor = filled from Assets/_Game/Audio/Music)")]
        [Tooltip("Before the stalker has ever chased you (idle_pre_encounter).")]
        public List<AudioClip> preChase = new List<AudioClip>();
        [Tooltip("While he chases you (chase).")]
        public List<AudioClip> chase = new List<AudioClip>();
        [Tooltip("Calm moments after you outran him once (idle_postchase).")]
        public List<AudioClip> postChase = new List<AudioClip>();

        [Header("Mix")]
        [Range(0f, 1f)] public float volume = 0.6f;
        [Tooltip("Fade-in of the first track when the game starts.")]
        public float startFade = 2.5f;
        [Tooltip("Crossfade into the chase music (short, it should hit).")]
        public float toChaseFade = 0.5f;
        [Tooltip("Crossfade from the chase back to calm music.")]
        public float fromChaseFade = 3f;
        [Tooltip("Any other crossfade.")]
        public float crossfade = 1.5f;

        public MusicState State { get; private set; } = MusicState.Silent;
        /// True once you have escaped a chase; from then on calm music is PostChase.
        public static bool HasEscaped { get; private set; }
        /// Dev console: pretend you have (or haven't) outrun him already.
        public static void SetEscaped(bool v) => HasEscaped = v;
        /// Set = this music regardless of the stalker (the office at the end: Silent). null = normal.
        public static MusicState? Forced;

        AudioSource a, b;          // a = current, b = fading out
        float fadeTime, fadeT = 1f;
        StalkerState lastStalker = StalkerState.Dormant;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { HasEscaped = false; Forced = null; Instance = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;   // also every scene loaded later (menu -> town)
            Ensure();
        }

        static void OnSceneLoaded(UnityEngine.SceneManagement.Scene s, UnityEngine.SceneManagement.LoadSceneMode m) => Ensure();

        static void Ensure()
        {
            if (FindAnyObjectByType<MusicDirector>() != null) return;
            var md = new GameObject("Music Director").AddComponent<MusicDirector>();
            if (FindAnyObjectByType<MainMenu>() != null) md.volume *= 0.45f;   // title screen: the idle track, quietly
        }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
#if UNITY_EDITOR
            AutoFill();
#endif
            var ga = GameAssets.Get();   // builds: the editor-only AutoFill does not exist there
            if (ga != null)
            {
                if (preChase.Count == 0) preChase.AddRange(ga.preChase);
                if (chase.Count == 0) chase.AddRange(ga.chase);
                if (postChase.Count == 0) postChase.AddRange(ga.postChase);
            }
            a = MakeSource(); b = MakeSource();
        }

        AudioSource MakeSource()
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false; s.loop = true; s.spatialBlend = 0f; s.volume = 0f; s.priority = 0;
            return s;
        }

        void Start() { Switch(MusicState.PreChase, startFade); }

        void Update()
        {
            var st = StalkerAI.Instance != null ? StalkerAI.Instance.State : StalkerState.Dormant;
            if (lastStalker == StalkerState.Chase && st != StalkerState.Chase && st != StalkerState.Caught)
                HasEscaped = true;                       // gave up / lost you / safe door / despawned
            lastStalker = st;

            var want = Forced ?? (st == StalkerState.Chase ? MusicState.Chase : (HasEscaped ? MusicState.PostChase : MusicState.PreChase));
            if (want != State)
                Switch(want, want == MusicState.Chase ? toChaseFade : (State == MusicState.Chase ? fromChaseFade : crossfade));

            // crossfade
            if (fadeT < 1f)
            {
                fadeT = fadeTime <= 0f ? 1f : Mathf.Min(1f, fadeT + Time.unscaledDeltaTime / fadeTime);
                float k = Mathf.SmoothStep(0f, 1f, fadeT);
                a.volume = volume * k;
                b.volume = b.isPlaying ? volume * (1f - k) * bStartVol : 0f;
                if (fadeT >= 1f && b.isPlaying) b.Stop();
            }
            else a.volume = volume;
        }

        float bStartVol = 1f;

        void Switch(MusicState s, float fade)
        {
            State = s;
            var clip = Pick(s);
            // swap: the playing source fades out, the other fades in
            var t = a; a = b; b = t;
            bStartVol = volume > 0f ? Mathf.Clamp01(b.volume / volume) : 0f;
            a.Stop(); a.clip = clip; a.volume = 0f;
            if (clip != null) a.Play();
            fadeTime = fade; fadeT = 0f;
            Debug.Log($"[MusicDirector] {s} -> {(clip != null ? clip.name : "no clip")}");
        }

        AudioClip Pick(MusicState s)
        {
            var list = s == MusicState.Chase ? chase : s == MusicState.PostChase ? postChase : s == MusicState.PreChase ? preChase : null;
            if (list == null || list.Count == 0) return null;
            return list[Random.Range(0, list.Count)];
        }

#if UNITY_EDITOR
        void Reset() { AutoFill(); }

        void AutoFill()
        {
            Fill(preChase, "idle_pre");
            Fill(chase, "chase", "idle");
            Fill(postChase, "idle_post");
        }

        static void Fill(List<AudioClip> list, string prefix, string exclude = null)
        {
            if (list.Count > 0) return;
            foreach (var guid in UnityEditor.AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/_Game/Audio/Music" }))
            {
                var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                var name = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                if (!name.StartsWith(prefix)) continue;
                if (exclude != null && name.StartsWith(exclude)) continue;
                list.Add(UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(path));
            }
        }
#endif
    }
}

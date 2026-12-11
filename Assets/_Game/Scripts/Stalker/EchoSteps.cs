using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace DontSayHello
{
    /// "Echo" encounter: audio only. Footsteps behind you that copy yours half a step late, from a few metres back
    /// along the path you walked. When you stop, they take one more step. They stop the instant you turn round to look;
    /// sometimes (Stalker Chance) he is then standing far back in the fog (a Glimpse: gone when you look away).
    /// Added automatically by the StalkerDirector, which starts it.
    public class EchoSteps : MonoBehaviour
    {
        public static EchoSteps Instance { get; private set; }
        public static bool Active => Instance != null && Instance.running;

        [Tooltip("How long it lasts if you never look back (s, random between).")]
        public float minDuration = 15f, maxDuration = 30f;
        [Tooltip("How far behind you the steps come from (m).")]
        public float behindDistance = 8f;
        [Tooltip("Delay after each of your steps (s), about half a step.")]
        public float stepDelay = 0.25f;
        [Range(0f, 1f)] public float volume = 0.6f;
        [Tooltip("Base pitch (slightly different from yours) and random variation.")]
        public float pitch = 0.93f, pitchVariation = 0.04f;
        [Tooltip("Looking back within this angle (degrees) of the steps stops them.")]
        public float turnAngle = 45f;
        [Tooltip("Chance (0-1) that he is standing far back when you turn round.")]
        [Range(0f, 1f)] public float stalkerChance = 0.2f;
        [Tooltip("Sanity lost per second while the steps follow you.")]
        public float sanityDrain = 1f;
        [Tooltip("Alley-like reverb on the steps.")]
        public bool reverb = true;

        AudioSource src;
        readonly List<Vector3> trail = new List<Vector3>();
        readonly List<float> pending = new List<float>();
        float timer, trailTimer, lastPlayerStep;
        int lastStepCount, lastClip = -1;
        bool running, extraDone, hadStep;
        float startTime;

        void Awake()
        {
            Instance = this;
            var go = new GameObject("Echo steps");
            go.transform.SetParent(transform, false);
            src = go.AddComponent<AudioSource>();
            src.playOnAwake = false; src.spatialBlend = 1f; src.minDistance = 2f; src.maxDistance = 30f; src.rolloffMode = AudioRolloffMode.Linear;
            if (reverb) go.AddComponent<AudioReverbFilter>().reverbPreset = AudioReverbPreset.Alley;
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        public void Begin()
        {
            var p = PlayerController.Instance; if (p == null) return;
            var em = p.GetComponent<NoiseEmitter>();
            running = true; extraDone = true; hadStep = false; startTime = Time.time;
            timer = Random.Range(minDuration, maxDuration);
            lastStepCount = em != null ? em.StepCount : 0;
            pending.Clear();
            HUD.Log("Echo: footsteps behind you");
        }

        public void Stop() { running = false; pending.Clear(); }

        void Update()
        {
            var p = PlayerController.Instance; if (p == null) return;
            Vector3 pp = p.transform.position;
            trailTimer -= Time.deltaTime;
            if (trailTimer <= 0f)
            {
                trailTimer = 0.2f;
                if (trail.Count == 0 || Vector3.Distance(trail[trail.Count - 1], pp) > 0.3f) trail.Add(pp);
                if (trail.Count > 120) trail.RemoveAt(0);
            }
            if (!running) return;

            timer -= Time.deltaTime;
            var san = p.GetComponent<Sanity>(); if (san != null) san.Add(-sanityDrain * Time.deltaTime);
            src.transform.position = BehindPoint(pp, p.transform) + Vector3.up * 0.2f;

            // copy your steps half a step late; one more step after you stop
            var em = p.GetComponent<NoiseEmitter>();
            if (em != null && em.StepCount != lastStepCount)
            {
                lastStepCount = em.StepCount;
                pending.Add(Time.time + stepDelay);
                lastPlayerStep = Time.time; extraDone = false; hadStep = true;
            }
            if (hadStep && !extraDone && Time.time - lastPlayerStep > 0.75f) { pending.Add(Time.time); extraDone = true; }
            for (int i = pending.Count - 1; i >= 0; i--)
                if (Time.time >= pending[i]) { pending.RemoveAt(i); PlayStep(em); }

            // you turn round: silence (sometimes he's standing back there)
            var cam = Camera.main;
            if (cam != null && Time.time - startTime > 1f)
            {
                Vector3 to = src.transform.position - cam.transform.position; to.y = 0f;
                Vector3 f = cam.transform.forward; f.y = 0f;
                if (to.sqrMagnitude > 0.01f && Vector3.Angle(f, to) < turnAngle) { LookedBack(pp, to.normalized); return; }
            }
            if (timer <= 0f) { Stop(); HUD.Log("Echo: steps stopped"); }
        }

        void LookedBack(Vector3 pp, Vector3 dir)
        {
            Stop();
            HUD.Log("Echo: you looked back");
            var s = StalkerAI.Instance;
            // GLIMPSE disabled (Alexander, Dec 10): he no longer stands far back in the fog when you look back
            // if (s != null && !s.Active && Random.value < stalkerChance
            //     && NavMesh.SamplePosition(pp + dir * 30f, out var hit, 4f, NavMesh.AllAreas))
            //     s.BeginFrozen(hit.position, EncounterType.Glimpse);
        }

        void PlayStep(NoiseEmitter em)
        {
            var clips = em != null ? em.footstepClips : null;
            if (clips == null || clips.Length == 0) return;
            int i = Random.Range(0, clips.Length);
            if (clips.Length > 1 && i == lastClip) i = (i + 1 + Random.Range(0, clips.Length - 1)) % clips.Length;
            lastClip = i;
            if (clips[i] == null) return;
            src.pitch = pitch + Random.Range(-pitchVariation, pitchVariation);
            src.PlayOneShot(clips[i], volume * Random.Range(0.85f, 1.1f));
        }

        /// `behindDistance` metres back along the path you walked.
        Vector3 BehindPoint(Vector3 pp, Transform player)
        {
            float need = behindDistance; Vector3 prev = pp;
            for (int i = trail.Count - 1; i >= 0; i--)
            {
                float d = Vector3.Distance(prev, trail[i]);
                if (d >= need) return Vector3.Lerp(prev, trail[i], need / Mathf.Max(d, 1e-4f));
                need -= d; prev = trail[i];
            }
            Vector3 back = -player.forward; back.y = 0f;
            return prev + back.normalized * need;
        }
    }
}

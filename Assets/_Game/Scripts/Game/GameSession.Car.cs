using System.Collections;
using UnityEngine;

namespace DontSayHello
{
    /// Hit by a car (CarEvent). Impact: a very loud crash, a 0.2 s slice of the hit (CarSlam: head whipped up and sideways,
    /// headlight glare), then a hard cut to black. About 2 s of black,
    /// silent but for a faint ringing in the ears. Then you come to: lying on the road at ground level, the view hazy
    /// (blur, a drifting double image, dark edges, PS1Present _Haze), slowly drifting and tilting, a muffled slow heartbeat
    /// and breathing, your blood (red) spreading on the empty road (the car never braked and is gone).
    /// After ~5.5 s your vision fades out again: black, GAME OVER, cause "Hit by a car". No stalker. All in-engine.
    public partial class GameSession
    {
        bool carDeath;

        /// Returns false when a death isn't allowed now (then the car just drives on).
        public bool DieByCar(MovingCar car, float speed)
        {
            if (phase != Phase.Playing || Blackout.Active || car == null) return false;
            survived = GameStats.Survived; distance = GameStats.distance;
            GameStats.causeOfDeath = "Hit by a car";
            phase = Phase.Dying; phaseT = 0f; carDeath = true;
            fade = 0f;   // a 0.2 s slice of the hit first (CarSlam), then a hard cut to black
            car.TakeOver();
            StartCoroutine(CarDeath(car, speed));
            return true;
        }

        static void SetHaze(float h)
        {
            var m = PS1Camera.Instance != null ? PS1Camera.Instance.PresentMaterial : null;
            if (m != null) m.SetFloat("_Haze", h);
        }

        static float Ease(float u) => u * u * (3f - 2f * u);

        /// Timeline (s from the impact). Public for the tests.
        /// The slice of the hit you see before the cut to black (s, unscaled time: the same at 60 fps and uncapped).
        public static float CarSlam = 0.2f;
        float slamGlare;   // headlight glare over the view during the slam (OnGUI)

        public const float CarBlackHold = 2.0f, CarWakeFadeIn = 1.4f, CarWakeLength = 5.6f, CarVisionOut = 1.6f, CarBlackAfter = 1.0f;

        IEnumerator CarDeath(MovingCar car, float v)
        {
            var pc = player.GetComponent<PlayerController>();
            if (pc != null) pc.enabled = false;
            var cc = player.GetComponent<CharacterController>(); if (cc != null) cc.enabled = false;
            foreach (var b in player.GetComponentsInChildren<Behaviour>())
                if (b is Interactor || b is Smoking || b is PhoneViewmodel || b is PhoneMap || b is ViewmodelSprite || b is NoiseEmitter || b is EchoSteps) b.enabled = false;
            if (EchoSteps.Instance != null) EchoSteps.Instance.enabled = false;
            if (StalkerAI.Instance != null) { if (StalkerAI.Instance.Active) StalkerAI.Instance.Despawn(); StalkerAI.Instance.enabled = false; }
            if (StalkerDirector.Instance != null) StalkerDirector.Instance.enabled = false;
            MusicDirector.Forced = MusicDirector.MusicState.Silent;
            var cam = pc != null ? pc.cameraPivot : Camera.main.transform;

            // ---- impact: the crash, black, the world goes silent (only our ignoreListenerPause sources play on)
            var sfx = gameObject.AddComponent<AudioSource>(); sfx.spatialBlend = 0f; sfx.ignoreListenerPause = true; sfx.priority = 0;
            sfx.PlayOneShot(ProcAudio.CarCrash, 1f);
            car.StopScreech(); car.EngineOff();
            bool hadPause = AudioListener.pause;

            // ---- the slam: ~0.2 s, your head whipped sideways away from the car (never up: dropping a little), rolling, the headlights blowing out the view
            {
                Vector3 cf = car.Forward;
                Vector3 side0 = Vector3.Cross(Vector3.up, cf).normalized;
                Vector3 toPlayer = player.position - car.transform.position; toPlayer.y = 0f;
                float away = Vector3.Dot(toPlayer, side0) >= 0f ? 1f : -1f;   // thrown towards the side you stood on
                Vector3 p0 = cam.position; Quaternion r0 = cam.rotation;
                float s0 = car.S, st = 0f;
                while (st < CarSlam)
                {
                    st += Time.unscaledDeltaTime;
                    float u = Mathf.Clamp01(st / CarSlam), k = 1f - (1f - u) * (1f - u) * (1f - u);   // ease out: the hit is all at the start
                    car.PoseAt(s0 + v * st);   // the driver doesn't brake
                    float shake = (1f - u) * Mathf.Sin(st * 95f) * 2.5f;   // time-based, same at any frame rate
                    cam.SetPositionAndRotation(p0 + cf * (v * st) - Vector3.up * (0.12f * k) + side0 * (away * 0.45f * k),
                        Quaternion.AngleAxis(away * 40f * k + shake, Vector3.up) * r0 * Quaternion.Euler(-10f * k + shake, 0f, -away * 30f * k));
                    slamGlare = 0.35f + 0.6f * u;
                    yield return null;
                }
                slamGlare = 0f;
            }
            fade = 1f;   // hard cut, no fade
            AudioListener.pause = true;   // wind, footsteps, the car: gone. The crash rings out over the silence.

            // ---- where you end up: thrown ~3-5 m along the car's way (kept out of walls), lying low on your side
            Vector3 f = car.Forward;
            Vector3 side = Vector3.Cross(Vector3.up, f).normalized;
            float driftSide = Random.value < 0.5f ? -1f : 1f;
            float groundY = player.position.y;
            if (CarEvent.GroundAt(new Vector2(player.position.x, player.position.z), player.position.y, out float gy, out _)) groundY = gy;
            Vector3 flat0 = new Vector3(player.position.x, groundY, player.position.z);
            float throwDist = Mathf.Clamp(2.5f + v * 0.18f, 3f, 5.5f);
            if (Physics.SphereCast(flat0 + Vector3.up * 1f, 0.3f, f, out var wall, throwDist + 1.2f, ~0, QueryTriggerInteraction.Ignore) && !wall.collider.name.StartsWith("Asphalt"))
                throwDist = Mathf.Max(1.2f, wall.distance - 0.8f);
            Vector3 rest = flat0 + f * throwDist + side * driftSide * 0.5f;
            // the car stopped ~3 m short of you (it isn't seen until you come to)
            float carS = car.S + Mathf.Max(0.5f, throwDist - 3f - car.brain.halfLen);
            car.PoseAt(carS);
            Vector3 carFront = car.transform.position + car.Forward * car.brain.halfLen + Vector3.up * 0.65f;
            const float eyeH = 0.13f;   // lying on the road
            Vector3 eye = new Vector3(rest.x, groundY + eyeH, rest.z);
            Vector3 toCar = Vector3.ProjectOnPlane(carFront - eye, Vector3.up).normalized;
            car.gameObject.SetActive(false);   // it never stopped: by the time you come to it's long gone
            // looking along the road back at the car, a little down so the pool fills the lower part of the view
            Quaternion baseRot = Quaternion.LookRotation((toCar + Vector3.down * 0.10f).normalized, Vector3.up) * Quaternion.Euler(0f, 0f, 62f * driftSide);
            cam.SetPositionAndRotation(eye, baseRot);

            // ---- black: ~2 s, faint ringing in the ears
            var ring = gameObject.AddComponent<AudioSource>(); ring.spatialBlend = 0f; ring.ignoreListenerPause = true; ring.loop = true; ring.clip = ProcAudio.EarRing; ring.volume = 0f; ring.Play();
            float t = 0f;
            while (t < CarBlackHold)
            {
                t += Mathf.Min(Time.unscaledDeltaTime, 0.05f); DeathT = t;
                fade = 1f;
                ring.volume = Mathf.Clamp01((t - 0.5f) / 1.0f) * 0.5f;
                yield return null;
            }

            // ---- coming to: hazy, drifting, heartbeat and breath muffled; blood spreads towards the car
            var heart = gameObject.AddComponent<AudioSource>(); heart.spatialBlend = 0f; heart.ignoreListenerPause = true; heart.loop = true; heart.clip = ProcAudio.SlowHeartbeat; heart.volume = 0f; heart.pitch = 0.92f; heart.Play();
            var breath = gameObject.AddComponent<AudioSource>(); breath.spatialBlend = 0f; breath.ignoreListenerPause = true; breath.loop = true;
            breath.clip = pc != null && pc.chaseBreathing != null ? pc.chaseBreathing : ProcAudio.Breathing; breath.pitch = 0.62f; breath.volume = 0f; breath.Play();
            var lp = gameObject.AddComponent<AudioLowPassFilter>(); lp.cutoffFrequency = 520f;   // muffled (affects this object's sources only)
            // the pool starts under your head (just out of view) and creeps into the near edge of the picture
            var pool = BuildPool(new Vector3(eye.x, groundY + 0.02f, eye.z) - toCar * 0.35f, toCar);
            if (pool != null) pool.tr.localScale *= 0.65f;
            float w = 0f, total = CarWakeLength;
            while (w < total)
            {
                float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f); w += dt; t += dt; DeathT = t;
                float fin = Mathf.Clamp01(w / CarWakeFadeIn), fout = Mathf.Clamp01((w - (total - CarVisionOut)) / CarVisionOut);
                fade = Mathf.Max(1f - Ease(fin) * 0.92f, Ease(fout));          // never quite clear; fades out again at the end
                SetHaze(Mathf.Lerp(1f, 0.7f, Ease(Mathf.Clamp01(w / 3f))) + 0.3f * fout);
                // slow drift and tilt, a faint breathing rise
                Quaternion drift = Quaternion.Euler(Mathf.Sin(w * 0.37f) * 2.2f + Mathf.Sin(w * 1.1f) * 0.4f, Mathf.Sin(w * 0.23f + 1f) * 3.0f, Mathf.Sin(w * 0.29f) * 4f);
                cam.SetPositionAndRotation(eye + Vector3.up * Mathf.Sin(w * 1.2f) * 0.004f, baseRot * drift);
                if (pool != null) pool.SetFrame(Mathf.Min(PoolFrames - 1, Mathf.FloorToInt(Mathf.Clamp01(w / 4.2f) * PoolFrames)));
                ring.volume = 0.5f * (1f - fin) + 0.12f;
                heart.volume = 0.55f * fin * (1f - fout * 0.7f);
                breath.volume = 0.35f * fin * (1f - fout);
                yield return null;
            }

            ring.Stop(); heart.Stop(); breath.Stop();
            Destroy(lp); Destroy(ring); Destroy(heart); Destroy(breath);
            fade = 1f;
            phase = Phase.Black; phaseT = 0f;
            yield return new WaitForSecondsRealtime(CarBlackAfter);
            SetHaze(0f);
            AudioListener.pause = hadPause;
            phase = Phase.Over; phaseT = 0f;
            MenuGUI.FreeCursor();
            Time.timeScale = 0f;
        }

        void OnDisable() { SetHaze(0f); }
    }
}

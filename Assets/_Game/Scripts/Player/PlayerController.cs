using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.AI;

namespace DontSayHello
{
    public enum MoveMode { Idle, Creep, Walk, Sprint }

    /// First-person movement: walk, sprint, creep (keys from Controls, rebindable in Options), mouse look.
    /// Put on the player root next to a CharacterController; the Camera goes on a child object.
    /// Optional siblings it reads: Stamina (sprint limit), Smoking (slows you while smoking, see slowWhileSmoking).
    [RequireComponent(typeof(CharacterController))]
    [DisallowMultipleComponent]
    public class PlayerController : MonoBehaviour
    {
        public static PlayerController Instance { get; private set; }

        [Tooltip("Child transform holding the camera (rotated for pitch, moved for creep height). Empty = first child Camera.")]
        public Transform cameraPivot;

        [Header("Speeds (m/s)")]
        [Tooltip("Speed while holding C / Ctrl. Quietest footsteps.")]
        public float creepSpeed = 1.4f;
        [Tooltip("Normal walking speed.")]
        public float walkSpeed = 3.0f;
        [Tooltip("Speed while holding Shift (needs Stamina). Loudest footsteps.")]
        public float sprintSpeed = 7.5f;
        // renamed from smokingSlowsYou (the scenes saved that as off; a new name makes them all take this default without touching the scenes)
        [Tooltip("On = smoking caps your speed at Smoking Speed and you can't sprint until the cigarette is finished.")]
        public bool slowWhileSmoking = true;
        [Tooltip("Speed cap while smoking (only if Slow While Smoking is on).")]
        public float smokingSpeed = 1.6f;

        [System.Serializable]
        public struct BobSettings
        {
            [Tooltip("Vertical bob (m), lowest on each footfall.")] public float vertical;
            [Tooltip("Side sway (m), one full left-right per two steps.")] public float sway;
            [Tooltip("Roll (degrees).")] public float roll;
            [Tooltip("Random variation per step (0-1) so it isn't a perfect sine.")] [Range(0f, 1f)] public float irregularity;
            [Tooltip("Extra drop (m) on each footfall that springs back.")] public float jolt;
            public BobSettings(float v, float s, float r, float irr, float j) { vertical = v; sway = s; roll = r; irregularity = irr; jolt = j; }
        }

        [Header("Camera bob (synced to NoiseEmitter footsteps)")]
        public bool cameraBob = true;
        public BobSettings creepBob = new BobSettings(0.012f, 0.008f, 0f, 0f, 0f);
        public BobSettings walkBob = new BobSettings(0.035f, 0.02f, 0.3f, 0.05f, 0.004f);
        [Tooltip("Frantic.")]
        public BobSettings sprintBob = new BobSettings(0.085f, 0.05f, 1.4f, 0.25f, 0.02f);
        [Tooltip("Hysterical: used during a stalker chase (on top of the movement bob).")]
        public BobSettings chaseBob = new BobSettings(0.15f, 0.09f, 3f, 0.5f, 0.045f);
        [Tooltip("Scales the whole chase tier (0 = chase feels like a normal sprint).")]
        [Range(0f, 2f)] public float chaseBobMultiplier = 1f;
        [Tooltip("Chance per step during a chase of a stumble (big jolt + roll kick).")]
        [Range(0f, 1f)] public float chaseStumbleChance = 0.15f;
        [Tooltip("Small random look jitter during a chase (degrees). Camera only, your aim isn't changed.")]
        public float chaseLookJitter = 0.7f;
        [Tooltip("Seconds to ramp into / out of the chase bob.")]
        public float chaseRampIn = 0.8f, chaseRampOut = 2.5f;
        [Tooltip("Optional looping heavy-breathing sound, faded in during a chase.")]
        public AudioClip chaseBreathing;
        [Tooltip("Optional: called every frame with the chase intensity 0-1 (hook for breathing, heartbeat, etc).")]
        public UnityEngine.Events.UnityEvent<float> onChaseIntensity;

        /// Current chase intensity 0..1 (ramps in/out).
        public float ChaseIntensity { get; private set; }

        [Header("Look")]
        [Tooltip("Degrees per mouse pixel.")]
        public float mouseSensitivity = 0.08f;
        [Tooltip("Degrees per second at full right-stick.")]
        public float gamepadLookSpeed = 140f;
        [Tooltip("Max look up/down angle.")]
        [Range(30f, 89f)] public float maxPitch = 85f;

        [Header("Camera")]
        [Tooltip("Eye height above the player's feet when standing (an adult is about 1.65-1.75 m).")]
        public float standHeight = 1.7f;
        [Tooltip("Eye height while creeping.")]
        public float creepHeight = 1.3f;
        [Tooltip("Vertical field of view in degrees. Wide values make the world feel huge and the player tiny; 60-65 feels natural.")]
        [Range(40f, 90f)] public float fieldOfView = 62f;

        public MoveMode Mode { get; private set; }
        public float CurrentSpeed { get; private set; }
        public Vector3 Velocity { get; private set; }

        CharacterController cc;
        Stamina stamina;
        Smoking smoking;
        float pitch;
        float verticalVel;
        float camHeight;

        void Awake()
        {
            cc = GetComponent<CharacterController>();
            // The scenes have the default Min Move Distance (1 mm): any Move() shorter than that is dropped entirely.
            // Uncapped (1500+ FPS) one frame of smoking (1.6 m/s) or creeping (1.4 m/s) is under 1 mm, so you stood still.
            if (cc != null) cc.minMoveDistance = 0f;
            stamina = GetComponent<Stamina>();
            smoking = GetComponent<Smoking>();
            if (GetComponent<CrimsonStag.Drinker>() == null) gameObject.AddComponent<CrimsonStag.Drinker>();   // the Energy drink key
            AudioPrewarm.Load(chaseBreathing);   // first chase shouldn't stall on loading the breath loop
            camHeight = standHeight;
            Instance = this;
            if (cameraPivot == null)
            {
                var cam = GetComponentInChildren<Camera>();
                if (cam != null) cameraPivot = cam.transform;
            }
            ApplyFov();
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        void OnValidate() => ApplyFov();

        void ApplyFov()
        {
            var cam = cameraPivot != null ? cameraPivot.GetComponent<Camera>() : GetComponentInChildren<Camera>();
            if (cam != null) cam.fieldOfView = fieldOfView;
        }

        void OnEnable() => LockCursor(true);

        // alt-tab: the first mouse deltas after focus returns can be huge (cursor warp) -> ignore a few frames
        int ignoreLookFrames;
        bool wasLockedBeforeFocusLoss;
        void OnApplicationFocus(bool focus)
        {
            if (!focus) { wasLockedBeforeFocusLoss = Cursor.lockState == CursorLockMode.Locked; return; }
            ignoreLookFrames = 3;
            if (wasLockedBeforeFocusLoss && !DevConsole.BlocksInput && !PauseMenu.Paused) LockCursor(true);
        }
        void OnApplicationPause(bool paused) { if (!paused) ignoreLookFrames = 3; }

        public static void LockCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        void Update()
        {
            if (PauseMenu.Paused) return;            // the pause menu owns mouse and keyboard
            bool console = DevConsole.BlocksInput;   // typing in the dev console: no movement / look
            var kb = console ? null : Keyboard.current;
            var mouse = console ? null : Mouse.current;
            var pad = console ? null : Gamepad.current;

            if (mouse != null && mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked) LockCursor(true);

            // Look
            Vector2 look = Vector2.zero;
            bool lookOk = Application.isFocused && ignoreLookFrames <= 0;
            if (ignoreLookFrames > 0) ignoreLookFrames--;
            if (lookOk && mouse != null && Cursor.lockState == CursorLockMode.Locked)
                look += Vector2.ClampMagnitude(mouse.delta.ReadValue(), 200f) * mouseSensitivity * GameSettings.Sensitivity;   // no single-frame jumps
            if (pad != null) look += pad.rightStick.ReadValue() * gamepadLookSpeed * Time.deltaTime;
            if (forcedRun)
            {
                forcedDrift = Mathf.Lerp(forcedDrift, Mathf.PerlinNoise(Time.time * 0.7f, 3.1f) * 2f - 1f, Time.deltaTime * 2f);
                // blind, but the body still dodges walls: turn toward the side with more room when something is ahead
                float steer = 0f;
                Vector3 eye = transform.position + Vector3.up * 0.9f;
                if (forcedPath != null && forcedPath.Length >= 2)
                {
                    if (forcedCorner >= forcedPath.Length) forcedCorner = 1;
                    Vector3 to = forcedPath[forcedCorner] - transform.position; to.y = 0f;
                    if (to.magnitude < 1.5f && forcedCorner < forcedPath.Length - 1) forcedCorner++;
                    float ang = Vector3.SignedAngle(transform.forward, to, Vector3.up);
                    steer = Mathf.Clamp(ang * 6f, -300f, 300f);
                    forcedDrift *= 0.3f;   // a little sway on top of the path
                }
                else forcedCorner = 1;
                if (Physics.SphereCast(eye, 0.3f, transform.forward, out _, 4f, ~0, QueryTriggerInteraction.Ignore))
                {
                    float Room(float ang) => Physics.Raycast(eye, Quaternion.Euler(0f, ang, 0f) * transform.forward, out var h, 12f, ~0, QueryTriggerInteraction.Ignore) ? h.distance : 12f;
                    steer = (Room(60f) + Room(35f) >= Room(-60f) + Room(-35f) ? 1f : -1f) * 260f;
                }
                look = new Vector2((forcedDrift * 140f + steer) * Time.deltaTime, (Mathf.PerlinNoise(Time.time * 1.3f, 8.7f) - 0.5f) * 40f * Time.deltaTime);
            }
            transform.Rotate(0f, look.x, 0f);
            pitch = Mathf.Clamp(pitch - look.y, -maxPitch, maxPitch);

            // Move input
            Vector2 move = Vector2.zero;
            if (kb != null)
            {
                if (Controls.Held(Controls.Act.Forward)) move.y += 1;
                if (Controls.Held(Controls.Act.Back)) move.y -= 1;
                if (Controls.Held(Controls.Act.Right)) move.x += 1;
                if (Controls.Held(Controls.Act.Left)) move.x -= 1;
            }
            if (pad != null) move += pad.leftStick.ReadValue();
            move = Vector2.ClampMagnitude(move, 1f);

            bool wantSprint = (kb != null && Controls.Held(Controls.Act.Sprint)) || (pad != null && pad.leftStickButton.isPressed);
            bool wantCreep = (kb != null && Controls.Held(Controls.Act.Sneak)) || (pad != null && pad.buttonEast.isPressed);
            if (forcedRun) { move = new Vector2(Mathf.Sin(Time.time * 1.7f) * 0.25f, 1f); wantSprint = true; wantCreep = false; }
            bool isSmoking = slowWhileSmoking && smoking != null && smoking.IsSmoking;
            bool moving = move.sqrMagnitude > 0.01f;

            float speed;
            if (!moving) { Mode = MoveMode.Idle; speed = 0f; }
            else if (wantCreep) { Mode = MoveMode.Creep; speed = creepSpeed; }
            else if (wantSprint && !isSmoking && move.y > 0.1f && (forcedRun || stamina == null || stamina.CanSprint)) { Mode = MoveMode.Sprint; speed = sprintSpeed; }
            else { Mode = MoveMode.Walk; speed = walkSpeed; }
            if (isSmoking) speed = Mathf.Min(speed, smokingSpeed);

            Vector3 dir = transform.right * move.x + transform.forward * move.y;
            Vector3 horizontal = dir * speed;

            // a long frame (alt-tab, loading hitch) must not fling you through the ground: clamp the step
            float mdt = Mathf.Min(Time.deltaTime, 0.05f);
            if (cc.isGrounded && verticalVel < 0f) verticalVel = -2f;
            verticalVel = Mathf.Max(verticalVel + Physics.gravity.y * mdt, -20f);

            cc.Move((horizontal + Vector3.up * verticalVel) * mdt);
            Velocity = cc.velocity;
            CurrentSpeed = new Vector3(Velocity.x, 0f, Velocity.z).magnitude;

            // Camera
            float targetHeight = Mode == MoveMode.Creep || wantCreep ? creepHeight : standHeight;
            camHeight = Mathf.MoveTowards(camHeight, targetHeight, camRise * Time.deltaTime);
            if (Mathf.Approximately(camHeight, targetHeight)) camRise = 3f;
            UpdateBob(out Vector3 bobPos, out Vector3 bobRot);
            if (cameraPivot != null)
            {
                cameraPivot.localPosition = new Vector3(bobPos.x, camHeight + bobPos.y, 0f);
                cameraPivot.localRotation = Quaternion.Euler(pitch + bobRot.x, bobRot.y, bobRot.z);
            }
        }

        // ---------------------------------------------------------------- camera bob
        NoiseEmitter steps;
        float bobWeight, ownDistance, stepScale = 1f, joltVel, joltPos, rollKick;
        int lastStep = -1;
        BobSettings bobNow;
        AudioSource breathSource;

        void UpdateBob(out Vector3 pos, out Vector3 rot)
        {
            pos = Vector3.zero; rot = Vector3.zero;
            float dt = Time.deltaTime;

            // chase intensity
            var st = StalkerAI.Instance;
            bool chased = st != null && st.State == StalkerState.Chase;
            ChaseIntensity = Mathf.MoveTowards(ChaseIntensity, chased ? 1f : 0f, dt / Mathf.Max(chased ? chaseRampIn : chaseRampOut, 0.01f));
            onChaseIntensity?.Invoke(ChaseIntensity);
            UpdateBreathing();
            if (!cameraBob) return;
            float chase = ChaseIntensity * chaseBobMultiplier;

            // step phase from the footstep emitter so sounds land on the down-beat
            if (steps == null) steps = GetComponent<NoiseEmitter>();
            int stepIndex; float s;
            if (steps != null) { stepIndex = steps.StepCount; s = steps.StepProgress; }
            else
            {
                ownDistance += CurrentSpeed * dt;
                float stride = Mode == MoveMode.Sprint ? 1.3f : Mode == MoveMode.Creep ? 0.55f : 0.8f;
                stepIndex = Mathf.FloorToInt(ownDistance / stride); s = ownDistance / stride - stepIndex;
            }

            // target settings for the current mode, blended smoothly
            BobSettings target = Mode == MoveMode.Sprint ? sprintBob : Mode == MoveMode.Creep ? creepBob : walkBob;
            float k = 1f - Mathf.Exp(-6f * dt);
            bobNow.vertical = Mathf.Lerp(bobNow.vertical, target.vertical + chaseBob.vertical * chase, k);
            bobNow.sway = Mathf.Lerp(bobNow.sway, target.sway + chaseBob.sway * chase, k);
            bobNow.roll = Mathf.Lerp(bobNow.roll, target.roll + chaseBob.roll * chase, k);
            bobNow.irregularity = Mathf.Lerp(bobNow.irregularity, Mathf.Clamp01(target.irregularity + chaseBob.irregularity * chase), k);
            bobNow.jolt = Mathf.Lerp(bobNow.jolt, target.jolt + chaseBob.jolt * chase, k);
            bobWeight = Mathf.MoveTowards(bobWeight, Mode == MoveMode.Idle ? 0f : 1f, dt * (Mode == MoveMode.Idle ? 3f : 5f));

            // new footfall: new random scale, jolt, maybe a stumble
            if (stepIndex != lastStep)
            {
                if (lastStep >= 0 && Mode != MoveMode.Idle)
                {
                    stepScale = 1f + Random.Range(-1f, 1f) * bobNow.irregularity;
                    joltVel -= bobNow.jolt * 18f;
                    if (chase > 0.01f && Random.value < chaseStumbleChance * Mathf.Clamp01(chase))
                    {
                        joltVel -= bobNow.jolt * 30f;
                        rollKick += Random.Range(-1f, 1f) * chaseBob.roll * 1.5f;
                    }
                }
                lastStep = stepIndex;
            }
            // spring for the jolt / roll kick
            joltVel += (-joltPos * 220f - joltVel * 18f) * dt;
            joltPos += joltVel * dt;
            rollKick = Mathf.Lerp(rollKick, 0f, 1f - Mathf.Exp(-5f * dt));

            float two = (stepIndex % 2 + s) * 0.5f;   // 0..1 over two steps (left + right foot)
            float w = bobWeight * stepScale;
            pos.y = -bobNow.vertical * w * (Mathf.Cos(s * Mathf.PI * 2f) + 1f) * 0.5f + joltPos;
            pos.x = bobNow.sway * w * Mathf.Sin(two * Mathf.PI * 2f);
            rot.z = bobNow.roll * w * Mathf.Sin(two * Mathf.PI * 2f) + rollKick;

            // hysterical look jitter (camera only)
            if (chase > 0.01f && chaseLookJitter > 0f)
            {
                float tt = Time.time * 7f;
                rot.x += (Mathf.PerlinNoise(tt, 0.3f) - 0.5f) * 2f * chaseLookJitter * chase;
                rot.y += (Mathf.PerlinNoise(0.7f, tt) - 0.5f) * 2f * chaseLookJitter * chase;
            }
        }

        void UpdateBreathing()
        {
            if (chaseBreathing == null) return;
            if (breathSource == null)
            {
                breathSource = gameObject.AddComponent<AudioSource>();
                breathSource.clip = chaseBreathing; breathSource.loop = true; breathSource.playOnAwake = false; breathSource.spatialBlend = 0f;
            }
            breathSource.volume = ChaseIntensity;
            if (ChaseIntensity > 0.01f && !breathSource.isPlaying) breathSource.Play();
            else if (ChaseIntensity <= 0.01f && breathSource.isPlaying) breathSource.Stop();
        }

        /// Blackout: you run on your own (forward at sprint speed, drifting), no input.
        [System.NonSerialized] public bool forcedRun;
        /// Blackout run: follow these NavMesh corners (null = wall-dodging only).
        public Vector3[] forcedPath { get => forcedPathPts; set { forcedPathPts = value; forcedCorner = 1; } }
        Vector3[] forcedPathPts;
        int forcedCorner = 1;
        float forcedDrift, camRise = 3f;

        /// Start the camera low (slumped) and let it rise back to standing height over `seconds`.
        public void Slump(float height, float seconds)
        {
            camHeight = height;
            camRise = Mathf.Max(0.1f, (standHeight - height) / Mathf.Max(seconds, 0.1f));
            pitch = 25f;
        }

        public void Teleport(Vector3 position, Quaternion rotation)
        {
            cc.enabled = false;
            var safe = SafeSpot(position);   // never half inside a wall
            float moved = Vector2.Distance(new Vector2(safe.x, safe.z), new Vector2(position.x, position.z));
            if (moved > 0.05f) Debug.Log($"[Player] placement moved {moved:0.00} m to clear walls/props (wanted {position})");
            position = safe;
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, rotation.eulerAngles.y, 0f));
            pitch = 0f;
            verticalVel = 0f;
            cc.enabled = true;
        }

        static readonly Collider[] overlapBuf = new Collider[16];
        /// Nearest spot to `want` that is on the NavMesh (or the ground) with nothing solid within the player's radius + 0.3 m
        /// (walls, posts, props). Used for every placement: game start, blackout wake-up, being caught, console, tests.
        public Vector3 SafeSpot(Vector3 want)
        {
            float r = (cc != null ? cc.radius : 0.35f) + 0.3f, h = cc != null ? cc.height : 1.8f;
            float lift = want.y - (NavMesh.SamplePosition(want, out var w0, 3f, NavMesh.AllAreas) ? w0.position.y : want.y);
            lift = Mathf.Clamp(lift, 0.05f, 0.5f);
            Vector3 first = want; bool haveFirst = false;
            foreach (float ring in new[] { 0f, 0.4f, 0.8f, 1.2f, 1.8f, 2.5f, 3.5f, 5f })
            {
                int n = ring <= 0f ? 1 : 16;
                for (int k = 0; k < n; k++)
                {
                    Vector3 q = want + Quaternion.Euler(0f, k * 360f / n, 0f) * Vector3.forward * ring;
                    Vector3 p;
                    if (NavMesh.SamplePosition(q, out var hit, 1.5f, NavMesh.AllAreas)) p = hit.position;
                    else if (Physics.Raycast(q + Vector3.up * 2f, Vector3.down, out var gh, 5f, ~0, QueryTriggerInteraction.Ignore)) p = gh.point;
                    else continue;
                    if (!haveFirst) { first = p + Vector3.up * lift; haveFirst = true; }
                    if (Clear(p, r, h)) return p + Vector3.up * lift;
                }
            }
            return haveFirst ? first : want;
        }

        bool Clear(Vector3 feet, float r, float h)
        {
            Vector3 a = feet + Vector3.up * (r + 0.2f), b = feet + Vector3.up * Mathf.Max(r + 0.2f, h - r);
            int n = Physics.OverlapCapsuleNonAlloc(a, b, r, overlapBuf, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var col = overlapBuf[i];
                if (col == null || col.GetComponentInParent<PlayerController>() != null || col.GetComponentInParent<StalkerAI>() != null) continue;
                return false;
            }
            return true;
        }
    }
}

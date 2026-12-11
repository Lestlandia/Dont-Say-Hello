using UnityEngine;

namespace DontSayHello
{
    /// The stalker's look: a pitch-black, featureless "shadow person" billboard that always turns to face
    /// the camera around the Y axis. Plays idle / walk / run frames based on how fast this object moves.
    /// Unlit (lamps never brighten him), flickering edges, and only partially faded by fog.
    /// Put it on an empty GameObject at his feet. No AI yet: move the object yourself (or with a script) to see walk/run.
    [DisallowMultipleComponent]
    public class StalkerBillboard : MonoBehaviour
    {
        [Header("Size")]
        [Tooltip("Height in metres (the sprite keeps a 1:2 width-to-height ratio).")]
        public float height = 1.95f;

        [Header("Shadow look")]
        [Tooltip("How much the outline crawls/flickers. 0 = clean hard edge.")]
        [Range(0f, 1f)] public float edgeNoise = 0.6f;
        [Tooltip("How often the edge noise changes per second.")]
        public float edgeFlickerFps = 12f;
        [Tooltip("How much fog fades him. 0 = always pitch black, 1 = fades like everything else. ~0.55 = a dark shape emerging from the fog.")]
        [Range(0f, 1f)] public float fogInfluence = 0.55f;
        [Tooltip("Silhouette colour (keep it black for a shadow person).")]
        public Color color = Color.black;

        [Header("Animation")]
        [Tooltip("Below this speed (m/s) he plays idle.")]
        public float walkThreshold = 0.15f;
        [Tooltip("Above this speed (m/s) he plays run.")]
        public float runThreshold = 3f;
        public float idleFps = 1.5f;
        public float walkFps = 6f;
        public float runFps = 10f;

        [Header("Frames (empty = generated placeholders)")]
        [Tooltip("Silhouette textures: only the alpha channel is used.")]
        public Texture2D[] idleFrames;
        public Texture2D[] walkFrames;
        public Texture2D[] runFrames;

        [Tooltip("Optional. Empty = Resources/PS1ShadowPerson.shader.")]
        public Shader shader;

        public float Speed { get; private set; }
        public bool Visible { get; private set; } = true;
        public StalkerSprites.Pose CurrentPose { get; private set; }
        /// The silhouette frame on screen right now (readable; alpha = body). Used for the pixel-accurate 'seen' test.
        public Texture2D CurrentFrame { get; private set; }
        public Transform SpriteQuad => quad;

        Transform quad;
        Material mat;
        Vector3 lastPos;
        float animTime;
        static Mesh quadMesh;

        static readonly int ID_MainTex = Shader.PropertyToID("_MainTex");

        void Start()
        {
            if (idleFrames == null || idleFrames.Length == 0) idleFrames = StalkerSprites.MakeSet(StalkerSprites.Pose.Idle);
            if (walkFrames == null || walkFrames.Length == 0) walkFrames = StalkerSprites.MakeSet(StalkerSprites.Pose.Walk);
            if (runFrames == null || runFrames.Length == 0) runFrames = StalkerSprites.MakeSet(StalkerSprites.Pose.Run);

            var go = new GameObject("Shadow Sprite");
            go.transform.SetParent(transform, false);
            quad = go.transform;
            go.AddComponent<MeshFilter>().sharedMesh = GetQuad();
            var r = go.AddComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            var sh = shader != null ? shader : Resources.Load<Shader>("PS1ShadowPerson");
            if (sh == null) { Debug.LogError("StalkerBillboard: PS1ShadowPerson shader not found."); enabled = false; return; }
            mat = new Material(sh) { name = "Shadow Person (runtime)" };
            r.sharedMaterial = mat;
            lastPos = transform.position;
            ApplyLook();
            quad.gameObject.SetActive(Visible);
        }

        void OnDestroy() { if (mat != null) Destroy(mat); }

        /// Show / hide him (StalkerAI hides him while dormant).
        public void SetVisible(bool visible)
        {
            Visible = visible;
            if (quad != null) quad.gameObject.SetActive(visible);
        }

        /// 0 = solid, 1 = gone. Dithered pixel dissolve used when he gives up.
        public void SetDissolve(float amount) { if (mat != null) mat.SetFloat("_Dissolve", amount); }

        /// Call after teleporting so the jump doesn't count as movement (no run frames from a teleport).
        public void ResetMotion() { lastPos = transform.position; Speed = 0f; }

        void OnValidate() { if (mat != null) ApplyLook(); }

        void ApplyLook()
        {
            quad.localScale = new Vector3(height * 0.5f, height, 1f);
            mat.SetColor("_Color", color);
            mat.SetFloat("_EdgeNoise", edgeNoise);
            mat.SetFloat("_FlickerFps", edgeFlickerFps);
            mat.SetFloat("_FogInfluence", fogInfluence);
            mat.SetVector("_TexSize", new Vector4(StalkerSprites.W, StalkerSprites.H, 0, 0));
        }

        void LateUpdate()
        {
            if (mat == null) return;

            // Speed from movement (smoothed)
            Vector3 delta = transform.position - lastPos; delta.y = 0f;
            lastPos = transform.position;
            float inst = Time.deltaTime > 0f ? delta.magnitude / Time.deltaTime : 0f;
            Speed = Mathf.Lerp(Speed, inst, 1f - Mathf.Exp(-10f * Time.deltaTime));

            // a scripted frame (the death stab) overrides the walk cycle
            if (Override != null) { mat.SetTexture(ID_MainTex, Override); CurrentFrame = Override; FaceCamera(); return; }

            // Pick frame set
            var pose = Speed < walkThreshold ? StalkerSprites.Pose.Idle : Speed < runThreshold ? StalkerSprites.Pose.Walk : StalkerSprites.Pose.Run;
            if (pose != CurrentPose) { CurrentPose = pose; animTime = 0f; }
            animTime += Time.deltaTime;
            Texture2D[] set; float fps;
            switch (pose)
            {
                case StalkerSprites.Pose.Walk: set = walkFrames; fps = walkFps; break;
                case StalkerSprites.Pose.Run: set = runFrames; fps = runFps; break;
                default: set = idleFrames; fps = idleFps; break;
            }
            if (set.Length > 0) { CurrentFrame = set[(int)(animTime * fps) % set.Length]; mat.SetTexture(ID_MainTex, CurrentFrame); }

            FaceCamera();
        }

        /// Show this frame instead of idle/walk/run (null = back to normal).
        public Texture2D Override;

        void FaceCamera()
        {
            // Y-axis billboard: always show the camera the same (back) view
            var cam = Camera.main;
            if (cam != null)
            {
                Vector3 toCam = cam.transform.position - quad.position; toCam.y = 0f;
                if (toCam.sqrMagnitude > 1e-4f) quad.rotation = Quaternion.LookRotation(-toCam.normalized, Vector3.up);
            }
        }

        /// 1x1 quad with its pivot at the bottom centre, facing -Z (towards a camera looking along +Z).
        static Mesh GetQuad()
        {
            if (quadMesh != null) return quadMesh;
            quadMesh = new Mesh { name = "StalkerQuad" };
            quadMesh.vertices = new[] { new Vector3(-0.5f, 0, 0), new Vector3(0.5f, 0, 0), new Vector3(-0.5f, 1, 0), new Vector3(0.5f, 1, 0) };
            quadMesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            quadMesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            quadMesh.RecalculateNormals();
            quadMesh.RecalculateBounds();
            return quadMesh;
        }

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(0f, 0f, 0f, 0.6f);
            Gizmos.DrawWireCube(transform.position + Vector3.up * height * 0.5f, new Vector3(height * 0.5f, height, 0.1f));
        }
    }
}

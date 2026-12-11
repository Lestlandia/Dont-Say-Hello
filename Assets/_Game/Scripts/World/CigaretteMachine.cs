using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// Wall-mounted cigarette vending machine (Viennese Zigarettenautomat). [E] buys a full pack.
    /// Using it takes a moment and is loud (noise the stalker can hear). Empty machines go dark.
    /// Put this on an empty GameObject on a wall (pivot on the wall surface at street level, blue Z arrow out of the wall):
    /// if it has no children, the placeholder model is built in code when the game starts. Generated cities place 1-2.
    public class CigaretteMachine : MonoBehaviour, IInteractable
    {
        [Tooltip("Cigarettes per pack.")]
        public int packSize = 20;
        [Tooltip("Packs left. 0 = empty (dark).")]
        public int stock = 1;
        [Tooltip("Seconds the machine takes (whirr, clunk).")]
        public float useTime = 1.5f;
        [Tooltip("How loud for the stalker (walking is 4, sprinting 10).")]
        public float noiseLoudness = 7f;
        [Range(0f, 1f)] public float volume = 0.8f;
        [Tooltip("Lit panel / light. Turned off when empty.")]
        public Renderer panel;
        public Light glow;

        public static readonly List<CigaretteMachine> All = new List<CigaretteMachine>();
        /// Has the player seen it (for the optional phone map icon).
        public bool Seen { get; private set; }
        public bool Empty => stock <= 0;
        /// Still sells a pack and is in the scene (what the phone's CIGARETTES route looks for).
        public bool Usable => !Empty && enabled && gameObject.activeInHierarchy;
        /// Where you stand to use it: on the street, a little out from the wall (the phone routes here).
        public Vector3 Front => transform.position + transform.forward * 0.9f;
        /// Fired after a pack came out (the phone then switches back to the office).
        public static event System.Action<CigaretteMachine> Bought;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Bought = null; }

        bool busy;
        AudioSource src;
        static AudioClip clip;

        public string Prompt => busy ? "..." : Empty ? "Empty" : $"{Controls.Tag(Controls.Act.Interact)} Buy cigarettes (+{packSize})";

        void OnEnable() { All.Add(this); }
        void OnDisable() { All.Remove(this); }

        void Awake()
        {
            if (transform.childCount == 0) BuildModel();
            src = gameObject.AddComponent<AudioSource>();
            src.playOnAwake = false; src.spatialBlend = 1f; src.minDistance = 2f; src.maxDistance = 30f;
            if (clip == null) clip = MakeClip();
            SetLit(!Empty);
        }

        void Update()
        {
            if (Seen) return;
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 d = transform.position - cam.transform.position;
            if (d.sqrMagnitude > 25f * 25f) return;
            var vp = cam.WorldToViewportPoint(transform.position);
            if (vp.z > 0f && vp.x > 0f && vp.x < 1f && vp.y > 0f && vp.y < 1f &&
                !Physics.Linecast(cam.transform.position, transform.position + transform.forward * 0.3f, ~0, QueryTriggerInteraction.Ignore))
                Seen = true;
        }

        public void Interact(GameObject player)
        {
            if (busy) return;
            if (Empty) { HUD.ShowMessage("It's empty.", 1.5f); return; }
            var s = player.GetComponent<Smoking>();
            if (s == null) return;
            StartCoroutine(Use(s));
        }

        IEnumerator Use(Smoking s)
        {
            busy = true;
            src.PlayOneShot(clip, volume);
            NoiseEmitter.Emit(transform.position, noiseLoudness);
            yield return new WaitForSeconds(useTime);
            stock--;
            s.AddCigarettes(packSize);
            HUD.ShowMessage($"+{packSize} cigarettes", 1.8f);
            SetLit(!Empty);
            busy = false;
            Bought?.Invoke(this);
        }

        void SetLit(bool on)
        {
            if (panel != null)
            {
                var mpb = new MaterialPropertyBlock();
                panel.GetPropertyBlock(mpb);
                mpb.SetColor("_EmissionColor", on ? new Color(0.55f, 0.55f, 0.5f) : Color.black);
                mpb.SetColor("_BaseColor", on ? new Color(0.8f, 0.8f, 0.75f) : new Color(0.08f, 0.08f, 0.08f));
                panel.SetPropertyBlock(mpb);
            }
            if (glow != null) glow.enabled = on;
        }

        /// Motor whirr with two mechanical clunks (placeholder).
        static AudioClip MakeClip()
        {
            const int rate = 22050; float len = 1.4f; int n = (int)(rate * len);
            var data = new float[n];
            var rnd = new System.Random(7);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float motor = (t > 0.15f && t < 1.0f) ? 0.18f * Mathf.Sign(Mathf.Sin(t * 2f * Mathf.PI * (95f + 8f * Mathf.Sin(t * 13f)))) * (0.6f + 0.4f * Mathf.Sin(t * 40f)) : 0f;
                float noise = (float)(rnd.NextDouble() * 2 - 1);
                float clunk = 0f;
                foreach (float at in new[] { 0.05f, 1.05f, 1.18f })
                {
                    float dt = t - at;
                    if (dt >= 0f && dt < 0.12f) clunk += Mathf.Exp(-dt * 45f) * (0.7f * Mathf.Sin(dt * 2f * Mathf.PI * 70f) + 0.5f * noise);
                }
                data[i] = Mathf.Clamp(motor * 0.6f + clunk + noise * 0.02f * (motor != 0f ? 1f : 0f), -1f, 1f);
            }
            var c = AudioClip.Create("Cigarette machine (placeholder)", n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }

        // ------------------------------------------------------------------ placeholder model

        void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 1f, 1f, 0.8f);
            Gizmos.DrawWireCube(new Vector3(0f, 1.27f, 0.11f), new Vector3(0.5f, 0.85f, 0.22f));
            Gizmos.DrawLine(new Vector3(0f, 1.27f, 0.22f), new Vector3(0f, 1.27f, 0.7f));
        }

        /// New machine at a wall point (street level), forward = out of the wall. The model is built when the game starts.
        public static CigaretteMachine Create(Vector3 wallPoint, Quaternion rotation, Transform parent = null)
        {
            var go = new GameObject("Cigarette Machine");
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(wallPoint, rotation);
            return go.AddComponent<CigaretteMachine>();
        }

        void BuildModel()
        {
            var shader = Shader.Find("DontSayHello/PS1 Lit");
            Material M(Color c, Color e)
            {
                var m = new Material(shader);
                m.SetColor("_BaseColor", c);
                m.SetColor("_EmissionColor", e);
                return m;
            }
            var body = M(new Color(0.32f, 0.32f, 0.3f), new Color(0.02f, 0.02f, 0.02f));
            var dark = M(new Color(0.05f, 0.05f, 0.05f), Color.black);
            var metal = M(new Color(0.55f, 0.55f, 0.52f), new Color(0.03f, 0.03f, 0.03f));
            var lit = M(new Color(0.8f, 0.8f, 0.75f), new Color(0.55f, 0.55f, 0.5f));

            var root = gameObject;

            GameObject Part(string name, Vector3 pos, Vector3 size, Material m, bool col = false)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = name;
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = pos;
                go.transform.localScale = size;
                go.GetComponent<MeshRenderer>().sharedMaterial = m;
                go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (!col) Object.Destroy(go.GetComponent<Collider>());
                return go;
            }
            // slim box on the wall, ~0.85-1.7 m
            Part("Body", new Vector3(0f, 1.27f, 0.11f), new Vector3(0.5f, 0.85f, 0.22f), body, true);
            Part("Top", new Vector3(0f, 1.71f, 0.12f), new Vector3(0.54f, 0.04f, 0.25f), metal);
            var panelGO = Part("Panel (lit)", new Vector3(0f, 1.45f, 0.222f), new Vector3(0.4f, 0.32f, 0.01f), lit);
            for (int i = 0; i < 4; i++)
                Part($"Slot window {i}", new Vector3(-0.15f + i * 0.1f, 1.45f, 0.226f), new Vector3(0.07f, 0.22f, 0.006f), dark);
            for (int i = 0; i < 4; i++)
                Part($"Button {i}", new Vector3(-0.15f + i * 0.1f, 1.24f, 0.228f), new Vector3(0.05f, 0.03f, 0.02f), metal);
            Part("Coin slot", new Vector3(0.17f, 1.1f, 0.226f), new Vector3(0.02f, 0.06f, 0.01f), dark);
            Part("Tray", new Vector3(0f, 0.93f, 0.2f), new Vector3(0.3f, 0.07f, 0.06f), dark);

            var lightGO = new GameObject("Glow");
            lightGO.transform.SetParent(root.transform, false);
            lightGO.transform.localPosition = new Vector3(0f, 1.45f, 0.55f);
            var l = lightGO.AddComponent<Light>();
            l.type = LightType.Point; l.range = 2.6f; l.intensity = 0.7f; l.color = new Color(0.9f, 0.9f, 0.85f); l.shadows = LightShadows.None;

            var labelGO = new GameObject("Label");
            labelGO.SetActive(false); // WorldLabel builds its text in OnEnable
            labelGO.transform.SetParent(root.transform, false);
            labelGO.transform.localPosition = new Vector3(0f, 1.64f, 0.226f);
            labelGO.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            var wl = labelGO.AddComponent<WorldLabel>();
            wl.text = "CIGARETTES";
            wl.lineHeight = 0.045f;
            wl.color = new Color(0.9f, 0.9f, 0.85f);
            labelGO.SetActive(true);

            panel = panelGO.GetComponent<Renderer>();
            glow = l;
        }
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// A crumpled, unbranded cigarette pack lying on the ground with 1-2 cigarettes left. [E] Pick up.
    /// Mesh, material and crinkle sound are made in code.
    public class LoosePack : MonoBehaviour, IInteractable
    {
        public int count = 1;
        public static readonly List<LoosePack> All = new List<LoosePack>();

        public string Prompt => $"{Controls.Tag(Controls.Act.Interact)} Pick up";

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        // A faint glint every few seconds (the foil catching light), so a pack can be spotted on dark asphalt.
        // Stays grey: only the emission brightness changes.
        MeshRenderer rend; MaterialPropertyBlock mpb; float nextGlint, glintT = -1f;
        static readonly int ID_Emission = Shader.PropertyToID("_EmissionColor");

        void Start()
        {
            rend = GetComponent<MeshRenderer>(); mpb = new MaterialPropertyBlock();
            nextGlint = Time.time + Random.Range(0.5f, 4f);
        }

        void Update()
        {
            if (rend == null) return;
            if (glintT < 0f && Time.time >= nextGlint) glintT = 0f;
            float e = Base;
            if (glintT >= 0f)
            {
                glintT += Time.deltaTime;
                float k = glintT / 0.35f;
                e += 0.75f * Mathf.Sin(Mathf.Clamp01(k) * Mathf.PI);
                if (k >= 1f) { glintT = -1f; nextGlint = Time.time + Random.Range(3f, 6f); }
            }
            mpb.SetColor(ID_Emission, new Color(e, e, e));
            rend.SetPropertyBlock(mpb);
        }

        const float Base = 0.22f;   // always a little pale, so it reads against the asphalt even outside lamp light

        public void Interact(GameObject player)
        {
            var s = player.GetComponent<Smoking>();
            if (s == null) return;
            int room = s.maxCigarettes - s.cigarettes;
            if (room <= 0) { HUD.ShowMessage("Can't carry any more", 1.5f); return; }
            int add = Mathf.Min(count, room);
            s.AddCigarettes(add);
            GameStats.found += add;
            HUD.ShowMessage(add == 1 ? "+1 cigarette" : $"+{add} cigarettes", 1.5f);
            AudioSource.PlayClipAtPoint(Crinkle(), transform.position, 0.8f);
            Destroy(gameObject);
        }

        // ------------------------------------------------------------------ made in code

        static Mesh mesh; static Material mat; static AudioClip crinkle;

        /// onBench: pos is the bench seat, kept as it is (the ground snap below skips benches).
        public static LoosePack Create(Vector3 pos, float yaw, int count, int seed, Transform parent, bool onBench = false)
        {
            var go = new GameObject("Crumpled cigarette pack");
            go.transform.SetParent(parent, false);
            // sit on whatever is really there (sidewalk, park path, road), not on a guessed height
            if (!onBench && Physics.Raycast(pos + Vector3.up * 2f, Vector3.down, out var hit, 4f, ~0, QueryTriggerInteraction.Ignore) && hit.point.y < 0.6f) pos.y = hit.point.y + 0.005f;   // not on top of a bench or car
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, (seed % 3 == 0) ? 78f : 0f));   // some lie on their side
            go.transform.localScale = Vector3.one * 1.7f;   // a real pack is a few pixels at PS1 resolution; a bit oversized reads from 6-8 m
            go.AddComponent<MeshFilter>().sharedMesh = Mesh();
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = Mat(); r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var bc = go.AddComponent<BoxCollider>(); bc.isTrigger = false; bc.size = new Vector3(0.3f, 0.2f, 0.3f); bc.center = new Vector3(0f, 0.04f, 0f);
            var lp = go.AddComponent<LoosePack>(); lp.count = count;
            return lp;
        }

        /// A squashed box: 9 x 5.5 x 2.5 cm, corners pushed in and out, top flap torn open.
        static Mesh Mesh()
        {
            if (mesh != null) return mesh;
            var src = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var v = src.vertices; var rnd = new System.Random(11);
            for (int i = 0; i < v.Length; i++)
            {
                var p = v[i];
                p = new Vector3(p.x * 0.055f, (p.y + 0.5f) * 0.025f, p.z * 0.09f);
                // crumple: same jitter for vertices at the same corner (keeps the faces closed)
                int h = Mathf.RoundToInt(v[i].x * 2f) * 9 + Mathf.RoundToInt(v[i].y * 2f) * 3 + Mathf.RoundToInt(v[i].z * 2f);
                var jr = new System.Random(h + 100);
                p += new Vector3((float)jr.NextDouble() - 0.5f, ((float)jr.NextDouble() - 0.5f) * 0.6f, (float)jr.NextDouble() - 0.5f) * 0.018f;
                if (v[i].z > 0f && v[i].y > 0f) p.y -= 0.008f;   // squashed end
                v[i] = p;
            }
            mesh = new Mesh { name = "Crumpled pack", vertices = v, triangles = src.triangles, uv = src.uv };
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }

        static Material Mat()
        {
            if (mat != null) return mat;
            var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var rnd = new System.Random(5);
            for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++)
                {
                    float g = 0.9f + 0.1f * (float)rnd.NextDouble();
                    if (y > 9 && y < 13) g = 0.55f;            // plain grey band
                    if ((x + y * 3) % 7 == 0) g -= 0.15f;      // creases
                    tex.SetPixel(x, y, new Color(g, g, g));
                }
            tex.Apply();
            var sh = Shader.Find("DontSayHello/PS1 Lit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            mat = new Material(sh);
            mat.SetColor("_BaseColor", new Color(1f, 1f, 0.97f));
            mat.SetColor("_EmissionColor", new Color(Base, Base, Base));   // pale even in the dark; Update adds the glint
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            return mat;
        }

        /// Plastic wrapper crinkle: short bursts of filtered noise.
        static AudioClip Crinkle()
        {
            if (crinkle != null) return crinkle;
            const int rate = 22050; int n = rate * 2 / 5;
            var d = new float[n]; var rnd = new System.Random(3); float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float burst = Mathf.Pow(Mathf.Abs(Mathf.Sin(t * 55f + Mathf.Sin(t * 13f) * 3f)), 8f);
                float w = (float)rnd.NextDouble() * 2f - 1f; lp += (w - lp) * 0.55f;
                d[i] = (w - lp) * burst * 0.5f * Mathf.Clamp01((0.4f - t) / 0.15f);
            }
            crinkle = AudioClip.Create("Crinkle", n, 1, rate, false); crinkle.SetData(d, 0);
            return crinkle;
        }
    }
}

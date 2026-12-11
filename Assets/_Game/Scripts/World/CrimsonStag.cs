using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DontSayHello
{
    /// Crimson Stag, a can of energy drink standing in a stalker alley (40% of them, CityMesher.PlaceDrinks).
    /// [E] picks it up (you carry up to 2); Energy drink ([R], rebindable; gamepad right shoulder) drinks one:
    /// 20 s in which sprinting costs no stamina, nothing lowers sanity and you can't black out. A second can adds
    /// another 20 s. Greys only: the label (Sprites/CrimsonStag/crimson_stag_label.png) has no red in it.
    /// Mesh, material and the placeholder sounds (can, gulps) are made in code. Console: "drink", "drinks".
    public class CrimsonStag : MonoBehaviour, IInteractable
    {
        public const int MaxCarry = 2;
        public const float Duration = 20f;

        /// Cans in your pocket (the HUD shows them next to the cigarettes).
        public static int Carried { get; private set; }
        /// The buzz lasts until this Time.time.
        public static float ActiveUntil { get; private set; } = -1f;
        public static bool Active => Time.time < ActiveUntil;
        public static float Left => Mathf.Max(0f, ActiveUntil - Time.time);
        public static readonly List<CrimsonStag> All = new List<CrimsonStag>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { ResetRun(); All.Clear(); mesh = null; mat = null; open = null; clink = null; }

        /// A new town: empty pocket, no buzz.
        public static void ResetRun() { Carried = 0; ActiveUntil = -1f; wearOffShown = true; }

        public string Prompt => $"{Controls.Tag(Controls.Act.Interact)} Pick up Crimson Stag";

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        public void Interact(GameObject player)
        {
            if (Carried >= MaxCarry) { HUD.ShowMessage("Can't carry any more", 1.5f); return; }
            Carried++;
            HUD.ShowMessage($"+1 Crimson Stag   {Controls.Tag(Controls.Act.UseDrink)} drink", 2f);
            AudioSource.PlayClipAtPoint(Clink(), transform.position, 0.7f);
            Destroy(gameObject);
        }

        /// Drinks one can (the key or the console). free = the console: no can needed, not counted.
        public static bool Drink(bool free = false)
        {
            if (!free)
            {
                if (Carried <= 0) { HUD.ShowMessage("No Crimson Stag left.", 1.5f); return false; }
                Carried--;
                GameStats.drinks++;
            }
            ActiveUntil = Mathf.Max(ActiveUntil, Time.time) + Duration;
            wearOffShown = false;
            HUD.ShowMessage($"Wide awake for {Left:0} s", 2f);
            HUD.Log($"Crimson Stag drunk, {Left:0} s");
            var p = PlayerController.Instance;
            if (p != null) AudioSource.PlayClipAtPoint(OpenAndGulp(), p.transform.position + Vector3.up * 1.5f, 0.8f);
            return true;
        }

        static bool wearOffShown = true;

        /// Reads the Energy drink key; added to the player by PlayerController.
        public class Drinker : MonoBehaviour
        {
            void Update()
            {
                if (!wearOffShown && !Active) { wearOffShown = true; HUD.ShowMessage("The Crimson Stag wears off", 1.5f); }
                if (DevConsole.IsOpen || PauseMenu.Paused) return;
                if (GameSession.Instance != null && !GameSession.Instance.CanPause) return;   // dying / won / cutscene
                var kb = Keyboard.current; var pad = Gamepad.current;
                bool pressed = (kb != null && Controls.Pressed(Controls.Act.UseDrink)) || (pad != null && pad.rightShoulder.wasPressedThisFrame);
                if (pressed) Drink();
            }
        }

        public static void RegisterCommands()
        {
            DevConsole.Register("drink [n]", "Drink a Crimson Stag now (free, 20 s); with a number: carry that many cans (0-2)", a =>
            {
                if (a.Length > 0 && int.TryParse(a[0], out int n)) { Carried = Mathf.Clamp(n, 0, MaxCarry); DevConsole.Print($"Carrying {Carried} Crimson Stag"); return; }
                Drink(true);
                DevConsole.Print($"Crimson Stag: {Left:0} s of unlimited stamina and sanity");
            });
            DevConsole.Register("drinks [tp]", "List the Crimson Stag cans in the alleys; 'drinks tp' takes you to the nearest", a =>
            {
                var pl = PlayerController.Instance;
                CrimsonStag best = null; float bd = float.MaxValue;
                foreach (var cs in All) { float dd = pl != null ? (cs.transform.position - pl.transform.position).magnitude : 0f; if (dd < bd) { bd = dd; best = cs; } }
                DevConsole.Print($"{All.Count} cans left{(best != null ? $", nearest {bd:0} m away" : "")}; carrying {Carried}{(Active ? $", buzz {Left:0} s left" : "")}");
                if (a.Length > 0 && a[0] == "tp" && best != null && pl != null)
                {
                    var cc = pl.GetComponent<CharacterController>(); if (cc != null) cc.enabled = false;
                    // in front of the can, towards the alley mouth (its forward)
                    pl.transform.position = best.transform.position + best.transform.forward * 1.3f + Vector3.up * 0.3f;
                    if (cc != null) cc.enabled = true;
                }
            });
        }

        // A faint glint every few seconds (the aluminium catching light), so the can can be spotted in a dark alley.
        // Grey: only the emission brightness changes.
        MeshRenderer rend; MaterialPropertyBlock mpb; float nextGlint, glintT = -1f;
        static readonly int ID_Emission = Shader.PropertyToID("_EmissionColor");
        const float Base = 0.34f;   // pale even in the dark (0.2 left it a black shape on a black alley floor)

        void Start()
        {
            rend = GetComponent<MeshRenderer>(); mpb = new MaterialPropertyBlock();
            nextGlint = Time.time + Random.Range(0.5f, 4f);
        }

        void Update()
        {
            // a Gargantuan town has 600+ cans: between glints there is nothing to do (the material's emission is Base)
            if (rend == null) return;
            if (glintT < 0f) { if (Time.time < nextGlint) return; glintT = 0f; }
            glintT += Time.deltaTime;
            float k = glintT / 0.35f;
            float e = Base + 0.75f * Mathf.Sin(Mathf.Clamp01(k) * Mathf.PI);
            if (k >= 1f) { glintT = -1f; nextGlint = Time.time + Random.Range(2f, 4f); e = Base; }
            mpb.SetColor(ID_Emission, new Color(e, e, e));
            rend.SetPropertyBlock(mpb);
        }

        // ------------------------------------------------------------------ made in code

        static Mesh mesh; static Material mat; static AudioClip open, clink;
        const float R = 0.027f, H = 0.135f, Scale = 1.7f;   // a slim 250 ml can, oversized like the packs so it reads from a few metres

        /// pos on the alley floor; the can's forward points along `yaw`.
        public static CrimsonStag Create(Vector3 pos, float yaw, Transform parent)
        {
            var go = new GameObject("Crimson Stag (energy drink)");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = Vector3.one * Scale;
            go.AddComponent<MeshFilter>().sharedMesh = Mesh();
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = Mat(); r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var bc = go.AddComponent<BoxCollider>(); bc.size = new Vector3(0.16f, 0.17f, 0.16f); bc.center = new Vector3(0f, 0.075f, 0f);   // a little bigger than the can: easy to aim at
            return go.AddComponent<CrimsonStag>();
        }

        /// 12-sided can: label round the side (u = once round, v = bottom..top), a narrower neck ring and a flat lid.
        static Mesh Mesh()
        {
            if (mesh != null) return mesh;
            const int N = 12;
            float neckH = H - 0.008f, lidR = R * 0.82f;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            var rim = new Vector2(0.5f, 0.985f);   // a RIM-grey texel at the top of the label
            for (int i = 0; i <= N; i++)
            {
                float a = i / (float)N * Mathf.PI * 2f; var d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                v.Add(d * R); uv.Add(new Vector2(i / (float)N, 0f));
                v.Add(d * R + Vector3.up * neckH); uv.Add(new Vector2(i / (float)N, 1f));
            }
            for (int i = 0; i < N; i++) { int a = i * 2; t.AddRange(new[] { a, a + 3, a + 1, a, a + 2, a + 3 }); }   // clockwise seen from outside
            int neck = v.Count;   // the neck: separate vertices (hard edge), rim grey
            for (int i = 0; i <= N; i++)
            {
                float a = i / (float)N * Mathf.PI * 2f; var d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                v.Add(d * R + Vector3.up * neckH); uv.Add(rim);
                v.Add(d * lidR + Vector3.up * H); uv.Add(rim);
            }
            for (int i = 0; i < N; i++) { int a = neck + i * 2; t.AddRange(new[] { a, a + 3, a + 1, a, a + 2, a + 3 }); }
            int lid = v.Count; v.Add(Vector3.up * H); uv.Add(rim);
            for (int i = 0; i < N; i++) { float a = i / (float)N * Mathf.PI * 2f; v.Add(new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * lidR + Vector3.up * H); uv.Add(rim); }
            for (int i = 0; i < N; i++) t.AddRange(new[] { lid, lid + 1 + i, lid + 1 + (i + 1) % N });
            int bot = v.Count; v.Add(Vector3.zero); uv.Add(rim);
            for (int i = 0; i < N; i++) { float a = i / (float)N * Mathf.PI * 2f; v.Add(new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * R); uv.Add(rim); }
            for (int i = 0; i < N; i++) t.AddRange(new[] { bot, bot + 1 + (i + 1) % N, bot + 1 + i });
            mesh = new Mesh { name = "Crimson Stag can" };
            mesh.SetVertices(v); mesh.SetUVs(0, uv); mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }

        static Material Mat()
        {
            if (mat != null) return mat;
            var ga = GameAssets.Get();
            Texture2D tex = ga != null ? ga.crimsonStagLabel : null;
            if (tex == null)
            {
                // fallback (GameAssets not rebuilt yet): plain metal with a dark band
                tex = new Texture2D(16, 8, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < 8; y++) for (int x = 0; x < 16; x++) { float g = y >= 3 && y <= 5 ? 0.23f : 0.6f; tex.SetPixel(x, y, new Color(g, g, g)); }
                tex.Apply();
            }
            var sh = Shader.Find("DontSayHello/PS1 Lit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            mat = new Material(sh) { name = "Crimson Stag can" };
            mat.SetColor("_BaseColor", Color.white);
            mat.SetColor("_EmissionColor", new Color(Base, Base, Base));
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            return mat;
        }

        /// Placeholder: a metallic tick as the can goes in the pocket.
        static AudioClip Clink()
        {
            if (clink != null) return clink;
            const int rate = 22050; int n = rate / 4;
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float tt = i / (float)rate;
                d[i] = (Mathf.Sin(tt * 2f * Mathf.PI * 2350f) * 0.6f + Mathf.Sin(tt * 2f * Mathf.PI * 3720f) * 0.4f) * Mathf.Exp(-tt * 28f) * 0.5f;
            }
            clink = AudioClip.Create("Can clink", n, 1, rate, false); clink.SetData(d, 0);
            return clink;
        }

        /// Placeholder: the tab (click + hiss), then three gulps.
        static AudioClip OpenAndGulp()
        {
            if (open != null) return open;
            const int rate = 22050; int n = rate * 2;
            var d = new float[n]; var rnd = new System.Random(9); float lp = 0f, ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float tt = i / (float)rate, s = 0f;
                float w = (float)rnd.NextDouble() * 2f - 1f;
                if (tt < 0.012f) s += w * 0.9f;                                              // click
                if (tt < 0.45f) { lp += (w - lp) * 0.35f; s += (w - lp) * 0.45f * Mathf.Clamp01(tt / 0.02f) * Mathf.Exp(-tt * 7f); }   // hiss (high-passed noise)
                for (int g = 0; g < 3; g++)                                                  // gulps: a low pitch drop
                {
                    float g0 = 0.8f + g * 0.36f, gt = tt - g0;
                    if (gt < 0f || gt > 0.16f) continue;
                    float f = Mathf.Lerp(190f, 95f, gt / 0.16f);
                    ph += f / rate;
                    s += Mathf.Sin(ph * 2f * Mathf.PI) * Mathf.Sin(gt / 0.16f * Mathf.PI) * 0.55f;
                }
                d[i] = s * Mathf.Clamp01((2f - tt) / 0.1f);
            }
            open = AudioClip.Create("Can open and gulp", n, 1, rate, false); open.SetData(d, 0);
            return open;
        }
    }
}

using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DontSayHello
{
    /// One run in a generated town: counts the distance walked, and when the stalker gets you plays the death as a real
    /// in-world sequence (all made in code): you drop to your knees and look down at your blood spreading on the asphalt,
    /// your head jerks up to him standing over you, he stabs you again three times (his sprite's stab animation; blood spray, flash,
    /// stinger, knock-back, blood on the lens), you sag, black, GAME OVER with the stats, Back to Menu / Exit Game.
    public partial class GameSession : MonoBehaviour
    {
        public static GameSession Instance { get; private set; }
        public static bool Active => Instance != null;

        public Transform player;
        public StalkerAI stalker;
        /// Seconds into the death sequence (for tests).
        public float DeathT { get; private set; }

        enum Phase { Playing, Dying, Winning, Note, Black, Over }
        bool won;
        Phase phase;
        /// Only while you are walking around (not during the death, the win or the end screens).
        public bool CanPause => phase == Phase.Playing;
        float phaseT, fade, flash;
        Vector3 lastPos;
        Texture2D red, lens;
        Color32[] lensPx;
        float survived, distance;

        const int LensW = 320, LensH = 180;

        void Awake() { Instance = this; }
        void OnDestroy() { if (Instance == this) Instance = null; }

        void Start()
        {
            if (player != null) lastPos = player.position;
            red = new Texture2D(1, 1); red.SetPixel(0, 0, new Color(0.6f, 0f, 0f)); red.Apply();
        }

        void Update()
        {
            phaseT += Time.unscaledDeltaTime;
            flash = Mathf.Max(0f, flash - Time.unscaledDeltaTime * 3f);
            if (phase == Phase.Playing && player != null)
            {
                var p = player.position;
                var d = new Vector2(p.x - lastPos.x, p.z - lastPos.z).magnitude;
                if (d < 5f) GameStats.distance += d;   // teleports don't count
                lastPos = p;
            }
        }

        /// The stalker reached you.
        public void Die()
        {
            if (phase != Phase.Playing || Blackout.Active) return;   // never die while blacked out / coming to
            survived = GameStats.Survived; distance = GameStats.distance;
            GameStats.causeOfDeath = "Stabbed";
            phase = Phase.Dying; phaseT = 0f;
            StartCoroutine(Death());
        }

        // ------------------------------------------------------------------ the sequence

        IEnumerator Death()
        {
            var pc = player.GetComponent<PlayerController>();
            if (pc != null) pc.enabled = false;
            foreach (var b in player.GetComponentsInChildren<Behaviour>())
                if (b is Interactor || b is Smoking || b is PhoneViewmodel || b is PhoneMap || b is ViewmodelSprite || b is NoiseEmitter || b is EchoSteps) b.enabled = false;
            if (EchoSteps.Instance != null) EchoSteps.Instance.enabled = false;
            var cam = pc != null ? pc.cameraPivot : Camera.main.transform;
            var from = cam.localRotation; var fromPos = cam.localPosition;

            // the ground under you
            var fwd = Vector3.ProjectOnPlane(player.forward, Vector3.up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            float groundY = player.position.y;
            if (Physics.Raycast(player.position + Vector3.up, Vector3.down, out var hit, 3f, ~0, QueryTriggerInteraction.Ignore)) groundY = hit.point.y;

            // he stands right in front of you
            StalkerBillboard look = null;
            var stab = new Texture2D[StalkerSprites.StabFrames]; var stabBlood = new Texture2D[StalkerSprites.StabFrames];
            for (int k = 0; k < stab.Length; k++) { stab[k] = StalkerSprites.MakeStab(k, false); stabBlood[k] = StalkerSprites.MakeStab(k, true); }
            if (stalker != null)
            {
                stalker.enabled = false;
                var agent = stalker.GetComponent<UnityEngine.AI.NavMeshAgent>(); if (agent != null) agent.enabled = false;
                stalker.transform.position = new Vector3(player.position.x, groundY, player.position.z) + fwd * 1.6f;
                stalker.transform.rotation = Quaternion.LookRotation(-fwd);
                look = stalker.GetComponent<StalkerBillboard>();
                if (look != null) { look.SetVisible(true); look.SetDissolve(0f); look.ResetMotion(); look.Override = stab[0]; }
            }
            var pool = BuildPool(new Vector3(player.position.x, groundY + 0.02f, player.position.z) + fwd * 0.45f, fwd);
            var drips = Particles("Blood drips", cam.position + cam.forward * 0.25f + Vector3.down * 0.3f, 0.025f, 1.4f);
            var dripEm = drips.emission; dripEm.rateOverTime = 14f;
            var dsh = drips.shape; dsh.shapeType = ParticleSystemShapeType.Sphere; dsh.radius = 0.08f;
            var spray = Particles("Blood spray", cam.position, 0.018f, 0.8f);
            var sprayEm = spray.emission; sprayEm.rateOverTime = 0f;
            var ssh = spray.shape; ssh.shapeType = ParticleSystemShapeType.Cone; ssh.angle = 35f; ssh.radius = 0.05f;
            var sm = spray.main; sm.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 4f);

            Stinger(1f);
            JumpscareFX.Trigger(1.5f);
            float[] hits = { 1.9f, 2.6f, 3.3f };
            int hi = 0;
            float t = 0f, kick = 0f;
            while (t < 4.6f)
            {
                float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f); t += dt; DeathT = t;   // a hitch must not skip beats
                kick = Mathf.Max(0f, kick - dt * 4f);

                // spreading pool: the growth frames of the sprite over 3.5 s
                if (pool != null) pool.SetFrame(Mathf.Min(PoolFrames - 1, Mathf.FloorToInt(Mathf.Clamp01(t / 3.5f) * PoolFrames)));

                // camera: knees + look down (0-1.3), head jerks up (1.3-1.42), knocked back by each stab, sags at the end
                float knees = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.55f));
                float up = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 1.3f) / 0.12f));
                float sag = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 3.75f) / 0.8f));
                var eye = Vector3.Lerp(fromPos, new Vector3(0f, 0.78f, 0f), knees) + new Vector3(0f, -0.25f * sag, -0.06f * kick);
                var lookDown = Quaternion.Euler(68f, Mathf.Sin(t * 0.9f) * 6f, Mathf.Sin(t * 1.4f) * 7f);
                float headPitch = -Mathf.Atan2(1.25f - eye.y, 1.6f) * Mathf.Rad2Deg;   // his chest and head against the street, not the black sky
                var lookUp = Quaternion.Euler(headPitch - 9f * kick, Mathf.Sin(t * 13f) * kick * 4f, 5f + 10f * kick);
                var q = Quaternion.Slerp(Quaternion.Slerp(from, lookDown, knees), lookUp, up);
                q = Quaternion.Slerp(q, Quaternion.Euler(40f, 10f, 28f), sag);
                cam.localRotation = q;
                cam.localPosition = eye + Random.insideUnitSphere * (0.02f + 0.03f * kick) * (1f - sag);
                drips.transform.position = cam.position + player.forward * 0.25f + Vector3.down * 0.25f;

                // his stab animation: lunge as he catches you, then per hit wind-up, overhead, thrust, impact, recoil
                if (look != null)
                {
                    int f = 0;
                    if (t > 1.45f)
                    {
                        f = 1;
                        foreach (float h in hits)
                        {
                            float d = t - h;
                            if (d >= -0.45f && d < -0.25f) f = 1;
                            else if (d >= -0.25f && d < -0.08f) f = 2;
                            else if (d >= -0.08f && d < 0f) f = 3;
                            else if (d >= 0f && d < 0.15f) f = 4;
                            else if (d >= 0.15f && d < 0.35f) f = 5;
                        }
                        if (t > hits[hits.Length - 1] + 0.35f) f = 5;
                    }
                    look.Override = (hi > 0 ? stabBlood : stab)[f];
                }

                if (hi < hits.Length && t >= hits[hi])
                {
                    hi++;
                    kick = 1f; flash = 1f;
                    JumpscareFX.Trigger(0.5f);   // a hit of glitch, but the stab itself stays readable
                    Stinger(1f);
                    spray.transform.SetPositionAndRotation(cam.position + cam.forward * 0.7f, Quaternion.LookRotation(-cam.forward + Vector3.up * 0.3f));
                    spray.Emit(70);
                    AddLensBlood(hi);
                }
                fade = Mathf.Clamp01((t - 3.9f) / 0.7f);
                yield return null;
            }
            dripEm.rateOverTime = 0f;
            phase = Phase.Black; phaseT = 0f;
            yield return new WaitForSecondsRealtime(1.8f);
            phase = Phase.Over; phaseT = 0f;
            MenuGUI.FreeCursor();
            Time.timeScale = 0f;
        }

        // ------------------------------------------------------------------ pieces (code-made)

        /// blood = keeps its red in the grey world (PS1 Lit _MaskAlpha 0.6, read by the present pass).
        static Material Lit(Color c, Color emission, bool blood = false)
        {
            var sh = Shader.Find("DontSayHello/PS1 Lit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh);
            m.SetColor("_BaseColor", c); m.SetColor("_EmissionColor", emission);
            if (m.HasProperty("_AffineAmount")) m.SetFloat("_AffineAmount", 0f);
            if (blood && m.HasProperty("_MaskAlpha")) m.SetFloat("_MaskAlpha", 0.6f);
            return m;
        }

        // ------------------------------------------------------------------ blood pool (sprite: Art/Blood/Resources/blood_pool_0-3)

        const int PoolFrames = 4;
        const float PoolSize = 2.6f;   // metres across the 128 px frame

        /// The pool lying flat on the ground; SetFrame steps through the growth frames.
        class Pool
        {
            public Material mat; public Texture2D[] frames; public Transform tr; int shown = -1;
            public void SetFrame(int i)
            {
                if (i == shown || frames[i] == null) return;
                shown = i; mat.SetTexture("_BaseMap", frames[i]);
            }
        }

        Pool BuildPool(Vector3 at, Vector3 fwd)
        {
            var frames = new Texture2D[PoolFrames];
            for (int i = 0; i < PoolFrames; i++) frames[i] = Resources.Load<Texture2D>("blood_pool_" + i);
            if (frames[PoolFrames - 1] == null) { Debug.LogWarning("Blood pool sprite missing (Art/Blood/Resources/blood_pool_*.png)"); return null; }

            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "Blood pool";
            Destroy(go.GetComponent<Collider>());
            go.transform.SetPositionAndRotation(at, Quaternion.LookRotation(Vector3.down, fwd));   // face up, frame top away from you
            go.transform.localScale = new Vector3(PoolSize, PoolSize, 1f);
            var m = Lit(new Color(0.75f, 0.75f, 0.75f), new Color(0.1f, 0f, 0f), true);   // red stays red through the blood mask
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 1f);
            if (m.HasProperty("_Cutoff")) m.SetFloat("_Cutoff", 0.5f);
            var r = go.GetComponent<MeshRenderer>(); r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var pool = new Pool { mat = m, frames = frames, tr = go.transform };
            pool.SetFrame(0);
            return pool;
        }

        static Transform Part(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Material m)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos; go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>(); r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        static ParticleSystem Particles(string name, Vector3 at, float size, float gravity)
        {
            var go = new GameObject(name);
            go.transform.position = at;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 10f; main.loop = true; main.useUnscaledTime = true;
            main.startLifetime = 1.6f; main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size * 1.4f);
            main.startSpeed = 0.2f; main.gravityModifier = gravity; main.maxParticles = 600;
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.45f, 0f, 0.02f), new Color(0.7f, 0.03f, 0.04f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var col = ps.collision; col.enabled = true; col.type = ParticleSystemCollisionType.World; col.bounce = 0f; col.lifetimeLoss = 0.6f;
            // PS1 Lit, marked as blood, so the drops stay red through the grey present pass
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = Lit(new Color(0.5f, 0.01f, 0.03f), new Color(0.32f, 0f, 0.01f), true);
            ps.Play();
            return ps;
        }

        /// Blood drops on the lens: drawn into a small texture in code, more with every stab.
        void AddLensBlood(int n)
        {
            if (lens == null)
            {
                lens = new Texture2D(LensW, LensH, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                lensPx = new Color32[LensW * LensH];
            }
            var rnd = new System.Random(n * 7919);
            float cx = LensW * (0.3f + 0.4f * (float)rnd.NextDouble()), cy = LensH * (0.35f + 0.3f * (float)rnd.NextDouble());
            for (int k = 0; k < 40 + n * 15; k++)
            {
                double a = rnd.NextDouble() * Mathf.PI * 2f, d = System.Math.Abs(rnd.NextDouble() + rnd.NextDouble() - 1.0) * 110;
                int x0 = (int)(cx + System.Math.Cos(a) * d * 1.5), y0 = (int)(cy + System.Math.Sin(a) * d);
                int r = 1 + (int)(rnd.NextDouble() * 4 * (1 - d / 130));
                var col = new Color32((byte)(100 + rnd.Next(60)), 0, (byte)rnd.Next(10), 230);
                for (int y = -r; y <= r; y++)
                    for (int x = -r; x <= r; x++)
                        if (x * x + y * y <= r * r) Put(x0 + x, y0 + y, col);
                if (r >= 3 && rnd.NextDouble() < 0.6)   // a drip running down
                    for (int y = 0, len = 6 + rnd.Next(30); y < len; y++) Put(x0, y0 - r - y, col);
            }
            lens.SetPixels32(lensPx); lens.Apply();
        }

        void Put(int x, int y, Color32 c) { if (x >= 0 && y >= 0 && x < LensW && y < LensH) lensPx[y * LensW + x] = c; }

        void Stinger(float vol)
        {
            var ga = GameAssets.Get();
            if (ga == null || GameAssets.Empty(ga.stingers)) return;
            var src = gameObject.AddComponent<AudioSource>();
            src.spatialBlend = 0f; src.volume = vol; src.ignoreListenerPause = true;
            src.clip = ga.stingers[Random.Range(0, ga.stingers.Length)];
            src.Play();
            Destroy(src, src.clip.length + 0.1f);
        }

        // ------------------------------------------------------------------ screens

        void OnGUI()
        {
            if (phase == Phase.Playing) return;
            MenuGUI.Begin();
            GUI.depth = -900;
            float W = Screen.width, H = Screen.height;
            if (phase == Phase.Winning) { if (fade > 0f) MenuGUI.Black(fade); return; }
            if (phase == Phase.Note)
            {   // the ending line, in the subtitle look, on black
                MenuGUI.Black();
                float a = Mathf.Clamp01(phaseT / 0.3f) * Mathf.Clamp01((NoteSeconds - phaseT) / 0.4f);
                var st = MenuGUI.Subtitle; var c0 = GUI.color; float su = MenuGUI.U;
                var r = new Rect(0f, H - (120f + 90f) * su, W, 90f * su);
                GUI.color = new Color(0f, 0f, 0f, a); GUI.Label(new Rect(r.x + 2f * su, r.y + 2f * su, r.width, r.height), winNote, st);
                GUI.color = new Color(1f, 1f, 1f, a); GUI.Label(r, winNote, st);
                GUI.color = c0;
                return;
            }
            if (phase == Phase.Dying && carDeath) { if (slamGlare > 0f && fade <= 0f) MenuGUI.White(slamGlare); if (fade > 0f) MenuGUI.Black(fade); return; }   // car: no red tint, no lens blood
            if (phase == Phase.Dying)
            {
                var c = GUI.color;
                if (lens != null) { GUI.color = Color.white; GUI.DrawTexture(new Rect(0, 0, W, H), lens, ScaleMode.StretchToFill); }
                GUI.color = new Color(1f, 1f, 1f, 0.08f + 0.5f * flash);
                GUI.DrawTexture(new Rect(0, 0, W, H), red);
                GUI.color = c;
                if (fade > 0f) MenuGUI.Black(fade);
                return;
            }
            MenuGUI.Black();
            MenuGUI.Centered(phase == Phase.Black ? 300 : 110, 90, won ? winTitle : "GAME OVER", MenuGUI.Title);
            if (phase != Phase.Over) return;
            int m = (int)(survived / 60f), s = (int)(survived % 60f);
            string stats =
                (won ? $"Time to work       {m}:{s:00}\n" : $"Time survived      {m}:{s:00}\n") +
                $"Distance walked    {distance:0} m\n" +
                $"Cigarettes smoked  {GameStats.cigarettes}\n" +
                $"Cigarettes found   {GameStats.found}\n" +
                $"Energy drinks used {GameStats.drinks}\n" +
                $"Times chased       {GameStats.chases}\n" +
                $"Sightings          {GameStats.sightings}\n" +
                $"Blackouts          {GameStats.blackouts}\n" +
                $"Town               {CityRuntime.Size}, seed {CityRuntime.SeedLabel}\n" +
                $"Difficulty         {Difficulty.Name}" +
                (!won && !string.IsNullOrEmpty(GameStats.causeOfDeath) ? $"\nCause of death     {GameStats.causeOfDeath}" : "") +
                (won ? $"\nEnding             {endingName}" : "");
            float u = MenuGUI.U, w = 520f * u;
            GUI.Label(new Rect((W - w) * 0.5f, 200f * u, w, 340f * u), stats, MenuGUI.Text);
            if (MenuGUI.Item(520, "Back to Menu"))
            {
                // the scene change tears the town down (streamer threads, NavMesh, stalker, phone, audio);
                // RunState.Reset clears the statics when the next town starts
                Time.timeScale = 1f; AudioListener.pause = false;
                CityRuntime.NextSeed = null; CityRuntime.SeedText = null;
                MenuGUI.FreeCursor(); MenuGUI.ResetNav();
                SceneManager.LoadScene("MainMenu");
            }
            if (MenuGUI.Item(580, "Exit Game")) MenuGUI.Quit();
        }
    }
}

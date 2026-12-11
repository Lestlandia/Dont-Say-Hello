using System.Collections;
using UnityEngine;

namespace DontSayHello
{
    /// The office door: [E] Enter starts the win sequence (once), with the door sound (Audio/SFX/end_door; code-made creak as fallback).
    [RequireComponent(typeof(Collider))]
    public class OfficeDoor : MonoBehaviour, IInteractable
    {
        public string Prompt => $"{Controls.Tag(Controls.Act.Interact)} Enter";
        bool used;

        public void Interact(GameObject player)
        {
            if (used || !GameSession.Active) return;
            used = true;
            var ga = GameAssets.Get();
            var src = gameObject.AddComponent<AudioSource>();   // 2D: you are moved to the office right after
            src.spatialBlend = 0f; src.volume = 0.9f; src.ignoreListenerPause = true;
            src.clip = ga != null && ga.officeDoor != null ? ga.officeDoor : Creak(); src.Play();
            GameSession.Instance.Win();
        }

        /// Door creak: a slowly falling, rough squeak (sawtooth with jitter) plus the latch click.
        static AudioClip Creak()
        {
            const int rate = 22050; int n = (int)(rate * 1.1f);
            var d = new float[n]; var rnd = new System.Random(7); float ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float f = Mathf.Lerp(420f, 180f, t / 1.1f) * (1f + 0.08f * Mathf.Sin(t * 37f)) * (1f + 0.04f * ((float)rnd.NextDouble() - 0.5f));
                ph += f / rate; ph -= Mathf.Floor(ph);
                float env = Mathf.Clamp01(t / 0.08f) * Mathf.Clamp01((1.1f - t) / 0.3f) * (0.6f + 0.4f * Mathf.Abs(Mathf.Sin(t * 23f)));
                d[i] = (ph * 2f - 1f) * 0.25f * env;
                if (t < 0.03f) d[i] += ((float)rnd.NextDouble() * 2f - 1f) * (1f - t / 0.03f) * 0.6f;   // latch
            }
            var c = AudioClip.Create("Door creak", n, 1, rate, false); c.SetData(d, 0);
            return c;
        }
    }

    /// The win: black, then a small office built in code (cubicles, desks, monitors, chairs, windows with blinds,
    /// fluorescent lights). You walk to the window by yourself, look down at the snowy street, he is standing under
    /// the lamp looking up at you. A stinger, then you let the blinds down, black, YOU WIN, the stats.
    public partial class GameSession
    {
        /// Seconds into the win sequence (for tests).
        public float WinT { get; private set; }

        public void Win()
        {
            if (phase != Phase.Playing) return;
            survived = GameStats.Survived; distance = GameStats.distance;
            phase = Phase.Winning; phaseT = 0f; won = true;
            StartCoroutine(WinSequence());
        }

        // office floor: 2nd floor above a street, far away from the town
        static readonly Vector3 Office = new Vector3(-3000f, 0f, -3000f);
        const float Floor = 6f, Eye = 1.62f;

        IEnumerator WinSequence()
        {
            // fade out the street
            for (float t = 0f; t < 0.7f; t += Mathf.Min(Time.unscaledDeltaTime, 0.05f)) { fade = t / 0.7f; yield return null; }
            fade = 1f;
            MusicDirector.Forced = MusicDirector.MusicState.Silent;

            var pc = player.GetComponent<PlayerController>();
            if (pc != null) pc.enabled = false;
            foreach (var b in player.GetComponentsInChildren<Behaviour>())
                if (b is Interactor || b is Smoking || b is PhoneViewmodel || b is PhoneMap || b is ViewmodelSprite || b is NoiseEmitter || b is EchoSteps) b.enabled = false;
            if (EchoSteps.Instance != null) EchoSteps.Instance.enabled = false;
            var cc = player.GetComponent<CharacterController>(); if (cc != null) cc.enabled = false;
            foreach (var h in FindObjectsByType<HUD>(FindObjectsSortMode.None)) h.gameObject.SetActive(false);
            foreach (var sf in FindObjectsByType<SnowFollower>(FindObjectsSortMode.None)) sf.gameObject.SetActive(false);
            var cam = pc != null ? pc.cameraPivot : Camera.main.transform;
            var camBase = cam.localPosition;

            var room = BuildOffice(out var blinds);
            var window = blinds[blinds.Count / 2];   // his window, the middle one, blinds up

            // him, in the street below, under the lamp
            var stalkerAt = Office + new Vector3(1.4f, 0f, 10.2f);
            if (stalker != null)
            {
                stalker.enabled = false;
                var agent = stalker.GetComponent<UnityEngine.AI.NavMeshAgent>(); if (agent != null) agent.enabled = false;
                stalker.transform.position = stalkerAt;
                stalker.transform.rotation = Quaternion.LookRotation(Vector3.back);
                var look = stalker.GetComponent<StalkerBillboard>();
                if (look != null) { look.SetVisible(true); look.SetDissolve(0f); look.ResetMotion(); }
            }

            // you: at the back of the office, facing the windows
            Vector3 from = Office + new Vector3(0f, Floor, -3.6f), to = Office + new Vector3(0f, Floor, 4.72f);
            player.SetPositionAndRotation(from, Quaternion.identity);
            cam.localPosition = new Vector3(camBase.x, Eye, camBase.z);
            cam.localRotation = Quaternion.identity;
            Physics.SyncTransforms();

            var eyeAtWindow = to + Vector3.up * Eye;
            var toHim = stalkerAt + Vector3.up * 1.3f - eyeAtWindow;
            float downPitch = Mathf.Atan2(-toHim.y, new Vector2(toHim.x, toHim.z).magnitude) * Mathf.Rad2Deg;
            float hisYaw = Mathf.Atan2(toHim.x, toHim.z) * Mathf.Rad2Deg;

            // blinds: as long as the sound (Audio/SFX/blinds_close, ~1.24 s before its tail), else 1 s
            var gaw = GameAssets.Get();
            var blindsClip = gaw != null ? gaw.blindsClose : null;
            float blindsLen = blindsClip != null ? Mathf.Clamp(blindsClip.length - 0.16f, 0.6f, 2.5f) : 1.0f;
            float fadeAt = 7.4f + blindsLen + 0.1f;
            bool stung = false, blindsPlayed = false;
            float t2 = 0f;
            while (t2 < fadeAt + 0.9f)
            {
                float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f); t2 += dt; WinT = t2;
                fade = t2 < 0.9f ? 1f - t2 / 0.9f : t2 > fadeAt ? Mathf.Clamp01((t2 - fadeAt) / 0.7f) : 0f;

                // walk to the window (0.4 - 3.6 s), slight head bob
                float w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t2 - 0.4f) / 3.2f));
                player.position = Vector3.Lerp(from, to, w);
                float walking = w > 0f && w < 1f ? 1f : 0f;
                float bob = Mathf.Sin(t2 * 9f) * 0.035f * walking;

                // look down at him (3.6 - 5.0), hold (5.0 - 7.0), back up (7.0 - 7.4)
                float down = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t2 - 3.6f) / 1.4f)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t2 - 7.0f) / 0.4f)));
                float pitch = Mathf.Lerp(0f, downPitch, down) + Mathf.Lerp(0f, 4f, Mathf.Clamp01((t2 - 7.0f) / 0.4f));
                float yaw = Mathf.Lerp(0f, hisYaw, down);
                float shake = t2 > 5.9f && t2 < 6.5f ? (6.5f - t2) * 1.2f : 0f;
                cam.localRotation = Quaternion.Euler(pitch + Random.Range(-1f, 1f) * shake, yaw + Random.Range(-1f, 1f) * shake, 0f);
                cam.localPosition = new Vector3(camBase.x, Eye + bob, camBase.z);

                if (!stung && t2 > 5.9f)
                {
                    stung = true;
                    Stinger(0.9f);
                    JumpscareFX.Trigger(0.35f);   // short red-tinted glitch
                }

                // the blinds come down (from 7.4, as long as their sound): slat by slat from the top
                if (!blindsPlayed && t2 > 7.4f)
                {
                    blindsPlayed = true;
                    if (blindsClip != null)
                    {
                        var bs = gameObject.AddComponent<AudioSource>();
                        bs.spatialBlend = 0f; bs.volume = 0.9f; bs.ignoreListenerPause = true; bs.clip = blindsClip; bs.Play();
                        Destroy(bs, blindsClip.length + 0.2f);
                    }
                }
                window.Close(Mathf.Clamp01((t2 - 7.4f) / blindsLen));
                yield return null;
            }

            PickEnding();
            if (!string.IsNullOrEmpty(winNote)) { phase = Phase.Note; phaseT = 0f; yield return new WaitForSecondsRealtime(NoteSeconds); }
            phase = Phase.Black; phaseT = 0f;
            yield return new WaitForSecondsRealtime(1.8f);
            phase = Phase.Over; phaseT = 0f;
            MenuGUI.FreeCursor();
            Time.timeScale = 0f;
        }

        // ------------------------------------------------------------------ endings (Resources/Endings.txt)

        const float NoteSeconds = 4.5f;
        string winNote, winTitle = "YOU WIN!", endingName = "";
        /// Cigarettes left when the blinds came down (-1 = not finished yet). For tests.
        public int EndingCigarettes { get; private set; } = -1;
        public string EndingTitle => winTitle;
        public string EndingNote => winNote;

        /// 0 cigarettes: "out of cigs" line, YOU WIN?; fewer than `full`: "X cigs" line, YOU WIN?; else YOU WIN!.
        void PickEnding()
        {
            var smoke = player != null ? player.GetComponent<Smoking>() : null;
            int n = smoke != null ? smoke.cigarettes : 0;   // a lit one was already taken from the pack
            EndingCigarettes = n;
            var cfg = new System.Collections.Generic.Dictionary<string, string>
            {
                ["full"] = "8", ["none"] = "Damn, I'm out of cigs... I gotta head out again later.", ["few"] = "Damn, {n} cigs... That's not gonna cut it.",
                ["one"] = "Damn, 1 cig... That's not gonna cut it.", ["title_short"] = "YOU WIN?", ["title_full"] = "YOU WIN!",
            };
            var ta = Resources.Load<TextAsset>("Endings");
            if (ta != null)
                foreach (var raw in ta.text.Split('\n'))
                {
                    var l = raw.Trim(); if (l.Length == 0 || l[0] == '#') continue;
                    int eq = l.IndexOf('='); if (eq > 0) cfg[l.Substring(0, eq).Trim()] = l.Substring(eq + 1).Trim();
                }
            int full = int.TryParse(cfg["full"], out var f) ? f : 8;
            if (n >= full) { winNote = null; winTitle = cfg["title_full"]; endingName = $"Stocked up ({n} cigarettes)"; }
            else
            {
                winTitle = cfg["title_short"];
                winNote = n == 0 ? cfg["none"] : (n == 1 ? cfg["one"] : cfg["few"]).Replace("{n}", n.ToString());
                endingName = n == 0 ? "Out of cigarettes" : $"Short on cigarettes ({n})";
            }
        }

        // ------------------------------------------------------------------ the office (all code-made)

        /// One window's blinds: slats stacked under the lintel; Close(0..1) lets them drop one by one.
        class Blinds
        {
            public Transform[] slats; public float top, bottom;
            public void Close(float k)
            {
                int n = slats.Length;
                for (int i = 0; i < n; i++)
                {
                    // the bottom bar falls first and pulls the others down after it
                    float start = (n - 1 - i) / (float)n * 0.45f;
                    float f = Mathf.Clamp01((k - start) / 0.55f);
                    f = 1f - (1f - f) * (1f - f);   // ease out
                    float open = top - 0.03f - i * 0.014f, shut = top - 0.06f - (i + 0.5f) * (top - bottom - 0.06f) / n;
                    var p = slats[i].localPosition; p.y = Mathf.Lerp(open, shut, f); slats[i].localPosition = p;
                    slats[i].localRotation = Quaternion.Euler(Mathf.Lerp(80f, 6f, f), 0f, 0f);
                }
            }
        }

        Transform BuildOffice(out System.Collections.Generic.List<Blinds> blinds)
        {
            blinds = new System.Collections.Generic.List<Blinds>();
            var root = new GameObject("Office (win)").transform;
            root.position = Office;

            // code-made PS1 textures (low-res, point filtered, grey: the present pass makes it all monochrome anyway)
            var rng = new System.Random(CityRuntime.CurrentSeed * 13 + 5);
            float N() => (float)rng.NextDouble();
            var carpetTex = Tex(32, 32, (x, y) => 0.55f + 0.25f * N() - (x == 0 || y == 0 ? 0.18f : 0f) + ((x * 7 + y * 3) % 11 == 0 ? 0.15f : 0f));
            var carpetWorn = Tex(32, 32, (x, y) => { float dx = x - 16f, dy = y - 14f; return 0.62f + 0.2f * N() + 0.15f * Mathf.Clamp01(1f - (dx * dx + dy * dy) / 140f) - (x == 0 || y == 0 ? 0.18f : 0f); });
            var ceilTex = Tex(32, 32, (x, y) => (x == 0 || y == 0 || x == 31 || y == 31) ? 0.35f : 0.78f + 0.08f * N() - (N() < 0.05f ? 0.25f : 0f));
            var ceilStain = Tex(32, 32, (x, y) => { float dx = x - 12f, dy = y - 18f, st = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy) / 11f); return (x == 0 || y == 0 || x == 31 || y == 31) ? 0.35f : 0.78f + 0.08f * N() - st * 0.35f - (Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - 10f) < 0.8f ? 0.12f : 0f); });
            var panelTex = Tex(16, 32, (x, y) => (x == 0 || x == 15 || y == 0 || y == 31) ? 0.4f : (y % 4 == 0 ? 0.65f : 1f));
            var wallTex = Tex(32, 32, (x, y) => 0.8f + 0.06f * N());
            var fabricTex = Tex(32, 32, (x, y) => ((x + y) % 2 == 0 ? 0.55f : 0.45f) + 0.08f * N() + (y % 8 == 0 ? -0.06f : 0f));
            var woodTex = Tex(64, 16, (x, y) => 0.6f + 0.12f * Mathf.Sin(y * 1.7f + Mathf.Sin(x * 0.15f) * 2.2f) + 0.06f * N());
            var keysTex = Tex(32, 8, (x, y) => (x % 3 == 0 || y % 2 == 0) ? 0.15f : 0.5f + 0.1f * N());
            var crtTex = Tex(32, 24, (x, y) => { float dx = (x - 15.5f) / 16f, dy = (y - 11.5f) / 12f; float v = 0.35f + 0.5f * Mathf.Clamp01(1f - (dx * dx + dy * dy)); if (y % 2 == 0) v *= 0.7f; if (y > 15 && y < 18 && x > 4 && x < 4 + (int)(N() * 22f)) v += 0.3f; if (y > 9 && y < 12 && x > 4 && x < 20) v += 0.25f; return v; });
            var slatTex = Tex(4, 8, (x, y) => 0.6f + y * 0.05f);
            var cabinetTex = Tex(16, 32, (x, y) => (y % 8 == 0 || x == 0 || x == 15) ? 0.3f : (y % 8 == 6 && x > 5 && x < 10 ? 0.9f : 0.62f + 0.05f * N()));
            var boardTex = Tex(64, 32, (x, y) => { float v = 0.95f; if (Mathf.Abs(y - 20 - 4 * Mathf.Sin(x * 0.3f)) < 0.7f && x > 6 && x < 40) v = 0.35f; if (Mathf.Abs(y - 10 - x * 0.2f) < 0.6f && x > 30 && x < 58) v = 0.4f; if (x > 8 && x < 22 && y > 6 && y < 9) v = 0.5f; return v - 0.05f * N(); });
            var leafTex = Tex(8, 8, (x, y) => 0.3f + 0.25f * N());

            var carpet = TexLit(carpetTex, new Color(0.42f, 0.42f, 0.45f), Color.black);
            var carpetW = TexLit(carpetWorn, new Color(0.42f, 0.42f, 0.45f), Color.black);
            var wall = TexLit(wallTex, new Color(0.72f, 0.72f, 0.7f), new Color(0.03f, 0.03f, 0.03f));
            var ceil = TexLit(ceilTex, new Color(0.7f, 0.7f, 0.7f), Color.black);
            var ceilS = TexLit(ceilStain, new Color(0.7f, 0.7f, 0.7f), Color.black);
            var panel = TexLit(panelTex, new Color(0.95f, 0.97f, 1f), new Color(0.8f, 0.85f, 0.9f));
            var cubicle = TexLit(fabricTex, new Color(0.62f, 0.62f, 0.66f), new Color(0.02f, 0.02f, 0.02f));
            var alu = Lit(new Color(0.7f, 0.72f, 0.75f), new Color(0.12f, 0.12f, 0.13f));
            var desk = TexLit(woodTex, new Color(0.7f, 0.65f, 0.55f), Color.black);
            var dark = Lit(new Color(0.08f, 0.08f, 0.09f), Color.black);
            var beige = Lit(new Color(0.62f, 0.6f, 0.54f), new Color(0.03f, 0.03f, 0.03f));
            var keys = TexLit(keysTex, new Color(0.7f, 0.68f, 0.62f), Color.black);
            var screen = TexLit(crtTex, new Color(0.35f, 0.42f, 0.45f), new Color(0.25f, 0.32f, 0.35f));
            var slat = TexLit(slatTex, new Color(0.78f, 0.78f, 0.76f), new Color(0.05f, 0.05f, 0.05f));
            var skirting = Lit(new Color(0.25f, 0.25f, 0.26f), Color.black);
            var cabinet = TexLit(cabinetTex, new Color(0.6f, 0.6f, 0.62f), Color.black);
            var board = TexLit(boardTex, Color.white, new Color(0.15f, 0.15f, 0.15f));
            var leaf = TexLit(leafTex, new Color(0.35f, 0.4f, 0.32f), Color.black);
            var pot = Lit(new Color(0.4f, 0.3f, 0.25f), Color.black);
            var frame = Lit(new Color(0.5f, 0.5f, 0.52f), new Color(0.04f, 0.04f, 0.04f));
            var asphalt = Lit(new Color(0.16f, 0.16f, 0.17f), Color.black);
            var walk = Lit(new Color(0.3f, 0.3f, 0.31f), Color.black);
            var facade = Lit(new Color(0.34f, 0.33f, 0.31f), Color.black);
            var litWin = Lit(new Color(0.5f, 0.45f, 0.35f), new Color(0.45f, 0.38f, 0.25f));
            var pole = Lit(new Color(0.2f, 0.2f, 0.2f), Color.black);
            var lampHead = Lit(new Color(1f, 0.7f, 0.35f), new Color(1f, 0.6f, 0.25f));

            float F = Floor, H = 3f, X = 7f, Z = 5f;
            Transform B(string n, Vector3 c, Vector3 s, Material m, Transform parent = null) => Part(parent ?? root, PrimitiveType.Cube, c, s, m);
            // fake ambient occlusion: tiles near walls, corners and under desks are darker (per-renderer tint)
            bool UnderDesk(float x, float z) { foreach (float cx in new[] { -3.6f, 3.6f }) foreach (float cz in new[] { -2.6f, 0.9f }) if (Mathf.Abs(x - (cx + Mathf.Sign(cx) * 0.85f)) < 0.6f && Mathf.Abs(z - cz) < 1.2f) return true; return false; }
            float AO(float x, float z) { float k = 1f; float dw = Mathf.Min(X - Mathf.Abs(x), Z - Mathf.Abs(z)); if (dw < 1f) k *= 0.78f; if (X - Mathf.Abs(x) < 1f && Z - Mathf.Abs(z) < 1f) k *= 0.8f; if (UnderDesk(x, z)) k *= 0.6f; return k; }

            // room: 1 m tiles (the PS1 shader lights per vertex, so the ceiling lights make pools)
            for (float x = -X + 0.5f; x < X; x += 1f)
                for (float z = -Z + 0.5f; z < Z; z += 1f)
                {
                    bool worn = Mathf.Abs(x) < 1f;   // the aisle carpet is worn
                    Shade(B("Floor tile", new Vector3(x, F - 0.1f, z), new Vector3(1f, 0.2f, 1f), worn ? carpetW : carpet), AO(x, z));
                    Shade(B("Ceiling tile", new Vector3(x, F + H + 0.1f, z), new Vector3(1f, 0.2f, 1f), N() < 0.1f ? ceilS : ceil), X - Mathf.Abs(x) < 1f || Z - Mathf.Abs(z) < 1f ? 0.8f : 1f);
                }
            for (float y = 0.5f; y < H; y += 1f)
            {
                float k = y < 1f ? 0.82f : y > 2f ? 0.88f : 1f;
                for (float x = -X + 0.5f; x < X; x += 1f) Shade(B("Back wall", new Vector3(x, F + y, -Z - 0.1f), new Vector3(1f, 1f, 0.2f), wall), k * (X - Mathf.Abs(x) < 1f ? 0.8f : 1f));
                for (float z = -Z + 0.5f; z < Z; z += 1f)
                {
                    float kk = k * (Z - Mathf.Abs(z) < 1f ? 0.8f : 1f);
                    Shade(B("Left wall", new Vector3(-X - 0.1f, F + y, z), new Vector3(0.2f, 1f, 1f), wall), kk);
                    Shade(B("Right wall", new Vector3(X + 0.1f, F + y, z), new Vector3(0.2f, 1f, 1f), wall), kk);
                }
            }
            // skirting boards
            B("Skirting", new Vector3(0f, F + 0.06f, -Z + 0.01f), new Vector3(2 * X, 0.12f, 0.03f), skirting);
            B("Skirting", new Vector3(-X + 0.01f, F + 0.06f, 0f), new Vector3(0.03f, 0.12f, 2 * Z), skirting);
            B("Skirting", new Vector3(X - 0.01f, F + 0.06f, 0f), new Vector3(0.03f, 0.12f, 2 * Z), skirting);
            B("Skirting", new Vector3(0f, F + 0.06f, Z - 0.01f), new Vector3(2 * X, 0.12f, 0.03f), skirting);
            // window wall: sill band, lintel band, piers between five windows, frames
            float sill = 0.9f, lintel = 2.4f, ww = 1.8f; float[] wx = { -5.2f, -2.6f, 0f, 2.6f, 5.2f };
            B("Sill band", new Vector3(0f, F + sill / 2f, Z + 0.1f), new Vector3(2 * X, sill, 0.2f), wall);
            B("Lintel band", new Vector3(0f, F + (lintel + H) / 2f, Z + 0.1f), new Vector3(2 * X, H - lintel, 0.2f), wall);
            float prev = -X;
            foreach (float x in wx)
            {
                float a = x - ww / 2f;
                if (a - prev > 0.01f) B("Pier", new Vector3((prev + a) / 2f, F + (sill + lintel) / 2f, Z + 0.1f), new Vector3(a - prev, lintel - sill, 0.2f), wall);
                prev = x + ww / 2f;
                B("Window sill", new Vector3(x, F + sill + 0.02f, Z - 0.05f), new Vector3(ww + 0.1f, 0.04f, 0.3f), desk);
                B("Frame top", new Vector3(x, F + lintel - 0.03f, Z + 0.02f), new Vector3(ww, 0.06f, 0.08f), frame);
                B("Frame left", new Vector3(a + 0.03f, F + (sill + lintel) / 2f, Z + 0.02f), new Vector3(0.06f, lintel - sill, 0.08f), frame);
                B("Frame right", new Vector3(x + ww / 2f - 0.03f, F + (sill + lintel) / 2f, Z + 0.02f), new Vector3(0.06f, lintel - sill, 0.08f), frame);
                B("Frame mullion", new Vector3(x, F + (sill + lintel) / 2f, Z + 0.04f), new Vector3(0.04f, lintel - sill, 0.05f), frame);
            }
            B("Pier", new Vector3((prev + X) / 2f, F + (sill + lintel) / 2f, Z + 0.1f), new Vector3(X - prev, lintel - sill, 0.2f), wall);
            // blinds: his window (the middle) up, the others already down
            for (int k = 0; k < wx.Length; k++)
            {
                var bl = new Blinds { top = F + lintel, bottom = F + sill, slats = new Transform[16] };
                for (int i = 0; i < bl.slats.Length; i++)
                    bl.slats[i] = B("Slat", new Vector3(wx[k], F + lintel - 0.05f, Z - 0.06f), new Vector3(ww - 0.04f, 0.1f, 0.012f), slat);
                B("Blind rail", new Vector3(wx[k], F + lintel - 0.02f, Z - 0.06f), new Vector3(ww, 0.04f, 0.05f), alu);
                bl.Close(k == wx.Length / 2 ? 0f : 1f);
                blinds.Add(bl);
            }
            // fluorescent ceiling panels with cold lights (one flickers)
            for (int i = -1; i <= 1; i++)
                for (int j = 0; j < 2; j++)
                {
                    var c = new Vector3(i * 4.2f, F + H - 0.01f, -2.2f + j * 4f);
                    B("Fluorescent panel", c, new Vector3(1.2f, 0.03f, 0.6f), panel);
                    var lg = new GameObject("Fluorescent light"); lg.transform.SetParent(root, false); lg.transform.localPosition = c + Vector3.down * 0.3f;
                    var l = lg.AddComponent<Light>(); l.type = LightType.Point; l.color = new Color(0.85f, 0.92f, 1f); l.intensity = 1.1f; l.range = 6.5f; l.shadows = LightShadows.None;
                    if (i == 1 && j == 0) lg.AddComponent<Flicker>();
                }
            // cubicles either side of the aisle: fabric partitions with aluminium trim, desk, CRT, keyboard, chair
            foreach (float cx in new[] { -3.6f, 3.6f })
                foreach (float cz in new[] { -2.6f, 0.9f })
                {
                    float side = Mathf.Sign(cx);   // open towards the aisle
                    var cu = new GameObject("Cubicle").transform; cu.SetParent(root, false); cu.localPosition = new Vector3(cx, F, cz);
                    B("Partition back", new Vector3(side * 1.25f, 0.62f, 0f), new Vector3(0.06f, 1.24f, 2.4f), cubicle, cu);
                    B("Partition", new Vector3(0f, 0.62f, -1.2f), new Vector3(2.5f, 1.24f, 0.06f), cubicle, cu);
                    B("Partition", new Vector3(0f, 0.62f, 1.2f), new Vector3(2.5f, 1.24f, 0.06f), cubicle, cu);
                    B("Trim", new Vector3(side * 1.25f, 1.25f, 0f), new Vector3(0.08f, 0.03f, 2.44f), alu, cu);
                    B("Trim", new Vector3(0f, 1.25f, -1.2f), new Vector3(2.54f, 0.03f, 0.08f), alu, cu);
                    B("Trim", new Vector3(0f, 1.25f, 1.2f), new Vector3(2.54f, 0.03f, 0.08f), alu, cu);
                    B("Trim post", new Vector3(-side * 1.25f, 0.62f, -1.2f), new Vector3(0.06f, 1.26f, 0.08f), alu, cu);
                    B("Trim post", new Vector3(-side * 1.25f, 0.62f, 1.2f), new Vector3(0.06f, 1.26f, 0.08f), alu, cu);
                    B("Desk", new Vector3(side * 0.85f, 0.74f, 0f), new Vector3(0.7f, 0.04f, 2.2f), desk, cu);
                    B("Desk leg", new Vector3(side * 0.85f, 0.37f, -1f), new Vector3(0.6f, 0.74f, 0.04f), dark, cu);
                    B("Desk leg", new Vector3(side * 0.85f, 0.37f, 1f), new Vector3(0.6f, 0.74f, 0.04f), dark, cu);
                    // CRT: deep beige box tapering to the back, glowing screen with scanlines
                    B("CRT", new Vector3(side * 0.98f, 1.0f, 0.2f), new Vector3(0.36f, 0.34f, 0.42f), beige, cu);
                    B("CRT back", new Vector3(side * 1.2f, 0.98f, 0.2f), new Vector3(0.14f, 0.24f, 0.3f), beige, cu);
                    B("Screen", new Vector3(side * 0.795f, 1.01f, 0.2f), new Vector3(0.01f, 0.26f, 0.34f), screen, cu);
                    B("Keyboard", new Vector3(side * 0.62f, 0.77f, 0.2f), new Vector3(0.16f, 0.025f, 0.46f), keys, cu);
                    B("Mouse", new Vector3(side * 0.62f, 0.77f, 0.55f), new Vector3(0.1f, 0.03f, 0.06f), beige, cu);
                    B("Papers", new Vector3(side * 0.85f, 0.765f, -0.6f), new Vector3(0.3f, 0.01f, 0.22f), wall, cu);
                    B("Mug", new Vector3(side * 0.7f, 0.8f, -0.25f), new Vector3(0.08f, 0.1f, 0.08f), wall, cu);
                    B("Chair seat", new Vector3(side * 0.15f, 0.48f, 0.15f), new Vector3(0.48f, 0.08f, 0.48f), dark, cu);
                    B("Chair back", new Vector3(side * -0.1f, 0.85f, 0.15f), new Vector3(0.06f, 0.6f, 0.44f), dark, cu);
                    B("Chair arm", new Vector3(side * 0.12f, 0.64f, -0.08f), new Vector3(0.36f, 0.04f, 0.05f), dark, cu);
                    B("Chair arm", new Vector3(side * 0.12f, 0.64f, 0.38f), new Vector3(0.36f, 0.04f, 0.05f), dark, cu);
                    B("Chair post", new Vector3(side * 0.15f, 0.24f, 0.15f), new Vector3(0.05f, 0.44f, 0.05f), alu, cu);
                    B("Chair foot", new Vector3(side * 0.15f, 0.03f, 0.15f), new Vector3(0.55f, 0.05f, 0.08f), dark, cu);
                    B("Chair foot", new Vector3(side * 0.15f, 0.03f, 0.15f), new Vector3(0.08f, 0.05f, 0.55f), dark, cu);
                }
            // along the walls: filing cabinets, a whiteboard, a water cooler, a copier, a potted plant
            for (int i = 0; i < 3; i++) B("Filing cabinet", new Vector3(-6.7f, F + 0.66f, -1.2f + i * 0.52f), new Vector3(0.6f, 1.32f, 0.5f), cabinet);
            B("Whiteboard", new Vector3(0f, F + 1.55f, -Z + 0.03f), new Vector3(2.4f, 1.1f, 0.03f), board);
            B("Whiteboard frame", new Vector3(0f, F + 0.98f, -Z + 0.06f), new Vector3(2.5f, 0.04f, 0.08f), alu);
            B("Water cooler", new Vector3(-6.4f, F + 0.5f, -4.4f), new Vector3(0.35f, 1.0f, 0.35f), wall);
            B("Water bottle", new Vector3(-6.4f, F + 1.18f, -4.4f), new Vector3(0.26f, 0.36f, 0.26f), Lit(new Color(0.6f, 0.7f, 0.75f), new Color(0.1f, 0.12f, 0.13f)));
            B("Copier", new Vector3(6.2f, F + 0.5f, -4.3f), new Vector3(0.9f, 1.0f, 0.6f), beige);
            B("Copier lid", new Vector3(6.2f, F + 1.03f, -4.3f), new Vector3(0.8f, 0.06f, 0.5f), dark);
            B("Plant pot", new Vector3(6.4f, F + 0.2f, 4.3f), new Vector3(0.4f, 0.4f, 0.4f), pot);
            for (int i = 0; i < 9; i++)
            {
                var lf = B("Leaf", new Vector3(6.4f + (N() - 0.5f) * 0.3f, F + 0.6f + N() * 0.6f, 4.3f + (N() - 0.5f) * 0.3f), new Vector3(0.08f, 0.5f, 0.2f), leaf);
                lf.localRotation = Quaternion.Euler((N() - 0.5f) * 70f, N() * 360f, (N() - 0.5f) * 70f);
            }

            // outside: the street below, the building opposite, one sodium lamp, falling snow
            B("Street", new Vector3(0f, -0.05f, 16f), new Vector3(80f, 0.1f, 22f), asphalt);
            B("Sidewalk", new Vector3(0f, 0.06f, 6.4f), new Vector3(80f, 0.12f, 3f), walk);
            B("Sidewalk opposite", new Vector3(0f, 0.06f, 25.5f), new Vector3(80f, 0.12f, 3f), walk);
            B("Our facade", new Vector3(0f, F / 2f, Z + 0.25f), new Vector3(2 * X + 10f, F, 0.3f), facade);
            B("Building opposite", new Vector3(0f, 9f, 32f), new Vector3(80f, 18f, 10f), facade);
            var rnd = new System.Random(CityRuntime.CurrentSeed);
            for (int fl = 0; fl < 5; fl++)
                for (int i = -9; i <= 9; i++)
                    if (rnd.NextDouble() < 0.12)
                        B("Lit window", new Vector3(i * 3.2f, 2.2f + fl * 3.2f, 26.95f), new Vector3(1.2f, 1.6f, 0.05f), litWin);
            B("Lamp post", new Vector3(2.4f, 2.4f, 8.6f), new Vector3(0.14f, 4.8f, 0.14f), pole);
            B("Lamp arm", new Vector3(1.9f, 4.75f, 8.9f), new Vector3(1.1f, 0.08f, 0.08f), pole);
            B("Lamp head", new Vector3(1.35f, 4.65f, 9.1f), new Vector3(0.45f, 0.14f, 0.3f), lampHead);
            var sl = new GameObject("Sodium light"); sl.transform.SetParent(root, false); sl.transform.localPosition = new Vector3(1.4f, 4.3f, 9.6f);
            var sodium = sl.AddComponent<Light>(); sodium.type = LightType.Point; sodium.color = new Color(1f, 0.6f, 0.25f); sodium.intensity = 2.2f; sodium.range = 11f; sodium.shadows = LightShadows.None;
            Snow(root, new Vector3(0f, F + 6f, 14f), new Vector3(30f, 0.5f, 18f));
            return root;
        }

        static Texture2D Tex(int w, int h, System.Func<int, int, float> f)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { byte v = (byte)(Mathf.Clamp01(f(x, y)) * 255); px[y * w + x] = new Color32(v, v, v, 255); }
            t.SetPixels32(px); t.Apply(false);
            return t;
        }

        static Material TexLit(Texture2D tex, Color tint, Color emission)
        {
            var m = Lit(tint, emission);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            return m;
        }

        static MaterialPropertyBlock shadeBlock;
        /// Darkens one piece (fake ambient occlusion) without a new material.
        static void Shade(Transform t, float k)
        {
            if (k >= 0.999f) return;
            var r = t.GetComponent<Renderer>(); var c = r.sharedMaterial.GetColor("_BaseColor");
            shadeBlock ??= new MaterialPropertyBlock();
            r.GetPropertyBlock(shadeBlock); shadeBlock.SetColor("_BaseColor", new Color(c.r * k, c.g * k, c.b * k, c.a)); r.SetPropertyBlock(shadeBlock);
        }

        static void Snow(Transform parent, Vector3 local, Vector3 box)
        {
            var go = new GameObject("Snow outside"); go.transform.SetParent(parent, false); go.transform.localPosition = local;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main; main.loop = true; main.useUnscaledTime = true; main.startLifetime = 9f; main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.06f); main.gravityModifier = 0.04f; main.maxParticles = 1500;
            main.startColor = new Color(0.9f, 0.9f, 0.92f); main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.prewarm = true;
            var em = ps.emission; em.rateOverTime = 160f;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = box;
            var noise = ps.noise; noise.enabled = true; noise.strength = 0.25f; noise.frequency = 0.3f;
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader != null) { var m = new Material(shader); m.SetColor("_BaseColor", Color.white); go.GetComponent<ParticleSystemRenderer>().sharedMaterial = m; }
            ps.Play();
        }

        /// A tired fluorescent tube.
        class Flicker : MonoBehaviour
        {
            Light l; float baseI;
            void Start() { l = GetComponent<Light>(); baseI = l.intensity; }
            void Update() { l.intensity = Random.value < 0.06f ? baseI * 0.15f : baseI * (0.9f + 0.1f * Mathf.PerlinNoise(Time.unscaledTime * 8f, 0f)); }
        }
    }
}

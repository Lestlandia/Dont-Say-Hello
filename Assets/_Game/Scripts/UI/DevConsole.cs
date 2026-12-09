using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace DontSayHello
{
    /// Developer console. Open / close with the key left of 1 (^ on German keyboards, ` on US), close with Esc too.
    /// While it is open the player doesn't move, look or interact; game time keeps running.
    /// Other scripts add commands with DevConsole.Register("name", "description", args => { ... }).
    /// Only exists in the editor and in development builds.
    public class DevConsole : MonoBehaviour
    {
        public static bool IsOpen { get; private set; }
        static int closedFrame = -1;
        /// True while open and on the frame it closed (so the Esc that closes it doesn't also free the mouse).
        public static bool BlocksInput => IsOpen || Time.frameCount == closedFrame;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        class Command { public string name, usage, desc; public Action<string[]> run; }
        static readonly Dictionary<string, Command> commands = new Dictionary<string, Command>();
        static readonly List<string> log = new List<string>();
        static DevConsole instance;

        readonly List<string> history = new List<string>();
        int historyIndex;
        string input = "";
        Vector2 scroll;
        bool focus, cursorWasLocked;
        GUIStyle logStyle, inputStyle; Texture2D bg;

        /// Add a console command. usage is shown in help, e.g. "sanity <0-100>".
        public static void Register(string usage, string description, Action<string[]> run)
        {
            string name = usage.Split(' ')[0].ToLowerInvariant();
            commands[name] = new Command { name = name, usage = usage, desc = description, run = run };
        }

        public static void Print(string line)
        {
            log.Add(line);
            if (log.Count > 300) log.RemoveAt(0);
            if (instance != null) instance.scroll.y = float.MaxValue;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { IsOpen = false; commands.Clear(); log.Clear(); instance = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (instance != null) return;
            var go = new GameObject("Dev Console");
            DontDestroyOnLoad(go);
            go.AddComponent<DevConsole>();
        }

        void Awake()
        {
            instance = this;
            RegisterBuiltIns();
            Print("Dev console. Type 'help'.");
        }

        void Update()
        {
            useGUILayout = IsOpen;   // no IMGUI layout pass (and its garbage) while the console is closed
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.backquoteKey.wasPressedThisFrame) SetOpen(!IsOpen);
            else if (IsOpen && kb.escapeKey.wasPressedThisFrame) SetOpen(false);
        }

        void SetOpen(bool open)
        {
            if (open == IsOpen) return;
            IsOpen = open;
            if (open)
            {
                cursorWasLocked = Cursor.lockState == CursorLockMode.Locked;
                PlayerController.LockCursor(false);
                input = ""; focus = true; historyIndex = history.Count;
            }
            else { closedFrame = Time.frameCount; if (cursorWasLocked) PlayerController.LockCursor(true); }
        }

        void OnGUI()
        {
            if (!IsOpen) return;
            if (bg == null)
            {
                bg = new Texture2D(1, 1); bg.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.85f)); bg.Apply();
                logStyle = new GUIStyle(GUI.skin.label) { font = GameAssets.GameFont, fontSize = 14, richText = false, wordWrap = true };
                logStyle.normal.textColor = new Color(0.85f, 0.85f, 0.85f);
                inputStyle = new GUIStyle(GUI.skin.textField) { font = GameAssets.GameFont, fontSize = 16 };
                inputStyle.normal.textColor = inputStyle.focused.textColor = Color.white;
            }

            var e = Event.current;
            // the toggle key also types a character; swallow it
            if (e.type == EventType.KeyDown && (e.character == '^' || e.character == '`' || e.character == '~' || e.keyCode == KeyCode.BackQuote)) { e.Use(); return; }
            if (e.type == EventType.KeyDown && GUI.GetNameOfFocusedControl() == "console")
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { Submit(); e.Use(); }
                else if (e.keyCode == KeyCode.UpArrow) { Browse(-1); e.Use(); }
                else if (e.keyCode == KeyCode.DownArrow) { Browse(1); e.Use(); }
                else if (e.keyCode == KeyCode.Tab) { Complete(); e.Use(); }
            }

            float h = Mathf.Min(Screen.height * 0.45f, 420f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, h), bg);
            GUILayout.BeginArea(new Rect(10, 8, Screen.width - 20, h - 16));
            scroll = GUILayout.BeginScrollView(scroll);
            foreach (var line in log) GUILayout.Label(line, logStyle);
            GUILayout.EndScrollView();
            GUI.SetNextControlName("console");
            input = GUILayout.TextField(input, inputStyle);
            GUILayout.EndArea();
            if (focus) { GUI.FocusControl("console"); focus = false; }
        }

        void Submit()
        {
            string line = input.Trim(); input = "";
            if (line.Length == 0) return;
            history.Add(line); historyIndex = history.Count;
            Print("> " + line);
            Execute(line);
        }

        public static void Execute(string line)
        {
            var parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return;
            if (!commands.TryGetValue(parts[0].ToLowerInvariant(), out var c)) { Print($"Unknown command '{parts[0]}'. Type 'help'."); return; }
            try { c.run(parts.Skip(1).ToArray()); }
            catch (Exception ex) { Print("Error: " + ex.Message); Debug.LogException(ex); }
        }

        void Browse(int dir)
        {
            if (history.Count == 0) return;
            historyIndex = Mathf.Clamp(historyIndex + dir, 0, history.Count);
            input = historyIndex < history.Count ? history[historyIndex] : "";
            MoveCaretToEnd();
        }

        void Complete()
        {
            string w = input.TrimStart().ToLowerInvariant();
            if (w.Contains(' ')) return;
            var hits = commands.Keys.Where(k => k.StartsWith(w)).OrderBy(k => k).ToList();
            if (hits.Count == 1) { input = hits[0] + " "; MoveCaretToEnd(); }
            else if (hits.Count > 1) Print(string.Join("  ", hits));
        }

        void MoveCaretToEnd()
        {
            var te = (TextEditor)GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl);
            if (te != null) { te.text = input; te.MoveTextEnd(); }
        }

        // ================================================================ built-in commands

        static float ArgF(string[] a, int i, float min, float max)
        {
            if (a.Length <= i || !float.TryParse(a[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v))
                throw new Exception("needs a number");
            return Mathf.Clamp(v, min, max);
        }

        static void RegisterBuiltIns()
        {
            Register("help", "List commands", a =>
            {
                foreach (var c in commands.Values.OrderBy(c => c.name)) Print($"{c.usage,-34} {c.desc}");
            });
            Register("clear", "Clear the console", a => log.Clear());

            Register("hud", "Toggle the debug overlay", a =>
            {
                var hud = FindAnyObjectByType<HUD>(); if (hud == null) { Print("No HUD."); return; }
                hud.showDebug = !hud.showDebug; Print("Debug overlay " + (hud.showDebug ? "on" : "off"));
            });
            Register("ps1", "Toggle the PS1 look", a =>
            {
                var c = PS1Camera.Instance; if (c == null) { Print("No PS1Camera."); return; }
                c.SetPS1(!c.ps1Enabled); Print("PS1 look " + (c.ps1Enabled ? "on" : "off"));
            });

            // ---- stalker
            Register("spawn [glimpse|deeper|emerge|waiting|shadow|echo]", "Force an encounter (no type = random at the nearest spawn point out of view)", a =>
            {
                var d = StalkerDirector.Instance; if (d == null) { Print("No StalkerDirector."); return; }
                EncounterType? t = null;
                if (a.Length > 0)
                {
                    string w = a[0].ToLowerInvariant();
                    if (w == "waiting" || w == "wait") w = "WaitAhead";
                    if (!Enum.TryParse(w, true, out EncounterType et) || et == EncounterType.None || et == EncounterType.Scripted) { Print("Types: glimpse, deeper, emerge, waiting, shadow, echo"); return; }
                    t = et;
                }
                Print(d.Force(t) ? $"Spawned: {d.LastType}" : "No alley out of view in range.");
            });
            Register("chase", "Make the stalker chase you now", a =>
            {
                var s = StalkerAI.Instance; if (s == null) { Print("No stalker."); return; }
                s.ForceChase(); Print("Chase.");
            });
            Register("die", "Get caught now: plays the death (stab, blood pool, game over)", a =>
            {
                var g = GameSession.Instance; if (g == null) { Print("No game session in this scene."); return; }
                g.Die(); Print("Caught.");
            });
            Register("despawn", "Remove the stalker", a =>
            {
                var s = StalkerAI.Instance; if (s == null) { Print("No stalker."); return; }
                s.Despawn(); Print("Despawned.");
            });
            Register("stalker", "Show the stalker's state", a =>
            {
                var s = StalkerAI.Instance; if (s == null) { Print("No stalker."); return; }
                Print($"State {s.State}, encounter {s.Encounter}, seen {s.IsSeen}, distance {s.DistanceToPlayer:0.0} m, last give-up roll: {s.LastGiveUpRoll}");
            });
            Register("reset", "Reset the scripted (first) encounter and the 'first encounter done' lock on everything else", a =>
            {
                int n = 0; foreach (var e in FindObjectsByType<ScriptedEncounter>()) { e.ResetEncounter(); n++; }
                StalkerDirector.Instance?.ResetPity();
                Print($"Reset {n} scripted encounter(s). First encounter done: {ScriptedEncounter.FirstEncounterDone}");
            });
            Register("hello", "Play the 'say hello' subtitles (\"Hello?\" ... \"...\")", a => { SayHello.Play(); Print("Hello?"); });
            Register("say <text>", "Show a subtitle line", a => { if (a.Length == 0) { Print("say <text>"); return; } Subtitles.Say(string.Join(" ", a), 2.5f); });
            Register("first [done|place]", "Is the first encounter done (everything else waits for it)? 'first done' unlocks it, 'first place' puts him ahead of you on your route now", a =>
            {
                if (a.Length > 0 && a[0].ToLowerInvariant() == "done") { foreach (var e in FindObjectsByType<ScriptedEncounter>()) e.enabled = false; }
                if (a.Length > 0 && a[0].ToLowerInvariant() == "place")
                {
                    foreach (var e in FindObjectsByType<ScriptedEncounter>()) Print(e.PlaceAhead() ? $"Placed at {e.transform.position}" : "No spot found ahead (see Console).");
                    return;
                }
                Print($"First encounter done: {ScriptedEncounter.FirstEncounterDone}");
            });
            Register("director [on|off]", "Print the director's state (cooldown, ready spawn points, last rolls), or turn it on/off", a =>
            {
                var d = StalkerDirector.Instance; if (d == null) { Print("No StalkerDirector."); return; }
                if (a.Length > 0) { d.directorEnabled = a[0].ToLowerInvariant() == "on"; Print("Director " + (d.directorEnabled ? "on" : "off")); return; }
                Print(d.StatusLine());
                foreach (var r in d.RecentRolls) Print("  roll " + r);
            });
            Register("spawnpoints", "Show/hide all stalker spawn points on screen (green = ready to roll now, grey = why not)", a =>
            {
                StalkerDirector.ShowPoints = !StalkerDirector.ShowPoints;
                var d = StalkerDirector.Instance;
                Print($"Spawn point markers {(StalkerDirector.ShowPoints ? "on" : "off")} ({(d != null ? d.PointCount : 0)} points)");
            });
            Register("gpsghost", "Flash the second dot behind you on the phone map now (raise the phone with Tab first)", a =>
            {
                var m = FindAnyObjectByType<PhoneMap>(); if (m == null) { Print("No PhoneMap."); return; }
                m.TriggerGhost(); Print("Second dot flashed (only visible if the phone is up).");
            });
            Register("lampcamp", "Kill the lamp you stand under (or the nearest) now: lamp dies, he appears at the edge of the dark", a =>
            {
                var lc = FindAnyObjectByType<LampCamp>(); if (lc == null) { Print("No LampCamp (needs a StalkerDirector)."); return; }
                Print(lc.Force());
            });
            Register("jumpscare [0-1]", "Play the jumpscare screen effect (red, extreme glitch) without a stinger", a =>
            {
                JumpscareFX.Trigger(a.Length > 0 ? ArgF(a, 0, 0f, 1f) : 1f); Print("Jumpscare.");
            });
            Register("cigs <n>", "Set how many cigarettes you have", a =>
            {
                var p = PlayerController.Instance; var s = p != null ? p.GetComponent<Smoking>() : null;
                if (s == null) { Print("No Smoking."); return; }
                s.cigarettes = Mathf.Clamp(Mathf.RoundToInt(ArgF(a, 0, 0f, 999f)), 0, Mathf.Max(s.maxCigarettes, 999)); Print($"Cigarettes {s.cigarettes}");
            });
            Register("machines [tp]", "List cigarette machines (distance, stock); 'machines tp' teleports you in front of the nearest", a =>
            {
                var p = PlayerController.Instance;
                if (CigaretteMachine.All.Count == 0) { Print("No cigarette machines in this scene."); return; }
                CigaretteMachine near = null; float nd = float.MaxValue;
                foreach (var m in CigaretteMachine.All)
                {
                    float d = p != null ? Vector3.Distance(p.transform.position, m.transform.position) : 0f;
                    Print($"  {m.transform.position:F0}  {d:0} m  stock {m.stock}{(m.Seen ? "  (seen)" : "")}");
                    if (d < nd) { nd = d; near = m; }
                }
                if (a.Length > 0 && a[0] == "tp" && p != null && near != null)
                {
                    var t = near.transform;
                    p.Teleport(t.position + t.forward * 1.3f + Vector3.up * 0.3f, Quaternion.LookRotation(-t.forward));
                    Print("Teleported to the nearest machine.");
                }
            });
            Register("stinger", "Play a random stinger", a =>
            {
                var s = StalkerAI.Instance; if (s == null) { Print("No stalker."); return; }
                s.PlayStinger();
            });

            // ---- player
            Register("sanity <0-100>", "Set sanity", a =>
            {
                var p = PlayerController.Instance; var s = p != null ? p.GetComponent<Sanity>() : null;
                if (s == null) { Print("No Sanity."); return; }
                float v = ArgF(a, 0, 0f, Sanity.MaxValue); s.Add(v - s.Value); Print($"Sanity {s.Value:0}");
            });
            Register("stamina <0-100>", "Set stamina", a =>
            {
                var p = PlayerController.Instance; var s = p != null ? p.GetComponent<Stamina>() : null;
                if (s == null) { Print("No Stamina."); return; }
                s.Set(ArgF(a, 0, 0f, 1000f)); Print($"Stamina {s.Current:0}");
            });
            Register("tp <x> <y> <z>", "Teleport the player", a =>
            {
                var p = PlayerController.Instance; if (p == null) { Print("No player."); return; }
                var pos = new Vector3(ArgF(a, 0, -1e5f, 1e5f), ArgF(a, 1, -1e5f, 1e5f), ArgF(a, 2, -1e5f, 1e5f));
                p.Teleport(pos, p.transform.rotation); Print($"Teleported to {pos}");
            });
            Register("pos", "Print the player's position", a =>
            {
                var p = PlayerController.Instance; if (p == null) { Print("No player."); return; }
                var v = p.transform.position; Print($"{v.x:0.00} {v.y:0.00} {v.z:0.00}");
            });

            // ---- music / time / scene
            Register("music [pre|post]", "Show the music state, or set whether you have outrun him yet", a =>
            {
                if (a.Length > 0)
                {
                    string m = a[0].ToLowerInvariant();
                    if (m == "pre") MusicDirector.SetEscaped(false);
                    else if (m == "post") MusicDirector.SetEscaped(true);
                    else { Print("Use: music pre | music post   (chase music follows the stalker; use 'chase')"); return; }
                }
                var md = MusicDirector.Instance;
                Print($"Music {(md != null ? md.State.ToString() : "none")}, outrun him yet: {MusicDirector.HasEscaped}");
            });
            Register("quality [low|medium|high]", "Set the quality preset (low = potato), or show the current one", a =>
            {
                if (a.Length > 0)
                {
                    string q = a[0].ToLowerInvariant();
                    var lv = q.StartsWith("l") || q == "potato" ? GameQuality.Level.Low : q.StartsWith("m") ? GameQuality.Level.Medium : GameQuality.Level.High;
                    GameQuality.Apply(lv);
                }
                Print($"Quality {GameQuality.Current}");
            });
            Register("fps", "Print frame stats (FPS, frame time, main thread, draw calls, GC)", a => Print(PerfStats.Line()));
            Register("timescale <n>", "Set game speed (1 = normal)", a => { Time.timeScale = ArgF(a, 0, 0f, 10f); Print($"Time scale {Time.timeScale}"); });
            Register("reload", "Reload the current scene", a =>
            {
                Time.timeScale = 1f; instance?.SetOpen(false);
                var sc = SceneManager.GetActiveScene();
#if UNITY_EDITOR
                UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(sc.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
                SceneManager.LoadScene(sc.buildIndex);
#endif
            });
        }
#endif
    }
}

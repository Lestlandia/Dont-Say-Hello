using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace DontSayHello
{
    /// Developer console. Off by default: Options > "Developer console" turns it on, then the Console key
    /// (Options > Controls, X by default) opens / closes it. Editor and development builds also open it with the
    /// key left of 1 (^ / `), setting or not. Esc closes it too.
    /// While it is open the game is paused (time and world audio) and the player doesn't move, look or interact.
    /// Other scripts add commands with DevConsole.Register("name", "description", args => { ... }).
    /// Drawn as crisp pixel art (PixelCanvas, game font, greyscale) to match the HUD.
    public class DevConsole : MonoBehaviour
    {
        public static bool IsOpen { get; private set; }
        static int closedFrame = -1;
        /// True while open and on the frame it closed (so the Esc that closes it doesn't also free the mouse).
        public static bool BlocksInput => IsOpen || Time.frameCount == closedFrame;

        const string EnabledPref = "dsh_console";
        static int enabled = -1;
        /// Options > Developer console (saved). Off: the Console key does nothing.
        public static bool Enabled
        {
            get { if (enabled < 0) { try { enabled = PlayerPrefs.GetInt(EnabledPref, 0); } catch { enabled = 0; } } return enabled == 1; }
            set { enabled = value ? 1 : 0; try { PlayerPrefs.SetInt(EnabledPref, enabled); } catch { } if (!value && instance != null) instance.SetOpen(false); }
        }

        public enum Kind : byte { Output, Echo, Error }
        public struct Line { public string text; public Kind kind; public Line(string t, Kind k) { text = t; kind = k; } }

        class Command { public string name, usage, desc; public Action<string[]> run; }
        static readonly Dictionary<string, Command> commands = new Dictionary<string, Command>();
        static readonly List<Line> log = new List<Line>();
        static DevConsole instance;
        static bool dirty = true;

        readonly List<string> history = new List<string>();
        int historyIndex, caret, scrollRows, openFrame, lastScreenW, lastScreenH;
        string input = "";
        bool cursorWasLocked, lastBlink, pausedTime, savedAudioPause;
        float savedTimeScale = 1f;
        readonly PixelCanvas canvas = new PixelCanvas();

        /// Add a console command. usage is shown in help, e.g. "sanity <0-100>".
        public static void Register(string usage, string description, Action<string[]> run)
        {
            string name = usage.Split(' ')[0].ToLowerInvariant();
            commands[name] = new Command { name = name, usage = usage, desc = description, run = run };
        }

        public static void Print(string line) => Add(line, Kind.Output);
        /// Shown inverted (black on a light bar) with a "!" in front.
        public static void PrintError(string line) => Add(line, Kind.Error);

        static void Add(string line, Kind kind)
        {
            foreach (var part in (line ?? "").Replace("\r", "").Split('\n')) log.Add(new Line(part, kind));
            while (log.Count > 400) log.RemoveAt(0);
            if (instance != null) instance.scrollRows = 0;
            dirty = true;
        }

        /// Closes the console (for commands that start a sequence: die, blackout, reload).
        public static void Close() { if (instance != null) instance.SetOpen(false); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { IsOpen = false; commands.Clear(); log.Clear(); instance = null; enabled = -1; dirty = true; }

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
            useGUILayout = false;   // everything is drawn by hand: no IMGUI layout pass
            RegisterBuiltIns();
            Print("Type 'help' for the commands.  Tab completes, Up / Down = history, PgUp / PgDn scrolls, Esc closes.");
        }

        void OnDestroy() { if (IsOpen) SetOpen(false); }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            bool devKey = false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            devKey = kb.backquoteKey.wasPressedThisFrame;
#endif
            bool key = Enabled && Controls.PressedAnyState(Controls.Act.Console);
            if (!IsOpen)
            {
                bool typing = GUIUtility.keyboardControl != 0;   // a text field (seed entry) has the keys
                if ((devKey || (key && !typing)) && !Controls.Rebinding && Time.frameCount - Controls.LastRebindEndFrame > 1) SetOpen(true);
                return;
            }
            if (Time.frameCount <= openFrame) return;
            // a letter key only closes an empty line (so it can still be typed); Esc / ^ always close
            bool letterKey = Controls.KeyName(Controls.Act.Console).Length == 1;
            if (kb.escapeKey.wasPressedThisFrame || devKey || (key && (!letterKey || input.Length == 0))) { SetOpen(false); return; }
            var mouse = Mouse.current;
            if (mouse != null)
            {
                float wheel = mouse.scroll.ReadValue().y;
                if (wheel != 0f) Scroll(wheel > 0f ? 3 : -3);
            }
        }

        void SetOpen(bool open)
        {
            if (open == IsOpen) return;
            IsOpen = open;
            dirty = true;
            if (open)
            {
                openFrame = Time.frameCount;
                cursorWasLocked = Cursor.lockState == CursorLockMode.Locked;
                PlayerController.LockCursor(false);
                Cursor.visible = true;
                input = ""; caret = 0; historyIndex = history.Count; scrollRows = 0;
                // pause: game time and world audio stop while you type (UI sounds and stingers ignore the listener pause)
                savedTimeScale = Time.timeScale; savedAudioPause = AudioListener.pause;
                pausedTime = true; Time.timeScale = 0f; AudioListener.pause = true;
            }
            else
            {
                closedFrame = Time.frameCount;
                if (pausedTime) { pausedTime = false; Time.timeScale = savedTimeScale; AudioListener.pause = savedAudioPause; }
                if (cursorWasLocked) PlayerController.LockCursor(true);
            }
        }

        // ---------------------------------------------------------------- input (IMGUI key events: OS key repeat for free)

        void OnGUI()
        {
            if (!IsOpen) return;
            var e = Event.current;
            int k = PixelCanvas.Scale;
            float panelH = PanelHeight(Screen.height / k) * k;
            if (e.type == EventType.KeyDown) { HandleKey(e); e.Use(); return; }
            if (e.isMouse && e.mousePosition.y < panelH) { e.Use(); return; }   // clicks on the console don't reach a menu below
            if (e.type != EventType.Repaint) return;

            GUI.depth = -2000;
            bool blink = (Time.unscaledTime % 1.06f) < 0.53f;
            int w = Mathf.CeilToInt(Screen.width / (float)k), h = PanelHeight(Screen.height / k);
            if (dirty || blink != lastBlink || Screen.width != lastScreenW || Screen.height != lastScreenH)
            {
                dirty = false; lastBlink = blink; lastScreenW = Screen.width; lastScreenH = Screen.height;
                canvas.Resize(w, h);
                scrollRows = Paint(canvas, log, input, caret, scrollRows, blink);
                canvas.Apply();
            }
            canvas.Draw(0, 0, k);
        }

        void HandleKey(Event e)
        {
            dirty = true;
            switch (e.keyCode)
            {
                case KeyCode.Return: case KeyCode.KeypadEnter: Submit(); return;
                case KeyCode.UpArrow: Browse(-1); return;
                case KeyCode.DownArrow: Browse(1); return;
                case KeyCode.Tab: Complete(); return;
                case KeyCode.PageUp: Scroll(8); return;
                case KeyCode.PageDown: Scroll(-8); return;
                case KeyCode.LeftArrow: caret = Mathf.Max(0, caret - 1); return;
                case KeyCode.RightArrow: caret = Mathf.Min(input.Length, caret + 1); return;
                case KeyCode.Home: caret = 0; return;
                case KeyCode.End: caret = input.Length; return;
                case KeyCode.Backspace: if (caret > 0) { input = input.Remove(caret - 1, 1); caret--; } return;
                case KeyCode.Delete: if (caret < input.Length) input = input.Remove(caret, 1); return;
            }
            char ch = e.character;
            if (ch < 32 || ch == 127) return;
            if (Time.frameCount <= openFrame + 1) return;            // the key that opened it also types its letter
            if (ch == '^' || ch == '`' || ch == '~') return;          // dev toggle key
            if (input.Length >= 160) return;
            input = input.Insert(caret, ch.ToString()); caret++;
        }

        void Scroll(int rows) { scrollRows = Mathf.Max(0, scrollRows + rows); dirty = true; }

        void Submit()
        {
            string line = input.Trim(); input = ""; caret = 0;
            if (line.Length == 0) return;
            history.Add(line); historyIndex = history.Count;
            Add(line, Kind.Echo);
            Execute(line);
        }

        public static void Execute(string line)
        {
            var parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return;
            string cmdName = parts[0].ToLowerInvariant();
            if (cmdName == "hud") cmdName = "dbg";   // old name of the debug HUD command
            if (!commands.TryGetValue(cmdName, out var c)) { PrintError($"Unknown command '{parts[0]}'. Type 'help'."); return; }
            try { c.run(parts.Skip(1).ToArray()); }
            catch (Exception ex) { PrintError(ex.Message); Debug.LogException(ex); }
        }

        void Browse(int dir)
        {
            if (history.Count == 0) return;
            historyIndex = Mathf.Clamp(historyIndex + dir, 0, history.Count);
            input = historyIndex < history.Count ? history[historyIndex] : "";
            caret = input.Length;
        }

        void Complete()
        {
            string w = input.TrimStart().ToLowerInvariant();
            if (w.Contains(' ')) return;
            var hits = commands.Keys.Where(c => c.StartsWith(w)).OrderBy(c => c).ToList();
            if (hits.Count == 1) { input = hits[0] + " "; caret = input.Length; }
            else if (hits.Count > 1) Print(string.Join("  ", hits));
        }

        // ---------------------------------------------------------------- drawing

        /// Panel height in art pixels for a screen this many art pixels tall: about half the screen.
        public static int PanelHeight(int screenArtH) => Mathf.Clamp(screenArtH / 2, 70, 260);

        static readonly List<string> rowText = new List<string>();
        static readonly List<Kind> rowKind = new List<Kind>();
        static readonly List<string> wrapTmp = new List<string>();

        /// Draws the whole console into c (already sized). Returns the scroll offset clamped to the log.
        /// Static so the look can be rendered off-screen for previews.
        public static int Paint(PixelCanvas c, IReadOnlyList<Line> lines, string input, int caret, int scroll, bool cursorOn)
        {
            const int M = 4, Pad = 5, LH = PixelCanvas.LineH;
            c.Clear();
            int px = M, py = M, pw = c.W - 2 * M, ph = c.H - 2 * M;
            c.Panel(px, py, pw, ph);
            int x0 = px + Pad, x1 = px + pw - Pad, textW = x1 - x0;

            // header
            int hy = py + 4;
            c.Text("DON'T SAY HELLO // CONSOLE", x0, hy, PixelCanvas.Bright);
            string ver = "beta " + Application.version;
            c.Text(ver, x1 - PixelFont.Width(ver), hy, PixelCanvas.Dim);
            c.Fill(px + 2, hy + LH + 1, pw - 4, 1, PixelCanvas.Rule);

            // input row
            int iy = py + ph - 4 - LH + 1;
            c.Fill(px + 2, iy - 4, pw - 4, 1, PixelCanvas.Rule);
            int ix = c.Text(">", x0, iy, PixelCanvas.Dim) + 3;
            int fieldW = x1 - ix - 5;
            int start = 0;
            while (start < caret && PixelFont.Width(input.Substring(start, caret - start)) > fieldW) start++;
            string shown = input.Substring(start);
            while (shown.Length > 0 && PixelFont.Width(shown) > fieldW + 4) shown = shown.Substring(0, shown.Length - 1);
            c.Text(shown, ix, iy, PixelCanvas.Bright);
            if (cursorOn)
            {
                int cx = ix + (caret > start ? PixelFont.Width(input.Substring(start, caret - start)) + 1 : 0);
                c.Fill(cx, iy, 4, 7, PixelCanvas.Bright);
                if (caret < input.Length && caret >= start)   // the letter under the block, inverted
                    c.Text(input[caret].ToString(), cx, iy, PixelCanvas.Ink);
            }

            // log, newest at the bottom
            rowText.Clear(); rowKind.Clear();
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                int indent = l.kind == Kind.Output ? 0 : 8;
                wrapTmp.Clear(); PixelCanvas.Wrap(l.text, textW - indent - 4, wrapTmp);
                for (int r = 0; r < wrapTmp.Count; r++) { rowText.Add(wrapTmp[r]); rowKind.Add(r == 0 || l.kind == Kind.Output ? l.kind : l.kind == Kind.Error ? ErrorTail : EchoTail); }
            }
            int top = hy + LH + 5, bottom = iy - 7;
            int visible = Mathf.Max(1, (bottom - top + 2) / LH);
            scroll = Mathf.Clamp(scroll, 0, Mathf.Max(0, rowText.Count - visible));
            int last = rowText.Count - 1 - scroll;
            int y = bottom - LH + 2;
            for (int r = last; r >= 0 && y >= top; r--, y -= LH)
            {
                string t = rowText[r]; var kind = rowKind[r];
                switch (kind)
                {
                    case Kind.Echo: c.Text(">", x0, y, PixelCanvas.Dim); c.Text(t, x0 + 8, y, PixelCanvas.Bright); break;
                    case Kind.Error:
                    case ErrorTail:   // inverted: black on a light bar, "!" on the first row
                        c.Fill(x0 - 1, y - 1, PixelFont.Width(t) + 11, LH - 1, PixelCanvas.Normal);
                        if (kind == Kind.Error) c.Text("!", x0 + 2, y, PixelCanvas.Ink);
                        c.Text(t, x0 + 8, y, PixelCanvas.Ink);
                        break;
                    case EchoTail: c.Text(t, x0 + 8, y, PixelCanvas.Bright); break;
                    default: c.Text(t, x0, y, PixelCanvas.Normal); break;
                }
            }
            if (scroll > 0)
            {
                string more = $"{scroll} more below  (PgDn)";
                int mw = PixelFont.Width(more) + 6;
                c.Fill(x1 - mw, bottom - LH + 1, mw, LH - 1, PixelCanvas.PanelBg);
                c.Text(more, x1 - mw + 3, bottom - LH + 2, PixelCanvas.Dim);
            }
            return scroll;
        }

        const Kind ErrorTail = (Kind)98, EchoTail = (Kind)99;   // wrapped rows of an error / an echoed command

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

            System.Action<string[]> toggleDebug = a =>
            {
                var hud = FindAnyObjectByType<HUD>(); if (hud == null) { PrintError("No HUD."); return; }
                hud.showDebug = !hud.showDebug; Print("Debug overlay " + (hud.showDebug ? "on" : "off"));
            };
            Register("dbg", "Toggle the debug HUD", toggleDebug);   // 'hud' still works (quiet alias, not in help)
            Register("ps1", "Toggle the PS1 look", a =>
            {
                var c = PS1Camera.Instance; if (c == null) { PrintError("No PS1Camera."); return; }
                c.SetPS1(!c.ps1Enabled); Print("PS1 look " + (c.ps1Enabled ? "on" : "off"));
            });

            // ---- stalker
            Register("spawn [deeper|emerge|waiting|shadow|echo|stepout|behind|car]", "Force an encounter (no type = random at the nearest spawn point out of view); car = send the car", a =>
            {
                if (a.Length > 0 && a[0].ToLowerInvariant() == "car")
                {
                    if (CarEvent.Instance == null) { PrintError("No car event in this scene."); return; }
                    string r = CarEvent.Instance.ForceSpawn(); if (r.StartsWith("Car:")) Print(r); else PrintError(r); return;
                }
                var d = StalkerDirector.Instance; if (d == null) { PrintError("No StalkerDirector."); return; }
                EncounterType? t = null;
                if (a.Length > 0)
                {
                    string w = a[0].ToLowerInvariant();
                    if (w == "waiting" || w == "wait") w = "WaitAhead";
                    if (w == "behind" || w == "shoulder" || w == "rightbehind") w = "RightBehind";
                    if (!Enum.TryParse(w, true, out EncounterType et) || et == EncounterType.None || et == EncounterType.Scripted
                        || et == EncounterType.Glimpse) { PrintError("Types: deeper, emerge, waiting, shadow, echo, stepout, behind"); return; }   // GLIMPSE disabled (Alexander, Dec 10)
                    t = et;
                }
                Print(d.Force(t) ? (t == EncounterType.RightBehind ? "Right Behind armed: walk, then look back." : $"Spawned: {d.LastType}") : "No alley out of view in range.");
            });
            Register("chase", "Make the stalker chase you now", a =>
            {
                var s = StalkerAI.Instance; if (s == null) { PrintError("No stalker."); return; }
                s.ForceChase(); Print("Chase.");
            });
            Register("die", "Get caught now: plays the death (stab, blood pool, game over)", a =>
            {
                var g = GameSession.Instance; if (g == null) { PrintError("No game session in this scene."); return; }
                Close(); g.Die(); Print("Caught.");
            });
            Register("despawn", "Remove the stalker", a =>
            {
                var s = StalkerAI.Instance; if (s == null) { PrintError("No stalker."); return; }
                s.Despawn(); Print("Despawned.");
            });
            Register("stalker", "Show the stalker's state", a =>
            {
                var s = StalkerAI.Instance; if (s == null) { PrintError("No stalker."); return; }
                Print($"State {s.State}, encounter {s.Encounter}, seen {s.IsSeen}, distance {s.DistanceToPlayer:0.0} m, last give-up roll: {s.LastGiveUpRoll}");
            });
            Register("reset", "Reset the scripted (first) encounter and the 'first encounter done' lock on everything else", a =>
            {
                int n = 0; foreach (var e in FindObjectsByType<ScriptedEncounter>()) { e.ResetEncounter(); n++; }
                RunState.FirstChaseStarted = false;
                StalkerDirector.Instance?.ResetPity();
                Print($"Reset {n} scripted encounter(s). First encounter done: {ScriptedEncounter.FirstEncounterDone}");
            });
            Register("hello", "Play the 'say hello' subtitles (\"Hello?\" ... \"...\")", a => { SayHello.Play(); Print("Hello?"); });
            Register("say <text>", "Show a subtitle line", a => { if (a.Length == 0) { PrintError("say <text>"); return; } Subtitles.Say(string.Join(" ", a), 2.5f); });
            Register("first [done|place]", "Is the first encounter done (everything else waits for it)? 'first done' unlocks it, 'first place' puts him ahead of you on your route now", a =>
            {
                if (a.Length > 0 && a[0].ToLowerInvariant() == "done") { foreach (var e in FindObjectsByType<ScriptedEncounter>()) e.enabled = false; RunState.FirstChaseStarted = true; }
                if (a.Length > 0 && a[0].ToLowerInvariant() == "place")
                {
                    foreach (var e in FindObjectsByType<ScriptedEncounter>()) Print(e.PlaceAhead() ? $"Placed at {e.transform.position}" : "No spot found ahead (see Console).");
                    return;
                }
                Print($"First encounter done: {ScriptedEncounter.FirstEncounterDone}, first chase started: {RunState.FirstChaseStarted}");
            });
            Register("unlock_postchase", "Jump to the state right after the first escaped chase: first encounter done, music post-chase, everything unlocked (no chase, sanity/cigs untouched)", a =>
            {
                foreach (var e in FindObjectsByType<ScriptedEncounter>()) e.enabled = false;   // not placed any more; releases the gating
                RunState.FirstChaseStarted = true;      // director, Right Behind, Echo, lamp camping, ghost dot, rare events, blackouts, car
                MusicDirector.SetEscaped(true);         // idle_postchase
                StalkerAI.MarkSpottedOnce();            // the 'first sighting is silent' rule is used up
                Print("Post-chase state: first encounter done, first chase counted as escaped, music post-chase, all events unlocked.");
                HUD.Log("Console: unlock_postchase (all events unlocked)");
            });
            Register("director [on|off]", "Print the director's state (cooldown, ready spawn points, last rolls), or turn it on/off", a =>
            {
                var d = StalkerDirector.Instance; if (d == null) { PrintError("No StalkerDirector."); return; }
                if (a.Length > 0) { d.directorEnabled = a[0].ToLowerInvariant() == "on"; Print("Director " + (d.directorEnabled ? "on" : "off")); return; }
                Print(d.StatusLine());
                foreach (var r in d.RecentRolls) Print("  roll " + r);
                bool any = false;
                foreach (var r in d.RejectionLines()) { if (!any) Print("Rejections / fallbacks this run:"); any = true; Print("  " + r); }
                if (!any) Print("No rejections yet.");
            });
            Register("spawnpoints", "Show/hide all stalker spawn points on screen (green = ready to roll now, grey = why not)", a =>
            {
                StalkerDirector.ShowPoints = !StalkerDirector.ShowPoints;
                var d = StalkerDirector.Instance;
                Print($"Spawn point markers {(StalkerDirector.ShowPoints ? "on" : "off")} ({(d != null ? d.PointCount : 0)} points)");
            });
            Register("gpsghost", "Flash the second dot behind you on the phone map now (raise the phone with Tab first)", a =>
            {
                var m = FindAnyObjectByType<PhoneMap>(); if (m == null) { PrintError("No PhoneMap."); return; }
                m.TriggerGhost(); Print("Second dot flashed (only visible if the phone is up).");
            });
            Register("lampcamp", "Kill the lamp you stand under (or the nearest) now: lamp dies, its pool drains sanity steeply", a =>
            {
                var lc = FindAnyObjectByType<LampCamp>(); if (lc == null) { PrintError("No LampCamp (needs a StalkerDirector)."); return; }
                Print(lc.Force());
            });
            Register("jumpscare [0-1]", "Play the jumpscare screen effect (red, extreme glitch) without a stinger", a =>
            {
                JumpscareFX.Trigger(a.Length > 0 ? ArgF(a, 0, 0f, 1f) : 1f); Print("Jumpscare.");
            });
            Register("cigs <n>", "Set how many cigarettes you have", a =>
            {
                var p = PlayerController.Instance; var s = p != null ? p.GetComponent<Smoking>() : null;
                if (s == null) { PrintError("No Smoking."); return; }
                s.cigarettes = Mathf.Clamp(Mathf.RoundToInt(ArgF(a, 0, 0f, 999f)), 0, Mathf.Max(s.maxCigarettes, 999)); Print($"Cigarettes {s.cigarettes}");
            });
            Register("machines [tp]", "List cigarette machines (distance, stock); 'machines tp' teleports you in front of the nearest", a =>
            {
                var p = PlayerController.Instance;
                if (CigaretteMachine.All.Count == 0) { PrintError("No cigarette machines in this scene."); return; }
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
                var s = StalkerAI.Instance; if (s == null) { PrintError("No stalker."); return; }
                s.PlayStinger();
            });

            // ---- player
            Register("sanity <0-100>", "Set sanity", a =>
            {
                var p = PlayerController.Instance; var s = p != null ? p.GetComponent<Sanity>() : null;
                if (s == null) { PrintError("No Sanity."); return; }
                float v = ArgF(a, 0, 0f, Sanity.MaxValue); s.Add(v - s.Value); Print($"Sanity {s.Value:0}");
            });
            Register("stamina <0-100>", "Set stamina", a =>
            {
                var p = PlayerController.Instance; var s = p != null ? p.GetComponent<Stamina>() : null;
                if (s == null) { PrintError("No Stamina."); return; }
                s.Set(ArgF(a, 0, 0f, 1000f)); Print($"Stamina {s.Current:0}");
            });
            Register("tp <x> <y> <z>", "Teleport the player", a =>
            {
                var p = PlayerController.Instance; if (p == null) { PrintError("No player."); return; }
                var pos = new Vector3(ArgF(a, 0, -1e5f, 1e5f), ArgF(a, 1, -1e5f, 1e5f), ArgF(a, 2, -1e5f, 1e5f));
                p.Teleport(pos, p.transform.rotation); Print($"Teleported to {pos}");
            });
            Register("pos", "Print the player's position", a =>
            {
                var p = PlayerController.Instance; if (p == null) { PrintError("No player."); return; }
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
                    else { PrintError("Use: music pre | music post   (chase music follows the stalker; use 'chase')"); return; }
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
            Register("timescale <n>", "Set game speed (1 = normal; applies when the console closes)", a =>
            {
                float v = ArgF(a, 0, 0f, 10f);
                if (instance != null && instance.pausedTime) instance.savedTimeScale = v; else Time.timeScale = v;
                Print($"Time scale {v}");
            });
            Register("reload", "Reload the current scene", a =>
            {
                instance?.SetOpen(false); Time.timeScale = 1f;
                var sc = SceneManager.GetActiveScene();
#if UNITY_EDITOR
                UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(sc.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
                SceneManager.LoadScene(sc.buildIndex);
#endif
            });
        }
    }
}

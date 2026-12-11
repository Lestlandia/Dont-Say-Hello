using UnityEngine;

namespace DontSayHello
{
    /// Options pages (volume, sensitivity, quality, fullscreen, Controls), shared by the main menu and the pause menu.
    public static class OptionsMenu
    {
        static bool controls, display, resList;
        static float resScroll;
        public static void Open() { controls = false; display = false; resList = false; }

        /// Draws the current page; true when Back is pressed on the main options page.
        public static bool Draw()
        {
            if (controls)
            {
                if (MenuGUI.Back()) { controls = false; MenuGUI.ResetNav(); return false; }
                ControlsPage(); return false;
            }
            if (display && resList && !DisplaySettings.Pending)
            {
                if (MenuGUI.Back()) { resList = false; MenuGUI.ResetNav(); return false; }
                ResolutionList(); return false;
            }
            if (display)
            {
                if (MenuGUI.Back()) { if (DisplaySettings.Pending) DisplaySettings.Revert(); else { display = false; DisplaySettings.BeginEdit(); } MenuGUI.ResetNav(); return false; }
                DisplayPage(); return false;
            }
            if (MenuGUI.Back()) { GameSettings.Save(); MenuGUI.ResetNav(); return true; }
            return Options();
        }

        static bool Options()
        {
            Row(300, $"Volume  {Mathf.RoundToInt(GameSettings.Volume * 100)}%", d => GameSettings.Volume = Mathf.Clamp01(Mathf.Round((GameSettings.Volume + d * 0.1f) * 10f) / 10f));
            Row(350, $"Mouse sensitivity  {GameSettings.Sensitivity:0.0}x", d => GameSettings.Sensitivity = Mathf.Clamp(Mathf.Round((GameSettings.Sensitivity + d * 0.1f) * 10f) / 10f, 0.2f, 3f));
            Row(400, $"Quality  {GameQuality.Current}", d => GameQuality.Apply((GameQuality.Level)(((int)GameQuality.Current + d + 3) % 3)));
            Row(450, $"Developer console  {(DevConsole.Enabled ? $"on ({Controls.KeyName(Controls.Act.Console)})" : "off")}", d => DevConsole.Enabled = !DevConsole.Enabled);
            if (MenuGUI.Item(510, "Display")) { display = true; DisplaySettings.BeginEdit(); MenuGUI.ResetNav(); }
            if (MenuGUI.Item(570, "Controls")) { controls = true; MenuGUI.ResetNav(); }
            if (MenuGUI.Item(630, "Back")) { GameSettings.Save(); MenuGUI.ResetNav(); return true; }
            return false;
        }

        /// Resolution, display mode, VSync, FPS cap: applied at once and saved.
        static void DisplayPage()
        {
            if (DisplaySettings.Pending)
            {
                float left = DisplaySettings.RevertAt - Time.unscaledTime;
                if (left <= 0f) { DisplaySettings.Revert(); MenuGUI.ResetNav(); return; }
                MenuGUI.Centered(280, 40, "Keep these settings?", MenuGUI.Text.fontSize > 0 ? new GUIStyle(MenuGUI.Button) { hover = { textColor = MenuGUI.Button.normal.textColor } } : MenuGUI.Small);
                MenuGUI.Centered(325, 30, $"Reverting in {Mathf.CeilToInt(left)} s", MenuGUI.Small);
                if (MenuGUI.Item(380, "Keep")) { DisplaySettings.Keep(); MenuGUI.ResetNav(); }
                else if (MenuGUI.Item(440, "Revert")) { DisplaySettings.Revert(); MenuGUI.ResetNav(); }
                return;
            }
            // resolution and display mode are only picked here; Apply (below) changes the screen and asks once
            var res = DisplaySettings.SelectedSize;
            {   // Resolution: opens the list (only where the resolution does anything: Windowed, or exclusive fullscreen on Windows)
                float u = MenuGUI.U, w = 560f * u;
                string lbl = DisplaySettings.SelectedResolutionApplies ? $"Resolution  {res.x} x {res.y}{(res == DisplaySettings.Native ? " (native)" : "")}" : "Resolution  native (set in Windowed)";
                if (MenuGUI.Btn(new Rect(MenuGUI.CX - w * 0.5f, 280f * u, w, 44f * u), lbl, MenuGUI.Button) && DisplaySettings.SelectedResolutionApplies)
                    OpenResolutionList();
            }
            Row(330, $"Display  {DisplaySettings.ModeNames[(int)DisplaySettings.SelectedMode]}", DisplaySettings.StepMode);
            Row(380, $"VSync  {(DisplaySettings.VSync ? "on" : "off")}", d => DisplaySettings.ToggleVSync());
            int cap = DisplaySettings.Caps[DisplaySettings.Cap];
            Row(430, DisplaySettings.VSync ? "FPS cap  (VSync is on)" : $"FPS cap  {(cap == 0 ? "none" : cap.ToString())}", d => { if (!DisplaySettings.VSync) DisplaySettings.StepCap(d); });
            Row(480, $"Show FPS  {(DisplaySettings.ShowFps ? "on" : "off")}", d => DisplaySettings.ToggleFps());
            if (DisplaySettings.HasUnapplied)
            {
                if (MenuGUI.Item(540, "Apply")) { DisplaySettings.ApplySelected(); MenuGUI.ResetNav(); return; }
                if (MenuGUI.Item(600, "Back")) { display = false; DisplaySettings.BeginEdit(); MenuGUI.ResetNav(); }   // leaving drops what wasn't applied
            }
            else if (MenuGUI.Item(560, "Back")) { display = false; MenuGUI.ResetNav(); }
        }

        const float ListTop = 255f, ListRow = 40f; const int ListRows = 8;

        static void OpenResolutionList()
        {
            resList = true;
            var list = DisplaySettings.Sizes; int cur = Mathf.Max(0, list.IndexOf(DisplaySettings.SelectedSize));
            resScroll = Mathf.Clamp((cur - ListRows / 2) * ListRow, 0f, Mathf.Max(0, list.Count - ListRows) * ListRow);
            MenuGUI.ResetNav(cur);   // the key highlight starts on the resolution in use
        }

        /// The monitor's resolutions as a list: wheel / up-down scroll, click / Enter picks (applied at once, then
        /// "Keep these settings?" once), Esc / Back closes it without changing anything.
        static void ResolutionList()
        {
            float u = MenuGUI.U, w = 420f * u;
            MenuGUI.Centered(205, 40, "Resolution", MenuGUI.Text.fontSize > 0 ? new GUIStyle(MenuGUI.Button) { hover = { textColor = MenuGUI.Button.normal.textColor } } : MenuGUI.Small);
            var list = DisplaySettings.Sizes; var cur = DisplaySettings.Current;
            float maxScroll = Mathf.Max(0, list.Count - ListRows) * ListRow;
            var view = new Rect(0f, ListTop * u, Screen.width, ListRows * ListRow * u);
            if (Event.current.type == EventType.ScrollWheel && view.Contains(Event.current.mousePosition))
            {
                resScroll += Mathf.Sign(Event.current.delta.y) * ListRow; Event.current.Use();
            }
            resScroll = Mathf.Clamp(resScroll, 0f, maxScroll);
            int picked = -1;
            GUI.BeginGroup(view);   // clips the rows scrolled out of the list
            for (int i = 0; i < list.Count; i++)
            {
                float y = i * ListRow - resScroll;
                bool shown = y > -ListRow * 0.5f && y < (ListRows - 0.5f) * ListRow;
                var v = list[i];
                string lbl = $"{v.x} x {v.y}{(v == DisplaySettings.Native ? " (native)" : "")}";
                if (v == cur) lbl = "[ " + lbl + " ]";   // the one in use
                // rows out of view keep their place in the key order but sit off screen (no stray mouse clicks)
                var r = shown ? new Rect(MenuGUI.CX - w * 0.5f, y * u, w, ListRow * u) : new Rect(-10000f, 0f, w, ListRow * u);
                if (MenuGUI.Btn(r, lbl, MenuGUI.Button, soundId: "res")) picked = i;
                if (MenuGUI.LastHot && MenuGUI.KeyMode)
                {   // keep the key highlight in view
                    if (y < 0f) resScroll = i * ListRow;
                    else if (y > (ListRows - 1) * ListRow) resScroll = (i - ListRows + 1) * ListRow;
                }
            }
            GUI.EndGroup();
            if (maxScroll > 0f)
                MenuGUI.Centered(ListTop + ListRows * ListRow + 2f, 24, $"{(resScroll > 0f ? "^" : " ")}   {list.Count} resolutions   {(resScroll < maxScroll ? "v" : " ")}", MenuGUI.Small);
            if (picked >= 0) { resList = false; DisplaySettings.PickResolution(list[picked]); MenuGUI.ResetNav(); return; }
            if (MenuGUI.Item(ListTop + ListRows * ListRow + 34f, "Back")) { resList = false; MenuGUI.ResetNav(); }
        }

        /// Click an entry, press the new key (Esc cancels). A key already in use is swapped with it.
        static void ControlsPage()
        {
            float u = MenuGUI.U, w = 560f * u, h = 26f * u, x = (Screen.width - w) * 0.5f, y0 = 225f, step = 26f;   // 12 entries + Esc (+ ^ in dev builds) fit above Reset / Back (Back ends at 711 of 720)
            var st = new GUIStyle(MenuGUI.Button) { fontSize = Mathf.RoundToInt(22 * u) };
            var label = new GUIStyle(st) { alignment = TextAnchor.MiddleLeft, hover = { textColor = st.normal.textColor } };
            var key = new GUIStyle(st) { alignment = TextAnchor.MiddleRight };
            var fixedKey = new GUIStyle(label) { alignment = TextAnchor.MiddleRight, normal = { textColor = new Color(0.35f, 0.35f, 0.35f) }, hover = { textColor = new Color(0.35f, 0.35f, 0.35f) } };
            for (int i = 0; i < Controls.Count; i++)
            {
                var row = new Rect(x, (y0 + i * step) * u, w, h);
                string k = Controls.RebindingIndex == i ? "Press a key...  (Esc cancels)" : Controls.KeyName(i);
                if (MenuGUI.Btn(row, k, key) && !Controls.Rebinding) Controls.StartRebind(i);
                bool hot = MenuGUI.LastHot;
                GUI.Label(row, (hot ? "> " : "") + Controls.Names[i], hot ? new GUIStyle(label) { normal = { textColor = Color.black } } : label);   // over the bar
            }
            float yf = y0 + Controls.Count * step;
            GUI.Label(new Rect(x, yf * u, w, h), "Free mouse / cancel", label); GUI.Label(new Rect(x, yf * u, w, h), "Esc", fixedKey);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            GUI.Label(new Rect(x, (yf + step) * u, w, h), "Dev console", label); GUI.Label(new Rect(x, (yf + step) * u, w, h), "^", fixedKey);
#endif
            MenuGUI.Centered(yf + step * 2f, 28, Controls.Note, MenuGUI.Small);
            if (Controls.Rebinding) return;   // nothing else reacts while waiting for a key
            if (MenuGUI.Item(yf + step * 2f + 30f, "Reset to defaults")) Controls.ResetToDefaults();
            if (MenuGUI.Item(yf + step * 2f + 78f, "Back")) { controls = false; MenuGUI.ResetNav(); }
        }

        /// "<  label  >": arrows change the value.
        public static void Row(float y, string label, System.Action<int> change)
        {
            float u = MenuGUI.U, w = 560f * u, h = 44f * u, x = MenuGUI.CX - w * 0.5f;
            int d = MenuGUI.ValueRow(new Rect(x, y * u, w, h), out bool hot);   // keys: one stop, left / right change it
            if (d != 0) { change(d); GameSettings.Save(); }
            var ls = new GUIStyle(MenuGUI.Button) { normal = { textColor = hot ? Color.black : MenuGUI.Button.normal.textColor } };
            ls.hover.textColor = ls.normal.textColor;
            GUI.Label(new Rect(x, y * u, w, h), label, ls);
            if (MenuGUI.Btn(new Rect(x - 10 * u, y * u, 50 * u, h), "<", hot ? ls : MenuGUI.Button, nav: false)) { change(-1); GameSettings.Save(); }
            if (MenuGUI.Btn(new Rect(x + w - 40 * u, y * u, 50 * u, h), ">", hot ? ls : MenuGUI.Button, nav: false)) { change(1); GameSettings.Save(); }
        }
    }
}

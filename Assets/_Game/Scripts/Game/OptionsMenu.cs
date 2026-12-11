using UnityEngine;

namespace DontSayHello
{
    /// Options pages (volume, sensitivity, quality, fullscreen, Controls), shared by the main menu and the pause menu.
    public static class OptionsMenu
    {
        static bool controls, display;
        public static void Open() { controls = false; display = false; }

        /// Draws the current page; true when Back is pressed on the main options page.
        public static bool Draw()
        {
            if (controls)
            {
                if (MenuGUI.Back()) { controls = false; MenuGUI.ResetNav(); return false; }
                ControlsPage(); return false;
            }
            if (display)
            {
                if (MenuGUI.Back()) { if (DisplaySettings.Pending) DisplaySettings.Revert(); else display = false; MenuGUI.ResetNav(); return false; }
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
            if (MenuGUI.Item(510, "Display")) { display = true; MenuGUI.ResetNav(); }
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
            var res = DisplaySettings.Current;
            Row(280, DisplaySettings.ResolutionApplies ? $"Resolution  {res.x} x {res.y}{(res == DisplaySettings.Native ? " (native)" : "")}" : "Resolution  native (set in Windowed)", DisplaySettings.StepResolution);
            Row(330, $"Display  {DisplaySettings.ModeNames[(int)DisplaySettings.DisplayMode]}", DisplaySettings.StepMode);
            Row(380, $"VSync  {(DisplaySettings.VSync ? "on" : "off")}", d => DisplaySettings.ToggleVSync());
            int cap = DisplaySettings.Caps[DisplaySettings.Cap];
            Row(430, DisplaySettings.VSync ? "FPS cap  (VSync is on)" : $"FPS cap  {(cap == 0 ? "none" : cap.ToString())}", d => { if (!DisplaySettings.VSync) DisplaySettings.StepCap(d); });
            Row(480, $"Show FPS  {(DisplaySettings.ShowFps ? "on" : "off")}", d => DisplaySettings.ToggleFps());
            if (MenuGUI.Item(560, "Back")) { display = false; MenuGUI.ResetNav(); }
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

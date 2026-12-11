using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// Options > Display: resolution, display mode, VSync, FPS cap. Applied at once, saved, applied again at startup.
    public static class DisplaySettings
    {
        public enum Mode { Fullscreen, Borderless, Windowed }
        public static readonly string[] ModeNames = { "Fullscreen", "Borderless window", "Windowed" };
        public static readonly int[] Caps = { 0, 30, 60, 120, 144, 240 };   // 0 = no cap

        public static int Width, Height;     // 0 = native
        public static Mode DisplayMode = Mode.Borderless;
        public static bool VSync = true;
        public static int Cap;               // index into Caps
        public static bool ShowFps;          // small FPS counter, top right

        static List<Vector2Int> sizes;
        /// The monitor's resolutions, smallest first, without the refresh-rate duplicates.
        public static List<Vector2Int> Sizes
        {
            get
            {
                if (sizes != null) return sizes;
                sizes = new List<Vector2Int>();
                foreach (var r in Screen.resolutions) { var v = new Vector2Int(r.width, r.height); if (!sizes.Contains(v)) sizes.Add(v); }
                var native = Native;
                if (!sizes.Contains(native)) sizes.Add(native);
                sizes.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
                return sizes;
            }
        }
        public static Vector2Int Native => new Vector2Int(Mathf.Max(640, Display.main.systemWidth), Mathf.Max(360, Display.main.systemHeight));
        public static Vector2Int Current => Width > 0 && Height > 0 ? new Vector2Int(Width, Height) : Native;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { sizes = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Load()
        {
            try
            {
                Width = PlayerPrefs.GetInt("dsh_res_w", 0); Height = PlayerPrefs.GetInt("dsh_res_h", 0);
                DisplayMode = (Mode)Mathf.Clamp(PlayerPrefs.GetInt("dsh_mode", (int)Mode.Borderless), 0, 2);
                VSync = PlayerPrefs.GetInt("dsh_vsync", 1) == 1;
                Cap = Mathf.Clamp(PlayerPrefs.GetInt("dsh_cap", 0), 0, Caps.Length - 1);
                ShowFps = PlayerPrefs.GetInt("dsh_showfps", 0) == 1;
            }
            catch { }
#if !UNITY_EDITOR
            ApplyScreen();   // the editor's game view keeps its own size
#endif
            ApplyFrameRate();
        }

        /// Exclusive fullscreen only exists on Windows; elsewhere "Fullscreen" is a borderless window too.
        static bool Exclusive => DisplayMode == Mode.Fullscreen && Application.platform == RuntimePlatform.WindowsPlayer;
        /// Does the resolution setting do anything in this mode? A borderless window always covers the desktop at its
        /// own resolution: a smaller one gets stretched and (on Linux) the mouse clicks land in the wrong place.
        public static bool ResolutionApplies => DisplayMode == Mode.Windowed || Exclusive;

        public static void ApplyScreen()
        {
            var r = ResolutionApplies ? Current : Native;
            var m = DisplayMode == Mode.Windowed ? FullScreenMode.Windowed : Exclusive ? FullScreenMode.ExclusiveFullScreen : FullScreenMode.FullScreenWindow;
            Screen.SetResolution(r.x, r.y, m);
        }

        public static void ApplyFrameRate()
        {
            QualitySettings.vSyncCount = VSync ? 1 : 0;
            Application.targetFrameRate = TargetFps(InMenu);
        }

        /// A menu is on screen (MenuGUI.Begin was called this frame or the last two). Menus are a few labels: without
        /// VSync and without a cap they ran at thousands of FPS, and on Linux (X11 under a Wayland compositor) that
        /// starves the compositor and the input path, so the hover highlight trailed the mouse. Menus never run faster
        /// than the monitor; the game itself keeps the player's setting.
        public static bool InMenu => Time.frameCount - MenuGUI.LastBeginFrame <= 2;
        static int TargetFps(bool menu)
        {
            int cap = Caps[Cap];
            if (VSync) return -1;
            if (!menu) return cap == 0 ? -1 : cap;
            int hz = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value);
            if (hz < 30) hz = 60;
            return cap == 0 ? hz : Mathf.Min(cap, hz);
        }
        /// Called every frame by MenuGUI's pacer: switches between the menu and the game frame limit.
        public static void UpdateFrameLimit()
        {
            int want = TargetFps(InMenu);
            if (Application.targetFrameRate != want) Application.targetFrameRate = want;
        }

        public static void Save()
        {
            try
            {
                PlayerPrefs.SetInt("dsh_res_w", Width); PlayerPrefs.SetInt("dsh_res_h", Height);
                PlayerPrefs.SetInt("dsh_mode", (int)DisplayMode); PlayerPrefs.SetInt("dsh_vsync", VSync ? 1 : 0); PlayerPrefs.SetInt("dsh_cap", Cap); PlayerPrefs.SetInt("dsh_showfps", ShowFps ? 1 : 0);
                PlayerPrefs.Save();
            }
            catch { }
        }

        // ---- Resolution / display mode: picked with the arrows first (nothing changes yet), then Apply. Only Apply changes
        // the screen and asks "Keep these settings?" once (reverts by itself after 10 s unless confirmed). Asking after
        // every single arrow step made stepping through the resolutions a chore.
        static int selW, selH; static Mode selMode; static bool selOpen;
        /// Start picking from the settings in use (opening the Display page, after Apply / Keep / Revert).
        public static void BeginEdit() { selW = Width; selH = Height; selMode = DisplayMode; selOpen = true; }
        static void EnsureSel() { if (!selOpen) BeginEdit(); }
        public static Mode SelectedMode { get { EnsureSel(); return selMode; } }
        public static Vector2Int SelectedSize { get { EnsureSel(); return selW > 0 && selH > 0 ? new Vector2Int(selW, selH) : Native; } }
        /// Does the resolution setting do anything in the picked mode?
        public static bool SelectedResolutionApplies => SelectedMode == Mode.Windowed || (SelectedMode == Mode.Fullscreen && Application.platform == RuntimePlatform.WindowsPlayer);
        /// The picked resolution / mode differ from the ones in use.
        public static bool HasUnapplied { get { EnsureSel(); return selMode != DisplayMode || (SelectedResolutionApplies && SelectedSize != Current); } }
        /// Apply the picked resolution / mode: changes the screen, then "Keep these settings?".
        public static void ApplySelected()
        {
            if (!HasUnapplied) return;
            BeginChange();
            DisplayMode = selMode;
            if (SelectedResolutionApplies) { Width = selW; Height = selH; }
            ApplyScreen();   // saved when kept
        }
        static int bw, bh; static Mode bmode;
        public static bool Pending { get; private set; }
        public static float RevertAt { get; private set; }
        static void BeginChange()
        {
            if (!Pending) { bw = Width; bh = Height; bmode = DisplayMode; }
            Pending = true; RevertAt = Time.unscaledTime + 10f;
        }
        public static void Keep() { Pending = false; Save(); BeginEdit(); }
        public static void Revert()
        {
            Pending = false;
            Width = bw; Height = bh; DisplayMode = bmode;
            ApplyScreen(); Save(); BeginEdit();
        }

        /// Picked from the resolution list: applies at once (with the picked display mode), then "Keep these settings?".
        public static void PickResolution(Vector2Int v)
        {
            EnsureSel();
            if (v == Native) { selW = selH = 0; } else { selW = v.x; selH = v.y; }
            ApplySelected();
        }

        /// Arrows on Resolution / Display: only pick (see ApplySelected).
        public static void StepResolution(int d)
        {
            if (!SelectedResolutionApplies) return;
            var list = Sizes; int i = list.IndexOf(SelectedSize); if (i < 0) i = list.Count - 1;
            i = Mathf.Clamp(i + d, 0, list.Count - 1);
            var v = list[i];
            if (v == Native) { selW = selH = 0; } else { selW = v.x; selH = v.y; }
        }
        public static void StepMode(int d) { EnsureSel(); selMode = (Mode)(((int)selMode + d + 3) % 3); }
        public static void ToggleVSync() { VSync = !VSync; ApplyFrameRate(); Save(); }
        public static void ToggleFps() { ShowFps = !ShowFps; Save(); }
        public static void StepCap(int d) { Cap = (Cap + d + Caps.Length) % Caps.Length; ApplyFrameRate(); Save(); }
    }
}

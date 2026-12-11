using UnityEngine;
using UnityEngine.InputSystem;

namespace DontSayHello
{
    /// Rebindable keyboard / mouse controls (Options > Controls). One button action per entry, made in code;
    /// overrides are saved to PlayerPrefs and loaded the first time anything asks. Gamepad buttons stay fixed in
    /// the scripts that read them. Esc (free mouse / cancel) and ^ (dev console in development builds) are not rebindable.
    /// Console (X) opens the developer console when Options > Developer console is on. Energy drink (R) drinks a Crimson Stag.
    public static class Controls
    {
        public enum Act { Forward, Back, Left, Right, Sprint, Sneak, Interact, Smoke, UseDrink, Phone, PhoneDestination, Console }
        public static readonly string[] Names = { "Move forward", "Move back", "Move left", "Move right", "Sprint", "Sneak", "Interact", "Smoke", "Energy drink", "Phone", "Phone: switch destination", "Developer console" };
        static readonly string[] Defaults = { "<Keyboard>/w", "<Keyboard>/s", "<Keyboard>/a", "<Keyboard>/d", "<Keyboard>/leftShift", "<Keyboard>/c", "<Keyboard>/e", "<Keyboard>/f", "<Keyboard>/r", "<Keyboard>/tab", "<Keyboard>/q", "<Keyboard>/x" };
        const string Pref = "controls.bindings";

        static InputActionMap map;
        static InputAction[] acts;
        static InputActionRebindingExtensions.RebindingOperation rebind;

        public static int Count => Names.Length;
        public static bool Rebinding => rebind != null;
        public static int RebindingIndex { get; private set; } = -1;
        /// Frame the last rebind ended (its key, e.g. Esc or Enter, must not also drive the menu).
        public static int LastRebindEndFrame { get; private set; } = -10;
        /// Last result line for the menu ("Swapped with Smoke", "Cancelled").
        public static string Note { get; private set; } = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            rebind?.Dispose(); rebind = null; RebindingIndex = -1; Note = "";
            if (map != null) { map.Disable(); map.Dispose(); }
            map = null; acts = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Ensure()
        {
            if (map != null) return;
            map = new InputActionMap("Controls");
            acts = new InputAction[Names.Length];
            for (int i = 0; i < Names.Length; i++) acts[i] = map.AddAction(Names[i], InputActionType.Button, Defaults[i]);
            string json = PlayerPrefs.GetString(Pref, "");
            if (json.Length > 0) { try { map.LoadBindingOverridesFromJson(json); } catch (System.Exception e) { Debug.LogWarning("Controls: bad saved bindings, using defaults. " + e.Message); } }
            map.Enable();
        }

        public static bool Held(Act a) { Ensure(); return !Rebinding && !PauseMenu.Paused && acts[(int)a].IsPressed(); }
        public static bool Pressed(Act a) { Ensure(); return !Rebinding && !PauseMenu.Paused && acts[(int)a].WasPressedThisFrame(); }
        /// Pressed even in the pause menu (the console key).
        public static bool PressedAnyState(Act a) { Ensure(); return !Rebinding && acts[(int)a].WasPressedThisFrame(); }

        /// Display name of the current key ("E", "Tab", "Left Shift", "LMB").
        public static string KeyName(Act a) => KeyName((int)a);
        public static string KeyName(int i)
        {
            Ensure();
            string s = acts[i].GetBindingDisplayString(0);
            return string.IsNullOrEmpty(s) ? "-" : s;
        }
        /// "[E]" for prompts.
        public static string Tag(Act a) => "[" + KeyName(a) + "]";

        /// Waits for the next key or mouse button for entry i. Esc cancels. A key already used elsewhere is swapped.
        public static void StartRebind(int i)
        {
            Ensure();
            if (Rebinding) return;
            var act = acts[i];
            string oldPath = act.bindings[0].effectivePath;
            map.Disable();
            RebindingIndex = i; Note = "";
            rebind = act.PerformInteractiveRebinding(0)
                .WithControlsHavingToMatchPath("<Keyboard>/*")
                .WithControlsHavingToMatchPath("<Mouse>/leftButton")
                .WithControlsHavingToMatchPath("<Mouse>/rightButton")
                .WithControlsHavingToMatchPath("<Mouse>/middleButton")
                .WithControlsHavingToMatchPath("<Mouse>/forwardButton")
                .WithControlsHavingToMatchPath("<Mouse>/backButton")
                .WithControlsExcluding("<Keyboard>/anyKey")
                .WithControlsExcluding("<Keyboard>/backquote")   // dev console
                .WithCancelingThrough("<Keyboard>/escape")
                .OnMatchWaitForAnother(0.08f)
                .OnComplete(op =>
                {
                    string newPath = act.bindings[0].effectivePath;
                    for (int k = 0; k < acts.Length; k++)
                        if (k != i && acts[k].bindings[0].effectivePath == newPath)
                        {
                            acts[k].ApplyBindingOverride(0, oldPath);
                            Note = $"Swapped with {Names[k]} (now {KeyName(k)})";
                        }
                    Finish(true);
                })
                .OnCancel(op => { Note = "Cancelled"; Finish(false); });
            rebind.Start();
        }

        static void Finish(bool save)
        {
            rebind?.Dispose(); rebind = null; RebindingIndex = -1; LastRebindEndFrame = Time.frameCount;
            map.Enable();
            if (save) Save();
        }

        public static void ResetToDefaults()
        {
            Ensure();
            if (Rebinding) rebind.Cancel();
            map.RemoveAllBindingOverrides();
            Note = "Defaults restored";
            Save();
        }

        static void Save()
        {
            PlayerPrefs.SetString(Pref, map.SaveBindingOverridesAsJson());
            PlayerPrefs.Save();
        }
    }
}

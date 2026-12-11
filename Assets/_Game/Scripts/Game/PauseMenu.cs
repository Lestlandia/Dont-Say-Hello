using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace DontSayHello
{
    /// Esc pauses the game: time stops, game audio pauses (UI sounds keep playing), the cursor is freed.
    /// Resume, Options, Main Menu (confirm), Exit Game. Esc again resumes.
    /// You can't pause while he is on screen or chasing you: Esc then plays a stinger and the red glitch instead
    /// (at most once every 2 s). No pause in the loading screen / intro, the death or the win either.
    public class PauseMenu : MonoBehaviour
    {
        public static bool Paused { get; private set; }

        enum Page { Main, Options, ConfirmMenu }
        Page page;
        float lastPunish = -10f;
        const float PunishCooldown = 2f;
        const string MenuScene = "MainMenu";
        static PauseMenu instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Paused = false; instance = null; }
        /// A new run never starts paused or with the listener paused (RunState.Reset).
        public static void ResetRun() { Paused = false; AudioListener.pause = false; Time.timeScale = 1f; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (instance != null) return;
            var go = new GameObject("Pause Menu");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<PauseMenu>();
            SceneManager.sceneLoaded += (s, m) => { if (Paused) instance.SetPaused(false); };
        }

        void Update()
        {
            useGUILayout = Paused;
            var kb = Keyboard.current;
            if (kb == null || !kb.escapeKey.wasPressedThisFrame) return;
            if (DevConsole.BlocksInput || Controls.Rebinding) return;   // Esc closes the console / cancels a rebind

            if (Paused) return;   // the menu reads Esc itself (MenuGUI.Back)

            var pc = FindFirstObjectByType<PlayerController>();   // only in a running town (the player is off while it loads)
            if (pc == null || !pc.enabled) return;
            if (GameSession.Active && !GameSession.Instance.CanPause) return;   // death / win: just ignore

            var s = StalkerAI.Instance;
            if (s != null && s.isActiveAndEnabled && (s.IsSeen || s.State == StalkerState.Chase))
            {
                if (Time.unscaledTime - lastPunish < PunishCooldown) return;
                lastPunish = Time.unscaledTime;
                Stinger();
                JumpscareFX.Trigger(0.6f);
                return;
            }
            SetPaused(true);
        }

        void SetPaused(bool p)
        {
            if (p == Paused) return;
            Paused = p;
            page = Page.Main; OptionsMenu.Open();
            Time.timeScale = p ? 0f : 1f;
            AudioListener.pause = p;   // UI sounds and stingers ignore the listener pause
            MenuGUI.ResetNav();
            if (p) { MenuGUI.SwallowThisFrame(); MenuGUI.FreeCursor(); MenuGUI.Play("UI/ui_select", 0.8f); }
            else { GameSettings.Save(); PlayerController.LockCursor(true); }
        }

        void Stinger()
        {
            var ga = GameAssets.Get();
            if (ga == null || GameAssets.Empty(ga.stingers)) return;
            var src = gameObject.AddComponent<AudioSource>();
            src.spatialBlend = 0f; src.volume = 0.9f; src.ignoreListenerPause = true;
            src.clip = ga.stingers[Random.Range(0, ga.stingers.Length)];
            src.Play();
            Destroy(src, src.clip.length + 0.1f);
        }

        void OnGUI()
        {
            if (!Paused) return;
            GUI.depth = -100;
            MenuGUI.Begin();
            MenuGUI.Black(0.78f);
            if (page == Page.Main && MenuGUI.Back()) { SetPaused(false); return; }
            if (page == Page.ConfirmMenu && MenuGUI.Back()) { page = Page.Main; MenuGUI.ResetNav(); return; }
            switch (page)
            {
                case Page.Main:
                    MenuGUI.Centered(140, 90, "PAUSED", MenuGUI.Title);
                    if (MenuGUI.Item(300, "Resume")) SetPaused(false);
                    else if (MenuGUI.Item(360, "Options")) { OptionsMenu.Open(); page = Page.Options; MenuGUI.ResetNav(); }
                    else if (MenuGUI.Item(420, "Main Menu")) { page = Page.ConfirmMenu; MenuGUI.ResetNav(); }
                    else if (MenuGUI.Item(480, "Exit Game")) MenuGUI.Quit();
                    break;
                case Page.Options:
                    MenuGUI.Centered(140, 90, "OPTIONS", MenuGUI.Title);
                    if (OptionsMenu.Draw()) { page = Page.Main; MenuGUI.ResetNav(); }
                    break;
                case Page.ConfirmMenu:
                    MenuGUI.Centered(140, 90, "PAUSED", MenuGUI.Title);
                    MenuGUI.Centered(280, 40, "Leave this town? It will be lost.", MenuGUI.Small);
                    if (MenuGUI.Item(340, "Yes, main menu"))
                    {
                        SetPaused(false);
                        MenuGUI.FreeCursor();
                        SceneManager.LoadScene(MenuScene);
                    }
                    else if (MenuGUI.Item(400, "Back")) { page = Page.Main; MenuGUI.ResetNav(); }
                    break;
            }
        }
    }
}

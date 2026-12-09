using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DontSayHello.EditorTools
{
    /// Lists (and fixes) every text in the open scenes that does not use the game font (GameAssets.font = mousetrap).
    public static class FontAudit
    {
        static Font Game()
        {
            var ga = GameAssets.Get();
            return ga != null ? ga.font : null;
        }

        [MenuItem("Tools/Don't Say Hello/Find Non-Mousetrap Text")]
        static void Find() => Run(false);

        [MenuItem("Tools/Don't Say Hello/Fix Fonts In Open Scene")]
        static void Fix() => Run(true);

        static void Run(bool fix)
        {
            var font = Game();
            if (font == null) { Debug.LogWarning("[Fonts] GameAssets has no font. Run Tools > Don't Say Hello > Refresh Game Assets."); return; }
            var bad = new List<Object>();
            void Report(Object o, string what, Font f)
            {
                bad.Add(o);
                Debug.LogWarning($"[Fonts] {what} on '{o.name}' uses {(f ? f.name : "no font")}", o);
            }
            foreach (var t in Object.FindObjectsByType<TextMesh>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.font != font) { Report(t, "TextMesh", t.font); if (fix) { Undo.RecordObject(t, "Fix font"); t.font = font; } }
            foreach (var t in Object.FindObjectsByType<UnityEngine.UI.Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.font != font) { Report(t, "UI Text", t.font); if (fix) { Undo.RecordObject(t, "Fix font"); t.font = font; } }
            // components with their own font field: empty = the game font
            foreach (var l in Object.FindObjectsByType<WorldLabel>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (l.font != null && l.font != font) { Report(l, "WorldLabel", l.font); if (fix) { Undo.RecordObject(l, "Fix font"); l.font = null; } }
            foreach (var h in Object.FindObjectsByType<HUD>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (h.font != null && h.font != font) { Report(h, "HUD", h.font); if (fix) { Undo.RecordObject(h, "Fix font"); h.font = null; } }
            foreach (var s in Object.FindObjectsByType<Subtitles>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (s.font != null && s.font != font) { Report(s, "Subtitles", s.font); if (fix) { Undo.RecordObject(s, "Fix font"); s.font = null; } }

            if (bad.Count == 0) Debug.Log("[Fonts] Every text in the open scenes uses the game font.");
            else
            {
                Selection.objects = bad.ToArray();
                if (fix) { EditorSceneManager.MarkAllScenesDirty(); Debug.Log($"[Fonts] Fixed {bad.Count} texts. Save the scene to keep it."); }
                else Debug.Log($"[Fonts] {bad.Count} texts don't use the game font (selected). Tools > Don't Say Hello > Fix Fonts In Open Scene fixes them.");
            }
        }
    }
}

using Unity.Profiling;
using UnityEngine;

namespace DontSayHello
{
    /// Lightweight frame stats for the debug overlay and the console: FPS, average / worst frame time over the last
    /// second, main-thread time, draw calls and GC allocation per frame (the last three in the editor / development builds).
    public static class PerfStats
    {
        static ProfilerRecorder mainThread, drawCalls, gcAlloc;
        static bool started;
        static float accum, worst, windowStart; static int frames;
        public static float Fps { get; private set; }
        public static float AvgMs { get; private set; }
        public static float WorstMs { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            if (started) return;
            started = true;
            mainThread = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 15);
            drawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            gcAlloc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            var go = new GameObject("[Perf Stats]") { hideFlags = HideFlags.HideAndDontSave };
            Object.DontDestroyOnLoad(go);
            go.AddComponent<Ticker>();
        }

        class Ticker : MonoBehaviour
        {
            GUIStyle style;
            /// Options > Display > Show FPS: a small counter in the top right corner (clear of the HUD bars and the phone).
            void OnGUI()
            {
                if (!DisplaySettings.ShowFps || Event.current.type != EventType.Repaint) return;
                int size = Mathf.RoundToInt(14 * MenuGUI.U);
                if (style == null || style.fontSize != size)
                    style = new GUIStyle { font = GameAssets.GameFont, fontSize = size, alignment = TextAnchor.UpperRight, normal = { textColor = new Color(0.8f, 0.8f, 0.8f) } };
                GUI.depth = -1000;
                GUI.Label(new Rect(0, 8, Screen.width - 10, 30), $"{Fps:0} FPS", style);
            }

            void Update()
            {
                float dt = Time.unscaledDeltaTime * 1000f;
                accum += dt; frames++; if (dt > worst) worst = dt;
                if (Time.unscaledTime - windowStart >= 1f)
                {
                    AvgMs = accum / Mathf.Max(1, frames); Fps = 1000f / Mathf.Max(AvgMs, 0.01f); WorstMs = worst;
                    accum = 0f; frames = 0; worst = 0f; windowStart = Time.unscaledTime;
                }
            }
        }

        static double AvgNs(ProfilerRecorder r)
        {
            if (!r.Valid || r.Count == 0) return 0;
            double sum = 0; int n = r.Count;
            for (int i = 0; i < n; i++) sum += r.GetSample(i).Value;
            return sum / n;
        }

        public static string Line()
        {
            string s = $"FPS {Fps:0}  frame {AvgMs:0.0} ms (worst {WorstMs:0.0})";
            if (mainThread.Valid) s += $"  main thread {AvgNs(mainThread) * 1e-6:0.0} ms";
            if (drawCalls.Valid) s += $"  draw calls {drawCalls.LastValue}";
            if (gcAlloc.Valid) s += $"  GC {gcAlloc.LastValue / 1024f:0.0} KB/frame";
            return s;
        }
    }
}

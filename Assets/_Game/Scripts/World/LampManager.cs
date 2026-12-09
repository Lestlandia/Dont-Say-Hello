using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// Runs all street lamps from one place so a big city (1,300+ lamps) costs almost nothing:
    /// only lamps within `visualRadius` of the camera get their light pool / glow updated (glow faces the camera,
    /// follows flicker and lamp death), and only lamps within `lightRadius` keep their real Light on. Beyond that the
    /// fog hides them anyway. On Low quality every other lamp's Light stays off. Created automatically by LampVisuals.
    public class LampManager : MonoBehaviour
    {
        [Tooltip("Without a PS1Camera: pool + glow within this distance (m). With one, the far clip (fog ~99%) is used.")]
        public float visualRadius = 90f;
        [Tooltip("Without a PS1Camera: real point lights within this distance (m). With one, where the fog reaches 90%.")]
        public float lightRadius = 45f;
        [Tooltip("The near set is rebuilt when the camera moves this far (m) or every 0.25 s.")]
        public float regatherDistance = 4f;

        public static LampManager Instance { get; private set; }
        public static int NearCount => Instance != null ? Instance.near.Count : 0;
        public static int LitCount { get; private set; }

        const float CellSize = 32f;
        readonly Dictionary<(int, int), List<LampVisuals>> grid = new Dictionary<(int, int), List<LampVisuals>>();
        readonly List<LampVisuals> lamps = new List<LampVisuals>();
        List<LampVisuals> near = new List<LampVisuals>(), next = new List<LampVisuals>();
        Vector3 lastGather = new Vector3(1e9f, 0f, 0f);
        float gatherTimer;
        int frameStamp;
        GameQuality.Level lastQuality;
        Camera cam;

        public static void Register(LampVisuals lv)
        {
            if (Instance == null) new GameObject("Lamp Manager").AddComponent<LampManager>();
            Instance.Add(lv);
        }

        public static void Unregister(LampVisuals lv)
        {
            if (Instance == null) return;
            Instance.lamps.Remove(lv);
            Instance.near.Remove(lv);
            if (Instance.grid.TryGetValue(Key(lv.transform.position), out var l)) l.Remove(lv);
        }

        /// Quality changed: re-decide every lamp's light on the next frame.
        public static void Refresh() { if (Instance != null) Instance.lastGather = new Vector3(1e9f, 0f, 0f); }

        static (int, int) Key(Vector3 p) => (Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));

        void Awake() { Instance = this; lastQuality = GameQuality.Current; }
        void OnDestroy() { if (Instance == this) Instance = null; }

        void Add(LampVisuals lv)
        {
            lv.index = lamps.Count;
            lamps.Add(lv);
            var k = Key(lv.transform.position);
            if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<LampVisuals>();
            l.Add(lv);
            lv.SetNear(false);
            if (lv.Light != null) lv.Light.enabled = false;
            Refresh();
        }

        void LateUpdate()
        {
            if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
            if (cam == null) return;
            Vector3 cp = cam.transform.position;
            if (lastQuality != GameQuality.Current) { lastQuality = GameQuality.Current; Refresh(); }

            gatherTimer -= Time.unscaledDeltaTime;
            if (gatherTimer <= 0f || (cp - lastGather).sqrMagnitude > regatherDistance * regatherDistance) Gather(cp);

            for (int i = 0; i < near.Count; i++) near[i].Tick(cp);
        }

        void Gather(Vector3 cp)
        {
            gatherTimer = 0.25f;
            lastGather = cp;
            frameStamp++;
            next.Clear();
            // follow the fog when there is a PS1Camera: glows up to the far clip, real lights while the fog is under ~90%
            var ps1 = PS1Camera.Instance;
            float vr = ps1 != null ? ps1.FarDistance : visualRadius, lr = ps1 != null ? Mathf.Min(ps1.FogDistance(0.9f), vr) : lightRadius;
            float vr2 = vr * vr, lr2 = lr * lr;
            bool low = GameQuality.Current == GameQuality.Level.Low;
            int r = Mathf.CeilToInt(vr / CellSize);
            var c = Key(cp);
            int lit = 0;
            for (int dz = -r; dz <= r; dz++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (!grid.TryGetValue((c.Item1 + dx, c.Item2 + dz), out var cell)) continue;
                    for (int i = 0; i < cell.Count; i++)
                    {
                        var lv = cell[i];
                        Vector3 d = lv.transform.position - cp; d.y = 0f;
                        float d2 = d.sqrMagnitude;
                        if (d2 > vr2) continue;
                        lv.stamp = frameStamp;
                        next.Add(lv);
                        if (!lv.near) lv.SetNear(true);
                        var l = lv.Light;
                        if (l != null)
                        {
                            bool on = d2 <= lr2 && l.intensity > 0f && (!low || lv.index % 2 == 0);
                            if (l.enabled != on) l.enabled = on;
                            if (on) lit++;
                        }
                    }
                }
            // lamps that left the radius
            for (int i = 0; i < near.Count; i++)
            {
                var lv = near[i];
                if (lv == null || lv.stamp == frameStamp) continue;
                lv.SetNear(false);
                if (lv.Light != null && lv.Light.enabled) lv.Light.enabled = false;
            }
            var t = near; near = next; next = t;
            LitCount = lit;
        }
    }
}

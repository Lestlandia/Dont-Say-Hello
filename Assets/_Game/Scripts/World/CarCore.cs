using System;
using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// The car event's pure parts (no scene, tested headless): the road-time meter, the drivable street graph,
    /// the route planner (a car round the corner that turns into your street) and the car's driving brain
    /// (speeds, honk, emergency brake, swept hit test). CarEvent / MovingCar put them in the world.

    /// Seconds spent on the road within a recent window. Exact at any frame rate: it keeps on-road time spans.
    public sealed class RoadMeter
    {
        readonly List<Vector2> spans = new List<Vector2>();   // (start, end) of finished on-road spans
        float open = -1f;                                     // start of the current span, -1 = off the road
        public bool OnRoad => open >= 0f;

        public void Sample(float now, bool onRoad)
        {
            if (onRoad) { if (open < 0f) open = now; }
            else if (open >= 0f) { spans.Add(new Vector2(open, now)); open = -1f; }
            while (spans.Count > 0 && spans[0].y < now - 120f) spans.RemoveAt(0);
        }

        public float Seconds(float now, float window)
        {
            float from = now - window, sum = 0f;
            foreach (var s in spans) sum += Mathf.Max(0f, Mathf.Min(s.y, now) - Mathf.Max(s.x, from));
            if (open >= 0f) sum += Mathf.Max(0f, now - Mathf.Max(open, from));
            return sum;
        }

        public void Clear() { spans.Clear(); open = -1f; }
    }

    /// Streets only (the phone's street list without park paths), nodes snapped within 0.5 m.
    public sealed class DriveGraph
    {
        public readonly List<Vector2> nodes = new List<Vector2>();
        public readonly List<List<int>> adj = new List<List<int>>();

        public static DriveGraph Build(Vector4[] streets, string[] names)
        {
            var g = new DriveGraph();
            var lookup = new Dictionary<Vector2Int, int>();
            int Node(Vector2 p)
            {
                var key = new Vector2Int(Mathf.RoundToInt(p.x * 2f), Mathf.RoundToInt(p.y * 2f));
                if (lookup.TryGetValue(key, out int i)) return i;
                i = g.nodes.Count; g.nodes.Add(p); g.adj.Add(new List<int>()); lookup[key] = i; return i;
            }
            for (int k = 0; k < streets.Length; k++)
            {
                if (names != null && k < names.Length && names[k] == "Park") continue;
                var s = streets[k];
                int a = Node(new Vector2(s.x, s.y)), b = Node(new Vector2(s.z, s.w));
                if (a == b || g.adj[a].Contains(b)) continue;
                g.adj[a].Add(b); g.adj[b].Add(a);
            }
            return g;
        }

        public bool Nearest(Vector2 p, out int a, out int b, out Vector2 q, out float dist)
        {
            a = b = -1; q = p; dist = float.MaxValue;
            for (int i = 0; i < nodes.Count; i++)
                foreach (int j in adj[i])
                {
                    if (j < i) continue;
                    Vector2 u = nodes[i], v = nodes[j], uv = v - u;
                    float t = Mathf.Clamp01(Vector2.Dot(p - u, uv) / Mathf.Max(uv.sqrMagnitude, 1e-6f));
                    var c = u + uv * t; float d = (c - p).magnitude;
                    if (d < dist) { dist = d; a = i; b = j; q = c; }
                }
            return a >= 0;
        }

        /// Follows the street on from prev -> cur, always taking the straightest way on (within maxTurn degrees),
        /// until `length` metres are covered or the street ends / only turns are left. Returns the nodes passed (cur first).
        public List<int> Straight(int prev, int cur, float length, float maxTurn, out float covered)
        {
            var path = new List<int> { cur };
            covered = (nodes[cur] - nodes[prev]).magnitude;
            var seen = new HashSet<int> { prev, cur };
            while (covered < length)
            {
                Vector2 dir = (nodes[cur] - nodes[prev]).normalized;
                int best = -1; float bestTurn = maxTurn;
                foreach (int n in adj[cur])
                {
                    if (seen.Contains(n)) continue;
                    float turn = Vector2.Angle(dir, nodes[n] - nodes[cur]);
                    if (turn < bestTurn) { bestTurn = turn; best = n; }
                }
                if (best < 0) break;
                covered += (nodes[best] - nodes[cur]).magnitude;
                prev = cur; cur = best; path.Add(cur); seen.Add(cur);
            }
            return path;
        }
    }

    /// A car's planned drive: from a side street round the corner (turn) into your street, past you and on.
    public struct CarRoute
    {
        public List<Vector2> pts;     // centreline, in driving order
        public float turnArc;         // arc length at the corner
        public float playerArc;       // arc length where you stood when it was planned
        public float length;
        public float turnAngle;       // degrees
        public float exitArc;         // arc length at the junction past you where it turns off (-1: no turn, the street just goes on)
        public float exitAngle;       // degrees
        public Vector2 spawn => pts[0];
    }

    public static class CarPlanner
    {
        /// Still "the same street" up to this bend at a node.
        public static float StreetTurn = 50f;
        /// The side street the car comes out of may bend more (it only has to end in the turn into your street).
        public static float SideTurn = 80f;
        /// The car needs this much road past you (it drives on and leaves; no dead ends).
        public static float MinBeyond = 25f;
        /// Metres of your street the car drives after the turn before it reaches you.
        public static float MinStraight = 20f;

        /// Picks a spawn on a connecting street round a corner, minLen..maxLen by road from you, so the car turns into
        /// your street (turn >= 45 degrees) at least 20 m before it reaches you. spawnOk filters the spawn point
        /// (out of view, loaded ground, not at the office...). Picks randomly among the valid ones.
        public static bool Plan(DriveGraph g, Vector2 player, Func<Vector2, bool> spawnOk, System.Random rng,
            float minLen, float maxLen, out CarRoute route, out string why)
        {
            route = default; why = "";
            if (g == null || g.nodes.Count < 3) { why = "no street graph"; return false; }
            if (!g.Nearest(player, out int ea, out int eb, out Vector2 P, out float pd) || pd > 9f) { why = "not on a street"; return false; }

            var cands = new List<CarRoute>();
            int rejectedSpawn = 0;
            // the two ways along your street from where you stand
            foreach (var (back, toward) in new[] { (ea, eb), (eb, ea) })
            {
                // nodes along your street from you towards `toward` (that's where the car comes from)
                var line = g.Straight(back, toward, maxLen, StreetTurn, out _);
                float d = (g.nodes[toward] - P).magnitude;
                for (int li = 0; li < line.Count; li++)
                {
                    int J = line[li];
                    if (li > 0) d += (g.nodes[J] - g.nodes[line[li - 1]]).magnitude;
                    if (d < MinStraight) continue;
                    if (d > maxLen - 12f) break;
                    int prevOnLine = li > 0 ? line[li - 1] : back;
                    int nextOnLine = li + 1 < line.Count ? line[li + 1] : -1;
                    Vector2 outDir = (g.nodes[prevOnLine] - g.nodes[J]).normalized;   // the car's way after the turn: towards you
                    foreach (int k in g.adj[J])
                    {
                        if (k == prevOnLine || k == nextOnLine) continue;
                        Vector2 inDir = (g.nodes[J] - g.nodes[k]).normalized;          // coming out of the side street
                        float turn = Vector2.Angle(inDir, outDir);
                        if (turn < 45f || turn > 135f) continue;
                        float want = Mathf.Lerp(minLen, maxLen, (float)rng.NextDouble()) - d;
                        if (want < 12f) want = 12f;
                        var side = g.Straight(J, k, want, SideTurn, out float got);
                        if (got < 12f) continue;
                        float use = Mathf.Min(want, got);
                        if (d + use < minLen) continue;
                        // side street polyline from J outwards, cut at `use`
                        var sidePts = new List<Vector2> { g.nodes[J] };
                        float acc = 0f;
                        foreach (int n in side)
                        {
                            Vector2 a = sidePts[sidePts.Count - 1], b = g.nodes[n];
                            float seg = (b - a).magnitude;
                            if (acc + seg >= use) { sidePts.Add(a + (b - a) * ((use - acc) / Mathf.Max(seg, 1e-4f))); acc = use; break; }
                            sidePts.Add(b); acc += seg;
                        }
                        Vector2 S = sidePts[sidePts.Count - 1];
                        if (spawnOk != null && !spawnOk(S)) { rejectedSpawn++; continue; }
                        // route: spawn -> J (reverse side), J -> you (reverse of line up to J), you -> on past you
                        var pts = new List<Vector2>();
                        for (int i = sidePts.Count - 1; i >= 0; i--) pts.Add(sidePts[i]);
                        float turnArc = acc;
                        for (int i = li - 1; i >= 0; i--) pts.Add(g.nodes[line[i]]);
                        pts.Add(P);
                        float playerArc = turnArc + d;
                        var exit = Exit(g, toward, back, P, rng, out float exitFromP, out float exitAngle);
                        if (exit == null) continue;   // dead end behind you
                        pts.AddRange(exit);
                        Dedup(pts);
                        float len = 0f; for (int i = 1; i < pts.Count; i++) len += (pts[i] - pts[i - 1]).magnitude;
                        cands.Add(new CarRoute { pts = pts, turnArc = turnArc, playerArc = playerArc, length = len, turnAngle = turn,
                                                 exitArc = exitFromP < 0f ? -1f : playerArc + exitFromP, exitAngle = exitAngle });
                    }
                }
            }
            if (cands.Count == 0) { why = rejectedSpawn > 0 ? $"{rejectedSpawn} corner spots, none out of view" : "no side street 50-90 m away"; return false; }
            route = cands[rng.Next(cands.Count)];
            return true;
        }

        /// Metres the car drives on the street it turns into after passing you (then it's round the corner and gone).
        public static float ExitLeg = 45f, MinExitLeg = 30f;

        /// The way on past you: along your street to the next junction at least 12 m past you that has a real side street
        /// (45-135 degrees, at least 30 m long), round that corner and 45 m down it. No such junction within ~110 m: the
        /// street straight on (needs MinBeyond), and the car leaves out of view before its end. Returns the points after
        /// you (P not included); exitFromP = road metres from you to the junction (-1 = no turn).
        static List<Vector2> Exit(DriveGraph g, int prevNode, int cur, Vector2 P, System.Random rng, out float exitFromP, out float exitAngle)
        {
            exitFromP = -1f; exitAngle = 0f;
            var line = g.Straight(prevNode, cur, 130f, StreetTurn, out _);
            float d = (g.nodes[cur] - P).magnitude;
            var pts = new List<Vector2>();
            for (int li = 0; li < line.Count; li++)
            {
                int J = line[li];
                int prev = li > 0 ? line[li - 1] : prevNode;
                if (li > 0) d += (g.nodes[J] - g.nodes[prev]).magnitude;
                pts.Add(g.nodes[J]);
                if (d > 110f) break;
                if (d < 12f) continue;
                Vector2 dirIn = (g.nodes[J] - g.nodes[prev]).normalized;
                int next = li + 1 < line.Count ? line[li + 1] : -1;
                var opts = new List<(int k, float turn)>();
                foreach (int k in g.adj[J])
                {
                    if (k == prev || k == next) continue;
                    float turn = Vector2.Angle(dirIn, g.nodes[k] - g.nodes[J]);
                    if (turn < 45f || turn > 135f) continue;
                    g.Straight(J, k, ExitLeg, StreetTurn, out float got);
                    if (got >= MinExitLeg) opts.Add((k, turn));
                }
                if (opts.Count == 0) continue;
                var (kk, tt) = opts[rng.Next(opts.Count)];
                var leg = g.Straight(J, kk, ExitLeg, StreetTurn, out _);
                float acc = 0f; Vector2 a = g.nodes[J];
                foreach (int n in leg)
                {
                    Vector2 b = g.nodes[n]; float seg = (b - a).magnitude;
                    if (acc + seg >= ExitLeg) { pts.Add(a + (b - a) * ((ExitLeg - acc) / Mathf.Max(seg, 1e-4f))); break; }
                    pts.Add(b); acc += seg; a = b;
                }
                exitFromP = d; exitAngle = tt;
                return pts;
            }
            // no turn: straight on, the car leaves out of view before the street ends
            float total = (g.nodes[cur] - P).magnitude;
            for (int li = 1; li < line.Count; li++) total += (g.nodes[line[li]] - g.nodes[line[li - 1]]).magnitude;
            if (total < MinBeyond) return null;
            pts.Clear(); foreach (int n in line) pts.Add(g.nodes[n]);
            return pts;
        }

        static void Dedup(List<Vector2> p)
        {
            for (int i = p.Count - 1; i > 0; i--) if ((p[i] - p[i - 1]).sqrMagnitude < 0.01f) p.RemoveAt(i);
        }

        /// The drive line: the centreline moved `offset` metres to the right (right-hand traffic), corners rounded.
        public static List<Vector2> Lane(List<Vector2> centre, float offset, float round = 3f)
        {
            int n = centre.Count;
            var o = new List<Vector2>(n);
            for (int i = 0; i < n; i++)
            {
                Vector2 dPrev = i > 0 ? (centre[i] - centre[i - 1]).normalized : Vector2.zero;
                Vector2 dNext = i < n - 1 ? (centre[i + 1] - centre[i]).normalized : Vector2.zero;
                if (i == 0) dPrev = dNext; if (i == n - 1) dNext = dPrev;
                Vector2 rPrev = Right(dPrev), rNext = Right(dNext);
                Vector2 m = (rPrev + rNext);
                float k = Vector2.Dot(m.normalized, rNext);
                if (m.sqrMagnitude < 1e-4f || k < 0.6f) { o.Add(centre[i] + rNext * offset); continue; }   // sharp bend: no long miter
                o.Add(centre[i] + m.normalized * (offset / k));
            }
            // round the corners (two Chaikin passes, ends kept)
            for (int pass = 0; pass < 2; pass++)
            {
                var r = new List<Vector2> { o[0] };
                for (int i = 0; i < o.Count - 1; i++)
                {
                    Vector2 a = o[i], b = o[i + 1];
                    float seg = (b - a).magnitude;
                    float f = Mathf.Min(0.4f, round / Mathf.Max(seg, 1e-3f));   // round at most `round` m into each corner (wider = smoother at speed)
                    if (i > 0) r.Add(Vector2.Lerp(a, b, f));
                    if (i < o.Count - 2) r.Add(Vector2.Lerp(a, b, 1f - f));
                }
                r.Add(o[o.Count - 1]);
                o = r;
            }
            return o;
        }

        public static Vector2 Right(Vector2 d) => new Vector2(d.y, -d.x);
    }

    /// Arc-length polyline.
    public sealed class CarPath
    {
        public readonly List<Vector2> p;
        readonly float[] cum;
        public float Length => cum[cum.Length - 1];

        public CarPath(List<Vector2> pts)
        {
            p = pts; cum = new float[pts.Count];
            for (int i = 1; i < pts.Count; i++) cum[i] = cum[i - 1] + (pts[i] - pts[i - 1]).magnitude;
        }

        int Seg(float s)
        {
            int lo = 0, hi = cum.Length - 2;
            while (lo < hi) { int m = (lo + hi + 1) / 2; if (cum[m] <= s) lo = m; else hi = m - 1; }
            return Mathf.Max(0, lo);
        }

        public Vector2 At(float s)
        {
            if (s <= 0f) return p[0] + (p[1] - p[0]).normalized * s;
            if (s >= Length) { var e = p[p.Count - 1]; return e + (e - p[p.Count - 2]).normalized * (s - Length); }
            int i = Seg(s);
            float seg = cum[i + 1] - cum[i];
            return Vector2.Lerp(p[i], p[i + 1], seg > 1e-5f ? (s - cum[i]) / seg : 0f);
        }

        /// Heading: chord across the wheelbase (smooth through the rounded corners).
        public Vector2 Dir(float s)
        {
            var d = At(s + 1.3f) - At(s - 1.3f);
            return d.sqrMagnitude > 1e-6f ? d.normalized : (p[p.Count - 1] - p[0]).normalized;
        }

        /// Nearest point to q with arc length in [s0, s1]: its arc length and signed side offset (+ = right of the drive line).
        public bool Project(Vector2 q, float s0, float s1, out float s, out float lat)
        {
            s = 0f; lat = float.MaxValue;
            float best = float.MaxValue; bool found = false;
            s0 = Mathf.Max(0f, s0); s1 = Mathf.Min(Length, s1);
            if (s1 <= s0) return false;
            for (int i = Seg(s0); i < p.Count - 1 && cum[i] <= s1; i++)
            {
                Vector2 a = p[i], b = p[i + 1], ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
                var c = a + ab * t; float d = (q - c).sqrMagnitude;
                if (d < best)
                {
                    best = d; found = true; s = cum[i] + t * ab.magnitude;
                    lat = Vector2.Dot(q - c, CarPlanner.Right(ab.normalized));
                }
            }
            return found;
        }
    }

    /// How the car drives (pure; MovingCar calls Step once a frame and plays the events).
    /// Speeds: Approach in the side street, slows to Turn for the corner, then Street towards you.
    /// It honks while you're on the road ahead within 40 m. If you're still in its path when it's too close to stop
    /// (PanicDistance) it brakes hard (screech); step out of its path and it drives on, stay and it hits you. The hit test is swept along both the
    /// car's and your movement in steps of 15 cm, so it can't tunnel through you at any frame rate.
    public sealed class CarBrain
    {
        public enum State { Driving, Braking, Stopped, Hit, Done }

        public readonly CarPath path;
        public readonly float turnArc;
        public float S, V;
        public float vApproach = 45f / 3.6f, vTurn = 22f / 3.6f, vStreet = 58f / 3.6f;
        public float accel = 3.2f, comfortDecel = 3.2f, brakeDecel = 7.5f;
        public float halfLen = 2.25f, halfWidth = 0.9f;
        public const float PlayerRadius = 0.35f;
        public const float HonkRange = 40f, HonkEvery = 1.5f, HonkWarnSeconds = 3f;
        /// Honk from this far: 40 m, or 3 s ahead of the car at its street speed (whichever is more), so a 1 s reaction still makes the sidewalk.
        public float HonkDistance => Mathf.Max(HonkRange, Mathf.Max(V, vStreet) * HonkWarnSeconds);
        public State state { get; private set; }
        public bool Passed { get; private set; }
        public bool AfterTurn => S > turnArc - 4f;
        float honkT, clearT;

        public struct Events { public bool honk, longHonk, screechOn, screechOff, hit; public float hitSpeed; public Vector2 hitAt; }

        public CarBrain(CarPath path, float turnArc) { this.path = path; this.turnArc = turnArc; V = vStreet; }
        public float exitArc = -1f;
        public bool AfterExit => exitArc >= 0f && S > exitArc + 8f;

        public float StopDistance => V * V / (2f * brakeDecel) + 1.5f;
        /// The driver honks and expects you to move; only this close does he slam on the brakes: too late to stop
        /// (about 0.6x the stopping distance plus a quarter second of reaction), so it hits you at roughly half speed.
        public float PanicDistance => V * 0.25f + 0.55f * V * V / (2f * brakeDecel);

        /// Where you are relative to the car: gap = metres from its front bumper along its path (negative = beside/behind),
        /// lat = side offset from its drive line.
        public void Relation(Vector2 q, out float gap, out float lat)
        {
            if (path.Project(q, S - 12f, S + 90f, out float sp, out lat)) gap = sp - S - halfLen;
            else { gap = float.MaxValue; lat = float.MaxValue; }
        }

        public bool InPath(float gap, float lat) => Mathf.Abs(lat) < halfWidth + PlayerRadius + 0.2f && gap > -2f * halfLen;

        public bool Overlaps(float s, Vector2 q)
        {
            var pos = path.At(s); var dir = path.Dir(s); var right = CarPlanner.Right(dir);
            var d = q - pos;
            return Mathf.Abs(Vector2.Dot(d, dir)) < halfLen + PlayerRadius && Mathf.Abs(Vector2.Dot(d, right)) < halfWidth + PlayerRadius;
        }

        /// p0 = your position last frame, p1 = now (xz). onRoad = you're on the carriageway.
        public Events Step(float dt, Vector2 p0, Vector2 p1, bool onRoad)
        {
            var e = new Events();
            if (state == State.Hit || state == State.Done || dt <= 0f) return e;
            Relation(p1, out float gap, out float lat);
            bool inPath = AfterTurn && InPath(gap, lat);
            if (AfterTurn && gap < -(2f * halfLen + 2f)) Passed = true;

            // honk at you while you're on the road ahead of it (by road, round its corner too)
            bool honkable = !Passed && onRoad && gap > 0f && gap < HonkDistance && Mathf.Abs(lat) < 4.5f;   // also before its turn: 3 s warning at full speed
            if (honkable) { honkT -= dt; if (honkT <= 0f) { e.honk = true; honkT = HonkEvery; } }
            else honkT = 0f;

            switch (state)
            {
                case State.Driving:
                {
                    V = vStreet;   // the driver never brakes: same speed the whole way, corners included
                    if (inPath && gap > -0.5f && gap < PanicDistance) { state = State.Braking; e.screechOn = true; clearT = 0f; }
                    break;
                }
                case State.Braking:   // only the tyre screech: the car keeps its speed
                    V = vStreet;
                    clearT = inPath ? 0f : clearT + dt;
                    if (clearT > 0.35f || Passed) { state = State.Driving; e.screechOff = true; }
                    break;
                case State.Stopped:
                    V = 0f;
                    clearT = inPath ? 0f : clearT + dt;
                    if (clearT > 1.0f) state = State.Driving;
                    break;
            }

            // move, sweeping the hit test along the car's and your motion
            float ds = V * dt;
            int n = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(ds, (p1 - p0).magnitude) / 0.15f));
            for (int i = 1; i <= n; i++)
            {
                float f = i / (float)n;
                float si = S + ds * f;
                var q = Vector2.Lerp(p0, p1, f);
                if (V > 1.0f && Overlaps(si, q))
                {
                    S = si; state = State.Hit; e.hit = true; e.hitSpeed = V; e.hitAt = q;
                    return e;
                }
            }
            S += ds;
            if (S >= path.Length) state = State.Done;
            return e;
        }
    }
}

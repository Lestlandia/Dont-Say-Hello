using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello.EditorTools.City
{
    public static partial class CityMesher
    {
        /// The scripted first encounter: a street corner on the player's route (start -> office), 30-45% of the way,
        /// a few metres into the street you turn into, on the inside of the turn so the corner building hides him until
        /// you turn. Prefers a park (gate) next to it and a lamp over him; adds a lamp if none is close. Seeded.
        /// prof.encounterPixel overrides the spot (snapped onto the nearest sidewalk).
        public static void PlaceFirstEncounter(CityCtx c)
        {
            var d = c.d; var g = d.roads; var prm = c.prof;
            if (g.nodes.Count < 2 || d.start.x < 0 || d.destination.x < 0) { c.encounterNote = "no route"; return; }
            var rng = new System.Random(prm.seed * 977 + 13);

            // ---- route (Dijkstra with back pointers)
            int Nearest(Vector2 p) { int b = 0; float bd = float.MaxValue; for (int i = 0; i < g.nodes.Count; i++) { float q = (g.nodes[i] - p).sqrMagnitude; if (q < bd) { bd = q; b = i; } } return b; }
            int s = Nearest(d.start), t = Nearest(d.destination);
            if (!ShortestPath(g, s, t, out var nodes, out var edges)) { c.encounterNote = "start and office not connected"; return; }
            // world polylines per route edge, oriented along the route
            var legs = new List<List<Vector2>>();
            for (int k = 0; k < edges.Count; k++)
            {
                var e = g.edges[edges[k]];
                var pts = new List<Vector2>(); foreach (var p in e.pts) pts.Add(c.W(p));
                if (e.a != nodes[k]) pts.Reverse();
                legs.Add(pts);
                for (int i = c.route.Count == 0 ? 0 : 1; i < pts.Count; i++) c.route.Add(pts[i]);
            }
            float total = 0f; var cum = new float[nodes.Count];
            for (int k = 0; k < legs.Count; k++) { total += Len(legs[k]); cum[k + 1] = total; }
            if (total < 1f) { c.encounterNote = "route too short"; return; }

            // ---- manual spot
            if (prm.encounterPixel.x >= 0)
            {
                var want = c.W(prm.encounterPixel);
                if (SnapToSidewalk(c, want, out var pos, out var face))
                {
                    SetEncounter(c, pos, face, RouteFraction(c.route, pos, total), "manual (profile)");
                    EnsureLampNear(c, pos, face);
                    return;
                }
            }

            // ---- candidate corners
            var parkGates = new List<(Vector2 gate, List<Vector2> poly)>();
            foreach (var b in c.blocks)
            {
                if (b.src == null || !b.src.Park || b.p1 == null || b.p1.Count < 3) continue;
                var fence = Poly.InsetConvex(b.p1, 0.3f);
                if (fence.Count < 3) continue;
                int gi = 0; float gl = 0f;
                for (int i = 0; i < fence.Count; i++) { float l = (fence[(i + 1) % fence.Count] - fence[i]).magnitude; if (l > gl) { gl = l; gi = i; } }
                parkGates.Add(((fence[gi] + fence[(gi + 1) % fence.Count]) * 0.5f, b.p1));
            }
            float bestScore = float.NegativeInfinity; Vector2 bestPos = default, bestFace = default; float bestFrac = 0f; string bestNote = "";
            float lo = Mathf.Min(prm.encounterRouteMin, prm.encounterRouteMax), hi = Mathf.Max(prm.encounterRouteMin, prm.encounterRouteMax);
            for (int pass = 0; pass < 2 && float.IsNegativeInfinity(bestScore); pass++)
            {
                float a0 = pass == 0 ? lo : Mathf.Max(0.12f, lo - 0.15f), a1 = pass == 0 ? hi : Mathf.Min(0.75f, hi + 0.2f);
                for (int k = 1; k < nodes.Count - 1; k++)
                {
                    float frac = cum[k] / total;
                    if (frac < a0 || frac > a1) continue;
                    var inLeg = legs[k - 1]; var outLeg = legs[k];
                    Vector2 corner = inLeg[inLeg.Count - 1];
                    Vector2 dIn = (corner - PointBack(inLeg, 8f)).normalized, dOut = (PointAlong(outLeg, 8f) - corner).normalized;
                    float turn = Vector2.SignedAngle(dIn, dOut);   // + = left
                    if (Mathf.Abs(turn) < 35f) continue;
                    var e = g.edges[edges[k]];
                    float half = (e.bridge || e.connector ? d.roadWidthPx : e.width) * c.mpp * 0.5f + c.inset;
                    float outLen = Len(outLeg);
                    float along = Mathf.Min(13f, outLen * 0.45f);
                    if (along < 6f) continue;
                    foreach (int sideSign in new[] { turn > 0f ? 1 : -1, turn > 0f ? -1 : 1 })   // inside of the turn first
                    {
                        var at = PointAlong(outLeg, along, out var dir);
                        var n = new Vector2(-dir.y, dir.x) * sideSign;              // + = left of the walking direction
                        var pos = at + n * (half + Mathf.Max(0.8f, prm.sidewalkWidth - 0.7f));   // close to the wall
                        if (!InCrop(c, pos, c.size) || InsideBuildingLine(c, pos)) continue;
                        var cl = d.At(c.Px(pos)); if (cl == CityClass.Water || cl == CityClass.Wall) continue;
                        // hidden from the incoming street until the corner?
                        int seenFrom = 0;
                        foreach (float back in new[] { 12f, 20f, 30f, 45f })
                            if (back < Len(inLeg) && LineOfSight(c, PointBack(inLeg, back), pos)) seenFrom++;
                        float score = -Mathf.Abs(frac - (lo + hi) * 0.5f) * 6f - seenFrom * 1.5f + (sideSign == (turn > 0f ? 1 : -1) ? 0.3f : 0f);
                        string note = $"corner at {frac * 100f:0}% of the route, turn {Mathf.Abs(turn):0}°";
                        float lampD = NearestLamp(c, pos);
                        if (lampD < 7f) { score += 1f; note += ", under a lamp"; } else if (lampD < 12f) score += 0.5f;
                        foreach (var pg in parkGates)
                        {
                            float gd = (pg.gate - pos).magnitude;
                            if (gd < 10f) { score += 1.6f; note += ", by a park gate"; break; }
                            if (DistToPoly(pos, pg.poly) < 8f) { score += 0.8f; note += ", by a park"; break; }
                        }
                        if (seenFrom > 0) note += $" (visible from {seenFrom} points before the corner)";
                        score += (float)rng.NextDouble() * 0.4f;
                        if (score > bestScore) { bestScore = score; bestPos = pos; bestFace = -n; bestFrac = frac; bestNote = note; }
                    }
                }
            }
            if (float.IsNegativeInfinity(bestScore))
            {
                // no corner: a point on the route, on the sidewalk
                var at = PointAlong(c.route, total * (lo + hi) * 0.5f, out var dir);
                if (!SnapToSidewalk(c, at + new Vector2(dir.y, -dir.x) * 3f, out bestPos, out bestFace)) { c.encounterNote = "no spot found"; return; }
                bestFrac = (lo + hi) * 0.5f; bestNote = "no corner on the route, placed on the street";
            }
            SetEncounter(c, bestPos, bestFace, bestFrac, bestNote);
            EnsureLampNear(c, bestPos, bestFace);
        }

        /// Dijkstra over edge lengths with back pointers: the nodes and edges from s to t, in order.
        public static bool ShortestPath(Graph g, int s, int t, out List<int> nodes, out List<int> edges)
        {
            nodes = new List<int>(); edges = new List<int>();
            var eo = g.EdgesOf();
            var dist = new float[g.nodes.Count]; var prevE = new int[g.nodes.Count];
            for (int i = 0; i < dist.Length; i++) { dist[i] = float.PositiveInfinity; prevE[i] = -1; }
            var open = new SortedSet<(float, int)>(); dist[s] = 0f; open.Add((0f, s));
            while (open.Count > 0)
            {
                var (du, u) = open.Min; open.Remove(open.Min);
                if (du > dist[u]) continue;
                if (u == t) break;
                foreach (int ei in eo[u])
                {
                    var e = g.edges[ei]; int v = e.a == u ? e.b : e.a;
                    float nd = du + e.Length;
                    if (nd < dist[v]) { dist[v] = nd; prevE[v] = ei; open.Add((nd, v)); }
                }
            }
            if (float.IsInfinity(dist[t])) return false;
            nodes.Add(t);
            for (int v = t; v != s;) { int ei = prevE[v]; edges.Add(ei); var e = g.edges[ei]; v = e.a == v ? e.b : e.a; nodes.Add(v); }
            nodes.Reverse(); edges.Reverse();
            return true;
        }

        static void SetEncounter(CityCtx c, Vector2 pos, Vector2 face, float frac, string note)
        {
            c.hasEncounter = true; c.encounterPos = pos; c.encounterFacing = face.normalized; c.encounterRouteFraction = frac; c.encounterNote = note;
        }

        /// Lamp within 7 m so he's visible; otherwise one is added on his curb a few metres along.
        static void EnsureLampNear(CityCtx c, Vector2 pos, Vector2 face)
        {
            if (NearestLamp(c, pos) < 7f) return;
            var along = new Vector2(face.y, -face.x);
            var p = pos + face.normalized * 1.0f + along * 2.5f;
            if (InsideBuildingLine(c, p)) p = pos + face.normalized * 1.0f;
            c.lamps.Add((new Vector3(p.x, OnSlab(c, p) ? Slab : 0f, p.y), Mathf.Atan2(face.x, face.y) * Mathf.Rad2Deg));
            c.encounterNote += ", lamp added";
        }

        static float NearestLamp(CityCtx c, Vector2 p)
        {
            float best = float.MaxValue;
            foreach (var l in c.lamps) best = Mathf.Min(best, (new Vector2(l.pos.x, l.pos.z) - p).magnitude);
            return best;
        }

        /// Nearest point on a street's sidewalk (just off the curb), facing the street.
        static bool SnapToSidewalk(CityCtx c, Vector2 want, out Vector2 pos, out Vector2 face)
        {
            pos = want; face = Vector2.up;
            float bd = float.MaxValue; Vector2 bp = default, bn = default; float bh = 0f;
            foreach (var e in c.d.roads.edges)
            {
                float half = (e.bridge || e.connector ? c.d.roadWidthPx : e.width) * c.mpp * 0.5f + c.inset;
                for (int i = 1; i < e.pts.Count; i++)
                {
                    Vector2 a = c.W(e.pts[i - 1]), b = c.W(e.pts[i]);
                    var ab = b - a; float l2 = ab.sqrMagnitude; if (l2 < 1e-4f) continue;
                    float tt = Mathf.Clamp01(Vector2.Dot(want - a, ab) / l2);
                    var q = a + ab * tt; float dd = (want - q).magnitude;
                    if (dd < bd) { bd = dd; bp = q; bh = half; var nrm = new Vector2(-ab.y, ab.x).normalized; bn = Vector2.Dot(want - q, nrm) >= 0f ? nrm : -nrm; }
                }
            }
            if (bd == float.MaxValue) return false;
            pos = bp + bn * (bh + Mathf.Max(0.8f, c.prof.sidewalkWidth - 0.7f));
            face = -bn;
            return true;
        }

        /// True if nothing built (a block's building line) is between the two points.
        static bool LineOfSight(CityCtx c, Vector2 a, Vector2 b)
        {
            float l = (b - a).magnitude;
            for (float s = 1.5f; s < l - 1.5f; s += 1.5f)
            {
                var p = Vector2.Lerp(a, b, s / l);
                foreach (var g in c.BlocksNear(p))
                    if (g.p1 != null && g.src != null && !g.src.Park && Poly.InConvex(g.p1, p, -0.5f)) return false;
            }
            return true;
        }

        static float DistToPoly(Vector2 p, List<Vector2> poly)
        {
            if (Poly.InConvex(poly, p)) return 0f;
            float best = float.MaxValue;
            for (int i = 0; i < poly.Count; i++) best = Mathf.Min(best, Poly.DistToSeg(p, poly[i], poly[(i + 1) % poly.Count]));
            return best;
        }

        static float Len(List<Vector2> pts) { float l = 0f; for (int i = 1; i < pts.Count; i++) l += (pts[i] - pts[i - 1]).magnitude; return l; }

        static Vector2 PointAlong(List<Vector2> pts, float dist) => PointAlong(pts, dist, out _);

        static Vector2 PointAlong(List<Vector2> pts, float dist, out Vector2 dir)
        {
            dir = pts.Count > 1 ? (pts[1] - pts[0]).normalized : Vector2.up;
            for (int i = 1; i < pts.Count; i++)
            {
                float l = (pts[i] - pts[i - 1]).magnitude; if (l < 1e-4f) continue;
                dir = (pts[i] - pts[i - 1]) / l;
                if (dist <= l) return pts[i - 1] + dir * dist;
                dist -= l;
            }
            return pts[pts.Count - 1];
        }

        static Vector2 PointBack(List<Vector2> pts, float dist)
        {
            var r = new List<Vector2>(pts); r.Reverse();
            return PointAlong(r, dist);
        }

        static float RouteFraction(List<Vector2> route, Vector2 p, float total)
        {
            float best = float.MaxValue, at = 0f, walked = 0f;
            for (int i = 1; i < route.Count; i++)
            {
                float dd = Poly.DistToSeg(p, route[i - 1], route[i]);
                if (dd < best) { best = dd; at = walked; }
                walked += (route[i] - route[i - 1]).magnitude;
            }
            return at / Mathf.Max(1f, total);
        }
    }
}

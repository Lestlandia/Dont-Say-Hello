using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello.EditorTools.City
{
    /// Roof checks for the generator tests (off in the game): how many mansards the old roof got wrong (slope corner
    /// outside the footprint, lot too shallow) and whether the new one covers each footprint exactly once.
    public static class RoofStats
    {
        public static bool On;
        /// Tests only: build the old mansard (before/after comparisons).
        public static bool LegacyRoofs;
        static readonly object gate = new object();
        public static int roofs, legacyOutside, legacyShallow, flat, areaMismatch, slopeOutside;
        public static float worstArea;

        public static void Reset() { lock (gate) { roofs = legacyOutside = legacyShallow = flat = areaMismatch = slopeOutside = 0; worstArea = 0f; } }
        public static string Report() { lock (gate) return $"{roofs} mansard roofs; old roof: {legacyOutside} with a slope corner outside the house, {legacyShallow} on lots under 2.4 m deep; new roof: {flat} flat with parapet, {areaMismatch} not covering the footprint exactly (worst {worstArea:0.00} m2), {slopeOutside} slope points outside"; }

        static bool Outside(List<Vector2> F, Vector2 p)
        {
            if (Poly.InPolygon(F, p)) return false;
            for (int i = 0; i < F.Count; i++) if (DistSeg(p, F[i], F[(i + 1) % F.Count]) < 0.05f) return false;
            return true;
        }
        static float DistSeg(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a; float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (a + ab * t - p).magnitude;
        }

        public static void Legacy(List<Vector2> F, Vector2 i0, Vector2 i1, bool shallow)
        {
            bool outside = Outside(F, i0) || Outside(F, i1);
            lock (gate) { roofs++; if (outside) legacyOutside++; if (shallow) legacyShallow++; }
        }

        public static void Count(List<Vector2> F, List<Vector2> slope, List<Vector2> top, float m, Vector2 f0, Vector2 nIn, bool isFlat)
        {
            if (isFlat) { lock (gate) flat++; return; }
            float a = Mathf.Abs(Poly.SignedArea(F)), s = slope != null && slope.Count >= 3 ? Mathf.Abs(Poly.SignedArea(slope)) : 0f, t = top != null && top.Count >= 3 ? Mathf.Abs(Poly.SignedArea(top)) : 0f;
            float err = Mathf.Abs(a - s - t);
            int outside = 0;
            if (slope != null) foreach (var q in slope) { float dd = Vector2.Dot(q - f0, nIn); if (dd < -0.01f || dd > m + 0.01f || Outside(F, q)) outside++; }
            lock (gate) { if (err > 0.05f + a * 0.005f) areaMismatch++; worstArea = Mathf.Max(worstArea, err); if (outside > 0) slopeOutside++; }
        }
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello.EditorTools.City
{
    /// Crack-free ground: the ground is built from many separate pieces (2.5 m grid cells, cells cut around the sidewalk
    /// slabs, merged countryside quads, sidewalk strips, bridge decks, chunk borders). Wherever a corner of one piece lies on
    /// the edge of a neighbouring piece (a T-junction), the PS1 vertex snapping moves the corner but not the edge and a
    /// hairline crack opens. This pass finds every such corner on the flat walkable layers and splits the neighbouring
    /// triangle there, so all pieces meet vertex to vertex.
    public static partial class CityMesher
    {
        const float SeamEps = 0.003f;   // 3 mm: on the edge
        const float SeamCell = 2f;      // spatial hash cell (m)

        struct FlatRef { public MeshData m; public int tri; public bool count; }

        static bool IsFlatLayer(int mat) =>
            mat == (int)CM.Asphalt || mat == (int)CM.Ground || mat == (int)CM.Sidewalk || mat == (int)CM.Water
            || mat == (int)CM.Stone || mat == (int)CM.Concrete || mat == (int)CM.Grass;

        static bool FlatUp(MeshData m, int tri, out float y)
        {
            Vector3 a = m.v[m.t[tri]], b = m.v[m.t[tri + 1]], c = m.v[m.t[tri + 2]];
            y = a.y;
            if (Mathf.Abs(b.y - a.y) > 0.001f || Mathf.Abs(c.y - a.y) > 0.001f) return false;
            return Mathf.Abs(Vector3.Cross(b - a, c - a).y) > 1e-5f;
        }

        static long HKey(int x, int z, int ymm) => ((long)(x & 0xFFFFF) << 40) | ((long)(z & 0xFFFFF) << 20) | (long)(ymm & 0xFFFFF);

        /// Splits flat triangles at every vertex of another flat triangle (same height) that lies on one of their edges.
        /// Returns the number of T-junctions found (0 = the ground is watertight).
        /// countIn: count only the T-junctions on triangles of these chunks (a region's own; the ring around it is welded too).
        public static int WeldFlat(CityCtx c, RectInt? countIn = null)
        {
            // every vertex of a flat up-facing triangle, hashed by position and height (mm)
            var pts = new Dictionary<long, List<Vector3>>();
            var seen = new HashSet<(int, int, int)>();
            var tris = new List<FlatRef>();
            foreach (var kv in c.chunks.chunks)
            {
                if (!IsFlatLayer(kv.Key.Item3)) continue;
                var m = kv.Value;
                bool count = !countIn.HasValue || ChunkIn(kv.Key, countIn.Value);
                for (int i = 0; i + 2 < m.t.Count; i += 3)
                {
                    if (!FlatUp(m, i, out float y)) continue;
                    if (count) tris.Add(new FlatRef { m = m, tri = i, count = count });   // a region splits only its own triangles
                    int ymm = Mathf.RoundToInt(y * 1000f);
                    for (int k = 0; k < 3; k++)
                    {
                        var p = m.v[m.t[i + k]];
                        var q = (Mathf.RoundToInt(p.x * 1000f), Mathf.RoundToInt(p.z * 1000f), ymm);
                        if (!seen.Add(q)) continue;
                        long key = HKey(Mathf.FloorToInt(p.x / SeamCell), Mathf.FloorToInt(p.z / SeamCell), ymm);
                        if (!pts.TryGetValue(key, out var l)) pts[key] = l = new List<Vector3>();
                        l.Add(p);
                    }
                }
            }

            int found = 0;
            var splits = new Dictionary<MeshData, List<(int tri, List<Vector3> ring)>>();
            var onEdge = new List<(float t, Vector3 p)>();
            foreach (var fr in tris)
            {
                var m = fr.m;
                Vector3 a = m.v[m.t[fr.tri]], b = m.v[m.t[fr.tri + 1]], cc = m.v[m.t[fr.tri + 2]];
                int ymm = Mathf.RoundToInt(a.y * 1000f);
                List<Vector3> ring = null;
                Vector3[] cs = { a, b, cc };
                for (int e = 0; e < 3; e++)
                {
                    Vector3 p0 = cs[e], p1 = cs[(e + 1) % 3];
                    Vector2 e0 = new Vector2(p0.x, p0.z), e1 = new Vector2(p1.x, p1.z), ed = e1 - e0;
                    float len2 = ed.sqrMagnitude; if (len2 < 1e-8f) continue;
                    float len = Mathf.Sqrt(len2);
                    onEdge.Clear();
                    int x0 = Mathf.FloorToInt((Mathf.Min(e0.x, e1.x) - SeamEps) / SeamCell), x1 = Mathf.FloorToInt((Mathf.Max(e0.x, e1.x) + SeamEps) / SeamCell);
                    int z0 = Mathf.FloorToInt((Mathf.Min(e0.y, e1.y) - SeamEps) / SeamCell), z1 = Mathf.FloorToInt((Mathf.Max(e0.y, e1.y) + SeamEps) / SeamCell);
                    for (int hx = x0; hx <= x1; hx++)
                        for (int hz = z0; hz <= z1; hz++)
                        {
                            if (!pts.TryGetValue(HKey(hx, hz, ymm), out var l)) continue;
                            foreach (var p in l)
                            {
                                Vector2 q = new Vector2(p.x, p.z) - e0;
                                float t = Vector2.Dot(q, ed) / len2;
                                if (t * len <= SeamEps || (1f - t) * len <= SeamEps) continue;   // an end point (or beyond)
                                float dist = Mathf.Abs(q.x * ed.y - q.y * ed.x) / len;
                                if (dist > SeamEps) continue;
                                onEdge.Add((t, new Vector3(e0.x + ed.x * t, a.y, e0.y + ed.y * t)));
                            }
                        }
                    if (onEdge.Count == 0) { if (ring != null) ring.Add(p0); continue; }
                    if (ring == null) { ring = new List<Vector3>(); for (int k = 0; k <= e; k++) ring.Add(cs[k]); }
                    else ring.Add(p0);
                    onEdge.Sort((u, v) => u.t.CompareTo(v.t));
                    float lastT = -1f;
                    foreach (var oe in onEdge) { if ((oe.t - lastT) * len > SeamEps) { ring.Add(oe.p); if (fr.count) found++; lastT = oe.t; } }
                }
                if (ring == null) continue;
                if (!splits.TryGetValue(m, out var sl)) splits[m] = sl = new List<(int, List<Vector3>)>();
                sl.Add((fr.tri, ring));
            }

            // re-triangulate the split triangles: a fan from a corner if only its opposite edge was split, else from the centre
            foreach (var kv in splits)
            {
                var m = kv.Key;
                var drop = new HashSet<int>();
                foreach (var (tri, ring) in kv.Value)
                {
                    int ia = m.t[tri], ib = m.t[tri + 1], ic = m.t[tri + 2];
                    Vector3 A = m.v[ia], B = m.v[ib], C = m.v[ic];
                    Vector3 nrm = m.n[ia];
                    Vector2 uvA = m.uv[ia], uvB = m.uv[ib], uvC = m.uv[ic];
                    Vector2 UV(Vector3 p)
                    {
                        // barycentric in x/z
                        Vector2 a2 = new Vector2(A.x, A.z), b2 = new Vector2(B.x, B.z), c2 = new Vector2(C.x, C.z), p2 = new Vector2(p.x, p.z);
                        float den = (b2.y - c2.y) * (a2.x - c2.x) + (c2.x - b2.x) * (a2.y - c2.y);
                        if (Mathf.Abs(den) < 1e-9f) return uvA;
                        float wa = ((b2.y - c2.y) * (p2.x - c2.x) + (c2.x - b2.x) * (p2.y - c2.y)) / den;
                        float wb = ((c2.y - a2.y) * (p2.x - c2.x) + (a2.x - c2.x) * (p2.y - c2.y)) / den;
                        return uvA * wa + uvB * wb + uvC * (1f - wa - wb);
                    }
                    var idx = new List<int>(ring.Count);
                    foreach (var p in ring)
                    {
                        if ((p - A).sqrMagnitude < 1e-8f) idx.Add(ia);
                        else if ((p - B).sqrMagnitude < 1e-8f) idx.Add(ib);
                        else if ((p - C).sqrMagnitude < 1e-8f) idx.Add(ic);
                        else idx.Add(m.Add(p, nrm, UV(p)));
                    }
                    drop.Add(tri);
                    // the original winding order A,B,C is kept by walking the ring in the same order
                    int ra = ring.IndexOf(A), rb = ring.IndexOf(B), rc = ring.IndexOf(C);
                    int n = ring.Count;
                    int splitEdges = (rb - ra != 1 ? 1 : 0) + (rc - rb != 1 ? 1 : 0) + (n - rc != 1 ? 1 : 0);
                    if (splitEdges == 1)
                    {
                        // fan from the corner opposite the split edge
                        int apex = rb - ra != 1 ? rc : rc - rb != 1 ? ra : rb;
                        for (int k = 1; k < n - 1; k++) m.Tri(idx[apex], idx[(apex + k) % n], idx[(apex + k + 1) % n]);
                    }
                    else
                    {
                        var cen = (A + B + C) / 3f;
                        int ci = m.Add(cen, nrm, UV(cen));
                        for (int k = 0; k < n; k++) m.Tri(ci, idx[k], idx[(k + 1) % n]);
                    }
                }
                // remove the replaced triangles
                var nt = new List<int>(m.t.Count);
                for (int i = 0; i + 2 < m.t.Count; i += 3) if (!drop.Contains(i)) { nt.Add(m.t[i]); nt.Add(m.t[i + 1]); nt.Add(m.t[i + 2]); }
                m.t.Clear(); m.t.AddRange(nt);
            }
            return found;
        }

        /// Validator: samples every street centre line every 2 m and checks that a flat walkable triangle (asphalt, sidewalk,
        /// bridge deck...) covers the point within 30 cm of street level. Returns the number of uncovered samples (holes).
        public static int CheckStreetCoverage(CityCtx c, out int samples, List<Vector2> holes = null, Rect? only = null)
        {
            var hash = new Dictionary<(int, int), List<(MeshData m, int tri)>>();
            const float H = 4f;
            foreach (var kv in c.chunks.chunks)
            {
                if (!IsFlatLayer(kv.Key.Item3)) continue;
                var m = kv.Value;
                for (int i = 0; i + 2 < m.t.Count; i += 3)
                {
                    if (!FlatUp(m, i, out float y) || y < -0.3f || y > 0.5f) continue;
                    Vector3 a = m.v[m.t[i]], b = m.v[m.t[i + 1]], cc = m.v[m.t[i + 2]];
                    int x0 = Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, cc.x)) / H), x1 = Mathf.FloorToInt(Mathf.Max(a.x, Mathf.Max(b.x, cc.x)) / H);
                    int z0 = Mathf.FloorToInt(Mathf.Min(a.z, Mathf.Min(b.z, cc.z)) / H), z1 = Mathf.FloorToInt(Mathf.Max(a.z, Mathf.Max(b.z, cc.z)) / H);
                    for (int x = x0; x <= x1; x++) for (int z = z0; z <= z1; z++)
                        {
                            if (!hash.TryGetValue((x, z), out var l)) hash[(x, z)] = l = new List<(MeshData, int)>();
                            l.Add((m, i));
                        }
                }
            }
            bool Covered(Vector2 p)
            {
                if (!hash.TryGetValue((Mathf.FloorToInt(p.x / H), Mathf.FloorToInt(p.y / H)), out var l)) return false;
                foreach (var (m, i) in l)
                {
                    Vector3 a = m.v[m.t[i]], b = m.v[m.t[i + 1]], cc = m.v[m.t[i + 2]];
                    float d1 = (p.x - b.x) * (a.z - b.z) - (a.x - b.x) * (p.y - b.z);
                    float d2 = (p.x - cc.x) * (b.z - cc.z) - (b.x - cc.x) * (p.y - cc.z);
                    float d3 = (p.x - a.x) * (cc.z - a.z) - (cc.x - a.x) * (p.y - a.z);
                    bool neg = d1 < -1e-6f || d2 < -1e-6f || d3 < -1e-6f, pos = d1 > 1e-6f || d2 > 1e-6f || d3 > 1e-6f;
                    if (!(neg && pos)) return true;
                }
                return false;
            }
            int bad = 0; samples = 0;
            foreach (var e in c.d.roads.edges)
            {
                for (int k = 1; k < e.pts.Count; k++)
                {
                    Vector2 a = c.W(e.pts[k - 1]), b = c.W(e.pts[k]);
                    if (only.HasValue && !Expand(only.Value, 2f).Overlaps(Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y)))) continue;
                    float len = (b - a).magnitude; int n = Mathf.Max(1, Mathf.CeilToInt(len / 2f));
                    for (int s = 0; s < n; s++)
                    {
                        var p = Vector2.Lerp(a, b, s / (float)n);
                        if (only.HasValue && !(p.x >= only.Value.xMin && p.y >= only.Value.yMin && p.x < only.Value.xMax && p.y < only.Value.yMax)) continue;
                        if (c.boundary != null && !InTown(c, p, -2f)) continue;
                        if (OnSlab(c, p)) continue;   // the street line runs under a block (sidewalk slab or a building over it)
                        samples++;
                        if (!Covered(p)) { bad++; if (holes != null && holes.Count < 50) holes.Add(p); }
                    }
                }
            }
            return bad;
        }
    }
}

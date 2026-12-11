using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello.EditorTools.City
{
    /// Plain 2D polygon helpers (x = east, y = north). No Unity engine calls, so it can be tested outside the editor.
    public static class Poly
    {
        public static float SignedArea(IList<Vector2> p)
        {
            float a = 0f;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) a += (p[j].x * p[i].y - p[i].x * p[j].y);
            return a * 0.5f;
        }

        public static Vector2 Centroid(IList<Vector2> p)
        {
            float a = 0f, cx = 0f, cy = 0f;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
            {
                float f = p[j].x * p[i].y - p[i].x * p[j].y;
                a += f; cx += (p[j].x + p[i].x) * f; cy += (p[j].y + p[i].y) * f;
            }
            if (Mathf.Abs(a) < 1e-6f)
            {
                var s = Vector2.zero; foreach (var v in p) s += v; return s / Mathf.Max(1, p.Count);
            }
            return new Vector2(cx, cy) / (3f * a);
        }

        static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

        /// Counter-clockwise convex hull (monotone chain).
        public static List<Vector2> ConvexHull(List<Vector2> pts)
        {
            var p = new List<Vector2>(pts);
            p.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            if (p.Count < 3) return p;
            var h = new Vector2[p.Count * 2];
            int k = 0;
            for (int i = 0; i < p.Count; i++) { while (k >= 2 && Cross(h[k - 2], h[k - 1], p[i]) <= 0) k--; h[k++] = p[i]; }
            for (int i = p.Count - 2, t = k + 1; i >= 0; i--) { while (k >= t && Cross(h[k - 2], h[k - 1], p[i]) <= 0) k--; h[k++] = p[i]; }
            var res = new List<Vector2>(k - 1);
            for (int i = 0; i < k - 1; i++) res.Add(h[i]);
            return res;
        }

        /// Keeps the part of a convex polygon where dot(n, x - o) >= 0.
        public static List<Vector2> ClipHalfPlane(List<Vector2> poly, Vector2 o, Vector2 n)
        {
            var res = new List<Vector2>(poly.Count + 2);
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
                float da = Vector2.Dot(n, a - o), db = Vector2.Dot(n, b - o);
                if (da >= 0) res.Add(a);
                if ((da >= 0) != (db >= 0)) res.Add(a + (b - a) * (da / (da - db)));
            }
            return res;
        }

        /// Intersection of a convex polygon with a convex (CCW) clip polygon.
        public static List<Vector2> ClipConvex(List<Vector2> poly, IList<Vector2> clip)
        {
            var r = poly;
            for (int i = 0; i < clip.Count && r.Count >= 3; i++)
            {
                Vector2 a = clip[i], b = clip[(i + 1) % clip.Count], d = b - a;
                r = ClipHalfPlane(r, a, new Vector2(-d.y, d.x));
            }
            return r;
        }

        /// Shrinks a CCW convex polygon by d (robust: clips with every offset edge). Empty if it vanishes.
        public static List<Vector2> InsetConvex(List<Vector2> poly, float d)
        {
            var r = new List<Vector2>(poly);
            for (int i = 0; i < poly.Count && r.Count >= 3; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Count], e = b - a;
                if (e.sqrMagnitude < 1e-8f) continue;
                var n = new Vector2(-e.y, e.x).normalized;
                r = ClipHalfPlane(r, a + n * d, n);
            }
            return r.Count >= 3 && SignedArea(r) > 0.01f ? r : new List<Vector2>();
        }

        public static bool InConvex(IList<Vector2> poly, Vector2 p, float eps = 0f)
        {
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
                if (Cross(a, b, p) < -eps * (b - a).magnitude) return false;
            }
            return poly.Count >= 3;
        }

        public static bool InPolygon(IList<Vector2> poly, Vector2 p)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if (((poly[i].y > p.y) != (poly[j].y > p.y)) &&
                    (p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)) c = !c;
            return c;
        }

        /// Largest circle that fits in a convex polygon, approximated by the smallest edge distance from the centroid.
        public static float InRadius(IList<Vector2> poly)
        {
            var c = Centroid(poly);
            float r = float.MaxValue;
            for (int i = 0; i < poly.Count; i++) r = Mathf.Min(r, DistToLine(c, poly[i], poly[(i + 1) % poly.Count]));
            return r;
        }

        public static float DistToLine(Vector2 p, Vector2 a, Vector2 b)
        {
            var e = b - a; float l = e.magnitude; if (l < 1e-6f) return (p - a).magnitude;
            return Mathf.Abs(e.x * (p.y - a.y) - e.y * (p.x - a.x)) / l;
        }

        public static float DistToSeg(Vector2 p, Vector2 a, Vector2 b)
        {
            var e = b - a; float l2 = e.sqrMagnitude;
            float t = l2 < 1e-9f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, e) / l2);
            return (p - (a + e * t)).magnitude;
        }

        /// Douglas-Peucker on an open polyline.
        public static List<Vector2> Simplify(List<Vector2> pts, float eps)
        {
            if (pts.Count < 3) return new List<Vector2>(pts);
            var keep = new bool[pts.Count];
            keep[0] = keep[pts.Count - 1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, pts.Count - 1));
            while (stack.Count > 0)
            {
                var (s, e) = stack.Pop();
                float best = 0f; int bi = -1;
                for (int i = s + 1; i < e; i++)
                {
                    float d = DistToSeg(pts[i], pts[s], pts[e]);
                    if (d > best) { best = d; bi = i; }
                }
                if (bi >= 0 && best > eps) { keep[bi] = true; stack.Push((s, bi)); stack.Push((bi, e)); }
            }
            var res = new List<Vector2>();
            for (int i = 0; i < pts.Count; i++) if (keep[i]) res.Add(pts[i]);
            return res;
        }

        /// Douglas-Peucker on a closed loop (split at the two points farthest apart).
        public static List<Vector2> SimplifyClosed(List<Vector2> loop, float eps)
        {
            if (loop.Count < 4) return new List<Vector2>(loop);
            int a = 0, b = 0; float best = -1f;
            for (int i = 0; i < loop.Count; i++)
            {
                float d = (loop[i] - loop[0]).sqrMagnitude;
                if (d > best) { best = d; b = i; }
            }
            var first = new List<Vector2>(); var second = new List<Vector2>();
            for (int i = a; i <= b; i++) first.Add(loop[i]);
            for (int i = b; i < loop.Count; i++) second.Add(loop[i]);
            second.Add(loop[a]);
            var s1 = Simplify(first, eps); var s2 = Simplify(second, eps);
            s1.RemoveAt(s1.Count - 1);
            s2.RemoveAt(s2.Count - 1);
            s1.AddRange(s2);
            return s1;
        }

        /// Cleans a convex CCW polygon: drops nearly straight vertices and merges very short edges.
        public static List<Vector2> CleanConvex(List<Vector2> poly, float minEdge, float minTurnDeg)
        {
            var p = new List<Vector2>(poly);
            for (int guard = 0; guard < 200 && p.Count > 3; guard++)
            {
                bool changed = false;
                // nearly straight vertices
                for (int i = 0; i < p.Count && p.Count > 3; i++)
                {
                    Vector2 a = p[(i + p.Count - 1) % p.Count], b = p[i], c = p[(i + 1) % p.Count];
                    float turn = Vector2.Angle(b - a, c - b);
                    if (turn < minTurnDeg) { p.RemoveAt(i); changed = true; break; }
                }
                if (changed) continue;
                // shortest edge
                int si = -1; float sl = minEdge;
                for (int i = 0; i < p.Count; i++)
                {
                    float l = (p[(i + 1) % p.Count] - p[i]).magnitude;
                    if (l < sl) { sl = l; si = i; }
                }
                if (si < 0) break;
                int n = p.Count;
                Vector2 a0 = p[(si + n - 1) % n], a1 = p[si], b0 = p[(si + 1) % n], b1 = p[(si + 2) % n];
                Vector2 mid = (a1 + b0) * 0.5f;
                if (LineIntersect(a0, a1, b0, b1, out var x) && (x - mid).magnitude < minEdge * 1.5f) mid = x;
                p[si] = mid;
                p.RemoveAt((si + 1) % n);
            }
            return p;
        }

        public static bool LineIntersect(Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1, out Vector2 x)
        {
            Vector2 r = a1 - a0, s = b1 - b0;
            float d = r.x * s.y - r.y * s.x;
            if (Mathf.Abs(d) < 1e-6f) { x = default; return false; }
            float t = ((b0.x - a0.x) * s.y - (b0.y - a0.y) * s.x) / d;
            x = a0 + r * t;
            return true;
        }

        public static bool SegIntersect(Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1, out float ta)
        {
            Vector2 r = a1 - a0, s = b1 - b0;
            float d = r.x * s.y - r.y * s.x;
            ta = 0f;
            if (Mathf.Abs(d) < 1e-9f) return false;
            float t = ((b0.x - a0.x) * s.y - (b0.y - a0.y) * s.x) / d;
            float u = ((b0.x - a0.x) * r.y - (b0.y - a0.y) * r.x) / d;
            ta = t;
            return t >= 0f && t <= 1f && u >= 0f && u <= 1f;
        }

        /// Ear clipping for a simple CCW polygon. Returns triangle indices, or null if it fails.
        public static List<int> Triangulate(IList<Vector2> poly)
        {
            int n = poly.Count;
            var tris = new List<int>();
            if (n < 3) return null;
            var idx = new List<int>(); for (int i = 0; i < n; i++) idx.Add(i);
            int guard = 0;
            while (idx.Count > 3 && guard++ < n * n)
            {
                bool clipped = false;
                for (int i = 0; i < idx.Count; i++)
                {
                    int ia = idx[(i + idx.Count - 1) % idx.Count], ib = idx[i], ic = idx[(i + 1) % idx.Count];
                    Vector2 a = poly[ia], b = poly[ib], c = poly[ic];
                    if (Cross(a, b, c) <= 1e-7f) continue;
                    bool inside = false;
                    for (int k = 0; k < idx.Count && !inside; k++)
                    {
                        int ik = idx[k];
                        if (ik == ia || ik == ib || ik == ic) continue;
                        var p = poly[ik];
                        if (Cross(a, b, p) >= 0 && Cross(b, c, p) >= 0 && Cross(c, a, p) >= 0) inside = true;
                    }
                    if (inside) continue;
                    tris.Add(ia); tris.Add(ib); tris.Add(ic);
                    idx.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped) return null;
            }
            if (idx.Count == 3) { tris.Add(idx[0]); tris.Add(idx[1]); tris.Add(idx[2]); }
            return tris;
        }
    }

    /// Collects vertices/triangles for one material in one chunk. Turned into a Unity Mesh by the builder.
    public class MeshData
    {
        public readonly List<Vector3> v = new List<Vector3>();
        public readonly List<Vector3> n = new List<Vector3>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<int> t = new List<int>();
        readonly Dictionary<long, int> shared = new Dictionary<long, int>();

        public int Add(Vector3 p, Vector3 normal, Vector2 uv0) { v.Add(p); n.Add(normal); uv.Add(uv0); return v.Count - 1; }

        /// Empties the lists (keeps their capacity): the plan pass reuses one scratch mesh for everything it throws away.
        public void Clear() { v.Clear(); n.Clear(); uv.Clear(); t.Clear(); shared.Clear(); }

        // ---- pool: the streamed regions build thousands of these on worker threads; growing fresh lists every time made
        // so much garbage that the (stop-the-world) collector froze the game right after blackout jumps. A mesh that has
        // been uploaded comes back here with its list capacity and is reused by the next region.
        static readonly System.Collections.Concurrent.ConcurrentBag<MeshData> pool = new System.Collections.Concurrent.ConcurrentBag<MeshData>();
        static int pooled;
        public static MeshData Rent()
        {
            if (pool.TryTake(out var m)) { System.Threading.Interlocked.Decrement(ref pooled); return m; }
            return new MeshData();
        }
        /// Give it back once its data is copied into a Mesh (keeps at most ~1500, big ones are dropped).
        public static void Return(MeshData m)
        {
            if (m == null || m.v.Capacity > 200000 || pooled > 1500) return;
            m.Clear();
            System.Threading.Interlocked.Increment(ref pooled);
            pool.Add(m);
        }

        /// A vertex shared between quads (flat ground grids): same key = same vertex.
        public int Shared(long key, Vector3 p, Vector3 normal, Vector2 uv0)
        {
            if (shared.TryGetValue(key, out int i)) return i;
            i = Add(p, normal, uv0); shared[key] = i; return i;
        }

        public void Tri(int a, int b, int c) { t.Add(a); t.Add(b); t.Add(c); }
        public void Quad(int a, int b, int c, int d) { Tri(a, b, c); Tri(a, c, d); }

        /// Vertical wall from a to b (2D, x/z), between heights y0..y1, facing to the right of a->b.
        /// Split into columns of at most colW metres and the given row heights, so vertex lighting works.
        /// uStart: texture u at a (metres / uScale). vScale: metres per texture v.
        public void Wall(Vector2 a, Vector2 b, float y0, float y1, float colW, IList<float> rows, float uStart, float uScale, float vScale)
        {
            float len = (b - a).magnitude;
            if (len < 1e-3f || y1 - y0 < 1e-3f) return;
            var d = (b - a) / len;
            var normal = new Vector3(d.y, 0f, -d.x);
            int cols = Mathf.Max(1, Mathf.CeilToInt(len / colW));
            var ys = new List<float> { y0 };
            if (rows != null) foreach (var r in rows) if (r > y0 + 0.05f && r < y1 - 0.05f) ys.Add(r);
            ys.Add(y1);
            int baseIdx = v.Count;
            for (int c = 0; c <= cols; c++)
            {
                float s = len * c / cols;
                var p = a + d * s;
                foreach (var y in ys) Add(new Vector3(p.x, y, p.y), normal, new Vector2((uStart + s) / uScale, y / vScale));
            }
            int rowsN = ys.Count;
            for (int c = 0; c < cols; c++)
                for (int r = 0; r < rowsN - 1; r++)
                {
                    int i0 = baseIdx + c * rowsN + r, i1 = baseIdx + (c + 1) * rowsN + r;
                    // a->b with the normal on the right: (bottom-left, top-left, top-right, bottom-right) is clockwise seen from the front
                    Quad(i0, i0 + 1, i1 + 1, i1);
                }
        }

        /// Horizontal convex polygon at height y, facing up (CCW in x/z seen from above), UV = world metres / uvScale.
        public void Flat(IList<Vector2> poly, float y, float uvScale, bool up = true)
        {
            if (poly.Count < 3) return;
            int b = v.Count;
            var nn = up ? Vector3.up : Vector3.down;
            foreach (var p in poly) Add(new Vector3(p.x, y, p.y), nn, p / uvScale);
            for (int i = 1; i < poly.Count - 1; i++)
                if (up) Tri(b, b + i + 1, b + i); else Tri(b, b + i, b + i + 1);
        }

        /// Horizontal simple polygon (may be concave) via ear clipping; falls back to a fan.
        public void FlatConcave(IList<Vector2> poly, float y, float uvScale)
        {
            var tris = Poly.Triangulate(poly);
            if (tris == null) { Flat(poly, y, uvScale); return; }
            int b = v.Count;
            foreach (var p in poly) Add(new Vector3(p.x, y, p.y), Vector3.up, p / uvScale);
            for (int i = 0; i < tris.Count; i += 3) Tri(b + tris[i], b + tris[i + 2], b + tris[i + 1]);
        }

        public int Vertices => v.Count;

        /// Triangles whose winding (Unity: clockwise seen from the front) disagrees with their stored vertex normals,
        /// i.e. faces that would be culled from the side they are lit from. Degenerate triangles are skipped.
        public int CountInward()
        {
            int bad = 0;
            for (int i = 0; i + 2 < t.Count; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                var f = Vector3.Cross(b - a, c - a);
                if (f.sqrMagnitude < 1e-10f) continue;
                var sn = n[t[i]] + n[t[i + 1]] + n[t[i + 2]];
                if (sn.sqrMagnitude < 1e-8f) continue;
                if (Vector3.Dot(f, sn) < 0f) bad++;
            }
            return bad;
        }
    }

    /// MeshData per (chunk, material).
    public class ChunkSet
    {
        public readonly float size;
        public readonly Dictionary<(int, int, int), MeshData> chunks = new Dictionary<(int, int, int), MeshData>();
        public ChunkSet(float size) { this.size = size; }

        /// Data-only pass (CityMesher.Plan): every Get returns one scratch mesh that is emptied now and then, so the
        /// builders run unchanged (they still produce spawn points, fronts...) but no geometry is kept.
        public bool discard;
        MeshData scratch;

        public MeshData Get(Vector2 at, int material)
        {
            if (discard)
            {
                if (scratch == null) scratch = new MeshData();
                else if (scratch.v.Count > 20000 || scratch.t.Count > 60000) scratch.Clear();
                return scratch;
            }
            var key = (Mathf.FloorToInt(at.x / size), Mathf.FloorToInt(at.y / size), material);
            if (!chunks.TryGetValue(key, out var m)) chunks[key] = m = MeshData.Rent();
            return m;
        }
    }
}

namespace DontSayHello.EditorTools.City
{
    /// Points with radii in a uniform grid: "is anything within r of p" and "nearest point" without scanning the whole list.
    /// Read-only once built (safe to share between threads).
    public class PointIndex
    {
        const float S = 8f;
        readonly Dictionary<(int, int), List<int>> grid = new Dictionary<(int, int), List<int>>();
        readonly List<(Vector2 p, float r)> pts;
        readonly float maxR;
        public int Count => pts.Count;

        public PointIndex(List<(Vector2 p, float r)> src)
        {
            pts = new List<(Vector2, float)>(src);
            for (int i = 0; i < pts.Count; i++)
            {
                maxR = Mathf.Max(maxR, pts[i].r);
                var k = (Mathf.FloorToInt(pts[i].p.x / S), Mathf.FloorToInt(pts[i].p.y / S));
                if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
                l.Add(i);
            }
        }

        /// Any point with |q - p| < q.r + r?
        public bool Any(Vector2 p, float r)
        {
            float reach = r + maxR;
            int x0 = Mathf.FloorToInt((p.x - reach) / S), x1 = Mathf.FloorToInt((p.x + reach) / S);
            int z0 = Mathf.FloorToInt((p.y - reach) / S), z1 = Mathf.FloorToInt((p.y + reach) / S);
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    if (!grid.TryGetValue((x, z), out var l)) continue;
                    foreach (int i in l) { var q = pts[i]; float rr = q.r + r; if ((q.p - p).sqrMagnitude < rr * rr) return true; }
                }
            return false;
        }

        /// Distance to the nearest point (ignoring radii), or float.MaxValue if none is within maxDist.
        public float Nearest(Vector2 p, float maxDist)
        {
            float best = float.MaxValue, b2 = maxDist * maxDist;
            int x0 = Mathf.FloorToInt((p.x - maxDist) / S), x1 = Mathf.FloorToInt((p.x + maxDist) / S);
            int z0 = Mathf.FloorToInt((p.y - maxDist) / S), z1 = Mathf.FloorToInt((p.y + maxDist) / S);
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    if (!grid.TryGetValue((x, z), out var l)) continue;
                    foreach (int i in l) { float d2 = (pts[i].p - p).sqrMagnitude; if (d2 <= b2) { b2 = d2; best = Mathf.Sqrt(d2); } }
                }
            return best;
        }
    }
}

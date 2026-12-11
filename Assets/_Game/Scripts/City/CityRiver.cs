using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello.EditorTools.City
{
    /// The river as smooth geometry instead of 2.5 m raster cells: banks offset from the seeded centre line,
    /// vertical quay walls, water, a railing + invisible wall along every bank except where a bridge deck lands,
    /// and rectangular bridge decks clipped exactly to the water. The land ground is cut along the same bank
    /// lines, so there are no gaps, steps or holes at the water's edge. Works for any river shape (round or
    /// band-shaped towns): it only needs the centre line and the half width.
    public static partial class CityMesher
    {
        const float BridgeHalf = 4f;       // half the deck width (m)
        const float DeckThick = 0.6f;

        public static void BuildSmoothRiverGround(CityCtx c, Vector2 size)
        {
            var prm = c.prof;
            var d = c.d;
            float hw = d.riverHalf * c.mpp;
            float yW = -prm.riverDepth - 1.0f, yBed = yW - 0.7f;

            // ---- centre line in world metres, only the part near the town
            var P = new List<Vector2>();
            foreach (var rp in d.riverPts)
            {
                var w = c.W(rp);
                if (InTown(c, w, hw + 40f)) P.Add(w);
                else if (P.Count > 0) break;
            }
            if (P.Count < 2) { if (c.planSrc != null) DryGround(c); else if (!c.plan) BuildGround(c, size); return; }
            int n = P.Count;
            // mitred vertex normals so the river keeps its width through the bends
            var L = new Vector2[n]; var R = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 da = (P[Mathf.Min(i + 1, n - 1)] - P[Mathf.Max(i - 1, 0)]).normalized;
                Vector2 nrm = new Vector2(-da.y, da.x);
                Vector2 segN = i > 0 ? Perp((P[i] - P[i - 1]).normalized) : nrm;
                float k = Mathf.Max(0.5f, Vector2.Dot(nrm, segN));
                L[i] = P[i] + nrm * (hw / k); R[i] = P[i] - nrm * (hw / k);
            }
            // water quads (CCW): R[i-1], R[i], L[i], L[i-1]
            var quads = new List<List<Vector2>>();
            for (int i = 1; i < n; i++)
            {
                var q = new List<Vector2> { R[i - 1], R[i], L[i], L[i - 1] };
                if (Poly.SignedArea(q) < 0f) q.Reverse();
                quads.Add(q);
            }
            if (c.planSrc == null) c.riverQuads.AddRange(quads);
            // grid index of the quads
            const float gcell = 10f;
            var grid = new Dictionary<Vector2Int, List<int>>();
            for (int qi = 0; qi < quads.Count; qi++)
            {
                Vector2 mn = Vector2.positiveInfinity, mx = Vector2.negativeInfinity;
                foreach (var p in quads[qi]) { mn = Vector2.Min(mn, p); mx = Vector2.Max(mx, p); }
                for (int gx = Mathf.FloorToInt(mn.x / gcell); gx <= Mathf.FloorToInt(mx.x / gcell); gx++)
                    for (int gy = Mathf.FloorToInt(mn.y / gcell); gy <= Mathf.FloorToInt(mx.y / gcell); gy++)
                    {
                        var key = new Vector2Int(gx, gy);
                        if (!grid.TryGetValue(key, out var l)) grid[key] = l = new List<int>();
                        l.Add(qi);
                    }
            }
            List<int> QuadsNear(Vector2 a, Vector2 b)
            {
                var res = new List<int>();
                for (int gx = Mathf.FloorToInt(a.x / gcell); gx <= Mathf.FloorToInt(b.x / gcell); gx++)
                    for (int gy = Mathf.FloorToInt(a.y / gcell); gy <= Mathf.FloorToInt(b.y / gcell); gy++)
                        if (grid.TryGetValue(new Vector2Int(gx, gy), out var l)) foreach (int qi in l) if (!res.Contains(qi)) res.Add(qi);
                return res;
            }

            // ---- bridge decks: rectangles along each bridge, clipped to the water
            var decks = new List<List<Vector2>>();
            foreach (var bs in c.bridgeSegs)
            {
                Vector2 ax = (bs.b - bs.a).normalized, side = Perp(ax);
                Vector2 a0 = bs.a - ax * 3f, b0 = bs.b + ax * 3f;
                var rect = new List<Vector2> { a0 - side * BridgeHalf, b0 - side * BridgeHalf, b0 + side * BridgeHalf, a0 + side * BridgeHalf };
                if (Poly.SignedArea(rect) < 0f) rect.Reverse();
                decks.Add(rect);
            }
            bool OnDeck(Vector2 p, float pad) { foreach (var dk in decks) if (Poly.InConvex(dk, p, pad)) return true; return false; }
            if (c.planSrc == null)
            {
                // the regions need to know how far each water strip / deck reaches (they weld against them)
                c.riverItemBounds = new List<Rect>();
                foreach (var q in quads) c.riverItemBounds.Add(BoundsOf(q, 1f));
                foreach (var dk in decks) c.riverItemBounds.Add(BoundsOf(dk, 1f));
            }
            if (!c.plan) SmoothRiverCells(c, size, quads, QuadsNear);

            // ---- water surface and river bed (split across the width so vertex lighting still works)
            int strips = Mathf.Max(1, Mathf.CeilToInt(2f * hw / 3.5f));
            for (int i = 1; i < n; i++)
            {
                Vector2 mid = (P[i - 1] + P[i]) * 0.5f;
                if (!InTown(c, mid, 15f) || c.plan || !c.WantArea(BoundsOf(quads[i - 1], 0.5f))) continue;
                var mw = c.M(mid, CM.Water); var mb = c.M(mid, CM.Ground);
                for (int s = 0; s < strips; s++)
                {
                    float t0 = s / (float)strips, t1 = (s + 1) / (float)strips;
                    Vector2 a = Vector2.Lerp(R[i - 1], L[i - 1], t0), b = Vector2.Lerp(R[i], L[i], t0), cc = Vector2.Lerp(R[i], L[i], t1), dd = Vector2.Lerp(R[i - 1], L[i - 1], t1);
                    var q = new List<Vector2> { a, b, cc, dd };
                    if (Poly.SignedArea(q) < 0f) q.Reverse();
                    SharedFlat(mw, q, yW, 1L << 59);
                    SharedFlat(mb, q, yBed, 1L << 58);
                }
            }

            // ---- quay walls, railings and invisible walls along both banks
            void Bank(Vector2[] B, bool left)
            {
                for (int i = 1; i < n; i++)
                {
                    Vector2 e0 = B[i - 1], e1 = B[i], mid = (e0 + e1) * 0.5f;
                    if (!InTown(c, mid, 15f) || !c.KeepPt(mid)) continue;
                    Vector2 toWater = ((P[i - 1] + P[i]) * 0.5f - mid).normalized;
                    var nW = new Vector3(toWater.x, 0f, toWater.y);
                    VFace(c.M(mid, CM.Stone), e0, e1, yBed, 0f, yBed, 0f, nW);
                    // land edge of the wall top: the railing stands 0.12 m back from the edge
                    if (OnDeck(mid, 0.3f)) continue;
                    Vector2 sh = -toWater * 0.12f;
                    if (!InTown(c, mid, -1f)) continue;
                    c.riverBarriers.Add((e0 + sh, e1 + sh));
                    c.M(mid, CM.Fence).Wall(e0 + sh, e1 + sh, 0f, 1.05f, Cell, null, 0f, 1f, 1.05f);
                }
            }
            Bank(L, true); Bank(R, false);

            // ---- bridge decks: asphalt top exactly on the water area (meets the cut ground at the bank lines),
            // concrete underside, sides with railings + invisible walls over the water
            foreach (var dk in decks)
            {
                if (!c.WantArea(BoundsOf(dk, 0.5f))) continue;
                Vector2 mn = Vector2.positiveInfinity, mx = Vector2.negativeInfinity;
                foreach (var p in dk) { mn = Vector2.Min(mn, p); mx = Vector2.Max(mx, p); }
                var parts = new List<List<Vector2>>();
                foreach (int qi in QuadsNear(mn, mx))
                {
                    var part = Poly.ClipConvex(new List<Vector2>(quads[qi]), dk);
                    if (part.Count >= 3 && Mathf.Abs(Poly.SignedArea(part)) > 0.01f) parts.Add(part);
                }
                if (parts.Count == 0) continue;
                Vector2 centre = (mn + mx) * 0.5f;
                FlatPieces(c.M(centre, CM.Asphalt), parts, 0f);
                foreach (var part in parts) c.M(centre, CM.Concrete).Flat(CCW(part), -DeckThick, 4f, false);
                // sides: the two long edges of the rectangle, only where they're over the water
                for (int e = 0; e < 4; e++)
                {
                    Vector2 s0 = dk[e], s1 = dk[(e + 1) % 4];
                    if ((s1 - s0).magnitude < BridgeHalf * 2f + 0.5f) continue;   // short edges = the deck ends on land
                    Vector2 inward = Perp((s1 - s0).normalized);   // CCW: left of the edge is inside
                    foreach (int qi in QuadsNear(mn, mx))
                    {
                        if (!ClipSegment(quads[qi], s0, s1, out var c0, out var c1)) continue;
                        var nOut = new Vector3(-inward.x, 0f, -inward.y);
                        VFace(c.M(centre, CM.Concrete), c0, c1, -DeckThick, 0f, -DeckThick, 0f, nOut);
                        Vector2 sh = inward * 0.12f;
                        c.M(centre, CM.Fence).Wall(c0 + sh, c1 + sh, 0f, 1.05f, Cell, null, 0f, 1f, 1.05f);
                        c.riverBarriers.Add((c0 + sh, c1 + sh));
                    }
                }
            }
        }

        /// Land ground of the smooth-river town: 2.5 m cells cut by the sidewalk slabs and the water (region: only its cells).
        static void SmoothRiverCells(CityCtx c, Vector2 size, List<List<Vector2>> quads, System.Func<Vector2, Vector2, List<int>> QuadsNear)
        {
            var d = c.d;
            // ---- land ground: cells cut by the sidewalk slabs and by the water
            int NX = Mathf.CeilToInt(size.x / Cell), NZ = Mathf.CeilToInt(size.y / Cell);
            CellRange(c, NX, NZ, out int ci0, out int cj0, out int ci1, out int cj1);
            int nx = ci1 - ci0, nz = cj1 - cj0;
            if (nx <= 0 || nz <= 0) return;
            long Key(int x, int z) => ((long)x << 32) | (uint)z;
            var kind = new byte[nx * nz];   // 0 nothing, 1 hard (asphalt), 2 open ground, +4 = cut into pieces (local index)
            var cutPieces = new Dictionary<int, List<List<Vector2>>>();
            for (int jl = 0; jl < nz; jl++)
                for (int il = 0; il < nx; il++)
                {
                    int i = il + ci0, j = jl + cj0;
                    Vector2 o = new Vector2(i, j) * Cell, mid = o + Vector2.one * (Cell * 0.5f);
                    if (!InTown(c, mid, 15f)) continue;
                    var near = QuadsNear(o - Vector2.one, o + Vector2.one * (Cell + 1f));
                    var pieces = CellOutsideSlabs(c, o, Cell);
                    bool cut = pieces != null;
                    if (near.Count > 0)
                    {
                        if (pieces == null) pieces = new List<List<Vector2>> { new List<Vector2> { o, o + new Vector2(0, Cell), o + Vector2.one * Cell, o + new Vector2(Cell, 0) } };
                        foreach (int qi in near) pieces = Subtract(pieces, quads[qi]);
                        cut = true;
                    }
                    if (cut && pieces.Count == 0) continue;
                    var px = c.Px(mid);
                    var cls = d.At(px);
                    bool hard = cls == CityClass.Road || cls == CityClass.Water || d.BlockAt(px) >= 0;
                    int k = jl * nx + il;
                    kind[k] = (byte)((hard ? 1 : 2) | (cut ? 4 : 0));
                    if (cut) cutPieces[k] = pieces;
                }
            // open countryside: 4x4 cells in one quad where the whole patch is plain ground
            var done = new bool[nx * nz];
            for (int jl = 0; jl + 4 <= nz; jl += 4)
                for (int il = 0; il + 4 <= nx; il += 4)
                {
                    bool all = true;
                    for (int jj = jl; jj < jl + 4 && all; jj++) for (int ii = il; ii < il + 4 && all; ii++) if (kind[jj * nx + ii] != 2) all = false;
                    if (!all) continue;
                    int i = il + ci0, j = jl + cj0;
                    if (j + 4 > NZ || i + 4 > NX) continue;
                    Vector2 a = new Vector2(i, j) * Cell, b = new Vector2(i + 4, j + 4) * Cell;
                    var m = c.M((a + b) * 0.5f, CM.Ground);
                    int v0 = m.Shared(Key(i, j), new Vector3(a.x, 0f, a.y), Vector3.up, a / 10f);
                    int v1 = m.Shared(Key(i + 4, j), new Vector3(b.x, 0f, a.y), Vector3.up, new Vector2(b.x, a.y) / 10f);
                    int v2 = m.Shared(Key(i + 4, j + 4), new Vector3(b.x, 0f, b.y), Vector3.up, b / 10f);
                    int v3 = m.Shared(Key(i, j + 4), new Vector3(a.x, 0f, b.y), Vector3.up, new Vector2(a.x, b.y) / 10f);
                    m.Quad(v0, v3, v2, v1);
                    for (int jj = jl; jj < jl + 4; jj++) for (int ii = il; ii < il + 4; ii++) done[jj * nx + ii] = true;
                }
            for (int jl = 0; jl < nz; jl++)
                for (int il = 0; il < nx; il++)
                {
                    int i = il + ci0, j = jl + cj0;
                    int k = jl * nx + il;
                    if (kind[k] == 0 || done[k]) continue;
                    Vector2 mid = new Vector2(i + 0.5f, j + 0.5f) * Cell;
                    var mat = (kind[k] & 3) == 1 ? CM.Asphalt : CM.Ground;
                    if ((kind[k] & 4) == 0) QuadCell(c.M(mid, mat), i, j, Key);
                    else FlatPieces(c.M(mid, mat), cutPieces[k], 0f);
                }

        }

        /// The ground cells to build: everything, or (region) the cells under its area, on the 4-cell grid of the merged quads.
        static void CellRange(CityCtx c, int NX, int NZ, out int i0, out int j0, out int i1, out int j1)
        {
            i0 = 0; j0 = 0; i1 = NX; j1 = NZ;
            if (c.area == null) return;
            var a = c.area.Value;
            i0 = Mathf.Max(0, Mathf.FloorToInt(a.xMin / Cell / 4f) * 4); j0 = Mathf.Max(0, Mathf.FloorToInt(a.yMin / Cell / 4f) * 4);
            i1 = Mathf.Min(NX, Mathf.CeilToInt(a.xMax / Cell / 4f) * 4); j1 = Mathf.Min(NZ, Mathf.CeilToInt(a.yMax / Cell / 4f) * 4);
        }

        /// BuildRiverGround for a town without water, restricted to a region's cells (same output as the full pass there).
        static void DryGround(CityCtx c)
        {
            int NX = Mathf.CeilToInt(c.size.x / Cell), NZ = Mathf.CeilToInt(c.size.y / Cell);
            CellRange(c, NX, NZ, out int i0, out int j0, out int i1, out int j1);
            if (i1 <= i0 || j1 <= j0) return;
            // land kind with a 1-cell ring (the countryside merge looks one cell beyond its 4x4 patch)
            int ox = i0 - 1, oz = j0 - 1, w = i1 - i0 + 2, h = j1 - j0 + 2;
            var landKind = new byte[w * h];   // 0 under a slab, 1 asphalt, 2 ground
            for (int jl = 0; jl < h; jl++)
                for (int il = 0; il < w; il++)
                {
                    int i = il + ox, j = jl + oz;
                    if (i < 0 || j < 0 || i >= NX || j >= NZ) continue;
                    Vector2 a = new Vector2(i, j) * Cell, centre = a + Vector2.one * (Cell / 2f);
                    var px = c.Px(centre);
                    var cls = c.d.At(px);
                    byte k;
                    if (CoveredBySlab(c, a, a + new Vector2(Cell, 0), a + new Vector2(Cell, Cell), a + new Vector2(0, Cell))) k = 0;
                    else if (cls == CityClass.Road || c.d.BlockAt(px) >= 0) k = 1;
                    else k = 2;
                    landKind[jl * w + il] = k;
                }
            bool In(int i, int j) => i >= 0 && j >= 0 && i < NX && j < NZ;
            byte LK(int i, int j) => landKind[(j - oz) * w + (i - ox)];
            long Key(int x, int z) => ((long)x << 32) | (uint)z;
            var done = new HashSet<long>();
            for (int j = j0; j + 4 <= NZ && j < j1; j += 4)
                for (int i = i0; i + 4 <= NX && i < i1; i += 4)
                {
                    bool all = true;
                    for (int jj = j - 1; jj <= j + 4 && all; jj++)
                        for (int ii = i - 1; ii <= i + 4 && all; ii++) if (In(ii, jj) && (jj - oz >= h || ii - ox >= w || LK(ii, jj) != 2)) all = false;
                    if (!all) continue;
                    Vector2 a = new Vector2(i, j) * Cell, b = new Vector2(i + 4, j + 4) * Cell;
                    for (int jj = j; jj < j + 4; jj++) for (int ii = i; ii < i + 4; ii++) done.Add(Key(ii, jj));
                    if (!InTown(c, (a + b) * 0.5f, 15f)) continue;
                    var m = c.M((a + b) * 0.5f, CM.Ground);
                    int v0 = m.Shared(Key(i, j), new Vector3(a.x, 0f, a.y), Vector3.up, a / 10f);
                    int v1 = m.Shared(Key(i + 4, j), new Vector3(b.x, 0f, a.y), Vector3.up, new Vector2(b.x, a.y) / 10f);
                    int v2 = m.Shared(Key(i + 4, j + 4), new Vector3(b.x, 0f, b.y), Vector3.up, b / 10f);
                    int v3 = m.Shared(Key(i, j + 4), new Vector3(a.x, 0f, b.y), Vector3.up, new Vector2(a.x, b.y) / 10f);
                    m.Quad(v0, v3, v2, v1);
                }
            for (int j = j0; j < j1; j++)
                for (int i = i0; i < i1; i++)
                {
                    Vector2 o = new Vector2(i, j) * Cell, mid = o + Vector2.one * (Cell * 0.5f);
                    if (!InTown(c, mid, 15f)) continue;
                    byte k = LK(i, j);
                    if (done.Contains(Key(i, j)) || k == 0) continue;
                    var mat = k == 1 ? CM.Asphalt : CM.Ground;
                    var pieces = CellOutsideSlabs(c, o, Cell);
                    if (pieces == null) QuadCell(c.M(mid, mat), i, j, Key);
                    else FlatPieces(c.M(mid, mat), pieces, 0f);
                }
        }

        static Vector2 Perp(Vector2 v) => new Vector2(-v.y, v.x);

        static void QuadCell(MeshData m, int i, int j, System.Func<int, int, long> key)
        {
            Vector2 a = new Vector2(i, j) * Cell, b = a + Vector2.one * Cell;
            int v0 = m.Shared(key(i, j), new Vector3(a.x, 0f, a.y), Vector3.up, a / 10f);
            int v1 = m.Shared(key(i + 1, j), new Vector3(b.x, 0f, a.y), Vector3.up, new Vector2(b.x, a.y) / 10f);
            int v2 = m.Shared(key(i + 1, j + 1), new Vector3(b.x, 0f, b.y), Vector3.up, b / 10f);
            int v3 = m.Shared(key(i, j + 1), new Vector3(a.x, 0f, b.y), Vector3.up, new Vector2(a.x, b.y) / 10f);
            m.Quad(v0, v3, v2, v1);
        }

        /// Flat convex polygon with vertices shared by position (adjacent strips weld).
        static void SharedFlat(MeshData m, List<Vector2> q, float y, long tag)
        {
            var idx = new List<int>();
            foreach (var p in q)
                idx.Add(m.Shared(tag | ((long)(Mathf.RoundToInt(p.x * 100f) & 0x3FFFFFF) << 26) | (uint)(Mathf.RoundToInt(p.y * 100f) & 0x3FFFFFF), new Vector3(p.x, y, p.y), Vector3.up, p / 10f));
            for (int i = 1; i < idx.Count - 1; i++) m.Tri(idx[0], idx[i + 1], idx[i]);
        }

        /// pieces minus a convex (CCW) polygon
        static List<List<Vector2>> Subtract(List<List<Vector2>> pieces, List<Vector2> clip)
        {
            var next = new List<List<Vector2>>();
            foreach (var piece in pieces)
            {
                var inside = Poly.ClipConvex(piece, clip);
                if (inside.Count < 3 || Mathf.Abs(Poly.SignedArea(inside)) < 1e-3f) { next.Add(piece); continue; }
                var rem = piece;
                for (int i = 0; i < clip.Count && rem.Count >= 3; i++)
                {
                    Vector2 e0 = clip[i], dd = clip[(i + 1) % clip.Count] - e0, nIn = new Vector2(-dd.y, dd.x);
                    var outPart = Poly.ClipHalfPlane(rem, e0, -nIn);
                    if (outPart.Count >= 3 && Mathf.Abs(Poly.SignedArea(outPart)) > 1e-3f) next.Add(outPart);
                    rem = Poly.ClipHalfPlane(rem, e0, nIn);
                }
            }
            return next;
        }

        /// The part of segment a-b inside a convex CCW polygon.
        static bool ClipSegment(List<Vector2> poly, Vector2 a, Vector2 b, out Vector2 c0, out Vector2 c1)
        {
            float t0 = 0f, t1 = 1f; Vector2 dv = b - a;
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 e0 = poly[i], e = poly[(i + 1) % poly.Count] - e0, nIn = new Vector2(-e.y, e.x);
                float num = Vector2.Dot(nIn, a - e0), den = Vector2.Dot(nIn, dv);
                if (Mathf.Abs(den) < 1e-8f) { if (num < 0f) { c0 = c1 = a; return false; } continue; }
                float t = -num / den;
                if (den > 0f) t0 = Mathf.Max(t0, t); else t1 = Mathf.Min(t1, t);
                if (t0 >= t1) { c0 = c1 = a; return false; }
            }
            c0 = a + dv * t0; c1 = a + dv * t1;
            return (c1 - c0).sqrMagnitude > 1e-4f;
        }
    }
}

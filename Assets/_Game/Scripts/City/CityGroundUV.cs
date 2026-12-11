using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello.EditorTools.City
{
    /// Street surfaces without texture warp:
    /// 1. every flat road/sidewalk triangle is cut along a world-aligned grid, so no surface triangle is bigger than one
    ///    grid cell (big fan triangles of sidewalk fills and cut road pieces bent the texture under PS1 affine mapping and
    ///    vertex snapping). Cuts on a shared edge land on the same points from both sides, so no new cracks.
    /// 2. world-space planar UVs on every up-facing ground vertex (u = x / tile, v = z / tile), the same formula in every
    ///    mesh and chunk, so the pattern runs on across intersections, chunk borders and welded seams with no jump or turn.
    public static partial class CityMesher
    {
        public const float SurfaceGrid = 2.5f;     // = Cell: the regular road grid is already aligned and stays uncut
        public const float GroundTexTiling = 4f;   // texture tiling set on the ground materials (CityBuilder)
        public const float RoadTile = 3f;          // metres per road texture repeat
        public const float WalkTile = 2f;          // metres per sidewalk texture repeat
        public const float FieldTile = 2.5f;       // metres per plain-ground texture repeat (unchanged)

        static float TileOf(int mat) =>
            mat == (int)CM.Asphalt ? RoadTile : mat == (int)CM.Sidewalk ? WalkTile : mat == (int)CM.Ground ? FieldTile : 0f;

        /// Cuts flat up-facing road and sidewalk triangles to the SurfaceGrid. Returns the number of triangles cut.
        public static int SplitFlatToGrid(CityCtx c)
        {
            int cut = 0;
            const float G = SurfaceGrid, Eps = ClipEps;
            var poly = new List<Vector2>(10);
            var tmp = new List<Vector2>(10);
            foreach (var kv in c.chunks.chunks)
            {
                int mat = kv.Key.Item3;
                if (!IsFlatLayer(mat)) continue;   // every flat layer, so a shared edge is cut at the same points on both sides
                var m = kv.Value;
                // corners within 1 cm of a grid line sit on it (a pure function of position, so shared corners stay shared):
                // otherwise the cut makes millimetre slivers beside them that the seam welder can never close
                for (int k = 0; k < m.v.Count; k++)
                {
                    if (m.n[k].y < 0.99f) continue;
                    var p = m.v[k];
                    if (Mathf.Abs(p.y) > 0.002f && Mathf.Abs(p.y - Slab) > 0.002f) continue;
                    float rx = Mathf.Round(p.x / G) * G, rz = Mathf.Round(p.z / G) * G;
                    if (Mathf.Abs(p.x - rx) < ClipEps) p.x = rx;
                    if (Mathf.Abs(p.z - rz) < ClipEps) p.z = rz;
                    m.v[k] = p;
                }
                Dictionary<(int, int, int), int> at = null;
                var nt = new List<int>(m.t.Count);
                for (int i = 0; i + 2 < m.t.Count; i += 3)
                {
                    int ia = m.t[i], ib = m.t[i + 1], ic = m.t[i + 2];
                    if (!FlatUp(m, i, out float y) || m.n[ia].y < 0.99f) { nt.Add(ia); nt.Add(ib); nt.Add(ic); continue; }
                    // street level and sidewalk level only (raised plazas and river layers are small and stay as built)
                    if (Mathf.Abs(y) > 0.002f && Mathf.Abs(y - Slab) > 0.002f) { nt.Add(ia); nt.Add(ib); nt.Add(ic); continue; }
                    Vector3 A = m.v[ia], B = m.v[ib], C = m.v[ic];
                    float x0 = Mathf.Min(A.x, Mathf.Min(B.x, C.x)), x1 = Mathf.Max(A.x, Mathf.Max(B.x, C.x));
                    float z0 = Mathf.Min(A.z, Mathf.Min(B.z, C.z)), z1 = Mathf.Max(A.z, Mathf.Max(B.z, C.z));
                    int gx0 = Mathf.FloorToInt((x0 + Eps) / G), gx1 = Mathf.FloorToInt((x1 - Eps) / G);
                    int gz0 = Mathf.FloorToInt((z0 + Eps) / G), gz1 = Mathf.FloorToInt((z1 - Eps) / G);
                    if (gx0 >= gx1 && gz0 >= gz1) { nt.Add(ia); nt.Add(ib); nt.Add(ic); continue; }
                    // only big triangles: grid-sized pieces (2.5 m cells, strips) stay as they are, so near-grid slop in them
                    // never turns into millimetre slivers; their neighbours' new corners are welded in by WeldFlat
                    float longest = Mathf.Max((B - A).sqrMagnitude, Mathf.Max((C - B).sqrMagnitude, (A - C).sqrMagnitude));
                    if (longest < MaxEdge * MaxEdge) { nt.Add(ia); nt.Add(ib); nt.Add(ic); continue; }

                    if (at == null)
                    {
                        at = new Dictionary<(int, int, int), int>();
                        for (int k = 0; k < m.v.Count; k++)
                            if (m.n[k].y > 0.99f) at.TryAdd(Mm(m.v[k]), k);
                    }
                    cut++;
                    for (int gx = gx0; gx <= gx1; gx++)
                        for (int gz = gz0; gz <= gz1; gz++)
                        {
                            poly.Clear(); poly.Add(new Vector2(A.x, A.z)); poly.Add(new Vector2(B.x, B.z)); poly.Add(new Vector2(C.x, C.z));
                            ClipAxis(poly, tmp, 0, gx * G, true); ClipAxis(tmp, poly, 0, (gx + 1) * G, false);
                            ClipAxis(poly, tmp, 1, gz * G, true); ClipAxis(tmp, poly, 1, (gz + 1) * G, false);
                            if (poly.Count < 3 || Mathf.Abs(Poly.SignedArea(poly)) < 1e-4f) continue;
                            int first = -1, prev = -1;
                            for (int k = 0; k < poly.Count; k++)
                            {
                                var p3 = new Vector3(poly[k].x, y, poly[k].y);
                                // reuse any corner within ~1 cm (also other triangles' corners): no near-duplicate vertices
                                // that the seam welder would keep splitting against
                                var key = Mm(p3);
                                int vi = -1;
                                for (int dx = -1; dx <= 1 && vi < 0; dx++)
                                    for (int dz = -1; dz <= 1 && vi < 0; dz++)
                                        if (at.TryGetValue((key.Item1 + dx, key.Item2 + dz, key.Item3), out int hit) && (XZ(m.v[hit]) - poly[k]).sqrMagnitude < ClipEps * ClipEps) vi = hit;
                                if (vi < 0) { vi = m.Add(p3, Vector3.up, poly[k] / 10f); at[key] = vi; }
                                if (first < 0) { first = vi; continue; }
                                if (prev >= 0 && prev != vi && first != vi && first != prev) { nt.Add(first); nt.Add(prev); nt.Add(vi); }
                                prev = vi;
                            }
                        }
                }
                m.t.Clear(); m.t.AddRange(nt);
            }
            return cut;
        }

        const float ClipEps = 0.01f;
        const float MaxEdge = SurfaceGrid * 1.6f;   // 4 m: longer than a grid cell's diagonal (3.5 m)

        // centimetre cells (x, z) and millimetre height
        static (int, int, int) Mm(Vector3 p) => (Mathf.RoundToInt(p.x * 100f), Mathf.RoundToInt(p.z * 100f), Mathf.RoundToInt(p.y * 1000f));
        static Vector2 XZ(Vector3 p) => new Vector2(p.x, p.z);

        /// Sutherland-Hodgman against one axis line. Keeps the winding. Crossing points are computed from the edge's
        /// lexicographically smaller end, so both triangles of a shared edge get the identical point.
        static void ClipAxis(List<Vector2> src, List<Vector2> dst, int axis, float val, bool keepGreater)
        {
            dst.Clear();
            int n = src.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 p = src[i], q = src[(i + 1) % n];
                bool pin = keepGreater ? p[axis] >= val : p[axis] <= val;
                bool qin = keepGreater ? q[axis] >= val : q[axis] <= val;
                if (pin) dst.Add(p);
                if (pin != qin)
                {
                    Vector2 s = p, e = q;
                    if (e.x < s.x || (e.x == s.x && e.y < s.y)) { s = q; e = p; }
                    float t = (val - s[axis]) / (e[axis] - s[axis]);
                    var x = Vector2.Lerp(s, e, t);
                    x[axis] = val;
                    // a crossing within 1 cm of a corner snaps onto it: no sliver vertex a hair away from an existing one
                    if ((x - s).sqrMagnitude < ClipEps * ClipEps) x = s; else if ((x - e).sqrMagnitude < ClipEps * ClipEps) x = e;
                    if (dst.Count == 0 || (dst[dst.Count - 1] - x).sqrMagnitude > 1e-10f) dst.Add(x);
                }
            }
        }

        /// World planar UVs on every up-facing road, sidewalk and plain-ground vertex (all chunks, same formula).
        public static void WorldGroundUVs(CityCtx c)
        {
            foreach (var kv in c.chunks.chunks)
            {
                float tile = TileOf(kv.Key.Item3);
                if (tile <= 0f) continue;
                var m = kv.Value;
                float s = 1f / (tile * GroundTexTiling);
                for (int i = 0; i < m.v.Count; i++)
                    if (m.n[i].y > 0.99f) m.uv[i] = new Vector2(m.v[i].x * s, m.v[i].z * s);
            }
        }
    }
}

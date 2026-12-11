using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello.EditorTools.City
{
    /// The town plan for one seed, drawn as a class map (1 px = 1 m) that CityAnalysis reads like a donjon map.
    public class SeedPlan
    {
        public int seed, W, H;
        public Color32[] px;       // only for image export; the analysis reads cls directly
        public byte[] cls;
        public AnalysisParams prm;
        public readonly List<List<Vector2>> plazas = new List<List<Vector2>>();
        public string summary;
        public List<Vector2> riverPts; public float riverHalf;
    }

    /// Seeded town generator: a convex town wall (the Stadtbahn viaduct), a ring street inside it, Voronoi blocks
    /// separated by streets of one fixed width, a meandering river with quay streets and bridges, one or two squares
    /// that become parks and one plain park block. Same seed = same plan.
    public static class CitySeedPlan
    {
        static readonly Color32 COpen = new Color32(0x33, 0x99, 0x33, 255), CRoad = new Color32(0x99, 0x99, 0x66, 255),
            CBuilding = new Color32(0x33, 0x33, 0x66, 255), CWall = new Color32(0x33, 0x33, 0x33, 255), CWater = new Color32(0x99, 0x99, 0xff, 255);

        const float Street = 11f;          // wall to wall, metres (= px)
        const float WallT = 8f;            // drawn wall band
        const float Quay = 9f;             // street along each river bank

        /// Walking route start -> office per size (m).
        public static float RouteTarget(int size) => size >= 4 ? 5500f : size == 3 ? 3750f : size == 2 ? 2500f : size == 1 ? 1750f : 1000f;

        /// size: 0 small, 1 medium, 2 big, 3 giant, 4 gargantuan.
        public static SeedPlan Make(int seed, int size = 0)
        {
            var rng = new System.Random(seed);
            float F(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            var plan = new SeedPlan { seed = seed };

            // sizes are walking routes start -> office (owner's targets, round towns): Small 1 km, Medium 1.75 km, Big 2.5 km,
            // Giant 3.75 km, Gargantuan 5.5 km. The farthest street route across a round town is ~2.4-2.5x its radius, so the
            // radius gives a little more than the target and the analysis places the office at the exact route length.
            float route = RouteTarget(size);
            float R = route / (size == 0 ? 2.1f : size == 1 ? 2.3f : 2.38f) * F(0.98f, 1.04f), margin = 90f;   // small towns: relatively longer detours
            int W = Mathf.CeilToInt(2f * (R * 1.1f + margin)), H = W;
            plan.W = W; plan.H = H;
            var C = new Vector2(W * 0.5f, H * 0.5f);
            var cls = new byte[W * H];   // CityClass

            // ---- town wall: a convex, slightly irregular polygon
            var wallPts = new List<Vector2>();
            int nWall = rng.Next(11, 16);
            float a0 = F(0f, Mathf.PI * 2f);
            for (int i = 0; i < nWall; i++)
            {
                float ang = a0 + (i + F(-0.25f, 0.25f)) * Mathf.PI * 2f / nWall;
                wallPts.Add(C + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * R * F(0.9f, 1.08f));
            }
            var wall = Poly.ConvexHull(wallPts);
            if (Poly.SignedArea(wall) < 0) wall.Reverse();
            float halfS = Street * 0.5f;
            var inner = Poly.InsetConvex(wall, WallT + halfS);   // cells are clipped here; minus half a street = the ring street

            // ---- river (most towns): centre line across the whole image
            bool river = rng.NextDouble() < 0.7;
            var riverPts = new List<Vector2>();
            float riverHalf = F(10f, 14f);
            if (river)
            {
                float th = F(0f, Mathf.PI);
                var dir = new Vector2(Mathf.Cos(th), Mathf.Sin(th)); var perp = new Vector2(-dir.y, dir.x);
                var basePt = C + perp * F(-0.25f, 0.25f) * R;
                float A1 = F(18f, 42f), L1 = F(350f, 560f), P1 = F(0f, 6.28f), A2 = F(6f, 14f), L2 = F(140f, 220f), P2 = F(0f, 6.28f);
                for (float t = -W; t <= W; t += 4f)
                    riverPts.Add(basePt + dir * t + perp * (A1 * Mathf.Sin(t * 6.283f / L1 + P1) + A2 * Mathf.Sin(t * 6.283f / L2 + P2)));
            }
            var distR = new float[W * H];
            for (int i = 0; i < distR.Length; i++) distR[i] = 1e6f;
            if (river)
            {
                float reach = riverHalf + Quay + 2f;
                for (int s = 1; s < riverPts.Count; s++)
                {
                    Vector2 p0 = riverPts[s - 1], p1 = riverPts[s];
                    int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(p0.x, p1.x) - reach)), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(p0.x, p1.x) + reach));
                    int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(p0.y, p1.y) - reach)), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(p0.y, p1.y) + reach));
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float dd = Poly.DistToSeg(new Vector2(x + 0.5f, y + 0.5f), p0, p1);
                            int k = y * W + x; if (dd < distR[k]) distR[k] = dd;
                        }
                }
            }
            float RiverAt(Vector2 p) { int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y); return x < 0 || y < 0 || x >= W || y >= H ? 1e6f : distR[y * W + x]; }

            // ---- Voronoi sites: jittered grid inside the inner outline, not in the river
            float sp = F(68f, 80f);
            var sites = new List<Vector2>();
            Vector2 mn = inner[0], mx = inner[0];
            foreach (var p in inner) { mn = Vector2.Min(mn, p); mx = Vector2.Max(mx, p); }
            for (float y = mn.y + sp * 0.5f; y < mx.y; y += sp)
                for (float x = mn.x + sp * 0.5f; x < mx.x; x += sp)
                {
                    var p = new Vector2(x + F(-0.35f, 0.35f) * sp, y + F(-0.35f, 0.35f) * sp);
                    if (!Poly.InConvex(inner, p, -sp * 0.25f)) continue;
                    if (river && RiverAt(p) < riverHalf + Quay + sp * 0.3f) continue;
                    sites.Add(p);
                }
            List<List<Vector2>> cells = null;
            for (int it = 0; it < 3; it++)
            {
                cells = Cells(sites, inner, sp);
                if (it == 2) break;
                for (int i = 0; i < sites.Count; i++) if (cells[i].Count >= 3) sites[i] = Poly.Centroid(cells[i]);   // Lloyd: rounder blocks
            }

            // ---- squares (parks filling the whole square) and one plain park block
            int market = -1; float best = float.MaxValue;
            for (int i = 0; i < sites.Count; i++)
            {
                if (cells[i].Count < 3 || Poly.SignedArea(cells[i]) < sp * sp * 0.6f) continue;
                if (river && RiverAt(sites[i]) < riverHalf + Quay + 30f) continue;
                float dd = (sites[i] - C).magnitude + F(0f, sp);
                if (dd < best) { best = dd; market = i; }
            }
            var kind = new int[sites.Count];   // 0 block, 1 square, 2 park block
            if (market >= 0) kind[market] = 1;
            if (rng.NextDouble() < 0.5)
            {
                for (int tries = 0; tries < 40; tries++)
                {
                    int i = rng.Next(sites.Count);
                    if (kind[i] != 0 || cells[i].Count < 3 || Poly.SignedArea(cells[i]) < sp * sp * 0.6f) continue;
                    if (market >= 0 && (sites[i] - sites[market]).magnitude < sp * 2.5f) continue;
                    if (!Poly.InConvex(inner, sites[i], -sp)) continue;
                    if (river && RiverAt(sites[i]) < riverHalf + Quay + 30f) continue;
                    kind[i] = 1; break;
                }
            }
            for (int tries = 0; tries < 40; tries++)
            {
                int i = rng.Next(sites.Count);
                if (kind[i] != 0 || cells[i].Count < 3) continue;
                if (river && RiverAt(sites[i]) < riverHalf + Quay + sp * 0.5f) continue;
                bool nearSquare = false;
                for (int j = 0; j < sites.Count; j++) if (kind[j] == 1 && (sites[i] - sites[j]).magnitude < sp * 1.8f) nearSquare = true;
                if (nearSquare) continue;
                kind[i] = 2; break;
            }

            // ---- paint: outside = open country, wall band, ring street, blocks
            for (int i = 0; i < cls.Length; i++) cls[i] = (byte)CityClass.Open;
            // scanlines (convex outlines): wall band = inside the wall but not inside the wall inset by WallT
            var wallIn = Poly.InsetConvex(wall, WallT);
            for (int y = 0; y < H; y++)
            {
                if (!Span(wall, y, W, out int xa, out int xb)) continue;
                bool hasIn = Span(wallIn, y, W, out int ia, out int ib);
                for (int x = xa; x <= xb; x++) cls[y * W + x] = (byte)(hasIn && x >= ia && x <= ib ? CityClass.Road : CityClass.Wall);
            }
            for (int i = 0; i < sites.Count; i++)
            {
                var cell = cells[i];
                if (cell.Count < 3 || kind[i] == 1) continue;
                // distance to the cell edge via insets (convex): < halfS street (left as road), house band halfS+3 .. halfS+15
                var lot = Poly.InsetConvex(cell, halfS);
                if (lot.Count < 3) continue;
                var bandOut = kind[i] == 0 ? Poly.InsetConvex(cell, halfS + 3f) : null;
                var bandIn = kind[i] == 0 ? Poly.InsetConvex(cell, halfS + 15f) : null;
                float ymin = float.MaxValue, ymax = float.MinValue;
                foreach (var p in lot) { ymin = Mathf.Min(ymin, p.y); ymax = Mathf.Max(ymax, p.y); }
                for (int y = Mathf.Max(0, (int)ymin - 1); y <= Mathf.Min(H - 1, (int)ymax + 1); y++)
                {
                    if (!Span(lot, y, W, out int xa, out int xb)) continue;
                    int oa = 1, ob = 0, na = 1, nb = 0;
                    if (bandOut == null || bandOut.Count < 3 || !Span(bandOut, y, W, out oa, out ob)) { oa = 1; ob = 0; }
                    if (bandIn == null || bandIn.Count < 3 || !Span(bandIn, y, W, out na, out nb)) { na = 1; nb = 0; }
                    for (int x = xa; x <= xb; x++)
                    {
                        bool house = x >= oa && x <= ob && !(x >= na && x <= nb);
                        cls[y * W + x] = (byte)(house ? CityClass.Building : CityClass.Open);
                    }
                }
            }

            // ---- bridges: where a street meets the river, spaced out, away from the wall
            var bridges = new List<(Vector2 a, Vector2 b)>();
            if (river)
            {
                var cand = new List<(Vector2 p, Vector2 n, bool street)>();
                for (int s = 1; s < riverPts.Count; s++)
                {
                    var p = riverPts[s]; var d = (riverPts[s] - riverPts[s - 1]).normalized; var n = new Vector2(-d.y, d.x);
                    if (!Poly.InConvex(inner, p, -25f)) continue;
                    cand.Add((p, n, false));
                }
                // a street crosses the centre line if the plan (before the river is painted) has road there, away from the quays
                float minGap = 150f;
                // each bridge end must lead straight into a street: walk outward along the bridge from the quay until
                // existing road (outside the quay band) is reached. Too long, into the wall or through a square = no bridge.
                bool InSquare(Vector2 q) { for (int i = 0; i < sites.Count; i++) if (kind[i] == 1 && cells[i].Count >= 3 && Poly.InConvex(cells[i], q, -halfS)) return true; return false; }
                float Corridor(Vector2 from, Vector2 dir)
                {
                    for (float t = 0f; t < 70f; t += 1f)
                    {
                        var q = from + dir * t; int x = Mathf.FloorToInt(q.x), y = Mathf.FloorToInt(q.y);
                        if (x < 0 || y < 0 || x >= W || y >= H) return -1f;
                        var k = cls[y * W + x];
                        if (k == (byte)CityClass.Wall || !Poly.InConvex(inner, q, 2f)) return -1f;
                        if (RiverAt(q) < riverHalf + Quay + 1f) continue;
                        if (InSquare(q)) return -1f;
                        if (k == (byte)CityClass.Road)
                        {
                            // a proper street: road across the full width here
                            var side = new Vector2(-dir.y, dir.x); bool full = true;
                            for (float w = -halfS + 1f; w <= halfS - 1f && full; w += 1f)
                            {
                                var r = q + side * w; int rx = Mathf.FloorToInt(r.x), ry = Mathf.FloorToInt(r.y);
                                if (rx < 0 || ry < 0 || rx >= W || ry >= H || cls[ry * W + rx] != (byte)CityClass.Road) full = false;
                            }
                            if (full) return t;
                        }
                    }
                    return -1f;
                }
                void PaintCorridor(Vector2 from, Vector2 dir, float len)
                {
                    var side = new Vector2(-dir.y, dir.x);
                    for (float t = 0f; t <= len + 1f; t += 0.5f)
                        for (float w = -halfS; w <= halfS; w += 0.5f)
                        {
                            var q = from + dir * t + side * w; int x = Mathf.FloorToInt(q.x), y = Mathf.FloorToInt(q.y);
                            if (x < 0 || y < 0 || x >= W || y >= H) continue;
                            int k = y * W + x;
                            if (cls[k] == (byte)CityClass.Building || cls[k] == (byte)CityClass.Open) cls[k] = (byte)CityClass.Road;
                        }
                }
                void TryAdd(Vector2 p, Vector2 n)
                {
                    foreach (var b in bridges) if (((b.a + b.b) * 0.5f - p).magnitude < minGap) return;
                    float l1 = Corridor(p + n * riverHalf, n), l2 = Corridor(p - n * riverHalf, -n);
                    if (l1 < 0f || l2 < 0f) return;
                    PaintCorridor(p + n * riverHalf, n, l1); PaintCorridor(p - n * riverHalf, -n, l2);
                    float off = riverHalf + Quay * 0.5f;
                    bridges.Add((p + n * off, p - n * off));
                }
                foreach (var c in cand)
                {
                    int x = Mathf.FloorToInt(c.p.x), y = Mathf.FloorToInt(c.p.y);
                    if (x >= 0 && y >= 0 && x < W && y < H && cls[y * W + x] == (byte)CityClass.Road) TryAdd(c.p, c.n);
                }
                if (bridges.Count < 2 && cand.Count > 0)
                {
                    minGap = 110f;
                    for (int q = 0; q < cand.Count && bridges.Count < 2; q++) TryAdd(cand[(q * 7919 + cand.Count / 3) % cand.Count].p, cand[(q * 7919 + cand.Count / 3) % cand.Count].n);
                }
                // paint the river over everything (also under the wall: the viaduct opens its arches there), quays inside the wall
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        int k = y * W + x; float dr = distR[k];
                        if (dr < riverHalf) cls[k] = (byte)CityClass.Water;
                        else if (dr < riverHalf + Quay && cls[k] != (byte)CityClass.Open && cls[k] != (byte)CityClass.Wall) cls[k] = (byte)CityClass.Road;
                        else if (dr < riverHalf + Quay && cls[k] == (byte)CityClass.Open && Poly.InConvex(inner, new Vector2(x + 0.5f, y + 0.5f), halfS)) cls[k] = (byte)CityClass.Road;
                    }
            }

            // squares: the park fills the cell up to the street around it
            for (int i = 0; i < sites.Count; i++)
                if (kind[i] == 1)
                {
                    var pl = Poly.InsetConvex(cells[i], halfS);
                    if (pl.Count >= 3 && Poly.SignedArea(pl) > 400f) plan.plazas.Add(pl);
                }

            plan.cls = cls;
            if (river) { plan.riverPts = riverPts; plan.riverHalf = riverHalf; }
            plan.prm = new AnalysisParams
            {
                palette = new List<CityImportProfile.Swatch>
                {
                    new CityImportProfile.Swatch { color = COpen, cls = CityClass.Open },
                    new CityImportProfile.Swatch { color = CRoad, cls = CityClass.Road },
                    new CityImportProfile.Swatch { color = CBuilding, cls = CityClass.Building },
                    new CityImportProfile.Swatch { color = CWall, cls = CityClass.Wall },
                    new CityImportProfile.Swatch { color = CWater, cls = CityClass.Water },
                },
                metresPerPixel = 1f, cropMargin = 30f, environment = "Seeded", fixedBridges = bridges, targetRoutePx = route,
            };
            plan.summary = $"seed {seed}: wall radius {R:0} m, route target {route:0} m, {sites.Count} cells, {plan.plazas.Count} squares, river {(river ? "yes" : "no")}, {bridges.Count} bridges";
            return plan;
        }

        /// Plan -> analysed city data (what the image importer would give), plazas filled in.
        public static CityData Analyse(SeedPlan plan)
        {
            var d = CityAnalysis.Analyze(plan.W, plan.H, plan.px, plan.prm, plan.cls);
            d.plazas.AddRange(plan.plazas);
            d.riverPts = plan.riverPts; d.riverHalf = plan.riverHalf;
            d.log.Insert(0, plan.summary);
            return d;
        }

        /// Pixel columns whose centres (x + 0.5, y + 0.5) lie inside the convex polygon on row y.
        static bool Span(List<Vector2> poly, int y, int W, out int xa, out int xb)
        {
            float yc = y + 0.5f, lo = float.MaxValue, hi = float.MinValue;
            int n = poly.Count;
            for (int e = 0; e < n; e++)
            {
                Vector2 a = poly[e], b = poly[(e + 1) % n];
                if ((a.y <= yc && b.y > yc) || (b.y <= yc && a.y > yc))
                {
                    float x = a.x + (yc - a.y) / (b.y - a.y) * (b.x - a.x);
                    lo = Mathf.Min(lo, x); hi = Mathf.Max(hi, x);
                }
            }
            xa = Mathf.Max(0, Mathf.CeilToInt(lo - 0.5f)); xb = Mathf.Min(W - 1, Mathf.FloorToInt(hi - 0.5f));
            return lo <= hi && xa <= xb;
        }

        /// Voronoi cells of the sites, clipped to a convex outline (half-plane clipping against nearby sites).
        static List<List<Vector2>> Cells(List<Vector2> sites, List<Vector2> clip, float sp)
        {
            var res = new List<List<Vector2>>(sites.Count);
            float reach2 = (sp * 3.5f) * (sp * 3.5f);
            for (int i = 0; i < sites.Count; i++)
            {
                var poly = new List<Vector2>(clip);
                for (int j = 0; j < sites.Count && poly.Count >= 3; j++)
                {
                    if (j == i) continue;
                    var dv = sites[j] - sites[i];
                    if (dv.sqrMagnitude > reach2 || dv.sqrMagnitude < 1e-6f) continue;
                    poly = ClipHalf(poly, (sites[i] + sites[j]) * 0.5f, dv);
                }
                res.Add(poly);
            }
            return res;
        }

        /// Keeps the part of the polygon where dot(p - m, n) <= 0.
        static List<Vector2> ClipHalf(List<Vector2> poly, Vector2 m, Vector2 n)
        {
            var o = new List<Vector2>(poly.Count + 2);
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
                float da = Vector2.Dot(a - m, n), db = Vector2.Dot(b - m, n);
                if (da <= 0f) o.Add(a);
                if ((da < 0f && db > 0f) || (da > 0f && db < 0f)) o.Add(Vector2.Lerp(a, b, da / (da - db)));
            }
            return o;
        }
    }
}

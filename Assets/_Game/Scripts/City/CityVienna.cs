using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DontSayHello.EditorTools.City
{
    /// "Modern Vienna" re-imagining of donjon's medieval town: Gründerzeit blocks with shops, a few high-rises and
    /// Gemeindebau slabs, the town wall as a Stadtbahn viaduct, the river with quays, banks and bridges, and street furniture.
    public static partial class CityMesher
    {
        // ------------------------------------------------------------------ block types

        public static void AssignBlockKinds(CityCtx c)
        {
            var prm = c.prof;
            if (!prm.vienna) return;
            var rng = new System.Random(prm.seed * 17 + 3);
            var dense = c.blocks.FindAll(b => b.regular && !b.src.Park && b.p1 != null && b.src.id >= 0);
            if (dense.Count == 0) return;
            // high-rises cluster around one seeded spot (a modern district), plus a few scattered
            var hub = Poly.Centroid(dense[rng.Next(dense.Count)].p1);
            float clusterR = 260f;
            foreach (var b in dense)
            {
                float dist = (Poly.Centroid(b.p1) - hub).magnitude;
                float near = Mathf.Clamp01(1f - dist / clusterR);
                float pHigh = prm.highRiseChance * (1f - prm.highRiseClustering) + prm.highRiseChance * prm.highRiseClustering * near * 6f;
                double r = rng.NextDouble();
                if (Poly.InRadius(b.p1) > 12f && r < pHigh) b.kind = 1;
                else if (r < pHigh + prm.gemeindebauChance && Poly.InRadius(b.p1) > 16f) b.kind = 2;
            }
            // now and then a ring block opens one street side into a courtyard (its own hash: the kinds above stay as they were)
            foreach (var b in dense)
                if (b.kind == 0 && Poly.InRadius(b.p1) > prm.buildingDepth + 8f && Hash01(c, 31, b.src.id) < UCourtChance) b.kind = 3;
        }

        /// Share of the big enough ring blocks that become a U around a courtyard open to the street.
        public const float UCourtChance = 0.04f;

        /// Gemeindebau-style U: the ring of houses with one street side left open, a lawn court with a path in from the
        /// street, benches along the court walls (facing in), a lamp by one of them, a couple of bare trees, and always
        /// one cigarette pack lying on a bench.
        public static void UCourtBlock(CityCtx c, BlockGeo g)
        {
            var inner = CourtyardOf(c, g);
            var p = g.p1; int n = p.Count;
            int open = -1; float best = 12f;
            if (inner != null)
                for (int i = 0; i < n; i++)
                {
                    Vector2 a = p[i], b = p[(i + 1) % n], look = (a + b) * 0.5f + Outward(a, b) * 6f;
                    float l = (b - a).magnitude;
                    if (l > best && c.d.At(c.Px(look)) != CityClass.Water && InTown(c, look, 0f)) { best = l; open = i; }
                }
            if (open < 0) { RingBuildings(c, g); return; }
            RingBuildings(c, g, open);
            c.uCourts++;
            var rng = c.rng;
            float y0 = Slab;
            var cen = Poly.Centroid(inner);
            Vector2 oa = p[open], ob = p[(open + 1) % n], om = (oa + ob) * 0.5f, oOut = Outward(oa, ob);
            // a path in from the street to the middle of the court
            var dir = cen - om; float len = dir.magnitude;
            if (len > 3f)
            {
                dir /= len; var side = new Vector2(-dir.y, dir.x) * 1.2f;
                c.M(cen, CM.Sidewalk).Flat(CCW(new List<Vector2> { om - side - dir * 0.4f, om + side - dir * 0.4f, cen + side, cen - side }), y0 + 0.07f, 10f);
            }
            float PathDist(Vector2 q)
            {
                if (len <= 3f) return float.MaxValue;
                float t = Mathf.Clamp(Vector2.Dot(q - om, dir), 0f, len);
                return (om + dir * t - q).magnitude;
            }
            // benches along the court walls (not the open side), facing in, off the path: one per wall, the longest
            // walls first, at most four
            var seats = new List<(Vector2 p, Vector2 along, Vector2 inw)>();
            var walls = new List<int>();
            for (int i = 0; i < inner.Count; i++)
            {
                Vector2 a = inner[i], b = inner[(i + 1) % inner.Count];
                if (Vector2.Dot(Outward(a, b), oOut) > 0.7f || (b - a).magnitude < 6f) continue;   // the open side, short walls
                walls.Add(i);
            }
            walls.Sort((x, y) => (inner[(y + 1) % inner.Count] - inner[y]).sqrMagnitude.CompareTo((inner[(x + 1) % inner.Count] - inner[x]).sqrMagnitude));
            foreach (int i in walls)
            {
                if (seats.Count >= 4) break;
                Vector2 a = inner[i], b = inner[(i + 1) % inner.Count];
                var inw = -Outward(a, b); var along = (b - a).normalized;
                foreach (float t in new[] { 0.5f, 0.3f, 0.7f })
                {
                    var bp = Vector2.Lerp(a, b, t) + inw * 1.4f;
                    if (PathDist(bp) < 2.4f) continue;
                    Bench(c.M(bp, CM.Wood), c.M(bp, CM.Metal), bp, along, inw, y0);
                    c.benches.Add(bp); seats.Add((bp, along, inw));
                    break;
                }
            }
            if (seats.Count == 0)
            {
                // a small court: one bench beside the path, facing it
                if (len <= 3f) return;
                var side = new Vector2(-dir.y, dir.x);
                var bp = om + dir * (len * 0.6f) + side * 1.75f;
                if (!Poly.InConvex(Poly.InsetConvex(g.p1, 0.8f), bp)) return;
                Bench(c.M(bp, CM.Wood), c.M(bp, CM.Metal), bp, dir, -side, y0);
                c.benches.Add(bp); seats.Add((bp, dir, -side));
            }
            // always one pack on a bench, and a lamp by that bench
            var s = seats[rng.Next(seats.Count)];
            var pk = s.p + s.along * ((float)rng.NextDouble() - 0.5f) * 0.9f;
            c.benchPacks.Add((new Vector3(pk.x, y0 + 0.5f, pk.y), (float)rng.NextDouble() * 360f, rng.NextDouble() < 0.4 ? 2 : 1));
            var lp = s.p + s.inw * 2.2f + s.along * 1.6f;
            if (PathDist(lp) > 1.6f)
            {
                var fwd = (s.p - lp).normalized;
                c.lamps.Add((new Vector3(lp.x, y0, lp.y), Mathf.Atan2(fwd.x, fwd.y) * Mathf.Rad2Deg));
            }
            // a couple of bare trees in the court, off the path and the benches
            var lawn = Poly.InsetConvex(inner, 3f);
            if (lawn.Count >= 3)
                for (int t = 0, placed = 0; t < 12 && placed < 2; t++)
                {
                    var q = Vector2.Lerp(lawn[rng.Next(lawn.Count)], Poly.Centroid(lawn), 0.35f + 0.5f * (float)rng.NextDouble());
                    if (PathDist(q) < 2.5f || (q - lp).magnitude < 2.5f) continue;
                    bool near = false; foreach (var se in seats) if ((se.p - q).magnitude < 2.6f) { near = true; break; }
                    if (near) continue;
                    Tree(c.M(q, CM.Bark), q, y0, rng); placed++;
                }
        }

        /// A modern tower on a paved plaza.
        public static void HighRiseBlock(CityCtx c, BlockGeo g)
        {
            var prm = c.prof;
            var rng = c.rng;
            float inR = Poly.InRadius(g.p1);
            var foot = Poly.InsetConvex(g.p1, Mathf.Max(4f, inR - 15f));
            if (foot.Count < 3) return;
            foot = Poly.CleanConvex(foot, 3f, 10f);
            int floors = rng.Next(prm.highRiseFloorsMin, prm.highRiseFloorsMax + 1);
            float fh = 3.2f, h = floors * fh;
            var mid = Poly.Centroid(foot);
            var m = c.M(mid, CM.Tower);
            var rows = new[] { fh, fh * 2f, fh * 4f };
            float u = 0f;
            for (int i = 0; i < foot.Count; i++)
            {
                Vector2 a = foot[i], b = foot[(i + 1) % foot.Count];
                FitWall(m, a, b, 0f, h, 3.2f, rows, 6.4f, 6.4f);
                u += (b - a).magnitude;
                Spawn(c, SpawnSpot.Corner, a + (b - a).normalized * 1.2f + Outward(a, b) * 0.8f, -(b - a).normalized, 2.5f);
                if (i >= 1) break; // two corner points are enough
            }
            for (int i = 2; i < foot.Count; i++) { Vector2 a = foot[i], b = foot[(i + 1) % foot.Count]; FitWall(m, a, b, 0f, h, 3.2f, rows, 6.4f, 6.4f); u += (b - a).magnitude; }
            // roof with a plant room box
            c.M(mid, CM.Roof).Flat(foot, h, 4f);
            c.footprints.Add(foot.ToArray());
            var plant = Poly.InsetConvex(foot, Mathf.Min(4f, Poly.InRadius(foot) * 0.5f));
            if (plant.Count >= 3)
            {
                var pm = c.M(mid, CM.Plaster);
                for (int i = 0; i < plant.Count; i++) pm.Wall(plant[i], plant[(i + 1) % plant.Count], h, h + 3f, 8f, null, 0f, 4f, 4f);
                c.M(mid, CM.Roof).Flat(plant, h + 3f, 4f);
            }
            c.buildings++;
        }

        /// Post-war Gemeindebau: two or three long parallel slabs with lawn between.
        public static void GemeindebauBlock(CityCtx c, BlockGeo g)
        {
            var prm = c.prof;
            var rng = c.rng;
            var p = g.p1;
            int li = 0; float ll = 0f;
            for (int i = 0; i < p.Count; i++) { float l = (p[(i + 1) % p.Count] - p[i]).magnitude; if (l > ll) { ll = l; li = i; } }
            var ax = (p[(li + 1) % p.Count] - p[li]).normalized;
            var nIn = new Vector2(-ax.y, ax.x);
            float vmax = 0f; foreach (var q in p) vmax = Mathf.Max(vmax, Vector2.Dot(q - p[li], nIn));
            var area = Poly.InsetConvex(p, 1.5f);
            if (area.Count < 3) return;
            int floors = rng.Next(6, 9);
            float sh = 3.0f, h = floors * sh;
            for (float v = 1.5f; v + 11f < vmax; v += 26f)
            {
                var slab = new List<Vector2>(area);
                slab = Poly.ClipHalfPlane(slab, p[li] + nIn * v, nIn);
                slab = Poly.ClipHalfPlane(slab, p[li] + nIn * (v + 11f), -nIn);
                if (slab.Count < 3 || Poly.SignedArea(slab) < 60f) continue;
                if (Poly.SignedArea(slab) < 0) slab.Reverse();
                var mid = Poly.Centroid(slab);
                var m = c.M(mid, CM.Slab);
                float u = 0f;
                var rows = new[] { sh, sh * 2f };
                for (int i = 0; i < slab.Count; i++)
                {
                    Vector2 a = slab[i], b = slab[(i + 1) % slab.Count];
                    FitWall(m, a, b, 0f, h, 3f, rows, 3f, 3f);
                    u += (b - a).magnitude;
                }
                c.M(mid, CM.Roof).Flat(slab, h, 4f);
                c.footprints.Add(slab.ToArray());
                var e0 = slab[0]; var e1 = slab[1 % slab.Count];
                Spawn(c, SpawnSpot.Corner, e0 + (e1 - e0).normalized * 1.2f + Outward(e0, e1) * 0.8f, -(e1 - e0).normalized, 3f);
                c.buildings++;
            }
            // a couple of bare trees on the lawn
            for (int t = 0; t < 3; t++)
            {
                var q = Vector2.Lerp(area[rng.Next(area.Count)], Poly.Centroid(area), 0.75f);
                Tree(c.M(q, CM.Bark), q, Slab, rng);
            }
        }

        // ------------------------------------------------------------------ Gründerzeit details

        /// Cornice strip on a facade a->b (outward on the right) at height y.
        static void Strip(MeshData m, Vector2 a, Vector2 b, float y, float outD, float hgt, bool full)
        {
            var n = Outward(a, b);
            Vector2 ao = a + n * outD, bo = b + n * outD;
            m.Wall(ao, bo, y, y + hgt, 30f, null, 0f, 2f, 2f);
            m.Flat(CCW(new List<Vector2> { a, b, bo, ao }), y + hgt, 4f);
            if (!full) return;
            m.Flat(CCW(new List<Vector2> { a, b, bo, ao }), y, 4f, false);
            m.Wall(a, ao, y, y + hgt, 1f, null, 0f, 2f, 2f);
            m.Wall(bo, b, y, y + hgt, 1f, null, 0f, 2f, 2f);
        }

        /// Cornices between the floors, main cornice, mansard roof with dormers.
        static void GruenderzeitTop(CityCtx c, Bldg b, List<Vector2> foot, float st)
        {
            Vector2 mid = (b.f0 + b.f1) * 0.5f;
            var pm = c.M(mid, CM.Plaster);
            int floors = Mathf.RoundToInt(b.h / st);
            if (floors > 1) Strip(pm, b.f0, b.f1, st - 0.1f, 0.25f, 0.3f, false);            // above the shops
            if (floors > 3) Strip(pm, b.f0, b.f1, 3 * st - 0.1f, 0.12f, 0.16f, false);        // band under the upper floors
            Strip(pm, b.f0, b.f1, b.h - 0.45f, 0.45f, 0.45f, true);                         // main cornice

            float len = (b.f1 - b.f0).magnitude; if (len < 1f) return;
            var d = (b.f1 - b.f0) / len; var nIn = new Vector2(-d.y, d.x);
            const float md = 2.4f; // mansard depth = rise (45 degrees)
            var rm = c.M(mid, CM.Roof);
            Vector3 P(Vector2 q, float y) => new Vector3(q.x, y, q.y);
            var slopeN = new Vector3(-nIn.x, 1f, -nIn.y).normalized;
            var F = CCW(new List<Vector2>(foot));
            float depth = 0f; foreach (var q in F) depth = Mathf.Max(depth, Vector2.Dot(q - b.f0, nIn));
            if (RoofStats.On) RoofStats.Legacy(F, b.f0 + nIn * md, b.f1 + nIn * md, depth < md);
            if (RoofStats.LegacyRoofs) { LegacyMansard(rm, b, F, len, d, nIn, slopeN); Dormers(c, b, F, len, d, nIn, pm, rm, false); return; }

            // The mansard follows the real footprint: the slope is the strip of the footprint within m of the front, the
            // flat top is the rest, the gable ends stand on the footprint's own sides (slanted ones too). The old roof
            // assumed square side walls and a lot at least 2.4 m deep: on slanted corner lots its slope stuck out over the
            // neighbour or the street and left a wedge-shaped hole next to the top, on shallow lots it poked out the back.
            float m = Mathf.Min(md, depth * 0.6f);
            bool simple = F.Count >= 3 && Poly.SignedArea(F) > 0.5f && Poly.Triangulate(F) != null;
            if (m < 1f || !simple)
            {
                // too shallow (or a broken outline) for a mansard: flat roof with a low parapet
                if (F.Count >= 3) rm.FlatConcave(F, b.h, 4f);
                for (int i = 0; i < F.Count; i++) pm.Wall(F[i], F[(i + 1) % F.Count], b.h, b.h + 0.6f, 8f, null, 0f, 4f, 4f);
                if (RoofStats.On) RoofStats.Count(F, null, null, 0f, b.f0, nIn, true);
                return;
            }
            Vector2 io = b.f0 + nIn * m;
            var slope = Poly.ClipHalfPlane(F, io, -nIn);
            var top = Poly.ClipHalfPlane(F, io, nIn);
            float Dist(Vector2 q) => Mathf.Clamp(Vector2.Dot(q - b.f0, nIn), 0f, m);
            if (slope.Count >= 3)
            {
                var tris = Poly.Triangulate(slope);
                int b0 = rm.Vertices;
                foreach (var q in slope) rm.Add(P(q, b.h + Dist(q)), slopeN, new Vector2(0.3f * Vector2.Dot(q - b.f0, d) / len, len * Dist(q) / m));
                if (tris != null) for (int i = 0; i < tris.Count; i += 3) rm.Tri(b0 + tris[i], b0 + tris[i + 2], b0 + tris[i + 1]);
                else for (int i = 1; i < slope.Count - 1; i++) rm.Tri(b0, b0 + i + 1, b0 + i);
                // gable ends: every footprint side the slope runs into, from the cornice up to the slope
                for (int i = 0; i < slope.Count; i++)
                {
                    Vector2 a = slope[i], e = slope[(i + 1) % slope.Count];
                    float da = Dist(a), de = Dist(e);
                    if (da < 0.01f && de < 0.01f || da > m - 0.01f && de > m - 0.01f || (e - a).sqrMagnitude < 1e-4f) continue;
                    var o = Outward(a, e);
                    Face(rm, P(a, b.h), P(e, b.h), P(e, b.h + de), P(a, b.h + da), new Vector3(o.x, 0f, o.y), m);
                }
            }
            if (top.Count >= 3) rm.FlatConcave(top, b.h + m, 4f);
            if (RoofStats.On) RoofStats.Count(F, slope, top, m, b.f0, nIn, false);
            if (m >= 2f) Dormers(c, b, F, len, d, nIn, pm, rm, true);
        }

        static void LegacyMansard(MeshData rm, Bldg b, List<Vector2> F, float len, Vector2 d, Vector2 nIn, Vector3 slopeN)
        {
            const float md = 2.4f;
            Vector3 P(Vector2 q, float y) => new Vector3(q.x, y, q.y);
            Vector2 i0 = b.f0 + nIn * md, i1 = b.f1 + nIn * md;
            Face(rm, P(b.f0, b.h), P(b.f1, b.h), P(i1, b.h + md), P(i0, b.h + md), slopeN, len);
            Face(rm, P(b.f0, b.h), P(i0, b.h), P(i0, b.h + md), P(i0, b.h + md), new Vector3(-d.x, 0f, -d.y), md);
            Face(rm, P(b.f1, b.h), P(i1, b.h + md), P(i1, b.h), P(i1, b.h), new Vector3(d.x, 0f, d.y), md);
            var top = Poly.ClipHalfPlane(new List<Vector2>(F), i0, nIn);
            if (top.Count >= 3) rm.Flat(top, b.h + md, 4f);
        }

        /// Dormers, every other window; check = only those standing fully on the footprint (slanted ends, short lots).
        static void Dormers(CityCtx c, Bldg b, List<Vector2> F, float len, Vector2 d, Vector2 nIn, MeshData pm, MeshData rm, bool check)
        {
            var fm = c.M((b.f0 + b.f1) * 0.5f, b.facade);
            for (float s = 2.2f; s < len - 1.6f; s += 6f)
            {
                Vector2 c0 = b.f0 + d * (s - 0.6f) + nIn * 0.55f, c1 = b.f0 + d * (s + 0.6f) + nIn * 0.55f;
                if (check && !(Poly.InPolygon(F, c0 - d * 0.2f) && Poly.InPolygon(F, c1 + d * 0.2f) && Poly.InPolygon(F, c0 + nIn * 1.5f - d * 0.2f) && Poly.InPolygon(F, c1 + nIn * 1.5f + d * 0.2f))) continue;
                float y0 = b.h + 0.55f, y1 = b.h + 1.75f;
                fm.Wall(c0, c1, y0, y1, 2f, null, 0f, 1.2f, 1.2f);
                rm.Flat(CCW(new List<Vector2> { c0, c1, c1 + nIn * 1.3f, c0 + nIn * 1.3f }), y1, 4f);
                pm.Wall(c1, c1 + nIn * 1.3f, y0, y1, 2f, null, 0f, 2f, 2f);
                pm.Wall(c0 + nIn * 1.3f, c0, y0, y1, 2f, null, 0f, 2f, 2f);
            }
        }

        // ------------------------------------------------------------------ Stadtbahn viaduct (was the town wall)

        public static void BuildViaduct(CityCtx c)
        {
            var prm = c.prof;
            float H = prm.viaductHeight, W = prm.viaductWidth, half = W / 2f, pier = 1.4f, spring = H - 3.4f, rise = 1.7f;
            if (c.vSegs == null) ViaductLayout(c);
            var segs = c.vSegs; var gates = c.vGates; var town = c.vTown;
            if (c.planSrc == null) c.wallSegs.AddRange(segs);
            // a round pier at every joint fills the wedge between two pieces at a bend (no see-through slits)
            foreach (var v in c.vJoints) if (c.KeepPt(v)) Prism(c.M(v, CM.Brick), v, half * 1.42f, 8, 0f, H + 1f);

            var archSpots = new List<Vector2>();   // arch recess spawn points, at least 30 m apart (plan: town-wide order)
            for (int si = 0; si < segs.Count; si++)
                {
                    Vector2 a = segs[si].a, b = segs[si].b;
                    float len = (b - a).magnitude; if (len < 0.05f) continue;   // short pieces too: skipping them left gaps
                    var d = (b - a) / len; var nR = new Vector2(d.y, -d.x);
                    bool rightIsTown = Vector2.Dot(town - (a + b) * 0.5f, nR) > 0f;
                    // overlap at corners
                    // segments reach (almost) the far wall of their neighbour at corners, so no wedge stays open
                    float ext = half * 0.97f;
                    Vector2 a2 = a - d * ext, b2 = b + d * ext; float L = len + 2f * ext;
                    int bays = Mathf.Max(1, Mathf.RoundToInt(L / prm.archSpacing));
                    float bay = L / bays;
                    // end walls: the viaduct is hollow, so every segment end is closed (hidden inside the neighbour at corners)
                    if (c.KeepPt(a2)) c.M(a2, CM.Brick).Wall(a2 + nR * half, a2 - nR * half, 0f, H, 2f, new[] { spring }, 0f, 2f, 2f);
                    if (c.KeepPt(b2)) c.M(b2, CM.Brick).Wall(b2 - nR * half, b2 + nR * half, 0f, H, 2f, new[] { spring }, 0f, 2f, 2f);
                    for (int k = 0; k < bays; k++)
                    {
                        float s0 = k * bay, s1 = (k + 1) * bay, sm = (s0 + s1) / 2f;
                        Vector2 cen = a2 + d * sm;
                        // one bay = one item: own mesh anchor and random stream (a region builds only its own bays)
                        bool inPlan = c.planSrc == null;
                        if (!inPlan && !c.KeepPt(cen)) continue;
                        var rng = ItemRng(c, 9, si * 8192 + k);
                        var bm = c.M(cen, CM.Brick);
                        bool gate = false; foreach (var gp in gates) if ((gp - cen).magnitude < bay * 0.75f) gate = true;
                        // the town wall is the edge of the game: streets end at it (bricked bay). Only arches over the river stay open
                        // to look at; the invisible barrier along the wall (CityBuilder) keeps you in either way.
                        bool open = gate && c.d.At(c.Px(cen)) == CityClass.Water;
                        float o0 = s0 + pier / 2f, o1 = s1 - pier / 2f; // opening
                        foreach (int side in new[] { 1, -1 })
                        {
                            Vector2 off = nR * half * side;
                            Vector2 A = a2 + d * s0 + off, B = a2 + d * s1 + off, OA = a2 + d * o0 + off, OB = a2 + d * o1 + off;
                            // faces must look outwards: right side keeps a->b, left side reversed
                            if (side == 1) { bm.Wall(A, OA, 0f, H, 2f, new[] { spring }, s0, 2f, 2f); bm.Wall(OB, B, 0f, H, 2f, new[] { spring }, o1, 2f, 2f); }
                            else { bm.Wall(OA, A, 0f, H, 2f, new[] { spring }, s0, 2f, 2f); bm.Wall(B, OB, 0f, H, 2f, new[] { spring }, o1, 2f, 2f); }
                            // spandrel above the arch
                            int archSegs = 6;
                            for (int q = 0; q < archSegs; q++)
                            {
                                float t0 = q / (float)archSegs, t1 = (q + 1) / (float)archSegs;
                                float y0 = spring + rise * Mathf.Sin(t0 * Mathf.PI), y1 = spring + rise * Mathf.Sin(t1 * Mathf.PI);
                                Vector2 p0 = Vector2.Lerp(OA, OB, t0), p1 = Vector2.Lerp(OA, OB, t1);
                                var n3 = new Vector3(off.x, 0f, off.y).normalized;
                                Face(bm, new Vector3(p0.x, y0, p0.y), new Vector3(p0.x, H, p0.y), new Vector3(p1.x, H, p1.y), new Vector3(p1.x, y1, p1.y), n3, 2f);
                            }
                        }
                        // arch soffit + pier insides
                        Vector2 lo = a2 + d * o0, hi = a2 + d * o1;
                        Vector2 Lr = nR * half, Ll = -nR * half;
                        bm.Wall(lo + Ll, lo + Lr, 0f, spring, 2f, null, 0f, 2f, 2f);
                        bm.Wall(hi + Lr, hi + Ll, 0f, spring, 2f, null, 0f, 2f, 2f);
                        for (int q = 0; q < 6; q++)
                        {
                            float t0 = q / 6f, t1 = (q + 1) / 6f;
                            float y0 = spring + rise * Mathf.Sin(t0 * Mathf.PI), y1 = spring + rise * Mathf.Sin(t1 * Mathf.PI);
                            Vector2 p0 = Vector2.Lerp(lo, hi, t0), p1 = Vector2.Lerp(lo, hi, t1);
                            Face(bm, new Vector3((p0 + Ll).x, y0, (p0 + Ll).y), new Vector3((p0 + Lr).x, y0, (p0 + Lr).y), new Vector3((p1 + Lr).x, y1, (p1 + Lr).y), new Vector3((p1 + Ll).x, y1, (p1 + Ll).y), Vector3.down, 2f);
                        }
                        Vector2 townN = rightIsTown ? nR : -nR;
                        if (!open)
                        {
                            // bricked bay with a shop front on the town side
                            Vector2 i0 = lo, i1 = hi;
                            bm.Wall(rightIsTown ? i0 : i1, rightIsTown ? i1 : i0, 0f, spring + rise, 2f, new[] { spring }, 0f, 2f, 2f);
                            bm.Wall(rightIsTown ? i1 : i0, rightIsTown ? i0 : i1, 0f, spring + rise, 2f, null, 0f, 2f, 2f);
                            Vector2 f0 = (rightIsTown ? i0 : i1) + townN * 0.03f, f1 = (rightIsTown ? i1 : i0) + townN * 0.03f;
                            c.M(cen, rng.NextDouble() < 0.5 ? CM.ShopA : CM.ShopB).Wall(f0, f1, 0f, Mathf.Min(3.4f, spring), 4f, null, 0f, (o1 - o0), 3.4f);
                            // spawn point: in the arch recess in front of the bricked bay (town side), every other arch
                            {
                                Vector2 sp = cen + townN * (half - 0.5f); bool far = true;
                                foreach (var q in archSpots) if ((q - sp).sqrMagnitude < 30f * 30f) { far = false; break; }
                                if (far) { archSpots.Add(sp); Spawn(c, SpawnSpot.AlleyMouth, sp, townN, Mathf.Max(1f, half - 1f)); }
                            }
                        }
                        else if (!gate && rng.NextDouble() < 0.6)
                            Spawn(c, SpawnSpot.AlleyMouth, cen + townN * (half - 0.4f), townN, W - 1f);
                        // deck + parapets
                        var deck = new List<Vector2> { a2 + d * s0 - nR * half, a2 + d * s1 - nR * half, a2 + d * s1 + nR * half, a2 + d * s0 + nR * half };
                        bm.Flat(CCW(deck), H, 4f);
                        foreach (int side in new[] { 1, -1 })
                        {
                            Vector2 e0 = a2 + d * s0 + nR * half * side, e1 = a2 + d * s1 + nR * half * side;
                            Vector2 in0 = e0 - nR * 0.35f * side, in1 = e1 - nR * 0.35f * side;
                            if (side == 1) { bm.Wall(e0, e1, H, H + 1f, 4f, null, 0f, 2f, 2f); bm.Wall(in1, in0, H, H + 1f, 4f, null, 0f, 2f, 2f); }
                            else { bm.Wall(e1, e0, H, H + 1f, 4f, null, 0f, 2f, 2f); bm.Wall(in0, in1, H, H + 1f, 4f, null, 0f, 2f, 2f); }
                            bm.Flat(CCW(new List<Vector2> { e0, e1, in1, in0 }), H + 1f, 4f);
                        }
                    }
                    if (c.plan) continue;   // rails and masts are only geometry
                    // rails and wires in pieces of <= 20 m (one beam per wall segment made collider triangles hundreds of metres long)
                    void Long(Vector2 from, Vector2 to, float y, float r)
                    {
                        int pieces = Mathf.Max(1, Mathf.CeilToInt((to - from).magnitude / 20f));
                        for (int q = 0; q < pieces; q++)
                        {
                            Vector2 f0 = Vector2.Lerp(from, to, q / (float)pieces), f1 = Vector2.Lerp(from, to, (q + 1) / (float)pieces), fm = (f0 + f1) * 0.5f;
                            if (c.KeepPt(fm)) Beam(c.M(fm, CM.Metal), P3(f0, y), P3(f1, y), r);
                        }
                    }
                    foreach (float o in new[] { -2.3f, -0.85f, 0.85f, 2.3f }) Long(a2 + nR * o, b2 + nR * o, H + 0.12f, 0.05f);
                    // overhead masts every 30 m along each piece (per piece, so every region places them the same)
                    for (float mastAt = Mathf.Min(15f, len * 0.5f); mastAt < len; mastAt += 30f)
                    {
                        Vector2 mp = a + d * mastAt + nR * (half - 0.6f);
                        if (!c.KeepPt(mp)) continue;
                        var mm = c.M(mp, CM.Metal);
                        Beam(mm, P3(mp, H), P3(mp, H + 6.2f), 0.09f);
                        Beam(mm, P3(mp, H + 5.8f), P3(mp - nR * (half - 1f), H + 5.8f), 0.05f);
                    }
                    foreach (float o in new[] { -1.6f, 1.6f }) Long(a2 + nR * o, b2 + nR * o, H + 5.5f, 0.02f);
                }

            // corner towers -> station pavilions next to the viaduct (town side)
            foreach (var t in c.d.towers)
            {
                var p = c.W(new Vector2(t.x, t.y));
                bool atGate = false; foreach (var gp in gates) if ((gp - p).magnitude < 12f) atGate = true;
                if (atGate) continue;
                var dir = (town - p).normalized;
                var cpos = p + dir * (half + 6f);
                var side = new Vector2(-dir.y, dir.x);
                var box = CCW(new List<Vector2> { cpos - side * 6f - dir * 4f, cpos + side * 6f - dir * 4f, cpos + side * 6f + dir * 4f, cpos - side * 6f + dir * 4f });
                if (!c.plan && c.KeepPt(Poly.Centroid(box))) ExtrudeShape(c, box, 5.5f, true);
                c.labels.Add((new Vector3(cpos.x + dir.x * 4.1f, 4.4f, cpos.y + dir.y * 4.1f), Mathf.Atan2(-dir.x, -dir.y) * Mathf.Rad2Deg, "STATION", 0.45f));
            }
        }

        static Vector3 P3(Vector2 p, float y) => new Vector3(p.x, y, p.y);

        /// The viaduct's pieces, its gates (where streets pass) and the town centre: computed once (plan), shared with the regions.
        static void ViaductLayout(CityCtx c)
        {
            Vector2 town = Vector2.zero; int nb = 0;
            foreach (var b in c.blocks) { town += Poly.Centroid(b.p0); nb++; }
            c.vTown = nb > 0 ? town / nb : c.size / 2f;

            // where streets pass through: open bays (road segments in a 32 m grid, so this isn't wall x roads)
            const float G = 32f;
            var roadGrid = new Dictionary<(int, int), List<(Vector2, Vector2)>>();
            foreach (var re in c.d.roads.edges)
                for (int k = 1; k < re.pts.Count; k++)
                {
                    Vector2 ra = c.W(re.pts[k - 1]), rb = c.W(re.pts[k]);
                    for (int x = Mathf.FloorToInt(Mathf.Min(ra.x, rb.x) / G); x <= Mathf.FloorToInt(Mathf.Max(ra.x, rb.x) / G); x++)
                        for (int z = Mathf.FloorToInt(Mathf.Min(ra.y, rb.y) / G); z <= Mathf.FloorToInt(Mathf.Max(ra.y, rb.y) / G); z++)
                        {
                            if (!roadGrid.TryGetValue((x, z), out var l)) roadGrid[(x, z)] = l = new List<(Vector2, Vector2)>();
                            l.Add((ra, rb));
                        }
                }
            var gates = new List<Vector2>();
            var seen = new HashSet<(Vector2, Vector2, Vector2, Vector2)>();
            foreach (var we in c.d.walls.edges)
                for (int i = 1; i < we.pts.Count; i++)
                {
                    Vector2 a = c.W(we.pts[i - 1]), b = c.W(we.pts[i]);
                    seen.Clear();
                    for (int x = Mathf.FloorToInt(Mathf.Min(a.x, b.x) / G); x <= Mathf.FloorToInt(Mathf.Max(a.x, b.x) / G); x++)
                        for (int z = Mathf.FloorToInt(Mathf.Min(a.y, b.y) / G); z <= Mathf.FloorToInt(Mathf.Max(a.y, b.y) / G); z++)
                        {
                            if (!roadGrid.TryGetValue((x, z), out var l)) continue;
                            foreach (var (ra, rb) in l)
                                if (seen.Add((a, b, ra, rb)) && Poly.SegIntersect(a, b, ra, rb, out float t)) gates.Add(Vector2.Lerp(a, b, t));
                        }
                }
            c.vGates = gates;

            // the wall as straight pieces; donjon breaks the wall at its gates: join wall ends that face each other across a gap
            var segs = new List<(Vector2 a, Vector2 b)>();
            foreach (var we in c.d.walls.edges)
                for (int i = 1; i < we.pts.Count; i++) segs.Add((c.W(we.pts[i - 1]), c.W(we.pts[i])));
            {
                var wdeg = c.d.walls.Degrees();
                var ends = new List<Vector2>();
                for (int i = 0; i < wdeg.Length; i++) if (wdeg[i] == 1) ends.Add(c.W(c.d.walls.nodes[i]));
                var joined = new HashSet<int>();
                for (int i = 0; i < ends.Count; i++)
                {
                    if (joined.Contains(i)) continue;
                    int best = -1; float bd = 45f;
                    for (int j = 0; j < ends.Count; j++) if (j != i && !joined.Contains(j)) { float dd = (ends[j] - ends[i]).magnitude; if (dd < bd) { bd = dd; best = j; } }
                    if (best < 0) continue;
                    joined.Add(i); joined.Add(best);
                    segs.Add((ends[i], ends[best]));
                }
            }
            c.vSegs = segs;
            var verts = new List<Vector2>();
            foreach (var sg in segs) foreach (var v in new[] { sg.a, sg.b })
            {
                bool dup = false; foreach (var q in verts) if ((q - v).sqrMagnitude < 1f) { dup = true; break; }
                if (!dup) verts.Add(v);
            }
            c.vJoints = verts;
        }

        // ------------------------------------------------------------------ the river

        /// A real river: dark water, natural sloped banks (earth/grass, stones, reeds, bare trees) where open ground
        /// meets it, a stone quay wall with railing where streets run along it, and a footpath on the quay's foot
        /// (steps/ramps down every rampSpacing m). Bridges where streets cross (deck at street level).
        public static void BuildRiverGround(CityCtx c, Vector2 size)
        {
            var prm = c.prof;
            int nx = Mathf.CeilToInt(size.x / Cell), nz = Mathf.CeilToInt(size.y / Cell);
            float yPath = -prm.riverDepth, yW = yPath - 1.0f, yBed = yW - 0.7f;
            var wet = new bool[nx * nz]; var bridge = new bool[nx * nz];
            var landKind = new byte[nx * nz]; // 0 skip (under block), 1 asphalt, 2 ground
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    Vector2 a = new Vector2(i, j) * Cell, centre = a + Vector2.one * (Cell / 2f);
                    var px = c.Px(centre);
                    var cls = c.d.At(px);
                    int k = j * nx + i;
                    if (cls == CityClass.Water)
                    {
                        wet[k] = true;
                        foreach (var s in c.bridgeSegs) if (Poly.DistToSeg(centre, s.a, s.b) < 4f) { bridge[k] = true; break; }
                        continue;
                    }
                    if (CoveredBySlab(c, a, a + new Vector2(Cell, 0), a + new Vector2(Cell, Cell), a + new Vector2(0, Cell))) landKind[k] = 0;
                    else if (cls == CityClass.Road || c.d.BlockAt(px) >= 0) landKind[k] = 1;
                    else landKind[k] = 2;
                }
            bool In(int i, int j) => i >= 0 && j >= 0 && i < nx && j < nz;
            bool Wet(int i, int j) => In(i, j) && wet[j * nx + i];
            bool Street(int i, int j) => In(i, j) && !wet[j * nx + i] && landKind[j * nx + i] != 2;

            // ---- corner field: distance (in corners) to the bank and what kind of bank it is
            int cx = nx + 1, cz = nz + 1;
            var dc = new int[cx * cz]; var quay = new bool[cx * cz];
            var bfs = new Queue<int>();
            for (int j = 0; j < cz; j++)
                for (int i = 0; i < cx; i++)
                {
                    int ck = j * cx + i; dc[ck] = int.MaxValue;
                    bool anyWet = false, anyLand = false, street = false;
                    for (int dj = -1; dj <= 0; dj++) for (int di = -1; di <= 0; di++)
                        {
                            int ii = i + di, jj = j + dj; if (!In(ii, jj)) continue;
                            if (wet[jj * nx + ii]) anyWet = true; else { anyLand = true; if (landKind[jj * nx + ii] != 2) street = true; }
                        }
                    if (!anyWet) { dc[ck] = -1; continue; }
                    if (anyLand) { dc[ck] = 0; quay[ck] = street; bfs.Enqueue(ck); }
                }
            while (bfs.Count > 0)
            {
                int ck = bfs.Dequeue(); int i = ck % cx, j = ck / cx;
                foreach (var (di, dj) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int ii = i + di, jj = j + dj; if (ii < 0 || jj < 0 || ii >= cx || jj >= cz) continue;
                    int nk = jj * cx + ii;
                    if (dc[nk] != int.MaxValue) continue;
                    dc[nk] = dc[ck] + 1; quay[nk] = quay[ck]; bfs.Enqueue(nk);
                }
            }
            float[] quayH = { yPath, yPath, yPath - 0.6f, yW - 0.3f }, bankH = { 0f, yW * 0.35f, yW * 0.75f, yW - 0.2f };   // scales with the depth
            float CornerH(int i, int j)
            {
                int d = dc[j * cx + i]; if (d < 0) return 0f;
                var t = quay[j * cx + i] ? quayH : bankH;
                return d < t.Length ? t[d] : yBed;
            }

            // footpath cells: on the quay's foot, all corners at path height
            var walk = new bool[nx * nz];
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    if (!Wet(i, j) || bridge[j * nx + i]) continue;
                    bool all = true;
                    for (int q = 0; q < 4 && all; q++) { int ci = i + (q == 1 || q == 2 ? 1 : 0), cj = j + (q >= 2 ? 1 : 0); if (Mathf.Abs(CornerH(ci, cj) - yPath) > 0.01f) all = false; }
                    walk[j * nx + i] = all;
                }

            // steps down to the footpath: 4 cells along the quay wall, from a street
            var ramps = new Dictionary<int, float[]>(); // corner heights (00,10,11,01)
            var rampSpots = new List<Vector2>();
            int[] DX = { 1, 0, -1, 0 }, DZ = { 0, 1, 0, -1 };
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    int k = j * nx + i;
                    if (!walk[k]) continue;
                    for (int sdir = 0; sdir < 4; sdir++)
                    {
                        if (!Street(i + DX[sdir], j + DZ[sdir]) || landKind[(j + DZ[sdir]) * nx + i + DX[sdir]] == 0) continue; // street on side sdir
                        int rdir = (sdir + 1) % 4;
                        bool ok = true;
                        for (int s = 0; s < 4 && ok; s++)
                        {
                            int ii = i + DX[rdir] * s, jj = j + DZ[rdir] * s;
                            if (!In(ii, jj) || !walk[jj * nx + ii] || ramps.ContainsKey(jj * nx + ii)) ok = false;
                            else if (!Street(ii + DX[sdir], jj + DZ[sdir]) || landKind[(jj + DZ[sdir]) * nx + ii + DX[sdir]] == 0) ok = false;
                        }
                        var here = new Vector2(i, j) * Cell;
                        foreach (var rs in rampSpots) if ((rs - here).magnitude < prm.rampSpacing) ok = false;
                        if (!ok) continue;
                        rampSpots.Add(here);
                        for (int s = 0; s < 4; s++)
                        {
                            int ii = i + DX[rdir] * s, jj = j + DZ[rdir] * s;
                            var hts = new float[4];
                            Vector2[] corner = { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
                            for (int q = 0; q < 4; q++)
                            {
                                float along = s + Vector2.Dot(corner[q] - new Vector2(0.5f, 0.5f), new Vector2(DX[rdir], DZ[rdir])) + 0.5f;
                                hts[q] = yPath * Mathf.Clamp01(along / 4f);
                            }
                            ramps[jj * nx + ii] = hts;
                        }
                        break;
                    }
                }

            // corner height of a cell: q = 0 (x0,z0), 1 (x1,z0), 2 (x1,z1), 3 (x0,z1)
            float CH(int i, int j, int q)
            {
                if (!In(i, j) || !wet[j * nx + i]) return 0f;
                if (ramps.TryGetValue(j * nx + i, out var h)) return h[q];
                return CornerH(i + (q == 1 || q == 2 ? 1 : 0), j + (q >= 2 ? 1 : 0));
            }
            long Key(int x, int z) => ((long)x << 32) | (uint)z;
            void Q(CM mat, int i, int j, float y)
            {
                Vector2 a = new Vector2(i, j) * Cell, b = a + Vector2.one * Cell;
                var m = c.M((a + b) * 0.5f, mat);
                int v0 = m.Shared(Key(i, j), new Vector3(a.x, y, a.y), Vector3.up, a / 10f);
                int v1 = m.Shared(Key(i + 1, j), new Vector3(b.x, y, a.y), Vector3.up, new Vector2(b.x, a.y) / 10f);
                int v2 = m.Shared(Key(i + 1, j + 1), new Vector3(b.x, y, b.y), Vector3.up, b / 10f);
                int v3 = m.Shared(Key(i, j + 1), new Vector3(a.x, y, b.y), Vector3.up, new Vector2(a.x, b.y) / 10f);
                m.Quad(v0, v3, v2, v1);
            }
            // a cell on the corner heightfield (shared vertices per material; normals from the slope)
            void QH(CM mat, int i, int j)
            {
                Vector2 a = new Vector2(i, j) * Cell, b = a + Vector2.one * Cell;
                var m = c.M((a + b) * 0.5f, mat);
                Vector3 V(int ci, int cj) => new Vector3(ci * Cell, CornerH(ci, cj), cj * Cell);
                Vector3 N(int ci, int cj)
                {
                    float hx = CornerH(Mathf.Min(ci + 1, cx - 1), cj) - CornerH(Mathf.Max(ci - 1, 0), cj);
                    float hz = CornerH(ci, Mathf.Min(cj + 1, cz - 1)) - CornerH(ci, Mathf.Max(cj - 1, 0));
                    return new Vector3(-hx, 2f * Cell, -hz).normalized;
                }
                int Vx(int ci, int cj) => m.Shared(Key(ci, cj) ^ (1L << 62), V(ci, cj), N(ci, cj), new Vector2(ci, cj) * Cell / 10f);
                m.Quad(Vx(i, j), Vx(i, j + 1), Vx(i + 1, j + 1), Vx(i + 1, j));
            }

            // countryside merge as in BuildGround
            var done = new bool[nx * nz];
            for (int j = 0; j + 4 <= nz; j += 4)
                for (int i = 0; i + 4 <= nx; i += 4)
                {
                    bool all = true;
                    for (int jj = j - 1; jj <= j + 4 && all; jj++)
                        for (int ii = i - 1; ii <= i + 4 && all; ii++) if (In(ii, jj) && (wet[jj * nx + ii] || landKind[jj * nx + ii] != 2)) all = false;
                    if (!all) continue;
                    Vector2 a = new Vector2(i, j) * Cell, b = new Vector2(i + 4, j + 4) * Cell;
                    if (!InTown(c, (a + b) * 0.5f, 15f)) { for (int jj = j; jj < j + 4; jj++) for (int ii = i; ii < i + 4; ii++) done[jj * nx + ii] = true; continue; }
                    var m = c.M((a + b) * 0.5f, CM.Ground);
                    int v0 = m.Shared(Key(i, j), new Vector3(a.x, 0f, a.y), Vector3.up, a / 10f);
                    int v1 = m.Shared(Key(i + 4, j), new Vector3(b.x, 0f, a.y), Vector3.up, new Vector2(b.x, a.y) / 10f);
                    int v2 = m.Shared(Key(i + 4, j + 4), new Vector3(b.x, 0f, b.y), Vector3.up, b / 10f);
                    int v3 = m.Shared(Key(i, j + 4), new Vector3(a.x, 0f, b.y), Vector3.up, new Vector2(a.x, b.y) / 10f);
                    m.Quad(v0, v3, v2, v1);
                    for (int jj = j; jj < j + 4; jj++) for (int ii = i; ii < i + 4; ii++) done[jj * nx + ii] = true;
                }

            var rng = new System.Random(prm.seed * 7 + 1);
            var trees = new List<Vector2>();
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    int k = j * nx + i;
                    Vector2 o = new Vector2(i, j) * Cell, mid = o + Vector2.one * (Cell * 0.5f);
                    if (!InTown(c, mid, 15f)) continue;   // outside the wall: only the dark safety floor
                    if (!wet[k])
                    {
                        if (!done[k] && (landKind[k] == 1 || landKind[k] == 2))
                        {
                            var mat = landKind[k] == 1 ? CM.Asphalt : CM.Ground;
                            var pieces = CellOutsideSlabs(c, o, Cell);   // nothing under the sidewalk slabs (z-fighting)
                            if (pieces == null) Q(mat, i, j, 0f);
                            else FlatPieces(c.M(mid, mat), pieces, 0f);
                        }
                        // dead grass and bushes on open ground and natural banks (not under slabs, not on roads)
                        bool nearWater = false;
                        for (int dj = -2; dj <= 2 && !nearWater; dj++) for (int di = -2; di <= 2 && !nearWater; di++) if (Wet(i + di, j + dj)) nearWater = true;
                        if (landKind[k] == 2 && nearWater && rng.NextDouble() < 0.6)   // natural banks only: open land outside town would cost millions of vertices
                            Vegetate(c, o + Vector2.one * 0.3f, o + Vector2.one * (Cell - 0.3f), 0f, 10f, 2f, rng, (q, r) => !OnSlab(c, q));
                        // bare trees along natural banks
                        if (landKind[k] == 2 && (Wet(i + 1, j) || Wet(i - 1, j) || Wet(i, j + 1) || Wet(i, j - 1)) && rng.NextDouble() < 0.35)
                        {
                            bool free = true; foreach (var t in trees) if ((t - mid).sqrMagnitude < 12f * 12f) { free = false; break; }
                            if (free) { trees.Add(mid); Tree(c.props.Get(mid, (int)CM.Bark), mid + new Vector2((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f), 0f, rng); }
                        }
                        continue;
                    }
                    float h0 = CH(i, j, 0), h1 = CH(i, j, 1), h2 = CH(i, j, 2), h3 = CH(i, j, 3);
                    float lo = Mathf.Min(Mathf.Min(h0, h1), Mathf.Min(h2, h3)), hi = Mathf.Max(Mathf.Max(h0, h1), Mathf.Max(h2, h3));
                    if (ramps.TryGetValue(k, out var rh))
                    {
                        var m = c.M(o, CM.Stone);
                        Vector2[] cs = { o, o + new Vector2(Cell, 0), o + new Vector2(Cell, Cell), o + new Vector2(0, Cell) };
                        int b0 = m.Add(P3(cs[0], rh[0]), Vector3.up, cs[0] / 10f), b1 = m.Add(P3(cs[1], rh[1]), Vector3.up, cs[1] / 10f);
                        int b2 = m.Add(P3(cs[2], rh[2]), Vector3.up, cs[2] / 10f), b3 = m.Add(P3(cs[3], rh[3]), Vector3.up, cs[3] / 10f);
                        m.Quad(b0, b3, b2, b1);
                    }
                    else if (walk[k]) Q(CM.Sidewalk, i, j, yPath);
                    else
                    {
                        bool quaySide = quay[j * cx + i] && quay[(j + 1) * cx + i + 1];
                        QH(quaySide && hi > yW ? CM.Stone : CM.Ground, i, j);
                        if (lo < yW) Q(CM.Water, i, j, yW);
                        // reeds at the waterline and stones on natural banks
                        if (!quaySide && !bridge[k] && hi > yW && lo < yW + 0.3f && rng.NextDouble() < 0.2)
                        {
                            var rm = c.props.Get(mid, (int)CM.Bark);
                            for (int r = 0; r < 4; r++)
                            {
                                var rp = mid + new Vector2((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * 1.8f;
                                var b3 = P3(rp, yW - 0.2f);
                                Beam(rm, b3, b3 + new Vector3(((float)rng.NextDouble() - 0.5f) * 0.4f, 1.0f + (float)rng.NextDouble() * 0.7f, ((float)rng.NextDouble() - 0.5f) * 0.4f), 0.02f);
                            }
                        }
                        else if (!quaySide && hi > yW + 0.5f && rng.NextDouble() < 0.06)
                        {
                            var sp = mid + new Vector2((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f);
                            float sy = (h0 + h1 + h2 + h3) * 0.25f;
                            Beam(c.props.Get(sp, (int)CM.Stone), P3(sp, sy - 0.1f), P3(sp, sy + 0.25f), 0.25f + (float)rng.NextDouble() * 0.2f, 0.2f);
                        }
                    }
                    if (bridge[k])
                    {
                        Q(CM.Asphalt, i, j, 0f);
                        c.M(o, CM.Concrete).Flat(new List<Vector2> { o, o + new Vector2(Cell, 0), o + new Vector2(Cell, Cell), o + new Vector2(0, Cell) }, -0.6f, 4f, false);
                    }
                }

            // vertical faces between cells of different heights (quay walls, step sides), railings, bridge sides
            for (int j = -1; j < nz; j++)
                for (int i = -1; i < nx; i++)
                    for (int dir = 0; dir < 2; dir++)
                    {
                        int i2 = dir == 0 ? i + 1 : i, j2 = dir == 0 ? j : j + 1;
                        if (!In(i, j) && !In(i2, j2)) continue;
                        bool wa = Wet(i, j), wb = Wet(i2, j2);
                        if (!wa && !wb) continue;
                        if (!InTown(c, new Vector2(i + 1, j + 1) * Cell, 15f)) continue;
                        Vector2 e0, e1; int qa0, qa1, qb0, qb1;
                        if (dir == 0) { e0 = new Vector2(i + 1, j) * Cell; e1 = new Vector2(i + 1, j + 1) * Cell; qa0 = 1; qa1 = 2; qb0 = 0; qb1 = 3; }
                        else { e0 = new Vector2(i, j + 1) * Cell; e1 = new Vector2(i + 1, j + 1) * Cell; qa0 = 3; qa1 = 2; qb0 = 0; qb1 = 1; }
                        float ha0 = CH(i, j, qa0), ha1 = CH(i, j, qa1), hb0 = CH(i2, j2, qb0), hb1 = CH(i2, j2, qb1);
                        bool landEdge = wa != wb;
                        var m = c.M((e0 + e1) * 0.5f, CM.Stone);
                        Vector3 nAB = dir == 0 ? Vector3.right : Vector3.forward;
                        if (ha0 + ha1 > hb0 + hb1 + 0.01f) VFace(m, e0, e1, hb0, ha0, hb1, ha1, nAB);
                        else if (hb0 + hb1 > ha0 + ha1 + 0.01f) VFace(m, e0, e1, ha0, hb0, ha1, hb1, -nAB);
                        // railing on top of the quay wall (not on bridges, not at the top of the steps, not on natural banks)
                        if (landEdge)
                        {
                            int wi = wa ? i : i2, wj = wa ? j : j2;
                            int wk = wj * nx + wi;
                            float drop = Mathf.Min(wa ? ha0 : hb0, wa ? ha1 : hb1);
                            // you can never enter the river: a railing and an invisible wall on every land edge except where a bridge deck lands
                            if (!bridge[wk])
                            {
                                Vector3 tl = wa ? nAB : -nAB;
                                Vector2 sh2 = new Vector2(tl.x, tl.z) * 0.12f;
                                c.riverBarriers.Add((e0 + sh2, e1 + sh2));
                            }
                            if (!bridge[wk])
                            {
                                Vector3 toLand = wa ? nAB : -nAB;
                                Vector2 sh = new Vector2(toLand.x, toLand.z) * 0.12f;
                                c.M((e0 + e1) * 0.5f, CM.Fence).Wall(e0 + sh, e1 + sh, 0f, 1.05f, Cell, null, 0f, 1f, 1.05f);
                            }
                        }
                        // bridge deck sides with railings
                        bool ba = In(i, j) && bridge[j * nx + i], bb = In(i2, j2) && bridge[j2 * nx + i2];
                        if (ba != bb && wa && wb)
                        {
                            var n = ba ? nAB : -nAB;
                            VFace(c.M((e0 + e1) * 0.5f, CM.Concrete), e0, e1, -0.6f, 0f, -0.6f, 0f, n);
                            Vector2 sh = -new Vector2(n.x, n.z) * 0.12f;
                            c.M((e0 + e1) * 0.5f, CM.Fence).Wall(e0 + sh, e1 + sh, 0f, 1.05f, Cell, null, 0f, 1f, 1.05f);
                        }
                    }
        }

        /// Vertical quad along e0-e1 from (b0..t0) at e0 to (b1..t1) at e1, facing n.
        static void VFace(MeshData m, Vector2 e0, Vector2 e1, float b0, float t0, float b1, float t1, Vector3 n)
        {
            float len = (e1 - e0).magnitude;
            Vector3 p0 = P3(e0, b0), p1 = P3(e0, t0), p2 = P3(e1, t1), p3 = P3(e1, b1);
            float u0 = (e0.x + e0.y) / 4f, u1 = u0 + len / 4f;
            int i0 = m.Add(p0, n, new Vector2(u0, b0 / 4f)), i1 = m.Add(p1, n, new Vector2(u0, t0 / 4f)), i2 = m.Add(p2, n, new Vector2(u1, t1 / 4f)), i3 = m.Add(p3, n, new Vector2(u1, b1 / 4f));
            // decide the winding from the edge direction (bottom, top, top, bottom faces cross(up, e1-e0));
            // the vertices can't be used because one end of a wall may have zero height
            var along = new Vector3(e1.x - e0.x, 0f, e1.y - e0.y);
            if (Vector3.Dot(Vector3.Cross(Vector3.up, along), n) >= 0f) m.Quad(i0, i1, i2, i3); else m.Quad(i0, i3, i2, i1);
        }

        // ------------------------------------------------------------------ street furniture

        static readonly string[] NameA = { "Linden", "Berg", "Mühl", "Kirchen", "Schmied", "Wein", "Stern", "Rosen", "Garten", "Hafner", "Färber", "Kohl", "Spital", "Tabor", "Pilgram", "Schotten", "Burg", "Kaiser", "Ziegler", "Radetzky", "Nuss", "Kastanien", "Ahorn", "Schikaneder", "Strozzi", "Lange", "Breite", "Schlössel", "Uhland", "Mozart", "Haydn", "Glaser", "Hahn", "Thurn", "Säulen", "Schlick", "Servit", "Wasa", "Lazarett", "Porzellan", "Grünentor", "Fürsten", "Pasteur", "Sechsschimmel", "Liechtenstein", "Marien", "Brunnen", "Turm", "Linsen", "Hofer", "Hörl", "Mosert", "Clusius", "Kolin", "Garnison", "Rotenhaus", "Universitäts", "Boltzmann", "Canisius", "Pramer", "Sobieski", "Harmonie", "Galileo", "Löblich", "Simon", "Sporken", "Spiegel", "Fluss", "Schwarzspanier", "Mohren" };
        static readonly string[] NameAdj = { "Alser", "Währinger", "Nussdorfer", "Hernalser", "Ottakringer", "Josefstädter", "Lerchenfelder", "Gumpendorfer", "Wiedner", "Favoritner", "Simmeringer", "Döblinger", "Heiligenstädter", "Rossauer", "Gersthofer" };
        static readonly string[] NameB = { "gasse", "gasse", "gasse", "gasse", "straße", "straße", "weg", "zeile" };
        static readonly string[] Real = { "Liechtensteinstraße", "Fürstengasse", "Pasteurgasse", "Sechsschimmelgasse", "Porzellangasse", "Berggasse", "Thurngasse", "Glasergasse", "Grünentorgasse", "Hahngasse", "Servitengasse", "Wasagasse", "Spitalgasse", "Lazarettgasse", "Säulengasse", "Schlickgasse", "Währinger Straße", "Nussdorfer Straße", "Alser Straße", "Boltzmanngasse", "Canisiusgasse", "Sobieskigasse", "Harmoniegasse", "Hörlgasse", "Mosergasse", "Kolingasse", "Pramergasse", "Clusiusgasse" };

        static readonly string[] NameTypes = { "Gasse", "Strasse", "Weg", "Quay" };
        static Dictionary<string, List<string>> viennaNames;
        /// Loads every real Vienna street name by type (Resources/City/StreetNames_*.txt, made by Editor/Tools/ViennaStreetNames.cs).
        /// Call on the main thread before planning a town: the plan runs on a worker thread, where Resources can't load.
        public static void PreloadStreetNames()
        {
            if (viennaNames != null) return;
            var all = new Dictionary<string, List<string>>();
            foreach (var type in NameTypes)
            {
                var l = new List<string>();
                var ta = Resources.Load<TextAsset>("City/StreetNames_" + type);
                if (ta != null) foreach (var raw in ta.text.Split('\n')) { var t = raw.Trim(); if (t.Length > 0) l.Add(t); }
                all[type] = l;
            }
            viennaNames = all;
        }
        /// Empty if PreloadStreetNames never ran (then the composed names are used).
        static List<string> ViennaNames(string type) => viennaNames != null && viennaNames.TryGetValue(type, out var l) ? l : new List<string>();

        /// One name per street (edges chained straight through junctions), unique in the town.
        /// Quay streets along the river end in "-lände". Also used by the phone map.
        public static Dictionary<int, string> StreetNames(CityCtx c, System.Random rng)
        {
            var roads = c.d.roads; int n = roads.edges.Count;
            var parent = new int[n]; for (int i = 0; i < n; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            Vector2 Dir(int ei, int node)   // leaving direction of edge ei at node
            {
                var p = roads.edges[ei].pts; if (p.Count < 2) return Vector2.zero;
                return roads.edges[ei].a == node ? (p[Mathf.Min(2, p.Count - 1)] - p[0]).normalized : (p[Mathf.Max(0, p.Count - 3)] - p[p.Count - 1]).normalized;
            }
            var eo = roads.EdgesOf();
            var isQuay = new bool[n]; for (int i = 0; i < n; i++) isQuay[i] = Quay(i);
            for (int ni = 0; ni < roads.nodes.Count; ni++)
            {
                var list = eo[ni]; var used = new HashSet<int>();
                var pairs = new List<(float dot, int x, int y)>();
                for (int i = 0; i < list.Count; i++) for (int j = i + 1; j < list.Count; j++)
                    {
                        if (list[i] == list[j]) continue;
                        float dot = Vector2.Dot(Dir(list[i], ni), Dir(list[j], ni));
                        // continues roughly straight on; the quay follows the river's bends, so it keeps its name around them
                        if (isQuay[list[i]] && isQuay[list[j]] && dot < 0.3f) pairs.Add((dot - 2f, list[i], list[j]));
                        else if (dot < -0.75f) pairs.Add((dot, list[i], list[j]));
                    }
                // all quay pieces meeting here are one quay (one name per bank)
                for (int i = 0; i < list.Count; i++) for (int j = i + 1; j < list.Count; j++)
                        if (isQuay[list[i]] && isQuay[list[j]]) parent[Find(list[i])] = Find(list[j]);
                pairs.Sort((p1, p2) => p1.dot.CompareTo(p2.dot));
                foreach (var pr in pairs)
                {
                    if (used.Contains(pr.x) || used.Contains(pr.y)) continue;
                    used.Add(pr.x); used.Add(pr.y); parent[Find(pr.x)] = Find(pr.y);
                }
            }
            bool Quay(int ei)
            {
                var e = roads.edges[ei]; if (e.bridge) return false;
                int wet = 0, tot = 0;
                for (int k = 0; k < e.pts.Count; k++)
                {
                    var w = c.W(e.pts[k]); tot++;
                    for (int q = 0; q < 8; q++)
                    {
                        float ang = q * Mathf.PI / 4f;
                        if (c.d.At(c.Px(w + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 12f)) == CityClass.Water) { wet++; break; }
                    }
                }
                return tot > 0 && wet * 2 >= tot;
            }
            var groupQuay = new Dictionary<int, int>(); var groupLen = new Dictionary<int, int>();
            for (int i = 0; i < n; i++) { int g = Find(i); groupLen[g] = groupLen.TryGetValue(g, out var l) ? l + 1 : 1; if (isQuay[i]) groupQuay[g] = groupQuay.TryGetValue(g, out var q) ? q + 1 : 1; }
            var taken = new HashSet<string>(); var byGroup = new Dictionary<int, string>(); var names = new Dictionary<int, string>();
            // the street's role picks the list: the longest / widest streets are Straßen, short or narrow links Wege, the rest Gassen
            var gLen = new Dictionary<int, float>(); var gWid = new Dictionary<int, float>(); var gCon = new Dictionary<int, int>(); var gPos = new Dictionary<int, Vector2>();
            for (int i = 0; i < n; i++)
            {
                int g = Find(i); float len = roads.edges[i].Length;
                var ep = roads.edges[i].pts; if (!gPos.ContainsKey(g) && ep.Count > 0) gPos[g] = c.W(ep[ep.Count / 2]);
                gLen[g] = (gLen.TryGetValue(g, out var a) ? a : 0f) + len;
                gWid[g] = (gWid.TryGetValue(g, out var w) ? w : 0f) + roads.edges[i].width * len;
                if (roads.edges[i].connector) gCon[g] = (gCon.TryGetValue(g, out var cc) ? cc : 0) + 1;
            }
            var lens = gLen.Values.OrderBy(v => v).ToList(); var wids = gLen.Keys.Select(g => gWid[g] / Mathf.Max(gLen[g], 1e-3f)).OrderBy(v => v).ToList();
            // shares roughly like Vienna's own: about 6 in 10 streets are Gassen, 2 in 10 Straßen, 2 in 10 Wege
            float lenHi = lens[Mathf.Clamp((int)(lens.Count * 0.88f), 0, lens.Count - 1)], lenLo = lens[Mathf.Clamp((int)(lens.Count * 0.15f), 0, lens.Count - 1)];
            float widHi = wids[Mathf.Clamp((int)(wids.Count * 0.93f), 0, wids.Count - 1)], widLo = wids[Mathf.Clamp((int)(wids.Count * 0.06f), 0, wids.Count - 1)];
            string Role(int g)
            {
                float len = gLen[g], wid = gWid[g] / Mathf.Max(len, 1e-3f);
                if (len >= lenHi || wid >= widHi) return "Strasse";
                if (len <= lenLo || wid <= widLo || (gCon.TryGetValue(g, out var cn) && cn * 2 >= groupLen[g])) return "Weg";
                return "Gasse";
            }
            var pools = new Dictionary<string, List<string>>();
            foreach (var t in NameTypes) pools[t] = new List<string>(ViennaNames(t));
            // the biggest towns have more streets than Vienna has names: then a name comes back, but never within 1.5 km of its first street
            var usedAt = new Dictionary<string, List<Vector2>>();
            bool FarFromSame(string nm, Vector2 at) { if (!usedAt.TryGetValue(nm, out var l)) return true; foreach (var q in l) if ((q - at).sqrMagnitude < 1500f * 1500f) return false; return true; }
            string Make(string role, Vector2 at)
            {
                for (int t = 0; t < 200; t++)
                {
                    string s;
                    // a real Vienna name of that type, each used once per town; another type's list if one runs out
                    var pool = pools[role]; if (pool.Count == 0) pool = pools["Gasse"]; if (pool.Count == 0) pool = pools["Strasse"]; if (pool.Count == 0) pool = pools["Weg"];
                    if (pool.Count > 0) { int k = rng.Next(pool.Count); s = pool[k]; pool[k] = pool[pool.Count - 1]; pool.RemoveAt(pool.Count - 1); }
                    else
                    {
                        var all = ViennaNames(role == "Quay" ? "Quay" : role); if (all.Count == 0) all = ViennaNames("Gasse");
                        if (all.Count == 0) s = NameA[rng.Next(NameA.Length)] + NameB[rng.Next(NameB.Length)];
                        else { s = all[rng.Next(all.Count)]; if (!FarFromSame(s, at)) continue; }
                    }
                    if (taken.Add(s) || (pool.Count == 0 && FarFromSame(s, at))) { if (!usedAt.TryGetValue(s, out var ul)) usedAt[s] = ul = new List<Vector2>(); ul.Add(at); return s; }
                }
                string f = "Gasse " + (taken.Count + 1); taken.Add(f); return f;
            }
            for (int i = 0; i < n; i++)
            {
                int g = Find(i);
                if (!byGroup.TryGetValue(g, out var nm))
                {
                    bool quay = groupQuay.TryGetValue(g, out var qn) && qn * 2 >= groupLen[g];
                    byGroup[g] = nm = Make(quay ? "Quay" : Role(g), gPos.TryGetValue(g, out var gp) ? gp : Vector2.zero);
                }
                names[i] = nm;
            }
            return names;
        }

        public static void StreetFurniture(CityCtx c)
        {
            var prm = c.prof;
            var P = c.props;
            float median = c.d.roadWidthPx;
            bool region = c.planSrc != null;
            System.Random rng;

            // parked cars along the curbs (only geometry: not in the plan; a random stream per curb edge)
            for (int bi = 0; bi < c.blocks.Count && !c.plan; bi++)
            {
                var g = c.blocks[bi];
                if (!g.regular || g.p0 == null || !c.WantKeep(Expand(g.bounds, 6f))) continue;
                for (int i = 0; i < g.p0.Count; i++)
                {
                    rng = ItemRng(c, 5, bi * 256 + i);
                    Vector2 a = g.p0[i], b = g.p0[(i + 1) % g.p0.Count];
                    float len = (b - a).magnitude; if (len < 20f) continue;
                    var d = (b - a) / len; var outw = Outward(a, b);
                    // bumper to bumper like real parking lanes: each car takes its own length plus a gap
                    for (float s = 6f; s < len - 6f;)
                    {
                        int variant = rng.NextDouble() < 0.12 ? 2 : rng.Next(2);
                        float clen = CarTypes[variant].len;
                        float mid = s + clen * 0.5f;
                        s += clen + 0.8f + (float)rng.NextDouble() * 1.2f;
                        if (mid > len - 6f) break;
                        if (rng.NextDouble() > prm.carDensity) { s += 2f; continue; }
                        var cp = a + d * mid + outw * 1.25f;
                        var cls = c.d.At(c.Px(cp));
                        if (cls != CityClass.Road || OnSlab(c, cp + outw * 1.2f)) continue;
                        // narrow streets: a 3 m lane must stay free; if there's only room for one parking side, one fixed side gets it
                        if (OnSlab(c, cp + outw * 4.1f)) continue;
                        if (OnSlab(c, cp + outw * 6.2f) && Vector2.Dot(outw, new Vector2(0.6f, 0.8f)) < 0f) continue;
                        bool hitsPost = c.LampIndex().Any(cp, 3.3f);   // never park on top of / against a lamp post
                        if (hitsPost || !c.Clear(cp, 2.4f)) continue;
                        Car(P, cp, rng.NextDouble() < 0.5 ? d : -d, rng.NextDouble() < 0.5 ? CM.CarA : CM.CarB, variant);
                    }
                }
            }

            // street names (for the signs at junctions) and the plates: town-wide data, plan / full build only
            if (!region) StreetSigns(c);

            // kiosks, advertising columns, bollards, bike racks, bins
            var regular = new List<int>();
            for (int bi = 0; bi < c.blocks.Count; bi++) { var g = c.blocks[bi]; if (g.regular && g.src.id >= 0 && g.p1 != null) regular.Add(bi); }
            for (int k = 0; k < prm.kiosks && regular.Count > 0; k++)
            {
                rng = ItemRng(c, 6, k);
                var g = c.blocks[regular[rng.Next(regular.Count)]];
                int v = rng.Next(g.p0.Count);
                var V = g.p0[v]; var inward = (Poly.Centroid(g.p0) - V).normalized;
                if (!c.Clear(V + inward * 1.7f, 1.6f)) continue;
                if (c.KeepPt(V + inward * 1.7f)) Kiosk(c, P, V + inward * 1.7f, inward);
                // spawn point: tucked behind the kiosk (block side), stepping out past its corner
                var ks = new Vector2(-inward.y, inward.x) * (rng.NextDouble() < 0.5 ? 1f : -1f);
                Spawn(c, SpawnSpot.Corner, V + inward * 2.9f + ks * 0.9f, ks, 1.5f);
            }
            foreach (int bi in regular)
            {
                var g = c.blocks[bi];
                if (!c.WantKeep(Expand(g.bounds, 2f))) continue;
                rng = ItemRng(c, 7, bi);
                if (rng.NextDouble() < prm.columnChance)
                {
                    int v = rng.Next(g.p0.Count);
                    var V = g.p0[v]; var inward = (Poly.Centroid(g.p0) - V).normalized;
                    var cp = V + inward * 1.3f;
                    if (!c.Clear(cp, 0.8f)) goto noColumn;
                    var pm = P.Get(cp, (int)CM.Poster);
                    Prism(pm, cp, 0.55f, 10, Slab, Slab + 2.8f);
                    var mm = P.Get(cp, (int)CM.Metal);
                    Prism(mm, cp, 0.66f, 10, Slab + 2.8f, Slab + 3.05f);
                    Prism(mm, cp, 0.3f, 6, Slab + 3.05f, Slab + 3.4f);
                    // spawn point: behind the advertising column
                    var cs = new Vector2(-inward.y, inward.x) * (rng.NextDouble() < 0.5 ? 1f : -1f);
                    Spawn(c, SpawnSpot.Corner, cp + inward * 0.95f + cs * 0.3f, cs, 1f);
                }
                noColumn:
                if (c.plan) continue;   // the rest is only geometry
                if (rng.NextDouble() < 0.3)
                {
                    int v = rng.Next(g.p0.Count);
                    Vector2 V = g.p0[v], nx = g.p0[(v + 1) % g.p0.Count];
                    var d = (nx - V).normalized; var inw = -Outward(V, nx);
                    var mm = P.Get(V, (int)CM.Metal);
                    if (c.Clear(V + d * 3.4f + inw * 0.35f, 2.4f))
                    for (int q = 1; q <= 3; q++) Prism(mm, V + d * (1.2f * q + 1f) + inw * 0.35f, 0.09f, 6, Slab, Slab + 0.9f);
                }
                if (rng.NextDouble() < 0.12)
                {
                    int v = rng.Next(g.p0.Count);
                    Vector2 V = g.p0[v], nx = g.p0[(v + 1) % g.p0.Count];
                    if ((nx - V).magnitude < 14f || !c.Clear((V + nx) * 0.5f + -Outward(V, nx) * 1.2f, 2f)) continue;
                    var d = (nx - V).normalized; var inw = -Outward(V, nx);
                    var mm = P.Get(V, (int)CM.Metal);
                    for (int q = 0; q < 4; q++)
                    {
                        var hp = (V + nx) * 0.5f + d * (q * 0.9f - 1.35f) + inw * 1.2f;
                        Vector2 h0 = hp - inw * 0.35f, h1 = hp + inw * 0.35f;
                        Beam(mm, P3(h0, Slab), P3(h0, Slab + 0.8f), 0.025f);
                        Beam(mm, P3(h1, Slab), P3(h1, Slab + 0.8f), 0.025f);
                        Beam(mm, P3(h0, Slab + 0.8f), P3(h1, Slab + 0.8f), 0.025f);
                    }
                }
            }
            if (c.plan) return;
            var lamps = c.lamps;
            for (int li = 0; li < lamps.Count; li++)
            {
                var l = lamps[li];
                if (!c.KeepPt(new Vector2(l.pos.x, l.pos.z), 1f) || Hash01(c, 8, li) > 0.22f) continue;
                var fwd = new Vector2(Mathf.Sin(l.yaw * Mathf.Deg2Rad), Mathf.Cos(l.yaw * Mathf.Deg2Rad));
                var right = new Vector2(fwd.y, -fwd.x);
                var bp = new Vector2(l.pos.x, l.pos.z) + right * 0.45f;
                if (!c.Clear(bp, 0.4f)) continue;
                Prism(P.Get(bp, (int)CM.Metal), bp, 0.22f, 8, l.pos.y, l.pos.y + 0.85f);
            }
        }

        /// Street names and the name plates at junction corners (town-wide: plan / full build).
        static void StreetSigns(CityCtx c)
        {
            var prm = c.prof;
            var names = StreetNames(c, new System.Random(prm.seed * 19 + 11));
            c.streetNames = names;

            // street-name plates on the facades at junction corners (Vienna: plates on the buildings, no poles)
            var deg = c.d.roads.Degrees();
            var eo = c.d.roads.EdgesOf();
            int signs = 0;
            var usedFronts = new HashSet<int>();
            for (int ni = 0; ni < c.d.roads.nodes.Count && signs < prm.maxStreetSigns; ni++)
            {
                if (deg[ni] < 3) continue;
                var np = c.W(c.d.roads.nodes[ni]);
                // the building fronts whose corner is closest to the junction: one plate per street at this corner
                int placedHere = 0;
                for (int pass = 0; pass < 2 && placedHere < 2; pass++)
                {
                    int bf = -1; bool atB = false; float bd = 16f;
                    for (int fi = 0; fi < c.fronts.Count; fi++)
                    {
                        if (usedFronts.Contains(fi)) continue;
                        var f = c.fronts[fi];
                        if ((f.b - f.a).magnitude < 4f) continue;
                        float da = (f.a - np).magnitude, db = (f.b - np).magnitude;
                        if (da < bd) { bd = da; bf = fi; atB = false; }
                        if (db < bd) { bd = db; bf = fi; atB = true; }
                    }
                    if (bf < 0) break;
                    usedFronts.Add(bf);
                    var fr = c.fronts[bf];
                    Vector2 corner = atB ? fr.b : fr.a, along = ((atB ? fr.a : fr.b) - corner).normalized;
                    var pos = corner + along * 1.4f + fr.outward * 0.06f;
                    // text reads left to right for someone in the street: the label's forward points into the wall
                    float yaw = Mathf.Atan2(-fr.outward.x, -fr.outward.y) * Mathf.Rad2Deg;
                    // the street this facade faces: the junction edge closest to a point out in front of the plate
                    // (measured from the plate itself, at a corner the cross street was often closer: wrong name)
                    var front = pos + fr.outward * 5f;
                    int bestE = eo[ni][0]; float be = float.MaxValue;
                    foreach (int ei in eo[ni])
                    {
                        var pts = c.d.roads.edges[ei].pts;
                        for (int k = 1; k < pts.Count; k++) { float dd = Poly.DistToSeg(front, c.W(pts[k - 1]), c.W(pts[k])); if (dd < be) { be = dd; bestE = ei; } }
                    }
                    c.signs.Add((new Vector3(pos.x, 3.0f, pos.y), yaw, names[bestE]));
                    signs++; placedHere++;
                }
            }

        }

        // ------------------------------------------------------------------ cars

        /// Side profiles (x = length from the rear, y = height): body (full width) and glasshouse (narrower), per variant.
        static readonly (float len, float width, Vector2[] body, Vector2[] cabin, float wheelR)[] CarTypes =
        {
            // hatchback
            (3.9f, 1.7f,
             new[] { new Vector2(0.05f, 0.28f), new Vector2(3.85f, 0.28f), new Vector2(3.9f, 0.55f), new Vector2(3.8f, 0.8f), new Vector2(2.9f, 0.9f), new Vector2(0.15f, 0.95f), new Vector2(0f, 0.6f) },
             new[] { new Vector2(0.2f, 0.94f), new Vector2(2.85f, 0.9f), new Vector2(2.2f, 1.42f), new Vector2(0.4f, 1.45f), new Vector2(0.15f, 1.15f) }, 0.3f),
            // sedan
            (4.5f, 1.78f,
             new[] { new Vector2(0.05f, 0.3f), new Vector2(4.45f, 0.3f), new Vector2(4.5f, 0.55f), new Vector2(4.4f, 0.78f), new Vector2(3.3f, 0.88f), new Vector2(0.35f, 0.92f), new Vector2(0f, 0.78f), new Vector2(0f, 0.5f) },
             new[] { new Vector2(0.75f, 0.92f), new Vector2(3.25f, 0.88f), new Vector2(2.6f, 1.4f), new Vector2(1.35f, 1.42f) }, 0.32f),
            // van
            (4.9f, 1.9f,
             new[] { new Vector2(0.05f, 0.32f), new Vector2(4.85f, 0.32f), new Vector2(4.9f, 0.65f), new Vector2(4.8f, 1.0f), new Vector2(0.0f, 1.05f), new Vector2(0f, 0.6f) },
             new[] { new Vector2(0.05f, 1.05f), new Vector2(4.75f, 1.0f), new Vector2(4.05f, 1.75f), new Vector2(0.1f, 1.95f) }, 0.34f),
        };

        /// The parked-car model on its own (the moving car event): centred on the origin at ground level, facing +Z.
        /// Returns the paint and dark (glass, wheels) parts plus the type's length and width.
        public static (MeshData paint, MeshData dark, float len, float width) CarModel(int variant, CM paint)
        {
            var P = new ChunkSet(10000f);
            Car(P, Vector2.zero, new Vector2(0f, 1f), paint, variant);
            var t = CarTypes[Mathf.Abs(variant) % CarTypes.Length];
            P.chunks.TryGetValue((0, 0, (int)paint), out var body);
            P.chunks.TryGetValue((0, 0, (int)CM.Dark), out var dark);
            return (body, dark, t.len, t.width);
        }

        /// A parked car (~150-250 triangles): closed body and glasshouse extruded from side profiles, dark windows,
        /// six-sided wheels. Every face is wound to face outward.
        static void Car(ChunkSet P, Vector2 p, Vector2 d, CM paint, int variant)
        {
            var t = CarTypes[Mathf.Abs(variant) % CarTypes.Length];
            var side = new Vector2(-d.y, d.x);
            Vector2 rear = p - d * (t.len * 0.5f);
            Vector3 W(float x, float y, float z) => P3(rear + d * x + side * z, y);
            Vector3 Dir(float x, float y, float z) => new Vector3(d.x * x + side.x * z, y, d.y * x + side.y * z);
            var body = P.Get(p, (int)paint); var dark = P.Get(p, (int)CM.Dark);
            float hw = t.width * 0.5f;
            Prism(body, body, t.body, -hw, hw, W, Dir, false);
            // glasshouse: narrower; its sides and the sloped front/back are glass, the roof is paint (van: panel sides)
            bool van = variant % CarTypes.Length == 2;
            Prism(body, dark, t.cabin, -(hw - 0.1f), hw - 0.1f, W, Dir, true, van);
            // wheels: hexagonal prisms poking out under the body
            foreach (float wx in new[] { t.len * 0.2f, t.len * 0.8f })
                foreach (float sz in new[] { -1f, 1f })
                {
                    float z0 = sz * (hw - 0.02f), z1 = sz * (hw - 0.24f);
                    var hex = new Vector2[6];
                    for (int k = 0; k < 6; k++) hex[k] = new Vector2(wx + Mathf.Cos(k * Mathf.PI / 3f) * t.wheelR, t.wheelR + Mathf.Sin(k * Mathf.PI / 3f) * t.wheelR);
                    Prism(dark, dark, hex, Mathf.Min(z0, z1), Mathf.Max(z0, z1), W, Dir, false);
                }
        }

        /// Extrudes a side profile across z0..z1. capMat for the two flat sides, stripMat for the edges around.
        /// cabin = true: the two sides and the sloped edges are glass (capMat = paint is used for the flat roof edge only).
        static void Prism(MeshData strip, MeshData cap, Vector2[] prof, float z0, float z1,
                          System.Func<float, float, float, Vector3> W, System.Func<float, float, float, Vector3> Dir, bool cabin, bool panelSides = false)
        {
            var pr = new List<Vector2>(prof);
            if (Poly.SignedArea(pr) < 0f) pr.Reverse();   // CCW in (x, y): edge outward normal = (dy, -dx)
            int n = pr.Count;
            // flat sides
            var tris = Poly.Triangulate(pr);
            if (tris != null)
                foreach (var (z, nz) in new[] { (z1, 1f), (z0, -1f) })
                {
                    var m = cabin && !panelSides ? cap : strip;
                    var nrm = Dir(0f, 0f, nz).normalized;
                    // one vertex per profile corner, shared by the cap's triangles
                    int b0 = m.v.Count;
                    for (int i = 0; i < n; i++) { var q = W(pr[i].x, pr[i].y, z); m.Add(q, nrm, new Vector2(q.x + q.z, q.y) * 0.5f); }
                    Vector3 qa = m.v[b0 + tris[0]], qb = m.v[b0 + tris[1]], qc = m.v[b0 + tris[2]];
                    bool keep = Vector3.Dot(Vector3.Cross(qb - qa, qc - qa), nrm) >= 0f;   // same orientation for every ear
                    for (int i = 0; i < tris.Count; i += 3)
                        if (keep) m.Tri(b0 + tris[i], b0 + tris[i + 1], b0 + tris[i + 2]); else m.Tri(b0 + tris[i], b0 + tris[i + 2], b0 + tris[i + 1]);
                }
            // edges around the profile
            for (int i = 0; i < n; i++)
            {
                Vector2 a = pr[i], b = pr[(i + 1) % n], e = b - a;
                if (e.sqrMagnitude < 1e-6f) continue;
                var nrm = Dir(e.y, -e.x, 0f).normalized;
                bool glass = cabin && Mathf.Abs(nrm.y) < 0.92f && nrm.y > -0.5f;   // sloped/vertical cabin edges = windows; the roof stays paint
                var m = glass ? cap : strip;
                Vector3 p0 = W(a.x, a.y, z0), p1 = W(b.x, b.y, z0), p2 = W(b.x, b.y, z1), p3 = W(a.x, a.y, z1);
                QuadOut(m, p0, p1, p2, p3, nrm);
            }
        }

        /// A planar quad (4 shared vertices) wound so its front face points along `n`.
        static void QuadOut(MeshData m, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n)
        {
            int i0 = m.Add(a, n, new Vector2(a.x + a.z, a.y) * 0.5f), i1 = m.Add(b, n, new Vector2(b.x + b.z, b.y) * 0.5f);
            int i2 = m.Add(c, n, new Vector2(c.x + c.z, c.y) * 0.5f), i3 = m.Add(d, n, new Vector2(d.x + d.z, d.y) * 0.5f);
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), n) >= 0f) m.Quad(i0, i1, i2, i3); else m.Quad(i0, i3, i2, i1);
        }

        /// One triangle with its winding set so the front face points along `n` (flat shaded).
        static void TriOut(MeshData m, Vector3 a, Vector3 b, Vector3 c, Vector3 n)
        {
            int i0 = m.Add(a, n, new Vector2(a.x + a.z, a.y) * 0.5f), i1 = m.Add(b, n, new Vector2(b.x + b.z, b.y) * 0.5f), i2 = m.Add(c, n, new Vector2(c.x + c.z, c.y) * 0.5f);
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), n) >= 0f) m.Tri(i0, i1, i2); else m.Tri(i0, i2, i1);
        }

        static void Kiosk(CityCtx c, ChunkSet P, Vector2 p, Vector2 front)
        {
            var side = new Vector2(-front.y, front.x);
            var box = CCW(new List<Vector2> { p - side * 1.2f - front * 0.8f, p + side * 1.2f - front * 0.8f, p + side * 1.2f + front * 0.8f, p - side * 1.2f + front * 0.8f });
            var pm = P.Get(p, (int)CM.Plaster);
            for (int i = 0; i < 4; i++) pm.Wall(box[i], box[(i + 1) % 4], Slab, Slab + 2.6f, 2f, null, 0f, 2f, 2f);
            pm.Flat(box, Slab + 2.6f, 4f);
            // counter window and awning on the street side (the side facing 'front' points away from the block centre)
            Vector2 w0 = p - side * 1.0f - front * 0.82f, w1 = p + side * 1.0f - front * 0.82f;
            P.Get(p, (int)CM.ShopA).Wall(w1, w0, Slab + 0.9f, Slab + 2.1f, 2f, null, 0f, 2f, 1.2f);
            var rm = P.Get(p, (int)CM.Roof);
            Face(rm, P3(p - side * 1.3f - front * 0.8f, Slab + 2.5f), P3(p + side * 1.3f - front * 0.8f, Slab + 2.5f), P3(p + side * 1.3f - front * 1.7f, Slab + 2.1f), P3(p - side * 1.3f - front * 1.7f, Slab + 2.1f), new Vector3(-front.x, 2f, -front.y).normalized, 2f);
            c.lights.Add((P3(p - front * 1.4f, Slab + 2f), 1.2f, 4f));
            c.labels.Add((P3(p - front * 0.83f, Slab + 2.35f), Mathf.Atan2(front.x, front.y) * Mathf.Rad2Deg, "SNACKS", 0.18f));
        }
    }
}

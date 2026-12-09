using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello.EditorTools.City
{
    public enum SpawnSpot { AlleyMouth, Doorway, Corner } // same order as DontSayHello.SpawnKind

    /// Plain copy of the build settings of a CityImportProfile.
    public class CityBuildParams
    {
        public BlockStyle style = BlockStyle.DenseBlocks;
        public float sidewalkWidth = 2.5f, buildingDepth = 12f, buildingWidth = 18f, storeyHeight = 3.2f;
        public int floorsMin = 3, floorsMax = 6, doorwaysPerBlock = 1, seed = 1;
        public float alleyChance = 0.45f, alleyWidth = 3.2f, cornerPointChance = 0.3f, lampSpacing = 28f, minStreetWidth = 8f, streetWidth = 0f;
        public float wallHeight = 7f, wallThickness = 2.4f, towerHeight = 10f;
        public int machinesMin = 1, machinesMax = 2;
        public float noMachineChance = 0f, machineSpacing = 400f;
        public Vector2 avoidPoint = new Vector2(-1e6f, -1e6f); // world; no machine within 80 m (the player's start)
        public Vector2 encounterPixel = new Vector2(-1, -1);   // manual first-encounter spot (image pixels), -1 = automatic
        public float encounterRouteMin = 0.3f, encounterRouteMax = 0.45f;
        // modern Vienna
        public bool vienna = true;
        public float shopChance = 0.6f, highRiseChance = 0.05f, highRiseClustering = 0.7f, gemeindebauChance = 0.1f;
        public int highRiseFloorsMin = 10, highRiseFloorsMax = 25;
        public float viaductHeight = 7f, viaductWidth = 10f, archSpacing = 9f, openArchChance = 0.35f;
        public float riverDepth = 0.6f, rampSpacing = 140f;
        public float carDensity = 0.18f, columnChance = 0.25f;
        public float vegetationDensity = 1f;
        public int maxStreetSigns = 120, kiosks = 4;
    }

    /// Turns analysed city data into chunked mesh data plus lamp / stalker spawn / facade lists.
    /// No Unity objects are created here (CityBuilder does that), so it can run outside the editor too.
    public static partial class CityMesher
    {
        public const float Cell = 2.5f;        // ground grid (vertex lighting needs small quads)
        public const float Slab = 0.15f;       // sidewalk height
        const float WaterY = -1.0f, BankBottom = -1.9f, ParapetH = 0.9f, ParapetT = 0.35f;

        public static CityCtx Generate(CityData d, CityBuildParams prm)
        {
            var c = new CityCtx { d = d, prof = prm, mpp = d.mpp, rng = new System.Random(prm.seed) };
            c.inset = Mathf.Max(0f, (prm.minStreetWidth - d.roadWidthPx * d.mpp) * 0.5f);
            // street width setting: negative inset = blocks grow into the road (per edge, limited by the real gap, see PrepareBlocks)
            if (prm.streetWidth > 0f) c.inset = (Mathf.Max(4.5f, prm.streetWidth - 2f * prm.sidewalkWidth) - d.roadWidthPx * d.mpp) * 0.5f;
            c.size = new Vector2(d.crop.width, d.crop.height) * d.mpp;
            // the playable area: inside the town wall (convex outline of the wall); without a wall, the built area
            var wallPts = new List<Vector2>();
            foreach (var we in d.walls.edges) foreach (var q in we.pts) wallPts.Add(c.W(q));
            if (wallPts.Count >= 3) { c.boundary = Poly.ConvexHull(wallPts); if (Poly.SignedArea(c.boundary) < 0f) c.boundary.Reverse(); }
            PrepareBlocks(c);
            if (c.boundary == null || c.boundary.Count < 3)
            {
                var pts = new List<Vector2>(); foreach (var g in c.blocks) pts.AddRange(g.p0);
                if (pts.Count >= 3) { var h = Poly.ConvexHull(pts); if (Poly.SignedArea(h) < 0f) h.Reverse(); c.boundary = Poly.InsetConvex(h, -0f); c.boundaryIsBuiltArea = true; }
            }
            AssignBlockKinds(c);
            foreach (var br in d.bridges) c.bridgeSegs.Add((c.W(br.a), c.W(br.b)));
            foreach (var bs in c.bridgeSegs)
            {
                var bd = (bs.b - bs.a).normalized;
                for (float t = 0f; t <= 12f; t += 3f) { c.keepClear.Add((bs.a - bd * t, 7f)); c.keepClear.Add((bs.b + bd * t, 7f)); }
            }
            if (prm.vienna) BuildRiverGround(c, c.size); else BuildGround(c, c.size);
            foreach (var b in c.blocks) BuildBlockGeo(c, b);
            foreach (var h in d.houses)
            {
                var w = ToWorld(c, h);
                if (w != null && InCrop(c, w[0], c.size) && InTown(c, w[0], 0f)) ExtrudeShape(c, w, c.rng.Next(1, 3) * prm.storeyHeight, true);
            }
            if (prm.vienna) BuildViaduct(c); else BuildWalls(c);
            Backstop(c, c.size);
            BuildLamps(c, c.size);
            if (prm.vienna) StreetFurniture(c);
            PlaceMachines(c);
            PlacePacks(c);
            PlaceFirstEncounter(c);
            c.normalReport = CheckNormals(c);
            return c;
        }

        /// Safety floor 25 cm under the whole city (20 m grid, own vertices per chunk): no gap in the ground can ever be
        /// see-through or fall-through. Far enough below the real ground not to fight with it.
        public static void Backstop(CityCtx c, Vector2 size)
        {
            const float S = 20f, Y = -0.25f;
            int nx = Mathf.CeilToInt(size.x / S), nz = Mathf.CeilToInt(size.y / S);
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    Vector2 a = new Vector2(i, j) * S, b = a + Vector2.one * S;
                    // not near the river: its banks and quays go below this level
                    bool wet = false;
                    for (int sj = -2; sj <= 6 && !wet; sj++)
                        for (int si = -2; si <= 6 && !wet; si++)
                            if (c.d.At(c.Px(a + new Vector2(si, sj) * (S / 4f))) == CityClass.Water) wet = true;
                    if (wet) continue;
                    var m = c.M((a + b) * 0.5f, CM.Asphalt);
                    long K(int x, int z) => (1L << 60) | ((long)x << 32) | (uint)z;
                    int v0 = m.Shared(K(i, j), new Vector3(a.x, Y, a.y), Vector3.up, a / 10f);
                    int v1 = m.Shared(K(i + 1, j), new Vector3(b.x, Y, a.y), Vector3.up, new Vector2(b.x, a.y) / 10f);
                    int v2 = m.Shared(K(i + 1, j + 1), new Vector3(b.x, Y, b.y), Vector3.up, b / 10f);
                    int v3 = m.Shared(K(i, j + 1), new Vector3(a.x, Y, b.y), Vector3.up, new Vector2(a.x, b.y) / 10f);
                    m.Quad(v0, v3, v2, v1);
                }
        }

        /// Generator self-check: counts inward-facing triangles per material over all chunks. Empty string = all good.
        public static string CheckNormals(CityCtx c)
        {
            var bad = new int[(int)CM.Count + 8];
            var tot = new int[bad.Length];
            foreach (var set in new[] { c.chunks, c.props })
                foreach (var kv in set.chunks)
                {
                    int m = kv.Key.Item3; if (m < 0 || m >= bad.Length) continue;
                    bad[m] += kv.Value.CountInward(); tot[m] += kv.Value.t.Count / 3;
                }
            var sb = new System.Text.StringBuilder();
            for (int m = 0; m < bad.Length; m++)
                if (bad[m] > 0) sb.Append($"{(m < (int)CM.Count ? ((CM)m).ToString() : "mat" + m)}: {bad[m]}/{tot[m]} ");
            return sb.ToString().Trim();
        }

        /// Crumpled cigarette packs: ~7 in a small town (scaled by area, about one per 130 m of street), on sidewalks by the facades and on park paths,
        /// spaced out, never on the carriageway, never near the start, never in front of a door or gate.
        public static void PlacePacks(CityCtx c)
        {
            var rng = new System.Random(c.prof.seed * 53 + 17);
            // ~7 in a small town, scaling with the area (the road graph double-counts, so go by size)
            int want = Mathf.Clamp(Mathf.RoundToInt(c.size.x * c.size.y / 68000f), 4, 48);
            var cands = new List<Vector2>();
            foreach (var f in c.fronts)
            {
                float len = (f.b - f.a).magnitude; if (len < 4f) continue;
                var d = (f.b - f.a) / len;
                for (float t = 1.5f; t < len - 1.5f; t += 9f) cands.Add(f.a + d * (t + (float)rng.NextDouble() * 3f) + f.outward * (0.5f + (float)rng.NextDouble() * 1.0f));
            }
            foreach (var pp in c.parkPaths)
                for (float t = 0.2f; t < 0.9f; t += 0.35f) { var q = Vector2.Lerp(pp.a, pp.b, t); var n = (pp.b - pp.a).normalized; cands.Add(q + new Vector2(-n.y, n.x) * (rng.NextDouble() < 0.5 ? 0.7f : -0.7f)); }
            for (int i = cands.Count - 1; i > 0; i--) { int k = rng.Next(i + 1); var tmp = cands[i]; cands[i] = cands[k]; cands[k] = tmp; }
            float spacing = Mathf.Max(45f, Mathf.Sqrt(c.size.x * c.size.y / Mathf.Max(1, want)) * 0.55f);
            foreach (var q in cands)
            {
                if (c.packs.Count >= want) break;
                if ((q - c.prof.avoidPoint).magnitude < 60f || !InTown(c, q, 4f) || !c.Clear(q, 0.4f)) continue;
                var cls = c.d.At(c.Px(q));
                if (cls == CityClass.Water || cls == CityClass.Wall || InsideBuildingLine(c, q)) continue;
                bool near = false; foreach (var p in c.packs) if ((p.pos - q).magnitude < spacing) { near = true; break; }
                if (near) continue;
                c.packs.Add((q, (float)rng.NextDouble() * 360f, rng.NextDouble() < 0.4 ? 2 : 1));
            }
        }

        /// Cigarette machines: exceptionally rare. On a street facade near a corner and a lamp, far apart, not near the start.
        public static void PlaceMachines(CityCtx c)
        {
            var prm = c.prof;
            var rng = new System.Random(prm.seed * 31 + 7);
            if (rng.NextDouble() < prm.noMachineChance) return;
            int want = rng.Next(Mathf.Min(prm.machinesMin, prm.machinesMax), Mathf.Max(prm.machinesMin, prm.machinesMax) + 1);
            if (want <= 0) return;
            var cands = new List<(Vector2 p, Vector2 o, float lamp)>();
            foreach (var f in c.fronts)
            {
                var e = f.b - f.a; float len = e.magnitude;
                if (len < 5f) continue;
                var d = e / len;
                foreach (var p in new[] { f.a + d * 1.4f, f.b - d * 1.4f })
                {
                    if ((p - prm.avoidPoint).magnitude < 80f) continue;
                    float best = float.MaxValue;
                    foreach (var l in c.lamps) best = Mathf.Min(best, (new Vector2(l.pos.x, l.pos.z) - p).magnitude);
                    cands.Add((p, f.outward, best));
                }
            }
            for (int i = cands.Count - 1; i > 0; i--) { int k = rng.Next(i + 1); var tmp = cands[i]; cands[i] = cands[k]; cands[k] = tmp; }
            foreach (float lampLimit in new[] { 14f, 1e9f })
                foreach (var cnd in cands)
                {
                    if (c.machines.Count >= want) return;
                    if (cnd.lamp > lampLimit) continue;
                    bool ok = true;
                    foreach (var m in c.machines) if ((m.pos - cnd.p).magnitude < prm.machineSpacing) { ok = false; break; }
                    if (ok && c.Clear(cnd.p, 1f)) c.machines.Add((cnd.p, cnd.o));
                }
        }

        public enum CM { Asphalt, Ground, Sidewalk, Curb, FacadeA, FacadeB, Plaster, Roof, Stone, Water, Door, Fence, Wood, Bark, Metal, Brick, Concrete, Graffiti, ShopA, ShopB, Tower, Slab, CarA, CarB, Poster, Dark, Shrub, Grass, Count }

        public class BlockGeo
        {
            public Block src;
            public List<Vector2> p0, p1;     // curb line, building line (world, convex CCW)
            public Rect bounds;
            public bool regular;
            public int kind;                 // 0 Gründerzeit ring, 1 high-rise, 2 Gemeindebau slabs
        }

        public class CityCtx
        {
            public CityData d;
            public CityBuildParams prof;
            public float mpp, inset;
            public System.Random rng;
            public ChunkSet chunks = new ChunkSet(64f);
            public List<BlockGeo> blocks = new List<BlockGeo>();
            public Dictionary<(int, int), List<int>> blockHash = new Dictionary<(int, int), List<int>>();
            public List<(Vector2 a, Vector2 b)> bridgeSegs = new List<(Vector2, Vector2)>();
            /// Spots street furniture must leave free: park gates, bridge approaches, doorways.
            public readonly List<(Vector2 p, float r)> keepClear = new List<(Vector2, float)>();
            public bool Clear(Vector2 p, float r) { foreach (var k in keepClear) if ((k.p - p).sqrMagnitude < (k.r + r) * (k.r + r)) return false; return true; }
            public readonly List<(SpawnSpot kind, Vector2 pos, Vector2 forward, float depth)> spawns = new List<(SpawnSpot, Vector2, Vector2, float)>();
            public readonly List<(Vector3 pos, float yaw)> lamps = new List<(Vector3, float)>();
            public readonly List<(Vector2 pos, Vector2 outward)> machines = new List<(Vector2, Vector2)>();
            /// Crumpled cigarette packs on the ground (1-2 cigarettes each).
            public int alleyCount;
            public readonly List<(Vector2 pos, float yaw, int count)> packs = new List<(Vector2, float, int)>();
            public string normalReport = "";
            public List<Vector2> boundary;          // playable area (CCW, world); null = everything
            public bool boundaryIsBuiltArea;
            public readonly List<(Vector2 a, Vector2 b)> wallSegs = new List<(Vector2, Vector2)>();       // the viaduct's pieces (barriers follow them)
            public readonly List<(Vector2 a, Vector2 b)> riverBarriers = new List<(Vector2, Vector2)>();   // invisible walls on the river edge
            public readonly List<(Vector2 a, Vector2 b)> parkPaths = new List<(Vector2, Vector2)>();
            public ChunkSet props = new ChunkSet(64f);   // small street furniture (hidden on low quality)
            public readonly List<(Vector3 pos, float yaw, string text, float lineHeight)> labels = new List<(Vector3, float, string, float)>();
            /// Street name per road edge (index into d.roads.edges); filled by StreetFurniture.
            public Dictionary<int, string> streetNames;
            public readonly List<(Vector3 pos, float yaw, string text)> signs = new List<(Vector3, float, string)>();
            public readonly List<(Vector3 pos, float intensity, float range)> lights = new List<(Vector3, float, float)>();
            public Vector2 size;
            public List<(Vector2 a, Vector2 b, Vector2 outward, BlockGeo blk)> fronts = new List<(Vector2, Vector2, Vector2, BlockGeo)>();
            public int buildings;
            // the scripted first encounter (on the route start -> office)
            public bool hasEncounter;
            public Vector2 encounterPos, encounterFacing;
            public float encounterRouteFraction;
            public string encounterNote = "";
            public List<Vector2> route = new List<Vector2>();

            public Vector2 W(Vector2 px) => (px - new Vector2(d.crop.xMin, d.crop.yMin)) * mpp;
            public Vector2 Px(Vector2 w) => w / mpp + new Vector2(d.crop.xMin, d.crop.yMin);
            public MeshData M(Vector2 at, CM m) => chunks.Get(at, (int)m);

            public IEnumerable<BlockGeo> BlocksNear(Vector2 w)
            {
                if (blockHash.TryGetValue((Mathf.FloorToInt(w.x / 40f), Mathf.FloorToInt(w.y / 40f)), out var l))
                    foreach (int i in l) yield return blocks[i];
            }
        }

        public static bool InCrop(CityCtx c, Vector2 w, Vector2 size) => w.x > 1f && w.y > 1f && w.x < size.x - 1f && w.y < size.y - 1f;

        public static List<Vector2> ToWorld(CityCtx c, List<Vector2> px)
        {
            var w = new List<Vector2>(px.Count);
            foreach (var p in px) w.Add(c.W(p));
            if (w.Count < 3) return null;
            if (Poly.SignedArea(w) < 0) w.Reverse();
            return w;
        }

        // ------------------------------------------------------------------ blocks

        public static void PrepareBlocks(CityCtx c)
        {
            var prof = c.prof;
            var all = new List<Block>(c.d.blocks);
            foreach (var mo in c.d.monuments) { var pb = PocketParkOutline(c, mo); if (pb != null) all.Add(pb); }
            // open squares drawn in the road colour (donjon's market square) would be a giant empty road: make them parks
            foreach (var pb in PlazaParks(c, all))
            {
                // the square's park replaces the small park around its well
                all.RemoveAll(b => b.id == -1 && Poly.InConvex(pb.hull, Poly.Centroid(b.hull)));
                all.Add(pb);
            }
            foreach (var b in all)
            {
                var hull = ToWorld(c, b.hull);
                if (hull == null) continue;
                if (c.boundary != null && !InTown(c, Poly.Centroid(hull), 0f)) continue;   // nothing is built outside the town wall
                var g = new BlockGeo { src = b, regular = !b.Irregular };
                if (g.regular)
                {
                    var clean = Poly.CleanConvex(hull, 4f, 8f);
                    g.p0 = c.inset > 0.01f ? Poly.InsetConvex(clean, c.inset) : c.inset < -0.01f ? GrowIntoRoad(c, clean, -c.inset) : clean;
                    if (g.p0.Count < 3) continue;
                    g.p1 = Poly.InsetConvex(g.p0, prof.sidewalkWidth);
                    if (g.p1.Count < 3) g.p1 = null;
                    g.p1 = g.p1 != null ? Poly.CleanConvex(g.p1, 4f, 8f) : null;
                }
                else g.p0 = hull;
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                foreach (var p in g.p0) { x0 = Mathf.Min(x0, p.x); y0 = Mathf.Min(y0, p.y); x1 = Mathf.Max(x1, p.x); y1 = Mathf.Max(y1, p.y); }
                g.bounds = Rect.MinMaxRect(x0, y0, x1, y1);
                int idx = c.blocks.Count;
                c.blocks.Add(g);
                for (int i = Mathf.FloorToInt(x0 / 40f); i <= Mathf.FloorToInt(x1 / 40f); i++)
                    for (int j = Mathf.FloorToInt(y0 / 40f); j <= Mathf.FloorToInt(y1 / 40f); j++)
                    {
                        if (!c.blockHash.TryGetValue((i, j), out var l)) c.blockHash[(i, j)] = l = new List<int>();
                        l.Add(idx);
                    }
            }
        }

        public static bool CoveredBySlab(CityCtx c, Vector2 a, Vector2 b, Vector2 cc, Vector2 d)
        {
            foreach (var g in c.BlocksNear(a))
                if (g.regular && Poly.InConvex(g.p0, a) && Poly.InConvex(g.p0, b) && Poly.InConvex(g.p0, cc) && Poly.InConvex(g.p0, d)) return true;
            return false;
        }

        /// The part of an axis-aligned ground cell that is NOT under a block slab, as convex pieces.
        /// null = the cell touches no slab (draw it whole). Used so no asphalt lies 15 cm under a sidewalk:
        /// with PS1 vertex snapping such stacked layers fight at a distance.
        public static List<List<Vector2>> CellOutsideSlabs(CityCtx c, Vector2 a, float size)
        {
            var cellRect = new Rect(a.x, a.y, size, size);
            List<List<Vector2>> pieces = null;
            var seen = new HashSet<BlockGeo>();
            foreach (var corner in new[] { a, a + new Vector2(size, 0), a + new Vector2(0, size), a + Vector2.one * size })
                foreach (var g in c.BlocksNear(corner))
                {
                    if (!g.regular || g.p0 == null || g.p0.Count < 3 || !seen.Add(g) || !g.bounds.Overlaps(cellRect)) continue;
                    var clip = new List<Vector2>(g.p0);
                    if (Poly.SignedArea(clip) < 0f) clip.Reverse();
                    if (pieces == null) pieces = new List<List<Vector2>> { new List<Vector2> { a, a + new Vector2(0, size), a + Vector2.one * size, a + new Vector2(size, 0) } };
                    var next = new List<List<Vector2>>();
                    foreach (var piece in pieces)
                    {
                        var inside = Poly.ClipConvex(piece, clip);
                        if (inside.Count < 3 || Mathf.Abs(Poly.SignedArea(inside)) < 1e-3f) { next.Add(piece); continue; }
                        // piece minus convex clip = for each clip edge: (outside this edge) and (inside all earlier edges)
                        var rem = piece;
                        for (int i = 0; i < clip.Count && rem.Count >= 3; i++)
                        {
                            Vector2 e0 = clip[i], d = clip[(i + 1) % clip.Count] - e0, nIn = new Vector2(-d.y, d.x);
                            var outPart = Poly.ClipHalfPlane(rem, e0, -nIn);
                            if (outPart.Count >= 3 && Mathf.Abs(Poly.SignedArea(outPart)) > 1e-3f) next.Add(outPart);
                            rem = Poly.ClipHalfPlane(rem, e0, nIn);
                        }
                    }
                    pieces = next;
                }
            return pieces;
        }

        /// Draws clipped ground pieces facing up with vertices shared with the ground grid (cell corners use the grid's
        /// key) and with the neighbouring cells (cut points keyed by position), so the clipping adds few vertices.
        public static void FlatPieces(MeshData m, List<List<Vector2>> pieces, float y)
        {
            foreach (var raw in pieces)
            {
                if (raw.Count < 3 || Mathf.Abs(Poly.SignedArea(raw)) < 0.02f) continue;   // slivers
                var pc = CCW(raw);
                var idx = new List<int>(pc.Count);
                foreach (var p in pc)
                {
                    float gi = p.x / Cell, gj = p.y / Cell;
                    int ri = Mathf.RoundToInt(gi), rj = Mathf.RoundToInt(gj);
                    long key = Mathf.Abs(gi - ri) < 1e-3f && Mathf.Abs(gj - rj) < 1e-3f
                        ? ((long)ri << 32) | (uint)rj
                        : (1L << 61) | ((long)(Mathf.RoundToInt(p.x * 200f) & 0x7FFFFFF) << 31) | (uint)(Mathf.RoundToInt(p.y * 200f) & 0x7FFFFFF);
                    int v = m.Shared(key, new Vector3(p.x, y, p.y), Vector3.up, p / 10f);
                    if (idx.Count == 0 || idx[idx.Count - 1] != v) idx.Add(v);
                }
                if (idx.Count > 1 && idx[0] == idx[idx.Count - 1]) idx.RemoveAt(idx.Count - 1);
                for (int i = 1; i < idx.Count - 1; i++)
                {
                    Vector3 a = m.v[idx[0]], b = m.v[idx[i + 1]], cc = m.v[idx[i]];
                    if (Vector3.Cross(b - a, cc - a).y > 1e-4f) m.Tri(idx[0], idx[i + 1], idx[i]);   // drop flipped/degenerate slivers from snapping
                }
            }
        }

        /// Inside the playable area (town wall), or within `margin` metres outside it.
        public static bool InTown(CityCtx c, Vector2 p, float margin) => c.boundary == null || c.boundary.Count < 3 || Poly.InConvex(c.boundary, p, margin);

        public static bool InsideBuildingLine(CityCtx c, Vector2 p)
        {
            foreach (var g in c.BlocksNear(p)) if (g.regular && g.p1 != null && Poly.InConvex(g.p1, p, -0.3f)) return true;
            return false;
        }

        public static bool OnSlab(CityCtx c, Vector2 p)
        {
            foreach (var g in c.BlocksNear(p)) if (g.regular && Poly.InConvex(g.p0, p)) return true;
            return false;
        }

        // ------------------------------------------------------------------ ground, river, bridges

        public static void BuildGround(CityCtx c, Vector2 size)
        {
            int nx = Mathf.CeilToInt(size.x / Cell), nz = Mathf.CeilToInt(size.y / Cell);
            // 0 = skip (under a block), 1 = asphalt, 2 = ground, 3 = water
            var kind = new byte[nx * nz];
            float bridgeHalf = 3.5f;
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    Vector2 a = new Vector2(i, j) * Cell, centre = a + Vector2.one * (Cell / 2f);
                    var px = c.Px(centre);
                    var cls = c.d.At(px);
                    byte k;
                    bool bridge = false;
                    if (cls == CityClass.Water)
                        foreach (var s in c.bridgeSegs) if (Poly.DistToSeg(centre, s.a, s.b) < bridgeHalf) { bridge = true; break; }
                    if (cls == CityClass.Water && !bridge) k = 3;
                    else if (CoveredBySlab(c, a, a + new Vector2(Cell, 0), a + new Vector2(Cell, Cell), a + new Vector2(0, Cell))) k = 0;
                    else if (bridge || cls == CityClass.Road || c.d.BlockAt(px) >= 0) k = 1;
                    else k = 2;
                    kind[j * nx + i] = k;
                }

            byte K(int i, int j) => i < 0 || j < 0 || i >= nx || j >= nz ? (byte)2 : kind[j * nx + i];
            void Q(CM mat, int i0, int j0, int i1, int j1, float y)
            {
                Vector2 a = new Vector2(i0, j0) * Cell, b = new Vector2(i1, j1) * Cell;
                var m = c.M((a + b) * 0.5f, mat);
                long Key(int x, int z) => ((long)x << 32) | (uint)z;
                int v0 = m.Shared(Key(i0, j0), new Vector3(a.x, y, a.y), Vector3.up, a / 10f);
                int v1 = m.Shared(Key(i1, j0), new Vector3(b.x, y, a.y), Vector3.up, new Vector2(b.x, a.y) / 10f);
                int v2 = m.Shared(Key(i1, j1), new Vector3(b.x, y, b.y), Vector3.up, b / 10f);
                int v3 = m.Shared(Key(i0, j1), new Vector3(a.x, y, b.y), Vector3.up, new Vector2(a.x, b.y) / 10f);
                m.Quad(v0, v3, v2, v1);
            }

            // countryside: merge 4x4 cells of plain ground into one quad
            var done = new bool[nx * nz];
            for (int j = 0; j + 4 <= nz; j += 4)
                for (int i = 0; i + 4 <= nx; i += 4)
                {
                    bool all = true;
                    for (int jj = j - 1; jj <= j + 4 && all; jj++)
                        for (int ii = i - 1; ii <= i + 4 && all; ii++) if (K(ii, jj) != 2) all = false;
                    if (!all) continue;
                    Q(CM.Ground, i, j, i + 4, j + 4, 0f);
                    for (int jj = j; jj < j + 4; jj++) for (int ii = i; ii < i + 4; ii++) done[jj * nx + ii] = true;
                }
            var rows = new[] { 0f };
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    if (done[j * nx + i]) continue;
                    byte k = kind[j * nx + i];
                    if (k == 1 || k == 2)
                    {
                        var mat = k == 1 ? CM.Asphalt : CM.Ground;
                        var cellA = new Vector2(i, j) * Cell;
                        var pieces = CellOutsideSlabs(c, cellA, Cell);
                        if (pieces == null) Q(mat, i, j, i + 1, j + 1, 0f);
                        else FlatPieces(c.M(cellA + Vector2.one * (Cell * 0.5f), mat), pieces, 0f);
                    }
                    else if (k == 3)
                    {
                        Q(CM.Water, i, j, i + 1, j + 1, WaterY);
                        // embankment + parapet on every land edge of this water cell
                        Vector2 o = new Vector2(i, j) * Cell;
                        Vector2 c00 = o, c10 = o + new Vector2(Cell, 0), c11 = o + new Vector2(Cell, Cell), c01 = o + new Vector2(0, Cell);
                        if (K(i, j - 1) != 3) Bank(c, c10, c00, new Vector2(0, -1));
                        if (K(i + 1, j) != 3) Bank(c, c11, c10, new Vector2(1, 0));
                        if (K(i, j + 1) != 3) Bank(c, c01, c11, new Vector2(0, 1));
                        if (K(i - 1, j) != 3) Bank(c, c00, c01, new Vector2(-1, 0));
                    }
                }
        }

        /// a->b runs along the water/land edge with the water on the left; 'land' points from the water into the land cell.
        public static void Bank(CityCtx c, Vector2 a, Vector2 b, Vector2 land)
        {
            var m = c.M((a + b) * 0.5f, CM.Stone);
            // water-facing face, from the river bottom up to the parapet top (faces right of b->a = towards the water)
            m.Wall(b, a, BankBottom, ParapetH, Cell, new[] { 0f }, 0f, 3f, 3f);
            // land side of the parapet and its top
            Vector2 la = a + land * ParapetT, lb = b + land * ParapetT;
            m.Wall(la, lb, 0f, ParapetH, Cell, null, 0f, 3f, 3f);
            m.Flat(CCW(new List<Vector2> { a, b, lb, la }), ParapetH, 3f);
        }

        public static List<Vector2> CCW(List<Vector2> p) { if (Poly.SignedArea(p) < 0) p.Reverse(); return p; }

        // ------------------------------------------------------------------ blocks: sidewalks, buildings, spawn points

        public static void BuildBlockGeo(CityCtx c, BlockGeo g)
        {
            var prof = c.prof;
            if (g.regular)
            {
                // sidewalk: a strip along every curb edge (split every 2.5 m for vertex lighting) reaching 1 m under the buildings
                float strip = prof.sidewalkWidth + 1f;
                var innerEdge = Poly.InsetConvex(g.p0, strip);
                if (innerEdge.Count >= 3)
                {
                    for (int i = 0; i < g.p0.Count; i++)
                    {
                        Vector2 a = g.p0[i], b = g.p0[(i + 1) % g.p0.Count];
                        Vector2 qa = ClosestOnPoly(innerEdge, a), qb = ClosestOnPoly(innerEdge, b);
                        var m = c.M((a + b) * 0.5f, CM.Sidewalk);
                        int cols = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude / Cell));
                        int bi = m.Vertices;
                        for (int k = 0; k <= cols; k++)
                        {
                            float t = k / (float)cols;
                            Vector2 o = Vector2.Lerp(a, b, t), q = Vector2.Lerp(qa, qb, t);
                            m.Add(new Vector3(o.x, Slab, o.y), Vector3.up, o / 10f);
                            m.Add(new Vector3(q.x, Slab, q.y), Vector3.up, q / 10f);
                        }
                        for (int k = 0; k < cols; k++) m.Quad(bi + 2 * k, bi + 2 * k + 1, bi + 2 * k + 3, bi + 2 * k + 2);
                    }
                    // the inside: courtyard (dense blocks), lawn (park) or open ground (as drawn)
                    bool dense = prof.style == BlockStyle.DenseBlocks && !g.src.Park && g.kind == 0;
                    var fill = dense ? Poly.InsetConvex(g.p0, prof.sidewalkWidth + prof.buildingDepth - 0.3f) : innerEdge;
                    if (fill.Count >= 3 && (!dense || CourtyardOf(c, g) != null))
                        c.M(Poly.Centroid(fill), g.src.Park || g.kind == 2 ? CM.Ground : CM.Sidewalk).Flat(fill, Slab, 10f);
                }
                else c.M(Poly.Centroid(g.p0), CM.Sidewalk).Flat(g.p0, Slab, 10f);
                for (int i = 0; i < g.p0.Count; i++)
                {
                    Vector2 a = g.p0[i], b = g.p0[(i + 1) % g.p0.Count];
                    c.M((a + b) * 0.5f, CM.Curb).Wall(a, b, -0.05f, Slab, Cell, null, 0f, 1f, 1f);
                }
            }

            if (!g.regular || prof.style == BlockStyle.AsDrawn)
            {
                foreach (var s in g.src.buildings)
                {
                    var w = ToWorld(c, s);
                    if (w == null) continue;
                    int floors = g.regular ? c.rng.Next(prof.floorsMin, prof.floorsMax + 1) : c.rng.Next(1, 4);
                    ExtrudeShape(c, w, floors * prof.storeyHeight, false);
                }
                if (g.regular && g.src.Park && g.p1 != null) ParkFurniture(c, g);
                return;
            }
            if (g.src.Park) { if (g.p1 != null) ParkFurniture(c, g); return; }
            if (g.p1 == null) return;
            if (g.kind == 1) { HighRiseBlock(c, g); return; }
            if (g.kind == 2) { GemeindebauBlock(c, g); return; }
            RingBuildings(c, g);
        }

        /// Inner courtyard outline of a dense block, or null if the block is too small (then it is built solid).
        public static List<Vector2> CourtyardOf(CityCtx c, BlockGeo g)
        {
            if (g.p1 == null || Poly.InRadius(g.p1) <= c.prof.buildingDepth + 5f) return null;
            var inner = Poly.InsetConvex(g.p1, c.prof.buildingDepth);
            return inner.Count >= 3 && Poly.SignedArea(inner) >= 30f ? inner : null;
        }

        public class Bldg { public Vector2 f0, f1, b0, b1; public float h; public bool gapAfter; public int edge; public bool door, shop, shopB; public CM facade; }

        public static void RingBuildings(CityCtx c, BlockGeo g)
        {
            var prof = c.prof;
            var p = g.p1;
            int n = p.Count;
            var cen = Poly.Centroid(p);
            var q = new Vector2[n];
            var inner = CourtyardOf(c, g);
            bool court = inner != null;
            for (int i = 0; i < n; i++) q[i] = court ? ClosestOnPoly(inner, p[i]) : cen;

            // split every street side into buildings
            var list = new List<Bldg>();
            var counts = new int[n];
            for (int i = 0; i < n; i++) counts[i] = Mathf.Max(1, Mathf.RoundToInt((p[(i + 1) % n] - p[i]).magnitude / prof.buildingWidth));
            // the courtyard is sealed (built over below the roofs); instead 0-2 dark dead-end alleys are cut into the
            // ring from the street, on different sides, as deep as the buildings (a back wall with a gate ends them)
            var alleys = new HashSet<(int edge, int at)>();
            if (court)
            {
                int want = c.rng.NextDouble() < prof.alleyChance ? (c.rng.NextDouble() < 0.45 ? 2 : 1) : 0;
                var edges = new List<int>(); for (int i = 0; i < n; i++) if (counts[i] >= 2) edges.Add(i);
                edges.Sort((x, y) => (p[(y + 1) % n] - p[y]).sqrMagnitude.CompareTo((p[(x + 1) % n] - p[x]).sqrMagnitude));
                for (int k = 0; k < edges.Count && alleys.Count < want; k++) alleys.Add((edges[k], c.rng.Next(1, counts[edges[k]])));
            }
            for (int i = 0; i < n; i++)
            {
                Vector2 pa = p[i], pb = p[(i + 1) % n], qa = q[i], qb = q[(i + 1) % n];
                for (int j = 0; j < counts[i]; j++)
                {
                    float t0 = j / (float)counts[i], t1 = (j + 1) / (float)counts[i];
                    var b = new Bldg { f0 = Vector2.Lerp(pa, pb, t0), f1 = Vector2.Lerp(pa, pb, t1), b0 = Vector2.Lerp(qa, qb, t0), b1 = Vector2.Lerp(qa, qb, t1), edge = i };
                    b.h = c.rng.Next(prof.floorsMin, prof.floorsMax + 1) * prof.storeyHeight;
                    b.shop = prof.vienna && c.rng.NextDouble() < prof.shopChance; b.shopB = c.rng.NextDouble() < 0.4;
                    if (alleys.Contains((i, j + 1))) { b.gapAfter = true; Shorten(b, prof.alleyWidth / 2f, false); }
                    if (alleys.Contains((i, j))) Shorten(b, prof.alleyWidth / 2f, true);
                    list.Add(b);
                }
            }
            // doorways (recessed, the stalker can stand in them)
            int doors = Mathf.Min(prof.doorwaysPerBlock, list.Count);
            for (int k = 0; k < doors * 3 && doors > 0; k++)
            {
                var b = list[c.rng.Next(list.Count)];
                if (b.door || (b.f1 - b.f0).magnitude < 7f) continue;
                b.door = true; b.shop = false; doors--;
            }

            for (int k = 0; k < list.Count; k++)
            {
                var b = list[k];
                var prev = list[(k + list.Count - 1) % list.Count];
                var next = list[(k + 1) % list.Count];
                float hl = prev.gapAfter ? 0f : prev.h, hr = b.gapAfter ? 0f : next.h;
                BuildingGeo(c, b, hl, hr, false, k % 2 == 0 ? CM.FacadeA : CM.FacadeB);   // no court walls: the court is sealed
                c.buildings++;
                c.fronts.Add((b.f0, b.f1, Outward(b.f0, b.f1), g));
                if (b.gapAfter)
                {
                    // alley mouth: between this building and the next, facing the street
                    Vector2 mouth = (b.f1 + next.f0) * 0.5f, outw = Outward(b.f0, b.f1);
                    c.M(mouth, CM.Sidewalk).Flat(CCW(new List<Vector2> { b.f1, next.f0, next.b0, b.b1 }), Slab, 10f);
                    Vector2 back = (b.b1 + next.b0) * 0.5f;
                    float depth = Mathf.Max(3f, (mouth - back).magnitude);
                    Spawn(c, SpawnSpot.AlleyMouth, mouth + outw * 0.3f, outw, depth);
                    AlleyEnd(c, b.b1, next.b0, -outw, depth);
                    c.alleyCount++;
                }
            }
            // seal the courtyard: one mass up to just under the lowest roof around it, its walls are the alleys' back walls
            if (court)
            {
                float hMin = float.MaxValue; foreach (var b in list) hMin = Mathf.Min(hMin, b.h);
                var mass = Poly.InsetConvex(inner, -0.05f);
                if (mass.Count >= 3)
                {
                    var mm = c.M(Poly.Centroid(mass), CM.Plaster);
                    for (int i = 0; i < mass.Count; i++) mm.Wall(mass[i], mass[(i + 1) % mass.Count], 0f, hMin - 0.4f, 4f, null, 0f, 4f, 4f);
                    c.M(Poly.Centroid(mass), CM.Roof).Flat(mass, hMin - 0.4f, 4f);
                }
            }
            // building corners
            for (int i = 0; i < n; i++)
            {
                Vector2 a = p[(i + n - 1) % n], v = p[i], bnext = p[(i + 1) % n];
                if (Vector2.Angle(v - a, bnext - v) < 35f || c.rng.NextDouble() > prof.cornerPointChance) continue;
                bool alongNext = c.rng.NextDouble() < 0.5;
                Vector2 dir = alongNext ? (bnext - v).normalized : (a - v).normalized;
                Vector2 outw = alongNext ? Outward(v, bnext) : Outward(a, v);
                Spawn(c, SpawnSpot.Corner, v + dir * 1.3f + outw * 0.9f, -dir, 3f);
            }
        }

        /// Dead end of an alley: a locked metal gate in the back wall, bins and clutter against it, a deep spawn spot.
        static void AlleyEnd(CityCtx c, Vector2 l, Vector2 r, Vector2 inward, float depth)
        {
            var mid = (l + r) * 0.5f; var along = (r - l).normalized; float w = (r - l).magnitude;
            var gm = c.props.Get(mid, (int)CM.Metal);
            var g0 = mid - along * Mathf.Min(1.1f, w * 0.35f) - inward * 0.06f; var g1 = mid + along * Mathf.Min(1.1f, w * 0.35f) - inward * 0.06f;
            for (float t = 0f; t <= 1.001f; t += 0.125f) { var q = Vector2.Lerp(g0, g1, t); Prism(gm, q, 0.025f, 4, Slab, Slab + 2.2f); }
            Beam(gm, new Vector3(g0.x, Slab + 2.2f, g0.y), new Vector3(g1.x, Slab + 2.2f, g1.y), 0.04f);
            Beam(gm, new Vector3(g0.x, Slab + 1.1f, g0.y), new Vector3(g1.x, Slab + 1.1f, g1.y), 0.03f);
            var rng = c.rng;
            var dm = c.props.Get(mid, (int)CM.Dark);
            for (int k = 0; k < 2; k++)   // wheelie bins
            {
                var bp = mid + along * (k == 0 ? -1f : 1f) * (w * 0.5f - 0.5f) - inward * 0.55f;
                var bx = new List<Vector2> { bp - along * 0.3f - inward * 0.35f, bp + along * 0.3f - inward * 0.35f, bp + along * 0.3f + inward * 0.35f, bp - along * 0.3f + inward * 0.35f };
                bx = CCW(bx);
                for (int i = 0; i < 4; i++) dm.Wall(bx[i], bx[(i + 1) % 4], Slab, Slab + 1.05f, 1f, null, 0f, 1f, 1f);
                dm.Flat(bx, Slab + 1.05f, 1f);
            }
            var cm2 = c.props.Get(mid, (int)CM.Wood);   // a broken crate
            var cp = mid + along * (rng.NextDouble() < 0.5 ? -0.4f : 0.4f) - inward * 1.6f;
            Prism(cm2, cp, 0.32f, 4, Slab, Slab + 0.45f);
            Spawn(c, SpawnSpot.AlleyMouth, mid - inward * 1.2f, inward * -1f, 0.5f);   // deep inside, facing the mouth
        }

        /// Closest point on the outline of a convex polygon (keeps the order of the outer ring's corners).
        public static Vector2 ClosestOnPoly(List<Vector2> poly, Vector2 p)
        {
            Vector2 best = poly[0]; float bd = float.MaxValue;
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Count], e = b - a;
                float t = e.sqrMagnitude < 1e-8f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, e) / e.sqrMagnitude);
                var x = a + e * t; float d = (x - p).sqrMagnitude;
                if (d < bd) { bd = d; best = x; }
            }
            return best;
        }

        /// Grows a CCW convex block outline into the road by up to `want` metres per edge, measuring the real gap in front of
        /// every edge so two blocks facing each other each take less than half of it (the carriageway stays >= 4.5 m wide).
        static List<Vector2> GrowIntoRoad(CityCtx c, List<Vector2> poly, float want)
        {
            int n = poly.Count;
            float minCarriage = Mathf.Max(4.5f, c.prof.streetWidth - 2f * c.prof.sidewalkWidth);
            var off = new float[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % n], o = Outward(a, b);
                float gap = float.MaxValue;
                foreach (float t in new[] { 0.2f, 0.5f, 0.8f })
                {
                    var p = Vector2.Lerp(a, b, t) + o * 0.3f; float s = 0f;
                    while (s < 40f && c.d.At(c.Px(p + o * s)) == CityClass.Road) s += 0.5f;
                    gap = Mathf.Min(gap, s + 0.3f);
                }
                off[i] = Mathf.Clamp((gap - minCarriage) * 0.5f, 0f, want);
            }
            // vertex i = intersection of the offset lines of edges i-1 and i
            var res = new List<Vector2>(n);
            float maxOff = 0f; foreach (var f in off) maxOff = Mathf.Max(maxOff, f);
            for (int i = 0; i < n; i++)
            {
                int ip = (i + n - 1) % n;
                Vector2 pa = poly[ip], pb = poly[i], qa = poly[i], qb = poly[(i + 1) % n];
                Vector2 o1 = Outward(pa, pb) * off[ip], o2 = Outward(qa, qb) * off[i];
                Vector2 v = poly[i] + (o1 + o2) * 0.5f;
                if (Poly.LineIntersect(pa + o1, pb + o1, qa + o2, qb + o2, out var x)) v = x;
                if ((v - poly[i]).magnitude > 3f * maxOff + 0.01f) v = poly[i] + (v - poly[i]).normalized * 3f * maxOff;   // miter limit
                res.Add(v);
            }
            var hull = Poly.ConvexHull(res);
            if (hull.Count < 3) return poly;
            if (Poly.SignedArea(hull) < 0f) hull.Reverse();
            return Poly.CleanConvex(hull, 2f, 4f);
        }

        public static Vector2 Outward(Vector2 a, Vector2 b) { var d = (b - a).normalized; return new Vector2(d.y, -d.x); }

        public static void Shorten(Bldg b, float by, bool atStart)
        {
            var d = (b.f1 - b.f0).normalized;
            if (atStart) { b.f0 += d * by; b.b0 += (b.b1 - b.b0).normalized * by; }
            else { b.f1 -= d * by; b.b1 -= (b.b1 - b.b0).normalized * by; }
        }

        /// Window tiles fitted to the wall: a whole number of tiles from corner to corner (stretched a little), so no window
        /// is ever cut by a corner, a bend or the neighbouring wall. odd = force an odd count (a door in the middle tile).
        public static float FitTile(float len, float tile, bool odd = false)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(len / tile));
            if (odd && n % 2 == 0) n = (n - 1 >= 1 && Mathf.Abs(len / (n - 1) - tile) < Mathf.Abs(len / (n + 1) - tile)) ? n - 1 : n + 1;
            return len / n;
        }

        public static void FitWall(MeshData m, Vector2 a, Vector2 b, float y0, float y1, float colW, IList<float> rows, float tile, float vScale)
            => m.Wall(a, b, y0, y1, colW, rows, 0f, FitTile((b - a).magnitude, tile), vScale);

        public static void BuildingGeo(CityCtx c, Bldg b, float hLeft, float hRight, bool court, CM facade)
        {
            var prof = c.prof;
            float st = prof.storeyHeight;
            var rows = new[] { st, st * 2f };
            Vector2 mid = (b.f0 + b.f1) * 0.5f;
            b.facade = facade;
            var fm = c.M(mid, facade);
            var pm = c.M(mid, CM.Plaster);
            float len = (b.f1 - b.f0).magnitude;
            var d = (b.f1 - b.f0) / Mathf.Max(len, 1e-4f);
            float tw = FitTile(len, 3f, b.door);   // whole windows corner to corner; the door sits in the middle tile

            if (b.door)
            {
                float dw = prof.vienna ? 2.0f : 1.6f, dh = prof.vienna ? Mathf.Min(3.1f, st - 0.3f) : 2.5f, rec = prof.vienna ? 1.1f : 0.9f;
                float s0 = len / 2f - dw / 2f, s1 = len / 2f + dw / 2f;
                Vector2 pa = b.f0 + d * s0, pb = b.f0 + d * s1, nIn = new Vector2(-d.y, d.x);
                Vector2 pa2 = pa + nIn * rec, pb2 = pb + nIn * rec;
                fm.Wall(b.f0, pa, 0f, b.h, 3f, rows, 0f, tw, st);
                fm.Wall(pa, pb, dh, b.h, 3f, rows, s0, tw, st);
                fm.Wall(pb, b.f1, 0f, b.h, 3f, rows, s1, tw, st);
                pm.Wall(pa, pa2, 0f, dh, 1f, null, 0f, 1f, 1f);
                pm.Wall(pb2, pb, 0f, dh, 1f, null, 0f, 1f, 1f);
                c.M(mid, CM.Door).Wall(pa2, pb2, 0f, dh, 2f, null, 0f, dw, dh);
                pm.Flat(new List<Vector2> { pa, pb, pb2, pa2 }, dh, 1f, false);
                Spawn(c, SpawnSpot.Doorway, (pa + pb) * 0.5f + nIn * 0.05f, -nIn, 0.6f);
                c.keepClear.Add(((pa + pb) * 0.5f - nIn * 1.5f, 1.8f));
            }
            else if (b.shop)
            {
                c.M(mid, b.shopB ? CM.ShopB : CM.ShopA).Wall(b.f0, b.f1, 0f, st, 4f, null, 0f, FitTile(len, 4f), st);
                fm.Wall(b.f0, b.f1, st, b.h, 3f, rows, 0f, tw, st);
            }
            else fm.Wall(b.f0, b.f1, 0f, b.h, 3f, rows, 0f, tw, st);

            // sides: only the part above the neighbour (or full height at an alley)
            if (b.h > hRight + 0.05f) pm.Wall(b.f1, b.b1, hRight, b.h, hRight < 0.01f ? 3f : 8f, hRight < 0.01f ? rows : null, 0f, FitTile((b.b1 - b.f1).magnitude, 4f), 4f);
            if (b.h > hLeft + 0.05f) pm.Wall(b.b0, b.f0, hLeft, b.h, hLeft < 0.01f ? 3f : 8f, hLeft < 0.01f ? rows : null, 0f, FitTile((b.f0 - b.b0).magnitude, 4f), 4f);
            if (court && (b.b1 - b.b0).sqrMagnitude > 0.01f) pm.Wall(b.b1, b.b0, 0f, b.h, 4f, rows, 0f, FitTile((b.b1 - b.b0).magnitude, 4f), 4f);

            var foot = new List<Vector2> { b.f0, b.f1 };
            if ((b.b1 - b.f1).sqrMagnitude > 1e-4f) foot.Add(b.b1);
            if ((b.b0 - b.b1).sqrMagnitude > 1e-4f && (b.b0 - b.f0).sqrMagnitude > 1e-4f) foot.Add(b.b0);
            if (foot.Count >= 3)
            {
                if (prof.vienna) GruenderzeitTop(c, b, foot, st);
                else c.M(mid, CM.Roof).Flat(CCW(foot), b.h, 4f);
            }
        }

        /// Extrudes a drawn building shape (any simple polygon).
        public static void ExtrudeShape(CityCtx c, List<Vector2> w, float h, bool countryside)
        {
            if (Mathf.Abs(Poly.SignedArea(w)) < 4f) return;
            var mid = Poly.Centroid(w);
            var mat = countryside ? CM.Plaster : (c.rng.NextDouble() < 0.5 ? CM.FacadeA : CM.FacadeB);
            var m = c.M(mid, mat);
            float st = c.prof.storeyHeight, u = 0f;
            var rows = new[] { st, st * 2f };
            for (int i = 0; i < w.Count; i++)
            {
                Vector2 a = w[i], b = w[(i + 1) % w.Count];
                FitWall(m, a, b, 0f, h, 3f, rows, countryside ? 4f : 3f, countryside ? 4f : st);
                if (!countryside && (b - a).magnitude > 6f) c.fronts.Add((a, b, Outward(a, b), null));
                u += (b - a).magnitude;
            }
            c.M(mid, CM.Roof).FlatConcave(w, h, 4f);
            c.buildings++;
        }

        public static void Prism(MeshData m, Vector2 centre, float r, int sides, float y0, float y1)
        {
            var ring = new List<Vector2>();
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                ring.Add(centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
            }
            float u = 0f;
            for (int i = 0; i < sides; i++)
            {
                Vector2 a = ring[i], b = ring[(i + 1) % sides];
                m.Wall(a, b, y0, y1, 3f, null, u, 3f, 3f);
                u += (b - a).magnitude;
            }
            m.Flat(ring, y1, 3f);
        }

        public static void Spawn(CityCtx c, SpawnSpot kind, Vector2 pos, Vector2 forward, float depth)
        {
            c.spawns.Add((kind, pos, forward.normalized, depth));
        }

        // ------------------------------------------------------------------ town wall

        public static void BuildWalls(CityCtx c)
        {
            var prof = c.prof;
            float T = prof.wallThickness;
            // gates: wherever a street crosses the wall line
            var gates = new List<Vector2>();
            foreach (var we in c.d.walls.edges)
                for (int i = 1; i < we.pts.Count; i++)
                {
                    Vector2 a = c.W(we.pts[i - 1]), b = c.W(we.pts[i]);
                    foreach (var re in c.d.roads.edges)
                        for (int k = 1; k < re.pts.Count; k++)
                        {
                            Vector2 ra = c.W(re.pts[k - 1]), rb = c.W(re.pts[k]);
                            if (!Poly.SegIntersect(a, b, ra, rb, out float t)) continue;
                            var x = Vector2.Lerp(a, b, t);
                            bool dup = false; foreach (var gg in gates) if ((gg - x).magnitude < 8f) { dup = true; break; }
                            if (!dup) gates.Add(x);
                        }
                }
            float gateHalf = Mathf.Max(3.5f, c.d.roadWidthPx * c.mpp * 0.5f + 1.5f);
            var rows = new List<float>();
            for (float y = 3f; y < prof.wallHeight; y += 3f) rows.Add(y);

            foreach (var we in c.d.walls.edges)
                for (int i = 1; i < we.pts.Count; i++)
                {
                    Vector2 a = c.W(we.pts[i - 1]), b = c.W(we.pts[i]);
                    float len = (b - a).magnitude; if (len < 0.1f) continue;
                    var d = (b - a) / len;
                    // cut out gate openings
                    var cuts = new List<(float, float)>();
                    foreach (var gp in gates)
                    {
                        float s = Vector2.Dot(gp - a, d);
                        if (s < -gateHalf || s > len + gateHalf || Poly.DistToSeg(gp, a, b) > T) continue;
                        cuts.Add((s - gateHalf, s + gateHalf));
                        var m = c.M(gp, CM.Stone);
                        Prism(m, a + d * (s - gateHalf - T * 0.6f), T * 0.9f, 8, 0f, prof.wallHeight + 1.5f);
                        Prism(m, a + d * (s + gateHalf + T * 0.6f), T * 0.9f, 8, 0f, prof.wallHeight + 1.5f);
                    }
                    cuts.Sort((x, y) => x.Item1.CompareTo(y.Item1));
                    float from = -T / 2f;
                    foreach (var cut in cuts) { WallPiece(c, a, d, from, cut.Item1, T, prof.wallHeight, rows); from = Mathf.Max(from, cut.Item2); }
                    WallPiece(c, a, d, from, len + T / 2f, T, prof.wallHeight, rows);
                }
            foreach (var t in c.d.towers)
            {
                var p = c.W(new Vector2(t.x, t.y));
                bool atGate = false; foreach (var gp in gates) if ((gp - p).magnitude < gateHalf + 2f) atGate = true;
                if (atGate) continue;
                Prism(c.M(p, CM.Stone), p, Mathf.Clamp(t.z * c.mpp, T * 1.3f, 6f), 10, 0f, prof.towerHeight);
            }
        }

        public static void WallPiece(CityCtx c, Vector2 origin, Vector2 d, float s0, float s1, float T, float h, List<float> rows)
        {
            if (s1 - s0 < 0.2f) return;
            Vector2 a = origin + d * s0, b = origin + d * s1, nR = new Vector2(d.y, -d.x) * (T / 2f);
            var m = c.M((a + b) * 0.5f, CM.Stone);
            m.Wall(a + nR, b + nR, 0f, h, 3f, rows, s0, 3f, 3f);
            m.Wall(b - nR, a - nR, 0f, h, 3f, rows, -s1, 3f, 3f);
            m.Wall(a - nR, a + nR, 0f, h, 3f, rows, 0f, 3f, 3f);
            m.Wall(b + nR, b - nR, 0f, h, 3f, rows, 0f, 3f, 3f);
            m.Flat(CCW(new List<Vector2> { a + nR, b + nR, b - nR, a - nR }), h, 3f);
        }

        // ------------------------------------------------------------------ lamps

        public static int BuildLamps(CityCtx c, Vector2 size)
        {
            var prof = c.prof;
            var deg = c.d.roads.Degrees();
            var placed = new Dictionary<(int, int), List<Vector2>>();
            float minGap = prof.lampSpacing * 0.6f;
            int count = 0;
            bool Free(Vector2 p)
            {
                int cx = Mathf.FloorToInt(p.x / minGap), cz = Mathf.FloorToInt(p.y / minGap);
                for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++)
                        if (placed.TryGetValue((cx + i, cz + j), out var l)) foreach (var q in l) if ((q - p).magnitude < minGap) return false;
                return true;
            }
            void Add(Vector2 p)
            {
                var k = (Mathf.FloorToInt(p.x / minGap), Mathf.FloorToInt(p.y / minGap));
                if (!placed.TryGetValue(k, out var l)) placed[k] = l = new List<Vector2>();
                l.Add(p);
            }
            float plazaWidth = c.d.roadWidthPx * 2.5f;
            var curbCache = new Dictionary<BlockGeo, List<Vector2>>();
            foreach (var e in c.d.roads.edges)
            {
                if (e.width > plazaWidth) continue;
                var pts = new List<Vector2>(); foreach (var p in e.pts) pts.Add(c.W(p));
                Vector2 na = c.W(c.d.roads.nodes[e.a]), nb = c.W(c.d.roads.nodes[e.b]);
                float half = (e.bridge || e.connector ? c.d.roadWidthPx : e.width) * c.mpp * 0.5f + c.inset + 0.6f;
                float next = prof.lampSpacing * 0.5f, walked = 0f;
                int side = c.rng.Next(2) * 2 - 1;
                for (int i = 1; i < pts.Count; i++)
                {
                    Vector2 a = pts[i - 1], b = pts[i];
                    float l = (b - a).magnitude; if (l < 1e-3f) continue;
                    var d = (b - a) / l; var n = new Vector2(-d.y, d.x);
                    while (next <= walked + l)
                    {
                        var cpt = a + d * (next - walked);
                        next += prof.lampSpacing;
                        side = -side;
                        if (deg[e.a] >= 3 && (cpt - na).magnitude < 7f || deg[e.b] >= 3 && (cpt - nb).magnitude < 7f) continue;
                        var p = cpt + n * side * half;
                        // posts stand on the sidewalk, 0.5 m inside the curb of the nearest block, never on the carriageway
                        if (!CurbPost(c, p, curbCache, out p, out var fwd)) continue;
                        if (!InTown(c, p, 0f)) continue;
                        if (!InCrop(c, p, size) || c.d.At(c.Px(p)) == CityClass.Water || c.d.At(c.Px(p)) == CityClass.Wall) continue;
                        if (InsideBuildingLine(c, p) || !Free(p) || !c.Clear(p, 0.6f)) continue;
                        Add(p);
                        float y = Slab;
                        c.lamps.Add((new Vector3(p.x, y, p.y), Mathf.Atan2(fwd.x, fwd.y) * Mathf.Rad2Deg));
                        count++;
                    }
                    walked += l;
                }
            }
            return count;
        }


        /// Moves a wanted lamp spot onto the nearest block's sidewalk, 0.5 m inside the curb, facing the street.
        /// False if no curb is within 8 m (open ground / plaza: no post in the middle of the road).
        static bool CurbPost(CityCtx c, Vector2 want, Dictionary<BlockGeo, List<Vector2>> cache, out Vector2 post, out Vector2 facing)
        {
            post = want; facing = Vector2.up;
            float best = 8f; bool found = false;
            foreach (var g in c.BlocksNear(want))
            {
                if (!g.regular || g.p0 == null || g.p0.Count < 3) continue;
                if (!cache.TryGetValue(g, out var ring)) cache[g] = ring = Poly.InsetConvex(g.p0, 0.5f);
                if (ring.Count < 3) continue;
                var q = ClosestOnPoly(ring, want);
                float dist = (q - want).magnitude;
                if (dist < best || Poly.InConvex(g.p0, want)) { best = dist; post = q; found = true; var curb = ClosestOnPoly(g.p0, q); facing = (curb - q).sqrMagnitude > 1e-6f ? (curb - q).normalized : (want - q).normalized; }
            }
            return found;
        }

        // ------------------------------------------------------------------ Beserlpark (pocket park)

        /// Finds squares inside the road class that are much wider than a street (distance to the nearest non-road pixel
        /// > 1.5 street widths), and returns a park block for each, leaving a ring street of ~6 m around it.
        /// Outline of an open square around `centre` (pixels): rays out to the surrounding blocks, 1.5 m short of them,
        /// convex, shrunk until it doesn't reach over buildings.
        public static List<Vector2> SquareOutline(CityData d, float mpp, Vector2 centre)
        {
            var cr = d.crop; int w = cr.width, h = cr.height;
            if (w <= 0 || h <= 0) return new List<Vector2>();
            var dist = RoadDistance(d);
            // opening: pixels further than r from any block are "square", streets (narrower than 2r) drop out
            float r = Mathf.Max(d.roadWidthPx * 0.8f, 5f / mpp), ring = 1.5f / mpp;
            int cx = Mathf.RoundToInt(centre.x) - cr.xMin, cy = Mathf.RoundToInt(centre.y) - cr.yMin;
            // seed: nearest core pixel to the centre (the well itself is not road)
            int seed = -1; float bd = (25f / mpp) * (25f / mpp);
            int R = Mathf.CeilToInt(25f / mpp);
            for (int y = Mathf.Max(0, cy - R); y <= Mathf.Min(h - 1, cy + R); y++)
                for (int x = Mathf.Max(0, cx - R); x <= Mathf.Min(w - 1, cx + R); x++)
                {
                    float dd = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                    if (dd < bd && dist[y * w + x] > r) { bd = dd; seed = y * w + x; }
                }
            if (seed < 0) return new List<Vector2>();
            var seen = new bool[w * h]; var st = new Stack<int>(); st.Push(seed); seen[seed] = true;
            var pts = new List<Vector2>();
            while (st.Count > 0)
            {
                int i = st.Pop(), x = i % w, y = i / w;
                bool edge = false;
                if (x > 0) { if (dist[i - 1] > r) { if (!seen[i - 1]) { seen[i - 1] = true; st.Push(i - 1); } } else edge = true; }
                if (x < w - 1) { if (dist[i + 1] > r) { if (!seen[i + 1]) { seen[i + 1] = true; st.Push(i + 1); } } else edge = true; }
                if (y > 0) { if (dist[i - w] > r) { if (!seen[i - w]) { seen[i - w] = true; st.Push(i - w); } } else edge = true; }
                if (y < h - 1) { if (dist[i + w] > r) { if (!seen[i + w]) { seen[i + w] = true; st.Push(i + w); } } else edge = true; }
                if (edge) pts.Add(new Vector2(x + cr.xMin, y + cr.yMin));
                if (pts.Count > 20000) break;
            }
            if (pts.Count < 3) return new List<Vector2>();
            // grow the core back out by r (minus the 1.5 m ring): the full square
            var core = Poly.ConvexHull(pts);
            var grown = new List<Vector2>();
            float g = Mathf.Max(0f, r - ring);
            foreach (var p in core) for (int k = 0; k < 16; k++) grown.Add(p + new Vector2(Mathf.Cos(k * Mathf.PI / 8f), Mathf.Sin(k * Mathf.PI / 8f)) * g);
            var hull = Poly.ConvexHull(grown);
            var mid = Poly.Centroid(hull);
            // a non-convex square: pull in only the edges that reach over a block
            for (int t = 0; t < 40 && hull.Count >= 3; t++)
            {
                bool any = false;
                var pull = new bool[hull.Count];
                for (int e = 0; e < hull.Count; e++)
                    for (int q = 0; q <= 6; q++)
                    {
                        var sp = Vector2.Lerp(hull[e], hull[(e + 1) % hull.Count], q / 6f);
                        sp += (mid - sp).normalized * (1f / mpp);   // 1 m tolerance
                        if (d.At(sp) != CityClass.Road) { pull[e] = pull[(e + 1) % hull.Count] = true; any = true; break; }
                    }
                if (!any) break;
                for (int e = 0; e < hull.Count; e++) if (pull[e]) hull[e] = mid + (hull[e] - mid) * 0.95f;
                hull = Poly.ConvexHull(hull);
            }
            return hull;
        }

        /// Chamfer distance (pixels) from every road pixel of the crop to the nearest non-road pixel.
        static float[] RoadDistance(CityData d)
        {
            if (_rdData == d && _rdDist != null) return _rdDist;
            var cr = d.crop; int w = cr.width, h = cr.height;
            var dist = new float[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) dist[y * w + x] = d.At(cr.xMin + x, cr.yMin + y) == CityClass.Road ? 1e6f : 0f;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int i = y * w + x; float v = dist[i];
                if (x > 0) v = Mathf.Min(v, dist[i - 1] + 1f);
                if (y > 0) { v = Mathf.Min(v, dist[i - w] + 1f); if (x > 0) v = Mathf.Min(v, dist[i - w - 1] + 1.414f); if (x < w - 1) v = Mathf.Min(v, dist[i - w + 1] + 1.414f); }
                dist[i] = v;
            }
            for (int y = h - 1; y >= 0; y--) for (int x = w - 1; x >= 0; x--)
            {
                int i = y * w + x; float v = dist[i];
                if (x < w - 1) v = Mathf.Min(v, dist[i + 1] + 1f);
                if (y < h - 1) { v = Mathf.Min(v, dist[i + w] + 1f); if (x < w - 1) v = Mathf.Min(v, dist[i + w + 1] + 1.414f); if (x > 0) v = Mathf.Min(v, dist[i + w - 1] + 1.414f); }
                dist[i] = v;
            }
            _rdData = d; _rdDist = dist;
            return dist;
        }
        static CityData _rdData; static float[] _rdDist;

        /// Is this town playable? Start and office on a real street inside the viaduct with houses around, a route between them.
        public static bool Validate(CityCtx c, out string why)
        {
            var d = c.d; why = "";
            if (d.start.x < 0 || d.destination.x < 0) { why = "no start / destination"; return false; }
            if (c.route == null || c.route.Count < 2) { why = "no route to the office"; return false; }
            float half = Mathf.Max(1f, c.prof != null ? c.prof.viaductWidth : 10f) * 0.5f;
            foreach (var (px, name) in new[] { (d.start, "start"), (d.destination, "office") })
            {
                var w = c.W(px);
                if (!InTown(c, w, 8f)) { why = name + " outside the town"; return false; }
                var cls = d.At(px);
                if (cls == CityClass.Water || cls == CityClass.Wall) { why = $"{name} on {cls}"; return false; }
                if (InsideBuildingLine(c, w)) { why = name + " inside a building"; return false; }
                foreach (var ws in c.wallSegs) if (Poly.DistToSeg(w, ws.a, ws.b) < half + 8f) { why = name + " next to the viaduct"; return false; }
                foreach (var bs in c.bridgeSegs) if (Poly.DistToSeg(w, bs.a, bs.b) < 12f) { why = name + " on a bridge"; return false; }
                int near = 0; foreach (var f in c.fronts) if (Poly.DistToSeg(w, f.a, f.b) < 30f) near++;
                if (near < 3) { why = name + " has no houses around"; return false; }
            }
            return true;
        }

        public static List<Block> PlazaParks(CityCtx c, List<Block> existing) => PlazaParks(c.d, c.mpp, existing);

        /// Same, on the analysed image only (pixel coordinates): used by the City From Image preview too.
        public static List<Block> PlazaParks(CityData d, float mpp, List<Block> existing)
        {
            var res = new List<Block>();
            if (d.plazas.Count > 0)
            {
                // seeded town: the generator knows its squares exactly
                foreach (var pl in d.plazas) res.Add(new Block { id = -1, area = 0, hull = pl, outline = pl, buildingFraction = 0f, roadFraction = 1f, convexity = 1f });
                return res;
            }
            var cr = d.crop; int w = cr.width, h = cr.height;
            if (w <= 0 || h <= 0) return res;
            var dist = RoadDistance(d);
            float core = Mathf.Max(d.roadWidthPx * 1.5f, 12f / mpp);
            float minArea = 400f / (mpp * mpp);   // core of at least ~20 x 20 m
            var seen = new bool[w * h];
            var stack = new Stack<int>();
            for (int s0 = 0; s0 < w * h; s0++)
            {
                if (seen[s0] || dist[s0] <= core) continue;
                // flood the core region
                stack.Push(s0); seen[s0] = true; int n = 0; Vector2 sum = Vector2.zero;
                while (stack.Count > 0)
                {
                    int i = stack.Pop(); n++; sum += new Vector2(i % w, i / w);
                    int x = i % w, y = i / w;
                    if (x > 0 && !seen[i - 1] && dist[i - 1] > core) { seen[i - 1] = true; stack.Push(i - 1); }
                    if (x < w - 1 && !seen[i + 1] && dist[i + 1] > core) { seen[i + 1] = true; stack.Push(i + 1); }
                    if (y > 0 && !seen[i - w] && dist[i - w] > core) { seen[i - w] = true; stack.Push(i - w); }
                    if (y < h - 1 && !seen[i + w] && dist[i + w] > core) { seen[i + w] = true; stack.Push(i + w); }
                }
                if (n < minArea) continue;
                var centre = sum / n + new Vector2(cr.xMin, cr.yMin);
                // skip squares that already got a park (the well)
                bool covered = false;
                foreach (var b in res) if (Poly.InConvex(b.hull, centre)) { covered = true; break; }
                if (covered) continue;
                var hull = SquareOutline(d, mpp, centre);
                if (hull.Count < 3 || Poly.SignedArea(hull) * mpp * mpp < 200f) continue;
                res.Add(new Block { id = -1, area = 0, hull = hull, outline = hull, buildingFraction = 0f, roadFraction = 1f, convexity = 1f });
            }
            if (res.Count > 0) { var areas = new List<string>(); foreach (var b in res) areas.Add($"{Poly.SignedArea(b.hull) * mpp * mpp:0} m²"); d.log.Add($"{res.Count} open squares turned into parks ({string.Join(", ", areas)})"); }
            return res;
        }

        /// donjon's market "well" becomes a small Viennese park filling the square, leaving a street around it.
        public static Block PocketParkOutline(CityCtx c, Vector3 mo)
        {
            // the park fills the whole square around the well
            var hull = SquareOutline(c.d, c.mpp, new Vector2(mo.x, mo.y));
            if (hull.Count < 3 || Poly.SignedArea(hull) * c.mpp * c.mpp < 120f) return null;
            return new Block { id = -1, area = 0, hull = hull, outline = hull, buildingFraction = 0f, roadFraction = 1f, convexity = 1f };
        }

        /// Low iron fence with a gate, bare winter trees, benches, a park lamp, a small playground, spawn points in the dark corners.
        public static void ParkFurniture(CityCtx c, BlockGeo g)
        {
            var rng = c.rng;
            var p1 = g.p1;
            var centre = Poly.Centroid(p1);
            float area = Poly.SignedArea(p1);
            float y0 = Slab;
            // fence, gate gap in the middle of the longest side
            var fence = Poly.InsetConvex(p1, 0.3f);
            var gates = new List<Vector2>();
            if (fence.Count >= 3)
            {
                int gate = 0; float gl = 0f;
                bool Wet(int i) { Vector2 a = fence[i], b = fence[(i + 1) % fence.Count], q = (a + b) * 0.5f + Outward(a, b) * 6f; return c.d.At(c.Px(q)) == CityClass.Water || !InTown(c, q, 0f); }
                for (int i = 0; i < fence.Count; i++) { float l = (fence[(i + 1) % fence.Count] - fence[i]).magnitude; if (l > gl && !Wet(i)) { gl = l; gate = i; } }
                for (int i = 0; i < fence.Count; i++)
                {
                    Vector2 a = fence[i], b = fence[(i + 1) % fence.Count];
                    var m = c.M((a + b) * 0.5f, CM.Fence);
                    var mm = c.M((a + b) * 0.5f, CM.Metal);
                    float sl = (b - a).magnitude;
                    bool wetSide = Wet(i);   // no gate facing the river or the wall
                    if (!wetSide && ((i == gate && gl > 4f) || (area > 1500f && sl > 14f)))   // big parks (squares): a gate on every long side
                    {
                        gl = sl; var d = (b - a) / gl; Vector2 g0 = (a + b) * 0.5f - d * 1.3f, g1 = (a + b) * 0.5f + d * 1.3f;
                        m.Wall(a, g0, y0, y0 + 1.1f, 2f, null, 0f, 1f, 1.1f);
                        m.Wall(g1, b, y0, y0 + 1.1f, 2f, null, 0f, 1f, 1.1f);
                        Prism(mm, g0, 0.07f, 4, y0, y0 + 1.25f);
                        Prism(mm, g1, 0.07f, 4, y0, y0 + 1.25f);
                        gates.Add((a + b) * 0.5f);
                        var gout = Outward(a, b);
                        for (float t = -6f; t <= 4f; t += 1.5f) c.keepClear.Add(((a + b) * 0.5f + gout * t, 2.2f));
                    }
                    else m.Wall(a, b, y0, y0 + 1.1f, 2f, null, 0f, 1f, 1.1f);
                    Prism(mm, a, 0.06f, 4, y0, y0 + 1.2f);
                }
            }
            var inner = Poly.InsetConvex(p1, 2.2f);
            if (inner.Count < 3) return;
            var used = new List<(Vector2 p, float r)>();
            // every gate: a straight walkway 6 m into the park stays free (no bench, tree or bush in front of the entrance)
            foreach (var gp in gates)
            {
                var gd = (centre - gp); if (gd.sqrMagnitude < 1f) continue; gd.Normalize();
                for (float t = 0f; t <= 6f; t += 1.5f) used.Add((gp + gd * t, 1.6f));
            }
            // big parks: gravel paths from every gate to a small round square in the middle (also on the phone map)
            if (area > 1500f && gates.Count >= 2)
            {
                var gm = c.M(centre, CM.Sidewalk);
                foreach (var gp in gates)
                {
                    var dir = (centre - gp); float len = dir.magnitude; if (len < 3f) continue; dir /= len;
                    var side = new Vector2(-dir.y, dir.x) * 1.2f;
                    var strip = CCW(new List<Vector2> { gp - side - dir * 0.4f, gp + side - dir * 0.4f, centre + side, centre - side });
                    gm.Flat(strip, y0 + 0.07f, 10f);
                    c.parkPaths.Add((gp - dir * 0.6f, centre));
                    for (float t = 0f; t < len; t += 2f) used.Add((gp + dir * t, 1.6f));
                }
                var round = new List<Vector2>();
                for (int k = 0; k < 12; k++) round.Add(centre + new Vector2(Mathf.Cos(k * Mathf.PI / 6f), Mathf.Sin(k * Mathf.PI / 6f)) * 3.5f);
                gm.Flat(CCW(round), y0 + 0.07f, 10f);   // same height + material as the paths: overlaps are invisible
                used.Add((centre, 4f));
            }
            bool Free(Vector2 p, float r) { foreach (var u in used) if ((u.p - p).magnitude < u.r + r) return false; return Poly.InConvex(inner, p); }
            Vector2 RandomIn(float r)
            {
                var min = inner[0]; var max = inner[0];
                foreach (var q in inner) { min = Vector2.Min(min, q); max = Vector2.Max(max, q); }
                for (int t = 0; t < 40; t++)
                {
                    var q = new Vector2(Mathf.Lerp(min.x, max.x, (float)rng.NextDouble()), Mathf.Lerp(min.y, max.y, (float)rng.NextDouble()));
                    if (Free(q, r)) return q;
                }
                return new Vector2(float.NaN, float.NaN);
            }
            // playground (bigger parks): sand pit + climbing frame
            if (area > 260f)
            {
                var pg = RandomIn(3.5f);
                if (!float.IsNaN(pg.x))
                {
                    used.Add((pg, 3.5f));
                    var sand = new List<Vector2> { pg + new Vector2(-1.8f, -1.8f), pg + new Vector2(1.8f, -1.8f), pg + new Vector2(1.8f, 1.8f), pg + new Vector2(-1.8f, 1.8f) };
                    var cm = c.M(pg, CM.Curb);
                    for (int i = 0; i < 4; i++) cm.Wall(sand[i], sand[(i + 1) % 4], y0, y0 + 0.25f, 2f, null, 0f, 1f, 1f);
                    c.M(pg, CM.Sidewalk).Flat(sand, y0 + 0.18f, 10f);
                    var mm = c.M(pg, CM.Metal);
                    var corners = new[] { new Vector2(-1f, -0.7f), new Vector2(1f, -0.7f), new Vector2(1f, 0.7f), new Vector2(-1f, 0.7f) };
                    for (int i = 0; i < 4; i++)
                    {
                        Vector2 a = pg + corners[i], b = pg + corners[(i + 1) % 4];
                        Beam(mm, new Vector3(a.x, y0, a.y), new Vector3(a.x, y0 + 2f, a.y), 0.05f);
                        Beam(mm, new Vector3(a.x, y0 + 2f, a.y), new Vector3(b.x, y0 + 2f, b.y), 0.04f);
                        Beam(mm, new Vector3(a.x, y0 + 1f, a.y), new Vector3(b.x, y0 + 1f, b.y), 0.04f);
                    }
                }
            }
            // bare winter trees
            int trees = Mathf.Clamp(Mathf.RoundToInt(area / 110f), 2, 10);
            for (int t = 0; t < trees; t++)
            {
                var tp = RandomIn(2.5f);
                if (float.IsNaN(tp.x)) break;
                used.Add((tp, 2.5f));
                Tree(c.M(tp, CM.Bark), tp, y0, rng);
            }
            // winter vegetation: dead grass tufts all over the lawn, a few dark bushes (kept off paths, benches, the playground)
            {
                var vmin = inner[0]; var vmax = inner[0];
                foreach (var q in inner) { vmin = Vector2.Min(vmin, q); vmax = Vector2.Max(vmax, q); }
                Vegetate(c, vmin, vmax, y0, 6f, 1.2f, rng, (q, r) => Free(q, r));
            }
            // benches facing the middle, along the sides
            int benches = area > 200f ? 3 : 2;
            for (int i = 0; i < benches && i < p1.Count; i++)
            {
                int e = (i * p1.Count) / benches;
                Vector2 a = p1[e], b = p1[(e + 1) % p1.Count];
                if ((b - a).magnitude < 4f) continue;
                var mid = (a + b) * 0.5f; var inw = -Outward(a, b); var along = (b - a).normalized;
                var bp = mid + inw * 1.3f;
                if (!Free(bp, 1f)) { bp = a + (b - a) * 0.22f + inw * 1.3f; if (!Free(bp, 1f)) continue; }
                used.Add((bp, 1.2f));
                Bench(c.M(bp, CM.Wood), c.M(bp, CM.Metal), bp, along, inw, y0);
            }
            // a park lamp
            var lp = RandomIn(1.5f);
            if (!float.IsNaN(lp.x))
            {
                used.Add((lp, 1.5f));
                var fwd = (centre - lp).sqrMagnitude > 1f ? (centre - lp).normalized : Vector2.up;
                c.lamps.Add((new Vector3(lp.x, y0, lp.y), Mathf.Atan2(fwd.x, fwd.y) * Mathf.Rad2Deg));
            }
            // he waits in the dark corners: the two sharpest corners, inside the fence
            var order = new List<int>(); for (int i = 0; i < p1.Count; i++) order.Add(i);
            order.Sort((x, z) => Turn(p1, z).CompareTo(Turn(p1, x)));
            for (int k = 0; k < Mathf.Min(2, order.Count); k++)
            {
                var v = p1[order[k]];
                var toC = (centre - v).normalized;
                Spawn(c, SpawnSpot.Corner, v + toC * 1.6f, toC, 1.2f);
            }
        }

        static float Turn(List<Vector2> p, int i)
        {
            int n = p.Count;
            return Vector2.Angle(p[i] - p[(i + n - 1) % n], p[(i + 1) % n] - p[i]);
        }

        /// Dark evergreen bush (~21 triangles): lumpy 7-sided mound, open at the bottom (it sits on the ground).
        static void Shrub(MeshData m, Vector2 p, float y0, float r, float h, System.Random rng)
        {
            const int N = 7;
            var lo = new Vector3[N]; var mid = new Vector3[N];
            float rot = (float)rng.NextDouble() * 6.283f;
            for (int k = 0; k < N; k++)
            {
                float a = rot + k * 6.283f / N, j = 0.8f + (float)rng.NextDouble() * 0.35f;
                var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                lo[k] = P3(p + dir * r * 0.75f * j, y0);
                mid[k] = P3(p + dir * r * j, y0 + h * (0.35f + (float)rng.NextDouble() * 0.15f));
            }
            var top = P3(p + new Vector2((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * r * 0.3f, y0 + h);
            for (int k = 0; k < N; k++)
            {
                int k2 = (k + 1) % N;
                var outw = ((lo[k] + lo[k2]) * 0.5f - P3(p, y0)).normalized;
                QuadOut(m, lo[k], lo[k2], mid[k2], mid[k], (outw + Vector3.down * 0.2f).normalized);
                var tn = Vector3.Cross(mid[k2] - mid[k], top - mid[k]).normalized;
                if (Vector3.Dot(tn, outw + Vector3.up) < 0f) tn = -tn;
                TriOut(m, mid[k], mid[k2], top, tn);
            }
        }

        /// Dead grass tuft: three crossed blades, each drawn from both sides (6 triangles).
        static void Tuft(MeshData m, Vector2 p, float y0, float h, System.Random rng)
        {
            float rot = (float)rng.NextDouble() * 3.14f;
            for (int k = 0; k < 3; k++)
            {
                float a = rot + k * 1.047f;
                var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.18f;
                var lean = new Vector2((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * 0.15f;
                Vector3 b0 = P3(p - d, y0), b1 = P3(p + d, y0), tp = P3(p + lean, y0 + h * (0.7f + (float)rng.NextDouble() * 0.5f));
                var n = Vector3.Cross(b1 - b0, Vector3.up).normalized;
                TriOut(m, b0, b1, tp, n); TriOut(m, b0, b1, tp, -n);
            }
        }

        /// Seeded winter vegetation on an open patch: tufts everywhere, a bush now and then. free(p, r) says if a spot is usable.
        public static void Vegetate(CityCtx c, Vector2 min, Vector2 max, float y0, float tuftsPer100, float shrubsPer100, System.Random rng, System.Func<Vector2, float, bool> free)
        {
            float area = (max.x - min.x) * (max.y - min.y);
            int tufts = Mathf.RoundToInt(area / 100f * tuftsPer100 * c.prof.vegetationDensity), shrubs = Mathf.RoundToInt(area / 100f * shrubsPer100 * c.prof.vegetationDensity);
            Vector2 R() => new Vector2(Mathf.Lerp(min.x, max.x, (float)rng.NextDouble()), Mathf.Lerp(min.y, max.y, (float)rng.NextDouble()));
            for (int i = 0; i < shrubs; i++) { var q = R(); if (free(q, 1f)) Shrub(c.props.Get(q, (int)CM.Shrub), q, y0, 0.5f + (float)rng.NextDouble() * 0.5f, 0.6f + (float)rng.NextDouble() * 0.7f, rng); }
            for (int i = 0; i < tufts; i++)
            {
                var q = R(); if (!free(q, 0.3f)) continue;
                int n = 1 + rng.Next(3);
                for (int j = 0; j < n; j++) { var o = q + new Vector2((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * 0.8f; Tuft(c.props.Get(o, (int)CM.Grass), o, y0, 0.3f + (float)rng.NextDouble() * 0.25f, rng); }
            }
        }

        static void Tree(MeshData m, Vector2 p, float y0, System.Random rng)
        {
            float h = 3.2f + (float)rng.NextDouble() * 1.5f;
            var root = new Vector3(p.x, y0, p.y);
            var top = root + Vector3.up * h;
            Beam(m, root, top, 0.16f);
            int branches = 4 + rng.Next(3);
            for (int b = 0; b < branches; b++)
            {
                float a = (b + (float)rng.NextDouble() * 0.6f) * Mathf.PI * 2f / branches;
                float at = h * (0.55f + 0.4f * (float)rng.NextDouble());
                var start = root + Vector3.up * at;
                var dir = new Vector3(Mathf.Cos(a), 1.1f + (float)rng.NextDouble() * 0.6f, Mathf.Sin(a)).normalized;
                var end = start + dir * (1.4f + (float)rng.NextDouble() * 1.4f);
                Beam(m, start, end, 0.07f);
                var twig = end + (dir + new Vector3(Mathf.Cos(a + 1.2f), 0.5f, Mathf.Sin(a + 1.2f)) * 0.6f).normalized * 0.9f;
                Beam(m, end, twig, 0.035f);
            }
        }

        static void Bench(MeshData wood, MeshData metal, Vector2 p, Vector2 along, Vector2 inw, float y0)
        {
            Vector3 P(Vector2 q, float y) => new Vector3(q.x, y, q.y);
            Vector2 back = p - inw * 0.25f;
            // seat and back rest as flat beams, two metal legs
            Beam(wood, P(p - along * 0.85f, y0 + 0.45f), P(p + along * 0.85f, y0 + 0.45f), 0.22f, 0.05f);
            Beam(wood, P(back - along * 0.85f, y0 + 0.8f), P(back + along * 0.85f, y0 + 0.8f), 0.05f, 0.18f);
            foreach (float s in new[] { -0.7f, 0.7f })
            {
                Beam(metal, P(p + along * s, y0), P(p + along * s, y0 + 0.45f), 0.04f);
                Beam(metal, P(back + along * s, y0), P(back + along * s, y0 + 0.9f), 0.03f);
            }
        }

        /// Box-section beam between two 3D points (half widths rx, ry around the axis).
        static void Beam(MeshData m, Vector3 a, Vector3 b, float rx, float ry = -1f)
        {
            if (ry < 0f) ry = rx;
            var ax = b - a; if (ax.sqrMagnitude < 1e-6f) return;
            var dir = ax.normalized;
            var side = Vector3.Cross(Mathf.Abs(dir.y) > 0.95f ? Vector3.right : Vector3.up, dir).normalized;
            var up = Vector3.Cross(dir, side).normalized;
            var off = new[] { side * rx + up * ry, -side * rx + up * ry, -side * rx - up * ry, side * rx - up * ry };
            float len = ax.magnitude;
            for (int i = 0; i < 4; i++)
            {
                Vector3 o0 = off[i], o1 = off[(i + 1) % 4];
                Vector3 p0 = a + o0, p1 = a + o1, p2 = b + o1, p3 = b + o0;
                var outward = (o0 + o1).normalized;
                Face(m, p0, p1, p2, p3, outward, len);
            }
            Face(m, b + off[0], b + off[1], b + off[2], b + off[3], dir, 0.3f);
        }

        static void Face(MeshData m, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n, float len)
        {
            int i0 = m.Add(p0, n, new Vector2(0, 0)), i1 = m.Add(p1, n, new Vector2(0.3f, 0)), i2 = m.Add(p2, n, new Vector2(0.3f, len)), i3 = m.Add(p3, n, new Vector2(0, len));
            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), n) >= 0f) m.Quad(i0, i1, i2, i3);
            else m.Quad(i0, i3, i2, i1);
        }
    }
}

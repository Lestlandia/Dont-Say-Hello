using System;
using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello.EditorTools.City
{
    /// A street / wall / river centre-line network in image pixels (x right, y up).
    public class Graph
    {
        public class Edge
        {
            public int a, b;
            public List<Vector2> pts;     // includes both end node positions
            public float width;           // pixels
            public bool bridge, connector;
            public float Length { get { float l = 0f; for (int i = 1; i < pts.Count; i++) l += (pts[i] - pts[i - 1]).magnitude; return l; } }
        }

        public readonly List<Vector2> nodes = new List<Vector2>();
        public readonly List<Edge> edges = new List<Edge>();

        public int[] Degrees()
        {
            var d = new int[nodes.Count];
            foreach (var e in edges) { d[e.a]++; d[e.b]++; }
            return d;
        }

        public List<List<int>> EdgesOf()
        {
            var l = new List<List<int>>();
            for (int i = 0; i < nodes.Count; i++) l.Add(new List<int>());
            for (int i = 0; i < edges.Count; i++) { l[edges[i].a].Add(i); l[edges[i].b].Add(i); }
            return l;
        }

        /// Nearest polyline vertex to p; splits that edge there and returns the node. -1 if nothing within maxDist.
        public int SplitAt(Vector2 p, float maxDist)
        {
            int bn = -1; float bd = maxDist;
            for (int i = 0; i < nodes.Count; i++) { float d = (nodes[i] - p).magnitude; if (d < bd) { bd = d; bn = i; } }
            int be = -1, bi = -1;
            for (int e = 0; e < edges.Count; e++)
            {
                var pts = edges[e].pts;
                for (int i = 1; i < pts.Count - 1; i++) { float d = (pts[i] - p).magnitude; if (d < bd) { bd = d; be = e; bi = i; bn = -1; } }
            }
            if (be < 0) return bn;
            var ed = edges[be];
            int n = nodes.Count;
            nodes.Add(ed.pts[bi]);
            var second = new Edge { a = n, b = ed.b, pts = ed.pts.GetRange(bi, ed.pts.Count - bi), width = ed.width, bridge = ed.bridge, connector = ed.connector };
            ed.pts = ed.pts.GetRange(0, bi + 1);
            ed.b = n;
            edges.Add(second);
            return n;
        }

        public int[] Components(out int count)
        {
            var parent = new int[nodes.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            foreach (var e in edges) parent[Find(e.a)] = Find(e.b);
            var map = new Dictionary<int, int>();
            var comp = new int[nodes.Count];
            for (int i = 0; i < comp.Length; i++)
            {
                int r = Find(i);
                if (!map.TryGetValue(r, out int c)) map[r] = c = map.Count;
                comp[i] = c;
            }
            count = map.Count;
            return comp;
        }

        public void RemoveUnusedNodes()
        {
            var used = new bool[nodes.Count];
            foreach (var e in edges) { used[e.a] = used[e.b] = true; }
            var remap = new int[nodes.Count];
            var keep = new List<Vector2>();
            for (int i = 0; i < nodes.Count; i++) { remap[i] = used[i] ? keep.Count : -1; if (used[i]) keep.Add(nodes[i]); }
            nodes.Clear(); nodes.AddRange(keep);
            foreach (var e in edges) { e.a = remap[e.a]; e.b = remap[e.b]; }
        }

        /// Dijkstra over edge lengths.
        public float[] Distances(int from)
        {
            var dist = new float[nodes.Count];
            for (int i = 0; i < dist.Length; i++) dist[i] = float.PositiveInfinity;
            var eo = EdgesOf();
            var lens = new float[edges.Count];
            for (int i = 0; i < edges.Count; i++) lens[i] = edges[i].Length;
            var open = new SortedSet<(float, int)>();
            dist[from] = 0f; open.Add((0f, from));
            while (open.Count > 0)
            {
                var (d, u) = open.Min; open.Remove(open.Min);
                if (d > dist[u]) continue;
                foreach (int ei in eo[u])
                {
                    var e = edges[ei]; int v = e.a == u ? e.b : e.a;
                    float nd = d + lens[ei];
                    if (nd < dist[v]) { if (!float.IsInfinity(dist[v])) open.Remove((dist[v], v)); dist[v] = nd; open.Add((nd, v)); }
                }
            }
            return dist;
        }
    }

    public class Block
    {
        public int id;
        public int area;                      // pixels
        public List<Vector2> outline;         // simplified pixel outline (CCW)
        public List<Vector2> hull;            // convex hull of the outline (CCW)
        public float buildingFraction, roadFraction, convexity;
        public bool Irregular => convexity < 0.82f;
        public bool Park => buildingFraction < 0.03f;
        public readonly List<List<Vector2>> buildings = new List<List<Vector2>>(); // building shapes drawn in the cell
    }

    public class CityData
    {
        public int W, H;
        public byte[] cls;                    // CityClass per pixel, index y*W+x, y up
        public float mpp, roadWidthPx, wallWidthPx, medianBlockArea;
        public string environment = "?";
        public readonly List<Block> blocks = new List<Block>();
        public int[] blockOf;                 // per pixel: block index or -1
        public readonly List<List<Vector2>> houses = new List<List<Vector2>>();   // building shapes outside blocks
        public readonly List<Vector3> monuments = new List<Vector3>();            // x, y, radius (px) - e.g. the market well
        public Graph roads = new Graph(), walls = new Graph(), water = new Graph();
        public readonly List<Vector3> towers = new List<Vector3>();               // x, y, radius (px)
        public readonly List<(Vector2 a, Vector2 b)> bridges = new List<(Vector2, Vector2)>(); // road point to road point
        public RectInt crop;
        public Vector2 start = new Vector2(-1, -1), destination = new Vector2(-1, -1);
        public readonly List<string> log = new List<string>();
        public readonly List<List<Vector2>> plazas = new List<List<Vector2>>();   // seeded towns: exact park outlines (px, CCW, convex)
        public List<Vector2> riverPts;       // seeded towns: river centre line (px); null = no river / traced map
        public float riverHalf;              // half the water width (px)

        public CityClass At(int x, int y) => x < 0 || y < 0 || x >= W || y >= H ? CityClass.Open : (CityClass)cls[y * W + x];
        public CityClass At(Vector2 p) => At(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y));
        public int BlockAt(Vector2 p)
        {
            int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y);
            return x < 0 || y < 0 || x >= W || y >= H ? -1 : blockOf[y * W + x];
        }
    }

    public class AnalysisParams
    {
        public List<CityImportProfile.Swatch> palette;
        public int tolerance = 60;
        public float metresPerPixel = 0f, targetBlockSize = 70f, cropMargin = 30f, bridgeSpacing = 160f;
        public Vector2 startPixel = new Vector2(-1, -1), destinationPixel = new Vector2(-1, -1);
        public string environment = "?";
        public List<(Vector2 a, Vector2 b)> fixedBridges;
        public float targetRoutePx = 0f;     // seeded towns: wanted walking route start -> office along the streets (px); 0 = farthest pair
        public float startWallInset = 24f;   // m: start / office at least this far inside the wall line   // seeded towns: bridges placed by the generator (px)
    }

    /// Reads a donjon "Fantasy Town" map image: which pixels are streets, building plots, walls and water,
    /// the outline of every city block (a Voronoi cell outlined by streets), the street and wall centre lines,
    /// towers, bridges over the river and a start/destination pair.
    public static class CityAnalysis
    {
        // ------------------------------------------------------------------ palette

        struct Ref { public Color32 c; public CityClass k; public Ref(uint rgb, CityClass k) { c = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255); this.k = k; } }

        static readonly (string name, uint terrain)[] Environments =
        {
            ("Grassland", 0x339933), ("Forest", 0x337733), ("Arctic", 0xffffff), ("Desert", 0xffffcc), ("Mountain", 0x999999), ("Subterranean", 0x000000),
        };

        /// donjon's colours for the detected environment, with the pixel count each one covers.
        public static List<CityImportProfile.Swatch> AutoPalette(int w, int h, Color32[] px, out string env)
        {
            // dominant colour (coarse histogram) decides the environment
            var hist = new Dictionary<int, int>();
            for (int i = 0; i < px.Length; i += 3)
            {
                int k = (px[i].r >> 4) << 8 | (px[i].g >> 4) << 4 | (px[i].b >> 4);
                hist.TryGetValue(k, out int c); hist[k] = c + 1;
            }
            int bestK = 0, bestC = -1;
            foreach (var kv in hist) if (kv.Value > bestC) { bestC = kv.Value; bestK = kv.Key; }
            var dom = new Color32((byte)(((bestK >> 8) & 15) * 17), (byte)(((bestK >> 4) & 15) * 17), (byte)((bestK & 15) * 17), 255);
            env = "Grassland"; int bd = int.MaxValue;
            foreach (var e in Environments)
            {
                int d = Dist(dom, new Ref(e.terrain, CityClass.Open).c);
                if (d < bd) { bd = d; env = e.name; }
            }

            var refs = new List<Ref>();
            switch (env)
            {
                case "Arctic":
                    refs.Add(new Ref(0xffffff, CityClass.Open)); refs.Add(new Ref(0xcccccc, CityClass.Road)); refs.Add(new Ref(0x666666, CityClass.Building));
                    refs.Add(new Ref(0x000000, CityClass.Ignore));
                    break;
                case "Desert":
                    refs.Add(new Ref(0xffffcc, CityClass.Open)); refs.Add(new Ref(0x999966, CityClass.Road)); refs.Add(new Ref(0x663333, CityClass.Building));
                    refs.Add(new Ref(0x000000, CityClass.Ignore)); refs.Add(new Ref(0xdedede, CityClass.Ignore));
                    break;
                case "Mountain":
                    refs.Add(new Ref(0x999999, CityClass.Open)); refs.Add(new Ref(0x339933, CityClass.Open)); refs.Add(new Ref(0x666666, CityClass.Road)); refs.Add(new Ref(0x333366, CityClass.Building));
                    refs.Add(new Ref(0x000000, CityClass.Ignore)); refs.Add(new Ref(0xdedede, CityClass.Ignore));
                    break;
                case "Subterranean":
                    refs.Add(new Ref(0x000000, CityClass.Open)); refs.Add(new Ref(0x999999, CityClass.Open)); refs.Add(new Ref(0x666666, CityClass.Road)); refs.Add(new Ref(0x333366, CityClass.Building));
                    refs.Add(new Ref(0xdedede, CityClass.Ignore));
                    break;
                case "Forest":
                    refs.Add(new Ref(0x337733, CityClass.Open)); refs.Add(new Ref(0x339933, CityClass.Open)); refs.Add(new Ref(0x999966, CityClass.Road)); refs.Add(new Ref(0x333366, CityClass.Building));
                    refs.Add(new Ref(0x000000, CityClass.Ignore)); refs.Add(new Ref(0xdedede, CityClass.Ignore));
                    break;
                default:
                    refs.Add(new Ref(0x339933, CityClass.Open)); refs.Add(new Ref(0x999966, CityClass.Road)); refs.Add(new Ref(0x333366, CityClass.Building));
                    refs.Add(new Ref(0x000000, CityClass.Ignore)); refs.Add(new Ref(0xdedede, CityClass.Ignore));
                    break;
            }
            if (env != "Subterranean" && env != "Mountain") refs.Add(new Ref(0x333333, CityClass.Wall)); else refs.Add(new Ref(0x222222, CityClass.Wall));
            refs.Add(new Ref(0x9999ff, CityClass.Water)); refs.Add(new Ref(0x000099, CityClass.Water));

            var list = new List<CityImportProfile.Swatch>();
            foreach (var r in refs) list.Add(new CityImportProfile.Swatch { color = r.c, cls = r.k });
            // coverage, for the window
            var counts = new int[list.Count];
            var cache = new Dictionary<int, int>();
            for (int i = 0; i < px.Length; i += 2)
            {
                int key = px[i].r << 16 | px[i].g << 8 | px[i].b;
                if (!cache.TryGetValue(key, out int bi)) { bi = Nearest(px[i], list, out _); cache[key] = bi; }
                counts[bi] += 2;
            }
            for (int i = 0; i < list.Count; i++) list[i].count = counts[i];
            return list;
        }

        static int Dist(Color32 a, Color32 b) => Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b);

        static int Nearest(Color32 c, List<CityImportProfile.Swatch> pal, out int dist)
        {
            int bi = 0; dist = int.MaxValue;
            for (int i = 0; i < pal.Count; i++) { int d = Dist(c, pal[i].color); if (d < dist) { dist = d; bi = i; } }
            return bi;
        }

        static bool WaterHue(Color32 c) => c.b > c.r + 60 && c.b > c.g + 60;

        // ------------------------------------------------------------------ main

        public static CityData Analyze(int W, int H, Color32[] px, AnalysisParams prm, byte[] preClassified = null)
        {
            var d = new CityData { W = W, H = H, cls = preClassified ?? new byte[W * H], environment = prm.environment };
            var t0 = DateTime.Now;
            var sw = System.Diagnostics.Stopwatch.StartNew(); var tl = new System.Text.StringBuilder("analyse:");
            void Mark(string what) { tl.Append($" {what} {sw.ElapsedMilliseconds / 1000f:0.00}"); sw.Restart(); }

            // 1. classify every pixel
            var cache = new Dictionary<int, byte>();
            bool hasWater = prm.palette.Exists(s => s.cls == CityClass.Water);
            if (preClassified == null)
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                int key = c.r << 16 | c.g << 8 | c.b;
                if (!cache.TryGetValue(key, out byte k))
                {
                    int bi = Nearest(c, prm.palette, out int dist);
                    var cl = prm.palette[bi].cls;
                    if (hasWater && WaterHue(c)) cl = CityClass.Water;
                    else if (dist > prm.tolerance * 3 && cl != CityClass.Open) cl = CityClass.Open; // terrain shade far from everything
                    k = (byte)cl; cache[key] = k;
                }
                d.cls[i] = k;
            }
            FillIgnored(d);
            Mark("classify");
            // centre lines only read the classes: trace road, wall and water skeletons on worker threads meanwhile
            Graph gRoads = null, gWalls = null, gWater = null; float[] wallDT = null;
            var lines = System.Threading.Tasks.Task.WhenAll(
                System.Threading.Tasks.Task.Run(() => { var mk = Mask(d, CityClass.Road); var dt = DistanceTransform(mk, W, H); gRoads = SkeletonGraph(Thin(mk, W, H), W, H, dt, 3f); }),
                System.Threading.Tasks.Task.Run(() => { var mk = Mask(d, CityClass.Wall); wallDT = DistanceTransform(mk, W, H); gWalls = SkeletonGraph(Thin(mk, W, H), W, H, wallDT, 4f); }),
                System.Threading.Tasks.Task.Run(() => { var mk = Mask(d, CityClass.Water); var dt = DistanceTransform(mk, W, H); gWater = SkeletonGraph(Thin(mk, W, H), W, H, dt, 6f); }));

            // 2. city blocks: connected open/building areas not touching the image border
            var lab = new int[W * H];
            var comps = Label(d, (k) => k == CityClass.Open || k == CityClass.Building, lab, true);
            var areas = new List<int>();
            foreach (var c in comps) if (!c.border && c.area >= 20) areas.Add(c.area);
            areas.Sort();
            d.medianBlockArea = areas.Count > 0 ? areas[areas.Count / 2] : 1000;
            d.mpp = prm.metresPerPixel > 0f ? prm.metresPerPixel : prm.targetBlockSize / Mathf.Sqrt(d.medianBlockArea);
            d.blockOf = new int[W * H];
            for (int i = 0; i < d.blockOf.Length; i++) d.blockOf[i] = -1;

            float minA = Mathf.Max(12f, d.medianBlockArea * 0.1f), maxA = d.medianBlockArea * 6f;
            var compBlock = new int[comps.Count + 1];
            for (int ci = 0; ci < comps.Count; ci++)
            {
                var c = comps[ci];
                compBlock[c.id] = -1;
                if (c.border || c.area < minA || c.area > maxA) continue;
                int road = 0, other = 0, bld = 0;
                foreach (int p in c.pixels)
                {
                    int x = p % W, y = p / W;
                    if (d.cls[p] == (byte)CityClass.Building) bld++;
                    Count(d, lab, c.id, x + 1, y, ref road, ref other); Count(d, lab, c.id, x - 1, y, ref road, ref other);
                    Count(d, lab, c.id, x, y + 1, ref road, ref other); Count(d, lab, c.id, x, y - 1, ref road, ref other);
                }
                float roadFrac = road / (float)Mathf.Max(1, road + other);
                if (roadFrac < 0.35f) continue; // a pocket of countryside between wall / river, not a street block
                var loop = TraceOuter(W, H, (x, y) => lab[y * W + x] == c.id, c.minX, c.minY, c.maxX, c.maxY);
                if (loop == null || loop.Count < 3) continue;
                var outline = Poly.SimplifyClosed(loop, 0.9f);
                if (Poly.SignedArea(outline) < 0) outline.Reverse();
                var hull = Poly.ConvexHull(loop);
                float hullA = Mathf.Max(1f, Poly.SignedArea(hull));
                if (c.area / hullA < 0.6f) continue; // a ragged strip (between wall, river and town): open ground
                if (bld > 0.85f * c.area && roadFrac > 0.7f && c.area < d.medianBlockArea * 0.5f)
                {
                    var cen = Poly.Centroid(outline);
                    AddMonument(d, new Vector3(cen.x, cen.y, Mathf.Sqrt(c.area / Mathf.PI)));
                    continue;
                }
                var b = new Block
                {
                    id = d.blocks.Count, area = c.area, outline = outline, hull = hull,
                    buildingFraction = bld / (float)c.area, roadFraction = roadFrac, convexity = c.area / hullA,
                };
                compBlock[c.id] = b.id;
                foreach (int p in c.pixels) d.blockOf[p] = b.id;
                d.blocks.Add(b);
            }

            Mark("blocks");
            // 3. building shapes (inside blocks: kept for 'as drawn' mode; outside: farm houses, the market well)
            var blab = new int[W * H];
            var bcomps = Label(d, (k) => k == CityClass.Building, blab, false);
            foreach (var c in bcomps)
            {
                if (c.border || c.area < 3) continue;
                var loop = TraceOuter(W, H, (x, y) => blab[y * W + x] == c.id, c.minX, c.minY, c.maxX, c.maxY);
                if (loop == null || loop.Count < 3) continue;
                var shape = Poly.SimplifyClosed(loop, 0.75f);
                if (Poly.SignedArea(shape) < 0) shape.Reverse();
                if (shape.Count < 3) continue;
                int bi = d.blockOf[c.pixels[0]];
                if (bi >= 0) { d.blocks[bi].buildings.Add(shape); continue; }
                int road = 0, other = 0;
                foreach (int p in c.pixels)
                {
                    int x = p % W, y = p / W;
                    Count(d, blab, c.id, x + 1, y, ref road, ref other); Count(d, blab, c.id, x - 1, y, ref road, ref other);
                    Count(d, blab, c.id, x, y + 1, ref road, ref other); Count(d, blab, c.id, x, y - 1, ref road, ref other);
                }
                if (road > 0.7f * (road + other))
                {
                    var cen = Poly.Centroid(shape);
                    AddMonument(d, new Vector3(cen.x, cen.y, Mathf.Sqrt(c.area / Mathf.PI)));
                }
                else d.houses.Add(shape);
            }

            Mark("buildings");
            // 4. centre lines
            lines.Wait();
            d.roads = gRoads; d.walls = gWalls; d.water = gWater;
            d.roadWidthPx = MedianWidth(d.roads, 3f);
            d.wallWidthPx = MedianWidth(d.walls, 4f);
            FindTowers(d, wallDT);
            Mark("centrelines");

            // 5. crop to the town (blocks + walls) plus a margin
            int x0 = W, y0 = H, x1 = 0, y1 = 0;
            foreach (var b in d.blocks) foreach (var p in b.hull) { x0 = Mathf.Min(x0, (int)p.x); y0 = Mathf.Min(y0, (int)p.y); x1 = Mathf.Max(x1, (int)p.x); y1 = Mathf.Max(y1, (int)p.y); }
            foreach (var n in d.walls.nodes) { x0 = Mathf.Min(x0, (int)n.x); y0 = Mathf.Min(y0, (int)n.y); x1 = Mathf.Max(x1, (int)n.x); y1 = Mathf.Max(y1, (int)n.y); }
            if (x1 <= x0) { x0 = 0; y0 = 0; x1 = W; y1 = H; }
            int m = Mathf.CeilToInt(prm.cropMargin / d.mpp + d.wallWidthPx);
            x0 = Mathf.Max(0, x0 - m); y0 = Mathf.Max(0, y0 - m); x1 = Mathf.Min(W, x1 + m); y1 = Mathf.Min(H, y1 + m);
            d.crop = new RectInt(x0, y0, x1 - x0, y1 - y0);

            // 6. bridges over the river (donjon paints the river over the streets), gaps where the wall covers a road
            if (prm.fixedBridges != null) d.bridges.AddRange(prm.fixedBridges); else FindBridges(d, prm.bridgeSpacing / d.mpp);
            ConnectGaps(d);
            Mark("gaps");
            PickStartAndDestination(d, prm);
            Mark("start");

            d.log.Add($"{d.environment} | {W}x{H} px | {d.blocks.Count} blocks (median {d.medianBlockArea:0} px) | {d.mpp:0.00} m/px");
            d.log.Add($"streets {d.roadWidthPx * d.mpp:0.0} m wide, {d.roads.edges.Count} segments | wall {d.walls.edges.Count} segments, {d.towers.Count} towers | {d.bridges.Count} bridges | {d.houses.Count} houses outside");
            d.log.Add($"town area {d.crop.width * d.mpp:0} x {d.crop.height * d.mpp:0} m | {(DateTime.Now - t0).TotalSeconds:0.0} s");
            d.log.Add(tl.ToString());
            return d;
        }

        static void Count(CityData d, int[] lab, int id, int x, int y, ref int road, ref int other)
        {
            if (x < 0 || y < 0 || x >= d.W || y >= d.H) { other++; return; }
            int i = y * d.W + x;
            if (lab[i] == id) return;
            if (d.cls[i] == (byte)CityClass.Road) road++; else other++;
        }

        /// Label text and other 'Ignore' pixels take the class most of their neighbours have.
        static void FillIgnored(CityData d)
        {
            int W = d.W, H = d.H;
            var votes = new int[6];
            for (int pass = 0; pass < 40; pass++)
            {
                bool any = false;
                var next = (byte[])d.cls.Clone();
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        int i = y * W + x;
                        if (d.cls[i] != (byte)CityClass.Ignore) continue;
                        Array.Clear(votes, 0, 6);
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int xx = x + dx, yy = y + dy;
                                if (xx < 0 || yy < 0 || xx >= W || yy >= H) continue;
                                votes[d.cls[yy * W + xx]]++;
                            }
                        votes[(int)CityClass.Ignore] = 0;
                        int best = -1, bc = 0;
                        for (int k = 0; k < 6; k++) if (votes[k] > bc) { bc = votes[k]; best = k; }
                        if (best >= 0) next[i] = (byte)best; else any = true;
                    }
                d.cls = next;
                if (!any) break;
            }
            for (int i = 0; i < d.cls.Length; i++) if (d.cls[i] == (byte)CityClass.Ignore) d.cls[i] = (byte)CityClass.Open;
        }

        class Comp { public int id, area, minX, minY, maxX, maxY; public bool border; public List<int> pixels = new List<int>(); }

        static List<Comp> Label(CityData d, Func<CityClass, bool> pred, int[] lab, bool keepPixelsOfBorder)
        {
            int W = d.W, H = d.H;
            var list = new List<Comp>();
            var q = new Queue<int>();
            for (int s = 0; s < W * H; s++)
            {
                if (lab[s] != 0 || !pred((CityClass)d.cls[s])) continue;
                var c = new Comp { id = list.Count + 1, minX = W, minY = H };
                lab[s] = c.id; q.Enqueue(s);
                while (q.Count > 0)
                {
                    int p = q.Dequeue(); int x = p % W, y = p / W;
                    c.area++; c.pixels.Add(p);
                    if (x == 0 || y == 0 || x == W - 1 || y == H - 1) c.border = true;
                    if (x < c.minX) c.minX = x; if (x > c.maxX) c.maxX = x; if (y < c.minY) c.minY = y; if (y > c.maxY) c.maxY = y;
                    if (x > 0) Visit(p - 1); if (x < W - 1) Visit(p + 1); if (y > 0) Visit(p - W); if (y < H - 1) Visit(p + W);
                }
                if (c.border && !keepPixelsOfBorder) c.pixels.Clear();
                if (c.border && c.area > W * H / 8) c.pixels = new List<int>(); // countryside: not needed
                list.Add(c);

                void Visit(int n) { if (lab[n] == 0 && pred((CityClass)d.cls[n])) { lab[n] = c.id; q.Enqueue(n); } }
            }
            return list;
        }

        /// Outer boundary of a 4-connected pixel region as a CCW loop of pixel corners (straight runs merged).
        public static List<Vector2> TraceOuter(int W, int H, Func<int, int, bool> inside, int minX, int minY, int maxX, int maxY)
        {
            int bw = maxX - minX + 1, bh = maxY - minY + 1, vw = bw + 1;
            var outA = new int[vw * (bh + 1)]; var outB = new int[vw * (bh + 1)];
            for (int i = 0; i < outA.Length; i++) outA[i] = outB[i] = -1;
            bool In(int x, int y) => x >= minX && y >= minY && x <= maxX && y <= maxY && inside(x, y);
            void AddE(int fx, int fy, int tx, int ty)
            {
                int f = fy * vw + fx, t = ty * vw + tx;
                if (outA[f] < 0) outA[f] = t; else outB[f] = t;
            }
            int edges = 0;
            for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    if (!In(x, y)) continue;
                    int lx = x - minX, ly = y - minY;
                    if (!In(x, y - 1)) { AddE(lx, ly, lx + 1, ly); edges++; }
                    if (!In(x + 1, y)) { AddE(lx + 1, ly, lx + 1, ly + 1); edges++; }
                    if (!In(x, y + 1)) { AddE(lx + 1, ly + 1, lx, ly + 1); edges++; }
                    if (!In(x - 1, y)) { AddE(lx, ly + 1, lx, ly); edges++; }
                }
            List<Vector2> best = null; float bestA = 0f;
            for (int s = 0; s < outA.Length; s++)
            {
                while (outA[s] >= 0 || outB[s] >= 0)
                {
                    var loop = new List<Vector2>();
                    int cur = s, prev = -1, guard = 0;
                    do
                    {
                        int nxt;
                        if (outA[cur] >= 0 && outB[cur] >= 0 && prev >= 0)
                        {
                            // pinch vertex: take the left turn so diagonal neighbours stay separate (4-connectivity)
                            int pdx = cur % vw - prev % vw, pdy = cur / vw - prev / vw;
                            int a = outA[cur]; int adx = a % vw - cur % vw, ady = a / vw - cur / vw;
                            bool aLeft = pdx * ady - pdy * adx > 0;
                            if (aLeft) { nxt = a; outA[cur] = outB[cur]; outB[cur] = -1; }
                            else { nxt = outB[cur]; outB[cur] = -1; }
                        }
                        else if (outA[cur] >= 0) { nxt = outA[cur]; outA[cur] = outB[cur]; outB[cur] = -1; }
                        else if (outB[cur] >= 0) { nxt = outB[cur]; outB[cur] = -1; }
                        else break;
                        loop.Add(new Vector2(cur % vw + minX, cur / vw + minY));
                        prev = cur; cur = nxt;
                    } while (cur != s && guard++ < edges + 4);
                    // merge straight runs
                    var clean = new List<Vector2>();
                    for (int i = 0; i < loop.Count; i++)
                    {
                        Vector2 a = loop[(i + loop.Count - 1) % loop.Count], b = loop[i], c = loop[(i + 1) % loop.Count];
                        Vector2 d1 = b - a, d2 = c - b;
                        if (Mathf.Abs(d1.x * d2.y - d1.y * d2.x) > 1e-4f) clean.Add(b);
                    }
                    float ar = clean.Count >= 3 ? Poly.SignedArea(clean) : 0f;
                    if (ar > bestA) { bestA = ar; best = clean; }
                }
            }
            return best;
        }

        static bool[] Mask(CityData d, CityClass k)
        {
            var m = new bool[d.cls.Length];
            for (int i = 0; i < m.Length; i++) m[i] = d.cls[i] == (byte)k;
            return m;
        }

        /// Chamfer distance (pixels) from each mask pixel to the nearest non-mask pixel.
        public static float[] DistanceTransform(bool[] m, int W, int H)
        {
            const float A = 1f, B = 1.4142f, INF = 1e9f;
            var dt = new float[W * H];
            for (int i = 0; i < dt.Length; i++) dt[i] = m[i] ? INF : 0f;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int i = y * W + x; if (dt[i] == 0f) continue;
                    float v = dt[i];
                    if (x > 0) v = Mathf.Min(v, dt[i - 1] + A); else v = Mathf.Min(v, A);
                    if (y > 0) { v = Mathf.Min(v, dt[i - W] + A); if (x > 0) v = Mathf.Min(v, dt[i - W - 1] + B); if (x < W - 1) v = Mathf.Min(v, dt[i - W + 1] + B); }
                    else v = Mathf.Min(v, A);
                    dt[i] = v;
                }
            for (int y = H - 1; y >= 0; y--)
                for (int x = W - 1; x >= 0; x--)
                {
                    int i = y * W + x; if (dt[i] == 0f) continue;
                    float v = dt[i];
                    if (x < W - 1) v = Mathf.Min(v, dt[i + 1] + A); else v = Mathf.Min(v, A);
                    if (y < H - 1) { v = Mathf.Min(v, dt[i + W] + A); if (x < W - 1) v = Mathf.Min(v, dt[i + W + 1] + B); if (x > 0) v = Mathf.Min(v, dt[i + W - 1] + B); }
                    else v = Mathf.Min(v, A);
                    dt[i] = v;
                }
            return dt;
        }

        /// Zhang-Suen thinning. Only border pixels can ever be deleted (an inner pixel has 8 neighbours set), so each
        /// sub-iteration tests just the current border, which grows from the neighbours of what was deleted: the result
        /// is identical to scanning the whole image, in a fraction of the time on big rasters.
        public static bool[] Thin(bool[] mask, int W, int H)
        {
            var m = (bool[])mask.Clone();
            var stamp = new int[W * H];
            int tick = 1;
            var active = new List<int>();
            for (int y = 1; y < H - 1; y++)
                for (int x = 1; x < W - 1; x++)
                {
                    int i = y * W + x; if (!m[i]) continue;
                    if (!m[i + 1] || !m[i - 1] || !m[i + W] || !m[i - W] || !m[i + W + 1] || !m[i + W - 1] || !m[i - W + 1] || !m[i - W - 1]) active.Add(i);
                }
            var del = new List<int>();
            var next = new List<int>();
            int iter = 0;
            bool changed = true;
            while (changed && iter++ < 200)
            {
                changed = false;
                for (int step = 0; step < 2; step++)
                {
                    del.Clear();
                    foreach (int i in active)
                    {
                        if (!m[i]) continue;
                        bool p2 = m[i + W], p3 = m[i + W + 1], p4 = m[i + 1], p5 = m[i - W + 1], p6 = m[i - W], p7 = m[i - W - 1], p8 = m[i - 1], p9 = m[i + W - 1];
                        int b = (p2 ? 1 : 0) + (p3 ? 1 : 0) + (p4 ? 1 : 0) + (p5 ? 1 : 0) + (p6 ? 1 : 0) + (p7 ? 1 : 0) + (p8 ? 1 : 0) + (p9 ? 1 : 0);
                        if (b < 2 || b > 6) continue;
                        int a = (!p2 && p3 ? 1 : 0) + (!p3 && p4 ? 1 : 0) + (!p4 && p5 ? 1 : 0) + (!p5 && p6 ? 1 : 0) + (!p6 && p7 ? 1 : 0) + (!p7 && p8 ? 1 : 0) + (!p8 && p9 ? 1 : 0) + (!p9 && p2 ? 1 : 0);
                        if (a != 1) continue;
                        if (step == 0) { if (p2 && p4 && p6) continue; if (p4 && p6 && p8) continue; }
                        else { if (p2 && p4 && p8) continue; if (p2 && p6 && p8) continue; }
                        del.Add(i);
                    }
                    foreach (int i in del) m[i] = false;
                    if (del.Count == 0) continue;
                    changed = true;
                    // next border: surviving border pixels + set neighbours of the deleted ones (interior rows/cols only)
                    tick++; next.Clear();
                    void Push(int k) { int x = k % W, y = k / W; if (x < 1 || y < 1 || x >= W - 1 || y >= H - 1 || !m[k] || stamp[k] == tick) return; stamp[k] = tick; next.Add(k); }
                    foreach (int i in active) Push(i);
                    foreach (int i in del) { Push(i + 1); Push(i - 1); Push(i + W); Push(i - W); Push(i + W + 1); Push(i + W - 1); Push(i - W + 1); Push(i - W - 1); }
                    var t = active; active = next; next = t;
                }
            }
            return m;
        }

        static readonly int[] RX = { 0, 1, 1, 1, 0, -1, -1, -1 }, RY = { 1, 1, 0, -1, -1, -1, 0, 1 };

        /// Turns a 1-pixel skeleton into nodes (junctions, ends) and edges (pixel chains), prunes short spurs.
        public static Graph SkeletonGraph(bool[] sk, int W, int H, float[] dt, float spurLen)
        {
            var g = new Graph();
            var nodeOf = new int[W * H];
            for (int i = 0; i < nodeOf.Length; i++) nodeOf[i] = -1;
            bool S(int x, int y) => x >= 0 && y >= 0 && x < W && y < H && sk[y * W + x];

            // junction / end pixels: crossing number != 2 around the 8-ring
            var isNode = new bool[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    if (!sk[y * W + x]) continue;
                    int trans = 0, cnt = 0;
                    for (int k = 0; k < 8; k++)
                    {
                        bool a = S(x + RX[k], y + RY[k]), b = S(x + RX[(k + 1) % 8], y + RY[(k + 1) % 8]);
                        if (!a && b) trans++;
                        if (a) cnt++;
                    }
                    if (trans != 2 || cnt == 0) isNode[y * W + x] = true;
                }
            // cluster touching node pixels into one node
            var q = new Queue<int>();
            var clusterPix = new List<List<int>>();
            for (int s = 0; s < W * H; s++)
            {
                if (!isNode[s] || nodeOf[s] >= 0) continue;
                int id = g.nodes.Count; var pix = new List<int>();
                nodeOf[s] = id; q.Enqueue(s);
                Vector2 sum = Vector2.zero;
                while (q.Count > 0)
                {
                    int p = q.Dequeue(); pix.Add(p);
                    int x = p % W, y = p / W; sum += new Vector2(x + 0.5f, y + 0.5f);
                    for (int k = 0; k < 8; k++)
                    {
                        int xx = x + RX[k], yy = y + RY[k];
                        if (xx < 0 || yy < 0 || xx >= W || yy >= H) continue;
                        int n = yy * W + xx;
                        if (isNode[n] && nodeOf[n] < 0) { nodeOf[n] = id; q.Enqueue(n); }
                    }
                }
                g.nodes.Add(sum / pix.Count);
                clusterPix.Add(pix);
            }
            var visited = new bool[W * H];
            void Trace(int startNode, int first)
            {
                var pts = new List<Vector2> { g.nodes[startNode] };
                float wsum = 0f; int wn = 0;
                int prev = -1, cur = first;
                int endNode = -1;
                int guard = 0;
                while (guard++ < W * H)
                {
                    if (nodeOf[cur] >= 0) { endNode = nodeOf[cur]; break; }
                    visited[cur] = true;
                    int x = cur % W, y = cur / W;
                    pts.Add(new Vector2(x + 0.5f, y + 0.5f));
                    wsum += dt[cur]; wn++;
                    int next = -1;
                    // prefer 4-neighbours, then diagonals; a node pixel ends the walk
                    for (int pass = 0; pass < 2 && next < 0; pass++)
                        for (int k = pass; k < 8; k += 2)
                        {
                            int xx = x + RX[k], yy = y + RY[k];
                            if (xx < 0 || yy < 0 || xx >= W || yy >= H) continue;
                            int n = yy * W + xx;
                            if (!sk[n] || n == prev) continue;
                            if (nodeOf[n] >= 0 && nodeOf[n] != startNode || nodeOf[n] == startNode && pts.Count > 2) { next = n; break; }
                            if (nodeOf[n] < 0 && !visited[n]) { next = n; break; }
                        }
                    if (next < 0) break;
                    prev = cur; cur = next;
                }
                if (endNode < 0)
                {
                    // dead end without node pixel (should not happen) - make one
                    endNode = g.nodes.Count; g.nodes.Add(pts[pts.Count - 1]);
                }
                pts.Add(g.nodes[endNode]);
                if (pts.Count == 2 && endNode == startNode) return;
                g.edges.Add(new Graph.Edge { a = startNode, b = endNode, pts = pts, width = wn > 0 ? 2f * wsum / wn - 1f : 1f });
            }
            for (int ni = 0; ni < clusterPix.Count; ni++)
                foreach (int p in clusterPix[ni])
                {
                    int x = p % W, y = p / W;
                    for (int k = 0; k < 8; k++)
                    {
                        int xx = x + RX[k], yy = y + RY[k];
                        if (xx < 0 || yy < 0 || xx >= W || yy >= H) continue;
                        int n = yy * W + xx;
                        if (!sk[n] || nodeOf[n] >= 0 || visited[n]) continue;
                        Trace(ni, n);
                    }
                }
            // closed loops without any junction
            for (int s = 0; s < W * H; s++)
            {
                if (!sk[s] || visited[s] || nodeOf[s] >= 0) continue;
                int id = g.nodes.Count; g.nodes.Add(new Vector2(s % W + 0.5f, s / W + 0.5f));
                nodeOf[s] = id; visited[s] = true;
                int x = s % W, y = s / W;
                for (int k = 0; k < 8; k++)
                {
                    int xx = x + RX[k], yy = y + RY[k];
                    if (xx < 0 || yy < 0 || xx >= W || yy >= H) continue;
                    int n = yy * W + xx;
                    if (sk[n] && !visited[n] && nodeOf[n] < 0) { Trace(id, n); break; }
                }
            }
            // drop direct duplicates between adjacent node clusters, prune spurs
            for (int pass = 0; pass < 3; pass++)
            {
                var deg = g.Degrees();
                g.edges.RemoveAll(e => e.a != e.b && (deg[e.a] == 1 || deg[e.b] == 1) && e.Length < spurLen + e.width);
            }
            g.edges.RemoveAll(e => e.a == e.b && e.Length < 4f);
            g.RemoveUnusedNodes();
            foreach (var e in g.edges) e.pts = Poly.Simplify(e.pts, 0.7f);
            return g;
        }

        static float MedianWidth(Graph g, float fallback)
        {
            if (g.edges.Count == 0) return fallback;
            var w = new List<float>();
            foreach (var e in g.edges) { int n = Mathf.Max(1, Mathf.RoundToInt(e.Length)); for (int i = 0; i < n; i++) w.Add(e.width); }
            w.Sort();
            return Mathf.Max(1f, w[w.Count / 2]);
        }

        /// donjon draws a disc at every wall corner: pixels much thicker than the wall line.
        static void FindTowers(CityData d, float[] wallDT)
        {
            float half = d.wallWidthPx * 0.5f + 0.5f;
            int W = d.W, H = d.H;
            for (int y = 1; y < H - 1; y++)
                for (int x = 1; x < W - 1; x++)
                {
                    int i = y * W + x; float v = wallDT[i];
                    if (v < half * 1.45f) continue;
                    bool max = true;
                    for (int k = 0; k < 8 && max; k++) if (wallDT[(y + RY[k]) * W + x + RX[k]] > v) max = false;
                    if (!max) continue;
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    bool near = false;
                    for (int t = 0; t < d.towers.Count; t++)
                        if ((new Vector2(d.towers[t].x, d.towers[t].y) - p).magnitude < v * 2f)
                        {
                            if (v > d.towers[t].z) d.towers[t] = new Vector3(p.x, p.y, v);
                            near = true; break;
                        }
                    if (!near) d.towers.Add(new Vector3(p.x, p.y, v));
                }
        }

        static void FindBridges(CityData d, float spacingPx)
        {
            var cands = new List<(Vector2 a, Vector2 b, float len)>();
            float search = Mathf.Max(6f, 14f / d.mpp);
            foreach (var e in d.water.edges)
            {
                float maxRiver = e.width * 2.5f + 4f;
                for (int i = 1; i < e.pts.Count; i++)
                {
                    Vector2 p0 = e.pts[i - 1], p1 = e.pts[i];
                    float l = (p1 - p0).magnitude; if (l < 0.01f) continue;
                    var dir = (p1 - p0) / l; var n = new Vector2(-dir.y, dir.x);
                    for (float s = 0; s < l; s += 2f)
                    {
                        var p = p0 + dir * s;
                        if (!d.crop.Contains(new Vector2Int((int)p.x, (int)p.y))) continue;
                        if (Probe(d, p, n, maxRiver, search, out var ra) && Probe(d, p, -n, maxRiver, search, out var rb))
                            cands.Add((ra, rb, (ra - rb).magnitude));
                    }
                }
            }
            cands.Sort((x, y) => x.len.CompareTo(y.len));
            foreach (var c in cands)
            {
                var mid = (c.a + c.b) * 0.5f;
                bool ok = true;
                foreach (var b in d.bridges) if (((b.a + b.b) * 0.5f - mid).magnitude < spacingPx) { ok = false; break; }
                if (ok) d.bridges.Add((c.a, c.b));
            }
        }

        /// From a river centre point: walk out of the water, then look for a street pixel a little further.
        static bool Probe(CityData d, Vector2 p, Vector2 n, float maxRiver, float search, out Vector2 road)
        {
            road = default;
            float t = 0f;
            while (t < maxRiver && d.At(p + n * t) == CityClass.Water) t += 0.5f;
            if (t >= maxRiver) return false;
            for (float u = 0f; u < search; u += 0.5f)
            {
                var c = d.At(p + n * (t + u));
                if (c == CityClass.Road) { road = p + n * (t + u + 1f); return true; }
                if (c == CityClass.Water || c == CityClass.Wall) return false;
            }
            return false;
        }

        /// Adds bridge edges, and connects street ends that stop at the town wall to the street on the other side.
        static void ConnectGaps(CityData d)
        {
            var g = d.roads;
            float snap = Mathf.Max(4f, d.roadWidthPx * 2f);
            foreach (var br in d.bridges)
            {
                int a = g.SplitAt(br.a, snap), b = g.SplitAt(br.b, snap);
                if (a < 0 || b < 0 || a == b) continue;
                g.edges.Add(new Graph.Edge { a = a, b = b, pts = new List<Vector2> { g.nodes[a], g.nodes[b] }, width = d.roadWidthPx, bridge = true });
            }
            float reach = Mathf.Max(10f, 40f / d.mpp);
            for (int pass = 0; pass < 2; pass++)
            {
                var deg = g.Degrees();
                var comp = g.Components(out _);
                int n0 = g.nodes.Count;
                for (int i = 0; i < n0; i++)
                {
                    if (deg[i] != 1) continue;
                    var p = g.nodes[i];
                    // nearest polyline point of another component, not across water
                    float bd = reach; Vector2 bp = default; bool found = false;
                    foreach (var e in g.edges)
                    {
                        if (comp[e.a] == comp[i]) continue;
                        foreach (var q in e.pts)
                        {
                            float dd = (q - p).magnitude;
                            if (dd < bd && !CrossesWater(d, p, q)) { bd = dd; bp = q; found = true; }
                        }
                    }
                    if (!found) continue;
                    int j = g.SplitAt(bp, 0.01f);
                    if (j < 0) continue;
                    g.edges.Add(new Graph.Edge { a = i, b = j, pts = new List<Vector2> { g.nodes[i], g.nodes[j] }, width = d.roadWidthPx, connector = true });
                    comp = g.Components(out _);
                    deg = g.Degrees();
                }
            }
        }

        static bool CrossesWater(CityData d, Vector2 a, Vector2 b)
        {
            float l = (b - a).magnitude;
            for (float s = 0; s <= l; s += 0.5f) if (d.At(Vector2.Lerp(a, b, s / Mathf.Max(l, 1e-4f))) == CityClass.Water) return true;
            return false;
        }

        static void PickStartAndDestination(CityData d, AnalysisParams prm)
        {
            var g = d.roads;
            if (g.nodes.Count == 0) return;
            var comp = g.Components(out int nc);
            var len = new float[nc];
            foreach (var e in g.edges) len[comp[e.a]] += e.Length;
            int main = 0; for (int i = 1; i < nc; i++) if (len[i] > len[main]) main = i;
            // only nodes in town (next to a block)
            var cand = new List<int>();
            for (int i = 0; i < g.nodes.Count; i++)
            {
                if (comp[i] != main) continue;
                var p = g.nodes[i];
                if (!d.crop.Contains(new Vector2Int((int)p.x, (int)p.y))) continue;
                bool nearBlock = false;
                int r = Mathf.CeilToInt(d.roadWidthPx * 1.5f + 2);
                for (int dy = -r; dy <= r && !nearBlock; dy += 2)
                    for (int dx = -r; dx <= r && !nearBlock; dx += 2)
                        if (d.BlockAt(p + new Vector2(dx, dy)) >= 0) nearBlock = true;
                if (nearBlock) cand.Add(i);
            }
            // inside the town wall (the playable area), well away from it: not on the street along the viaduct, never in a wall corner
            {
                var wp = new List<Vector2>(); foreach (var we in d.walls.edges) wp.AddRange(we.pts);
                if (wp.Count >= 3)
                {
                    var hull = Poly.ConvexHull(wp); if (Poly.SignedArea(hull) < 0f) hull.Reverse();
                    float inset = prm.startWallInset / Mathf.Max(0.01f, d.mpp);
                    var inside = cand.FindAll(i => Poly.InConvex(hull, g.nodes[i], -inset));
                    if (inside.Count >= 2) cand = inside;
                }
            }
            // inside the built city, not on its outskirts: at least 30% built-up (blocks/buildings) within ~40 m
            {
                int R = Mathf.Max(4, Mathf.RoundToInt(40f / Mathf.Max(0.01f, d.mpp)));
                var dense = new List<int>();
                foreach (int i in cand)
                {
                    var p = g.nodes[i]; int hit = 0, tot = 0;
                    for (int dy = -R; dy <= R; dy += Mathf.Max(1, R / 7))
                        for (int dx = -R; dx <= R; dx += Mathf.Max(1, R / 7))
                        {
                            if (dx * dx + dy * dy > R * R) continue;
                            var q = p + new Vector2(dx, dy); tot++;
                            if (d.BlockAt(q) >= 0 || d.At(q) == CityClass.Building) hit++;
                        }
                    if (tot > 0 && hit >= tot * 0.3f) dense.Add(i);
                }
                if (dense.Count >= 2) cand = dense;
            }
            if (cand.Count < 2) { foreach (var i in Enumerable(g.nodes.Count)) if (comp[i] == main) cand.Add(i); }
            if (cand.Count < 2) return;
            int Nearest(Vector2 p) { int b = cand[0]; float bd = float.MaxValue; foreach (int i in cand) { float dd = (g.nodes[i] - p).sqrMagnitude; if (dd < bd) { bd = dd; b = i; } } return b; }
            int Farthest(float[] dist) { int b = cand[0]; float bd = -1; foreach (int i in cand) if (!float.IsInfinity(dist[i]) && dist[i] > bd) { bd = dist[i]; b = i; } return b; }

            int s, t;
            bool hasS = prm.startPixel.x >= 0, hasT = prm.destinationPixel.x >= 0;
            if (hasS && hasT) { s = Nearest(prm.startPixel); t = Nearest(prm.destinationPixel); }
            else if (hasS) { s = Nearest(prm.startPixel); t = Farthest(g.Distances(s)); }
            else if (hasT) { t = Nearest(prm.destinationPixel); s = Farthest(g.Distances(t)); }
            else
            {
                var c = Vector2.zero; foreach (int i in cand) c += g.nodes[i]; c /= cand.Count;
                int a = Nearest(c);
                s = Farthest(g.Distances(a));
                var ds = g.Distances(s);
                t = Farthest(ds);
                if (prm.targetRoutePx > 0f)
                {
                    // too short from here: start from the far end instead (double sweep ~ the town's longest route)
                    if (ds[t] < prm.targetRoutePx * 0.97f) { int s2 = t; var d2 = g.Distances(s2); int t2 = Farthest(d2); if (d2[t2] > ds[t]) { s = s2; ds = d2; t = t2; } }
                    // exact route length: the office goes where the street route from the start is closest to the target;
                    // among routes within 3 % of it, the one farthest away as the crow flies (no doubling back)
                    int best = -1; float bestErr = float.MaxValue, bestStraight = -1f;
                    foreach (int i in cand)
                    {
                        if (float.IsInfinity(ds[i])) continue;
                        float err = Mathf.Abs(ds[i] - prm.targetRoutePx), straight = (g.nodes[i] - g.nodes[s]).magnitude;
                        bool okI = err <= prm.targetRoutePx * 0.03f, okB = bestErr <= prm.targetRoutePx * 0.03f;
                        if (best < 0 || (okI && (!okB || straight > bestStraight)) || (!okI && !okB && err < bestErr)) { best = i; bestErr = err; bestStraight = straight; }
                    }
                    if (best >= 0) t = best;
                }
            }
            d.start = g.nodes[s];
            d.destination = g.nodes[t];
        }

        static IEnumerable<int> Enumerable(int n) { for (int i = 0; i < n; i++) yield return i; }

        /// The same monument can be found as a block and as a building blob: keep one.
        static void AddMonument(CityData d, Vector3 m)
        {
            foreach (var o in d.monuments)
                if (((Vector2)o - (Vector2)m).sqrMagnitude < Mathf.Pow(Mathf.Max(4f, Mathf.Max(o.z, m.z)), 2f)) return;
            d.monuments.Add(m);
        }
    }
}

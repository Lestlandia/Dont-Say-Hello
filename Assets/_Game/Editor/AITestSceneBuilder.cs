using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DontSayHello.EditorTools
{
    /// Menu: Don't Say Hello > Build AI Test Scene
    /// A 3x3 grid of city blocks with dead-end alleys (AlleySpawnPoints), the real corner (park fence + gate
    /// pillars, stalker frozen there, zebra crossing, ramp up to a raised lane with parked cars), and a safe door.
    public static partial class TestSceneBuilder
    {
        const string AIScenePath = "Assets/_Game/Scenes/AITestScene.unity";
        const float Spacing = 40f;   // street centre to street centre
        const float BlockInset = 5f; // street centre to building line
        const float BlockSize = 30f;

        static Material mFacadeAI, mFence, mCar, mStone, mSafeDoor, mZebra;

        enum Side { None, South, North, West, East }

        [MenuItem("Don't Say Hello/Build AI Test Scene", priority = 1)]
        public static void BuildAIFromMenu()
        {
            if (File.Exists(AIScenePath) &&
                !EditorUtility.DisplayDialog("Build AI Test Scene", $"{AIScenePath} already exists. Rebuild and overwrite it?", "Rebuild", "Cancel"))
                return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildAI();
        }

        public static void BuildAI()
        {
            EnsureFolder(MatDir); EnsureFolder(TexDir); EnsureFolder("Assets/_Game/Scenes");
            MakeMaterials();
            MakeAIMaterials();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            MeshDir = MatDir + "/Meshes_AI";
            meshCache.Clear();
            AssetDatabase.DeleteAsset(MeshDir);
            EnsureFolder(MeshDir);

            SetupEnvironment();
            var city = Group("City");

            // Ground: asphalt everywhere, blocks get raised sidewalks
            Tiles("Road", city, -4f, 3 * Spacing + 4f, -4f, 3 * Spacing + 4f, 0f, mAsphalt);
            Perimeter(city);
            ZebraAndLaneMarks(city);

            // Alley side per block (pairs face each other across a street, for 'Crossing' encounters)
            var sides = new Dictionary<Vector2Int, Side>
            {
                { new Vector2Int(0, 1), Side.East }, { new Vector2Int(1, 1), Side.West },
                { new Vector2Int(1, 2), Side.East }, { new Vector2Int(2, 2), Side.West },
                { new Vector2Int(2, 0), Side.North }, { new Vector2Int(2, 1), Side.South },
                { new Vector2Int(0, 2), Side.South },
            };
            var points = new Dictionary<Vector2Int, AlleySpawnPoint>();
            var rng = new System.Random(77);
            var spawnRng = new System.Random(4242);   // separate, so the buildings stay the same
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    var key = new Vector2Int(i, j);
                    var b = Group($"Block {i},{j}", city);
                    float x0 = i * Spacing + BlockInset, z0 = j * Spacing + BlockInset;
                    SidewalkRing(b, x0, z0);
                    if (i == 0 && j == 0) { BuildPark(b, x0, z0); continue; }
                    if (i == 1 && j == 0) { BuildRaisedLaneBlock(b, x0, z0, rng); ExtraSpawnPoints(b, key, x0, z0, Side.None, spawnRng, true); continue; }
                    sides.TryGetValue(key, out var side);
                    var pt = BuildBlock(b, x0, z0, side, rng);
                    if (pt != null) points[key] = pt;
                    ExtraSpawnPoints(b, key, x0, z0, side, spawnRng, false);
                }
            Pair(points, new Vector2Int(0, 1), new Vector2Int(1, 1));
            Pair(points, new Vector2Int(1, 2), new Vector2Int(2, 2));
            Pair(points, new Vector2Int(2, 0), new Vector2Int(2, 1));

            StreetLamps(city);
            // one cigarette machine: east face of block (1,1), near its south corner (model is built at runtime)
            CigaretteMachine.Create(new Vector3(BlockInset + Spacing + BlockSize, 0.15f, Spacing + BlockInset + 3f), Quaternion.LookRotation(Vector3.right), city);
            var safe = SafeDoor(city);

            // Player
            var player = BuildPlayer(new Vector3(36f, 0.3f, 7f), 0f);
            var checkpoint = new GameObject("Checkpoint (respawn)");
            checkpoint.transform.SetPositionAndRotation(new Vector3(36f, 0.3f, 7f), Quaternion.identity);

            // Stalker + AI
            var stalkerGO = new GameObject("Stalker");
            stalkerGO.transform.position = new Vector3(36.1f, 0.15f, 33.6f);
            stalkerGO.AddComponent<StalkerBillboard>();
            var ai = stalkerGO.AddComponent<StalkerAI>();
            ai.checkpoint = checkpoint.transform;

            var scripted = new GameObject("Scripted Encounter (the corner)");
            scripted.transform.position = new Vector3(36.1f, 0.15f, 33.6f);
            scripted.AddComponent<ScriptedEncounter>().stalker = ai;

            var director = new GameObject("Stalker Director");
            director.AddComponent<StalkerDirector>().stalker = ai;

            var baker = new GameObject("NavMesh (runtime bake)");
            var nb = baker.AddComponent<NavMeshRuntimeBaker>();
            nb.bounds = new Bounds(new Vector3(60f, 5f, 60f), new Vector3(150f, 30f, 150f));

            var hud = new GameObject("HUD");
            hud.AddComponent<HUD>().showDebug = true;
            var snow = new GameObject("Snow");
            var sf = snow.AddComponent<SnowFollower>();
            sf.material = MakeSnowMaterial();
            sf.target = player.transform;

            // Phone: the grid on the map, route to the safe door
            var map = player.GetComponentInChildren<PhoneMap>();
            var streets = new List<Vector4>();
            for (int k = 0; k <= 3; k++)
            {
                streets.Add(new Vector4(k * Spacing, -3f, k * Spacing, 3 * Spacing + 3f));
                streets.Add(new Vector4(-3f, k * Spacing, 3 * Spacing + 3f, k * Spacing));
            }
            map.player = player.transform;
            map.streets = streets.ToArray();
            map.destination = safe;

            Sign(city, new Vector3(37.6f, 0f, 11f), 0f,
                "AI TEST\nWalk north. Someone is on the corner.\nCross the zebra, go up the ramp.\nReach the SAFE door. ^ = console");

            MarkStaticGeometry(city);
            EditorSceneManager.SaveScene(scene, AIScenePath);
            AddToBuildSettings(AIScenePath);
            AssetDatabase.SaveAssets();
            Selection.activeGameObject = player;
            Debug.Log($"[TestSceneBuilder] Built {AIScenePath}. Press Play to test.");
        }

        // ------------------------------------------------------------------ blocks

        static void SidewalkRing(Transform parent, float x0, float z0)
        {
            float x1 = x0 + BlockSize, z1 = z0 + BlockSize, w = 1.5f;
            Tiles("Sidewalk", parent, x0 - w, x1 + w, z0 - w, z1 + w, 0.15f, mSidewalk);
            Box("Curb S", parent, new Vector3((x0 + x1) / 2, 0.075f, z0 - w), new Vector3(BlockSize + 2 * w, 0.15f, 0.12f), mCurb);
            Box("Curb N", parent, new Vector3((x0 + x1) / 2, 0.075f, z1 + w), new Vector3(BlockSize + 2 * w, 0.15f, 0.12f), mCurb);
            Box("Curb W", parent, new Vector3(x0 - w, 0.075f, (z0 + z1) / 2), new Vector3(0.12f, 0.15f, BlockSize + 2 * w), mCurb);
            Box("Curb E", parent, new Vector3(x1 + w, 0.075f, (z0 + z1) / 2), new Vector3(0.12f, 0.15f, BlockSize + 2 * w), mCurb);
        }

        /// Buildings around a dead-end alley entering from `side`. Returns the alley's spawn point.
        static AlleySpawnPoint BuildBlock(Transform parent, float x0, float z0, Side side, System.Random rng)
        {
            const float aw = 3f, depth = 18f, mid = BlockSize / 2f;
            var rects = new List<Rect>();
            if (side == Side.None) rects.Add(new Rect(0, 0, BlockSize, BlockSize));
            else
            {
                // in "alley enters from v=0" coordinates, then rotated
                var local = new[]
                {
                    new Rect(0, 0, mid - aw / 2, BlockSize),
                    new Rect(mid + aw / 2, 0, BlockSize - mid - aw / 2, BlockSize),
                    new Rect(mid - aw / 2, depth, aw, BlockSize - depth),
                };
                foreach (var r in local) rects.Add(Orient(r, side));
            }
            foreach (var r in rects)
            {
                float h = 13f + (float)rng.NextDouble() * 6.4f;
                h = Mathf.Round(h / 3.2f) * 3.2f; // whole storeys
                SubBox("Building", parent, new Vector3(x0 + r.center.x, 0.15f + h / 2, z0 + r.center.y), new Vector3(r.width, h, r.height), mFacadeAI, true, new Vector2(3f, 3.2f));
                Box("Cornice", parent, new Vector3(x0 + r.center.x, 0.15f + h + 0.15f, z0 + r.center.y), new Vector3(r.width + 0.3f, 0.3f, r.height + 0.3f), mRoof, false);
            }
            if (side == Side.None) return null;

            // Spawn point at the alley mouth, Z pointing out to the street
            Vector2 mouthLocal = Orient(new Vector2(mid, 0.6f), side);
            Vector3 outward = side == Side.South ? Vector3.back : side == Side.North ? Vector3.forward : side == Side.West ? Vector3.left : Vector3.right;
            var go = new GameObject($"Alley Spawn ({side})");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(new Vector3(x0 + mouthLocal.x, 0.15f, z0 + mouthLocal.y), Quaternion.LookRotation(outward));
            var pt = go.AddComponent<AlleySpawnPoint>();
            pt.depth = 13f;
            // a bin and some clutter so alleys read as alleys
            Vector2 binLocal = Orient(new Vector2(mid + 0.9f, 6f), side);
            Box("Bin", parent, new Vector3(x0 + binLocal.x, 0.75f, z0 + binLocal.y), new Vector3(0.8f, 1.2f, 0.8f), mMetal);
            return pt;
        }

        /// Performance: static batching for the city's plain geometry (fewer draw calls). The runtime NavMesh is
        /// built from colliders, so it isn't affected. Anything scripted (IInteractable, lights, labels) is left alone.
        static void MarkStaticGeometry(Transform root)
        {
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var go = mf.gameObject;
                if (go.GetComponent<MonoBehaviour>() != null || go.GetComponent<Light>() != null) continue;
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            }
        }

        // ------------------------------------------------------------------ more stalker spawn points

        static readonly Vector3 ScriptedCorner = new Vector3(36.1f, 0.15f, 33.6f), PlayerStart = new Vector3(36f, 0.3f, 7f);

        /// Two dark recessed doorways and two building corners per block (doorways only on faces without the alley).
        static void ExtraSpawnPoints(Transform parent, Vector2Int key, float x0, float z0, Side alley, System.Random rng, bool southOnly)
        {
            float x1 = x0 + BlockSize, z1 = z0 + BlockSize, mid = BlockSize / 2f;
            // doorways
            var faces = new List<Side> { Side.South, Side.North, Side.West, Side.East };
            faces.Remove(alley);
            if (southOnly) faces = new List<Side> { Side.South };
            if (key == new Vector2Int(2, 2)) faces.Remove(Side.South);   // the SAFE door is there
            int doors = 0;
            while (faces.Count > 0 && doors < 2)
            {
                var f = faces[rng.Next(faces.Count)]; faces.Remove(f);
                float off = (rng.Next(2) == 0 ? -1f : 1f) * (6f + (float)rng.NextDouble() * 3f);
                Vector3 at, outward;
                switch (f)
                {
                    case Side.South: at = new Vector3(x0 + mid + off, 0.15f, z0); outward = Vector3.back; break;
                    case Side.North: at = new Vector3(x0 + mid + off, 0.15f, z1); outward = Vector3.forward; break;
                    case Side.West: at = new Vector3(x0, 0.15f, z0 + mid + off); outward = Vector3.left; break;
                    default: at = new Vector3(x1, 0.15f, z0 + mid + off); outward = Vector3.right; break;
                }
                if (Vector3.Distance(at, ScriptedCorner) < 10f || Vector3.Distance(at, PlayerStart) < 12f) continue;
                Doorway(parent, at, outward, $"Doorway Spawn ({f})");
                doors++;
            }
            // corners: hide just behind the corner, step out around it
            var corners = new List<int> { 0, 1, 2, 3 };
            if (southOnly) corners = new List<int> { 0, 1 };
            int made = 0;
            while (corners.Count > 0 && made < 2)
            {
                int c = corners[rng.Next(corners.Count)]; corners.Remove(c);
                float sx = (c & 1) == 1 ? 1f : -1f, sz = (c & 2) == 2 ? 1f : -1f;
                float cx = sx > 0 ? x1 : x0, cz = sz > 0 ? z1 : z0;
                bool alongZ = rng.Next(2) == 0;
                Vector3 pos = alongZ ? new Vector3(cx + sx * 0.8f, 0.15f, cz - sz * 1.6f) : new Vector3(cx - sx * 1.6f, 0.15f, cz + sz * 0.8f);
                Vector3 fwd = alongZ ? new Vector3(0, 0, sz) : new Vector3(sx, 0, 0);
                if (Vector3.Distance(pos, ScriptedCorner) < 10f || Vector3.Distance(pos, PlayerStart) < 12f) continue;
                var go = new GameObject($"Corner Spawn ({(c == 0 ? "SW" : c == 1 ? "SE" : c == 2 ? "NW" : "NE")})");
                go.transform.SetParent(parent, false);
                go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd));
                var sp = go.AddComponent<StalkerSpawnPoint>();
                sp.kind = SpawnKind.Corner; sp.depth = 3f;
                made++;
            }
        }

        /// A dark recessed doorway built in front of the facade (two pillars + lintel + door), with a spawn point in the recess.
        static void Doorway(Transform parent, Vector3 facade, Vector3 outward, string name)
        {
            Vector3 right = Vector3.Cross(Vector3.up, outward);
            bool alongX = Mathf.Abs(outward.z) > 0.5f;   // facade runs along X
            Vector3 c = facade + outward * 0.35f;
            Vector3 pillar = alongX ? new Vector3(0.35f, 3f, 0.7f) : new Vector3(0.7f, 3f, 0.35f);
            Box("Door pillar", parent, c + right * 0.95f + Vector3.up * 1.5f, pillar, mStone);
            Box("Door pillar", parent, c - right * 0.95f + Vector3.up * 1.5f, pillar, mStone);
            Box("Door lintel", parent, c + Vector3.up * 3.15f, alongX ? new Vector3(2.25f, 0.5f, 0.7f) : new Vector3(0.7f, 0.5f, 2.25f), mStone);
            Box("Door", parent, facade + outward * 0.03f + Vector3.up * 1.3f, alongX ? new Vector3(1.5f, 2.6f, 0.06f) : new Vector3(0.06f, 2.6f, 1.5f), mMetal);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(facade + outward * 0.4f, Quaternion.LookRotation(outward));
            var sp = go.AddComponent<StalkerSpawnPoint>();
            sp.kind = SpawnKind.Doorway; sp.depth = 0.35f;
        }

        static Rect Orient(Rect r, Side side)
        {
            Vector2 a = Orient(new Vector2(r.xMin, r.yMin), side), b = Orient(new Vector2(r.xMax, r.yMax), side);
            return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
        }

        /// Maps "alley enters from v=0" block coordinates to the given side.
        static Vector2 Orient(Vector2 p, Side side)
        {
            switch (side)
            {
                case Side.North: return new Vector2(p.x, BlockSize - p.y);
                case Side.West: return new Vector2(p.y, p.x);
                case Side.East: return new Vector2(BlockSize - p.y, p.x);
                default: return p;
            }
        }

        static void Pair(Dictionary<Vector2Int, AlleySpawnPoint> pts, Vector2Int a, Vector2Int b)
        {
            if (pts.TryGetValue(a, out var pa) && pts.TryGetValue(b, out var pb)) { pa.crossTo = pb; pb.crossTo = pa; }
        }

        // ------------------------------------------------------------------ the real corner

        static void BuildPark(Transform parent, float x0, float z0)
        {
            float x1 = x0 + BlockSize, z1 = z0 + BlockSize;
            Tiles("Lawn", parent, x0, x1, z0, z1, 0.16f, mGround);
            // fence (alpha-clipped bars) on all four sides, gate gap closed by darker gate on the east side
            Vector2 fenceUv = new Vector2(1f, 2.2f);
            SubBox("Fence S", parent, new Vector3((x0 + x1) / 2, 1.25f, z0), new Vector3(BlockSize, 2.2f, 0.06f), mFence, true, fenceUv);
            SubBox("Fence N", parent, new Vector3((x0 + x1) / 2, 1.25f, z1), new Vector3(BlockSize, 2.2f, 0.06f), mFence, true, fenceUv);
            SubBox("Fence W", parent, new Vector3(x0, 1.25f, (z0 + z1) / 2), new Vector3(0.06f, 2.2f, BlockSize), mFence, true, fenceUv);
            SubBox("Fence E", parent, new Vector3(x1, 1.25f, (z0 + z1) / 2), new Vector3(0.06f, 2.2f, BlockSize), mFence, true, fenceUv);
            // Fence base wall
            Box("Fence base E", parent, new Vector3(x1, 0.3f, (z0 + z1) / 2), new Vector3(0.4f, 0.3f, BlockSize), mStone);
            Box("Fence base N", parent, new Vector3((x0 + x1) / 2, 0.3f, z1), new Vector3(BlockSize, 0.3f, 0.4f), mStone);
            // Two stone gate pillars on the east side near the corner
            float gz = z1 - 7f;
            Box("Gate Pillar S", parent, new Vector3(x1, 1.45f, gz - 2.2f), new Vector3(0.9f, 2.9f, 0.9f), mStone);
            Box("Gate Pillar N", parent, new Vector3(x1, 1.45f, gz + 2.2f), new Vector3(0.9f, 2.9f, 0.9f), mStone);
            Box("Pillar cap S", parent, new Vector3(x1, 3.0f, gz - 2.2f), new Vector3(1.05f, 0.2f, 1.05f), mStone, false);
            Box("Pillar cap N", parent, new Vector3(x1, 3.0f, gz + 2.2f), new Vector3(1.05f, 0.2f, 1.05f), mStone, false);
            // Trees
            var rng = new System.Random(5);
            for (int k = 0; k < 14; k++)
            {
                float tx = x0 + 3f + (float)rng.NextDouble() * (BlockSize - 6f), tz = z0 + 3f + (float)rng.NextDouble() * (BlockSize - 6f);
                var trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                trunk.name = "Tree trunk"; trunk.transform.SetParent(parent, false);
                trunk.transform.position = new Vector3(tx, 2f, tz); trunk.transform.localScale = new Vector3(0.35f, 2f, 0.35f);
                trunk.GetComponent<MeshRenderer>().sharedMaterial = mWood;
                Box("Tree crown", parent, new Vector3(tx, 5.5f, tz), new Vector3(4f, 3f, 4f), mTreeCache, false);
            }
        }

        static Material mTreeCache;

        /// Block (1,0): buildings in the south part, and along the north edge a ramp up to a raised lane with parked cars.
        static void BuildRaisedLaneBlock(Transform parent, float x0, float z0, System.Random rng)
        {
            float x1 = x0 + BlockSize;
            const float laneH = 2.8f, laneW = 5f, rampLen = 12f;
            // lane runs along the block's north edge: world z [lz, lz + laneW]
            float lz = z0 + BlockSize - laneW, zc = lz + laneW / 2f;

            // Buildings south of the lane
            float bh = 16f;
            SubBox("Building", parent, new Vector3((x0 + x1) / 2, 0.15f + bh / 2, (z0 + lz) / 2), new Vector3(BlockSize, bh, lz - z0), mFacadeAI, true, new Vector2(3f, 3.2f));

            // Ramp up from the west sidewalk
            float rx0 = x0, rx1 = x0 + rampLen;
            var ramp = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ramp.name = "Ramp up"; ramp.transform.SetParent(parent, false);
            float len = Mathf.Sqrt(rampLen * rampLen + laneH * laneH);
            ramp.transform.position = new Vector3((rx0 + rx1) / 2, 0.15f + laneH / 2, zc);
            ramp.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(laneH, rampLen) * Mathf.Rad2Deg);
            ramp.transform.localScale = new Vector3(len / 10f, 1f, laneW / 10f);
            ramp.GetComponent<MeshRenderer>().sharedMaterial = mSidewalk;

            // Raised lane (solid block underneath)
            SubBox("Raised lane", parent, new Vector3((rx1 + x1) / 2, 0.15f + laneH / 2, zc), new Vector3(x1 - rx1, laneH, laneW), mCurb);
            Tiles("Lane surface", parent, rx1, x1, lz, lz + laneW, 0.15f + laneH + 0.005f, mSidewalk);
            // Parapet on the north side, all along ramp + lane
            SubBox("Parapet", parent, new Vector3((x0 + x1) / 2, 0.15f + (laneH + 1f) / 2, lz + laneW + 0.2f), new Vector3(BlockSize, laneH + 1f, 0.4f), mStone);

            // Ramp down at the east end onto the next street
            float dLen = 5.5f;
            var down = GameObject.CreatePrimitive(PrimitiveType.Plane);
            down.name = "Ramp down"; down.transform.SetParent(parent, false);
            float dl = Mathf.Sqrt(dLen * dLen + laneH * laneH);
            down.transform.position = new Vector3(x1 + dLen / 2, 0.15f + laneH / 2, zc);
            down.transform.rotation = Quaternion.Euler(0f, 0f, -Mathf.Atan2(laneH, dLen) * Mathf.Rad2Deg);
            down.transform.localScale = new Vector3(dl / 10f, 1f, laneW / 10f);
            down.GetComponent<MeshRenderer>().sharedMaterial = mSidewalk;

            // Parked cars along the north side of the lane, barrier at the top of the ramp
            float carY = 0.15f + laneH + 0.7f;
            for (int k = 0; k < 3; k++)
            {
                float cx = rx1 + 3f + k * 5.2f;
                Box("Parked car", parent, new Vector3(cx, carY, lz + laneW - 1.1f), new Vector3(4.2f, 1.4f, 1.8f), mCar);
                Box("Car roof", parent, new Vector3(cx - 0.2f, carY + 1f, lz + laneW - 1.1f), new Vector3(2.4f, 0.6f, 1.6f), mCar);
            }
            Box("Barrier post", parent, new Vector3(rx1, 0.15f + laneH + 0.5f, lz + 0.3f), new Vector3(0.15f, 1f, 0.15f), mBorder, false);
            Box("Barrier arm", parent, new Vector3(rx1 + 0.1f, 0.15f + laneH + 1f, lz + laneW / 2), new Vector3(0.08f, 0.08f, laneW - 0.6f), mBorder, false);
            PointLight(parent, "Lane light", new Vector3(x1 - 4f, 0.15f + laneH + 3f, lz + 1f), new Color(1f, 0.6f, 0.25f), 6f, 7f);
        }

        // ------------------------------------------------------------------ street furniture

        static void ZebraAndLaneMarks(Transform parent)
        {
            var g = Group("Markings", parent);
            // Zebra crossing over the street x = 40, just south of the park gate
            for (float x = Spacing - 3f; x <= Spacing + 3.01f; x += 1f)
                Box("Zebra", g, new Vector3(x, 0.012f, 24.5f), new Vector3(0.5f, 0.02f, 3f), mZebra, false);
        }

        static void StreetLamps(Transform parent)
        {
            var g = Group("Street lamps", parent);
            for (int k = 0; k <= 3; k++)
            {
                float c = k * Spacing;
                for (float t = 10f; t < 3 * Spacing; t += 20f)
                {
                    bool east = ((int)(t / 20f) & 1) == 0;
                    if (k == 0) east = true;   // outer streets: only on the city side
                    if (k == 3) east = false;
                    // N-S street at x = c (arm points to the road)
                    Lamp(g, new Vector3(c + (east ? 3.9f : -3.9f), 0.15f, t), east ? -90f : 90f, true);
                    // E-W street at z = c
                    bool north = east;
                    Lamp(g, new Vector3(t, 0.15f, c + (north ? 3.9f : -3.9f)), north ? 180f : 0f, true);
                }
            }
        }

        static void Perimeter(Transform parent)
        {
            var g = Group("Perimeter", parent);
            float far = 3 * Spacing, h = 16f, d = 10f;
            Vector2 uv = new Vector2(3f, 3.2f);
            SubBox("Edge W", g, new Vector3(-3.5f - d / 2, h / 2, far / 2), new Vector3(d, h, far + 2 * d + 7f), mFacadeAI, true, uv);
            SubBox("Edge E", g, new Vector3(far + 3.5f + d / 2, h / 2, far / 2), new Vector3(d, h, far + 2 * d + 7f), mFacadeAI, true, uv);
            SubBox("Edge S", g, new Vector3(far / 2, h / 2, -3.5f - d / 2), new Vector3(far + 7f, h, d), mFacadeAI, true, uv);
            SubBox("Edge N", g, new Vector3(far / 2, h / 2, far + 3.5f + d / 2), new Vector3(far + 7f, h, d), mFacadeAI, true, uv);
        }

        static Transform SafeDoor(Transform parent)
        {
            var g = Group("SAFE door", parent);
            // On the south face of block (2,2), facing the street z = 80
            float x = 2 * Spacing + BlockInset + 15f, z = 2 * Spacing + BlockInset;
            Box("Safe Door", g, new Vector3(x, 1.2f, z - 0.05f), new Vector3(1.2f, 2.2f, 0.12f), mSafeDoor);
            Label(g, "SAFE", new Vector3(x, 2.7f, z - 0.15f), 0f, 0.35f);
            PointLight(g, "Door light", new Vector3(x, 2.9f, z - 1f), new Color(0.6f, 1f, 0.7f), 4f, 6f);
            var zone = new GameObject("Safe Zone");
            zone.transform.SetParent(g, false);
            zone.transform.position = new Vector3(x, 1.5f, z - 1.6f);
            var bc = zone.AddComponent<BoxCollider>();
            bc.isTrigger = true; bc.size = new Vector3(3f, 3f, 3f);
            zone.AddComponent<SafeZone>();
            var target = new GameObject("Safe Door (phone destination)");
            target.transform.SetParent(g, false);
            target.transform.position = new Vector3(x, 0.15f, z - 1.6f);
            return target.transform;
        }

        // ------------------------------------------------------------------ materials

        static void MakeAIMaterials()
        {
            var shader = Shader.Find("DontSayHello/PS1 Lit");
            var facade = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/Facade.asset");
            mFacadeAI = Mat("Facade (world UV)", shader, facade, Color.white, Vector2.one, null, BigFaceAffine);
            mFence = Mat("Park Fence", shader, Tex("FenceBars", FenceTex()), new Color(0.12f, 0.13f, 0.12f), Vector2.one, null, 0.3f);
            mFence.SetFloat("_AlphaClip", 1f);
            mFence.SetFloat("_Cull", 0f);
            mCar = Mat("Parked Car", shader, Tex("Car", NoiseTex(new Color(0.16f, 0.2f, 0.26f), 0.03f, 41, false)), Color.white, Vector2.one);
            mStone = Mat("Stone", shader, Tex("Stone", NoiseTex(new Color(0.66f, 0.64f, 0.58f), 0.05f, 43, true)), Color.white, Vector2.one);
            mSafeDoor = Mat("Safe Door", shader, Tex("SafeDoor", PlankTex(new Color(0.15f, 0.35f, 0.2f))), Color.white, Vector2.one, new Color(0.02f, 0.08f, 0.03f));
            mZebra = Mat("Zebra", shader, null, new Color(0.8f, 0.8f, 0.78f), Vector2.one);
            mTreeCache = Mat("Tree Crown", shader, Tex("TreeCrown", NoiseTex(new Color(0.07f, 0.11f, 0.07f), 0.05f, 47, true)), Color.white, Vector2.one);
            EditorUtility.SetDirty(mFence);
        }

        static Texture2D FenceTex()
        {
            var t = NewTex();
            var px = new Color[T * T];
            for (int y = 0; y < T; y++)
                for (int x = 0; x < T; x++)
                {
                    bool bar = (x % 16) < 3;
                    bool rail = (y > 54 && y < 59) || (y > 6 && y < 10);
                    bool spike = (x % 16) < 3 && y >= 59;
                    float a = bar || rail || spike ? 1f : 0f;
                    px[y * T + x] = new Color(0.6f, 0.62f, 0.6f, a);
                }
            t.SetPixels(px); t.Apply();
            return t;
        }
    }
}

using System.Collections.Generic;
using System.IO;
using DontSayHello;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace DontSayHello.EditorTools
{
    /// Menu: Don't Say Hello > Build Test Scene
    /// Generates Assets/_Game/Scenes/TestScene.unity from primitives: a foggy night street with orange
    /// sodium lamps and one station per mechanic. Re-run it any time to rebuild the scene.
    /// Placeholder textures/materials go to Assets/_Game/Materials/TestScene/.
    public static partial class TestSceneBuilder
    {
        const string ScenePath = "Assets/_Game/Scenes/TestScene.unity";
        const string MatDir = "Assets/_Game/Materials/TestScene";
        const string TexDir = MatDir + "/Textures";
        static string MeshDir = MatDir + "/Meshes";
        static readonly Dictionary<string, Mesh> meshCache = new Dictionary<string, Mesh>();

        static readonly Color Sodium = new Color(1f, 0.6f, 0.25f);

        // Materials
        static Material mAsphalt, mSidewalk, mCurb, mGround, mFacadeA, mFacadeB, mRoof, mPlaster, mWood, mWoodLight,
            mDoor, mMetal, mLampHead, mLaneLine, mSignBoard, mPack, mBorder;


        [MenuItem("Don't Say Hello/Build Test Scene", priority = 0)]
        public static void BuildFromMenu()
        {
            if (File.Exists(ScenePath) &&
                !EditorUtility.DisplayDialog("Build Test Scene", $"{ScenePath} already exists. Rebuild and overwrite it?", "Rebuild", "Cancel"))
                return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Build();
        }

        /// Entry point for batch mode: Unity -batchmode -executeMethod DontSayHello.EditorTools.TestSceneBuilder.Build -quit
        public static void Build()
        {
            EnsureFolder(MatDir);
            EnsureFolder(TexDir);
            EnsureFolder("Assets/_Game/Scenes");
            MakeMaterials();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            MeshDir = MatDir + "/Meshes";
            // Fresh subdivided meshes every build (old scene is closed now, nothing references them)
            meshCache.Clear();
            AssetDatabase.DeleteAsset(MeshDir);
            EnsureFolder(MeshDir);

            SetupEnvironment();
            BuildStreet();
            var player = BuildPlayer(new Vector3(5.5f, 0.3f, -6f), 0f);
            BuildStationMovement();
            BuildStationStealth();
            BuildStationSmoking();
            BuildStationLampDark();
            BuildStationStalker(160f);
            BuildStationPhone(player, 192f);
            BuildReservedPlot("G", "CHASE LANE", "coming later", 224f);

            var hud = new GameObject("HUD");
            hud.AddComponent<HUD>();

            var snow = new GameObject("Snow");
            var sf = snow.AddComponent<SnowFollower>();
            sf.material = MakeSnowMaterial();
            sf.target = player.transform;

            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuildSettings(ScenePath);
            AssetDatabase.SaveAssets();
            Selection.activeGameObject = player;
            Debug.Log($"[TestSceneBuilder] Built {ScenePath}. Press Play to test.");
        }

        // ------------------------------------------------------------------ environment

        static void SetupEnvironment()
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = false; // PS1 Lit does its own fog (PS1Camera)
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.17f, 0.14f, 0.12f);

            var moon = new GameObject("Moonlight (dim)");
            var l = moon.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = new Color(0.55f, 0.6f, 0.75f);
            l.intensity = 0.08f;
            l.shadows = LightShadows.None;
            moon.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }

        static void BuildStreet()
        {
            var street = Group("Street");
            const float z0 = -20f, z1 = 260f;

            Tiles("Road", street, -4f, 4f, z0, z1, 0f, mAsphalt);
            Tiles("Sidewalk R", street, 4f, 7f, z0, z1, 0.15f, mSidewalk);
            Tiles("Sidewalk L", street, -7f, -4f, z0, z1, 0.15f, mSidewalk);
            Box("Curb R", street, new Vector3(4.05f, 0.075f, (z0 + z1) / 2), new Vector3(0.1f, 0.15f, z1 - z0), mCurb);
            Box("Curb L", street, new Vector3(-4.05f, 0.075f, (z0 + z1) / 2), new Vector3(0.1f, 0.15f, z1 - z0), mCurb);
            Tiles("Ground", street, 7f, 32f, z0, z1, 0f, mGround);
            Box("Step down R", street, new Vector3(7.05f, 0.075f, (z0 + z1) / 2), new Vector3(0.1f, 0.15f, z1 - z0), mCurb);

            // Lane markings (dashed centre line)
            for (float z = z0; z < z1; z += 6f)
                Box("Dash", street, new Vector3(0f, 0.012f, z), new Vector3(0.15f, 0.02f, 3f), mLaneLine, false);

            // Facades: left side continuous, right side at the back + between stations
            var rng = new System.Random(1234);
            Facades(street, -17f, -7f, z0, z1, rng);
            Facades(street, 32f, 42f, z0, z1, rng);
            var gaps = new[] { (55f, 63f), (92f, 99f), (113f, 120f), (142f, 148f), (173f, 180f), (205f, 212f), (236f, 260f), (z0, 0f) };
            foreach (var (a, b) in gaps) Facades(street, 8f, 31f, a, b, rng);

            // Sodium street lamps along the right sidewalk, each with a LightZone
            for (float z = 0f; z <= 240f; z += 30f)
                Lamp(street, new Vector3(6.3f, 0.15f, z), -90f, true);
            // and a few on the left (no gameplay zone needed there, but keep them consistent)
            for (float z = 15f; z <= 240f; z += 30f)
                Lamp(street, new Vector3(-6.3f, 0.15f, z), 90f, true);
        }

        // ------------------------------------------------------------------ stations

        static void BuildStationMovement()
        {
            var g = Group("A Movement");
            Sign(g, new Vector3(8.5f, 0f, 4f), 90f,
                "A  MOVEMENT\nWalk (WASD)  Sprint (Shift)\nCreep (C / Ctrl)\n40 m sprint lane ->");

            // 40 m running lane
            const float x = 14f, zs = 10f, ze = 50f;
            Box("Lane", g, new Vector3(x, 0.01f, (zs + ze) / 2), new Vector3(2.4f, 0.02f, ze - zs), mSidewalk, false);
            Box("Lane edge L", g, new Vector3(x - 1.25f, 0.015f, (zs + ze) / 2), new Vector3(0.1f, 0.03f, ze - zs), mLaneLine, false);
            Box("Lane edge R", g, new Vector3(x + 1.25f, 0.015f, (zs + ze) / 2), new Vector3(0.1f, 0.03f, ze - zs), mLaneLine, false);
            for (int m = 0; m <= 40; m += 10)
            {
                float z = zs + m;
                Box($"Line {m} m", g, new Vector3(x, 0.016f, z), new Vector3(2.4f, 0.03f, 0.12f), mLaneLine, false);
                Box($"Post {m} m", g, new Vector3(x - 1.8f, 0.6f, z), new Vector3(0.1f, 1.2f, 0.1f), mMetal);
                Label(g, $"{m} m", new Vector3(x - 1.8f, 1.45f, z), 0f, 0.3f);
            }
        }

        static void BuildStationStealth()
        {
            var g = Group("B Stealth");
            Sign(g, new Vector3(8.5f, 0f, 73.5f), 90f,
                "B  STEALTH\nThe caretaker hears your steps.\nCreep = quiet. Watch the creaky board!\n^ console: hud = noise values");

            // Corridor running +X from the sidewalk, z centre 77
            const float zc = 77f, half = 0.75f, x0 = 8.5f, x1 = 24f, h = 3.0f; // 1.5 m wide Altbau corridor
            float len = x1 - x0, xm = (x0 + x1) / 2;
            SubBox("Floor", g, new Vector3(xm, 0.01f, zc), new Vector3(len, 0.02f, half * 2), mWood);
            SubBox("Wall S", g, new Vector3(xm, h / 2, zc - half - 0.1f), new Vector3(len, h, 0.2f), mPlaster);
            SubBox("Wall N", g, new Vector3(xm, h / 2, zc + half + 0.1f), new Vector3(len, h, 0.2f), mPlaster);
            SubBox("Wall End", g, new Vector3(x1 + 0.1f, h / 2, zc), new Vector3(0.2f, h, half * 2 + 0.4f), mPlaster);
            SubBox("Ceiling", g, new Vector3(xm, h + 0.1f, zc), new Vector3(len + 0.2f, 0.2f, half * 2 + 0.4f), mRoof);
            PointLight(g, "Corridor light 1", new Vector3(12f, 2.7f, zc), Sodium, 3f, 5f);
            PointLight(g, "Corridor light 2", new Vector3(21f, 2.7f, zc), Sodium * 0.8f, 2f, 4f);

            // Reset point at the corridor entrance, facing in
            var reset = new GameObject("Reset Point (corridor start)");
            reset.transform.SetParent(g, false);
            reset.transform.SetPositionAndRotation(new Vector3(9.5f, 0.3f, zc), Quaternion.Euler(0f, 90f, 0f));

            // Creaky board
            Box("Creaky board (visual)", g, new Vector3(14.5f, 0.03f, zc), new Vector3(0.9f, 0.03f, half * 2), mWoodLight, false);
            var creak = new GameObject("Creaky Board");
            creak.transform.SetParent(g, false);
            creak.transform.position = new Vector3(14.5f, 0.5f, zc);
            var bc = creak.AddComponent<BoxCollider>();
            bc.isTrigger = true;
            bc.size = new Vector3(0.9f, 1f, half * 2);
            creak.AddComponent<CreakyBoard>();

            // Caretakers door in the north wall + room behind it
            const float doorX = 19f;
            Box("Caretakers Door", g, new Vector3(doorX, 1.05f, zc + half - 0.02f), new Vector3(1.0f, 2.1f, 0.08f), mDoor);
            Box("Door knob", g, new Vector3(doorX + 0.35f, 1.0f, zc + half - 0.08f), new Vector3(0.06f, 0.06f, 0.06f), mMetal, false);
            Label(g, "Caretakers", new Vector3(doorX, 1.75f, zc + half - 0.07f), 0f, 0.14f);

            float rz0 = zc + half + 0.2f, rz1 = rz0 + 4f;
            SubBox("Room W", g, new Vector3(16.9f, h / 2, (rz0 + rz1) / 2), new Vector3(0.2f, h, 4f), mPlaster);
            SubBox("Room E", g, new Vector3(22.1f, h / 2, (rz0 + rz1) / 2), new Vector3(0.2f, h, 4f), mPlaster);
            SubBox("Room N", g, new Vector3(19.5f, h / 2, rz1 + 0.1f), new Vector3(5.4f, h, 0.2f), mPlaster);
            SubBox("Room roof", g, new Vector3(19.5f, h + 0.1f, (rz0 + rz1) / 2), new Vector3(5.4f, 0.2f, 4.2f), mRoof);

            var listenerGO = new GameObject("Caretaker (NoiseListener)");
            listenerGO.transform.SetParent(g, false);
            listenerGO.transform.position = new Vector3(19.5f, 1.2f, rz0 + 2f);
            var listener = listenerGO.AddComponent<NoiseListener>();
            listener.resetPoint = reset.transform;
        }

        static void BuildStationSmoking()
        {
            var g = Group("C Smoking");
            Sign(g, new Vector3(8.5f, 0f, 102f), 90f,
                "C  SMOKING\n[F] smoke (~8 s, slow, no sprint)\n[E] take cigarettes\nRaises sanity");

            // Bench facing the road (-X)
            var bench = Group("Bench", g);
            bench.position = new Vector3(11.5f, 0f, 106f);
            bench.rotation = Quaternion.Euler(0f, -90f, 0f);
            Box("Seat", bench, new Vector3(0f, 0.45f, 0f), new Vector3(1.8f, 0.08f, 0.45f), mWood, true, true);
            Box("Back", bench, new Vector3(0f, 0.8f, 0.22f), new Vector3(1.8f, 0.4f, 0.06f), mWood, true, true);
            Box("Leg L", bench, new Vector3(-0.8f, 0.22f, 0f), new Vector3(0.08f, 0.44f, 0.4f), mMetal, true, true);
            Box("Leg R", bench, new Vector3(0.8f, 0.22f, 0f), new Vector3(0.08f, 0.44f, 0.4f), mMetal, true, true);
            Box("Ashtray bin", g, new Vector3(11.5f, 0.45f, 104.4f), new Vector3(0.35f, 0.9f, 0.35f), mMetal);

            var pack = Box("Cigarette Pack", g, new Vector3(11.4f, 0.55f, 106.5f), new Vector3(0.18f, 0.1f, 0.12f), mPack);
            pack.AddComponent<CigarettePack>();
        }

        static void BuildStationLampDark()
        {
            var g = Group("D Lamp vs Dark");
            Sign(g, new Vector3(8.5f, 0f, 124f), 90f,
                "D  LIGHT / DARK\nUnder the lamp: sanity slowly rises\nIn the dark (back): sanity drops\nLow sanity = glitch");

            Lamp(g, new Vector3(12f, 0f, 132f), -90f, true);

            // Dark patch, far from the lamps
            var dark = new GameObject("Dark Zone");
            dark.transform.SetParent(g, false);
            dark.transform.position = new Vector3(27f, 1.5f, 132f);
            var col = dark.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(8f, 3f, 12f);
            var dz = dark.AddComponent<DarkZone>();
            dz.ratePerSecond = -1.5f;
            // Low border so you can see where the dark patch is
            Border(g, 23f, 31f, 126f, 138f, mBorder);
            Label(g, "DARK", new Vector3(22.9f, 0.6f, 132f), 90f, 0.25f);
        }

        static void BuildStationStalker(float zc)
        {
            var g = Group("E Stalker (look test)");
            Sign(g, new Vector3(8.5f, 0f, zc - 8f), 90f,
                "E  STALKER\nShadow person look test\n(AI comes later)");
            Border(g, 10f, 30f, zc - 10f, zc + 10f, mBorder);
            // He stands under a lamp at the back of the plot. Lamps don't light him: he stays pitch black.
            Lamp(g, new Vector3(21f, 0f, zc + 4f), -90f, false);
            var stalker = new GameObject("Stalker (shadow person)");
            stalker.transform.SetParent(g, false);
            stalker.transform.position = new Vector3(20f, 0f, zc + 4f);
            stalker.AddComponent<StalkerBillboard>();
        }

        static void BuildStationPhone(GameObject player, float zc)
        {
            var g = Group("F Phone navigation");
            Sign(g, new Vector3(8.5f, 0f, zc - 8f), 90f,
                "F  PHONE\n[Tab] raise / lower phone\nWalk to the pin. [R] test 'Recalculating'");
            Border(g, 10f, 30f, zc - 10f, zc + 10f, mBorder);

            // Small block grid of "streets" (paint lines on the ground + the same lines on the phone map)
            var streets = new List<Vector4> { new Vector4(0f, -20f, 0f, 260f) }; // the main road
            for (float x = 10f; x <= 30f; x += 10f)
            {
                streets.Add(new Vector4(x, zc - 10f, x, zc + 10f));
                Box("Grid street", g, new Vector3(x, 0.012f, zc), new Vector3(0.5f, 0.02f, 20f), mLaneLine, false);
            }
            for (float z = zc - 10f; z <= zc + 10f; z += 10f)
            {
                streets.Add(new Vector4(10f, z, 30f, z));
                Box("Grid street", g, new Vector3(20f, 0.012f, z), new Vector3(20f, 0.02f, 0.5f), mLaneLine, false);
            }
            streets.Add(new Vector4(4f, zc - 10f, 10f, zc - 10f)); // link to the sidewalk

            var pin = new GameObject("Phone Destination (pin)");
            pin.transform.SetParent(g, false);
            pin.transform.position = new Vector3(30f, 0f, zc + 10f);
            Box("Pin marker", g, new Vector3(30f, 1f, zc + 10f), new Vector3(0.15f, 2f, 0.15f), mBorder, false);

            var map = player.GetComponentInChildren<PhoneMap>();
            map.player = player.transform;
            map.destination = pin.transform;
            map.streets = streets.ToArray();
        }

        static void BuildReservedPlot(string letter, string title, string sub, float zc)
        {
            var g = Group($"{letter} {title} (reserved)");
            Sign(g, new Vector3(8.5f, 0f, zc - 8f), 90f, $"{letter}  {title}\n{sub}");
            Border(g, 10f, 30f, zc - 10f, zc + 10f, mBorder);
        }

        // ------------------------------------------------------------------ player

        static GameObject BuildPlayer(Vector3 pos, float yaw)
        {
            var player = new GameObject("Player");
            player.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            var cc = player.AddComponent<CharacterController>();
            cc.height = 1.8f;
            cc.center = new Vector3(0f, 0.9f, 0f);
            cc.radius = 0.35f;
            cc.stepOffset = 0.35f;
            cc.slopeLimit = 45f;
            player.AddComponent<PlayerController>();
            player.AddComponent<Stamina>();
            player.AddComponent<Sanity>();
            player.AddComponent<Smoking>();
            player.AddComponent<NoiseEmitter>();
            player.AddComponent<Interactor>();

            var camGO = new GameObject("Camera");
            camGO.transform.SetParent(player.transform, false);
            camGO.transform.localPosition = new Vector3(0f, 1.7f, 0f);
            var cam = camGO.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 80f;
            cam.fieldOfView = 62f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black; // pure black sky
            camGO.AddComponent<AudioListener>();
            camGO.AddComponent<PS1Camera>();
            camGO.AddComponent<SanityGlitch>();
            camGO.AddComponent<JumpscareFX>();
            camGO.AddComponent<ViewmodelSprite>();
            camGO.AddComponent<PhoneMap>();
            camGO.AddComponent<PhoneViewmodel>();
            camGO.tag = "MainCamera";

            var pc = player.GetComponent<PlayerController>();
            pc.cameraPivot = camGO.transform;
            player.GetComponent<Interactor>().cam = cam;
            camGO.GetComponent<SanityGlitch>().sanity = player.GetComponent<Sanity>();
            camGO.GetComponent<ViewmodelSprite>().player = pc;
            return player;
        }

        // ------------------------------------------------------------------ building blocks

        static Transform Group(string name, Transform parent = null)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            return go.transform;
        }

        static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Material mat, bool collider = true, bool local = false)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            if (local) go.transform.localPosition = pos; else go.transform.position = pos;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        /// Like Box, but with a mesh whose faces are split into ~1.5 m quads. Big faces made of only two
        /// triangles are what make PS1 affine warping and vertex lighting look extreme.
        static GameObject SubBox(string name, Transform parent, Vector3 pos, Vector3 size, Material mat, bool collider = true, Vector2 uvMetres = default)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.AddComponent<MeshFilter>().sharedMesh = SubdividedBox(size, 1.5f, uvMetres);
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            if (collider) go.AddComponent<BoxCollider>().size = size;
            return go;
        }

        /// uvMetres = (0,0): each face gets 0..1 UVs. Otherwise UVs are in world metres / uvMetres (texture repeats every uvMetres).
        static Mesh SubdividedBox(Vector3 size, float maxSeg, Vector2 uvMetres = default)
        {
            string key = $"Box_{size.x:0.##}x{size.y:0.##}x{size.z:0.##}" + (uvMetres == Vector2.zero ? "" : $"_uv{uvMetres.x:0.##}x{uvMetres.y:0.##}");
            if (meshCache.TryGetValue(key, out var cached)) return cached;

            var verts = new List<Vector3>(); var norms = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            Vector3 e = size * 0.5f;
            var dirs = new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            foreach (var n in dirs)
            {
                Vector3 v = Mathf.Abs(n.y) > 0.5f ? Vector3.forward : Vector3.up;
                Vector3 u = Vector3.Cross(v, -n); // right-hand side as seen from outside
                float lu = Mathf.Abs(Vector3.Dot(u, size)), lv = Mathf.Abs(Vector3.Dot(v, size)), ln = Mathf.Abs(Vector3.Dot(n, e));
                int nu = Mathf.Max(1, Mathf.CeilToInt(lu / maxSeg)), nv = Mathf.Max(1, Mathf.CeilToInt(lv / maxSeg));
                int start = verts.Count;
                for (int j = 0; j <= nv; j++)
                    for (int i = 0; i <= nu; i++)
                    {
                        float fu = i / (float)nu, fv = j / (float)nv;
                        verts.Add(n * ln + u * ((fu - 0.5f) * lu) + v * ((fv - 0.5f) * lv));
                        norms.Add(n);
                        uvs.Add(uvMetres == Vector2.zero ? new Vector2(fu, fv) : new Vector2(fu * lu / uvMetres.x, fv * lv / uvMetres.y));
                    }
                for (int j = 0; j < nv; j++)
                    for (int i = 0; i < nu; i++)
                    {
                        int a = start + j * (nu + 1) + i, b = a + 1, c = a + nu + 1, d = c + 1;
                        tris.Add(a); tris.Add(c); tris.Add(d);
                        tris.Add(a); tris.Add(d); tris.Add(b);
                    }
            }
            var m = new Mesh { name = key };
            if (verts.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, $"{MeshDir}/{key}.asset");
            meshCache[key] = m;
            return m;
        }

        /// Floor made of Plane tiles (1 m vertex spacing) so per-vertex lamp light looks right
        /// and each tile only picks up the lights near it.
        static void Tiles(string name, Transform parent, float x0, float x1, float z0, float z1, float y, Material mat)
        {
            var g = Group(name, parent);
            for (float x = x0; x < x1 - 0.01f; x += 10f)
                for (float z = z0; z < z1 - 0.01f; z += 10f)
                {
                    float w = Mathf.Min(10f, x1 - x), d = Mathf.Min(10f, z1 - z);
                    var p = GameObject.CreatePrimitive(PrimitiveType.Plane);
                    p.name = $"{name} {x:0},{z:0}";
                    p.transform.SetParent(g, false);
                    p.transform.position = new Vector3(x + w / 2, y, z + d / 2);
                    p.transform.localScale = new Vector3(w / 10f, 1f, d / 10f);
                    var r = p.GetComponent<MeshRenderer>();
                    r.sharedMaterial = mat;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                }
        }

        static void Facades(Transform parent, float x0, float x1, float z0, float z1, System.Random rng)
        {
            var g = Group($"Facades x{x0:0}..{x1:0} z{z0:0}..{z1:0}", parent);
            for (float z = z0; z < z1 - 0.01f; z += 6f)
            {
                float d = Mathf.Min(6f, z1 - z);
                bool tall = rng.NextDouble() < 0.4;
                float h = tall ? 19.2f : 16f; // 6 or 5 storeys of 3.2 m
                SubBox("Building", g, new Vector3((x0 + x1) / 2, h / 2, z + d / 2), new Vector3(x1 - x0, h, d), tall ? mFacadeB : mFacadeA);
                Box("Cornice", g, new Vector3((x0 + x1) / 2, h + 0.15f, z + d / 2), new Vector3(x1 - x0 + 0.4f, 0.3f, d), mRoof, false);
            }
        }

        static void Lamp(Transform parent, Vector3 basePos, float yaw, bool withZone)
        {
            var g = Group("Sodium Lamp", parent);
            g.position = basePos;
            g.rotation = Quaternion.Euler(0f, yaw, 0f);
            var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.name = "Pole";
            pole.transform.SetParent(g, false);
            pole.transform.localPosition = new Vector3(0f, 2.75f, 0f);
            pole.transform.localScale = new Vector3(0.14f, 2.75f, 0.14f); // 5.5 m pole
            pole.GetComponent<MeshRenderer>().sharedMaterial = mMetal;
            pole.layer = 2; // Ignore Raycast: thin poles never hide the stalker
            Box("Arm", g, new Vector3(0f, 5.45f, 0.6f), new Vector3(0.08f, 0.08f, 1.2f), mMetal, false, true);
            Box("Head", g, new Vector3(0f, 5.35f, 1.15f), new Vector3(0.35f, 0.15f, 0.6f), mLampHead, false, true);

            var lightGO = new GameObject("Light");
            lightGO.transform.SetParent(g, false);
            lightGO.transform.localPosition = new Vector3(0f, 5.1f, 1.15f);
            var l = lightGO.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = Sodium;
            l.range = 12f;
            l.intensity = 24f;
            l.shadows = LightShadows.None;

            if (withZone)
            {
                var zone = new GameObject("Light Zone");
                zone.transform.SetParent(g, false);
                zone.transform.localPosition = new Vector3(0f, 1f, 1.15f);
                var sc = zone.AddComponent<SphereCollider>();
                sc.isTrigger = true;
                sc.radius = 3.5f;
                zone.AddComponent<LightZone>().ratePerSecond = 1.5f;
            }
        }

        static void PointLight(Transform parent, string name, Vector3 pos, Color c, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = c;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
        }

        /// Signpost; the text faces a viewer looking along viewerYaw.
        static void Sign(Transform parent, Vector3 pos, float viewerYaw, string text)
        {
            var g = Group("Sign", parent);
            g.position = pos;
            g.rotation = Quaternion.Euler(0f, viewerYaw, 0f);
            Box("Post", g, new Vector3(0f, 1f, 0.05f), new Vector3(0.1f, 2f, 0.1f), mMetal, true, true).layer = 2; // Ignore Raycast
            Box("Board", g, new Vector3(0f, 2.1f, 0f), new Vector3(2.6f, 1.3f, 0.06f), mSignBoard, false, true);
            var label = new GameObject("Text");
            label.transform.SetParent(g, false);
            label.transform.localPosition = new Vector3(0f, 2.1f, -0.05f);
            var wl = label.AddComponent<WorldLabel>();
            wl.text = text;
            wl.lineHeight = 0.2f;
        }

        static void Label(Transform parent, string text, Vector3 pos, float viewerYaw, float lineHeight)
        {
            var go = new GameObject($"Label '{text}'");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, viewerYaw, 0f));
            var wl = go.AddComponent<WorldLabel>();
            wl.text = text;
            wl.lineHeight = lineHeight;
        }

        static void Border(Transform parent, float x0, float x1, float z0, float z1, Material mat)
        {
            const float t = 0.12f, hh = 0.12f;
            Box("Border S", parent, new Vector3((x0 + x1) / 2, hh / 2, z0), new Vector3(x1 - x0, hh, t), mat, false);
            Box("Border N", parent, new Vector3((x0 + x1) / 2, hh / 2, z1), new Vector3(x1 - x0, hh, t), mat, false);
            Box("Border W", parent, new Vector3(x0, hh / 2, (z0 + z1) / 2), new Vector3(t, hh, z1 - z0), mat, false);
            Box("Border E", parent, new Vector3(x1, hh / 2, (z0 + z1) / 2), new Vector3(t, hh, z1 - z0), mat, false);
        }

        // ------------------------------------------------------------------ materials & textures

        static void MakeMaterials()
        {
            var shader = Shader.Find("DontSayHello/PS1 Lit");
            if (shader == null) throw new System.Exception("Shader 'DontSayHello/PS1 Lit' not found - check Assets/_Game/Shaders/PS1Lit.shader compiles.");

            mAsphalt = Mat("Asphalt", shader, StreetTex("road_asphalt_128") ?? Tex("Asphalt", NoiseTex(new Color(0.16f, 0.16f, 0.17f), 0.06f, 11, true)), Color.white, new Vector2(4, 5));
            mSidewalk = Mat("Sidewalk", shader, StreetTex("sidewalk_asphalt_128") ?? Tex("Sidewalk", TileTex(new Color(0.42f, 0.41f, 0.40f), new Color(0.30f, 0.29f, 0.29f), 16, 12)), Color.white, new Vector2(3, 10));
            mCurb = Mat("Curb", shader, Tex("Curb", NoiseTex(new Color(0.5f, 0.5f, 0.5f), 0.05f, 13, false)), Color.white, Vector2.one);
            mGround = Mat("Ground", shader, Tex("Ground", NoiseTex(new Color(0.20f, 0.19f, 0.17f), 0.08f, 17, true)), Color.white, new Vector2(4, 4));
            var facade = Tex("Facade", FacadeTex());
            // Big flat faces (only 2 triangles each) warp a lot with affine mapping, so keep it subtle there.
            mFacadeA = Mat("Facade 15m", shader, facade, Color.white, new Vector2(2, 5), null, BigFaceAffine);
            mFacadeB = Mat("Facade 18m", shader, facade, new Color(0.92f, 0.9f, 0.86f), new Vector2(2, 6), null, BigFaceAffine);
            mRoof = Mat("Roof", shader, Tex("Roof", NoiseTex(new Color(0.25f, 0.23f, 0.22f), 0.05f, 19, false)), Color.white, Vector2.one, null, BigFaceAffine);
            mPlaster = Mat("Plaster", shader, Tex("Plaster", NoiseTex(new Color(0.45f, 0.48f, 0.42f), 0.05f, 23, false)), Color.white, new Vector2(4, 1), null, BigFaceAffine);
            var wood = Tex("Wood", PlankTex(new Color(0.36f, 0.24f, 0.15f)));
            mWood = Mat("Wood", shader, wood, Color.white, new Vector2(4, 1), null, BigFaceAffine);
            mWoodLight = Mat("Wood Creaky", shader, wood, new Color(1.5f, 1.4f, 1.2f), Vector2.one);
            mDoor = Mat("Door", shader, Tex("Door", PlankTex(new Color(0.42f, 0.22f, 0.12f))), Color.white, Vector2.one);
            mMetal = Mat("Metal", shader, Tex("Metal", NoiseTex(new Color(0.18f, 0.2f, 0.2f), 0.04f, 29, false)), Color.white, Vector2.one);
            mLampHead = Mat("Lamp Head", shader, null, new Color(0.2f, 0.15f, 0.1f), Vector2.one, Sodium * 2.5f);
            mLaneLine = Mat("Lane Line", shader, null, new Color(0.75f, 0.74f, 0.7f), Vector2.one);
            mSignBoard = Mat("Sign Board", shader, null, new Color(0.08f, 0.09f, 0.12f), Vector2.one);
            mPack = Mat("Cigarette Pack", shader, Tex("Pack", PackTex()), Color.white, Vector2.one, new Color(0.15f, 0.15f, 0.15f));
            mBorder = Mat("Plot Border", shader, null, new Color(0.6f, 0.45f, 0.15f), Vector2.one);
        }

        static Material Mat(string name, Shader shader, Texture2D tex, Color color, Vector2 tiling, Color? emission = null, float affine = 1f)
        {
            string path = $"{MatDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = shader;
            m.SetTexture("_BaseMap", tex);
            m.SetTextureScale("_BaseMap", tiling);
            m.SetColor("_BaseColor", color);
            m.SetColor("_EmissionColor", emission ?? Color.black);
            m.SetFloat("_AffineAmount", affine);
            EditorUtility.SetDirty(m);
            return m;
        }

        /// Approved hand-made seamless street textures (Textures/Street/*.png, imported Repeat, Point, mipmaps, 128 px).
        static Texture2D StreetTex(string name) => AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/Street/{name}.png");

        static Texture2D Tex(string name, Texture2D generated)
        {
            string path = $"{TexDir}/{name}.asset";
            generated.name = name;
            generated.filterMode = FilterMode.Point;
            generated.wrapMode = TextureWrapMode.Repeat;
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }
            EditorUtility.CopySerialized(generated, existing);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        static Material MakeSnowMaterial()
        {
            string path = $"{MatDir}/Snow.mat";
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
            m.shader = shader;
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            var px = new Color[16];
            for (int y = 0; y < 4; y++)
                for (int x = 0; x < 4; x++)
                    px[y * 4 + x] = (x == 0 || x == 3) && (y == 0 || y == 3) ? Color.clear : Color.white;
            tex.SetPixels(px); tex.Apply();
            m.SetTexture("_BaseMap", Tex("SnowFlake", tex));
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(m);
            return m;
        }

        /// Affine warp strength for materials used on large, low-poly faces (facades, walls, roofs).
        const float BigFaceAffine = 0.5f;

        const int T = 64;

        static Texture2D NewTex() => new Texture2D(T, T, TextureFormat.RGBA32, false);

        static Texture2D NoiseTex(Color baseCol, float amount, int seed, bool speckles)
        {
            var rng = new System.Random(seed);
            var t = NewTex();
            var px = new Color[T * T];
            for (int i = 0; i < px.Length; i++)
            {
                float n = (float)(rng.NextDouble() - 0.5) * 2f * amount;
                if (speckles && rng.NextDouble() < 0.04) n += 0.08f;
                px[i] = new Color(baseCol.r + n, baseCol.g + n, baseCol.b + n, 1f);
            }
            t.SetPixels(px); t.Apply();
            return t;
        }

        static Texture2D TileTex(Color tile, Color grout, int tileW, int tileH)
        {
            var rng = new System.Random(5);
            var t = NewTex();
            var px = new Color[T * T];
            for (int y = 0; y < T; y++)
                for (int x = 0; x < T; x++)
                {
                    bool g = x % tileW == 0 || y % tileH == 0;
                    float n = (float)(rng.NextDouble() - 0.5) * 0.06f;
                    var c = g ? grout : tile;
                    px[y * T + x] = new Color(c.r + n, c.g + n, c.b + n, 1f);
                }
            t.SetPixels(px); t.Apply();
            return t;
        }

        static Texture2D PlankTex(Color wood)
        {
            var rng = new System.Random(9);
            var t = NewTex();
            var px = new Color[T * T];
            for (int y = 0; y < T; y++)
                for (int x = 0; x < T; x++)
                {
                    bool seam = y % 16 == 0;
                    float grain = Mathf.Sin(x * 0.4f + (y / 16) * 3f) * 0.03f + (float)(rng.NextDouble() - 0.5) * 0.04f;
                    var c = seam ? wood * 0.5f : wood;
                    px[y * T + x] = new Color(c.r + grain, c.g + grain, c.b + grain, 1f);
                }
            t.SetPixels(px); t.Apply();
            return t;
        }

        /// One window bay of a Viennese facade: cream plaster, dark window with frame and sill.
        static Texture2D FacadeTex()
        {
            var rng = new System.Random(3);
            var t = NewTex();
            var px = new Color[T * T];
            var plaster = new Color(0.62f, 0.57f, 0.48f);
            var frame = new Color(0.78f, 0.75f, 0.68f);
            var glass = new Color(0.06f, 0.07f, 0.09f);
            var lit = new Color(0.55f, 0.38f, 0.18f);
            for (int y = 0; y < T; y++)
                for (int x = 0; x < T; x++)
                {
                    float n = (float)(rng.NextDouble() - 0.5) * 0.05f;
                    Color c = plaster;
                    bool inFrame = x >= 18 && x < 46 && y >= 14 && y < 54;
                    bool inGlass = x >= 21 && x < 43 && y >= 17 && y < 51;
                    if (inFrame) c = frame;
                    if (inGlass) c = (x == 32 || y == 38) ? frame : glass;
                    if (y >= 10 && y < 14 && x >= 15 && x < 49) c = frame * 0.9f; // sill
                    if (y >= 58) c = plaster * 0.9f;                               // floor band
                    px[y * T + x] = new Color(c.r + n, c.g + n, c.b + n, 1f);
                }
            t.SetPixels(px); t.Apply();
            return t;
        }

        static Texture2D PackTex()
        {
            var t = NewTex();
            var px = new Color[T * T];
            for (int y = 0; y < T; y++)
                for (int x = 0; x < T; x++)
                    px[y * T + x] = y > 40 ? new Color(0.75f, 0.1f, 0.1f) : new Color(0.92f, 0.92f, 0.9f);
            t.SetPixels(px); t.Apply();
            return t;
        }

        // ------------------------------------------------------------------ project helpers

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static void AddToBuildSettings(string path)
        {
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (list.Exists(s => s.path == path)) return;
            list.Add(new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = list.ToArray();
        }
    }
}

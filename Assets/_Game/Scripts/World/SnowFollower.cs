using UnityEngine;

namespace DontSayHello
{
    /// Snowfall that follows the player. Builds its own ParticleSystem with a tiny point-filtered flake
    /// texture, simulated in world space so flakes don't stick to the camera.
    /// The flakes fill a box around the player through its whole height and never die: a flake that falls out of the
    /// bottom comes back in at the top, and one you walk away from comes back in on the side you're walking towards.
    /// (Spawning them only at the top of a box made walking out-run the falling flakes: the snow kept stopping and starting.)
    /// Put on an empty GameObject anywhere in the scene (not as a child of the player).
    [DisallowMultipleComponent]
    public class SnowFollower : MonoBehaviour
    {
        [Tooltip("What the snow box follows. Empty = PlayerController.Instance.")]
        public Transform target;
        [Tooltip("Size of the box (m) around the target that spawns flakes.")]
        public Vector3 area = new Vector3(30f, 1f, 30f);
        [Tooltip("Height of the spawn box above the target.")]
        public float height = 9f;
        [Tooltip("Flakes spawned per second.")]
        public float rate = 600f;
        [Tooltip("Fall speed range (m/s).")]
        public Vector2 fallSpeed = new Vector2(0.8f, 1.6f);
        [Tooltip("Flake size range (m).")]
        public Vector2 flakeSize = new Vector2(0.03f, 0.07f);
        [Tooltip("Sideways drift strength.")]
        public float wind = 0.4f;
        [Tooltip("Flake colour.")]
        public Color color = new Color(0.9f, 0.92f, 1f, 0.9f);
        [Tooltip("Optional particle material. Empty = URP Particles/Unlit with a generated flake. Assign one for builds.")]
        public Material material;

        [Tooltip("The box reaches this far below the target (m); its top is at Height.")]
        public float below = 3f;

        ParticleSystem ps;
        float baseRate = -1f, density = 1f;
        ParticleSystem.Particle[] buf;
        Vector3 lastCentre; bool hasCentre; float nextWrap;
        const float WrapInterval = 1f / 30f;   // flakes that leave the box move over 30x a second (the box edge is deep in the fog)
        const float Forever = 100000f;

        /// Same density as the old top-spawning snow: flakes per second over the area, spread over the fall speed.
        int Count => Mathf.Max(50, Mathf.RoundToInt(baseRate * density * (height + below) / Mathf.Max(0.1f, (fallSpeed.x + fallSpeed.y) * 0.5f)));
        Vector3 Centre => (target != null ? target.position : transform.position);

        /// Quality presets: scale the snowfall (1 = the Rate above).
        public void SetDensity(float k)
        {
            if (ps == null) return;
            if (baseRate < 0f) baseRate = rate;
            density = k;
            Fill();
        }

        /// Fills the whole box with flakes at random places (start of a town, density change, teleport).
        void Fill()
        {
            if (ps == null) return;
            int n = Count;
            var main = ps.main; main.maxParticles = n + 100;
            ps.Clear(true);
            ps.Emit(n);
            if (buf == null || buf.Length < n + 100) buf = new ParticleSystem.Particle[n + 100];
            int got = ps.GetParticles(buf);
            Vector3 c = Centre;
            for (int i = 0; i < got; i++)
            {
                buf[i].position = c + new Vector3((Random.value - 0.5f) * area.x, Mathf.Lerp(-below, height, Random.value), (Random.value - 0.5f) * area.z);
                buf[i].startLifetime = Forever; buf[i].remainingLifetime = Forever;
            }
            ps.SetParticles(buf, got);
            lastCentre = c; hasCentre = true;
        }

        /// Flakes that left the box come back in on the opposite side (no killing and respawning: no gaps).
        void Wrap()
        {
            Vector3 c = Centre;
            // a real teleport (blackout wake-up, new town): fill the box at the new place instead of wrapping across the gap
            if (hasCentre && (c - lastCentre).sqrMagnitude > 40f * 40f) { Fill(); return; }
            lastCentre = c; hasCentre = true;
            if (Time.time < nextWrap) return;
            nextWrap = Time.time + WrapInterval;
            int n = ps.particleCount;
            if (buf == null || buf.Length < n) buf = new ParticleSystem.Particle[n + 100];
            n = ps.GetParticles(buf);
            float hx = area.x * 0.5f, hz = area.z * 0.5f, top = c.y + height, bottom = c.y - below, h = height + below;
            for (int i = 0; i < n; i++)
            {
                var p = buf[i].position;
                if (p.x < c.x - hx) p.x += area.x; else if (p.x > c.x + hx) p.x -= area.x;
                if (p.z < c.z - hz) p.z += area.z; else if (p.z > c.z + hz) p.z -= area.z;
                if (p.y < bottom) p.y += h; else if (p.y > top) p.y -= h;
                // far outside (a jump within the teleport limit): put it back anywhere in the box
                if (Mathf.Abs(p.x - c.x) > hx || Mathf.Abs(p.z - c.z) > hz || p.y < bottom || p.y > top)
                    p = c + new Vector3((Random.value - 0.5f) * area.x, Mathf.Lerp(-below, height, Random.value), (Random.value - 0.5f) * area.z);
                buf[i].position = p;
                buf[i].remainingLifetime = Forever;
            }
            ps.SetParticles(buf, n);
        }

        void Start()
        {
            if (target == null && PlayerController.Instance != null) target = PlayerController.Instance.transform;
            ps = GetComponent<ParticleSystem>();
            if (ps == null) ps = Build();
            Follow();
            ps.Play();
            SetDensity(GameQuality.SnowFactor);   // fills the box: snow is already falling everywhere around you
        }

        void LateUpdate()
        {
            if (target == null && PlayerController.Instance != null) target = PlayerController.Instance.transform;
            Follow();
            if (ps != null) Wrap();
        }

        void Follow()
        {
            if (target != null) transform.position = target.position + Vector3.up * height;
        }

        ParticleSystem Build()
        {
            var p = gameObject.AddComponent<ParticleSystem>();
            p.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = p.main;
            main.loop = true;
            main.duration = 5f;
            main.startLifetime = Forever;   // flakes never die: Wrap() recycles them
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(flakeSize.x, flakeSize.y);
            main.startColor = color;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 100;   // set by Fill()
            main.gravityModifier = 0f;

            var emission = p.emission;
            emission.enabled = false;   // the box is filled once (Fill) and the flakes are recycled, not re-spawned

            var shape = p.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = area;

            var vel = p.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-wind, wind);
            vel.y = new ParticleSystem.MinMaxCurve(-fallSpeed.y, -fallSpeed.x);
            vel.z = new ParticleSystem.MinMaxCurve(-wind, wind);

            var noise = p.noise;
            noise.enabled = true;
            noise.strength = wind * 0.5f;
            noise.frequency = 0.3f;

            // no world collision: thousands of flakes doing physics queries every frame was the biggest CPU cost.
            // Flakes just fall through the ground (hidden) and come back in at the top. (No snow lies on the ground anyway.)
            var col = p.collision;
            col.enabled = false;

            var r = GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (material == null && GameAssets.Get() != null) material = GameAssets.Get().snowMaterial; // build-safe saved material
            r.sharedMaterial = material != null ? material : MakeMaterial();
            return p;
        }

        /// Also used by the editor to save Materials/Snow.mat for builds.
        public static Material MakeMaterial()
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) { Debug.LogWarning("SnowFollower: URP particle shader not found, assign a material."); return null; }
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, name = "SnowFlake" };
            var px = new Color[16];
            for (int y = 0; y < 4; y++)
                for (int x = 0; x < 4; x++)
                    px[y * 4 + x] = (x == 0 || x == 3) && (y == 0 || y == 3) ? Color.clear : Color.white;
            tex.SetPixels(px); tex.Apply();

            var m = new Material(shader) { name = "Snow (generated)" };
            m.SetTexture("_BaseMap", tex);
            m.SetFloat("_Surface", 1f); // transparent
            m.SetFloat("_Blend", 0f);   // alpha
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }
    }
}

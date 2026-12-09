using UnityEngine;

namespace DontSayHello
{
    /// Snowfall that follows the player. Builds its own ParticleSystem with a tiny point-filtered flake
    /// texture, simulated in world space so flakes don't stick to the camera.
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

        ParticleSystem ps;
        float baseRate = -1f;

        /// Quality presets: scale the snowfall (1 = the Rate above).
        public void SetDensity(float k)
        {
            if (ps == null) return;
            if (baseRate < 0f) baseRate = rate;
            var em = ps.emission; em.rateOverTime = baseRate * k;
            var main = ps.main; main.maxParticles = Mathf.CeilToInt(baseRate * k * main.startLifetime.constant) + 100;
        }

        void Start()
        {
            if (target == null && PlayerController.Instance != null) target = PlayerController.Instance.transform;
            ps = GetComponent<ParticleSystem>();
            if (ps == null) ps = Build();
            Follow();
            SetDensity(GameQuality.SnowFactor);
            ps.Simulate(8f, true, true); // pre-warm so snow is already falling
            ps.Play();
        }

        void LateUpdate() => Follow();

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
            main.startLifetime = (height + 2f) / Mathf.Max(fallSpeed.x, 0.1f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(flakeSize.x, flakeSize.y);
            main.startColor = color;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Mathf.CeilToInt(rate * main.startLifetime.constant) + 100;
            main.gravityModifier = 0f;

            var emission = p.emission;
            emission.rateOverTime = rate;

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
            // Flakes just fall through the ground (hidden) and die at the end of their lifetime. (No snow lies on the ground anyway.)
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

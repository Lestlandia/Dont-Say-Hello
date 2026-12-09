using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace DontSayHello
{
    /// Builds a NavMesh from the scene's colliders when Play starts (no AI Navigation package needed).
    /// Trigger colliders and the player are ignored. Put it on any GameObject and set the bounds to cover your map.
    [DefaultExecutionOrder(-1000)]
    public class NavMeshRuntimeBaker : MonoBehaviour
    {
        [Tooltip("Area to bake (world space).")]
        public Bounds bounds = new Bounds(Vector3.zero, new Vector3(200f, 40f, 200f));
        [Tooltip("Agent radius (m).")]
        public float agentRadius = 0.35f;
        [Tooltip("Agent height (m).")]
        public float agentHeight = 1.9f;
        [Tooltip("Max walkable slope (degrees).")]
        public float maxSlope = 40f;
        [Tooltip("Max step height (m), e.g. kerbs.")]
        public float stepHeight = 0.35f;
        [Tooltip("Layers that count as walkable / blocking geometry.")]
        public LayerMask layers = ~0;

        NavMeshDataInstance instance;

        void Awake() { if (!instance.valid) Bake(); }   // the city bakes earlier, before switching the game on

        public void Bake()
        {
            var markups = new List<NavMeshBuildMarkup>();
            foreach (var c in FindObjectsByType<Collider>())
            {
                bool ignore = c.isTrigger || c.GetComponentInParent<PlayerController>() != null;
                if (ignore) markups.Add(new NavMeshBuildMarkup { root = c.transform, ignoreFromBuild = true });
            }
            var sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(bounds, layers, NavMeshCollectGeometry.PhysicsColliders, 0, markups, sources);

            var settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = agentRadius;
            settings.agentHeight = agentHeight;
            settings.agentSlope = maxSlope;
            settings.agentClimb = stepHeight;

            var data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            if (instance.valid) NavMesh.RemoveNavMeshData(instance);
            instance = NavMesh.AddNavMeshData(data);
            Debug.Log($"[NavMeshRuntimeBaker] Baked NavMesh from {sources.Count} colliders.");
        }

        void OnDestroy() { if (instance.valid) NavMesh.RemoveNavMeshData(instance); }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.3f);
            Gizmos.DrawWireCube(bounds.center, bounds.size);
        }
    }
}

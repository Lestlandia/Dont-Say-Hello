using UnityEngine;

namespace DontSayHello
{
    /// Slowly scrolls the river material's texture so the water looks like it flows. One material, one call per frame.
    /// Generated cities add it to the city root.
    public class WaterFlow : MonoBehaviour
    {
        public Material water;
        [Tooltip("Texture scroll (UV per second). UVs are world metres / 10.")]
        public Vector2 speed = new Vector2(0.012f, 0.004f);

        static readonly int ID_BaseMap = Shader.PropertyToID("_BaseMap");
        Vector2 offset;

        void Update()
        {
            if (water == null) return;
            offset += speed * Time.deltaTime;
            offset.x %= 1f; offset.y %= 1f;
            water.SetTextureOffset(ID_BaseMap, offset);
        }

        void OnDisable() { if (water != null) water.SetTextureOffset(ID_BaseMap, Vector2.zero); }
    }
}

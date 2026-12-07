using UnityEngine;

namespace DontSayHello
{
    /// World-space text for signs. Uses a legacy TextMesh with a depth-tested, fogged text shader
    /// (no TextMeshPro resources needed). Add to an empty GameObject and type the text.
    [ExecuteAlways]
    [RequireComponent(typeof(TextMesh))]
    public class WorldLabel : MonoBehaviour
    {
        [Tooltip("Text shown on the sign. Use \\n for line breaks.")]
        [TextArea] public string text = "Label";
        [Tooltip("Text colour.")]
        public Color color = new Color(1f, 0.85f, 0.6f);
        [Tooltip("Height of one line in metres (roughly).")]
        public float lineHeight = 0.35f;
        [Tooltip("Optional font. Empty = Unity's built-in LegacyRuntime font.")]
        public Font font;

        TextMesh tm;
        MeshRenderer mr;
        Material mat;

        void OnEnable()
        {
            tm = GetComponent<TextMesh>();
            mr = GetComponent<MeshRenderer>();
            Font.textureRebuilt += OnFontRebuilt;
            Apply();
        }

        void OnDisable()
        {
            Font.textureRebuilt -= OnFontRebuilt;
            if (mat != null) { if (Application.isPlaying) Destroy(mat); else DestroyImmediate(mat); }
        }

        void OnValidate() { if (isActiveAndEnabled) Apply(); }

        void OnFontRebuilt(Font f) { if (tm != null && f == tm.font && mat != null) mat.mainTexture = f.material.mainTexture; }

        void Apply()
        {
            if (tm == null) return;
            var f = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            tm.font = f;
            tm.text = text;
            tm.fontSize = 48;
            tm.characterSize = lineHeight * 10f / tm.fontSize; // TextMesh line ≈ fontSize * characterSize / 10 units
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = Color.white;

            if (mat == null)
            {
                var shader = Resources.Load<Shader>("PS1SignText");
                if (shader == null) { mr.sharedMaterial = f.material; return; }
                mat = new Material(shader) { hideFlags = HideFlags.DontSave, name = "WorldLabel (runtime)" };
            }
            mat.mainTexture = f.material.mainTexture;
            mat.color = color;
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }
    }
}

using UnityEditor;
using UnityEngine;

namespace DontSayHello.EditorTools
{
    /// PS1Camera inspector with a readout of what the fog settings mean in metres.
    [CustomEditor(typeof(PS1Camera))]
    public class PS1CameraEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var c = (PS1Camera)target;
            EditorGUILayout.HelpBox(
                $"Fog: clear to ~{c.FogDistance(0.15f):0} m, half at {c.FogDistance(0.5f):0} m, near-white (90%) at {c.FogDistance(0.9f):0} m, " +
                $"gone (99%) at {c.FogDistance(0.99f):0} m." + (c.autoFarClip ? $"\nFar clip / view distance: {c.FarDistance:0} m (Low quality: denser x{1.2f})." : ""),
                MessageType.None);
        }
    }
}

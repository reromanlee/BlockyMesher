using reromanlee.BlockyMesher.Contracts;
using UnityEditor;
using UnityEngine;

namespace reromanlee.BlockyMesher.Editor
{
    /// <summary>Custom inspector for CloudLayer showing readability validation and live mesh diagnostics.</summary>
    [CustomEditor(typeof(CloudLayer))]
    internal sealed class CloudLayerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var cloudLayer = (CloudLayer)target;
            EditorGUILayout.Space(6f);

            Texture2D pattern = cloudLayer.CloudPattern;
            if (pattern == null && cloudLayer.PatternWidth == 0)
            {
                EditorGUILayout.HelpBox(
                    "Assign a readable tileable cloud pattern texture (or call SetPatternMask at runtime).",
                    MessageType.Warning);
            }
            else if (pattern != null && !pattern.isReadable)
            {
                EditorGUILayout.HelpBox(
                    $"Texture '{pattern.name}' does not have Read/Write enabled in Import Settings.",
                    MessageType.Error);
            }

            Mesh activeMesh = cloudLayer.ActiveMesh;
            int vertices = activeMesh != null ? activeMesh.vertexCount : 0;
            int triangles = activeMesh != null && activeMesh.subMeshCount > 0 ? (int)(activeMesh.GetIndexCount(0) / 3u) : 0;
            Vector2Int origin = cloudLayer.CurrentOriginCell;

            EditorGUILayout.HelpBox(
                $"Mode: {cloudLayer.RenderMode} | Pattern: {cloudLayer.PatternWidth}x{cloudLayer.PatternHeight}\n" +
                $"Origin Cell: ({origin.x}, {origin.y}) | Rebuilds: {cloudLayer.RebuildCount}\n" +
                $"Mesh: {vertices} vertices, {triangles} triangles",
                MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Rebuild Now"))
                {
                    cloudLayer.ForceRebuild();
                }

                string nextModeLabel = cloudLayer.RenderMode == CloudRenderMode.Volumetric
                    ? "Switch to Flat"
                    : "Switch to Volumetric";
                if (GUILayout.Button(nextModeLabel))
                {
                    Undo.RecordObject(cloudLayer, "Toggle Cloud Render Mode");
                    cloudLayer.RenderMode = cloudLayer.RenderMode == CloudRenderMode.Volumetric
                        ? CloudRenderMode.Flat
                        : CloudRenderMode.Volumetric;
                    EditorUtility.SetDirty(cloudLayer);
                }
            }
        }
    }
}

using reromanlee.BlockyMesher.Contracts;
using UnityEditor;
using UnityEngine;

namespace reromanlee.BlockyMesher.Editor
{
    /// <summary>Live metrics of every landscape in the open scenes.</summary>
    public sealed class LandscapeMetricsWindow : EditorWindow
    {
        private Vector2 _scrollPosition;
        private double _nextRepaintTimeSeconds;

        [MenuItem("Window/BlockyMesher/Landscape Metrics")]
        public static void Open() => GetWindow<LandscapeMetricsWindow>("Landscape Metrics");

        private void OnEnable()
        {
            EditorApplication.update += RepaintOccasionally;
        }

        private void OnDisable()
        {
            EditorApplication.update -= RepaintOccasionally;
        }

        private void RepaintOccasionally()
        {
            if (EditorApplication.timeSinceStartup < _nextRepaintTimeSeconds)
            {
                return;
            }
            _nextRepaintTimeSeconds = EditorApplication.timeSinceStartup + 0.25;
            Repaint();
        }

        private void OnGUI()
        {
#if UNITY_6000_5_OR_NEWER
            Landscape[] landscapes = FindObjectsByType<Landscape>();
#else
            Landscape[] landscapes = FindObjectsByType<Landscape>(FindObjectsSortMode.None);
#endif
            if (landscapes.Length == 0)
            {
                EditorGUILayout.HelpBox("There is no landscape in the open scenes.", MessageType.Info);
                return;
            }
            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Main-thread time is measured in Play Mode. Counts and memory show any time.", MessageType.None);
            }

            _scrollPosition = EditorGUILayout.BeginScrollView(_scrollPosition);
            foreach (Landscape landscape in landscapes)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField(landscape.name, EditorStyles.boldLabel);
                if (!landscape.IsReady)
                {
                    EditorGUILayout.LabelField("Not running: it has no block registry.");
                    continue;
                }
                LandscapeMetrics metrics = landscape.GetMetrics();
                Row("Main thread", $"{metrics.MainThreadMilliseconds:0.00} ms per frame, worst {metrics.PeakMainThreadMilliseconds:0.00} ms");
                Row("Building", $"{metrics.SectionsBuiltPerSecond:0} sections/s, {metrics.QueuedSectionCount} queued, {metrics.BuildingSectionCount} running");
                Row("Streaming", $"{metrics.ColumnsLoadedPerSecond:0} columns/s, {metrics.GeneratingColumnCount} generating");
                Row("Columns", metrics.ColumnCount.ToString());
                Row("Section meshes", $"{metrics.SectionMeshCount}, {metrics.DrawCallCount} draw calls");
                Row("Triangles", $"{metrics.TriangleCount:N0} ({metrics.VertexCount:N0} vertices)");
                Row("Colliders", $"{metrics.ColliderSectionCount} sections");
                EditorGUILayout.Space(2f);
                Row("Memory", Megabytes(metrics.TotalBytes));
                Row("   Blocks", $"{Megabytes(metrics.BlockBytes)}, {metrics.MixedSectionCount} sections with block arrays");
                Row("   Meshes", Megabytes(metrics.MeshBytes));
                Row("   Colliders", Megabytes(metrics.ColliderBytes));
                Row("   Work buffers", Megabytes(metrics.WorkBufferBytes));
                Row("   Edits", Megabytes(metrics.EditBytes));
            }
            EditorGUILayout.EndScrollView();
        }

        private static void Row(string label, string value)
        {
            EditorGUILayout.LabelField(label, value);
        }

        private static string Megabytes(long bytes) => $"{bytes / (1024f * 1024f):0.00} MB";
    }
}

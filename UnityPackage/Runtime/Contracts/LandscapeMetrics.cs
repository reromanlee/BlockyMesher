using System.Text;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Snapshot of counts, native/GPU memory estimates, and main-thread timing for one landscape.</summary>
    public struct LandscapeMetrics
    {
        public int ColumnCount;
        public int MixedSectionCount;
        public int SectionMeshCount;
        public int DrawCallCount;
        public long VertexCount;
        public long TriangleCount;
        public int ColliderSectionCount;
        public int QueuedSectionCount;
        public int BuildingSectionCount;
        public int GeneratingColumnCount;

        public long BlockBytes;
        public long MeshBytes;
        public long ColliderBytes;
        public long WorkBufferBytes;
        public long EditBytes;

        public long TotalBytes => BlockBytes + MeshBytes + ColliderBytes + WorkBufferBytes + EditBytes;

        public float MainThreadMilliseconds;
        public float PeakMainThreadMilliseconds;
        public float SectionsBuiltPerSecond;
        public float ColumnsLoadedPerSecond;

        public void FormatTo(StringBuilder builder)
        {
            builder.Append("Main thread  ").AppendFormat("{0:0.00}", MainThreadMilliseconds)
                .Append(" ms/frame, peak ").AppendFormat("{0:0.00}", PeakMainThreadMilliseconds).AppendLine(" ms");
            builder.Append("Building     ").AppendFormat("{0:0}", SectionsBuiltPerSecond)
                .Append(" sections/s, ").Append(QueuedSectionCount).Append(" queued, ")
                .Append(BuildingSectionCount).AppendLine(" running");
            if (GeneratingColumnCount > 0 || ColumnsLoadedPerSecond > 0f)
            {
                builder.Append("Streaming    ").AppendFormat("{0:0}", ColumnsLoadedPerSecond)
                    .Append(" columns/s, ").Append(GeneratingColumnCount).AppendLine(" generating");
            }
            builder.Append("Content      ").Append(ColumnCount).Append(" columns, ")
                .Append(SectionMeshCount).Append(" meshes, ").Append(DrawCallCount)
                .Append(" draw calls, ").AppendFormat("{0:0.0}", TriangleCount / 1000f).AppendLine("k triangles");
            builder.Append("Memory       ").AppendFormat("{0:0.00}", TotalBytes / (1024f * 1024f)).AppendLine(" MB total");
            builder.Append("  blocks     ").AppendFormat("{0:0.00}", BlockBytes / (1024f * 1024f))
                .Append(" MB (").Append(MixedSectionCount).AppendLine(" mixed sections)");
            builder.Append("  meshes     ").AppendFormat("{0:0.00}", MeshBytes / (1024f * 1024f)).AppendLine(" MB");
            if (ColliderSectionCount > 0)
            {
                builder.Append("  colliders  ").AppendFormat("{0:0.00}", ColliderBytes / (1024f * 1024f))
                    .Append(" MB (").Append(ColliderSectionCount).AppendLine(" sections)");
            }
            builder.Append("  buffers    ").AppendFormat("{0:0.00}", WorkBufferBytes / (1024f * 1024f)).AppendLine(" MB");
            if (EditBytes > 0)
            {
                builder.Append("  edits      ").AppendFormat("{0:0.00}", EditBytes / (1024f * 1024f)).AppendLine(" MB");
            }
        }

        public override string ToString()
        {
            var builder = new StringBuilder(384);
            FormatTo(builder);
            return builder.ToString();
        }
    }
}

using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Profiling;

namespace reromanlee.BlockyMesher.Storage
{
    /// <summary>Clears a reused column generation buffer to air (block ID 0) before terrain steps run.</summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct ClearBlocksJob : IJob
    {
        [WriteOnly] public NativeArray<ushort> Blocks;

        public void Execute()
        {
            for (int blockIndex = 0; blockIndex < Blocks.Length; blockIndex++)
            {
                Blocks[blockIndex] = 0;
            }
        }
    }

    /// <summary>
    /// Summarizes a generated column buffer: detects uniform sections (uniform block ID or -1 if mixed)
    /// and computes per-(x, z) skylight start Y using BlockFlags.AllowsLight.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct ColumnSummaryJob : IJob
    {
        private static readonly ProfilerMarker Marker = new ProfilerMarker("BlockyMesher.ColumnSummary");

        [ReadOnly] public NativeArray<ushort> Blocks;
        [ReadOnly] public NativeArray<BlockDescriptor> BlockDescriptors;
        public int SectionCount;

        /// <summary>Per section: its sole block ID when uniform, or -1 when mixed.</summary>
        [WriteOnly] public NativeArray<int> UniformIds;

        /// <summary>Per-(x, z) lowest Y from which every block above allows light through.</summary>
        [WriteOnly] public NativeArray<ushort> SkyStartY;

        public void Execute()
        {
            using ProfilerMarker.AutoScope scope = Marker.Auto();
            for (int sectionIndex = 0; sectionIndex < SectionCount; sectionIndex++)
            {
                int sectionStart = sectionIndex * SectionGrid.Volume;
                ushort firstBlockId = Blocks[sectionStart];
                int uniformId = firstBlockId;
                for (int offset = 1; offset < SectionGrid.Volume; offset++)
                {
                    if (Blocks[sectionStart + offset] != firstBlockId)
                    {
                        uniformId = -1;
                        break;
                    }
                }
                UniformIds[sectionIndex] = uniformId;
            }

            int descriptorCount = BlockDescriptors.Length;
            BlockDescriptor airDescriptor = descriptorCount > 0 ? BlockDescriptors[0] : BlockDescriptor.Air;
            int heightBlocks = SectionCount * SectionGrid.Size;
            for (int columnIndex = 0; columnIndex < SectionGrid.Area; columnIndex++)
            {
                int skyStartY = 0;
                for (int y = heightBlocks - 1; y >= 0; y--)
                {
                    ushort blockId = Blocks[columnIndex + (y << 8)];
                    BlockDescriptor descriptor = blockId < descriptorCount ? BlockDescriptors[blockId] : airDescriptor;
                    if (!descriptor.HasFlag(BlockFlags.AllowsLight))
                    {
                        skyStartY = y + 1;
                        break;
                    }
                }
                SkyStartY[columnIndex] = (ushort)skyStartY;
            }
        }
    }
}

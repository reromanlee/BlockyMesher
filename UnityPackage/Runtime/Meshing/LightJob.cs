using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;

namespace reromanlee.BlockyMesher.Meshing
{
    /// <summary>
    /// Computes skylight and colored block light from scratch across the 32x32x32 neighborhood.
    /// Light levels span 0..7; brightest emitter wins overlaps via level-ordered BFS.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct LightJob : IJob
    {
        private static readonly ProfilerMarker Marker = new ProfilerMarker("BlockyMesher.Light");

        public const int MaxLevel = 7;

        [ReadOnly] public NativeArray<ushort> Blocks;
        [ReadOnly] public NativeArray<byte> BoxSkyStart;
        [ReadOnly] public NativeArray<BlockDescriptor> BlockDescriptors;
        public int BoxBottomY;
        public bool IsSolidBelowWorld;

        public NativeArray<byte> Flags;
        public NativeArray<byte> Sky;

        /// <summary>Low 3 bits store level (0..7); upper 5 bits store light palette index (0..15).</summary>
        public NativeArray<byte> BlockLight;

        public NativeArray<ushort> Queue;

        public void Execute()
        {
            using ProfilerMarker.AutoScope scope = Marker.Auto();
            var emitters = new NativeList<int>(Allocator.Temp);
            PrepareCells(emitters);
            SpreadSkylight();
            SpreadBlockLight(emitters);
        }

        private void PrepareCells(NativeList<int> emitters)
        {
            int descriptorCount = BlockDescriptors.Length;
            for (int y = 0; y < NeighborhoodGrid.Size; y++)
            {
                bool isBelowWorld = IsSolidBelowWorld && (BoxBottomY + y) < 0;
                int yOffset = y * NeighborhoodGrid.StepY;
                for (int z = 0; z < NeighborhoodGrid.Size; z++)
                {
                    int rowOffset = yOffset + z * NeighborhoodGrid.StepZ;
                    int skyRowOffset = z * NeighborhoodGrid.Size;
                    for (int x = 0; x < NeighborhoodGrid.Size; x++)
                    {
                        int cellIndex = rowOffset + x;
                        ushort blockId = Blocks[cellIndex];
                        BlockDescriptor descriptor = blockId < descriptorCount ? BlockDescriptors[blockId] : BlockDescriptors[0];
                        Flags[cellIndex] = isBelowWorld
                            ? (byte)(BlockFlags.IsOpaque | BlockFlags.IsCollidable)
                            : (byte)descriptor.Flags;
                        Sky[cellIndex] = (byte)(y >= BoxSkyStart[skyRowOffset + x] ? MaxLevel : 0);
                        BlockLight[cellIndex] = 0;
                        if (descriptor.EmissionLevel > 0 && !isBelowWorld)
                        {
                            emitters.Add((descriptor.EmissionLevel << 24) | (descriptor.LightColorIndex << 16) | cellIndex);
                        }
                    }
                }
            }
        }

        private void SpreadSkylight()
        {
            int tail = 0;
            for (int z = 0; z < NeighborhoodGrid.Size; z++)
            {
                for (int x = 0; x < NeighborhoodGrid.Size; x++)
                {
                    int startY = SkyStartAt(x, z);
                    int neighborMax = math.max(
                        math.max(SkyStartAt(x - 1, z), SkyStartAt(x + 1, z)),
                        math.max(SkyStartAt(x, z - 1), SkyStartAt(x, z + 1)));
                    for (int y = startY; y < neighborMax; y++)
                    {
                        Queue[tail++] = (ushort)NeighborhoodGrid.Index(x, y, z);
                    }
                }
            }

            int head = 0;
            while (head < tail)
            {
                int cellIndex = Queue[head++];
                int nextLevel = Sky[cellIndex] - 1;
                if (nextLevel <= 0)
                {
                    continue;
                }
                int3 position = NeighborhoodGrid.Position(cellIndex);
                if (position.x > 0)
                {
                    PropagateSky(cellIndex - NeighborhoodGrid.StepX, nextLevel, ref tail);
                }
                if (position.x < NeighborhoodGrid.Size - 1)
                {
                    PropagateSky(cellIndex + NeighborhoodGrid.StepX, nextLevel, ref tail);
                }
                if (position.y > 0)
                {
                    PropagateSky(cellIndex - NeighborhoodGrid.StepY, nextLevel, ref tail);
                }
                if (position.y < NeighborhoodGrid.Size - 1)
                {
                    PropagateSky(cellIndex + NeighborhoodGrid.StepY, nextLevel, ref tail);
                }
                if (position.z > 0)
                {
                    PropagateSky(cellIndex - NeighborhoodGrid.StepZ, nextLevel, ref tail);
                }
                if (position.z < NeighborhoodGrid.Size - 1)
                {
                    PropagateSky(cellIndex + NeighborhoodGrid.StepZ, nextLevel, ref tail);
                }
            }
        }

        private void SpreadBlockLight(NativeList<int> emitters)
        {
            if (emitters.Length == 0)
            {
                return;
            }

            emitters.Sort();
            int nextEmitterIndex = emitters.Length - 1;
            int head = 0;
            int tail = 0;
            for (int level = MaxLevel; level > 0; level--)
            {
                while (nextEmitterIndex >= 0 && (emitters[nextEmitterIndex] >> 24) == level)
                {
                    int packedEmitter = emitters[nextEmitterIndex--];
                    PropagateBlockLight(packedEmitter & 0xFFFF, level, (packedEmitter >> 16) & 0xFF, true, ref tail);
                }

                int levelEnd = tail;
                while (head < levelEnd)
                {
                    int cellIndex = Queue[head++];
                    if (level == 1)
                    {
                        continue;
                    }
                    int colorIndex = BlockLight[cellIndex] >> 3;
                    int nextLevel = level - 1;
                    int3 position = NeighborhoodGrid.Position(cellIndex);
                    if (position.x > 0)
                    {
                        PropagateBlockLight(cellIndex - NeighborhoodGrid.StepX, nextLevel, colorIndex, false, ref tail);
                    }
                    if (position.x < NeighborhoodGrid.Size - 1)
                    {
                        PropagateBlockLight(cellIndex + NeighborhoodGrid.StepX, nextLevel, colorIndex, false, ref tail);
                    }
                    if (position.y > 0)
                    {
                        PropagateBlockLight(cellIndex - NeighborhoodGrid.StepY, nextLevel, colorIndex, false, ref tail);
                    }
                    if (position.y < NeighborhoodGrid.Size - 1)
                    {
                        PropagateBlockLight(cellIndex + NeighborhoodGrid.StepY, nextLevel, colorIndex, false, ref tail);
                    }
                    if (position.z > 0)
                    {
                        PropagateBlockLight(cellIndex - NeighborhoodGrid.StepZ, nextLevel, colorIndex, false, ref tail);
                    }
                    if (position.z < NeighborhoodGrid.Size - 1)
                    {
                        PropagateBlockLight(cellIndex + NeighborhoodGrid.StepZ, nextLevel, colorIndex, false, ref tail);
                    }
                }
            }
        }

        private int SkyStartAt(int x, int z)
        {
            if (x < 0 || z < 0 || x >= NeighborhoodGrid.Size || z >= NeighborhoodGrid.Size)
            {
                return 0;
            }
            return BoxSkyStart[x + z * NeighborhoodGrid.Size];
        }

        private void PropagateSky(int cellIndex, int level, ref int tail)
        {
            if (Sky[cellIndex] >= level)
            {
                return;
            }
            Sky[cellIndex] = (byte)level;
            if (AllowsLight(cellIndex))
            {
                Queue[tail++] = (ushort)cellIndex;
            }
        }

        private void PropagateBlockLight(int cellIndex, int level, int colorIndex, bool isEmitter, ref int tail)
        {
            if ((BlockLight[cellIndex] & 7) >= level)
            {
                return;
            }
            BlockLight[cellIndex] = (byte)(level | (colorIndex << 3));
            if (isEmitter || AllowsLight(cellIndex))
            {
                Queue[tail++] = (ushort)cellIndex;
            }
        }

        private bool AllowsLight(int cellIndex) => (Flags[cellIndex] & (byte)BlockFlags.AllowsLight) != 0;
    }
}

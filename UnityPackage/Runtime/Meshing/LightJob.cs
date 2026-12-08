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
    /// Computes skylight and colored block light from scratch across the section neighborhood box.
    /// Light levels span 0..Layout.LightLevels (configurable 1..15); brightest emitter wins overlaps via level-ordered BFS.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct LightJob : IJob
    {
        private static readonly ProfilerMarker Marker = new ProfilerMarker("BlockyMesher.Light");

        public const int DefaultMaxLevel = NeighborhoodGrid.DefaultLightLevels;
        public const int MaxSupportedLevel = NeighborhoodGrid.MaxLightLevels;
        public const int LevelMask = 0xF;
        public const int ColorShift = 4;

        private const int EmitterCellMask = 0x1FFFF;
        private const int EmitterColorShift = 17;
        private const int EmitterLevelShift = 21;

        public NeighborhoodLayout Layout;
        [ReadOnly] public NativeArray<ushort> Blocks;
        [ReadOnly] public NativeArray<byte> BoxSkyStart;
        [ReadOnly] public NativeArray<BlockDescriptor> BlockDescriptors;
        public int BoxBottomY;
        public bool IsSolidBelowWorld;

        public NativeArray<byte> Flags;
        public NativeArray<byte> Sky;

        /// <summary>Low 4 bits store level (0..15); upper 4 bits store light palette index (0..15).</summary>
        public NativeArray<byte> BlockLight;

        public NativeArray<int> Queue;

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
            int boxSize = Layout.Size;
            int maxLevel = Layout.LightLevels;

            for (int y = 0; y < boxSize; y++)
            {
                bool isBelowWorld = IsSolidBelowWorld && (BoxBottomY + y) < 0;
                int yOffset = y * Layout.StepY;
                for (int z = 0; z < boxSize; z++)
                {
                    int rowOffset = yOffset + z * Layout.StepZ;
                    int skyRowOffset = z * boxSize;
                    for (int x = 0; x < boxSize; x++)
                    {
                        int cellIndex = rowOffset + x;
                        ushort blockId = Blocks[cellIndex];
                        BlockDescriptor descriptor = blockId < descriptorCount ? BlockDescriptors[blockId] : BlockDescriptors[0];
                        Flags[cellIndex] = isBelowWorld
                            ? (byte)(BlockFlags.IsOpaque | BlockFlags.IsCollidable)
                            : (byte)descriptor.Flags;
                        Sky[cellIndex] = (byte)(y >= BoxSkyStart[skyRowOffset + x] ? maxLevel : 0);
                        BlockLight[cellIndex] = 0;
                        if (descriptor.EmissionLevel > 0 && !isBelowWorld)
                        {
                            int clampedLevel = math.min(descriptor.EmissionLevel, maxLevel);
                            int colorIndex = descriptor.LightColorIndex & LevelMask;
                            emitters.Add((clampedLevel << EmitterLevelShift) | (colorIndex << EmitterColorShift) | (cellIndex & EmitterCellMask));
                        }
                    }
                }
            }
        }

        private void SpreadSkylight()
        {
            int boxSize = Layout.Size;
            int tail = 0;
            for (int z = 0; z < boxSize; z++)
            {
                for (int x = 0; x < boxSize; x++)
                {
                    int startY = SkyStartAt(x, z);
                    int neighborMax = math.max(
                        math.max(SkyStartAt(x - 1, z), SkyStartAt(x + 1, z)),
                        math.max(SkyStartAt(x, z - 1), SkyStartAt(x, z + 1)));
                    for (int y = startY; y < neighborMax; y++)
                    {
                        Queue[tail++] = Layout.Index(x, y, z);
                    }
                }
            }

            int lastIndex = boxSize - 1;
            int head = 0;
            while (head < tail)
            {
                int cellIndex = Queue[head++];
                int nextLevel = Sky[cellIndex] - 1;
                if (nextLevel <= 0)
                {
                    continue;
                }
                int3 position = Layout.Position(cellIndex);
                if (position.x > 0)
                {
                    PropagateSky(cellIndex - Layout.StepX, nextLevel, ref tail);
                }
                if (position.x < lastIndex)
                {
                    PropagateSky(cellIndex + Layout.StepX, nextLevel, ref tail);
                }
                if (position.y > 0)
                {
                    PropagateSky(cellIndex - Layout.StepY, nextLevel, ref tail);
                }
                if (position.y < lastIndex)
                {
                    PropagateSky(cellIndex + Layout.StepY, nextLevel, ref tail);
                }
                if (position.z > 0)
                {
                    PropagateSky(cellIndex - Layout.StepZ, nextLevel, ref tail);
                }
                if (position.z < lastIndex)
                {
                    PropagateSky(cellIndex + Layout.StepZ, nextLevel, ref tail);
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
            int lastIndex = Layout.Size - 1;
            int head = 0;
            int tail = 0;

            for (int level = Layout.LightLevels; level > 0; level--)
            {
                while (nextEmitterIndex >= 0 && (emitters[nextEmitterIndex] >> EmitterLevelShift) == level)
                {
                    int packedEmitter = emitters[nextEmitterIndex--];
                    PropagateBlockLight(
                        packedEmitter & EmitterCellMask,
                        level,
                        (packedEmitter >> EmitterColorShift) & LevelMask,
                        true,
                        ref tail);
                }

                int levelEnd = tail;
                while (head < levelEnd)
                {
                    int cellIndex = Queue[head++];
                    if (level == 1)
                    {
                        continue;
                    }
                    int colorIndex = BlockLight[cellIndex] >> ColorShift;
                    int nextLevel = level - 1;
                    int3 position = Layout.Position(cellIndex);
                    if (position.x > 0)
                    {
                        PropagateBlockLight(cellIndex - Layout.StepX, nextLevel, colorIndex, false, ref tail);
                    }
                    if (position.x < lastIndex)
                    {
                        PropagateBlockLight(cellIndex + Layout.StepX, nextLevel, colorIndex, false, ref tail);
                    }
                    if (position.y > 0)
                    {
                        PropagateBlockLight(cellIndex - Layout.StepY, nextLevel, colorIndex, false, ref tail);
                    }
                    if (position.y < lastIndex)
                    {
                        PropagateBlockLight(cellIndex + Layout.StepY, nextLevel, colorIndex, false, ref tail);
                    }
                    if (position.z > 0)
                    {
                        PropagateBlockLight(cellIndex - Layout.StepZ, nextLevel, colorIndex, false, ref tail);
                    }
                    if (position.z < lastIndex)
                    {
                        PropagateBlockLight(cellIndex + Layout.StepZ, nextLevel, colorIndex, false, ref tail);
                    }
                }
            }
        }

        private int SkyStartAt(int x, int z)
        {
            int boxSize = Layout.Size;
            if (x < 0 || z < 0 || x >= boxSize || z >= boxSize)
            {
                return 0;
            }
            return BoxSkyStart[x + z * boxSize];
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
                Queue[tail++] = cellIndex;
            }
        }

        private void PropagateBlockLight(int cellIndex, int level, int colorIndex, bool isEmitter, ref int tail)
        {
            if ((BlockLight[cellIndex] & LevelMask) >= level)
            {
                return;
            }
            BlockLight[cellIndex] = (byte)((level & LevelMask) | (colorIndex << ColorShift));
            if (isEmitter || AllowsLight(cellIndex))
            {
                Queue[tail++] = cellIndex;
            }
        }

        private bool AllowsLight(int cellIndex) => (Flags[cellIndex] & (byte)BlockFlags.AllowsLight) != 0;
    }
}

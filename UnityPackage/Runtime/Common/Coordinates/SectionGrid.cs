using Unity.Mathematics;

namespace reromanlee.BlockyMesher.Common.Coordinates
{
    /// <summary>16x16x16 block section coordinate layout (X fastest, then Z, then Y).</summary>
    public static class SectionGrid
    {
        public const int Size = 16;
        public const int Area = Size * Size;
        public const int Volume = Area * Size;

        public static int Index(int x, int y, int z) => x | (z << 4) | (y << 8);

        public static int Index(int3 localPosition) => localPosition.x | (localPosition.z << 4) | (localPosition.y << 8);

        public static int3 LocalPosition(int blockIndex) => new int3(blockIndex & 15, blockIndex >> 8, (blockIndex >> 4) & 15);

        /// <summary>Floor-divided column coordinate holding a block (supports negative coordinates).</summary>
        public static int2 ColumnOf(int3 blockPosition) => new int2(blockPosition.x >> 4, blockPosition.z >> 4);
    }
}

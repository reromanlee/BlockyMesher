using Unity.Mathematics;

namespace reromanlee.BlockyMesher.Common.Coordinates
{
    /// <summary>32x32x32 section neighborhood (16^3 section plus 8-block lighting border on each side).</summary>
    internal static class NeighborhoodGrid
    {
        public const int BorderBlocks = 8;
        public const int Size = SectionGrid.Size + 2 * BorderBlocks;
        public const int Area = Size * Size;
        public const int Volume = Area * Size;

        public const int StepX = 1;
        public const int StepZ = Size;
        public const int StepY = Area;

        public static int Index(int x, int y, int z) => x + z * StepZ + y * StepY;

        public static int Offset(int3 direction) => direction.x * StepX + direction.y * StepY + direction.z * StepZ;

        public static int3 Position(int cellIndex) => new int3(cellIndex & (Size - 1), cellIndex >> 10, (cellIndex >> 5) & (Size - 1));
    }
}

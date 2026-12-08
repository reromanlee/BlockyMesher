using Unity.Mathematics;

namespace reromanlee.BlockyMesher.Common.Coordinates
{
    /// <summary>Default 32x32x32 section neighborhood constants (7 light levels + 1 smooth-corner block).</summary>
    internal static class NeighborhoodGrid
    {
        public const int MinLightLevels = 1;
        public const int DefaultLightLevels = 7;
        public const int MaxLightLevels = 15;

        public const int BorderBlocks = DefaultLightLevels + 1;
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

    /// <summary>
    /// Blittable neighborhood box layout sized for configurable light propagation reach (1..15 levels).
    /// Always spans strictly inside the 3x3x3 surrounding sections (BorderBlocks = LightLevels + 1 <= 16).
    /// </summary>
    internal readonly struct NeighborhoodLayout
    {
        public readonly int LightLevels;
        public readonly int BorderBlocks;
        public readonly int Size;
        public readonly int Area;
        public readonly int Volume;
        public readonly int StepX;
        public readonly int StepZ;
        public readonly int StepY;

        public static NeighborhoodLayout Default => new NeighborhoodLayout(NeighborhoodGrid.DefaultLightLevels);

        private NeighborhoodLayout(int lightLevels)
        {
            LightLevels = lightLevels;
            BorderBlocks = lightLevels + 1;
            Size = SectionGrid.Size + 2 * BorderBlocks;
            Area = Size * Size;
            Volume = Area * Size;
            StepX = 1;
            StepZ = Size;
            StepY = Area;
        }

        public static NeighborhoodLayout ForLightLevels(int lightLevels)
        {
            return new NeighborhoodLayout(math.clamp(lightLevels, NeighborhoodGrid.MinLightLevels, NeighborhoodGrid.MaxLightLevels));
        }

        public int Index(int x, int y, int z) => x + z * StepZ + y * StepY;

        public int Offset(int3 direction) => direction.x * StepX + direction.y * StepY + direction.z * StepZ;

        public int3 Position(int cellIndex)
        {
            if (Size == 32)
            {
                return new int3(cellIndex & 31, cellIndex >> 10, (cellIndex >> 5) & 31);
            }
            int y = cellIndex / Area;
            int remainder = cellIndex - y * Area;
            int z = remainder / Size;
            int x = remainder - z * Size;
            return new int3(x, y, z);
        }
    }
}

using Unity.Mathematics;

namespace reromanlee.BlockyMesher.Common.Coordinates
{
    /// <summary>Six axis-aligned block faces ordered by axis (X, Y, Z), positive before negative.</summary>
    public enum FaceDirection : byte
    {
        Right = 0,
        Left = 1,
        Up = 2,
        Down = 3,
        Forward = 4,
        Back = 5,
    }

    public static class FaceDirections
    {
        public const int Count = 6;

        public static int3 Normal(FaceDirection face) => face switch
        {
            FaceDirection.Right => new int3(1, 0, 0),
            FaceDirection.Left => new int3(-1, 0, 0),
            FaceDirection.Up => new int3(0, 1, 0),
            FaceDirection.Down => new int3(0, -1, 0),
            FaceDirection.Forward => new int3(0, 0, 1),
            _ => new int3(0, 0, -1),
        };
    }
}

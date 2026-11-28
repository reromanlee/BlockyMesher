using Unity.Mathematics;

namespace reromanlee.BlockyMesher.Common.Coordinates
{
    /// <summary>
    /// Tangent basis and clockwise winding frame for a block face viewed from outside:
    /// U points texture-right, V points texture-up, corners follow (0,0) -> (0,1) -> (1,1) -> (1,0).
    /// </summary>
    internal struct FaceFrame
    {
        public int3 Normal;
        public int3 U;
        public int3 V;
        public int3 Origin;

        public static FaceFrame Of(int faceIndex) => faceIndex switch
        {
            (int)FaceDirection.Right => new FaceFrame
            {
                Normal = new int3(1, 0, 0),
                U = new int3(0, 0, 1),
                V = new int3(0, 1, 0),
                Origin = new int3(1, 0, 0),
            },
            (int)FaceDirection.Left => new FaceFrame
            {
                Normal = new int3(-1, 0, 0),
                U = new int3(0, 0, -1),
                V = new int3(0, 1, 0),
                Origin = new int3(0, 0, 1),
            },
            (int)FaceDirection.Up => new FaceFrame
            {
                Normal = new int3(0, 1, 0),
                U = new int3(1, 0, 0),
                V = new int3(0, 0, 1),
                Origin = new int3(0, 1, 0),
            },
            (int)FaceDirection.Down => new FaceFrame
            {
                Normal = new int3(0, -1, 0),
                U = new int3(-1, 0, 0),
                V = new int3(0, 0, 1),
                Origin = new int3(1, 0, 0),
            },
            (int)FaceDirection.Forward => new FaceFrame
            {
                Normal = new int3(0, 0, 1),
                U = new int3(-1, 0, 0),
                V = new int3(0, 1, 0),
                Origin = new int3(1, 0, 1),
            },
            _ => new FaceFrame
            {
                Normal = new int3(0, 0, -1),
                U = new int3(1, 0, 0),
                V = new int3(0, 1, 0),
                Origin = new int3(0, 0, 0),
            },
        };

        public static int2 Corner(int cornerIndex) => cornerIndex switch
        {
            0 => new int2(0, 0),
            1 => new int2(0, 1),
            2 => new int2(1, 1),
            _ => new int2(1, 0),
        };
    }
}

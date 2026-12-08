using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Clouds
{
    /// <summary>
    /// Compact 16-byte vertex layout for greedy volumetric and flat sky clouds.
    /// Packs branchless directional face shading in R and canonical face direction index (0..5) in G.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct CloudVertex
    {
        public const byte TopFaceIndex = 0;
        public const byte BottomFaceIndex = 1;
        public const byte EastFaceIndex = 2;
        public const byte WestFaceIndex = 3;
        public const byte NorthFaceIndex = 4;
        public const byte SouthFaceIndex = 5;

        public const byte TopFaceShade = 255;
        public const byte NorthSouthFaceShade = 230;
        public const byte EastWestFaceShade = 204;
        public const byte BottomFaceShade = 178;

        public float3 Position;
        public byte FaceShade;
        public byte FaceIndex;
        public byte Reserved0;
        public byte Reserved1;

        public static NativeArray<VertexAttributeDescriptor> CreateAttributes(Allocator allocator)
        {
            var attributes = new NativeArray<VertexAttributeDescriptor>(2, allocator, NativeArrayOptions.UninitializedMemory);
            attributes[0] = new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3);
            attributes[1] = new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4);
            return attributes;
        }
    }
}

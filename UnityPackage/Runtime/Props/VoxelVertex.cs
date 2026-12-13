using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Props
{
    /// <summary>
    /// Compact 20-byte prop vertex (12 B Float32x3 Position, 4 B SNorm8x4 NormalAndShade, 4 B UNorm8x4 Color)
    /// compatible with PropShader, Mesh.normals outline prebaking, and WebGL 2 / mobile / desktop targets.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct VoxelVertex
    {
        public const int SizeBytes = 20;

        public float3 Position;
        public sbyte NormalX;
        public sbyte NormalY;
        public sbyte NormalZ;
        public sbyte Shade;
        public Color32 Color;

        public static NativeArray<VertexAttributeDescriptor> CreateAttributes(Allocator allocator)
        {
            var attributes = new NativeArray<VertexAttributeDescriptor>(3, allocator, NativeArrayOptions.UninitializedMemory);
            attributes[0] = new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3);
            attributes[1] = new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4);
            attributes[2] = new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4);
            return attributes;
        }
    }
}

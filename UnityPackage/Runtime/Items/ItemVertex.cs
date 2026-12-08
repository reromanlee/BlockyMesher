using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Items
{
    /// <summary>
    /// Standard 32-byte Position/Normal/UV vertex layout compatible with ItemShader as well as
    /// built-in and URP standard materials on WebGL, Android, and desktop targets.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ItemVertex
    {
        public const int SizeBytes = 32;

        public float3 Position;
        public float3 Normal;
        public float2 Uv;

        public static NativeArray<VertexAttributeDescriptor> CreateAttributes(Allocator allocator)
        {
            var attributes = new NativeArray<VertexAttributeDescriptor>(3, allocator, NativeArrayOptions.UninitializedMemory);
            attributes[0] = new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3);
            attributes[1] = new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3);
            attributes[2] = new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2);
            return attributes;
        }
    }
}

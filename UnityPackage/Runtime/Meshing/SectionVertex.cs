using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Meshing
{
    /// <summary>
    /// Packed 12-byte vertex stored as three UNorm8x4 attributes.
    /// CornerAndFace packs corner index (bits 0..1), face direction (bits 2..4), and greedy flag (bit 5).
    /// StyleIndex indexes deduplicated per-face variation and sub-biome tint LUT entries (0 = unstyled).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SectionVertex
    {
        public const int Size = 12;
        public const int GreedyFlagBit = 1 << 5;

        public byte X;
        public byte Y;
        public byte Z;
        public byte CornerAndFace;

        public Color32 BlockLight;

        public byte Layer;
        public byte Occlusion;
        public byte Sky;
        public byte StyleIndex;

        public int CornerIndex => CornerAndFace & 3;
        public int FaceIndex => (CornerAndFace >> 2) & 7;
        public bool IsGreedy => (CornerAndFace & GreedyFlagBit) != 0;

        public static byte PackCornerAndFace(int cornerIndex, int faceIndex, bool isGreedy)
        {
            return (byte)((cornerIndex & 3) | ((faceIndex & 7) << 2) | (isGreedy ? GreedyFlagBit : 0));
        }

        public static NativeArray<VertexAttributeDescriptor> CreateAttributes(Allocator allocator)
        {
            var attributes = new NativeArray<VertexAttributeDescriptor>(3, allocator, NativeArrayOptions.UninitializedMemory);
            attributes[0] = new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.UNorm8, 4);
            attributes[1] = new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4);
            attributes[2] = new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.UNorm8, 4);
            return attributes;
        }
    }
}

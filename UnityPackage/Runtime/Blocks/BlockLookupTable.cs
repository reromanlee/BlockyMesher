using System;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using UnityEngine;

namespace reromanlee.BlockyMesher.Blocks
{
    /// <summary>
    /// Flat native lookup arrays baked from a <see cref="BlockRegistry"/> for Burst lighting,
    /// meshing, and summary jobs. Unregistered block IDs resolve to <see cref="BlockDescriptor.Air"/>.
    /// </summary>
    internal struct BlockLookupTable : IDisposable
    {
        [ReadOnly] public NativeArray<BlockDescriptor> Blocks;
        [ReadOnly] public NativeArray<byte> FaceTextureLayers;
        [ReadOnly] public NativeArray<byte> FaceSurfaceStyles;
        [ReadOnly] public NativeArray<Color32> LightPalette;

        public BlockLookupTable(int idCount, int lightColorCount, Allocator allocator)
        {
            Blocks = new NativeArray<BlockDescriptor>(idCount, allocator);
            FaceTextureLayers = new NativeArray<byte>(idCount * FaceDirections.Count, allocator);
            FaceSurfaceStyles = new NativeArray<byte>(idCount * FaceDirections.Count, allocator);
            LightPalette = new NativeArray<Color32>(lightColorCount, allocator);
            for (int blockId = 0; blockId < idCount; blockId++)
            {
                Blocks[blockId] = BlockDescriptor.Air;
            }
        }

        public bool IsCreated => Blocks.IsCreated;

        public BlockDescriptor this[int blockId] => (uint)blockId < (uint)Blocks.Length ? Blocks[blockId] : Blocks[0];

        public byte FaceTextureLayer(int blockId, int faceIndex) => FaceTextureLayers[blockId * FaceDirections.Count + faceIndex];

        public byte FaceSurfaceStyle(int blockId, int faceIndex) => FaceSurfaceStyles[blockId * FaceDirections.Count + faceIndex];

        /// <summary>
        /// Compiles a <see cref="BlockDefinition"/> into a blittable <see cref="BlockDescriptor"/>.
        /// <see cref="RenderPass.None"/> omits <see cref="BlockFlags.IsVisible"/> and <see cref="BlockFlags.IsOpaque"/>
        /// so section meshing emits zero faces while lighting, colliders, raycasts, and storage stay active.
        /// </summary>
        public static BlockDescriptor CreateDescriptor(BlockDefinition block, byte lightColorIndex)
        {
            if (block == null)
            {
                return BlockDescriptor.Air;
            }

            BlockFlags flags = BlockFlags.None;
            if (block.renderPass != RenderPass.None)
            {
                flags |= BlockFlags.IsVisible;
                if (block.renderPass == RenderPass.Opaque)
                {
                    flags |= BlockFlags.IsOpaque;
                }
                else if (block.allowsLight)
                {
                    flags |= BlockFlags.AllowsLight;
                }
                if (block.hidesSameNeighborFaces)
                {
                    flags |= BlockFlags.HidesSameNeighbor;
                }
            }
            else if (block.allowsLight)
            {
                flags |= BlockFlags.AllowsLight;
            }

            if (block.isCollidable)
            {
                flags |= BlockFlags.IsCollidable;
            }

            return new BlockDescriptor
            {
                Flags = flags,
                Pass = block.renderPass,
                EmissionLevel = (byte)Mathf.Clamp(block.emissionLevel, 0, BlockDefinition.MaxEmissionLevel),
                LightColorIndex = block.emissionLevel > 0 ? lightColorIndex : (byte)0,
            };
        }

        public void Dispose()
        {
            if (Blocks.IsCreated)
            {
                Blocks.Dispose();
                Blocks = default;
            }
            if (FaceTextureLayers.IsCreated)
            {
                FaceTextureLayers.Dispose();
                FaceTextureLayers = default;
            }
            if (FaceSurfaceStyles.IsCreated)
            {
                FaceSurfaceStyles.Dispose();
                FaceSurfaceStyles = default;
            }
            if (LightPalette.IsCreated)
            {
                LightPalette.Dispose();
                LightPalette = default;
            }
        }
    }
}

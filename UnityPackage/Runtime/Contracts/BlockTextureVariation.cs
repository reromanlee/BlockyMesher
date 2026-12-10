using System;
using reromanlee.BlockyMesher.Common.Coordinates;
using UnityEngine;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>
    /// Per-block GPU texture variation rules breaking visible tile repetition while preserving 100% greedy meshing
    /// and 12-byte SectionVertex storage.
    /// </summary>
    [Serializable]
    public struct BlockTextureVariation
    {
        public const int MaxVariantCount = 16;
        public const float MaxBrightnessJitter = 0.25f;

        [Tooltip("Orientation symmetry applied to Up and Down faces (RotateAndMirror gives 8 orientations).")]
        public BlockVariationMode topBottomMode;

        [Tooltip("Orientation symmetry applied to Right, Left, Forward, and Back faces (use MirrorHorizontal for directional grass sides or planks).")]
        public BlockVariationMode sideMode;

        [Tooltip("Apply a crisp texel-aligned random UV shift on seamless textures (up to 2,048 pixel arrangements from 1 tile).")]
        public bool hasTexelOffset;

        [Tooltip("Faces receiving texel-aligned UV offset when hasTexelOffset is enabled.")]
        public BlockFaceMask texelOffsetFaces;

        [Tooltip("Number of consecutive Texture2DArray slices (1..16) starting at each face's base texture layer.")]
        [Range(1, MaxVariantCount)] public int variantCount;

        [Tooltip("Faces allowed to pick across consecutive variant slices when variantCount > 1.")]
        public BlockFaceMask variantFaces;

        [Tooltip("Subtle per-block brightness jitter (+/- fraction, 0 = off, up to 0.25).")]
        [Range(0f, MaxBrightnessJitter)] public float brightnessJitter;

        public static BlockTextureVariation Default => new BlockTextureVariation
        {
            topBottomMode = BlockVariationMode.None,
            sideMode = BlockVariationMode.None,
            hasTexelOffset = false,
            texelOffsetFaces = BlockFaceMask.All,
            variantCount = 1,
            variantFaces = BlockFaceMask.All,
            brightnessJitter = 0f,
        };

        public int EffectiveVariantCount => Mathf.Clamp(variantCount <= 0 ? 1 : variantCount, 1, MaxVariantCount);

        public float EffectiveBrightnessJitter => Mathf.Clamp(brightnessJitter, 0f, MaxBrightnessJitter);

        public BlockVariationMode ModeFor(FaceDirection face)
        {
            return face == FaceDirection.Up || face == FaceDirection.Down ? topBottomMode : sideMode;
        }

        public bool HasTexelOffsetOn(FaceDirection face)
        {
            return hasTexelOffset && ((int)texelOffsetFaces & (1 << (int)face)) != 0;
        }

        public int VariantCountOn(FaceDirection face)
        {
            int count = EffectiveVariantCount;
            if (count <= 1 || ((int)variantFaces & (1 << (int)face)) == 0)
            {
                return 1;
            }
            return count;
        }

        public void Clamp()
        {
            variantCount = EffectiveVariantCount;
            brightnessJitter = EffectiveBrightnessJitter;
        }
    }
}

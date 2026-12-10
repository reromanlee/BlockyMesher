using System;
using reromanlee.BlockyMesher.Common.Coordinates;
using UnityEngine;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>
    /// Optional seeded sub-biome color tint driven by lightweight GPU value noise and a baked Unity Gradient LUT
    /// with zero extra world/block storage.
    /// </summary>
    [Serializable]
    public struct BlockSubBiomeTint
    {
        public const float MinScaleBlocks = 1f;
        public const float MaxScaleBlocks = 255f;
        public const float DefaultScaleBlocks = 24f;

        [Tooltip("Enable seeded sub-biome gradient tinting on matching faces of this block.")]
        public bool isEnabled;

        [Tooltip("Faces receiving the sub-biome gradient tint (for example Up only on Grass so dirt stays untinted).")]
        public BlockFaceMask faces;

        [Tooltip("Color gradient sampled across [0, 1] from low-frequency seeded world noise.")]
        public Gradient gradient;

        [Tooltip("Blend factor between original texture albedo (0) and full gradient tint (1).")]
        [Range(0f, 1f)] public float strength;

        [Tooltip("Horizontal noise wavelength in blocks (1..255; larger values yield broader, softer sub-biomes).")]
        [Range(MinScaleBlocks, MaxScaleBlocks)] public float scaleBlocks;

        [Tooltip("Vertical Y influence mixed into the 2D noise domain (0 = pure 2D XZ biomes, > 0 varies underground cliffs and caves).")]
        [Range(0f, 1f)] public float verticalInfluence;

        [Tooltip("Snap tint sampling to whole integer blocks (Minecraft biome style) instead of blending smoothly across block faces.")]
        public bool isSnappedToBlocks;

        public static BlockSubBiomeTint CreateDefault()
        {
            var defaultGradient = new Gradient();
            defaultGradient.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(Color.white, 1f),
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(1f, 1f),
                });
            return new BlockSubBiomeTint
            {
                isEnabled = false,
                faces = BlockFaceMask.All,
                gradient = defaultGradient,
                strength = 1f,
                scaleBlocks = DefaultScaleBlocks,
                verticalInfluence = 0f,
                isSnappedToBlocks = false,
            };
        }

        public float EffectiveStrength => Mathf.Clamp01(strength);

        public float EffectiveScaleBlocks => scaleBlocks <= 0f
            ? DefaultScaleBlocks
            : Mathf.Clamp(scaleBlocks, MinScaleBlocks, MaxScaleBlocks);

        public float EffectiveVerticalInfluence => Mathf.Clamp01(verticalInfluence);

        public bool AppliesTo(FaceDirection face)
        {
            return isEnabled && EffectiveStrength > 0.001f && ((int)faces & (1 << (int)face)) != 0;
        }

        public Color Evaluate(float sample)
        {
            return gradient != null ? gradient.Evaluate(Mathf.Clamp01(sample)) : Color.white;
        }

        public void Clamp()
        {
            strength = EffectiveStrength;
            scaleBlocks = EffectiveScaleBlocks;
            verticalInfluence = EffectiveVerticalInfluence;
            if (gradient == null)
            {
                gradient = CreateDefault().gradient;
            }
        }
    }
}

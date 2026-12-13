using System;
using System.Collections.Generic;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Blocks
{
    /// <summary>
    /// Registry of block definitions, texture arrays, surface variation/tint LUTs, and shared render-pass materials
    /// for landscapes. Landscapes sharing a registry share its material instances for batching.
    /// </summary>
    [CreateAssetMenu(fileName = "BlockRegistry", menuName = "BlockyMesher/Block Registry")]
    public sealed class BlockRegistry : ScriptableObject
    {
        public const int MaxLightColors = 16;

        /// <summary>WebGL 2 guarantees 256 Texture2DArray layers, and vertices pack the layer index into a byte.</summary>
        public const int MaxTextureLayers = 256;

        /// <summary>Style index 0 is reserved for unstyled faces; 1..255 hold unique active variation/tint profiles.</summary>
        public const int MaxSurfaceStyles = 255;

        public const string ShaderName = "reromanlee/BlockyMesher/Blocks";
        public const string CrackShaderName = "reromanlee/BlockyMesher/Crack";
        public const string AmbientOcclusionTexturePath = "Packages/com.reromanlee.blockymesher/Runtime/Rendering/Textures/BlockOcclusion.png";
        public const string CrackTexturesPath = "Packages/com.reromanlee.blockymesher/Runtime/Rendering/Textures/BlockBreaking.png";

        internal const string VariationKeyword = "_BLOCK_VARIATION_ON";
        internal const string TintKeyword = "_BLOCK_TINT_ON";
        internal const string CutawayKeyword = "_BLOCK_CUTAWAY_ON";

        private const int RenderPassCount = 3;
        private const int PassMaskCombinationCount = 1 << RenderPassCount;
        private const int GradientLutWidth = 64;
        private const int StyleLutWidth = 2;

        private const byte StyleFlagTexelOffset = 1 << 2;
        private const byte StyleFlagSnapToBlocks = 1 << 3;
        private const byte StyleFlagHasTint = 1 << 4;

        private struct SurfaceStyleEntry : IEquatable<SurfaceStyleEntry>
        {
            public byte Flags;
            public byte VariantCount;
            public byte BrightnessJitter;
            public byte TintStrength;
            public byte TintScaleBlocks;
            public byte VerticalInfluence;
            public byte TintRowIndex;

            public bool HasVariation => (Flags & 3) != 0
                || (Flags & StyleFlagTexelOffset) != 0
                || VariantCount > 1
                || BrightnessJitter > 0;

            public bool HasTint => (Flags & StyleFlagHasTint) != 0 && TintRowIndex > 0 && TintStrength > 0;

            public bool Equals(SurfaceStyleEntry other)
            {
                return Flags == other.Flags
                    && VariantCount == other.VariantCount
                    && BrightnessJitter == other.BrightnessJitter
                    && TintStrength == other.TintStrength
                    && TintScaleBlocks == other.TintScaleBlocks
                    && VerticalInfluence == other.VerticalInfluence
                    && TintRowIndex == other.TintRowIndex;
            }

            public override bool Equals(object obj) => obj is SurfaceStyleEntry other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = Flags;
                    hash = (hash * 397) ^ VariantCount;
                    hash = (hash * 397) ^ BrightnessJitter;
                    hash = (hash * 397) ^ TintStrength;
                    hash = (hash * 397) ^ TintScaleBlocks;
                    hash = (hash * 397) ^ VerticalInfluence;
                    hash = (hash * 397) ^ TintRowIndex;
                    return hash;
                }
            }
        }

        private sealed class CompiledSurfaceStyles
        {
            public readonly List<SurfaceStyleEntry> Styles = new List<SurfaceStyleEntry>();
            public readonly List<Color32[]> GradientRows = new List<Color32[]>();
            public readonly Dictionary<SurfaceStyleEntry, byte> StyleLookup = new Dictionary<SurfaceStyleEntry, byte>();
            public bool HasAnyVariation;
            public bool HasAnyTint;
            public int OverflowStyleCount;
            public int OverflowGradientCount;

            public CompiledSurfaceStyles()
            {
                Styles.Add(new SurfaceStyleEntry
                {
                    VariantCount = 1,
                    TintScaleBlocks = (byte)BlockSubBiomeTint.DefaultScaleBlocks,
                });
                var whiteRow = new Color32[GradientLutWidth];
                for (int index = 0; index < GradientLutWidth; index++)
                {
                    whiteRow[index] = new Color32(255, 255, 255, 255);
                }
                GradientRows.Add(whiteRow);
            }

            public byte RegisterFace(BlockDefinition block, FaceDirection face)
            {
                BlockVariationMode mode = block.textureVariation.ModeFor(face);
                bool hasTexelOffset = block.textureVariation.HasTexelOffsetOn(face);
                int variantCount = block.textureVariation.VariantCountOn(face);
                byte jitterByte = (byte)Mathf.Clamp(
                    Mathf.RoundToInt((block.textureVariation.EffectiveBrightnessJitter / BlockTextureVariation.MaxBrightnessJitter) * 255f),
                    0,
                    255);

                bool hasTint = block.subBiomeTint.AppliesTo(face);
                byte tintStrengthByte = hasTint ? (byte)Mathf.Clamp(Mathf.RoundToInt(block.subBiomeTint.EffectiveStrength * 255f), 0, 255) : (byte)0;
                if (tintStrengthByte == 0)
                {
                    hasTint = false;
                }

                if (mode == BlockVariationMode.None && !hasTexelOffset && variantCount <= 1 && jitterByte == 0 && !hasTint)
                {
                    return 0;
                }

                byte tintRowIndex = 0;
                if (hasTint)
                {
                    tintRowIndex = RegisterGradient(block.subBiomeTint);
                    if (tintRowIndex == 0)
                    {
                        hasTint = false;
                        tintStrengthByte = 0;
                    }
                }

                if (mode == BlockVariationMode.None && !hasTexelOffset && variantCount <= 1 && jitterByte == 0 && !hasTint)
                {
                    return 0;
                }

                byte flags = (byte)(((int)mode & 3)
                    | (hasTexelOffset ? StyleFlagTexelOffset : 0)
                    | (hasTint && block.subBiomeTint.isSnappedToBlocks ? StyleFlagSnapToBlocks : 0)
                    | (hasTint ? StyleFlagHasTint : 0));

                var entry = new SurfaceStyleEntry
                {
                    Flags = flags,
                    VariantCount = (byte)Mathf.Clamp(variantCount, 1, BlockTextureVariation.MaxVariantCount),
                    BrightnessJitter = jitterByte,
                    TintStrength = tintStrengthByte,
                    TintScaleBlocks = (byte)Mathf.Clamp(Mathf.RoundToInt(block.subBiomeTint.EffectiveScaleBlocks), 1, 255),
                    VerticalInfluence = hasTint ? (byte)Mathf.Clamp(Mathf.RoundToInt(block.subBiomeTint.EffectiveVerticalInfluence * 255f), 0, 255) : (byte)0,
                    TintRowIndex = tintRowIndex,
                };

                if (StyleLookup.TryGetValue(entry, out byte existingIndex))
                {
                    return existingIndex;
                }

                if (Styles.Count > MaxSurfaceStyles)
                {
                    OverflowStyleCount++;
                    return 0;
                }

                byte assignedIndex = (byte)Styles.Count;
                Styles.Add(entry);
                StyleLookup.Add(entry, assignedIndex);
                if (entry.HasVariation)
                {
                    HasAnyVariation = true;
                }
                if (entry.HasTint)
                {
                    HasAnyTint = true;
                }
                return assignedIndex;
            }

            private byte RegisterGradient(BlockSubBiomeTint tint)
            {
                var sampled = new Color32[GradientLutWidth];
                for (int index = 0; index < GradientLutWidth; index++)
                {
                    sampled[index] = tint.Evaluate(index / (float)(GradientLutWidth - 1));
                }

                for (int rowIndex = 1; rowIndex < GradientRows.Count; rowIndex++)
                {
                    if (AreRowsEqual(GradientRows[rowIndex], sampled))
                    {
                        return (byte)rowIndex;
                    }
                }

                if (GradientRows.Count > MaxSurfaceStyles)
                {
                    OverflowGradientCount++;
                    return 0;
                }

                byte assignedRow = (byte)GradientRows.Count;
                GradientRows.Add(sampled);
                return assignedRow;
            }

            private static bool AreRowsEqual(Color32[] left, Color32[] right)
            {
                for (int index = 0; index < GradientLutWidth; index++)
                {
                    if (left[index].r != right[index].r
                        || left[index].g != right[index].g
                        || left[index].b != right[index].b
                        || left[index].a != right[index].a)
                    {
                        return false;
                    }
                }
                return true;
            }
        }

        private static readonly int TexturesPropertyId = Shader.PropertyToID("_Textures");
        private static readonly int OcclusionPropertyId = Shader.PropertyToID("_Occlusion");
        private static readonly int SurfaceStyleDataPropertyId = Shader.PropertyToID("_SurfaceStyleData");
        private static readonly int TintGradientsPropertyId = Shader.PropertyToID("_TintGradients");
        private static readonly int RegistryWorldSeedPropertyId = Shader.PropertyToID("_RegistryWorldSeed");
        private static readonly int OcclusionStrengthPropertyId = Shader.PropertyToID("_OcclusionStrength");
        private static readonly int DirectionalShadingPropertyId = Shader.PropertyToID("_DirectionalShading");
        private static readonly int MinimumLightPropertyId = Shader.PropertyToID("_MinimumLight");
        private static readonly int DarkestLightColorPropertyId = Shader.PropertyToID("_DarkestLightColor");
        private static readonly int LightFalloffPropertyId = Shader.PropertyToID("_LightFalloff");
        private static readonly int CutoffPropertyId = Shader.PropertyToID("_Cutoff");
        private static readonly int SourceBlendPropertyId = Shader.PropertyToID("_SrcBlend");
        private static readonly int DestinationBlendPropertyId = Shader.PropertyToID("_DstBlend");
        private static readonly int DepthWritePropertyId = Shader.PropertyToID("_ZWrite");
        private static readonly Material[] EmptyMaterials = Array.Empty<Material>();

        [Tooltip("Block definitions usable in landscapes. Air (ID 0) is built in.")]
        public BlockDefinition[] blocks = Array.Empty<BlockDefinition>();

        [Tooltip("Block texture array (grid PNG imported as Texture Shape 2D Array with Wrap Mode Repeat).")]
        public Texture2DArray textures;

        [Header("Rendering")]
        [Tooltip("Block shader. Populated automatically in the Editor.")]
        public Shader shader;

        [Tooltip("Prebaked ambient occlusion Texture2DArray. Populated automatically in the Editor.")]
        public Texture2DArray ambientOcclusion;

        [Tooltip("Crack overlay shader. Populated automatically in the Editor.")]
        public Shader crackShader;

        [Tooltip("Crack stage Texture2DArray ordered lightest first. Populated automatically in the Editor.")]
        public Texture2DArray cracks;

        [Header("Shading")]
        [Tooltip("Strength of prebaked corner ambient occlusion (0 = off, 1 = full).")]
        [Range(0f, 1f)] public float occlusionStrength = 1f;

        [Tooltip("Minecraft-style directional face shading contrast (0 = flat, 1 = full top/side/bottom contrast).")]
        [Range(0f, 1f)] public float directionalShading;

        [Tooltip("Minimum ambient light floor in unlit caves (0..1).")]
        [Range(0f, 1f)] public float minimumLight;

        [Tooltip("Custom darkest ambient light color for unlit caves (for example dark slate so cave geometry stays readable). Overridden when BlockLighting.DarkestLightColor has alpha > 0.")]
        public Color darkestLightColor = Color.black;

        [Tooltip("Smooth darkness falloff curve (0 = linear, 0.5 = quadratic t^2, 1 = cubic t^3). Higher values taper dim levels gently into total darkness.")]
        [Range(0f, 1f)] public float lightFalloff = 0.5f;

        [Tooltip("Alpha cutoff threshold for Cutout render-pass blocks.")]
        [Range(0f, 1f)] public float alphaCutoff = 0.5f;

        [Header("Surface Variation and Sub-Biome Tint")]
        [Tooltip("Enable GPU per-block texture variation (orientation, texel shift, multi-tile variants, jitter). Disable on low-end devices to strip variation shader cost to zero.")]
        public bool isTextureVariationEnabled = true;

        [Tooltip("Enable seeded GPU sub-biome Gradient tinting. Disable on low-end devices to strip tint shader cost to zero.")]
        public bool isSubBiomeTintEnabled = true;

        [Tooltip("Optional per-registry world seed for surface variation and sub-biome tinting (0 inherits TerrainGenerator.seed or BlockSurface.WorldSeed).")]
        public uint worldSeed;

        // Unity serializes private fields across script reloads; keep transient runtime caches non-serialized.
        [NonSerialized] private Material[] materials;
        [NonSerialized] private readonly Material[][] materialsByPasses = new Material[PassMaskCombinationCount][];
        [NonSerialized] private Texture2D surfaceStyleDataTexture;
        [NonSerialized] private Texture2D tintGradientsTexture;
        [NonSerialized] private bool? variationQualityOverride;
        [NonSerialized] private bool? tintQualityOverride;
        [NonSerialized] private readonly List<UnityEngine.Object> cutawayOwners = new List<UnityEngine.Object>();
        [NonSerialized] private bool hasLoggedMissingShader;

        public float OcclusionStrength
        {
            get => occlusionStrength;
            set
            {
                occlusionStrength = Mathf.Clamp01(value);
                ApplyMaterialSettings();
            }
        }

        public float DirectionalShading
        {
            get => directionalShading;
            set
            {
                directionalShading = Mathf.Clamp01(value);
                ApplyMaterialSettings();
            }
        }

        public float MinimumLight
        {
            get => minimumLight;
            set
            {
                minimumLight = Mathf.Clamp01(value);
                ApplyMaterialSettings();
            }
        }

        public Color DarkestLightColor
        {
            get => darkestLightColor;
            set
            {
                darkestLightColor = value;
                ApplyMaterialSettings();
            }
        }

        public float LightFalloff
        {
            get => lightFalloff;
            set
            {
                lightFalloff = Mathf.Clamp01(value);
                ApplyMaterialSettings();
            }
        }

        public float AlphaCutoff
        {
            get => alphaCutoff;
            set
            {
                alphaCutoff = Mathf.Clamp01(value);
                ApplyMaterialSettings();
            }
        }

        public bool IsTextureVariationEnabled
        {
            get => isTextureVariationEnabled;
            set
            {
                isTextureVariationEnabled = value;
                ApplyMaterialSettings();
            }
        }

        public bool IsSubBiomeTintEnabled
        {
            get => isSubBiomeTintEnabled;
            set
            {
                isSubBiomeTintEnabled = value;
                ApplyMaterialSettings();
            }
        }

        public uint WorldSeed
        {
            get => worldSeed;
            set
            {
                worldSeed = value;
                ApplyMaterialSettings();
            }
        }

        internal Texture2D SurfaceStyleDataTexture => surfaceStyleDataTexture;
        internal Texture2D TintGradientsTexture => tintGradientsTexture;
        internal bool IsCutawayKeywordEnabled => HasActiveCutawayOwners();

        internal void SetCutawayOwner(UnityEngine.Object owner, bool isEnabled)
        {
            if (owner == null)
            {
                return;
            }

            PruneDestroyedCutawayOwners();
            int existingIndex = FindCutawayOwnerIndex(owner);
            if (isEnabled)
            {
                if (existingIndex < 0)
                {
                    cutawayOwners.Add(owner);
                }
            }
            else if (existingIndex >= 0)
            {
                cutawayOwners.RemoveAt(existingIndex);
            }

            SyncCutawayKeywordToMaterials();
        }

        /// <summary>Returns configuration problems that cause rendering or persistence errors; empty when valid.</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            var owners = new Dictionary<int, BlockDefinition>();
            var lightColors = new HashSet<uint>();
            var compiledStyles = new CompiledSurfaceStyles();

            if (textures != null)
            {
                if (textures.depth > MaxTextureLayers)
                {
                    problems.Add($"The texture array has {textures.depth} layers, but at most {MaxTextureLayers} can be used.");
                }
                if (textures.wrapMode != TextureWrapMode.Repeat ||
                    textures.wrapModeU != TextureWrapMode.Repeat ||
                    textures.wrapModeV != TextureWrapMode.Repeat)
                {
                    problems.Add($"The block texture array wrap mode is {textures.wrapMode} (U={textures.wrapModeU}, V={textures.wrapModeV}); Repeat is required for greedy meshing UV tiling.");
                }
            }

            int layerCount = textures != null ? Mathf.Min(textures.depth, MaxTextureLayers) : MaxTextureLayers;
            if (blocks != null)
            {
                for (int blockIndex = 0; blockIndex < blocks.Length; blockIndex++)
                {
                    BlockDefinition block = blocks[blockIndex];
                    if (block == null)
                    {
                        problems.Add($"Entry {blockIndex} is empty.");
                        continue;
                    }
                    if (block.id < 1 || block.id > BlockDefinition.MaxId)
                    {
                        problems.Add($"{block.name}: id {block.id} is outside 1..{BlockDefinition.MaxId}.");
                    }
                    else if (owners.TryGetValue(block.id, out BlockDefinition owner))
                    {
                        problems.Add($"{block.name} and {owner.name} both use id {block.id}.");
                    }
                    else
                    {
                        owners.Add(block.id, block);
                    }

                    if (block.renderPass != RenderPass.None)
                    {
                        for (int faceIndex = 0; faceIndex < FaceDirections.Count; faceIndex++)
                        {
                            FaceDirection face = (FaceDirection)faceIndex;
                            int layer = block.textures[face];
                            if (layer < 0)
                            {
                                problems.Add($"{block.name}: {face} texture layer {layer} is negative.");
                            }
                            else if (layer >= layerCount)
                            {
                                problems.Add($"{block.name}: {face} texture layer {layer} doesn't exist, the texture array has {layerCount} layers.");
                            }
                            else
                            {
                                int variantCount = block.textureVariation.VariantCountOn(face);
                                if (variantCount > 1 && layer + variantCount > layerCount)
                                {
                                    problems.Add($"{block.name}: {face} uses {variantCount} texture variants starting at layer {layer}, exceeding the {layerCount} available texture layers.");
                                }
                            }

                            compiledStyles.RegisterFace(block, face);
                        }
                    }

                    if (block.emissionLevel > 0)
                    {
                        lightColors.Add(PackColor(block.lightColor));
                    }
                }
            }

            if (lightColors.Count > MaxLightColors)
            {
                problems.Add($"{lightColors.Count} different light colors are used, but a registry holds up to {MaxLightColors}.");
            }
            if (compiledStyles.OverflowStyleCount > 0)
            {
                problems.Add($"More than {MaxSurfaceStyles} unique block face surface styles are configured in one registry.");
            }
            if (compiledStyles.OverflowGradientCount > 0)
            {
                problems.Add($"More than {MaxSurfaceStyles} unique sub-biome tint gradients are configured in one registry.");
            }
            return problems;
        }

        /// <summary>
        /// Bakes valid block definitions into flat native lookup arrays for Burst jobs.
        /// Validation problems are logged and invalid or duplicate entries are skipped.
        /// </summary>
        internal BlockLookupTable Bake(Allocator allocator)
        {
            List<string> problems = Validate();
            for (int problemIndex = 0; problemIndex < problems.Count; problemIndex++)
            {
                Debug.LogError($"BlockRegistry '{name}': {problems[problemIndex]}", this);
            }

            int maxId = 0;
            var palette = new List<uint>();
            var validBlocks = new List<BlockDefinition>();
            var seenIds = new HashSet<int>();
            if (blocks != null)
            {
                for (int blockIndex = 0; blockIndex < blocks.Length; blockIndex++)
                {
                    BlockDefinition block = blocks[blockIndex];
                    if (block == null || block.id < 1 || block.id > BlockDefinition.MaxId || !seenIds.Add(block.id))
                    {
                        continue;
                    }
                    validBlocks.Add(block);
                    if (block.id > maxId)
                    {
                        maxId = block.id;
                    }
                    uint packedColor = PackColor(block.lightColor);
                    if (block.emissionLevel > 0 && !palette.Contains(packedColor) && palette.Count < MaxLightColors)
                    {
                        palette.Add(packedColor);
                    }
                }
            }
            if (palette.Count == 0)
            {
                palette.Add(PackColor(Color.white));
            }

            var compiledStyles = new CompiledSurfaceStyles();
            var table = new BlockLookupTable(maxId + 1, palette.Count, allocator);
            for (int colorIndex = 0; colorIndex < palette.Count; colorIndex++)
            {
                table.LightPalette[colorIndex] = UnpackColor(palette[colorIndex]);
            }

            for (int blockIndex = 0; blockIndex < validBlocks.Count; blockIndex++)
            {
                BlockDefinition block = validBlocks[blockIndex];
                int colorIndex = block.emissionLevel > 0 ? Mathf.Max(0, palette.IndexOf(PackColor(block.lightColor))) : 0;
                table.Blocks[block.id] = BlockLookupTable.CreateDescriptor(block, (byte)colorIndex);

                if (block.renderPass != RenderPass.None)
                {
                    int baseFaceOffset = block.id * FaceDirections.Count;
                    for (int faceIndex = 0; faceIndex < FaceDirections.Count; faceIndex++)
                    {
                        FaceDirection face = (FaceDirection)faceIndex;
                        int layer = block.textures[face];
                        table.FaceTextureLayers[baseFaceOffset + faceIndex] = (byte)Mathf.Clamp(layer, 0, MaxTextureLayers - 1);
                        table.FaceSurfaceStyles[baseFaceOffset + faceIndex] = compiledStyles.RegisterFace(block, face);
                    }
                }
            }

            if (materials != null)
            {
                SyncSurfaceLookupsToMaterials(compiledStyles);
            }
            return table;
        }

        /// <summary>Returns the shared material for one render pass, or null when headless or unshaded.</summary>
        public Material GetMaterial(RenderPass pass)
        {
            int passIndex = (int)pass;
            if ((uint)passIndex >= RenderPassCount || !EnsureMaterials())
            {
                return null;
            }
            return materials[passIndex];
        }

        /// <summary>Applies optional global quality overrides forwarded downward by root orchestrators.</summary>
        internal void ApplyQualityOverrides(bool? variationOverride, bool? tintOverride)
        {
            variationQualityOverride = variationOverride;
            tintQualityOverride = tintOverride;
            ApplyMaterialSettings();
        }

        /// <summary>Pushes current texture references, surface LUTs, keywords, and shading controls to all active shared materials.</summary>
        public void ApplyMaterialSettings()
        {
            if (materials == null)
            {
                return;
            }

            CompiledSurfaceStyles compiledStyles = CompileSurfaceStyles();
            SyncSurfaceLookupsToMaterials(compiledStyles);
            SyncCutawayKeywordToMaterials();

            float clampedOcclusion = Mathf.Clamp01(occlusionStrength);
            float clampedDirectional = Mathf.Clamp01(directionalShading);
            float clampedMinimum = Mathf.Clamp01(minimumLight);
            float clampedFalloff = Mathf.Clamp01(lightFalloff);
            float clampedCutoff = Mathf.Clamp01(alphaCutoff);
            Vector4 packedSeed = PackRegistrySeed(worldSeed);

            for (int passIndex = 0; passIndex < materials.Length; passIndex++)
            {
                Material material = materials[passIndex];
                if (material == null)
                {
                    continue;
                }
                material.SetTexture(TexturesPropertyId, textures);
                material.SetTexture(OcclusionPropertyId, ambientOcclusion);
                material.SetFloat(OcclusionStrengthPropertyId, clampedOcclusion);
                material.SetFloat(DirectionalShadingPropertyId, clampedDirectional);
                material.SetFloat(MinimumLightPropertyId, clampedMinimum);
                material.SetColor(DarkestLightColorPropertyId, darkestLightColor);
                material.SetFloat(LightFalloffPropertyId, clampedFalloff);
                material.SetFloat(CutoffPropertyId, clampedCutoff);
                material.SetVector(RegistryWorldSeedPropertyId, packedSeed);
            }
        }

        /// <summary>Returns cached pass-ordered materials for <paramref name="passMask"/>, or an empty array when unavailable.</summary>
        internal Material[] GetMaterials(int passMask)
        {
            int maskedPasses = passMask & (PassMaskCombinationCount - 1);
            if (maskedPasses == 0 || !EnsureMaterials())
            {
                return EmptyMaterials;
            }
            Material[] cached = materialsByPasses[maskedPasses];
            if (cached == null)
            {
                int materialCount = 0;
                for (int passIndex = 0; passIndex < RenderPassCount; passIndex++)
                {
                    if ((maskedPasses & (1 << passIndex)) != 0)
                    {
                        materialCount++;
                    }
                }
                cached = new Material[materialCount];
                int writeIndex = 0;
                for (int passIndex = 0; passIndex < RenderPassCount; passIndex++)
                {
                    if ((maskedPasses & (1 << passIndex)) != 0)
                    {
                        cached[writeIndex] = materials[passIndex];
                        writeIndex++;
                    }
                }
                materialsByPasses[maskedPasses] = cached;
            }
            return cached;
        }

        private CompiledSurfaceStyles CompileSurfaceStyles()
        {
            var compiledStyles = new CompiledSurfaceStyles();
            var seenIds = new HashSet<int>();
            if (blocks != null)
            {
                for (int blockIndex = 0; blockIndex < blocks.Length; blockIndex++)
                {
                    BlockDefinition block = blocks[blockIndex];
                    if (block == null || block.id < 1 || block.id > BlockDefinition.MaxId || !seenIds.Add(block.id) || block.renderPass == RenderPass.None)
                    {
                        continue;
                    }
                    for (int faceIndex = 0; faceIndex < FaceDirections.Count; faceIndex++)
                    {
                        compiledStyles.RegisterFace(block, (FaceDirection)faceIndex);
                    }
                }
            }
            return compiledStyles;
        }

        private void SyncSurfaceLookupsToMaterials(CompiledSurfaceStyles compiledStyles)
        {
            if (materials == null || !UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                return;
            }

            UploadSurfaceStyleTexture(compiledStyles.Styles);
            UploadTintGradientTexture(compiledStyles.GradientRows);

            bool shouldEnableVariation = (variationQualityOverride ?? isTextureVariationEnabled) && compiledStyles.HasAnyVariation;
            bool shouldEnableTint = (tintQualityOverride ?? isSubBiomeTintEnabled) && compiledStyles.HasAnyTint;

            for (int passIndex = 0; passIndex < materials.Length; passIndex++)
            {
                Material material = materials[passIndex];
                if (material == null)
                {
                    continue;
                }
                material.SetTexture(SurfaceStyleDataPropertyId, surfaceStyleDataTexture);
                material.SetTexture(TintGradientsPropertyId, tintGradientsTexture);
                if (shouldEnableVariation)
                {
                    material.EnableKeyword(VariationKeyword);
                }
                else
                {
                    material.DisableKeyword(VariationKeyword);
                }
                if (shouldEnableTint)
                {
                    material.EnableKeyword(TintKeyword);
                }
                else
                {
                    material.DisableKeyword(TintKeyword);
                }
            }
        }

        private void UploadSurfaceStyleTexture(List<SurfaceStyleEntry> styles)
        {
            int height = Mathf.Max(1, styles.Count);
            if (surfaceStyleDataTexture == null || surfaceStyleDataTexture.height != height)
            {
                UnityObjectLifecycle.Destroy(surfaceStyleDataTexture);
                surfaceStyleDataTexture = new Texture2D(StyleLutWidth, height, TextureFormat.RGBA32, false, true)
                {
                    name = $"{name} (SurfaceStyleData)",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = UnityObjectLifecycle.TransientAssetHideFlags,
                };
            }

            var pixels = new Color32[StyleLutWidth * height];
            for (int rowIndex = 0; rowIndex < styles.Count; rowIndex++)
            {
                SurfaceStyleEntry entry = styles[rowIndex];
                int basePixel = rowIndex * StyleLutWidth;
                pixels[basePixel] = new Color32(entry.Flags, entry.VariantCount, entry.BrightnessJitter, entry.TintStrength);
                pixels[basePixel + 1] = new Color32(entry.TintScaleBlocks, entry.VerticalInfluence, entry.TintRowIndex, 255);
            }
            surfaceStyleDataTexture.SetPixels32(pixels);
            surfaceStyleDataTexture.Apply(false, false);
        }

        private void UploadTintGradientTexture(List<Color32[]> gradientRows)
        {
            int height = Mathf.Max(1, gradientRows.Count);
            if (tintGradientsTexture == null || tintGradientsTexture.height != height)
            {
                UnityObjectLifecycle.Destroy(tintGradientsTexture);
                tintGradientsTexture = new Texture2D(GradientLutWidth, height, TextureFormat.RGBA32, false, false)
                {
                    name = $"{name} (TintGradients)",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = UnityObjectLifecycle.TransientAssetHideFlags,
                };
            }

            var pixels = new Color32[GradientLutWidth * height];
            for (int rowIndex = 0; rowIndex < gradientRows.Count; rowIndex++)
            {
                Array.Copy(gradientRows[rowIndex], 0, pixels, rowIndex * GradientLutWidth, GradientLutWidth);
            }
            tintGradientsTexture.SetPixels32(pixels);
            tintGradientsTexture.Apply(false, false);
        }

        private bool EnsureMaterials()
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                return false;
            }
            if (AreMaterialsReady())
            {
                return true;
            }

            ReleaseMaterials();
            if (shader == null)
            {
                shader = Shader.Find(ShaderName);
                if (shader == null)
                {
                    if (!hasLoggedMissingShader)
                    {
                        hasLoggedMissingShader = true;
                        Debug.LogError($"BlockRegistry '{name}' has no shader, and '{ShaderName}' is not included in the build.", this);
                    }
                    return false;
                }
            }

            hasLoggedMissingShader = false;
            materials = new Material[RenderPassCount];
            HideFlags materialHideFlags = UnityObjectLifecycle.TransientAssetHideFlags;
            for (int passIndex = 0; passIndex < RenderPassCount; passIndex++)
            {
                RenderPass pass = (RenderPass)passIndex;
                Material material = new Material(shader)
                {
                    name = $"{name} ({pass})",
                    hideFlags = materialHideFlags,
                };
                SetUpPass(material, pass);
                materials[passIndex] = material;
            }
            ApplyMaterialSettings();
            return true;
        }

        private bool AreMaterialsReady()
        {
            if (materials == null || materials.Length != RenderPassCount)
            {
                return false;
            }
            for (int passIndex = 0; passIndex < RenderPassCount; passIndex++)
            {
                Material material = materials[passIndex];
                if (material == null)
                {
                    return false;
                }
                if (shader != null && material.shader != shader)
                {
                    return false;
                }
            }
            return true;
        }

        private void ReleaseMaterials()
        {
            if (materials != null)
            {
                for (int passIndex = 0; passIndex < materials.Length; passIndex++)
                {
                    UnityObjectLifecycle.Destroy(materials[passIndex]);
                }
                materials = null;
            }
            UnityObjectLifecycle.Destroy(surfaceStyleDataTexture);
            surfaceStyleDataTexture = null;
            UnityObjectLifecycle.Destroy(tintGradientsTexture);
            tintGradientsTexture = null;
            Array.Clear(materialsByPasses, 0, materialsByPasses.Length);
        }

        private static void SetUpPass(Material material, RenderPass pass)
        {
            bool isTransparent = pass == RenderPass.Transparent;
            material.SetFloat(SourceBlendPropertyId, (float)(isTransparent ? BlendMode.SrcAlpha : BlendMode.One));
            material.SetFloat(DestinationBlendPropertyId, (float)(isTransparent ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
            material.SetFloat(DepthWritePropertyId, isTransparent ? 0f : 1f);
            if (pass == RenderPass.Cutout)
            {
                material.EnableKeyword("_ALPHATEST_ON");
            }
            else
            {
                material.DisableKeyword("_ALPHATEST_ON");
            }
            material.renderQueue = pass switch
            {
                RenderPass.Opaque => (int)RenderQueue.Geometry,
                RenderPass.Cutout => (int)RenderQueue.AlphaTest,
                _ => (int)RenderQueue.Transparent,
            };
            material.SetOverrideTag("RenderType", pass switch
            {
                RenderPass.Opaque => "Opaque",
                RenderPass.Cutout => "TransparentCutout",
                _ => "Transparent",
            });
        }

        private void OnValidate()
        {
            occlusionStrength = Mathf.Clamp01(occlusionStrength);
            directionalShading = Mathf.Clamp01(directionalShading);
            minimumLight = Mathf.Clamp01(minimumLight);
            lightFalloff = Mathf.Clamp01(lightFalloff);
            alphaCutoff = Mathf.Clamp01(alphaCutoff);
#if UNITY_EDITOR
            if (shader == null)
            {
                shader = Shader.Find(ShaderName);
            }
            if (crackShader == null)
            {
                crackShader = Shader.Find(CrackShaderName);
            }
            if (ambientOcclusion == null)
            {
                ambientOcclusion = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2DArray>(AmbientOcclusionTexturePath);
            }
            if (cracks == null)
            {
                cracks = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2DArray>(CrackTexturesPath);
            }
#endif
            if (shader != null)
            {
                hasLoggedMissingShader = false;
            }
            ApplyMaterialSettings();
        }

        private void OnDisable()
        {
            ReleaseMaterials();
            cutawayOwners.Clear();
            variationQualityOverride = null;
            tintQualityOverride = null;
            hasLoggedMissingShader = false;
        }

        private bool HasActiveCutawayOwners()
        {
            PruneDestroyedCutawayOwners();
            return cutawayOwners.Count > 0;
        }

        private void PruneDestroyedCutawayOwners()
        {
            for (int index = cutawayOwners.Count - 1; index >= 0; index--)
            {
                if (cutawayOwners[index] == null)
                {
                    cutawayOwners.RemoveAt(index);
                }
            }
        }

        private int FindCutawayOwnerIndex(UnityEngine.Object owner)
        {
            for (int index = 0; index < cutawayOwners.Count; index++)
            {
                if (ReferenceEquals(cutawayOwners[index], owner))
                {
                    return index;
                }
            }
            return -1;
        }

        private void SyncCutawayKeywordToMaterials()
        {
            if (materials == null || !UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                return;
            }

            bool shouldEnableCutaway = HasActiveCutawayOwners();
            for (int passIndex = 0; passIndex < materials.Length; passIndex++)
            {
                Material material = materials[passIndex];
                if (material == null)
                {
                    continue;
                }
                if (shouldEnableCutaway)
                {
                    material.EnableKeyword(CutawayKeyword);
                }
                else
                {
                    material.DisableKeyword(CutawayKeyword);
                }
            }
        }

        private static Vector4 PackRegistrySeed(uint seed)
        {
            uint hash = seed ^ 0x9E3779B9u;
            hash ^= hash >> 16;
            hash *= 0x85EBCA6Bu;
            hash ^= hash >> 13;
            hash *= 0xC2B2AE35u;
            hash ^= hash >> 16;
            float offsetX = (hash & 0x3FFFu) * 0.137f;
            float offsetZ = ((hash >> 14) & 0x3FFFu) * 0.173f;
            float seedLow = hash & 0xFFFFu;
            return new Vector4(offsetX, offsetZ, seedLow, seed != 0u ? 1f : 0f);
        }

        private static uint PackColor(Color color)
        {
            Color32 colorBytes = color;
            return (uint)(colorBytes.r | (colorBytes.g << 8) | (colorBytes.b << 16));
        }

        private static Color32 UnpackColor(uint packedColor)
        {
            return new Color32((byte)packedColor, (byte)(packedColor >> 8), (byte)(packedColor >> 16), 255);
        }
    }
}

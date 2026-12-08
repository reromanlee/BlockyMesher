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
    /// Registry of block definitions, texture arrays, and shared render-pass materials for landscapes.
    /// Landscapes sharing a registry share its material instances for batching.
    /// </summary>
    [CreateAssetMenu(fileName = "BlockRegistry", menuName = "BlockyMesher/Block Registry")]
    public sealed class BlockRegistry : ScriptableObject
    {
        public const int MaxLightColors = 16;

        /// <summary>WebGL 2 guarantees 256 Texture2DArray layers, and vertices pack the layer index into a byte.</summary>
        public const int MaxTextureLayers = 256;

        public const string ShaderName = "reromanlee/BlockyMesher/Blocks";
        public const string CrackShaderName = "reromanlee/BlockyMesher/Crack";
        public const string AmbientOcclusionTexturePath = "Packages/com.reromanlee.blockymesher/Runtime/Rendering/Textures/BlockOcclusion.png";
        public const string CrackTexturesPath = "Packages/com.reromanlee.blockymesher/Runtime/Rendering/Textures/BlockBreaking.png";

        private const int RenderPassCount = 3;
        private const int PassMaskCombinationCount = 1 << RenderPassCount;

        private static readonly int TexturesPropertyId = Shader.PropertyToID("_Textures");
        private static readonly int OcclusionPropertyId = Shader.PropertyToID("_Occlusion");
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

        [Tooltip("Smooth perceptual falloff lift on dim light levels (0 = linear, 1 = soft quadratic ease-out).")]
        [Range(0f, 1f)] public float lightFalloff;

        [Tooltip("Alpha cutoff threshold for Cutout render-pass blocks.")]
        [Range(0f, 1f)] public float alphaCutoff = 0.5f;

        // Unity serializes private fields across script reloads; keep transient runtime caches non-serialized.
        [NonSerialized] private Material[] materials;
        [NonSerialized] private readonly Material[][] materialsByPasses = new Material[PassMaskCombinationCount][];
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

        /// <summary>Returns configuration problems that cause rendering or persistence errors; empty when valid.</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            var owners = new Dictionary<int, BlockDefinition>();
            var lightColors = new HashSet<uint>();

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

            var table = new BlockLookupTable(maxId + 1, palette.Count, allocator);
            for (int colorIndex = 0; colorIndex < palette.Count; colorIndex++)
            {
                table.LightPalette[colorIndex] = UnpackColor(palette[colorIndex]);
            }

            for (int blockIndex = 0; blockIndex < validBlocks.Count; blockIndex++)
            {
                BlockDefinition block = validBlocks[blockIndex];
                BlockFlags flags = BlockFlags.IsVisible;
                if (block.renderPass == RenderPass.Opaque)
                {
                    flags |= BlockFlags.IsOpaque;
                }
                else if (block.allowsLight)
                {
                    flags |= BlockFlags.AllowsLight;
                }
                if (block.isCollidable)
                {
                    flags |= BlockFlags.IsCollidable;
                }
                if (block.hidesSameNeighborFaces)
                {
                    flags |= BlockFlags.HidesSameNeighbor;
                }

                int colorIndex = block.emissionLevel > 0 ? Mathf.Max(0, palette.IndexOf(PackColor(block.lightColor))) : 0;
                table.Blocks[block.id] = new BlockDescriptor
                {
                    Flags = flags,
                    Pass = block.renderPass,
                    EmissionLevel = (byte)Mathf.Clamp(block.emissionLevel, 0, BlockDefinition.MaxEmissionLevel),
                    LightColorIndex = (byte)colorIndex,
                };

                int baseFaceOffset = block.id * FaceDirections.Count;
                for (int faceIndex = 0; faceIndex < FaceDirections.Count; faceIndex++)
                {
                    int layer = block.textures[(FaceDirection)faceIndex];
                    table.FaceTextureLayers[baseFaceOffset + faceIndex] = (byte)Mathf.Clamp(layer, 0, MaxTextureLayers - 1);
                }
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

        /// <summary>Pushes current texture references and shading controls to all active shared materials.</summary>
        public void ApplyMaterialSettings()
        {
            if (materials == null)
            {
                return;
            }
            float clampedOcclusion = Mathf.Clamp01(occlusionStrength);
            float clampedDirectional = Mathf.Clamp01(directionalShading);
            float clampedMinimum = Mathf.Clamp01(minimumLight);
            float clampedFalloff = Mathf.Clamp01(lightFalloff);
            float clampedCutoff = Mathf.Clamp01(alphaCutoff);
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
            hasLoggedMissingShader = false;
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

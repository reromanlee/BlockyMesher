using UnityEngine;

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>
    /// Immutable asset definition of one block type. Derive from this class to attach game-specific
    /// metadata (durability, loot, audio) while keeping stable serialized block IDs.
    /// </summary>
    [CreateAssetMenu(fileName = "BlockDefinition", menuName = "BlockyMesher/Block Definition")]
    public class BlockDefinition : ScriptableObject
    {
        public const int MaxId = ushort.MaxValue;
        public const int MaxEmissionLevel = 15;

        [Tooltip("Stable block ID persisted in edits and patterns (1..65535; 0 is reserved for air).")]
        [Min(1)] public int id = 1;

        [Tooltip("Texture2DArray slice index displayed on each block face.")]
        public FaceTextureIndices textures;

        [Tooltip("Render pass; Opaque blocks occlude touching faces, cast ambient occlusion, and block light.")]
        public RenderPass renderPass = RenderPass.Opaque;

        [Tooltip("Whether light propagates through this block. Ignored when renderPass is Opaque.")]
        public bool allowsLight;

        [Tooltip("Emitted block light level (0 = none, up to Landscape.LightLevels, max 15).")]
        [Range(0, MaxEmissionLevel)] public int emissionLevel;

        [Tooltip("Emitted light color; up to 16 distinct colors per BlockRegistry.")]
        public Color lightColor = Color.white;

        [Tooltip("Whether this block participates in collider generation.")]
        public bool isCollidable = true;

        [Tooltip("Cull internal faces between adjacent blocks of identical ID (for example glass or water).")]
        public bool hidesSameNeighborFaces;

        [Tooltip("Per-block GPU texture variation breaking visible repetition without losing greedy meshing.")]
        public BlockTextureVariation textureVariation = BlockTextureVariation.Default;

        [Tooltip("Optional seeded sub-biome color gradient tinted on matching faces with zero extra world data.")]
        public BlockSubBiomeTint subBiomeTint = BlockSubBiomeTint.CreateDefault();

        protected virtual void OnValidate()
        {
            id = Mathf.Clamp(id, 1, MaxId);
            emissionLevel = Mathf.Clamp(emissionLevel, 0, MaxEmissionLevel);
            textureVariation.Clamp();
            subBiomeTint.Clamp();
        }
    }
}

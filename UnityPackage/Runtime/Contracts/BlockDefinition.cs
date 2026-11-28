using UnityEngine;
using UnityEngine.Serialization;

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

        [Tooltip("Stable block ID persisted in edits and patterns (1..65535; 0 is reserved for air).")]
        [Min(1)] public int id = 1;

        [Tooltip("Texture2DArray slice index displayed on each block face.")]
        public FaceTextureIndices textures;

        [Tooltip("Render pass; Opaque blocks occlude touching faces, cast ambient occlusion, and block light.")]
        public RenderPass renderPass = RenderPass.Opaque;

        [Tooltip("Whether light propagates through this block. Ignored when renderPass is Opaque.")]
        [FormerlySerializedAs("lightPasses")]
        public bool allowsLight;

        [Tooltip("Emitted block light level (0 = none, 7 = maximum).")]
        [FormerlySerializedAs("emission")]
        [Range(0, 7)] public int emissionLevel;

        [Tooltip("Emitted light color; up to 16 distinct colors per BlockRegistry.")]
        public Color lightColor = Color.white;

        [Tooltip("Whether this block participates in collider generation.")]
        [FormerlySerializedAs("collidable")]
        public bool isCollidable = true;

        [Tooltip("Cull internal faces between adjacent blocks of identical ID (for example glass or water).")]
        [FormerlySerializedAs("hideSameNeighborFaces")]
        public bool hidesSameNeighborFaces;

        protected virtual void OnValidate()
        {
            id = Mathf.Clamp(id, 1, MaxId);
            emissionLevel = Mathf.Clamp(emissionLevel, 0, 7);
        }
    }
}

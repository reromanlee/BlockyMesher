namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Physics collider representation generated for each section.</summary>
    public enum ColliderMode
    {
        /// <summary>No physics colliders; use voxel raycasts only.</summary>
        None = 0,

        /// <summary>Greedy-merged MeshCollider per section for static terrain.</summary>
        Mesh = 1,

        /// <summary>Merged BoxCollider set per section for dynamic Rigidbody landscapes.</summary>
        Boxes = 2,
    }
}

namespace reromanlee.BlockyMesher.Contracts
{
    /// <summary>Deterministic per-block UV orientation symmetry applied in BlockShader without breaking greedy meshing.</summary>
    public enum BlockVariationMode : byte
    {
        None = 0,
        MirrorHorizontal = 1,
        Rotate90 = 2,
        RotateAndMirror = 3,
    }
}

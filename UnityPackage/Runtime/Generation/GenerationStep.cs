using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace reromanlee.BlockyMesher.Generation
{
    /// <summary>
    /// Deterministic terrain generation stage that writes or modifies blocks inside one column.
    /// <see cref="TerrainGenerator"/> executes steps sequentially so later stages observe earlier
    /// writes. Identical seeds and column coordinates must produce identical block IDs because
    /// persisted player edits store deltas against generated output.
    /// </summary>
    public abstract class GenerationStep : ScriptableObject
    {
        /// <summary>
        /// Schedules block generation for <paramref name="column"/> after <paramref name="dependsOn"/>.
        /// Burst-compiled jobs run off the main thread; managed fallback implementations must call
        /// <c>dependsOn.Complete()</c>, write <paramref name="blocks"/>, and return <c>default</c>.
        /// </summary>
        /// <param name="column">Target column coordinates, height in blocks, and generator seed.</param>
        /// <param name="blocks">Column buffer of length 16 * HeightBlocks * 16 indexed by <see cref="ColumnContext.Index"/>.</param>
        /// <param name="dependsOn">Prerequisite job handle from earlier generation steps.</param>
        public abstract JobHandle Schedule(ColumnContext column, NativeArray<ushort> blocks, JobHandle dependsOn);
    }
}

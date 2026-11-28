using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Meshing
{
    /// <summary>Merged axis-aligned block box inside a section [Min, Max).</summary>
    internal struct BoxRange
    {
        public int3 Min;
        public int3 Max;
    }

    /// <summary>
    /// Builds a greedy-merged collision mesh using 16-bit slice bitmasks and zero dynamic axis indexing.
    /// Outputs float3 positions only for PhysX cooking.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct CollisionMeshJob : IJob
    {
        private static readonly ProfilerMarker Marker = new ProfilerMarker("BlockyMesher.CollisionMesh");

        [ReadOnly] public NativeArray<byte> Flags;
        public Mesh.MeshData Output;

        public void Execute()
        {
            using ProfilerMarker.AutoScope scope = Marker.Auto();
            var corners = new NativeList<float3>(128, Allocator.Temp);
            var rowMasks = new NativeArray<ushort>(SectionGrid.Size, Allocator.Temp);

            for (int faceIndex = 0; faceIndex < FaceDirections.Count; faceIndex++)
            {
                MergeFaceDirection(faceIndex, rowMasks, ref corners);
            }

            int vertexCount = corners.Length;
            var attributes = new NativeArray<VertexAttributeDescriptor>(1, Allocator.Temp);
            attributes[0] = new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3);
            Output.SetVertexBufferParams(vertexCount, attributes);
            if (vertexCount > 0)
            {
                Output.GetVertexData<float3>().CopyFrom(corners.AsArray());
            }

            int indexCount = (vertexCount >> 2) * 6;
            if (vertexCount > ushort.MaxValue)
            {
                Output.SetIndexBufferParams(indexCount, IndexFormat.UInt32);
                NativeArray<uint> indices = Output.GetIndexData<uint>();
                for (int quad = 0, index = 0; index < indexCount; quad += 4, index += 6)
                {
                    indices[index + 0] = (uint)quad;
                    indices[index + 1] = (uint)(quad + 1);
                    indices[index + 2] = (uint)(quad + 2);
                    indices[index + 3] = (uint)(quad + 2);
                    indices[index + 4] = (uint)(quad + 3);
                    indices[index + 5] = (uint)quad;
                }
            }
            else
            {
                Output.SetIndexBufferParams(indexCount, IndexFormat.UInt16);
                NativeArray<ushort> indices = Output.GetIndexData<ushort>();
                for (int quad = 0, index = 0; index < indexCount; quad += 4, index += 6)
                {
                    indices[index + 0] = (ushort)quad;
                    indices[index + 1] = (ushort)(quad + 1);
                    indices[index + 2] = (ushort)(quad + 2);
                    indices[index + 3] = (ushort)(quad + 2);
                    indices[index + 4] = (ushort)(quad + 3);
                    indices[index + 5] = (ushort)quad;
                }
            }

            Output.subMeshCount = 1;
            Output.SetSubMesh(
                0,
                new SubMeshDescriptor(0, indexCount)
                {
                    bounds = new Bounds(new Vector3(8f, 8f, 8f), new Vector3(16f, 16f, 16f)),
                    vertexCount = vertexCount,
                },
                MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);
        }

        private void MergeFaceDirection(int faceIndex, NativeArray<ushort> rowMasks, ref NativeList<float3> corners)
        {
            FaceFrame frame = FaceFrame.Of(faceIndex);
            int3 sliceAxis = math.abs(frame.Normal);
            int3 baseOrigin = new int3(
                frame.U.x < 0 ? SectionGrid.Size - 1 : 0,
                frame.U.y < 0 ? SectionGrid.Size - 1 : 0,
                frame.U.z < 0 ? SectionGrid.Size - 1 : 0);

            int stepNormal = NeighborhoodGrid.Offset(frame.Normal);
            int stepSlice = NeighborhoodGrid.Offset(sliceAxis);
            int stepU = NeighborhoodGrid.Offset(frame.U);
            int stepV = NeighborhoodGrid.Offset(frame.V);

            int baseCell = NeighborhoodGrid.Index(
                baseOrigin.x + NeighborhoodGrid.BorderBlocks,
                baseOrigin.y + NeighborhoodGrid.BorderBlocks,
                baseOrigin.z + NeighborhoodGrid.BorderBlocks);

            for (int slice = 0; slice < SectionGrid.Size; slice++)
            {
                int sliceCell = baseCell + slice * stepSlice;
                int3 sliceOrigin = baseOrigin + slice * sliceAxis;
                bool hasAnyOpen = false;

                for (int v = 0; v < SectionGrid.Size; v++)
                {
                    int rowCell = sliceCell + v * stepV;
                    ushort mask = 0;
                    for (int u = 0; u < SectionGrid.Size; u++)
                    {
                        int cell = rowCell + u * stepU;
                        if (IsCollidable(cell) && !IsCollidable(cell + stepNormal))
                        {
                            mask |= (ushort)(1 << u);
                        }
                    }
                    rowMasks[v] = mask;
                    if (mask != 0)
                    {
                        hasAnyOpen = true;
                    }
                }

                if (!hasAnyOpen)
                {
                    continue;
                }

                for (int v = 0; v < SectionGrid.Size; v++)
                {
                    ushort rowMask = rowMasks[v];
                    while (rowMask != 0)
                    {
                        int u = math.tzcnt((uint)rowMask);
                        uint shifted = (uint)rowMask >> u;
                        int width = math.tzcnt(~shifted);
                        ushort runMask = (ushort)(((1 << width) - 1) << u);

                        int height = 1;
                        while (v + height < SectionGrid.Size && (rowMasks[v + height] & runMask) == runMask)
                        {
                            height++;
                        }

                        ushort clearMask = (ushort)~runMask;
                        for (int clearV = v; clearV < v + height; clearV++)
                        {
                            rowMasks[clearV] = (ushort)(rowMasks[clearV] & clearMask);
                        }
                        rowMask = rowMasks[v];

                        int3 corner0 = sliceOrigin + u * frame.U + v * frame.V + frame.Origin;
                        int3 corner1 = corner0 + height * frame.V;
                        int3 corner2 = corner1 + width * frame.U;
                        int3 corner3 = corner0 + width * frame.U;

                        corners.Add((float3)corner0);
                        corners.Add((float3)corner1);
                        corners.Add((float3)corner2);
                        corners.Add((float3)corner3);
                    }
                }
            }
        }

        private bool IsCollidable(int cellIndex) => (Flags[cellIndex] & (byte)BlockFlags.IsCollidable) != 0;
    }

    /// <summary>
    /// Merges collidable blocks into minimal axis-aligned boxes for dynamic Rigidbody landscapes.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct BoxMergeJob : IJob
    {
        private static readonly ProfilerMarker Marker = new ProfilerMarker("BlockyMesher.BoxColliders");

        [ReadOnly] public NativeArray<byte> Flags;
        public NativeList<BoxRange> Boxes;

        public void Execute()
        {
            using ProfilerMarker.AutoScope scope = Marker.Auto();
            Boxes.Clear();
            var isTaken = new NativeArray<bool>(SectionGrid.Volume, Allocator.Temp);

            for (int y = 0; y < SectionGrid.Size; y++)
            {
                for (int z = 0; z < SectionGrid.Size; z++)
                {
                    for (int x = 0; x < SectionGrid.Size; x++)
                    {
                        if (!IsAvailable(isTaken, x, y, z))
                        {
                            continue;
                        }

                        int maxX = x + 1;
                        while (maxX < SectionGrid.Size && IsAvailable(isTaken, maxX, y, z))
                        {
                            maxX++;
                        }
                        int maxZ = z + 1;
                        while (maxZ < SectionGrid.Size && AreAvailable(isTaken, x, maxX, y, y + 1, maxZ, maxZ + 1))
                        {
                            maxZ++;
                        }
                        int maxY = y + 1;
                        while (maxY < SectionGrid.Size && AreAvailable(isTaken, x, maxX, maxY, maxY + 1, z, maxZ))
                        {
                            maxY++;
                        }

                        for (int boxY = y; boxY < maxY; boxY++)
                        {
                            for (int boxZ = z; boxZ < maxZ; boxZ++)
                            {
                                for (int boxX = x; boxX < maxX; boxX++)
                                {
                                    isTaken[SectionGrid.Index(boxX, boxY, boxZ)] = true;
                                }
                            }
                        }
                        Boxes.Add(new BoxRange { Min = new int3(x, y, z), Max = new int3(maxX, maxY, maxZ) });
                    }
                }
            }
        }

        private bool IsAvailable(NativeArray<bool> isTaken, int x, int y, int z)
        {
            if (isTaken[SectionGrid.Index(x, y, z)])
            {
                return false;
            }
            int cell = NeighborhoodGrid.Index(
                x + NeighborhoodGrid.BorderBlocks,
                y + NeighborhoodGrid.BorderBlocks,
                z + NeighborhoodGrid.BorderBlocks);
            return (Flags[cell] & (byte)BlockFlags.IsCollidable) != 0;
        }

        private bool AreAvailable(NativeArray<bool> isTaken, int minX, int maxX, int minY, int maxY, int minZ, int maxZ)
        {
            for (int y = minY; y < maxY; y++)
            {
                for (int z = minZ; z < maxZ; z++)
                {
                    for (int x = minX; x < maxX; x++)
                    {
                        if (!IsAvailable(isTaken, x, y, z))
                        {
                            return false;
                        }
                    }
                }
            }
            return true;
        }
    }

    /// <summary>
    /// Prepares a collision mesh for PhysX off the main thread on native targets (runs on main thread in WebGL).
    /// </summary>
    internal struct CookColliderJob : IJob
    {
#if UNITY_6000_3_OR_NEWER
        public EntityId MeshId;
#else
        public int MeshId;
#endif
        public MeshColliderCookingOptions Options;

        public static CookColliderJob For(Mesh mesh, MeshColliderCookingOptions options)
        {
            return new CookColliderJob
            {
#if UNITY_6000_3_OR_NEWER
                MeshId = mesh.GetEntityId(),
#else
                MeshId = mesh.GetInstanceID(),
#endif
                Options = options,
            };
        }

        public void Execute()
        {
            Physics.BakeMesh(MeshId, false, Options);
        }
    }
}

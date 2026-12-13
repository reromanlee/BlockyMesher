using reromanlee.BlockyMesher.Common.Coordinates;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Props
{
    /// <summary>
    /// Burst-compiled 3-axis greedy sub-voxel mesher that culls internal touching faces across 6 directions
    /// and merges coplanar adjacent faces sharing identical palette Color32 values into 20-byte VoxelVertex quads.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct VoxelMeshJob : IJob
    {
        private static readonly ProfilerMarker Marker = new ProfilerMarker("BlockyMesher.VoxelMesh");

        [ReadOnly] public NativeArray<byte> Voxels;
        [ReadOnly] public NativeArray<Color32> Palette;
        public int SizeX;
        public int SizeY;
        public int SizeZ;
        public int PixelsPerUnit;
        public float3 Pivot;
        public bool IsGreedyMeshingEnabled;

        public Mesh.MeshData Output;
        [WriteOnly] public NativeArray<Bounds> MeshBounds;

        public void Execute()
        {
            using ProfilerMarker.AutoScope scope = Marker.Auto();

            if (SizeX <= 0 || SizeY <= 0 || SizeZ <= 0 || Voxels.Length < SizeX * SizeY * SizeZ)
            {
                WriteEmptyMesh();
                return;
            }

            int maxSliceArea = math.max(SizeX * SizeY, math.max(SizeX * SizeZ, SizeY * SizeZ));
            var mergeKeys = new NativeArray<uint>(maxSliceArea, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var vertices = new NativeList<VoxelVertex>(64, Allocator.Temp);

            int3 gridSize = new int3(SizeX, SizeY, SizeZ);
            float voxelScale = 1f / math.max(1, PixelsPerUnit);
            float3 originOffset = -Pivot * ((float3)gridSize * voxelScale);
            float3 boundsMin = new float3(float.PositiveInfinity);
            float3 boundsMax = new float3(float.NegativeInfinity);

            for (int faceIndex = 0; faceIndex < FaceDirections.Count; faceIndex++)
            {
                BuildFaceDirection(
                    faceIndex,
                    gridSize,
                    voxelScale,
                    originOffset,
                    mergeKeys,
                    ref vertices,
                    ref boundsMin,
                    ref boundsMax);
            }

            int vertexCount = vertices.Length;
            if (vertexCount == 0)
            {
                WriteEmptyMesh();
                return;
            }

            int quadCount = vertexCount >> 2;
            int indexCount = quadCount * 6;
            var tightBounds = new Bounds(
                (Vector3)((boundsMin + boundsMax) * 0.5f),
                (Vector3)(boundsMax - boundsMin));
            MeshBounds[0] = tightBounds;

            NativeArray<VertexAttributeDescriptor> attributes = VoxelVertex.CreateAttributes(Allocator.Temp);
            Output.SetVertexBufferParams(vertexCount, attributes);
            bool useUInt32 = vertexCount > ushort.MaxValue;
            Output.SetIndexBufferParams(indexCount, useUInt32 ? IndexFormat.UInt32 : IndexFormat.UInt16);

            NativeArray<VoxelVertex> destinationVertices = Output.GetVertexData<VoxelVertex>();
            NativeArray<VoxelVertex>.Copy(vertices.AsArray(), destinationVertices, vertexCount);

            if (useUInt32)
            {
                NativeArray<uint> indices = Output.GetIndexData<uint>();
                for (int quadIndex = 0; quadIndex < quadCount; quadIndex++)
                {
                    uint firstVertex = (uint)(quadIndex * 4);
                    int firstIndex = quadIndex * 6;
                    indices[firstIndex + 0] = firstVertex + 0u;
                    indices[firstIndex + 1] = firstVertex + 1u;
                    indices[firstIndex + 2] = firstVertex + 2u;
                    indices[firstIndex + 3] = firstVertex + 2u;
                    indices[firstIndex + 4] = firstVertex + 3u;
                    indices[firstIndex + 5] = firstVertex + 0u;
                }
            }
            else
            {
                NativeArray<ushort> indices = Output.GetIndexData<ushort>();
                for (int quadIndex = 0; quadIndex < quadCount; quadIndex++)
                {
                    ushort firstVertex = (ushort)(quadIndex * 4);
                    int firstIndex = quadIndex * 6;
                    indices[firstIndex + 0] = (ushort)(firstVertex + 0);
                    indices[firstIndex + 1] = (ushort)(firstVertex + 1);
                    indices[firstIndex + 2] = (ushort)(firstVertex + 2);
                    indices[firstIndex + 3] = (ushort)(firstVertex + 2);
                    indices[firstIndex + 4] = (ushort)(firstVertex + 3);
                    indices[firstIndex + 5] = (ushort)(firstVertex + 0);
                }
            }

            Output.subMeshCount = 1;
            Output.SetSubMesh(
                0,
                new SubMeshDescriptor(0, indexCount)
                {
                    bounds = tightBounds,
                    firstVertex = 0,
                    vertexCount = vertexCount,
                },
                MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);
        }

        private void BuildFaceDirection(
            int faceIndex,
            int3 gridSize,
            float voxelScale,
            float3 originOffset,
            NativeArray<uint> mergeKeys,
            ref NativeList<VoxelVertex> vertices,
            ref float3 boundsMin,
            ref float3 boundsMax)
        {
            FaceFrame frame = FaceFrame.Of(faceIndex);
            int3 sliceAxis = math.abs(frame.Normal);
            int sliceCount = math.csum(sliceAxis * gridSize);
            int uCount = math.csum(math.abs(frame.U) * gridSize);
            int vCount = math.csum(math.abs(frame.V) * gridSize);

            int3 baseOrigin = new int3(
                frame.U.x < 0 || frame.V.x < 0 ? gridSize.x - 1 : 0,
                frame.U.y < 0 || frame.V.y < 0 ? gridSize.y - 1 : 0,
                frame.U.z < 0 || frame.V.z < 0 ? gridSize.z - 1 : 0);

            sbyte normalX = (sbyte)(frame.Normal.x * 127);
            sbyte normalY = (sbyte)(frame.Normal.y * 127);
            sbyte normalZ = (sbyte)(frame.Normal.z * 127);
            sbyte shade = FaceShadeByte(faceIndex);

            int paletteLength = Palette.Length;

            for (int slice = 0; slice < sliceCount; slice++)
            {
                int3 sliceOrigin = baseOrigin + slice * sliceAxis;
                int exposedCount = 0;

                for (int v = 0; v < vCount; v++)
                {
                    int rowOffset = v * uCount;
                    int3 rowPosition = sliceOrigin + v * frame.V;
                    for (int u = 0; u < uCount; u++)
                    {
                        int3 cellPosition = rowPosition + u * frame.U;
                        byte paletteIndex = Voxels[VoxelIndex(cellPosition)];
                        if (paletteIndex == 0 || IsSolidCell(cellPosition + frame.Normal))
                        {
                            mergeKeys[rowOffset + u] = 0u;
                            continue;
                        }

                        Color32 color = paletteIndex < paletteLength
                            ? Palette[paletteIndex]
                            : new Color32(255, 255, 255, 255);

                        if (!IsGreedyMeshingEnabled)
                        {
                            mergeKeys[rowOffset + u] = 0u;
                            EmitQuad(
                                cellPosition + frame.Origin,
                                frame.U,
                                frame.V,
                                1,
                                1,
                                voxelScale,
                                originOffset,
                                normalX,
                                normalY,
                                normalZ,
                                shade,
                                new Color32(color.r, color.g, color.b, 255),
                                ref vertices,
                                ref boundsMin,
                                ref boundsMax);
                            continue;
                        }

                        mergeKeys[rowOffset + u] = 1u
                            | ((uint)color.r << 8)
                            | ((uint)color.g << 16)
                            | ((uint)color.b << 24);
                        exposedCount++;
                    }
                }

                if (!IsGreedyMeshingEnabled || exposedCount == 0)
                {
                    continue;
                }

                for (int v = 0; v < vCount; v++)
                {
                    int rowOffset = v * uCount;
                    for (int u = 0; u < uCount; u++)
                    {
                        uint key = mergeKeys[rowOffset + u];
                        if (key == 0u)
                        {
                            continue;
                        }

                        int width = 1;
                        while (u + width < uCount && mergeKeys[rowOffset + u + width] == key)
                        {
                            width++;
                        }

                        int height = 1;
                        while (v + height < vCount && RowMatchesKey(mergeKeys, uCount, u, width, v + height, key))
                        {
                            height++;
                        }

                        for (int clearV = v; clearV < v + height; clearV++)
                        {
                            int clearRow = clearV * uCount;
                            for (int clearU = u; clearU < u + width; clearU++)
                            {
                                mergeKeys[clearRow + clearU] = 0u;
                            }
                        }

                        var mergedColor = new Color32(
                            (byte)((key >> 8) & 0xFFu),
                            (byte)((key >> 16) & 0xFFu),
                            (byte)((key >> 24) & 0xFFu),
                            255);

                        EmitQuad(
                            sliceOrigin + u * frame.U + v * frame.V + frame.Origin,
                            frame.U,
                            frame.V,
                            width,
                            height,
                            voxelScale,
                            originOffset,
                            normalX,
                            normalY,
                            normalZ,
                            shade,
                            mergedColor,
                            ref vertices,
                            ref boundsMin,
                            ref boundsMax);
                    }
                }
            }
        }

        private int VoxelIndex(int3 position)
        {
            return position.x + (position.z + position.y * SizeZ) * SizeX;
        }

        private bool IsSolidCell(int3 position)
        {
            if ((uint)position.x >= (uint)SizeX || (uint)position.y >= (uint)SizeY || (uint)position.z >= (uint)SizeZ)
            {
                return false;
            }
            return Voxels[VoxelIndex(position)] != 0;
        }

        private void WriteEmptyMesh()
        {
            MeshBounds[0] = new Bounds(Vector3.zero, Vector3.zero);
            NativeArray<VertexAttributeDescriptor> attributes = VoxelVertex.CreateAttributes(Allocator.Temp);
            Output.SetVertexBufferParams(0, attributes);
            Output.SetIndexBufferParams(0, IndexFormat.UInt16);
            Output.subMeshCount = 0;
        }

        private static bool RowMatchesKey(NativeArray<uint> mergeKeys, int rowStride, int startU, int width, int rowV, uint key)
        {
            int rowOffset = rowV * rowStride;
            for (int u = startU; u < startU + width; u++)
            {
                if (mergeKeys[rowOffset + u] != key)
                {
                    return false;
                }
            }
            return true;
        }

        private static sbyte FaceShadeByte(int faceIndex)
        {
            if (faceIndex == (int)FaceDirection.Up)
            {
                return 127;
            }
            if (faceIndex == (int)FaceDirection.Down)
            {
                return 83;
            }
            if (faceIndex <= (int)FaceDirection.Left)
            {
                return 104;
            }
            return 117;
        }

        private static void EmitQuad(
            int3 corner0Grid,
            int3 stepU,
            int3 stepV,
            int width,
            int height,
            float voxelScale,
            float3 originOffset,
            sbyte normalX,
            sbyte normalY,
            sbyte normalZ,
            sbyte shade,
            Color32 color,
            ref NativeList<VoxelVertex> vertices,
            ref float3 boundsMin,
            ref float3 boundsMax)
        {
            int3 corner1Grid = corner0Grid + height * stepV;
            int3 corner2Grid = corner1Grid + width * stepU;
            int3 corner3Grid = corner0Grid + width * stepU;

            float3 position0 = originOffset + (float3)corner0Grid * voxelScale;
            float3 position1 = originOffset + (float3)corner1Grid * voxelScale;
            float3 position2 = originOffset + (float3)corner2Grid * voxelScale;
            float3 position3 = originOffset + (float3)corner3Grid * voxelScale;

            boundsMin = math.min(boundsMin, math.min(position0, position2));
            boundsMax = math.max(boundsMax, math.max(position0, position2));

            vertices.Add(new VoxelVertex
            {
                Position = position0,
                NormalX = normalX,
                NormalY = normalY,
                NormalZ = normalZ,
                Shade = shade,
                Color = color,
            });
            vertices.Add(new VoxelVertex
            {
                Position = position1,
                NormalX = normalX,
                NormalY = normalY,
                NormalZ = normalZ,
                Shade = shade,
                Color = color,
            });
            vertices.Add(new VoxelVertex
            {
                Position = position2,
                NormalX = normalX,
                NormalY = normalY,
                NormalZ = normalZ,
                Shade = shade,
                Color = color,
            });
            vertices.Add(new VoxelVertex
            {
                Position = position3,
                NormalX = normalX,
                NormalY = normalY,
                NormalZ = normalZ,
                Shade = shade,
                Color = color,
            });
        }
    }
}

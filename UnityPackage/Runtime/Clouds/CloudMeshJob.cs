using reromanlee.BlockyMesher.Contracts;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Clouds
{
    /// <summary>
    /// Burst-compiled greedy mesher for a circular cell-snapped sliding window of infinite sky clouds.
    /// Emits greedy-merged top/bottom horizontal rectangles and continuous exposed perimeter side strips
    /// in Volumetric mode, or a single greedy-merged plane in Flat mode, writing directly into Mesh.MeshData.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct CloudMeshJob : IJob
    {
        private static readonly ProfilerMarker Marker = new ProfilerMarker("BlockyMesher.CloudMesh");

        [ReadOnly] public NativeArray<byte> PatternCells;
        public int PatternWidth;
        public int PatternHeight;
        public int OriginCellX;
        public int OriginCellZ;
        public int ViewRadiusCells;
        public float CellSizeMeters;
        public float ThicknessMeters;
        public CloudRenderMode RenderMode;

        public NativeArray<byte> WindowMask;
        public NativeArray<byte> VisitedMask;
        public NativeList<CloudVertex> Vertices;
        public NativeList<int> Indices;

        public Mesh.MeshData Output;
        [WriteOnly] public NativeArray<Bounds> MeshBounds;

        public void Execute()
        {
            using ProfilerMarker.AutoScope scope = Marker.Auto();

            Vertices.Clear();
            Indices.Clear();

            int radius = ViewRadiusCells;
            int diameter = radius * 2 + 1;
            int radiusSquared = radius * radius;
            int windowArea = diameter * diameter;

            for (int index = 0; index < windowArea; index++)
            {
                WindowMask[index] = 0;
                VisitedMask[index] = 0;
            }

            // Populate circular window mask via seamless positive modulo into the tileable pattern.
            int solidCellCount = 0;
            for (int iz = 0; iz < diameter; iz++)
            {
                int dz = iz - radius;
                int dzSquared = dz * dz;
                int patternZ = PositiveModulo(OriginCellZ + dz, PatternHeight);
                int patternRowOffset = patternZ * PatternWidth;
                int windowRowOffset = iz * diameter;

                for (int ix = 0; ix < diameter; ix++)
                {
                    int dx = ix - radius;
                    if (dx * dx + dzSquared > radiusSquared)
                    {
                        continue;
                    }
                    int patternX = PositiveModulo(OriginCellX + dx, PatternWidth);
                    byte isSolid = PatternCells[patternRowOffset + patternX];
                    if (isSolid != 0)
                    {
                        WindowMask[windowRowOffset + ix] = 1;
                        solidCellCount++;
                    }
                }
            }

            if (solidCellCount == 0)
            {
                WriteEmptyMesh();
                return;
            }

            bool isVolumetric = RenderMode == CloudRenderMode.Volumetric;
            EmitGreedyHorizontalPlanes(diameter, radius, isVolumetric);

            if (isVolumetric)
            {
                EmitMergedVerticalSides(diameter, radius);
            }

            WriteMeshData();
        }

        private void EmitGreedyHorizontalPlanes(int diameter, int radius, bool isVolumetric)
        {
            float cell = CellSizeMeters;
            float topY = isVolumetric ? ThicknessMeters : 0f;

            for (int iz = 0; iz < diameter; iz++)
            {
                int rowOffset = iz * diameter;
                for (int ix = 0; ix < diameter; ix++)
                {
                    int startCell = rowOffset + ix;
                    if (WindowMask[startCell] == 0 || VisitedMask[startCell] != 0)
                    {
                        continue;
                    }

                    int rectWidth = 1;
                    while (ix + rectWidth < diameter
                        && WindowMask[startCell + rectWidth] != 0
                        && VisitedMask[startCell + rectWidth] == 0)
                    {
                        rectWidth++;
                    }

                    int rectDepth = 1;
                    bool canExpandDepth = true;
                    while (iz + rectDepth < diameter && canExpandDepth)
                    {
                        int nextRowOffset = (iz + rectDepth) * diameter + ix;
                        for (int offset = 0; offset < rectWidth; offset++)
                        {
                            if (WindowMask[nextRowOffset + offset] == 0 || VisitedMask[nextRowOffset + offset] != 0)
                            {
                                canExpandDepth = false;
                                break;
                            }
                        }
                        if (canExpandDepth)
                        {
                            rectDepth++;
                        }
                    }

                    for (int dz = 0; dz < rectDepth; dz++)
                    {
                        int markRowOffset = (iz + dz) * diameter + ix;
                        for (int dx = 0; dx < rectWidth; dx++)
                        {
                            VisitedMask[markRowOffset + dx] = 1;
                        }
                    }

                    float x0 = (ix - radius) * cell;
                    float x1 = (ix - radius + rectWidth) * cell;
                    float z0 = (iz - radius) * cell;
                    float z1 = (iz - radius + rectDepth) * cell;

                    // Top plane (+Y outward clockwise winding)
                    EmitQuad(
                        new float3(x0, topY, z0),
                        new float3(x0, topY, z1),
                        new float3(x1, topY, z1),
                        new float3(x1, topY, z0),
                        CloudVertex.TopFaceShade,
                        CloudVertex.TopFaceIndex);

                    if (isVolumetric)
                    {
                        // Bottom plane (-Y outward clockwise winding)
                        EmitQuad(
                            new float3(x0, 0f, z0),
                            new float3(x1, 0f, z0),
                            new float3(x1, 0f, z1),
                            new float3(x0, 0f, z1),
                            CloudVertex.BottomFaceShade,
                            CloudVertex.BottomFaceIndex);
                    }
                }
            }
        }

        private void EmitMergedVerticalSides(int diameter, int radius)
        {
            float cell = CellSizeMeters;
            float thickness = ThicknessMeters;

            // +X (East) and -X (West) strips merged along Z
            for (int ix = 0; ix < diameter; ix++)
            {
                float x0 = (ix - radius) * cell;
                float x1 = (ix - radius + 1) * cell;

                int iz = 0;
                while (iz < diameter)
                {
                    if (!IsSideExposed(diameter, ix, iz, 1, 0))
                    {
                        iz++;
                        continue;
                    }
                    int startZ = iz;
                    while (iz < diameter && IsSideExposed(diameter, ix, iz, 1, 0))
                    {
                        iz++;
                    }
                    float z0 = (startZ - radius) * cell;
                    float z1 = (iz - radius) * cell;
                    EmitQuad(
                        new float3(x1, 0f, z0),
                        new float3(x1, thickness, z0),
                        new float3(x1, thickness, z1),
                        new float3(x1, 0f, z1),
                        CloudVertex.EastWestFaceShade,
                        CloudVertex.EastFaceIndex);
                }

                iz = 0;
                while (iz < diameter)
                {
                    if (!IsSideExposed(diameter, ix, iz, -1, 0))
                    {
                        iz++;
                        continue;
                    }
                    int startZ = iz;
                    while (iz < diameter && IsSideExposed(diameter, ix, iz, -1, 0))
                    {
                        iz++;
                    }
                    float z0 = (startZ - radius) * cell;
                    float z1 = (iz - radius) * cell;
                    EmitQuad(
                        new float3(x0, 0f, z1),
                        new float3(x0, thickness, z1),
                        new float3(x0, thickness, z0),
                        new float3(x0, 0f, z0),
                        CloudVertex.EastWestFaceShade,
                        CloudVertex.WestFaceIndex);
                }
            }

            // +Z (North) and -Z (South) strips merged along X
            for (int iz = 0; iz < diameter; iz++)
            {
                float z0 = (iz - radius) * cell;
                float z1 = (iz - radius + 1) * cell;

                int ix = 0;
                while (ix < diameter)
                {
                    if (!IsSideExposed(diameter, ix, iz, 0, 1))
                    {
                        ix++;
                        continue;
                    }
                    int startX = ix;
                    while (ix < diameter && IsSideExposed(diameter, ix, iz, 0, 1))
                    {
                        ix++;
                    }
                    float x0 = (startX - radius) * cell;
                    float x1 = (ix - radius) * cell;
                    EmitQuad(
                        new float3(x1, 0f, z1),
                        new float3(x1, thickness, z1),
                        new float3(x0, thickness, z1),
                        new float3(x0, 0f, z1),
                        CloudVertex.NorthSouthFaceShade,
                        CloudVertex.NorthFaceIndex);
                }

                ix = 0;
                while (ix < diameter)
                {
                    if (!IsSideExposed(diameter, ix, iz, 0, -1))
                    {
                        ix++;
                        continue;
                    }
                    int startX = ix;
                    while (ix < diameter && IsSideExposed(diameter, ix, iz, 0, -1))
                    {
                        ix++;
                    }
                    float x0 = (startX - radius) * cell;
                    float x1 = (ix - radius) * cell;
                    EmitQuad(
                        new float3(x0, 0f, z0),
                        new float3(x0, thickness, z0),
                        new float3(x1, thickness, z0),
                        new float3(x1, 0f, z0),
                        CloudVertex.NorthSouthFaceShade,
                        CloudVertex.SouthFaceIndex);
                }
            }
        }

        private bool IsSideExposed(int diameter, int ix, int iz, int stepX, int stepZ)
        {
            if (WindowMask[iz * diameter + ix] == 0)
            {
                return false;
            }
            int neighborX = ix + stepX;
            int neighborZ = iz + stepZ;
            if (neighborX < 0 || neighborX >= diameter || neighborZ < 0 || neighborZ >= diameter)
            {
                return true;
            }
            return WindowMask[neighborZ * diameter + neighborX] == 0;
        }

        private void EmitQuad(float3 v0, float3 v1, float3 v2, float3 v3, byte faceShade, byte faceIndex)
        {
            int baseVertex = Vertices.Length;
            Vertices.Add(new CloudVertex { Position = v0, FaceShade = faceShade, FaceIndex = faceIndex });
            Vertices.Add(new CloudVertex { Position = v1, FaceShade = faceShade, FaceIndex = faceIndex });
            Vertices.Add(new CloudVertex { Position = v2, FaceShade = faceShade, FaceIndex = faceIndex });
            Vertices.Add(new CloudVertex { Position = v3, FaceShade = faceShade, FaceIndex = faceIndex });

            Indices.Add(baseVertex);
            Indices.Add(baseVertex + 1);
            Indices.Add(baseVertex + 2);
            Indices.Add(baseVertex);
            Indices.Add(baseVertex + 2);
            Indices.Add(baseVertex + 3);
        }

        private void WriteMeshData()
        {
            int vertexCount = Vertices.Length;
            int indexCount = Indices.Length;

            if (vertexCount == 0 || indexCount == 0)
            {
                WriteEmptyMesh();
                return;
            }

            float3 boundsMin = new float3(float.PositiveInfinity);
            float3 boundsMax = new float3(float.NegativeInfinity);
            for (int index = 0; index < vertexCount; index++)
            {
                float3 position = Vertices[index].Position;
                boundsMin = math.min(boundsMin, position);
                boundsMax = math.max(boundsMax, position);
            }

            var tightBounds = new Bounds(
                (boundsMin + boundsMax) * 0.5f,
                boundsMax - boundsMin);
            MeshBounds[0] = tightBounds;

            var attributes = CloudVertex.CreateAttributes(Allocator.Temp);
            Output.SetVertexBufferParams(vertexCount, attributes);
            attributes.Dispose();

            NativeArray<CloudVertex> vertexBuffer = Output.GetVertexData<CloudVertex>();
            NativeArray<CloudVertex>.Copy(Vertices.AsArray(), vertexBuffer, vertexCount);

            IndexFormat indexFormat = vertexCount > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
            Output.SetIndexBufferParams(indexCount, indexFormat);
            if (indexFormat == IndexFormat.UInt16)
            {
                NativeArray<ushort> indexBuffer = Output.GetIndexData<ushort>();
                for (int index = 0; index < indexCount; index++)
                {
                    indexBuffer[index] = (ushort)Indices[index];
                }
            }
            else
            {
                NativeArray<int> indexBuffer = Output.GetIndexData<int>();
                NativeArray<int>.Copy(Indices.AsArray(), indexBuffer, indexCount);
            }

            Output.subMeshCount = 1;
            Output.SetSubMesh(
                0,
                new SubMeshDescriptor(0, indexCount)
                {
                    bounds = tightBounds,
                    vertexCount = vertexCount,
                },
                MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
        }

        private void WriteEmptyMesh()
        {
            var emptyBounds = new Bounds(Vector3.zero, Vector3.zero);
            MeshBounds[0] = emptyBounds;

            var attributes = CloudVertex.CreateAttributes(Allocator.Temp);
            Output.SetVertexBufferParams(0, attributes);
            attributes.Dispose();

            Output.SetIndexBufferParams(0, IndexFormat.UInt16);
            Output.subMeshCount = 1;
            Output.SetSubMesh(
                0,
                new SubMeshDescriptor(0, 0) { bounds = emptyBounds },
                MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
        }

        private static int PositiveModulo(int value, int divisor)
        {
            int remainder = value % divisor;
            return remainder < 0 ? remainder + divisor : remainder;
        }
    }
}

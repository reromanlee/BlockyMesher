using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Items
{
    /// <summary>
    /// Burst-compiled greedy-merged axis-aligned pixel extrusion job building exact Minecraft-style
    /// 3D item meshes (1x1 unit width/height, 1 / max(width, height) pixel depth) with zero alpha-clip overdraw.
    /// Front and back solid regions merge into maximal opaque rectangles; perimeter edges merge into
    /// continuous runs mapped along exact texel-center UVs.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct ItemMeshJob : IJob
    {
        private static readonly ProfilerMarker Marker = new ProfilerMarker("BlockyMesher.ItemMesh");

        [ReadOnly] public NativeArray<Color32> Pixels;
        public int PixelRowStride;
        public int TextureWidth;
        public int TextureHeight;
        public int RegionX;
        public int RegionY;
        public int RegionWidth;
        public int RegionHeight;
        public byte AlphaThreshold;
        public float3 Pivot;
        public bool PreserveAspectRatio;

        public Mesh.MeshData Output;
        [WriteOnly] public NativeArray<Bounds> MeshBounds;

        public void Execute()
        {
            using ProfilerMarker.AutoScope scope = Marker.Auto();

            int width = RegionWidth;
            int height = RegionHeight;
            if (width <= 0 || height <= 0 || TextureWidth <= 0 || TextureHeight <= 0 || Pixels.Length == 0)
            {
                WriteEmptyMesh();
                return;
            }

            int cellCount = width * height;
            var solidMask = new NativeArray<byte>(cellCount, Allocator.Temp);
            var mergeMask = new NativeArray<byte>(cellCount, Allocator.Temp);

            byte threshold = AlphaThreshold < 1 ? (byte)1 : AlphaThreshold;
            int solidPixelCount = 0;
            for (int y = 0; y < height; y++)
            {
                int sourceRowOffset = (RegionY + y) * PixelRowStride + RegionX;
                int maskRowOffset = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (Pixels[sourceRowOffset + x].a >= threshold)
                    {
                        solidMask[maskRowOffset + x] = 1;
                        mergeMask[maskRowOffset + x] = 1;
                        solidPixelCount++;
                    }
                }
            }

            if (solidPixelCount == 0)
            {
                WriteEmptyMesh();
                return;
            }

            int maxDimension = math.max(width, height);
            float pixelDepth = 1f / maxDimension;
            float totalWidth = PreserveAspectRatio ? width * pixelDepth : 1f;
            float totalHeight = PreserveAspectRatio ? height * pixelDepth : 1f;
            float pixelWidth = totalWidth / width;
            float pixelHeight = totalHeight / height;

            float originX = -Pivot.x * totalWidth;
            float originY = -Pivot.y * totalHeight;
            float zMin = -Pivot.z * pixelDepth;
            float zMax = zMin + pixelDepth;

            float inverseTextureWidth = 1f / TextureWidth;
            float inverseTextureHeight = 1f / TextureHeight;

            var vertices = new NativeList<ItemVertex>(math.max(64, solidPixelCount * 4), Allocator.Temp);
            float3 boundsMin = new float3(float.PositiveInfinity);
            float3 boundsMax = new float3(float.NegativeInfinity);

            // Greedy merge front (-Z) and back (+Z) opaque rectangles from the binary solidity mask.
            float3 frontNormal = new float3(0f, 0f, -1f);
            float3 backNormal = new float3(0f, 0f, 1f);
            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (mergeMask[rowOffset + x] == 0)
                    {
                        continue;
                    }

                    int rectWidth = 1;
                    while (x + rectWidth < width && mergeMask[rowOffset + x + rectWidth] != 0)
                    {
                        rectWidth++;
                    }

                    int rectHeight = 1;
                    while (y + rectHeight < height && IsSolidRow(mergeMask, width, x, rectWidth, y + rectHeight))
                    {
                        rectHeight++;
                    }

                    for (int clearY = y; clearY < y + rectHeight; clearY++)
                    {
                        int clearRow = clearY * width;
                        for (int clearX = x; clearX < x + rectWidth; clearX++)
                        {
                            mergeMask[clearRow + clearX] = 0;
                        }
                    }

                    float x0 = originX + x * pixelWidth;
                    float x1 = originX + (x + rectWidth) * pixelWidth;
                    float y0 = originY + y * pixelHeight;
                    float y1 = originY + (y + rectHeight) * pixelHeight;

                    float u0 = (RegionX + x) * inverseTextureWidth;
                    float u1 = (RegionX + x + rectWidth) * inverseTextureWidth;
                    float v0 = (RegionY + y) * inverseTextureHeight;
                    float v1 = (RegionY + y + rectHeight) * inverseTextureHeight;

                    ExpandBounds(new float3(x0, y0, zMin), new float3(x1, y1, zMax), ref boundsMin, ref boundsMax);

                    // Front face (-Z): clockwise viewed from -Z looking toward +Z.
                    AppendQuad(
                        ref vertices,
                        new float3(x0, y0, zMin), new float2(u0, v0),
                        new float3(x0, y1, zMin), new float2(u0, v1),
                        new float3(x1, y1, zMin), new float2(u1, v1),
                        new float3(x1, y0, zMin), new float2(u1, v0),
                        frontNormal);

                    // Back face (+Z): clockwise viewed from +Z looking toward -Z.
                    AppendQuad(
                        ref vertices,
                        new float3(x1, y0, zMax), new float2(u1, v0),
                        new float3(x1, y1, zMax), new float2(u1, v1),
                        new float3(x0, y1, zMax), new float2(u0, v1),
                        new float3(x0, y0, zMax), new float2(u0, v0),
                        backNormal);
                }
            }

            // Merge exposed horizontal perimeter edges (+Y top and -Y bottom) per row.
            float3 upNormal = new float3(0f, 1f, 0f);
            float3 downNormal = new float3(0f, -1f, 0f);
            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * width;
                float vCenter = (RegionY + y + 0.5f) * inverseTextureHeight;

                // Top (+Y) exposed spans.
                int x = 0;
                while (x < width)
                {
                    if (solidMask[rowOffset + x] == 0 || (y + 1 < height && solidMask[rowOffset + width + x] != 0))
                    {
                        x++;
                        continue;
                    }
                    int startX = x;
                    x++;
                    while (x < width && solidMask[rowOffset + x] != 0 && (y + 1 >= height || solidMask[rowOffset + width + x] == 0))
                    {
                        x++;
                    }
                    float px0 = originX + startX * pixelWidth;
                    float px1 = originX + x * pixelWidth;
                    float py = originY + (y + 1) * pixelHeight;
                    float u0 = (RegionX + startX) * inverseTextureWidth;
                    float u1 = (RegionX + x) * inverseTextureWidth;
                    AppendQuad(
                        ref vertices,
                        new float3(px0, py, zMin), new float2(u0, vCenter),
                        new float3(px0, py, zMax), new float2(u0, vCenter),
                        new float3(px1, py, zMax), new float2(u1, vCenter),
                        new float3(px1, py, zMin), new float2(u1, vCenter),
                        upNormal);
                }

                // Bottom (-Y) exposed spans.
                x = 0;
                while (x < width)
                {
                    if (solidMask[rowOffset + x] == 0 || (y > 0 && solidMask[rowOffset - width + x] != 0))
                    {
                        x++;
                        continue;
                    }
                    int startX = x;
                    x++;
                    while (x < width && solidMask[rowOffset + x] != 0 && (y == 0 || solidMask[rowOffset - width + x] == 0))
                    {
                        x++;
                    }
                    float px0 = originX + startX * pixelWidth;
                    float px1 = originX + x * pixelWidth;
                    float py = originY + y * pixelHeight;
                    float u0 = (RegionX + startX) * inverseTextureWidth;
                    float u1 = (RegionX + x) * inverseTextureWidth;
                    AppendQuad(
                        ref vertices,
                        new float3(px1, py, zMin), new float2(u1, vCenter),
                        new float3(px1, py, zMax), new float2(u1, vCenter),
                        new float3(px0, py, zMax), new float2(u0, vCenter),
                        new float3(px0, py, zMin), new float2(u0, vCenter),
                        downNormal);
                }
            }

            // Merge exposed vertical perimeter edges (+X right and -X left) per column.
            float3 rightNormal = new float3(1f, 0f, 0f);
            float3 leftNormal = new float3(-1f, 0f, 0f);
            for (int x = 0; x < width; x++)
            {
                float uCenter = (RegionX + x + 0.5f) * inverseTextureWidth;

                // Right (+X) exposed spans.
                int y = 0;
                while (y < height)
                {
                    int index = y * width + x;
                    if (solidMask[index] == 0 || (x + 1 < width && solidMask[index + 1] != 0))
                    {
                        y++;
                        continue;
                    }
                    int startY = y;
                    y++;
                    while (y < height)
                    {
                        int nextIndex = y * width + x;
                        if (solidMask[nextIndex] == 0 || (x + 1 < width && solidMask[nextIndex + 1] != 0))
                        {
                            break;
                        }
                        y++;
                    }
                    float px = originX + (x + 1) * pixelWidth;
                    float py0 = originY + startY * pixelHeight;
                    float py1 = originY + y * pixelHeight;
                    float v0 = (RegionY + startY) * inverseTextureHeight;
                    float v1 = (RegionY + y) * inverseTextureHeight;
                    AppendQuad(
                        ref vertices,
                        new float3(px, py0, zMin), new float2(uCenter, v0),
                        new float3(px, py1, zMin), new float2(uCenter, v1),
                        new float3(px, py1, zMax), new float2(uCenter, v1),
                        new float3(px, py0, zMax), new float2(uCenter, v0),
                        rightNormal);
                }

                // Left (-X) exposed spans.
                y = 0;
                while (y < height)
                {
                    int index = y * width + x;
                    if (solidMask[index] == 0 || (x > 0 && solidMask[index - 1] != 0))
                    {
                        y++;
                        continue;
                    }
                    int startY = y;
                    y++;
                    while (y < height)
                    {
                        int nextIndex = y * width + x;
                        if (solidMask[nextIndex] == 0 || (x > 0 && solidMask[nextIndex - 1] != 0))
                        {
                            break;
                        }
                        y++;
                    }
                    float px = originX + x * pixelWidth;
                    float py0 = originY + startY * pixelHeight;
                    float py1 = originY + y * pixelHeight;
                    float v0 = (RegionY + startY) * inverseTextureHeight;
                    float v1 = (RegionY + y) * inverseTextureHeight;
                    AppendQuad(
                        ref vertices,
                        new float3(px, py0, zMax), new float2(uCenter, v0),
                        new float3(px, py1, zMax), new float2(uCenter, v1),
                        new float3(px, py1, zMin), new float2(uCenter, v1),
                        new float3(px, py0, zMin), new float2(uCenter, v0),
                        leftNormal);
                }
            }

            int vertexCount = vertices.Length;
            int quadCount = vertexCount >> 2;
            int indexCount = quadCount * 6;

            Bounds tightBounds = new Bounds(
                (Vector3)((boundsMin + boundsMax) * 0.5f),
                (Vector3)(boundsMax - boundsMin));
            MeshBounds[0] = tightBounds;

            NativeArray<VertexAttributeDescriptor> attributes = ItemVertex.CreateAttributes(Allocator.Temp);
            Output.SetVertexBufferParams(vertexCount, attributes);
            bool useUInt32 = vertexCount > ushort.MaxValue;
            Output.SetIndexBufferParams(indexCount, useUInt32 ? IndexFormat.UInt32 : IndexFormat.UInt16);

            NativeArray<ItemVertex> destinationVertices = Output.GetVertexData<ItemVertex>();
            NativeArray<ItemVertex>.Copy(vertices.AsArray(), destinationVertices, vertexCount);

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

        private void WriteEmptyMesh()
        {
            Bounds emptyBounds = new Bounds(Vector3.zero, Vector3.zero);
            MeshBounds[0] = emptyBounds;
            NativeArray<VertexAttributeDescriptor> attributes = ItemVertex.CreateAttributes(Allocator.Temp);
            Output.SetVertexBufferParams(0, attributes);
            Output.SetIndexBufferParams(0, IndexFormat.UInt16);
            Output.subMeshCount = 0;
        }

        private static bool IsSolidRow(NativeArray<byte> mask, int width, int startX, int runWidth, int rowY)
        {
            int rowOffset = rowY * width + startX;
            for (int offset = 0; offset < runWidth; offset++)
            {
                if (mask[rowOffset + offset] == 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static void ExpandBounds(float3 minPoint, float3 maxPoint, ref float3 boundsMin, ref float3 boundsMax)
        {
            boundsMin = math.min(boundsMin, minPoint);
            boundsMax = math.max(boundsMax, maxPoint);
        }

        private static void AppendQuad(
            ref NativeList<ItemVertex> vertices,
            float3 position0, float2 uv0,
            float3 position1, float2 uv1,
            float3 position2, float2 uv2,
            float3 position3, float2 uv3,
            float3 normal)
        {
            vertices.Add(new ItemVertex { Position = position0, Normal = normal, Uv = uv0 });
            vertices.Add(new ItemVertex { Position = position1, Normal = normal, Uv = uv1 });
            vertices.Add(new ItemVertex { Position = position2, Normal = normal, Uv = uv2 });
            vertices.Add(new ItemVertex { Position = position3, Normal = normal, Uv = uv3 });
        }
    }
}

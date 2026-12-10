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
    /// <summary>
    /// Generates section render geometry directly into Mesh.MeshData grouped by RenderPass.
    /// Uses watertight hybrid greedy meshing on unoccluded (Occlusion == 0), uniformly lit coplanar faces,
    /// stitching perimeter T-junction vertices within and across section boundaries so zero pinhole cracks appear
    /// while preserving exact per-face AO tiles and smooth lighting on shadowed or lit-gradient edges.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct MeshJob : IJob
    {
        private const int VertexGridSize = SectionGrid.Size + 1;
        private const int VertexMaskWords = (VertexGridSize * VertexGridSize * VertexGridSize + 63) >> 6;

        private static readonly ProfilerMarker Marker = new ProfilerMarker("BlockyMesher.Mesh");

        private struct GreedyQuad
        {
            public int3 Corner0;
            public byte Width;
            public byte Height;
            public byte Pass;
            public byte FaceIndex;
            public byte Layer;
            public byte NormalizedSky;
            public byte StyleIndex;
            public Color32 BlockLight;
        }

        public NeighborhoodLayout Layout;
        [ReadOnly] public NativeArray<ushort> Blocks;
        [ReadOnly] public NativeArray<byte> Flags;
        [ReadOnly] public NativeArray<byte> Sky;
        [ReadOnly] public NativeArray<byte> BlockLight;
        [ReadOnly] public NativeArray<BlockDescriptor> BlockDescriptors;
        [ReadOnly] public NativeArray<byte> FaceTextureLayers;
        [ReadOnly] public NativeArray<byte> FaceSurfaceStyles;
        [ReadOnly] public NativeArray<Color32> LightPalette;
        public bool HasSmoothLighting;
        public bool IsGreedyMeshingEnabled;

        public Mesh.MeshData Output;

        /// <summary>Bitmask of render passes containing geometry (bit 0 = Opaque, 1 = Cutout, 2 = Transparent).</summary>
        [WriteOnly] public NativeArray<int> PassMask;

        /// <summary>Tight local-space bounds covering all emitted vertices.</summary>
        [WriteOnly] public NativeArray<Bounds> MeshBounds;

        public void Execute()
        {
            using ProfilerMarker.AutoScope scope = Marker.Auto();

            var opaqueVertices = new NativeList<SectionVertex>(256, Allocator.Temp);
            var cutoutVertices = new NativeList<SectionVertex>(64, Allocator.Temp);
            var transparentVertices = new NativeList<SectionVertex>(64, Allocator.Temp);

            var opaqueIndices = new NativeList<int>(384, Allocator.Temp);
            var cutoutIndices = new NativeList<int>(96, Allocator.Temp);
            var transparentIndices = new NativeList<int>(96, Allocator.Temp);

            var mergeKeys = new NativeArray<ulong>(SectionGrid.Area, Allocator.Temp);
            var vertexMask = new NativeArray<ulong>(VertexMaskWords, Allocator.Temp);
            var greedyQuads = new NativeList<GreedyQuad>(64, Allocator.Temp);

            int3 boundsMin = new int3(SectionGrid.Size, SectionGrid.Size, SectionGrid.Size);
            int3 boundsMax = int3.zero;

            for (int faceIndex = 0; faceIndex < FaceDirections.Count; faceIndex++)
            {
                BuildFaceDirection(
                    faceIndex,
                    mergeKeys,
                    vertexMask,
                    ref greedyQuads,
                    ref opaqueVertices,
                    ref cutoutVertices,
                    ref transparentVertices,
                    ref opaqueIndices,
                    ref cutoutIndices,
                    ref transparentIndices,
                    ref boundsMin,
                    ref boundsMax);
            }

            if (greedyQuads.Length > 0)
            {
                var leftChain = new NativeArray<int>(VertexGridSize, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var bottomChain = new NativeArray<int>(VertexGridSize, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var rightChain = new NativeArray<int>(VertexGridSize, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var topChain = new NativeArray<int>(VertexGridSize, Allocator.Temp, NativeArrayOptions.UninitializedMemory);

                for (int quadIndex = 0; quadIndex < greedyQuads.Length; quadIndex++)
                {
                    GreedyQuad quad = greedyQuads[quadIndex];
                    if (quad.Pass == (int)RenderPass.Opaque)
                    {
                        EmitStitchedGreedyQuad(quad, vertexMask, leftChain, bottomChain, rightChain, topChain, ref opaqueVertices, ref opaqueIndices);
                    }
                    else if (quad.Pass == (int)RenderPass.Cutout)
                    {
                        EmitStitchedGreedyQuad(quad, vertexMask, leftChain, bottomChain, rightChain, topChain, ref cutoutVertices, ref cutoutIndices);
                    }
                    else
                    {
                        EmitStitchedGreedyQuad(quad, vertexMask, leftChain, bottomChain, rightChain, topChain, ref transparentVertices, ref transparentIndices);
                    }
                }
            }

            int opaqueVertexCount = opaqueVertices.Length;
            int cutoutVertexCount = cutoutVertices.Length;
            int transparentVertexCount = transparentVertices.Length;
            int totalVertexCount = opaqueVertexCount + cutoutVertexCount + transparentVertexCount;
            int totalIndexCount = opaqueIndices.Length + cutoutIndices.Length + transparentIndices.Length;

            int mask = (opaqueVertexCount > 0 ? 1 : 0)
                | (cutoutVertexCount > 0 ? 2 : 0)
                | (transparentVertexCount > 0 ? 4 : 0);
            PassMask[0] = mask;

            Bounds tightBounds = totalVertexCount > 0
                ? new Bounds(
                    new Vector3((boundsMin.x + boundsMax.x) * 0.5f, (boundsMin.y + boundsMax.y) * 0.5f, (boundsMin.z + boundsMax.z) * 0.5f),
                    new Vector3(boundsMax.x - boundsMin.x, boundsMax.y - boundsMin.y, boundsMax.z - boundsMin.z))
                : new Bounds(new Vector3(8f, 8f, 8f), Vector3.zero);
            MeshBounds[0] = tightBounds;

            NativeArray<VertexAttributeDescriptor> attributes = SectionVertex.CreateAttributes(Allocator.Temp);
            Output.SetVertexBufferParams(totalVertexCount, attributes);
            bool useUInt32 = totalVertexCount > ushort.MaxValue;
            Output.SetIndexBufferParams(totalIndexCount, useUInt32 ? IndexFormat.UInt32 : IndexFormat.UInt16);

            if (totalVertexCount == 0)
            {
                Output.subMeshCount = 0;
                return;
            }

            NativeArray<SectionVertex> vertices = Output.GetVertexData<SectionVertex>();
            int vertexCursor = 0;
            if (opaqueVertexCount > 0)
            {
                NativeArray<SectionVertex>.Copy(opaqueVertices.AsArray(), 0, vertices, vertexCursor, opaqueVertexCount);
                vertexCursor += opaqueVertexCount;
            }
            if (cutoutVertexCount > 0)
            {
                NativeArray<SectionVertex>.Copy(cutoutVertices.AsArray(), 0, vertices, vertexCursor, cutoutVertexCount);
                vertexCursor += cutoutVertexCount;
            }
            if (transparentVertexCount > 0)
            {
                NativeArray<SectionVertex>.Copy(transparentVertices.AsArray(), 0, vertices, vertexCursor, transparentVertexCount);
            }

            int cutoutVertexOffset = opaqueVertexCount;
            int transparentVertexOffset = opaqueVertexCount + cutoutVertexCount;
            if (useUInt32)
            {
                NativeArray<uint> indices = Output.GetIndexData<uint>();
                int indexCursor = 0;
                WriteIndicesUInt32(indices, opaqueIndices, 0, ref indexCursor);
                WriteIndicesUInt32(indices, cutoutIndices, cutoutVertexOffset, ref indexCursor);
                WriteIndicesUInt32(indices, transparentIndices, transparentVertexOffset, ref indexCursor);
            }
            else
            {
                NativeArray<ushort> indices = Output.GetIndexData<ushort>();
                int indexCursor = 0;
                WriteIndicesUInt16(indices, opaqueIndices, 0, ref indexCursor);
                WriteIndicesUInt16(indices, cutoutIndices, cutoutVertexOffset, ref indexCursor);
                WriteIndicesUInt16(indices, transparentIndices, transparentVertexOffset, ref indexCursor);
            }

            Output.subMeshCount = math.countbits(mask);
            int subMeshIndex = 0;
            int firstIndex = 0;
            int firstVertex = 0;
            if (opaqueVertexCount > 0)
            {
                SetPassSubMesh(subMeshIndex++, firstIndex, opaqueIndices.Length, firstVertex, opaqueVertexCount, tightBounds);
                firstIndex += opaqueIndices.Length;
                firstVertex += opaqueVertexCount;
            }
            if (cutoutVertexCount > 0)
            {
                SetPassSubMesh(subMeshIndex++, firstIndex, cutoutIndices.Length, firstVertex, cutoutVertexCount, tightBounds);
                firstIndex += cutoutIndices.Length;
                firstVertex += cutoutVertexCount;
            }
            if (transparentVertexCount > 0)
            {
                SetPassSubMesh(subMeshIndex, firstIndex, transparentIndices.Length, firstVertex, transparentVertexCount, tightBounds);
            }
        }

        private void BuildFaceDirection(
            int faceIndex,
            NativeArray<ulong> mergeKeys,
            NativeArray<ulong> vertexMask,
            ref NativeList<GreedyQuad> greedyQuads,
            ref NativeList<SectionVertex> opaqueVertices,
            ref NativeList<SectionVertex> cutoutVertices,
            ref NativeList<SectionVertex> transparentVertices,
            ref NativeList<int> opaqueIndices,
            ref NativeList<int> cutoutIndices,
            ref NativeList<int> transparentIndices,
            ref int3 boundsMin,
            ref int3 boundsMax)
        {
            FaceFrame frame = FaceFrame.Of(faceIndex);
            int3 sliceAxis = math.abs(frame.Normal);
            int3 baseOrigin = new int3(
                frame.U.x < 0 ? SectionGrid.Size - 1 : 0,
                frame.U.y < 0 ? SectionGrid.Size - 1 : 0,
                frame.U.z < 0 ? SectionGrid.Size - 1 : 0);

            int stepNormal = Layout.Offset(frame.Normal);
            int stepSlice = Layout.Offset(sliceAxis);
            int stepU = Layout.Offset(frame.U);
            int stepV = Layout.Offset(frame.V);

            int baseCell = Layout.Index(
                baseOrigin.x + Layout.BorderBlocks,
                baseOrigin.y + Layout.BorderBlocks,
                baseOrigin.z + Layout.BorderBlocks);

            int descriptorCount = BlockDescriptors.Length;

            for (int slice = 0; slice < SectionGrid.Size; slice++)
            {
                int sliceCell = baseCell + slice * stepSlice;
                int3 sliceOrigin = baseOrigin + slice * sliceAxis;
                int greedyCount = 0;

                for (int v = 0; v < SectionGrid.Size; v++)
                {
                    int rowCell = sliceCell + v * stepV;
                    int rowOffset = v << 4;
                    for (int u = 0; u < SectionGrid.Size; u++)
                    {
                        int cell = rowCell + u * stepU;
                        byte cellFlags = Flags[cell];
                        if ((cellFlags & (byte)BlockFlags.IsVisible) == 0)
                        {
                            mergeKeys[rowOffset + u] = 0UL;
                            continue;
                        }

                        ushort blockId = Blocks[cell];
                        int frontCell = cell + stepNormal;
                        bool isHidden = (Flags[frontCell] & (byte)BlockFlags.IsOpaque) != 0
                            || ((cellFlags & (byte)BlockFlags.HidesSameNeighbor) != 0 && Blocks[frontCell] == blockId);
                        if (isHidden)
                        {
                            mergeKeys[rowOffset + u] = 0UL;
                            continue;
                        }

                        byte occlusion = ComputeOcclusionCase(frontCell, stepU, stepV);
                        int faceLookupIndex = blockId * FaceDirections.Count + faceIndex;
                        byte layer = FaceTextureLayers[faceLookupIndex];
                        byte styleIndex = FaceSurfaceStyles[faceLookupIndex];
                        BlockDescriptor descriptor = blockId < descriptorCount ? BlockDescriptors[blockId] : BlockDescriptors[0];
                        int pass = (int)descriptor.Pass;

                        ComputeCornerLight(frontCell, -stepU, -stepV, out byte sky0, out int brightness0, out Color32 light0);
                        ComputeCornerLight(frontCell, -stepU, stepV, out byte sky1, out int brightness1, out Color32 light1);
                        ComputeCornerLight(frontCell, stepU, stepV, out byte sky2, out int brightness2, out Color32 light2);
                        ComputeCornerLight(frontCell, stepU, -stepV, out byte sky3, out int brightness3, out Color32 light3);

                        if (descriptor.EmissionLevel > 0)
                        {
                            Color32 selfLight = ComputeSelfEmission(descriptor);
                            light0 = MaxColor(light0, selfLight);
                            light1 = MaxColor(light1, selfLight);
                            light2 = MaxColor(light2, selfLight);
                            light3 = MaxColor(light3, selfLight);
                            int selfPeak = math.max((int)selfLight.r, math.max((int)selfLight.g, (int)selfLight.b));
                            brightness0 = math.max(brightness0, selfPeak);
                            brightness1 = math.max(brightness1, selfPeak);
                            brightness2 = math.max(brightness2, selfPeak);
                            brightness3 = math.max(brightness3, selfPeak);
                        }

                        bool canMerge = IsGreedyMeshingEnabled
                            && occlusion == 0
                            && sky0 == sky1 && sky0 == sky2 && sky0 == sky3
                            && AreColorsEqual(light0, light1)
                            && AreColorsEqual(light0, light2)
                            && AreColorsEqual(light0, light3);

                        if (canMerge)
                        {
                            ulong key = 1UL
                                | ((ulong)(uint)pass << 1)
                                | ((ulong)layer << 3)
                                | ((ulong)sky0 << 11)
                                | ((ulong)light0.r << 19)
                                | ((ulong)light0.g << 27)
                                | ((ulong)light0.b << 35)
                                | ((ulong)styleIndex << 43);
                            mergeKeys[rowOffset + u] = key;
                            greedyCount++;
                            continue;
                        }

                        mergeKeys[rowOffset + u] = 0UL;

                        int3 corner0 = sliceOrigin + u * frame.U + v * frame.V + frame.Origin;
                        int3 corner1 = corner0 + frame.V;
                        int3 corner2 = corner1 + frame.U;
                        int3 corner3 = corner0 + frame.U;
                        ExpandBounds(corner0, corner2, ref boundsMin, ref boundsMax);
                        if (IsGreedyMeshingEnabled)
                        {
                            MarkQuadCorners(vertexMask, corner0, corner1, corner2, corner3);
                        }

                        byte split = (byte)(math.abs(brightness0 - brightness2) > math.abs(brightness1 - brightness3) ? 1 : 0);

                        SectionVertex v0 = MakeVertex(corner0, 0, faceIndex, false, light0, layer, occlusion, sky0, styleIndex);
                        SectionVertex v1 = MakeVertex(corner1, 1, faceIndex, false, light1, layer, occlusion, sky1, styleIndex);
                        SectionVertex v2 = MakeVertex(corner2, 2, faceIndex, false, light2, layer, occlusion, sky2, styleIndex);
                        SectionVertex v3 = MakeVertex(corner3, 3, faceIndex, false, light3, layer, occlusion, sky3, styleIndex);

                        AppendQuad(
                            pass,
                            v0,
                            v1,
                            v2,
                            v3,
                            split,
                            ref opaqueVertices,
                            ref cutoutVertices,
                            ref transparentVertices,
                            ref opaqueIndices,
                            ref cutoutIndices,
                            ref transparentIndices);
                    }
                }

                if (greedyCount == 0)
                {
                    continue;
                }

                for (int v = 0; v < SectionGrid.Size; v++)
                {
                    int rowOffset = v << 4;
                    for (int u = 0; u < SectionGrid.Size; u++)
                    {
                        ulong key = mergeKeys[rowOffset + u];
                        if (key == 0UL)
                        {
                            continue;
                        }

                        int width = 1;
                        while (u + width < SectionGrid.Size && mergeKeys[rowOffset + u + width] == key)
                        {
                            width++;
                        }

                        int height = 1;
                        while (v + height < SectionGrid.Size && RowMatchesKey(mergeKeys, u, width, v + height, key))
                        {
                            height++;
                        }

                        for (int clearV = v; clearV < v + height; clearV++)
                        {
                            int clearRow = clearV << 4;
                            for (int clearU = u; clearU < u + width; clearU++)
                            {
                                mergeKeys[clearRow + clearU] = 0UL;
                            }
                        }

                        int pass = (int)((key >> 1) & 3UL);
                        byte layer = (byte)((key >> 3) & 0xFFUL);
                        byte normalizedSky = (byte)((key >> 11) & 0xFFUL);
                        byte r = (byte)((key >> 19) & 0xFFUL);
                        byte g = (byte)((key >> 27) & 0xFFUL);
                        byte b = (byte)((key >> 35) & 0xFFUL);
                        byte a = (r | g | b) != 0 ? (byte)255 : (byte)0;
                        byte styleIndex = (byte)((key >> 43) & 0xFFUL);
                        Color32 blockLight = new Color32(r, g, b, a);

                        int3 corner0 = sliceOrigin + u * frame.U + v * frame.V + frame.Origin;
                        int3 corner1 = corner0 + height * frame.V;
                        int3 corner2 = corner1 + width * frame.U;
                        int3 corner3 = corner0 + width * frame.U;
                        ExpandBounds(corner0, corner2, ref boundsMin, ref boundsMax);
                        MarkQuadCorners(vertexMask, corner0, corner1, corner2, corner3);

                        if (width == 1 && height == 1)
                        {
                            SectionVertex v0 = MakeVertex(corner0, 0, faceIndex, true, blockLight, layer, 0, normalizedSky, styleIndex);
                            SectionVertex v1 = MakeVertex(corner1, 1, faceIndex, true, blockLight, layer, 0, normalizedSky, styleIndex);
                            SectionVertex v2 = MakeVertex(corner2, 2, faceIndex, true, blockLight, layer, 0, normalizedSky, styleIndex);
                            SectionVertex v3 = MakeVertex(corner3, 3, faceIndex, true, blockLight, layer, 0, normalizedSky, styleIndex);

                            AppendQuad(
                                pass,
                                v0,
                                v1,
                                v2,
                                v3,
                                0,
                                ref opaqueVertices,
                                ref cutoutVertices,
                                ref transparentVertices,
                                ref opaqueIndices,
                                ref cutoutIndices,
                                ref transparentIndices);
                        }
                        else
                        {
                            greedyQuads.Add(new GreedyQuad
                            {
                                Corner0 = corner0,
                                Width = (byte)width,
                                Height = (byte)height,
                                Pass = (byte)pass,
                                FaceIndex = (byte)faceIndex,
                                Layer = layer,
                                NormalizedSky = normalizedSky,
                                StyleIndex = styleIndex,
                                BlockLight = blockLight,
                            });
                        }
                    }
                }
            }
        }

        private void ComputeCornerLight(int frontCell, int towardU, int towardV, out byte normalizedSky, out int brightness, out Color32 blockLight)
        {
            int skySum = 0;
            int3 blockLightSum = 0;
            int sampleCount = 0;
            AccumulateLight(frontCell, ref skySum, ref blockLightSum, ref sampleCount);

            if (HasSmoothLighting)
            {
                int frontU = frontCell + towardU;
                int frontV = frontCell + towardV;
                int frontUV = frontU + towardV;
                bool allowsU = AllowsLight(frontU);
                bool allowsV = AllowsLight(frontV);
                if (allowsU)
                {
                    AccumulateLight(frontU, ref skySum, ref blockLightSum, ref sampleCount);
                }
                if (allowsV)
                {
                    AccumulateLight(frontV, ref skySum, ref blockLightSum, ref sampleCount);
                }
                if ((allowsU || allowsV) && AllowsLight(frontUV))
                {
                    AccumulateLight(frontUV, ref skySum, ref blockLightSum, ref sampleCount);
                }
            }

            int denominator = sampleCount * Layout.LightLevels;
            int halfDenominator = denominator >> 1;
            normalizedSky = (byte)math.min(255, (skySum * 255 + halfDenominator) / denominator);

            int r = math.min(255, (blockLightSum.x + halfDenominator) / denominator);
            int g = math.min(255, (blockLightSum.y + halfDenominator) / denominator);
            int b = math.min(255, (blockLightSum.z + halfDenominator) / denominator);
            byte a = (r | g | b) != 0 ? (byte)255 : (byte)0;
            blockLight = new Color32((byte)r, (byte)g, (byte)b, a);
            brightness = math.max(normalizedSky, math.max(r, math.max(g, b)));
        }

        private void AccumulateLight(int cell, ref int skySum, ref int3 blockLightSum, ref int sampleCount)
        {
            skySum += Sky[cell];
            sampleCount++;
            int packedLight = BlockLight[cell];
            int candidateLevel = packedLight & LightJob.LevelMask;
            if (candidateLevel == 0)
            {
                return;
            }
            int paletteIndex = math.min(packedLight >> LightJob.ColorShift, LightPalette.Length - 1);
            Color32 color = LightPalette[paletteIndex];
            blockLightSum += new int3(color.r, color.g, color.b) * candidateLevel;
        }

        private Color32 ComputeSelfEmission(BlockDescriptor descriptor)
        {
            int maxLevel = Layout.LightLevels;
            int clampedLevel = math.min(descriptor.EmissionLevel, maxLevel);
            int paletteIndex = math.min(descriptor.LightColorIndex, LightPalette.Length - 1);
            Color32 color = LightPalette[paletteIndex];
            int halfMax = maxLevel >> 1;
            byte r = (byte)math.min(255, (color.r * clampedLevel + halfMax) / maxLevel);
            byte g = (byte)math.min(255, (color.g * clampedLevel + halfMax) / maxLevel);
            byte b = (byte)math.min(255, (color.b * clampedLevel + halfMax) / maxLevel);
            byte a = (r | g | b) != 0 ? (byte)255 : (byte)0;
            return new Color32(r, g, b, a);
        }

        private static Color32 MaxColor(Color32 left, Color32 right)
        {
            byte r = left.r > right.r ? left.r : right.r;
            byte g = left.g > right.g ? left.g : right.g;
            byte b = left.b > right.b ? left.b : right.b;
            byte a = (r | g | b) != 0 ? (byte)255 : (byte)0;
            return new Color32(r, g, b, a);
        }

        private byte ComputeOcclusionCase(int frontCell, int stepU, int stepV)
        {
            return (byte)(IsOpaqueBit(frontCell - stepU - stepV)
                | (IsOpaqueBit(frontCell - stepV) << 1)
                | (IsOpaqueBit(frontCell + stepU - stepV) << 2)
                | (IsOpaqueBit(frontCell - stepU) << 3)
                | (IsOpaqueBit(frontCell + stepU) << 4)
                | (IsOpaqueBit(frontCell - stepU + stepV) << 5)
                | (IsOpaqueBit(frontCell + stepV) << 6)
                | (IsOpaqueBit(frontCell + stepU + stepV) << 7));
        }

        private void EmitStitchedGreedyQuad(
            GreedyQuad quad,
            NativeArray<ulong> vertexMask,
            NativeArray<int> leftChain,
            NativeArray<int> bottomChain,
            NativeArray<int> rightChain,
            NativeArray<int> topChain,
            ref NativeList<SectionVertex> vertices,
            ref NativeList<int> indices)
        {
            FaceFrame frame = FaceFrame.Of(quad.FaceIndex);
            int3 corner0 = quad.Corner0;
            int3 corner1 = corner0 + quad.Height * frame.V;
            int3 corner2 = corner1 + quad.Width * frame.U;
            int3 corner3 = corner0 + quad.Width * frame.U;

            int index0 = vertices.Length;
            vertices.Add(MakeVertex(corner0, 0, quad.FaceIndex, true, quad.BlockLight, quad.Layer, 0, quad.NormalizedSky, quad.StyleIndex));
            int index1 = vertices.Length;
            vertices.Add(MakeVertex(corner1, 1, quad.FaceIndex, true, quad.BlockLight, quad.Layer, 0, quad.NormalizedSky, quad.StyleIndex));
            int index2 = vertices.Length;
            vertices.Add(MakeVertex(corner2, 2, quad.FaceIndex, true, quad.BlockLight, quad.Layer, 0, quad.NormalizedSky, quad.StyleIndex));
            int index3 = vertices.Length;
            vertices.Add(MakeVertex(corner3, 3, quad.FaceIndex, true, quad.BlockLight, quad.Layer, 0, quad.NormalizedSky, quad.StyleIndex));

            int leftCount = CollectEdgeChain(vertexMask, corner0, frame.V, quad.Height, index0, index1, quad, ref vertices, leftChain);
            int bottomCount = CollectEdgeChain(vertexMask, corner0, frame.U, quad.Width, index0, index3, quad, ref vertices, bottomChain);
            int rightCount = CollectEdgeChain(vertexMask, corner2, -frame.V, quad.Height, index2, index3, quad, ref vertices, rightChain);
            int topCount = CollectEdgeChain(vertexMask, corner2, -frame.U, quad.Width, index2, index1, quad, ref vertices, topChain);

            // Split cleanly along diagonal corner1 <-> corner3 so all triangles have strictly positive area and match winding.
            int bottomPivot = bottomChain[1];
            for (int step = 0; step < leftCount - 1; step++)
            {
                indices.Add(leftChain[step]);
                indices.Add(leftChain[step + 1]);
                indices.Add(bottomPivot);
            }
            for (int step = 1; step < bottomCount - 1; step++)
            {
                indices.Add(index1);
                indices.Add(bottomChain[step + 1]);
                indices.Add(bottomChain[step]);
            }

            int topPivot = topChain[1];
            for (int step = 0; step < rightCount - 1; step++)
            {
                indices.Add(rightChain[step]);
                indices.Add(rightChain[step + 1]);
                indices.Add(topPivot);
            }
            for (int step = 1; step < topCount - 1; step++)
            {
                indices.Add(index3);
                indices.Add(topChain[step + 1]);
                indices.Add(topChain[step]);
            }
        }

        private int CollectEdgeChain(
            NativeArray<ulong> vertexMask,
            int3 startPosition,
            int3 stepDirection,
            int length,
            int startVertexIndex,
            int endVertexIndex,
            GreedyQuad quad,
            ref NativeList<SectionVertex> vertices,
            NativeArray<int> chain)
        {
            chain[0] = startVertexIndex;
            int count = 1;
            if (length > 1)
            {
                int3 endPosition = startPosition + length * stepDirection;
                bool isSectionBorderEdge = IsEdgeOnSectionBoundary(startPosition, endPosition);
                for (int step = 1; step < length; step++)
                {
                    int3 point = startPosition + step * stepDirection;
                    if (IsVertexMarked(vertexMask, point) || (isSectionBorderEdge && HasNeighborSectionVertex(point)))
                    {
                        int vertexIndex = vertices.Length;
                        vertices.Add(MakeVertex(point, 0, quad.FaceIndex, true, quad.BlockLight, quad.Layer, 0, quad.NormalizedSky, quad.StyleIndex));
                        chain[count++] = vertexIndex;
                    }
                }
            }
            chain[count++] = endVertexIndex;
            return count;
        }

        private bool HasNeighborSectionVertex(int3 corner)
        {
            int border = Layout.BorderBlocks;
            bool hasOutsideVisible = false;
            bool hasNonOpaque = false;

            for (int dz = -1; dz <= 0; dz++)
            {
                int z = corner.z + dz;
                bool zOutside = (uint)z >= SectionGrid.Size;
                for (int dy = -1; dy <= 0; dy++)
                {
                    int y = corner.y + dy;
                    bool yOutside = (uint)y >= SectionGrid.Size;
                    for (int dx = -1; dx <= 0; dx++)
                    {
                        int x = corner.x + dx;
                        byte flags = Flags[Layout.Index(x + border, y + border, z + border)];
                        if ((flags & (byte)BlockFlags.IsOpaque) == 0)
                        {
                            hasNonOpaque = true;
                        }
                        if ((zOutside || yOutside || (uint)x >= SectionGrid.Size)
                            && (flags & (byte)BlockFlags.IsVisible) != 0)
                        {
                            hasOutsideVisible = true;
                        }
                    }
                }
            }
            return hasOutsideVisible && hasNonOpaque;
        }

        private static bool IsEdgeOnSectionBoundary(int3 start, int3 end)
        {
            return (start.x == end.x && (start.x == 0 || start.x == SectionGrid.Size))
                || (start.y == end.y && (start.y == 0 || start.y == SectionGrid.Size))
                || (start.z == end.z && (start.z == 0 || start.z == SectionGrid.Size));
        }

        private static void MarkVertex(NativeArray<ulong> vertexMask, int3 corner)
        {
            int bit = (corner.y * VertexGridSize + corner.z) * VertexGridSize + corner.x;
            vertexMask[bit >> 6] |= 1UL << (bit & 63);
        }

        private static void MarkQuadCorners(NativeArray<ulong> vertexMask, int3 corner0, int3 corner1, int3 corner2, int3 corner3)
        {
            MarkVertex(vertexMask, corner0);
            MarkVertex(vertexMask, corner1);
            MarkVertex(vertexMask, corner2);
            MarkVertex(vertexMask, corner3);
        }

        private static bool IsVertexMarked(NativeArray<ulong> vertexMask, int3 corner)
        {
            int bit = (corner.y * VertexGridSize + corner.z) * VertexGridSize + corner.x;
            return (vertexMask[bit >> 6] & (1UL << (bit & 63))) != 0UL;
        }

        private void SetPassSubMesh(int subMeshIndex, int firstIndex, int indexCount, int firstVertex, int vertexCount, Bounds bounds)
        {
            var descriptor = new SubMeshDescriptor(firstIndex, indexCount)
            {
                bounds = bounds,
                firstVertex = firstVertex,
                vertexCount = vertexCount,
            };
            Output.SetSubMesh(
                subMeshIndex,
                descriptor,
                MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);
        }

        private bool AllowsLight(int cell) => (Flags[cell] & (byte)BlockFlags.AllowsLight) != 0;

        private int IsOpaqueBit(int cell) => (Flags[cell] & (byte)BlockFlags.IsOpaque) != 0 ? 1 : 0;

        private static bool RowMatchesKey(NativeArray<ulong> mergeKeys, int startU, int width, int rowV, ulong key)
        {
            int rowOffset = rowV << 4;
            for (int u = startU; u < startU + width; u++)
            {
                if (mergeKeys[rowOffset + u] != key)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool AreColorsEqual(Color32 a, Color32 b)
        {
            return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        }

        private static void ExpandBounds(int3 cornerA, int3 cornerB, ref int3 boundsMin, ref int3 boundsMax)
        {
            boundsMin = math.min(boundsMin, math.min(cornerA, cornerB));
            boundsMax = math.max(boundsMax, math.max(cornerA, cornerB));
        }

        private static SectionVertex MakeVertex(
            int3 position,
            int cornerIndex,
            int faceIndex,
            bool isGreedy,
            Color32 blockLight,
            byte layer,
            byte occlusion,
            byte sky,
            byte styleIndex)
        {
            return new SectionVertex
            {
                X = (byte)position.x,
                Y = (byte)position.y,
                Z = (byte)position.z,
                CornerAndFace = SectionVertex.PackCornerAndFace(cornerIndex, faceIndex, isGreedy),
                BlockLight = blockLight,
                Layer = layer,
                Occlusion = occlusion,
                Sky = sky,
                StyleIndex = styleIndex,
            };
        }

        private static void AppendQuad(
            int pass,
            SectionVertex v0,
            SectionVertex v1,
            SectionVertex v2,
            SectionVertex v3,
            byte split,
            ref NativeList<SectionVertex> opaqueVertices,
            ref NativeList<SectionVertex> cutoutVertices,
            ref NativeList<SectionVertex> transparentVertices,
            ref NativeList<int> opaqueIndices,
            ref NativeList<int> cutoutIndices,
            ref NativeList<int> transparentIndices)
        {
            if (pass == (int)RenderPass.Opaque)
            {
                AppendQuadToPass(v0, v1, v2, v3, split, ref opaqueVertices, ref opaqueIndices);
            }
            else if (pass == (int)RenderPass.Cutout)
            {
                AppendQuadToPass(v0, v1, v2, v3, split, ref cutoutVertices, ref cutoutIndices);
            }
            else
            {
                AppendQuadToPass(v0, v1, v2, v3, split, ref transparentVertices, ref transparentIndices);
            }
        }

        private static void AppendQuadToPass(
            SectionVertex v0,
            SectionVertex v1,
            SectionVertex v2,
            SectionVertex v3,
            byte split,
            ref NativeList<SectionVertex> vertices,
            ref NativeList<int> indices)
        {
            int firstVertex = vertices.Length;
            vertices.Add(v0);
            vertices.Add(v1);
            vertices.Add(v2);
            vertices.Add(v3);

            int splitOffset = split;
            indices.Add(firstVertex + splitOffset);
            indices.Add(firstVertex + splitOffset + 1);
            indices.Add(firstVertex + splitOffset + 2);
            indices.Add(firstVertex + splitOffset + 2);
            indices.Add(firstVertex + ((splitOffset + 3) & 3));
            indices.Add(firstVertex + splitOffset);
        }

        private static void WriteIndicesUInt16(NativeArray<ushort> destination, NativeList<int> source, int vertexOffset, ref int cursor)
        {
            for (int index = 0; index < source.Length; index++)
            {
                destination[cursor++] = (ushort)(source[index] + vertexOffset);
            }
        }

        private static void WriteIndicesUInt32(NativeArray<uint> destination, NativeList<int> source, int vertexOffset, ref int cursor)
        {
            for (int index = 0; index < source.Length; index++)
            {
                destination[cursor++] = (uint)(source[index] + vertexOffset);
            }
        }
    }
}

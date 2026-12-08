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
    /// Uses lossless hybrid greedy meshing on unoccluded (Occlusion == 0), uniformly lit coplanar faces
    /// while preserving exact per-face AO tiles and smooth lighting on shadowed or lit-gradient edges.
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct MeshJob : IJob
    {
        private static readonly ProfilerMarker Marker = new ProfilerMarker("BlockyMesher.Mesh");

        public NeighborhoodLayout Layout;
        [ReadOnly] public NativeArray<ushort> Blocks;
        [ReadOnly] public NativeArray<byte> Flags;
        [ReadOnly] public NativeArray<byte> Sky;
        [ReadOnly] public NativeArray<byte> BlockLight;
        [ReadOnly] public NativeArray<BlockDescriptor> BlockDescriptors;
        [ReadOnly] public NativeArray<byte> FaceTextureLayers;
        [ReadOnly] public NativeArray<Color32> LightPalette;
        public LightConnectionTable ConnectionTable;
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

            var opaqueSplits = new NativeList<byte>(64, Allocator.Temp);
            var cutoutSplits = new NativeList<byte>(16, Allocator.Temp);
            var transparentSplits = new NativeList<byte>(16, Allocator.Temp);

            var mergeKeys = new NativeArray<ulong>(SectionGrid.Area, Allocator.Temp);

            int3 boundsMin = new int3(SectionGrid.Size, SectionGrid.Size, SectionGrid.Size);
            int3 boundsMax = int3.zero;

            for (int faceIndex = 0; faceIndex < FaceDirections.Count; faceIndex++)
            {
                BuildFaceDirection(
                    faceIndex,
                    mergeKeys,
                    ref opaqueVertices,
                    ref cutoutVertices,
                    ref transparentVertices,
                    ref opaqueSplits,
                    ref cutoutSplits,
                    ref transparentSplits,
                    ref boundsMin,
                    ref boundsMax);
            }

            int opaqueVertexCount = opaqueVertices.Length;
            int cutoutVertexCount = cutoutVertices.Length;
            int transparentVertexCount = transparentVertices.Length;
            int totalVertexCount = opaqueVertexCount + cutoutVertexCount + transparentVertexCount;
            int totalQuadCount = totalVertexCount >> 2;
            int totalIndexCount = totalQuadCount * 6;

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

            if (useUInt32)
            {
                NativeArray<uint> indices = Output.GetIndexData<uint>();
                int quadCursor = 0;
                WriteIndicesUInt32(indices, opaqueSplits, ref quadCursor);
                WriteIndicesUInt32(indices, cutoutSplits, ref quadCursor);
                WriteIndicesUInt32(indices, transparentSplits, ref quadCursor);
            }
            else
            {
                NativeArray<ushort> indices = Output.GetIndexData<ushort>();
                int quadCursor = 0;
                WriteIndicesUInt16(indices, opaqueSplits, ref quadCursor);
                WriteIndicesUInt16(indices, cutoutSplits, ref quadCursor);
                WriteIndicesUInt16(indices, transparentSplits, ref quadCursor);
            }

            Output.subMeshCount = math.countbits(mask);
            int subMeshIndex = 0;
            int firstQuad = 0;
            if (opaqueVertexCount > 0)
            {
                int quadCount = opaqueVertexCount >> 2;
                SetPassSubMesh(subMeshIndex++, firstQuad, quadCount, tightBounds);
                firstQuad += quadCount;
            }
            if (cutoutVertexCount > 0)
            {
                int quadCount = cutoutVertexCount >> 2;
                SetPassSubMesh(subMeshIndex++, firstQuad, quadCount, tightBounds);
                firstQuad += quadCount;
            }
            if (transparentVertexCount > 0)
            {
                int quadCount = transparentVertexCount >> 2;
                SetPassSubMesh(subMeshIndex, firstQuad, quadCount, tightBounds);
            }
        }

        private void BuildFaceDirection(
            int faceIndex,
            NativeArray<ulong> mergeKeys,
            ref NativeList<SectionVertex> opaqueVertices,
            ref NativeList<SectionVertex> cutoutVertices,
            ref NativeList<SectionVertex> transparentVertices,
            ref NativeList<byte> opaqueSplits,
            ref NativeList<byte> cutoutSplits,
            ref NativeList<byte> transparentSplits,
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
                        byte layer = FaceTextureLayers[blockId * FaceDirections.Count + faceIndex];
                        int pass = (int)(blockId < descriptorCount ? BlockDescriptors[blockId].Pass : RenderPass.Opaque);

                        ComputeCornerLight(cell, frontCell, -stepU, -stepV, out int sky0, out int level0, out Color32 light0);
                        ComputeCornerLight(cell, frontCell, -stepU, stepV, out int sky1, out int level1, out Color32 light1);
                        ComputeCornerLight(cell, frontCell, stepU, stepV, out int sky2, out int level2, out Color32 light2);
                        ComputeCornerLight(cell, frontCell, stepU, -stepV, out int sky3, out int level3, out Color32 light3);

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
                                | ((ulong)(uint)sky0 << 11)
                                | ((ulong)light0.r << 16)
                                | ((ulong)light0.g << 24)
                                | ((ulong)light0.b << 32)
                                | ((ulong)light0.a << 40);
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

                        int brightness0 = sky0 + level0;
                        int brightness1 = sky1 + level1;
                        int brightness2 = sky2 + level2;
                        int brightness3 = sky3 + level3;
                        byte split = (byte)(math.abs(brightness0 - brightness2) > math.abs(brightness1 - brightness3) ? 1 : 0);

                        SectionVertex v0 = MakeVertex(corner0, 0, faceIndex, false, light0, layer, occlusion, NormalizeSky(sky0));
                        SectionVertex v1 = MakeVertex(corner1, 1, faceIndex, false, light1, layer, occlusion, NormalizeSky(sky1));
                        SectionVertex v2 = MakeVertex(corner2, 2, faceIndex, false, light2, layer, occlusion, NormalizeSky(sky2));
                        SectionVertex v3 = MakeVertex(corner3, 3, faceIndex, false, light3, layer, occlusion, NormalizeSky(sky3));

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
                            ref opaqueSplits,
                            ref cutoutSplits,
                            ref transparentSplits);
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
                        int sky = (int)((key >> 11) & 0xFUL);
                        byte normalizedSky = NormalizeSky(sky);
                        Color32 blockLight = new Color32(
                            (byte)((key >> 16) & 0xFFUL),
                            (byte)((key >> 24) & 0xFFUL),
                            (byte)((key >> 32) & 0xFFUL),
                            (byte)((key >> 40) & 0xFFUL));

                        int3 corner0 = sliceOrigin + u * frame.U + v * frame.V + frame.Origin;
                        int3 corner1 = corner0 + height * frame.V;
                        int3 corner2 = corner1 + width * frame.U;
                        int3 corner3 = corner0 + width * frame.U;
                        ExpandBounds(corner0, corner2, ref boundsMin, ref boundsMax);

                        SectionVertex v0 = MakeVertex(corner0, 0, faceIndex, true, blockLight, layer, 0, normalizedSky);
                        SectionVertex v1 = MakeVertex(corner1, 1, faceIndex, true, blockLight, layer, 0, normalizedSky);
                        SectionVertex v2 = MakeVertex(corner2, 2, faceIndex, true, blockLight, layer, 0, normalizedSky);
                        SectionVertex v3 = MakeVertex(corner3, 3, faceIndex, true, blockLight, layer, 0, normalizedSky);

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
                            ref opaqueSplits,
                            ref cutoutSplits,
                            ref transparentSplits);
                    }
                }
            }
        }

        private void ComputeCornerLight(int cell, int frontCell, int towardU, int towardV, out int sky, out int level, out Color32 blockLight)
        {
            sky = 0;
            level = 0;
            int3 colors = 0;
            int count = 0;
            SampleBrightest(frontCell, ref sky, ref level, ref colors, ref count);

            if (HasSmoothLighting)
            {
                int frontU = frontCell + towardU;
                int frontV = frontCell + towardV;
                int ownU = cell + towardU;
                int ownV = cell + towardV;
                int frontUV = frontU + towardV;
                int ownUV = ownU + towardV;
                int passableMask = AllowsLightBit(frontU)
                    | (AllowsLightBit(frontV) << 1)
                    | (AllowsLightBit(ownU) << 2)
                    | (AllowsLightBit(ownV) << 3)
                    | (AllowsLightBit(frontUV) << 4)
                    | (AllowsLightBit(ownUV) << 5);

                int connectedMask = ConnectionTable[passableMask];
                if ((connectedMask & 1) != 0)
                {
                    SampleBrightest(frontU, ref sky, ref level, ref colors, ref count);
                }
                if ((connectedMask & 2) != 0)
                {
                    SampleBrightest(frontV, ref sky, ref level, ref colors, ref count);
                }
                if ((connectedMask & 4) != 0)
                {
                    SampleBrightest(ownU, ref sky, ref level, ref colors, ref count);
                }
                if ((connectedMask & 8) != 0)
                {
                    SampleBrightest(ownV, ref sky, ref level, ref colors, ref count);
                }
                if ((connectedMask & 16) != 0)
                {
                    SampleBrightest(frontUV, ref sky, ref level, ref colors, ref count);
                }
                if ((connectedMask & 32) != 0)
                {
                    SampleBrightest(ownUV, ref sky, ref level, ref colors, ref count);
                }
            }

            if (count > 0)
            {
                int denominator = count * Layout.LightLevels;
                int halfDenominator = denominator >> 1;
                int r = math.min(255, (colors.x * level + halfDenominator) / denominator);
                int g = math.min(255, (colors.y * level + halfDenominator) / denominator);
                int b = math.min(255, (colors.z * level + halfDenominator) / denominator);
                blockLight = new Color32((byte)r, (byte)g, (byte)b, 255);
            }
            else
            {
                blockLight = new Color32(0, 0, 0, 0);
            }
        }

        private void SampleBrightest(int cell, ref int sky, ref int level, ref int3 colors, ref int count)
        {
            sky = math.max(sky, Sky[cell]);
            int packedLight = BlockLight[cell];
            int candidateLevel = packedLight & LightJob.LevelMask;
            if (candidateLevel == 0 || candidateLevel < level)
            {
                return;
            }
            if (candidateLevel > level)
            {
                level = candidateLevel;
                colors = 0;
                count = 0;
            }
            int paletteIndex = math.min(packedLight >> LightJob.ColorShift, LightPalette.Length - 1);
            Color32 color = LightPalette[paletteIndex];
            colors += new int3(color.r, color.g, color.b);
            count++;
        }

        private byte NormalizeSky(int sky)
        {
            int maxLevel = Layout.LightLevels;
            return (byte)math.min(255, (sky * 255 + (maxLevel >> 1)) / maxLevel);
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

        private void SetPassSubMesh(int subMeshIndex, int firstQuad, int quadCount, Bounds bounds)
        {
            var descriptor = new SubMeshDescriptor(firstQuad * 6, quadCount * 6)
            {
                bounds = bounds,
                firstVertex = firstQuad * 4,
                vertexCount = quadCount * 4,
            };
            Output.SetSubMesh(
                subMeshIndex,
                descriptor,
                MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);
        }

        private int AllowsLightBit(int cell) => (Flags[cell] & (byte)BlockFlags.AllowsLight) != 0 ? 1 : 0;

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
            byte sky)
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
                Unused = 0,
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
            ref NativeList<byte> opaqueSplits,
            ref NativeList<byte> cutoutSplits,
            ref NativeList<byte> transparentSplits)
        {
            if (pass == (int)RenderPass.Opaque)
            {
                opaqueVertices.Add(v0);
                opaqueVertices.Add(v1);
                opaqueVertices.Add(v2);
                opaqueVertices.Add(v3);
                opaqueSplits.Add(split);
            }
            else if (pass == (int)RenderPass.Cutout)
            {
                cutoutVertices.Add(v0);
                cutoutVertices.Add(v1);
                cutoutVertices.Add(v2);
                cutoutVertices.Add(v3);
                cutoutSplits.Add(split);
            }
            else
            {
                transparentVertices.Add(v0);
                transparentVertices.Add(v1);
                transparentVertices.Add(v2);
                transparentVertices.Add(v3);
                transparentSplits.Add(split);
            }
        }

        private static void WriteIndicesUInt16(NativeArray<ushort> indices, NativeList<byte> splits, ref int quadCursor)
        {
            for (int splitIndex = 0; splitIndex < splits.Length; splitIndex++)
            {
                int firstVertex = quadCursor * 4;
                int firstIndex = quadCursor * 6;
                int split = splits[splitIndex];
                indices[firstIndex + 0] = (ushort)(firstVertex + split);
                indices[firstIndex + 1] = (ushort)(firstVertex + split + 1);
                indices[firstIndex + 2] = (ushort)(firstVertex + split + 2);
                indices[firstIndex + 3] = (ushort)(firstVertex + split + 2);
                indices[firstIndex + 4] = (ushort)(firstVertex + ((split + 3) & 3));
                indices[firstIndex + 5] = (ushort)(firstVertex + split);
                quadCursor++;
            }
        }

        private static void WriteIndicesUInt32(NativeArray<uint> indices, NativeList<byte> splits, ref int quadCursor)
        {
            for (int splitIndex = 0; splitIndex < splits.Length; splitIndex++)
            {
                int firstVertex = quadCursor * 4;
                int firstIndex = quadCursor * 6;
                int split = splits[splitIndex];
                indices[firstIndex + 0] = (uint)(firstVertex + split);
                indices[firstIndex + 1] = (uint)(firstVertex + split + 1);
                indices[firstIndex + 2] = (uint)(firstVertex + split + 2);
                indices[firstIndex + 3] = (uint)(firstVertex + split + 2);
                indices[firstIndex + 4] = (uint)(firstVertex + ((split + 3) & 3));
                indices[firstIndex + 5] = (uint)(firstVertex + split);
                quadCursor++;
            }
        }
    }
}

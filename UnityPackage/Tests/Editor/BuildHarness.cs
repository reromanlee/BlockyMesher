using System;
using System.Collections.Generic;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Meshing;
using reromanlee.BlockyMesher.Storage;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Tests
{
    /// <summary>Isolated storage and section-build harness for deterministic lighting and meshing assertions.</summary>
    internal sealed class BuildHarness : IDisposable
    {
        public readonly TestBlocks Blocks = new TestBlocks();
        public readonly BlockStorage Storage;
        public readonly SectionBuild Build = new SectionBuild();
        public BuildSettings Settings = new BuildSettings
        {
            HasSmoothLighting = true,
            IsSolidBelowWorld = false,
            IsGreedyMeshingEnabled = true,
        };

        private int2 _builtColumn;
        private int _builtSectionY;

        public BuildHarness(int sectionsPerColumn = 4)
        {
            Storage = new BlockStorage(sectionsPerColumn, Blocks.Table.Blocks);
        }

        public void Set(int x, int y, int z, ushort blockId)
        {
            Storage.SetBlock(new int3(x, y, z), blockId, shouldCreateColumn: true);
        }

        public void Fill(int3 min, int3 max, ushort blockId)
        {
            Storage.Fill(min, max, blockId, shouldCreateColumns: true);
        }

        public void Run(int2 column = default, int sectionY = 0, ColliderMode colliderMode = ColliderMode.None)
        {
            Build.Cancel();
            _builtColumn = column;
            _builtSectionY = sectionY;
            NeighborhoodLayout layout = NeighborhoodLayout.ForLightLevels(Settings.EffectiveLightLevels);
            Build.EnsureLayout(layout);
            Storage.CopyNeighborhood(
                column,
                sectionY,
                Settings.IsSolidBelowWorld,
                layout,
                Build.NeighborhoodBlocks,
                Build.NeighborhoodBoxSkyStart);
            Build.Schedule(
                column,
                sectionY,
                Blocks.Table.Blocks,
                Blocks.Table.FaceTextureLayers,
                Blocks.Table.LightPalette,
                Settings,
                colliderMode).Complete();
        }

        private int CellIndex(int3 worldPosition)
        {
            NeighborhoodLayout layout = Build.Layout;
            int3 box = worldPosition - new int3(_builtColumn.x, _builtSectionY, _builtColumn.y) * SectionGrid.Size + layout.BorderBlocks;
            return layout.Index(box.x, box.y, box.z);
        }

        public ushort BlockAt(int x, int y, int z) => Build.NeighborhoodBlocks[CellIndex(new int3(x, y, z))];
        public int SkyAt(int x, int y, int z) => Build.Sky[CellIndex(new int3(x, y, z))];
        public int BlockLightAt(int x, int y, int z) => Build.BlockLight[CellIndex(new int3(x, y, z))] & LightJob.LevelMask;
        public int LightColorAt(int x, int y, int z) => Build.BlockLight[CellIndex(new int3(x, y, z))] >> LightJob.ColorShift;

        public int VertexCount => Build.Result.vertexCount;
        public int FaceCount => VertexCount / 4;
        public IndexFormat IndexFormat => Build.Result.indexFormat;

        public int IndexCount(RenderPass pass)
        {
            int bit = 1 << (int)pass;
            if ((Build.PassMask & bit) == 0)
            {
                return 0;
            }
            return Build.Result.GetSubMesh(math.countbits(Build.PassMask & (bit - 1))).indexCount;
        }

        public SectionVertex[] Vertices => Build.Result.GetVertexData<SectionVertex>().ToArray();

        public int[] Indices
        {
            get
            {
                Mesh.MeshData data = Build.Result;
                var indices = new List<int>();
                if (data.indexFormat == IndexFormat.UInt16)
                {
                    foreach (ushort index in data.GetIndexData<ushort>())
                    {
                        indices.Add(index);
                    }
                }
                else
                {
                    foreach (uint index in data.GetIndexData<uint>())
                    {
                        indices.Add((int)index);
                    }
                }
                return indices.ToArray();
            }
        }

        public List<SectionVertex[]> FacesAt(Func<SectionVertex, bool> cornerPredicate)
        {
            var faces = new List<SectionVertex[]>();
            SectionVertex[] vertices = Vertices;
            for (int index = 0; index < vertices.Length; index += 4)
            {
                var face = new[] { vertices[index], vertices[index + 1], vertices[index + 2], vertices[index + 3] };
                if (Array.TrueForAll(face, vertex => cornerPredicate(vertex)))
                {
                    faces.Add(face);
                }
            }
            return faces;
        }

        public void Dispose()
        {
            Build.Dispose();
            Storage.Dispose();
            Blocks.Dispose();
        }
    }
}

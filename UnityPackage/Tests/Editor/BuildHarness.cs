using System;
using System.Collections.Generic;
using reromanlee.BlockyMesher.Blocks;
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

        public BuildHarness(int sectionsPerColumn = 4, Action<BlockRegistry> configureRegistry = null)
        {
            if (configureRegistry != null)
            {
                configureRegistry(Blocks.Registry);
                Blocks.Table.Dispose();
                Blocks.Table = Blocks.Registry.Bake(Unity.Collections.Allocator.Persistent);
            }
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
                Blocks.Table.FaceSurfaceStyles,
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
            int[] indices = Indices;
            if (indices.Length == 0)
            {
                return faces;
            }

            int faceMin = int.MaxValue;
            int faceMax = -1;
            for (int index = 0; index + 2 < indices.Length; index += 3)
            {
                int a = indices[index];
                int b = indices[index + 1];
                int c = indices[index + 2];
                int triMin = math.min(a, math.min(b, c));
                int triMax = math.max(a, math.max(b, c));
                if (faceMax >= 0 && triMin > faceMax)
                {
                    CollectFaceIfMatches(vertices, faceMin, faceMax, cornerPredicate, faces);
                    faceMin = triMin;
                    faceMax = triMax;
                }
                else
                {
                    faceMin = math.min(faceMin, triMin);
                    faceMax = math.max(faceMax, triMax);
                }
            }
            if (faceMax >= 0)
            {
                CollectFaceIfMatches(vertices, faceMin, faceMax, cornerPredicate, faces);
            }
            return faces;
        }

        private static void CollectFaceIfMatches(
            SectionVertex[] vertices,
            int faceMin,
            int faceMax,
            Func<SectionVertex, bool> cornerPredicate,
            List<SectionVertex[]> faces)
        {
            int count = faceMax - faceMin + 1;
            var face = new SectionVertex[count];
            for (int offset = 0; offset < count; offset++)
            {
                SectionVertex vertex = vertices[faceMin + offset];
                if (!cornerPredicate(vertex))
                {
                    return;
                }
                face[offset] = vertex;
            }
            faces.Add(face);
        }

        public void Dispose()
        {
            Build.Dispose();
            Storage.Dispose();
            Blocks.Dispose();
        }
    }
}

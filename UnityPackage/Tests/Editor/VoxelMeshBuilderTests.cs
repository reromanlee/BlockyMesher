using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Editor;
using reromanlee.BlockyMesher.Props;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace reromanlee.BlockyMesher.Tests
{
    public class VoxelMeshBuilderTests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            for (int index = 0; index < _created.Count; index++)
            {
                if (_created[index] != null)
                {
                    Object.DestroyImmediate(_created[index]);
                }
            }
            _created.Clear();
            BlockyProp.ClearSharedMaterials();
        }

        [Test]
        public void VoxelVertexMatchesTwentyByteLayoutBudget()
        {
            Assert.AreEqual(20, VoxelVertex.SizeBytes);
            Assert.AreEqual(20, UnsafeUtility.SizeOf<VoxelVertex>());
        }

        [Test]
        public void UniformEightCubedModelMergesToSixGreedyQuads()
        {
            VoxelModelAsset model = CreateFilledModel(8, 8, 8, 1);
            model.Palette = new[]
            {
                new Color32(0, 0, 0, 0),
                new Color32(180, 120, 64, 255),
            };

            VoxelBuildSettings nonGreedySettings = VoxelBuildSettings.Default;
            nonGreedySettings.IsGreedyMeshingEnabled = false;
            nonGreedySettings.ShouldMarkNoLongerReadable = false;

            Mesh nonGreedyMesh = Track(VoxelMeshBuilder.Build(model, nonGreedySettings));
            int nonGreedyQuads = nonGreedyMesh.vertexCount / 4;
            Assert.AreEqual(384, nonGreedyQuads, "8x8x8 uniform solid model must cull internal faces leaving 6 * 64 = 384 exposed quads");

            VoxelBuildSettings greedySettings = VoxelBuildSettings.Default;
            greedySettings.IsGreedyMeshingEnabled = true;
            greedySettings.ShouldMarkNoLongerReadable = false;

            Mesh greedyMesh = Track(VoxelMeshBuilder.Build(model, greedySettings));
            int greedyQuads = greedyMesh.vertexCount / 4;
            Assert.AreEqual(6, greedyQuads, "8x8x8 uniform solid model must greedy-merge to 6 quads (24 vertices)");
            Assert.AreEqual(24, greedyMesh.vertexCount);
            Assert.AreEqual(36, greedyMesh.GetIndexCount(0));
            Assert.AreEqual(IndexFormat.UInt16, greedyMesh.indexFormat);
            Assert.AreEqual(Vector3.one, greedyMesh.bounds.size);
            Assert.AreEqual(new Vector3(0f, 0.5f, 0f), greedyMesh.bounds.center);
            AssertAllTrianglesWindClockwiseAlongNormal(greedyMesh);

            Color32[] colors = greedyMesh.colors32;
            Assert.AreEqual(24, colors.Length);
            for (int index = 0; index < colors.Length; index++)
            {
                Assert.AreEqual(new Color32(180, 120, 64, 255), colors[index]);
            }

            TestContext.WriteLine($"Uniform 8x8x8: greedy={greedyQuads} quads ({greedyMesh.vertexCount} verts) vs culled non-greedy={nonGreedyQuads} quads (naive={512 * 6})");
        }

        [Test]
        public void CheckerboardEightCubedModelPreservesAllAlternatingExposedFaces()
        {
            VoxelModelAsset sparseChecker = Track(VoxelModelAsset.Create(8, 8, 8));
            for (int y = 0; y < 8; y++)
            {
                for (int z = 0; z < 8; z++)
                {
                    for (int x = 0; x < 8; x++)
                    {
                        if (((x + y + z) & 1) == 0)
                        {
                            sparseChecker.SetVoxel(x, y, z, 1);
                        }
                    }
                }
            }

            VoxelBuildSettings greedySettings = VoxelBuildSettings.Default;
            greedySettings.IsGreedyMeshingEnabled = true;
            greedySettings.ShouldMarkNoLongerReadable = false;

            VoxelBuildSettings nonGreedySettings = greedySettings;
            nonGreedySettings.IsGreedyMeshingEnabled = false;

            Mesh sparseGreedy = Track(VoxelMeshBuilder.Build(sparseChecker, greedySettings));
            Mesh sparseNonGreedy = Track(VoxelMeshBuilder.Build(sparseChecker, nonGreedySettings));
            Assert.AreEqual(256 * 6, sparseGreedy.vertexCount / 4, "3D air checkerboard has 256 isolated voxels * 6 faces = 1536 quads");
            Assert.AreEqual(sparseNonGreedy.vertexCount, sparseGreedy.vertexCount);
            Assert.AreEqual(IndexFormat.UInt16, sparseGreedy.indexFormat);
            AssertAllTrianglesWindClockwiseAlongNormal(sparseGreedy);

            VoxelModelAsset twoColorChecker = Track(VoxelModelAsset.Create(8, 8, 8));
            twoColorChecker.Palette = new[]
            {
                new Color32(0, 0, 0, 0),
                new Color32(210, 80, 70, 255),
                new Color32(70, 150, 220, 255),
            };
            for (int y = 0; y < 8; y++)
            {
                for (int z = 0; z < 8; z++)
                {
                    for (int x = 0; x < 8; x++)
                    {
                        twoColorChecker.SetVoxel(x, y, z, (byte)(((x + y + z) & 1) == 0 ? 1 : 2));
                    }
                }
            }

            Mesh twoColorGreedy = Track(VoxelMeshBuilder.Build(twoColorChecker, greedySettings));
            Mesh twoColorNonGreedy = Track(VoxelMeshBuilder.Build(twoColorChecker, nonGreedySettings));
            Assert.AreEqual(384, twoColorGreedy.vertexCount / 4, "solid 2-color checkerboard must cull internal faces and never merge different colors");
            Assert.AreEqual(twoColorNonGreedy.vertexCount, twoColorGreedy.vertexCount);
            AssertAllTrianglesWindClockwiseAlongNormal(twoColorGreedy);

            TestContext.WriteLine($"Checkerboard 8x8x8: sparse={sparseGreedy.vertexCount / 4} quads, two-color-solid={twoColorGreedy.vertexCount / 4} quads");
        }

        [Test]
        public void HollowFurnaceEightCubedModelReducesQuadsAndKeepsInteriorCavity()
        {
            VoxelModelAsset furnace = Track(VoxelModelAsset.Create(8, 8, 8));
            furnace.Palette = new[]
            {
                new Color32(0, 0, 0, 0),
                new Color32(128, 134, 145, 255),
                new Color32(235, 132, 48, 255),
                new Color32(62, 66, 74, 255),
            };

            for (int y = 0; y < 8; y++)
            {
                for (int z = 0; z < 8; z++)
                {
                    for (int x = 0; x < 8; x++)
                    {
                        bool isInteriorCavity = x >= 2 && x <= 5 && y >= 1 && y <= 5 && z >= 1 && z <= 5;
                        bool isFrontOpening = x >= 2 && x <= 5 && y >= 1 && y <= 4 && z == 0;
                        if (isInteriorCavity || isFrontOpening)
                        {
                            continue;
                        }
                        if (y == 0 && x >= 2 && x <= 5 && z >= 1 && z <= 5)
                        {
                            furnace.SetVoxel(x, y, z, 2);
                        }
                        else if (y == 7)
                        {
                            furnace.SetVoxel(x, y, z, 3);
                        }
                        else
                        {
                            furnace.SetVoxel(x, y, z, 1);
                        }
                    }
                }
            }

            VoxelBuildSettings nonGreedySettings = VoxelBuildSettings.Default;
            nonGreedySettings.IsGreedyMeshingEnabled = false;
            nonGreedySettings.ShouldMarkNoLongerReadable = false;

            VoxelBuildSettings greedySettings = nonGreedySettings;
            greedySettings.IsGreedyMeshingEnabled = true;

            Mesh nonGreedyMesh = Track(VoxelMeshBuilder.Build(furnace, nonGreedySettings));
            Mesh greedyMesh = Track(VoxelMeshBuilder.Build(furnace, greedySettings));
            int nonGreedyQuads = nonGreedyMesh.vertexCount / 4;
            int greedyQuads = greedyMesh.vertexCount / 4;

            Assert.Greater(greedyQuads, 6, "hollow furnace must emit cavity walls in addition to outer faces");
            Assert.Less(greedyQuads, nonGreedyQuads * 0.25f, "greedy merging must cut hollow furnace exposed quads by > 75%");
            Assert.AreEqual(IndexFormat.UInt16, greedyMesh.indexFormat);
            AssertAllTrianglesWindClockwiseAlongNormal(greedyMesh);

            TestContext.WriteLine($"HollowFurnace 8x8x8: greedy={greedyQuads} quads ({greedyMesh.vertexCount} verts) vs culled non-greedy={nonGreedyQuads} quads (solid voxels={furnace.CountSolidVoxels()})");
        }

        [Test]
        public void EmptyAndSingleVoxelGridsProduceSafeBoundsAndMeshes()
        {
            VoxelBuildSettings settings = VoxelBuildSettings.Default;
            settings.ShouldMarkNoLongerReadable = false;

            VoxelModelAsset empty = Track(VoxelModelAsset.Create(8, 8, 8));
            Mesh emptyMesh = Track(VoxelMeshBuilder.Build(empty, settings));
            Assert.AreEqual(0, emptyMesh.vertexCount);
            Assert.AreEqual(0, emptyMesh.subMeshCount);
            Assert.AreEqual(Vector3.zero, emptyMesh.bounds.center);
            Assert.AreEqual(Vector3.zero, emptyMesh.bounds.size);

            VoxelModelAsset single = Track(VoxelModelAsset.Create(8, 8, 8, 8, new Vector3(0.5f, 0f, 0.5f)));
            single.SetVoxel(0, 0, 0, 1);
            Mesh singleMesh = Track(VoxelMeshBuilder.Build(single, settings));
            Assert.AreEqual(24, singleMesh.vertexCount);
            Assert.AreEqual(IndexFormat.UInt16, singleMesh.indexFormat);
            Assert.AreEqual(0.125f, singleMesh.bounds.size.x, 1e-5f);
            Assert.AreEqual(0.125f, singleMesh.bounds.size.y, 1e-5f);
            Assert.AreEqual(0.125f, singleMesh.bounds.size.z, 1e-5f);
            Assert.AreEqual(new Vector3(-0.4375f, 0.0625f, -0.4375f), singleMesh.bounds.center);
            AssertAllTrianglesWindClockwiseAlongNormal(singleMesh);
        }

        [Test]
        public void VoxelModelAssetClampsDimensionsPaletteAndPreservesVoxelsOnResize()
        {
            VoxelModelAsset clamped = Track(VoxelModelAsset.Create(0, 99, -5, 128));
            Assert.AreEqual(new Vector3Int(1, 64, 1), clamped.Size);
            Assert.AreEqual(64, clamped.PixelsPerUnit);

            VoxelModelAsset lowPpu = Track(VoxelModelAsset.Create(16, 8, 8, 0));
            Assert.AreEqual(1, lowPpu.PixelsPerUnit);
            Assert.AreEqual(new Vector3(16f, 8f, 8f), lowPpu.LocalSize);

            var oversizedPalette = new Color32[300];
            oversizedPalette[0] = new Color32(255, 0, 0, 255);
            oversizedPalette[1] = new Color32(10, 20, 30, 128);
            lowPpu.Palette = oversizedPalette;
            Assert.AreEqual(VoxelModelAsset.MaxPaletteLength, lowPpu.Palette.Length);
            Assert.AreEqual(default(Color32), lowPpu.Palette[0], "palette index 0 must stay reserved for air");
            Assert.AreEqual(new Color32(10, 20, 30, 255), lowPpu.ResolveColor(1));

            VoxelModelAsset resizable = Track(VoxelModelAsset.Create(8, 8, 8));
            Assert.IsTrue(resizable.SetVoxel(2, 3, 4, 5));
            Assert.IsTrue(resizable.SetVoxel(7, 7, 7, 6));
            Assert.IsFalse(resizable.SetVoxel(-1, 0, 0, 1));
            Assert.IsFalse(resizable.SetVoxel(8, 0, 0, 1));
            Assert.AreEqual(0, resizable.GetVoxel(8, 0, 0));

            resizable.Resize(16, 6, 12, shouldPreserveVoxels: true);
            Assert.AreEqual(new Vector3Int(16, 6, 12), resizable.Size);
            Assert.AreEqual(5, resizable.GetVoxel(2, 3, 4));
            Assert.AreEqual(0, resizable.GetVoxel(7, 7, 7));
            Assert.AreEqual(1, resizable.CountSolidVoxels());
        }

        [Test]
        public void WorkspaceSteadyStateRebuildAllocatesZeroManagedBytesAndDisposesIdempotently()
        {
            VoxelModelAsset model = CreateFilledModel(8, 8, 8, 1);
            var voxels = new NativeArray<byte>(model.Voxels, Allocator.Temp);
            var palette = new NativeArray<Color32>(model.Palette, Allocator.Temp);
            try
            {
                var workspace = new VoxelMeshWorkspace(model.Volume);
                try
                {
                    Mesh mesh = Track(new Mesh());
                    VoxelBuildSettings settings = VoxelBuildSettings.Default;
                    settings.ShouldMarkNoLongerReadable = false;

                    // Warm up Burst compilation and Mesh internals before measuring managed allocations.
                    workspace.BuildInto(voxels, 8, 8, 8, palette, mesh, settings);
                    workspace.BuildInto(model, mesh, settings);

                    long beforeNative = GC.GetAllocatedBytesForCurrentThread();
                    for (int iteration = 0; iteration < 10; iteration++)
                    {
                        workspace.BuildInto(voxels, 8, 8, 8, palette, mesh, settings);
                    }
                    long allocatedNative = GC.GetAllocatedBytesForCurrentThread() - beforeNative;
                    Assert.AreEqual(0L, allocatedNative, "steady-state NativeArray VoxelMeshWorkspace rebuild must allocate 0 B");

                    long beforeAsset = GC.GetAllocatedBytesForCurrentThread();
                    for (int iteration = 0; iteration < 10; iteration++)
                    {
                        workspace.BuildInto(model, mesh, settings);
                    }
                    long allocatedAsset = GC.GetAllocatedBytesForCurrentThread() - beforeAsset;
                    Assert.AreEqual(0L, allocatedAsset, "steady-state VoxelModelAsset VoxelMeshWorkspace rebuild must allocate 0 B");

                    Assert.Throws<ArgumentOutOfRangeException>(() =>
                        workspace.BuildInto(voxels, 0, 8, 8, palette, mesh, settings));
                    Assert.Throws<ArgumentOutOfRangeException>(() =>
                        workspace.BuildInto(voxels, 65, 8, 8, palette, mesh, settings));
                }
                finally
                {
                    workspace.Dispose();
                    workspace.Dispose();
                }

                Assert.IsTrue(workspace.IsDisposed);
                Mesh disposedTarget = Track(new Mesh());
                Assert.Throws<ObjectDisposedException>(() => workspace.BuildInto(model, disposedTarget));
            }
            finally
            {
                voxels.Dispose();
                palette.Dispose();
            }
        }

        [Test]
        public void VoxelMeshBakerWritesReadableAssetAndPreservesGuidOnRebake()
        {
            VoxelModelAsset model = CreateFilledModel(8, 8, 8, 1);
            model.name = "TestBakedCrate";
            string tempAssetPath = "Assets/TempBakedVoxelPropTestMesh.asset";
            try
            {
                Mesh firstBake = VoxelMeshBaker.BakeAsset(model, VoxelBuildSettings.Default, tempAssetPath);
                Assert.IsNotNull(firstBake);
                Mesh loaded = AssetDatabase.LoadAssetAtPath<Mesh>(tempAssetPath);
                Assert.IsNotNull(loaded);
                Assert.IsTrue(loaded.isReadable, "baked prop Mesh asset must stay readable for outline prebaking");
                Assert.AreEqual(24, loaded.vertexCount);
                string guidBefore = AssetDatabase.AssetPathToGUID(tempAssetPath);
                Assert.IsFalse(string.IsNullOrEmpty(guidBefore));

                // Carve one corner voxel so vertex count grows, then rebake in place.
                model.SetVoxel(0, 7, 0, 0);
                VoxelMeshBaker.BakeAsset(model, VoxelBuildSettings.Default, tempAssetPath);
                Mesh reloaded = AssetDatabase.LoadAssetAtPath<Mesh>(tempAssetPath);
                Assert.AreEqual(guidBefore, AssetDatabase.AssetPathToGUID(tempAssetPath), "in-place rebake must preserve Mesh GUID");
                Assert.IsTrue(reloaded.isReadable);
                Assert.Greater(reloaded.vertexCount, 24);
            }
            finally
            {
                AssetDatabase.DeleteAsset(tempAssetPath);
                if (File.Exists(tempAssetPath))
                {
                    File.Delete(tempAssetPath);
                }
            }
        }

        [Test]
        public void VoxelSliceStripCodecRoundTripsLosslesslyAcrossTextureBytesAndFile()
        {
            VoxelModelAsset source = Track(VoxelModelAsset.Create(12, 6, 9, 8));
            source.name = "AsymmetricWorkbench";
            source.Palette = new[]
            {
                new Color32(0, 0, 0, 0),
                new Color32(168, 119, 76, 255),
                new Color32(84, 90, 100, 255),
                new Color32(235, 168, 68, 255),
                new Color32(94, 166, 92, 255),
                new Color32(201, 74, 62, 255),
            };

            for (int y = 0; y < source.SizeY; y++)
            {
                for (int z = 0; z < source.SizeZ; z++)
                {
                    for (int x = 0; x < source.SizeX; x++)
                    {
                        if (y == 0 || (x == 0 && z == 0) || (x == 11 && z == 8) || (y == 5 && x >= 2 && x <= 9 && z >= 1 && z <= 7))
                        {
                            byte paletteIndex = (byte)(1 + (x * 3 + y * 5 + z * 7) % 5);
                            source.SetVoxel(x, y, z, paletteIndex);
                        }
                    }
                }
            }

            Texture2D stripTexture = Track(VoxelSliceStripCodec.ExportToTexture(source));
            Assert.AreEqual(source.SizeX * source.SizeY, stripTexture.width);
            Assert.AreEqual(source.SizeZ, stripTexture.height);

            VoxelModelAsset fromTexture = Track(VoxelModelAsset.Create(4, 4, 4));
            Assert.IsTrue(
                VoxelSliceStripCodec.TryImportFromTexture(stripTexture, source.Size, fromTexture, out string textureError),
                textureError);
            Assert.IsNull(textureError);
            AssertVoxelColorsMatch(source, fromTexture);

            byte[] pngBytes = VoxelSliceStripCodec.ExportToPngBytes(source);
            VoxelModelAsset fromBytes = Track(VoxelModelAsset.Create(4, 4, 4));
            Assert.IsTrue(
                VoxelSliceStripCodec.TryImportFromPngBytes(pngBytes, source.Size, fromBytes, out string bytesError),
                bytesError);
            AssertVoxelColorsMatch(source, fromBytes);

            string tempPngPath = Path.Combine(Path.GetTempPath(), $"blockymesher-slice-roundtrip-{Guid.NewGuid():N}.png");
            try
            {
                VoxelSliceStripCodec.ExportToPngFile(source, tempPngPath);
                Assert.IsTrue(File.Exists(tempPngPath));

                VoxelModelAsset fromFile = Track(VoxelModelAsset.Create(4, 4, 4));
                Assert.IsTrue(
                    VoxelSliceStripCodec.TryImportFromPngFile(tempPngPath, source.Size, fromFile, out string fileError),
                    fileError);
                AssertVoxelColorsMatch(source, fromFile);
            }
            finally
            {
                if (File.Exists(tempPngPath))
                {
                    File.Delete(tempPngPath);
                }
            }
        }

        [Test]
        public void VoxelSliceStripCodecRejectsOver255ColorsAndWrongDimensionsWithoutMutatingTarget()
        {
            VoxelModelAsset target = Track(VoxelModelAsset.Create(4, 4, 4));
            target.SetVoxel(1, 1, 1, 3);
            Color32 sentinelColor = target.ResolveColor(3);

            var tooManyColors = new Color32[16 * 16];
            for (int index = 0; index < tooManyColors.Length; index++)
            {
                tooManyColors[index] = new Color32((byte)index, (byte)(index * 3), (byte)(255 - index), 255);
            }

            bool importedOverflow = VoxelSliceStripCodec.TryImportFromPixels(
                tooManyColors,
                16,
                16,
                new Vector3Int(4, 4, 16),
                target,
                out string overflowError);

            Assert.IsFalse(importedOverflow);
            StringAssert.Contains("256", overflowError);
            StringAssert.Contains("255", overflowError);
            Assert.AreEqual(new Vector3Int(4, 4, 4), target.Size, "rejected import must not resize destination model");
            Assert.AreEqual(3, target.GetVoxel(1, 1, 1), "rejected import must preserve destination voxels");
            Assert.AreEqual(sentinelColor, target.ResolveColor(3));

            bool importedWrongDimensions = VoxelSliceStripCodec.TryImportFromPixels(
                tooManyColors,
                15,
                16,
                new Vector3Int(4, 4, 16),
                target,
                out string dimensionError);

            Assert.IsFalse(importedWrongDimensions);
            StringAssert.Contains("16x16", dimensionError);
            Assert.AreEqual(new Vector3Int(4, 4, 4), target.Size);
            Assert.AreEqual(3, target.GetVoxel(1, 1, 1));
        }

        private VoxelModelAsset CreateFilledModel(int sizeX, int sizeY, int sizeZ, byte paletteIndex)
        {
            VoxelModelAsset model = Track(VoxelModelAsset.Create(sizeX, sizeY, sizeZ));
            for (int y = 0; y < sizeY; y++)
            {
                for (int z = 0; z < sizeZ; z++)
                {
                    for (int x = 0; x < sizeX; x++)
                    {
                        model.SetVoxel(x, y, z, paletteIndex);
                    }
                }
            }
            return model;
        }

        private static void AssertVoxelColorsMatch(VoxelModelAsset expected, VoxelModelAsset actual)
        {
            Assert.AreEqual(expected.Size, actual.Size);
            for (int y = 0; y < expected.SizeY; y++)
            {
                for (int z = 0; z < expected.SizeZ; z++)
                {
                    for (int x = 0; x < expected.SizeX; x++)
                    {
                        byte expectedIndex = expected.GetVoxel(x, y, z);
                        byte actualIndex = actual.GetVoxel(x, y, z);
                        Assert.AreEqual(
                            expected.ResolveColor(expectedIndex),
                            actual.ResolveColor(actualIndex),
                            $"voxel mismatch at ({x}, {y}, {z})");
                    }
                }
            }
        }

        private static void AssertAllTrianglesWindClockwiseAlongNormal(Mesh mesh)
        {
            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            int[] triangles = mesh.triangles;
            Assert.Greater(triangles.Length, 0);
            for (int index = 0; index < triangles.Length; index += 3)
            {
                float3 a = vertices[triangles[index + 0]];
                float3 b = vertices[triangles[index + 1]];
                float3 c = vertices[triangles[index + 2]];
                float3 faceNormal = math.cross(b - a, c - a);
                float3 expectedNormal = normals[triangles[index + 0]];
                Assert.Greater(math.dot(faceNormal, expectedNormal), 0f, $"triangle {index / 3} winds opposite to vertex normal {expectedNormal}");
            }
        }

        private T Track<T>(T asset) where T : Object
        {
            _created.Add(asset);
            return asset;
        }
    }
}

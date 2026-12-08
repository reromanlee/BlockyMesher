using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Editor;
using reromanlee.BlockyMesher.Items;
using Unity.Collections;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace reromanlee.BlockyMesher.Tests
{
    public class ItemTests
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
            BlockyItem.ClearSharedMaterials();
        }

        [TestCase(16)]
        [TestCase(32)]
        [TestCase(64)]
        public void SquareTexturesExtrudeToExactOneByOneAndOnePixelDepth(int resolution)
        {
            Color32[] pixels = FillSolid(resolution, resolution, new Color32(200, 120, 60, 255));
            ItemBuildSettings settings = ItemBuildSettings.Default;
            settings.ShouldMarkNoLongerReadable = false;

            Mesh mesh = Track(ItemMeshBuilder.Build(pixels, resolution, resolution, settings));
            Assert.AreEqual(1f, mesh.bounds.size.x, 1e-4f);
            Assert.AreEqual(1f, mesh.bounds.size.y, 1e-4f);
            Assert.AreEqual(1f / resolution, mesh.bounds.size.z, 1e-5f);
            Assert.AreEqual(Vector3.zero, mesh.bounds.center);
            Assert.AreEqual(24, mesh.vertexCount, "solid square must greedy-merge to 6 quads (24 vertices)");
            Assert.AreEqual(IndexFormat.UInt16, mesh.indexFormat);
        }

        [Test]
        public void NonSquareTextureSupportsAspectPreservedAndStretchedModes()
        {
            Color32[] pixels = FillSolid(32, 16, new Color32(255, 255, 255, 255));
            ItemBuildSettings settings = ItemBuildSettings.Default;
            settings.ShouldMarkNoLongerReadable = false;
            settings.PreserveAspectRatio = true;

            Mesh preserved = Track(ItemMeshBuilder.Build(pixels, 32, 16, settings));
            Assert.AreEqual(1f, preserved.bounds.size.x, 1e-4f);
            Assert.AreEqual(0.5f, preserved.bounds.size.y, 1e-4f);
            Assert.AreEqual(1f / 32f, preserved.bounds.size.z, 1e-5f);

            settings.PreserveAspectRatio = false;
            Mesh stretched = Track(ItemMeshBuilder.Build(pixels, 32, 16, settings));
            Assert.AreEqual(1f, stretched.bounds.size.x, 1e-4f);
            Assert.AreEqual(1f, stretched.bounds.size.y, 1e-4f);
            Assert.AreEqual(1f / 32f, stretched.bounds.size.z, 1e-5f);
        }

        [Test]
        public void EmptyAndSinglePixelTexturesProduceValidMeshes()
        {
            ItemBuildSettings settings = ItemBuildSettings.Default;
            settings.ShouldMarkNoLongerReadable = false;

            Color32[] empty = new Color32[16 * 16];
            Mesh emptyMesh = Track(ItemMeshBuilder.Build(empty, 16, 16, settings));
            Assert.AreEqual(0, emptyMesh.vertexCount);
            Assert.AreEqual(0, emptyMesh.subMeshCount);

            Color32[] singlePixel = new Color32[16 * 16];
            singlePixel[5 * 16 + 7] = new Color32(255, 0, 0, 255);
            Mesh pixelMesh = Track(ItemMeshBuilder.Build(singlePixel, 16, 16, settings));
            Assert.AreEqual(24, pixelMesh.vertexCount);
            Assert.AreEqual(1f / 16f, pixelMesh.bounds.size.x, 1e-5f);
            Assert.AreEqual(1f / 16f, pixelMesh.bounds.size.y, 1e-5f);
            Assert.AreEqual(1f / 16f, pixelMesh.bounds.size.z, 1e-5f);
        }

        [Test]
        public void HollowRingExtrudesInnerAndOuterSideWallsWithOutwardClockwiseWinding()
        {
            const int size = 16;
            Color32[] pixels = new Color32[size * size];
            for (int y = 2; y < 14; y++)
            {
                for (int x = 2; x < 14; x++)
                {
                    bool isHole = x >= 6 && x < 10 && y >= 6 && y < 10;
                    if (!isHole)
                    {
                        pixels[y * size + x] = new Color32(180, 210, 255, 255);
                    }
                }
            }

            ItemBuildSettings settings = ItemBuildSettings.Default;
            settings.ShouldMarkNoLongerReadable = false;
            Mesh mesh = Track(ItemMeshBuilder.Build(pixels, size, size, settings));

            // 4 greedy front rectangles + 4 greedy back + 4 outer walls + 4 inner hole walls = 16 quads (64 verts).
            Assert.AreEqual(16 * 4, mesh.vertexCount);
            AssertAllTrianglesWindClockwiseAlongNormal(mesh);
        }

        [Test]
        public void GreedySwordExtrusionReducesQuadsByOverSixtyPercent()
        {
            const int size = 32;
            Color32[] pixels = new Color32[size * size];
            int solidCount = 0;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool isBlade = x >= 13 && x <= 18 && y >= 10 && y <= 30;
                    bool isGuard = x >= 7 && x <= 24 && y >= 8 && y <= 10;
                    bool isHandle = x >= 15 && x <= 16 && y >= 2 && y < 8;
                    if (isBlade || isGuard || isHandle)
                    {
                        pixels[y * size + x] = new Color32((byte)(x * 7), (byte)(y * 7), 220, 255);
                        solidCount++;
                    }
                }
            }

            ItemBuildSettings settings = ItemBuildSettings.Default;
            settings.ShouldMarkNoLongerReadable = false;
            Mesh mesh = Track(ItemMeshBuilder.Build(pixels, size, size, settings));

            int greedyQuads = mesh.vertexCount / 4;
            int naiveFrontBackQuads = solidCount * 2;
            Assert.Less(greedyQuads, naiveFrontBackQuads * 0.4f, "greedy merging must cut quad count by > 60% vs naive per-pixel extrusion");
            AssertAllTrianglesWindClockwiseAlongNormal(mesh);
        }

        [Test]
        public void SpriteExtrusionMapsUvsStrictlyInsideAtlasSubRect()
        {
            Texture2D atlas = Track(new Texture2D(32, 32, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
            });
            Color32[] pixels = new Color32[32 * 32];
            for (int y = 0; y < 16; y++)
            {
                for (int x = 16; x < 32; x++)
                {
                    if (x >= 18 && x < 30 && y >= 2 && y < 14)
                    {
                        pixels[y * 32 + x] = new Color32(50, 220, 90, 255);
                    }
                }
            }
            atlas.SetPixels32(pixels);
            atlas.Apply(false, false);

            Sprite sprite = Track(Sprite.Create(atlas, new Rect(16f, 0f, 16f, 16f), new Vector2(0.5f, 0.5f), 16f));
            ItemBuildSettings settings = ItemBuildSettings.Default;
            settings.ShouldMarkNoLongerReadable = false;
            Mesh mesh = Track(ItemMeshBuilder.Build(sprite, settings));

            Vector2[] uvs = mesh.uv;
            Assert.AreEqual(24, uvs.Length);
            for (int index = 0; index < uvs.Length; index++)
            {
                Assert.That(uvs[index].x, Is.InRange(0.5f - 1e-5f, 1f + 1e-5f), "sprite U must stay inside right half of atlas");
                Assert.That(uvs[index].y, Is.InRange(0f - 1e-5f, 0.5f + 1e-5f), "sprite V must stay inside bottom half of atlas");
            }
        }

        [Test]
        public void NonReadableTextureThrowsClearArgumentException()
        {
            Texture2D nonReadable = Track(new Texture2D(16, 16, TextureFormat.RGBA32, false));
            nonReadable.Apply(false, makeNoLongerReadable: true);

            Assert.Throws<ArgumentException>(() => ItemMeshBuilder.Build(nonReadable));
        }

        [Test]
        public void WorkspaceSteadyStateRebuildAllocatesZeroManagedBytes()
        {
            var pixels = new NativeArray<Color32>(16 * 16, Allocator.Temp);
            try
            {
                using (var workspace = new ItemMeshWorkspace(16 * 16))
                {
                    for (int index = 0; index < pixels.Length; index++)
                    {
                        pixels[index] = new Color32(255, 255, 255, 255);
                    }

                    Mesh mesh = Track(new Mesh());
                    ItemBuildSettings settings = ItemBuildSettings.Default;
                    settings.ShouldMarkNoLongerReadable = false;
                    var region = new RectInt(0, 0, 16, 16);

                    // Warm up Burst compilation and Mesh internals.
                    workspace.BuildInto(pixels, 16, 16, region, mesh, settings);

                    long before = GC.GetAllocatedBytesForCurrentThread();
                    for (int iteration = 0; iteration < 10; iteration++)
                    {
                        workspace.BuildInto(pixels, 16, 16, region, mesh, settings);
                    }
                    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                    Assert.AreEqual(0L, allocated, "steady-state ItemMeshWorkspace rebuild must allocate 0 B on the managed heap");
                }
            }
            finally
            {
                pixels.Dispose();
            }
        }

        [Test]
        public void ItemMeshBakerWritesReadablePersistentMeshAsset()
        {
            Texture2D texture = Track(new Texture2D(16, 16, TextureFormat.RGBA32, false));
            texture.name = "TestBakedSword";
            texture.SetPixels32(FillSolid(16, 16, new Color32(255, 200, 50, 255)));
            texture.Apply(false, false);

            string tempAssetPath = "Assets/TempBakedItemTestMesh.asset";
            try
            {
                ItemMeshBaker.BakeAsset(texture, ItemBuildSettings.Default, tempAssetPath);
                Mesh loaded = AssetDatabase.LoadAssetAtPath<Mesh>(tempAssetPath);
                Assert.IsNotNull(loaded);
                Assert.IsTrue(loaded.isReadable);
                Assert.AreEqual(24, loaded.vertexCount);
                Assert.AreEqual(1f / 16f, loaded.bounds.size.z, 1e-5f);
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

        private static Color32[] FillSolid(int width, int height, Color32 color)
        {
            var pixels = new Color32[width * height];
            for (int index = 0; index < pixels.Length; index++)
            {
                pixels[index] = color;
            }
            return pixels;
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
                Assert.Greater(math.dot(faceNormal, expectedNormal), 0f, $"triangle {index / 3} winds opposite to its vertex normal {expectedNormal}");
            }
        }

        private T Track<T>(T asset) where T : Object
        {
            _created.Add(asset);
            return asset;
        }
    }
}

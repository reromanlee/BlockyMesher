using System;
using NUnit.Framework;
using reromanlee.BlockyMesher.Clouds;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using Unity.Collections;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace reromanlee.BlockyMesher.Tests
{
    public class CloudTests
    {
        private const string BundledCloudPatternPath = "Packages/com.reromanlee.blockymesher/Runtime/Clouds/Textures/CloudPattern.png";

        [Test]
        public void PatternMaskWrapsSeamlesslyAcrossNegativeAndLargeCoordinates()
        {
            byte[] bits = new byte[16];
            bits[0] = 1;           // (0, 0)
            bits[2 * 4 + 3] = 1;   // (3, 2)

            using (CloudPatternMask mask = CloudPatternMask.FromMask(bits, 4, 4))
            {
                Assert.That(mask.IsSolid(0, 0), Is.True);
                Assert.That(mask.IsSolid(-4, -8), Is.True);
                Assert.That(mask.IsSolid(40000, -80000), Is.True);
                Assert.That(mask.IsSolid(3, 2), Is.True);
                Assert.That(mask.IsSolid(-1, -2), Is.True);
                Assert.That(mask.IsSolid(-5, 6), Is.True);
                Assert.That(mask.IsSolid(1, 0), Is.False);
                Assert.That(mask.IsSolid(-3, -4), Is.False);
            }
        }

        [Test]
        public void PatternMaskSupportsBothAlphaAndOpaqueLuminanceTextures()
        {
            var alphaPixels = new Color32[4];
            alphaPixels[0] = new Color32(255, 255, 255, 255);
            alphaPixels[1] = new Color32(255, 255, 255, 0);
            alphaPixels[2] = new Color32(0, 0, 0, 200);
            alphaPixels[3] = new Color32(0, 0, 0, 10);

            using (CloudPatternMask alphaMask = CloudPatternMask.FromPixels(alphaPixels, 2, 2, 128))
            {
                Assert.That(alphaMask.IsSolid(0, 0), Is.True);
                Assert.That(alphaMask.IsSolid(1, 0), Is.False);
                Assert.That(alphaMask.IsSolid(0, 1), Is.True);
                Assert.That(alphaMask.IsSolid(1, 1), Is.False);
            }

            var opaquePixels = new Color32[4];
            opaquePixels[0] = new Color32(255, 255, 255, 255);
            opaquePixels[1] = new Color32(0, 0, 0, 255);
            opaquePixels[2] = new Color32(40, 40, 40, 255);
            opaquePixels[3] = new Color32(220, 220, 220, 255);

            using (CloudPatternMask lumaMask = CloudPatternMask.FromPixels(opaquePixels, 2, 2, 128))
            {
                Assert.That(lumaMask.IsSolid(0, 0), Is.True);
                Assert.That(lumaMask.IsSolid(1, 0), Is.False);
                Assert.That(lumaMask.IsSolid(0, 1), Is.False);
                Assert.That(lumaMask.IsSolid(1, 1), Is.True);
            }
        }

        [Test]
        public void BundledCloudPatternIsReadablePointTileableAndPopulated()
        {
            Texture2D pattern = AssetDatabase.LoadAssetAtPath<Texture2D>(BundledCloudPatternPath);
            Assert.That(pattern, Is.Not.Null);
            Assert.That(pattern.width, Is.EqualTo(256));
            Assert.That(pattern.height, Is.EqualTo(256));
            Assert.That(pattern.isReadable, Is.True);
            Assert.That(pattern.filterMode, Is.EqualTo(FilterMode.Point));
            Assert.That(pattern.wrapMode, Is.EqualTo(TextureWrapMode.Repeat));

            using (CloudPatternMask mask = CloudPatternMask.FromTexture(pattern))
            {
                int solidCount = 0;
                for (int z = 0; z < 256; z++)
                {
                    for (int x = 0; x < 256; x++)
                    {
                        if (mask.IsSolid(x, z))
                        {
                            solidCount++;
                        }
                    }
                }
                Assert.That(solidCount, Is.InRange(10000, 40000));
            }
        }

        [Test]
        public void VolumetricSingleCellHasSixOutwardClockwiseFacesAndExactBounds()
        {
            byte[] bits = new byte[64];
            bits[0] = 1; // Only (0, 0) in 8x8 pattern

            var mesh = new Mesh();
            try
            {
                using (CloudPatternMask mask = CloudPatternMask.FromMask(bits, 8, 8))
                using (var workspace = new CloudMeshWorkspace(3))
                {
                    var settings = new CloudSettings
                    {
                        RenderMode = CloudRenderMode.Volumetric,
                        CellSizeMeters = 12f,
                        ThicknessMeters = 4f,
                        ViewRadiusCells = 3,
                        AlphaThreshold = 128,
                    };

                    Bounds bounds = workspace.BuildInto(mask, 0, 0, mesh, settings);
                    Assert.That(mesh.vertexCount, Is.EqualTo(24));
                    Assert.That(mesh.GetIndexCount(0), Is.EqualTo(36u));
                    Assert.That(bounds.size.x, Is.EqualTo(12f).Within(0.001f));
                    Assert.That(bounds.size.y, Is.EqualTo(4f).Within(0.001f));
                    Assert.That(bounds.size.z, Is.EqualTo(12f).Within(0.001f));

                    VerifyOutwardClockwiseWinding(mesh);
                }
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void GreedyMergingAndFlatModeSignificantlyReduceGeometry()
        {
            byte[] solidPattern = new byte[16 * 16];
            for (int index = 0; index < solidPattern.Length; index++)
            {
                solidPattern[index] = 1;
            }

            var volumetricMesh = new Mesh();
            var flatMesh = new Mesh();
            try
            {
                using (CloudPatternMask mask = CloudPatternMask.FromMask(solidPattern, 16, 16))
                using (var workspace = new CloudMeshWorkspace(8))
                {
                    var volumetricSettings = new CloudSettings
                    {
                        RenderMode = CloudRenderMode.Volumetric,
                        CellSizeMeters = 10f,
                        ThicknessMeters = 4f,
                        ViewRadiusCells = 8,
                        AlphaThreshold = 128,
                    };
                    workspace.BuildInto(mask, 0, 0, volumetricMesh, volumetricSettings);

                    CloudSettings flatSettings = volumetricSettings;
                    flatSettings.RenderMode = CloudRenderMode.Flat;
                    workspace.BuildInto(mask, 0, 0, flatMesh, flatSettings);

                    // Circular radius 8 holds ~197 cells; naive cubes would emit 197 * 24 = 4,728 vertices.
                    Assert.That(volumetricMesh.vertexCount, Is.LessThan(800));
                    Assert.That(flatMesh.vertexCount, Is.LessThan(volumetricMesh.vertexCount / 2));
                    Assert.That(flatMesh.bounds.size.y, Is.EqualTo(0f).Within(0.0001f));
                    VerifyOutwardClockwiseWinding(volumetricMesh);
                    VerifyOutwardClockwiseWinding(flatMesh);
                }
            }
            finally
            {
                Object.DestroyImmediate(volumetricMesh);
                Object.DestroyImmediate(flatMesh);
            }
        }

        [Test]
        public void CircularRadiusCullsOuterCornerCells()
        {
            byte[] solidPattern = new byte[64];
            for (int index = 0; index < solidPattern.Length; index++)
            {
                solidPattern[index] = 1;
            }

            var mesh = new Mesh();
            try
            {
                using (CloudPatternMask mask = CloudPatternMask.FromMask(solidPattern, 8, 8))
                using (var workspace = new CloudMeshWorkspace(4))
                {
                    var settings = new CloudSettings
                    {
                        RenderMode = CloudRenderMode.Flat,
                        CellSizeMeters = 10f,
                        ThicknessMeters = 4f,
                        ViewRadiusCells = 4,
                        AlphaThreshold = 128,
                    };
                    workspace.BuildInto(mask, 0, 0, mesh, settings);

                    Vector3[] vertices = mesh.vertices;
                    float cornerDistSq = (4f * 10f) * (4f * 10f) * 2f;
                    for (int index = 0; index < vertices.Length; index++)
                    {
                        float x = vertices[index].x;
                        float z = vertices[index].z;
                        // Corner cell (4,4) spans [40..50, 40..50] -> vertex (50, 50) must never appear.
                        Assert.That(x * x + z * z, Is.LessThan(cornerDistSq));
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void CloudLayerRebuildsOnlyOnCellCrossingsAndAllocatesZeroBytesInSteadyState()
        {
            byte[] patternBits = new byte[32 * 32];
            for (int z = 0; z < 32; z++)
            {
                for (int x = 0; x < 32; x++)
                {
                    patternBits[z * 32 + x] = ((x / 3 + z / 3) & 1) == 0 ? (byte)1 : (byte)0;
                }
            }

            var focus = new GameObject("Focus");
            var cloudObject = new GameObject("Clouds");
            using (CloudPatternMask mask = CloudPatternMask.FromMask(patternBits, 32, 32))
            {
                try
                {
                    CloudLayer layer = cloudObject.AddComponent<CloudLayer>();
                    layer.FocusTarget = focus.transform;
                    layer.CellSizeMeters = 10f;
                    layer.ThicknessMeters = 4f;
                    layer.ViewRadiusCells = 8;
                    layer.AltitudeMeters = 110f;
                    layer.DriftSpeedMetersPerSecond = new Vector2(2f, 0f);
                    layer.SetPatternMask(mask, takeOwnership: false);

                    Assert.That(layer.RebuildCount, Is.EqualTo(1));
                    Assert.That(layer.ActiveMesh, Is.Not.Null);
                    Assert.That(layer.ActiveMesh.vertexCount, Is.GreaterThan(0));

                    // Warmup sub-cell drift step
                    layer.Step(0.1f);
                    int rebuildsBeforeSubCell = layer.RebuildCount;
                    float startX = cloudObject.transform.position.x;

                    // 10 sub-cell frames (total drift 2.0m < 10.0m cell size): zero rebuilds and smooth motion
                    for (int stepIndex = 0; stepIndex < 10; stepIndex++)
                    {
                        layer.Step(0.1f);
                    }
                    Assert.That(layer.RebuildCount, Is.EqualTo(rebuildsBeforeSubCell));
                    Assert.That(cloudObject.transform.position.x - startX, Is.EqualTo(2f).Within(0.001f));

                    // Steady-state sub-cell frame must allocate 0 managed bytes
                    long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                    layer.Step(0.1f);
                    long allocatedAfter = GC.GetAllocatedBytesForCurrentThread();
                    Assert.That(allocatedAfter - allocatedBefore, Is.EqualTo(0L));

                    // Cross one cell boundary (+10m total drift): exactly 1 rebuild
                    layer.Step(4.5f);
                    Assert.That(layer.RebuildCount, Is.EqualTo(rebuildsBeforeSubCell + 1));

                    // Verify wrap safety after very large time step (1000 hours)
                    layer.Step(3600000f);
                    float spanX = 32f * 10f;
                    Assert.That(layer.DriftOffsetMeters.x, Is.GreaterThanOrEqualTo(0f).And.LessThan(spanX));
                    Assert.That(float.IsNaN(cloudObject.transform.position.x), Is.False);
                }
                finally
                {
                    Object.DestroyImmediate(cloudObject);
                    Object.DestroyImmediate(focus);
                }
            }
        }

        [Test]
        public void CloudLayerDisablesAndReenablesIdempotently()
        {
            byte[] bits = new byte[16];
            bits[0] = 1;
            var cloudObject = new GameObject("CloudLifecycle");
            using (CloudPatternMask mask = CloudPatternMask.FromMask(bits, 4, 4))
            {
                try
                {
                    CloudLayer layer = cloudObject.AddComponent<CloudLayer>();
                    layer.ViewRadiusCells = 3;
                    layer.SetPatternMask(mask, takeOwnership: false);
                    Assert.That(layer.ActiveMesh, Is.Not.Null);

                    cloudObject.SetActive(false);
                    Assert.That(layer.ActiveMesh, Is.Null);
                    MeshFilter filter = cloudObject.GetComponent<MeshFilter>();
                    Assert.That(filter.sharedMesh, Is.Null);
                    MeshRenderer renderer = cloudObject.GetComponent<MeshRenderer>();
                    if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable)
                    {
                        Assert.That(renderer.sharedMaterial, Is.Null);
                    }

                    cloudObject.SetActive(true);
                    layer.SetPatternMask(mask, takeOwnership: false);
                    Assert.That(layer.ActiveMesh, Is.Not.Null);
                    Assert.That(layer.ActiveMesh.vertexCount, Is.GreaterThan(0));
                }
                finally
                {
                    Object.DestroyImmediate(cloudObject);
                }
            }
        }

        private static void VerifyOutwardClockwiseWinding(Mesh mesh)
        {
            Vector3[] vertices = mesh.vertices;
            Color32[] colors = mesh.colors32;
            int[] triangles = mesh.triangles;

            Assert.That(colors.Length, Is.EqualTo(vertices.Length));
            Assert.That(triangles.Length % 3, Is.EqualTo(0));

            for (int index = 0; index < triangles.Length; index += 3)
            {
                int i0 = triangles[index];
                int i1 = triangles[index + 1];
                int i2 = triangles[index + 2];

                Vector3 cross = Vector3.Cross(vertices[i1] - vertices[i0], vertices[i2] - vertices[i0]);
                Assert.That(cross.sqrMagnitude, Is.GreaterThan(1e-6f));

                Vector3 expectedNormal = ExpectedNormalForFace(colors[i0].g);
                Assert.That(Vector3.Dot(cross.normalized, expectedNormal), Is.GreaterThan(0.99f),
                    $"Triangle {index / 3} with face index {colors[i0].g} had inverted winding.");
            }
        }

        private static Vector3 ExpectedNormalForFace(byte faceIndex)
        {
            switch (faceIndex)
            {
                case CloudVertex.TopFaceIndex: return Vector3.up;
                case CloudVertex.BottomFaceIndex: return Vector3.down;
                case CloudVertex.EastFaceIndex: return Vector3.right;
                case CloudVertex.WestFaceIndex: return Vector3.left;
                case CloudVertex.NorthFaceIndex: return Vector3.forward;
                case CloudVertex.SouthFaceIndex: return Vector3.back;
                default: throw new ArgumentOutOfRangeException(nameof(faceIndex));
            }
        }
    }
}

using System;
using System.Collections;
using NUnit.Framework;
using reromanlee.BlockyMesher.Clouds;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace reromanlee.BlockyMesher.Tests
{
    public class CloudPlayModeTests
    {
        [UnityTest]
        public IEnumerator CloudLayerDriftsSmoothlyAcrossFramesWithZeroSteadyStateAllocation()
        {
            byte[] patternBits = new byte[32 * 32];
            for (int z = 0; z < 32; z++)
            {
                for (int x = 0; x < 32; x++)
                {
                    patternBits[z * 32 + x] = ((x / 4 + z / 4) & 1) == 0 ? (byte)1 : (byte)0;
                }
            }

            var focus = new GameObject("CloudFocus");
            var cloudObject = new GameObject("PlayModeClouds");
            using (CloudPatternMask mask = CloudPatternMask.FromMask(patternBits, 32, 32))
            {
                try
                {
                    CloudLayer layer = cloudObject.AddComponent<CloudLayer>();
                    layer.FocusTarget = focus.transform;
                    layer.RenderMode = CloudRenderMode.Volumetric;
                    layer.CellSizeMeters = 12f;
                    layer.ThicknessMeters = 4f;
                    layer.ViewRadiusCells = 10;
                    layer.DriftSpeedMetersPerSecond = new Vector2(3f, 0.5f);
                    layer.SetPatternMask(mask, takeOwnership: false);

                    yield return null;
                    Vector3 positionAfterFrame1 = cloudObject.transform.position;
                    int rebuildsAfterFrame1 = layer.RebuildCount;

                    yield return null;
                    Vector3 positionAfterFrame2 = cloudObject.transform.position;

                    Assert.That(layer.ActiveMesh, Is.Not.Null);
                    Assert.That(layer.ActiveMesh.vertexCount, Is.GreaterThan(0));
                    Assert.That(positionAfterFrame2.x, Is.GreaterThan(positionAfterFrame1.x));
                    Assert.That(layer.RebuildCount, Is.GreaterThanOrEqualTo(rebuildsAfterFrame1));

                    MeshRenderer renderer = cloudObject.GetComponent<MeshRenderer>();
                    if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
                    {
                        Assert.That(renderer.sharedMaterial, Is.Not.Null);
                        Assert.That(renderer.sharedMaterial.shader.name, Is.EqualTo(CloudMeshWorkspace.ShaderName));
                    }

                    long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                    layer.Step(0.016f);
                    long allocatedAfter = GC.GetAllocatedBytesForCurrentThread();
                    Assert.That(allocatedAfter - allocatedBefore, Is.EqualTo(0L));
                }
                finally
                {
                    Object.Destroy(cloudObject);
                    Object.Destroy(focus);
                }
            }
        }
    }
}

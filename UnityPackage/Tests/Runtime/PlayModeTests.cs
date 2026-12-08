using System.Collections;
using System.Linq;
using NUnit.Framework;
using reromanlee.BlockyMesher.Blocks;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using UnityEngine;
using UnityEngine.TestTools;

namespace reromanlee.BlockyMesher.Tests
{
    /// <summary>Play Mode tests verifying GPU mesh readability lifecycle, reload survival, and urgent edit scheduling.</summary>
    public class PlayModeTests
    {
        [UnityTest]
        public IEnumerator SectionsRebuildAfterDroppingTheirCpuCopy()
        {
            BlockDefinition stone = ScriptableObject.CreateInstance<BlockDefinition>();
            stone.id = 1;
            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.blocks = new[] { stone };
            Landscape landscape = new GameObject("Landscape").AddComponent<Landscape>();
            landscape.Registry = registry;
            try
            {
                landscape.SetBlock(new Vector3Int(1, 1, 1), stone);
                landscape.CompleteRebuilds();
                yield return null;

                landscape.SetBlock(new Vector3Int(5, 5, 5), stone);
                landscape.CompleteRebuilds();
                yield return null;

                if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
                {
                    Mesh mesh = landscape.GetComponentInChildren<MeshFilter>().sharedMesh;
                    Assert.AreEqual(2 * 24, mesh.vertexCount);
                    Assert.IsFalse(mesh.isReadable);
                }
            }
            finally
            {
                Object.Destroy(landscape.gameObject);
                Object.Destroy(registry);
                Object.Destroy(stone);
            }
        }

        [UnityTest]
        public IEnumerator HidingSectionReleasesNonReadableGpuMeshImmediately()
        {
            BlockDefinition stone = ScriptableObject.CreateInstance<BlockDefinition>();
            stone.id = 1;
            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.blocks = new[] { stone };
            Landscape landscape = new GameObject("Landscape").AddComponent<Landscape>();
            landscape.Registry = registry;
            try
            {
                landscape.SetBlock(new Vector3Int(1, 1, 1), stone);
                landscape.CompleteRebuilds();
                yield return null;

                MeshFilter filter = landscape.GetComponentInChildren<MeshFilter>();
                if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
                {
                    Assert.IsNotNull(filter);
                    Assert.IsNotNull(filter.sharedMesh);
                    Assert.IsFalse(filter.sharedMesh.isReadable);
                }

                landscape.SetBlock(new Vector3Int(1, 1, 1), 0);
                landscape.CompleteRebuilds();
                yield return null;

                Assert.AreEqual(0, landscape.Scheduler.Objects.Count);
                Assert.Greater(landscape.Scheduler.PooledObjectCount, 0);
                if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
                {
                    Assert.IsNull(filter.sharedMesh, "non-readable GPU mesh must be released immediately on Hide");
                }
            }
            finally
            {
                Object.Destroy(landscape.gameObject);
                Object.Destroy(registry);
                Object.Destroy(stone);
            }
        }

        [UnityTest]
        public IEnumerator UrgentBlockEditCompletesWithinFrameWithoutError()
        {
            BlockDefinition stone = ScriptableObject.CreateInstance<BlockDefinition>();
            stone.id = 1;
            BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
            registry.blocks = new[] { stone };
            Landscape landscape = new GameObject("Landscape").AddComponent<Landscape>();
            landscape.Registry = registry;
            landscape.FrameBudgetMilliseconds = 0.5f;
            try
            {
                landscape.Fill(new BoundsInt(0, 0, 0, 32, 16, 32), stone);
                landscape.SetBlock(new Vector3Int(1, 1, 1), 0);
                yield return null;

                Assert.AreEqual(0, landscape.GetBlock(new Vector3Int(1, 1, 1)));
                Assert.Greater(landscape.Scheduler.BuildsFinished, 0);
            }
            finally
            {
                Object.Destroy(landscape.gameObject);
                Object.Destroy(registry);
                Object.Destroy(stone);
            }
        }

        private sealed class RegistryFromEditMode : IPrebuildSetup
        {
            public const string Name = "Registry from Edit Mode";

            public void Setup()
            {
                BlockRegistry registry = ScriptableObject.CreateInstance<BlockRegistry>();
                registry.name = Name;
                registry.hideFlags = HideFlags.DontSave;
            }
        }

        [UnityTest, PrebuildSetup(typeof(RegistryFromEditMode))]
        public IEnumerator MaterialsSurviveEnteringPlayMode()
        {
            BlockRegistry registry = Resources.FindObjectsOfTypeAll<BlockRegistry>().FirstOrDefault(item => item.name == RegistryFromEditMode.Name);
            Assume.That(registry, Is.Not.Null, "The registry only outlives the reload in the editor.");
            try
            {
                Material[] materials = registry.GetMaterials(0b011);
                if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
                {
                    Assert.AreEqual(2, materials.Length);
                    Assert.IsTrue(materials.All(material => material != null));
                }
                else
                {
                    Assert.AreEqual(0, materials.Length);
                }
            }
            finally
            {
                Object.Destroy(registry);
            }
            yield return null;
        }
    }
}

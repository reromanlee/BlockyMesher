using System.Collections;
using NUnit.Framework;
using reromanlee.BlockyMesher.Common.Lifecycle;
using UnityEngine;
using UnityEngine.TestTools;

namespace reromanlee.BlockyMesher.Tests
{
    /// <summary>Play Mode tests verifying BlockyItem runtime generation, instanced material sharing, and disposal.</summary>
    public class ItemPlayModeTests
    {
        [UnityTest]
        public IEnumerator BlockyItemsShareInstancedMaterialAndUploadGpuOnlyMesh()
        {
            Texture2D texture = new Texture2D(16, 16, TextureFormat.RGBA32, false)
            {
                name = "PlayModeGem",
                filterMode = FilterMode.Point,
            };
            Color32[] pixels = new Color32[16 * 16];
            for (int y = 4; y < 12; y++)
            {
                for (int x = 4; x < 12; x++)
                {
                    pixels[y * 16 + x] = new Color32(40, 210, 255, 255);
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);

            GameObject firstObject = new GameObject("FirstItem");
            GameObject secondObject = new GameObject("SecondItem");
            try
            {
                BlockyItem firstItem = firstObject.AddComponent<BlockyItem>();
                BlockyItem secondItem = secondObject.AddComponent<BlockyItem>();
                firstItem.Texture = texture;
                secondItem.Texture = texture;
                firstItem.TintColor = Color.white;
                secondItem.TintColor = Color.cyan;
                yield return null;

                Assert.IsNotNull(firstItem.ActiveMesh);
                Assert.AreEqual(24, firstItem.ActiveMesh.vertexCount);
                Assert.AreEqual(1f / 16f, firstItem.ActiveMesh.bounds.size.z, 1e-5f);

                if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
                {
                    Assert.IsFalse(firstItem.ActiveMesh.isReadable, "Play Mode runtime item mesh must drop CPU copy after GPU upload");
                    MeshRenderer firstRenderer = firstObject.GetComponent<MeshRenderer>();
                    MeshRenderer secondRenderer = secondObject.GetComponent<MeshRenderer>();
                    Assert.IsNotNull(firstRenderer.sharedMaterial);
                    Assert.AreSame(firstRenderer.sharedMaterial, secondRenderer.sharedMaterial, "items sharing one texture must share one instanced material");
                    Assert.IsTrue(firstRenderer.sharedMaterial.enableInstancing);
                }
            }
            finally
            {
                Object.Destroy(firstObject);
                Object.Destroy(secondObject);
                Object.Destroy(texture);
            }
            yield return null;
        }
    }
}

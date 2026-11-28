using System;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Common.Lifecycle;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Rendering
{
    /// <summary>
    /// Crack cube rendered over a block being broken without rebuilding its section mesh.
    /// </summary>
    internal sealed class CrackOverlay : IDisposable
    {
        private const float ScaleFactor = 1.002f;
        private static readonly int StagePropertyId = Shader.PropertyToID("_Stage");
        private static readonly int CracksPropertyId = Shader.PropertyToID("_Cracks");

        private GameObject _gameObject;
        private Material _material;
        private Mesh _cubeMesh;
        private readonly int _stageCount;
        private bool _isDisposed;

        public CrackOverlay(Transform parent, Shader crackShader, Texture2DArray crackTextures)
        {
            if (!UnityObjectLifecycle.IsGraphicsDeviceAvailable || crackShader == null)
            {
                return;
            }

            _material = new Material(crackShader)
            {
                name = "Block Cracks",
                hideFlags = UnityObjectLifecycle.TransientAssetHideFlags,
            };
            if (crackTextures != null)
            {
                _material.SetTexture(CracksPropertyId, crackTextures);
                _stageCount = math.max(crackTextures.depth, 1);
            }
            else
            {
                _stageCount = 1;
            }

            _cubeMesh = CreateCubeMesh();

            _gameObject = new GameObject("Cracks")
            {
                hideFlags = UnityObjectLifecycle.SceneObjectHideFlags,
            };
            if (parent != null)
            {
                _gameObject.layer = parent.gameObject.layer;
                _gameObject.transform.SetParent(parent, false);
            }

            _gameObject.AddComponent<MeshFilter>().sharedMesh = _cubeMesh;
            MeshRenderer meshRenderer = _gameObject.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = _material;
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            _gameObject.SetActive(false);
        }

        /// <summary>Displays the crack stage matching <paramref name="progress"/> (0 to 1) on a block.</summary>
        public void Show(int3 blockPosition, float progress)
        {
            if (_isDisposed || _gameObject == null)
            {
                return;
            }

            int stageIndex = math.clamp((int)(progress * _stageCount), 0, _stageCount - 1);
            _material.SetFloat(StagePropertyId, stageIndex);
            _gameObject.transform.localPosition = (float3)blockPosition + 0.5f;
            _gameObject.SetActive(true);
        }

        public void Hide()
        {
            if (_isDisposed || _gameObject == null)
            {
                return;
            }

            _gameObject.SetActive(false);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            UnityObjectLifecycle.Destroy(_gameObject);
            UnityObjectLifecycle.Destroy(_material);
            UnityObjectLifecycle.Destroy(_cubeMesh);
            _gameObject = null;
            _material = null;
            _cubeMesh = null;
        }

        /// <summary>Builds a unit cube centered at the origin with upright face UVs matching block faces.</summary>
        private static Mesh CreateCubeMesh()
        {
            const int VertexCount = FaceDirections.Count * 4;
            const int IndexCount = FaceDirections.Count * 6;
            var vertices = new Vector3[VertexCount];
            var uvs = new Vector2[VertexCount];
            var triangles = new int[IndexCount];

            for (int face = 0; face < FaceDirections.Count; face++)
            {
                FaceFrame frame = FaceFrame.Of(face);
                int firstVertex = face * 4;
                for (int corner = 0; corner < 4; corner++)
                {
                    int2 uv = FaceFrame.Corner(corner);
                    vertices[firstVertex + corner] = ((float3)(frame.Origin + uv.x * frame.U + uv.y * frame.V) - 0.5f) * ScaleFactor;
                    uvs[firstVertex + corner] = new Vector2(uv.x, uv.y);
                }

                int firstIndex = face * 6;
                triangles[firstIndex + 0] = firstVertex;
                triangles[firstIndex + 1] = firstVertex + 1;
                triangles[firstIndex + 2] = firstVertex + 2;
                triangles[firstIndex + 3] = firstVertex + 2;
                triangles[firstIndex + 4] = firstVertex + 3;
                triangles[firstIndex + 5] = firstVertex;
            }

            var mesh = new Mesh
            {
                name = "Crack Cube",
                hideFlags = UnityObjectLifecycle.TransientAssetHideFlags,
                vertices = vertices,
                uv = uvs,
                triangles = triangles,
            };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}

using System.Collections.Generic;
using reromanlee.BlockyMesher.Common.Coordinates;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher.Meshing
{
    /// <summary>
    /// Pooled scene presenter for one section: manages its MeshRenderer, GPU mesh lifetime, and colliders.
    /// Avoids GameObject.name allocations in players, skips redundant sharedMaterials assignments,
    /// caps retained BoxColliders, and degrades cleanly on headless servers.
    /// </summary>
    internal sealed class SectionPresenter
    {
        public const MeshColliderCookingOptions CookingOptions = MeshColliderCookingOptions.UseFastMidphase;
        private const int MaxRetainedBoxColliders = 32;
        private static readonly int SectionOriginPropertyId = Shader.PropertyToID("_SectionOrigin");
        private static readonly int CutawayParamsPropertyId = Shader.PropertyToID("_BlockyCutawayParams");

        public readonly GameObject GameObject;

        private readonly MeshFilter _meshFilter;
        private readonly MeshRenderer _meshRenderer;
        private readonly List<BoxCollider> _boxColliders = new List<BoxCollider>();
        private Material[] _assignedMaterials;
        private MaterialPropertyBlock _propertyBlock;
        private bool _useLocalSectionOrigin;
        private float? _cutawayLocalY;
        private bool _hasPropertyBlockApplied;
        private MeshCollider _meshCollider;
        private Mesh _collisionMesh;
        private JobHandle _cookingHandle;
        private bool _isDestroyed;

        public Mesh Mesh { get; private set; }
        public int3 Position { get; private set; }
        public bool IsCooking { get; private set; }

        public bool HasColliders => (_meshCollider != null && _meshCollider.enabled)
            || (_boxColliders.Count > 0 && _boxColliders[0].enabled);

        public long ColliderBytes => _meshCollider != null && _meshCollider.enabled && _collisionMesh != null
            ? _collisionMesh.vertexCount * 12L + _collisionMesh.GetIndexCount(0) * (_collisionMesh.indexFormat == IndexFormat.UInt16 ? 2L : 4L)
            : 0L;

        public SectionPresenter(Transform parent)
        {
            GameObject = new GameObject("Section")
            {
                hideFlags = UnityObjectLifecycle.SceneObjectHideFlags,
                layer = parent.gameObject.layer,
            };
            GameObject.transform.SetParent(parent, false);

            if (UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                _meshFilter = GameObject.AddComponent<MeshFilter>();
                _meshRenderer = GameObject.AddComponent<MeshRenderer>();
                _meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
                _meshRenderer.receiveShadows = false;
                _meshRenderer.lightProbeUsage = LightProbeUsage.Off;
                _meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
        }

        public void Show(int3 sectionPosition, bool useLocalSectionOrigin = false, float? cutawayLocalY = null)
        {
            Position = sectionPosition;
#if UNITY_EDITOR
            GameObject.name = $"Section {sectionPosition.x} {sectionPosition.y} {sectionPosition.z}";
#endif
            GameObject.transform.localPosition = (float3)(sectionPosition * SectionGrid.Size);
            _useLocalSectionOrigin = useLocalSectionOrigin;
            _cutawayLocalY = cutawayLocalY;
            ApplyPropertyBlock();
            if (!GameObject.activeSelf)
            {
                GameObject.SetActive(true);
            }
        }

        public void SetUseLocalSectionOrigin(bool useLocalSectionOrigin)
        {
            if (_useLocalSectionOrigin == useLocalSectionOrigin)
            {
                return;
            }
            _useLocalSectionOrigin = useLocalSectionOrigin;
            ApplyPropertyBlock();
        }

        public void SetCutawayLocalY(float? cutawayLocalY)
        {
            if (_cutawayLocalY == cutawayLocalY)
            {
                return;
            }
            _cutawayLocalY = cutawayLocalY;
            ApplyPropertyBlock();
        }

        public void ClearVisualMesh()
        {
            if (_meshFilter != null)
            {
                _meshFilter.sharedMesh = null;
            }
            if (Mesh != null)
            {
                UnityObjectLifecycle.Destroy(Mesh);
                Mesh = null;
            }
            if (_meshRenderer != null && _assignedMaterials != null && _assignedMaterials.Length > 0)
            {
                _meshRenderer.sharedMaterials = System.Array.Empty<Material>();
                _assignedMaterials = null;
            }
        }

        public Mesh AcquireWritableMesh()
        {
            if (_meshFilter == null)
            {
                return null;
            }
            if (Mesh == null || !Mesh.isReadable)
            {
                UnityObjectLifecycle.Destroy(Mesh);
                Mesh = new Mesh
                {
                    name = "Section",
                    hideFlags = UnityObjectLifecycle.TransientAssetHideFlags,
                };
                _meshFilter.sharedMesh = Mesh;
            }
            return Mesh;
        }

        public void SetMaterials(Material[] materials)
        {
            if (_meshRenderer == null || materials == null || ReferenceEquals(_assignedMaterials, materials))
            {
                return;
            }
            _meshRenderer.sharedMaterials = materials;
            _assignedMaterials = materials;
        }

        public void Hide()
        {
            FinishCooking(true);
            ClearColliders();
            if (Mesh != null && !Mesh.isReadable)
            {
                if (_meshFilter != null)
                {
                    _meshFilter.sharedMesh = null;
                }
                UnityObjectLifecycle.Destroy(Mesh);
                Mesh = null;
            }
            if (GameObject != null && GameObject.activeSelf)
            {
                GameObject.SetActive(false);
            }
        }

        public void ApplyColliders(SectionBuild build)
        {
            if (build.Colliders != ColliderMode.Boxes)
            {
                SetBoxColliderCount(0);
            }
            if (build.Colliders != ColliderMode.Mesh && _meshCollider != null)
            {
                _meshCollider.enabled = false;
            }

            if (build.Colliders == ColliderMode.Boxes)
            {
                SetBoxColliderCount(build.Boxes.Length);
                for (int boxIndex = 0; boxIndex < build.Boxes.Length; boxIndex++)
                {
                    BoxRange range = build.Boxes[boxIndex];
                    _boxColliders[boxIndex].center = (float3)(range.Min + range.Max) * 0.5f;
                    _boxColliders[boxIndex].size = (float3)(range.Max - range.Min);
                }
            }
            else if (build.Colliders == ColliderMode.Mesh)
            {
                FinishCooking(true);
                if (_collisionMesh == null)
                {
                    _collisionMesh = new Mesh
                    {
                        name = "Section Collision",
                        hideFlags = UnityObjectLifecycle.TransientAssetHideFlags,
                    };
                }
                build.ApplyCollision(_collisionMesh);
                if (_collisionMesh.vertexCount == 0)
                {
                    if (_meshCollider != null)
                    {
                        _meshCollider.enabled = false;
                    }
                    return;
                }
                _cookingHandle = CookColliderJob.For(_collisionMesh, CookingOptions).Schedule();
                IsCooking = true;
            }
        }

        public void FinishCooking(bool shouldWait)
        {
            if (!IsCooking || (!shouldWait && !_cookingHandle.IsCompleted))
            {
                return;
            }
            _cookingHandle.Complete();
            IsCooking = false;
            if (_meshCollider == null)
            {
                _meshCollider = GameObject.AddComponent<MeshCollider>();
            }
            _meshCollider.cookingOptions = CookingOptions;
            _meshCollider.sharedMesh = _collisionMesh;
            _meshCollider.enabled = true;
        }

        public void Destroy()
        {
            if (_isDestroyed)
            {
                return;
            }
            _isDestroyed = true;
            FinishCooking(true);
            _assignedMaterials = null;
            UnityObjectLifecycle.Destroy(Mesh);
            Mesh = null;
            UnityObjectLifecycle.Destroy(_collisionMesh);
            _collisionMesh = null;
            UnityObjectLifecycle.Destroy(GameObject);
        }

        private void ClearColliders()
        {
            SetBoxColliderCount(0);
            if (_meshCollider != null)
            {
                _meshCollider.enabled = false;
            }
        }

        private void ApplyPropertyBlock()
        {
            if (_meshRenderer == null)
            {
                return;
            }
            bool hasCutaway = _cutawayLocalY.HasValue;
            if (!_useLocalSectionOrigin && !hasCutaway)
            {
                if (_hasPropertyBlockApplied)
                {
                    _meshRenderer.SetPropertyBlock(null);
                    _hasPropertyBlockApplied = false;
                }
                return;
            }

            if (_propertyBlock == null)
            {
                _propertyBlock = new MaterialPropertyBlock();
            }
            _propertyBlock.SetVector(
                SectionOriginPropertyId,
                _useLocalSectionOrigin
                    ? new Vector4(Position.x * SectionGrid.Size, Position.y * SectionGrid.Size, Position.z * SectionGrid.Size, 1f)
                    : Vector4.zero);
            _propertyBlock.SetVector(
                CutawayParamsPropertyId,
                hasCutaway
                    ? new Vector4(_cutawayLocalY.Value - Position.y * SectionGrid.Size, _cutawayLocalY.Value, Position.y * SectionGrid.Size, 1f)
                    : Vector4.zero);
            _meshRenderer.SetPropertyBlock(_propertyBlock);
            _hasPropertyBlockApplied = true;
        }

        private void SetBoxColliderCount(int activeCount)
        {
            while (_boxColliders.Count < activeCount)
            {
                _boxColliders.Add(GameObject.AddComponent<BoxCollider>());
            }
            for (int boxIndex = 0; boxIndex < _boxColliders.Count; boxIndex++)
            {
                _boxColliders[boxIndex].enabled = boxIndex < activeCount;
            }
            if (activeCount <= MaxRetainedBoxColliders && _boxColliders.Count > MaxRetainedBoxColliders)
            {
                for (int removeIndex = _boxColliders.Count - 1; removeIndex >= MaxRetainedBoxColliders; removeIndex--)
                {
                    UnityObjectLifecycle.Destroy(_boxColliders[removeIndex]);
                    _boxColliders.RemoveAt(removeIndex);
                }
            }
        }
    }
}

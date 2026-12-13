using System;
using System.Collections.Generic;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Props;
using reromanlee.BlockyMesher.Rendering;
using UnityEngine;

namespace reromanlee.BlockyMesher
{
    /// <summary>
    /// Renders a palette-indexed 3D sub-voxel <see cref="VoxelModelAsset"/> or prebaked prop mesh through one
    /// shared GPU-instanced vertex-color material synced with <see cref="BlockLighting"/>, local block light,
    /// and indoor <see cref="Landscape.CutawayLocalY"/> clipping with zero steady-state allocations.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    [AddComponentMenu("BlockyMesher/Blocky Prop")]
    public sealed class BlockyProp : MonoBehaviour
    {
        internal const string CutawayKeyword = "_BLOCK_CUTAWAY_ON";

        private readonly struct MaterialCacheKey : IEquatable<MaterialCacheKey>
        {
#if UNITY_6000_3_OR_NEWER
            public readonly EntityId ShaderId;
            public readonly bool IsCutawayEnabled;

            public MaterialCacheKey(Shader shader, bool isCutawayEnabled)
            {
                ShaderId = shader != null ? shader.GetEntityId() : default;
                IsCutawayEnabled = isCutawayEnabled;
            }
#else
            public readonly int ShaderId;
            public readonly bool IsCutawayEnabled;

            public MaterialCacheKey(Shader shader, bool isCutawayEnabled)
            {
                ShaderId = shader != null ? shader.GetInstanceID() : 0;
                IsCutawayEnabled = isCutawayEnabled;
            }
#endif

            public bool Equals(MaterialCacheKey other)
            {
                return ShaderId.Equals(other.ShaderId) && IsCutawayEnabled == other.IsCutawayEnabled;
            }

            public override bool Equals(object other)
            {
                return other is MaterialCacheKey key && Equals(key);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return (ShaderId.GetHashCode() * 397) ^ (IsCutawayEnabled ? 1 : 0);
                }
            }
        }

        private static readonly int BaseColorPropertyId = Shader.PropertyToID("_BaseColor");
        private static readonly int BlockLightColorPropertyId = Shader.PropertyToID("_BlockLightColor");
        private static readonly int SkyLightLevelPropertyId = Shader.PropertyToID("_SkyLightLevel");
        private static readonly int DirectionalShadingPropertyId = Shader.PropertyToID("_DirectionalShading");
        private static readonly int CutawayParamsPropertyId = Shader.PropertyToID("_BlockyCutawayParams");
        private static readonly Dictionary<MaterialCacheKey, Material> SharedMaterials = new Dictionary<MaterialCacheKey, Material>();

        [Tooltip("Sub-voxel model asset meshed at runtime when Prebaked Mesh is unassigned.")]
        [SerializeField] private VoxelModelAsset model;

        [Tooltip("Optional ahead-of-time baked prop mesh; skips runtime VoxelMeshJob generation when assigned.")]
        [SerializeField] private Mesh prebakedMesh;

        [Tooltip("Prop shader; defaults to reromanlee/BlockyMesher/Prop.")]
        [SerializeField] private Shader propShader;

        [Header("Meshing")]
        [Tooltip("Merge coplanar adjacent sub-voxel faces sharing identical Color32 values into greedy quads.")]
        [SerializeField] private bool isGreedyMeshingEnabled = true;

        [Header("Lighting")]
        [SerializeField] private Color tintColor = Color.white;
        [SerializeField] private Color blockLightColor = Color.black;
        [SerializeField, Range(0f, 1f)] private float skyLightLevel = 1f;
        [SerializeField, Range(0f, 1f)] private float directionalShading = 0.5f;

        [Header("Indoor Cutaway")]
        [Tooltip("Optional enclosing Landscape whose CutawayLocalY plane clips this prop in zero mesh rebuilds.")]
        [SerializeField] private Landscape cutawayLandscape;

        private MeshFilter _meshFilter;
        private MeshRenderer _meshRenderer;
        private Mesh _generatedMesh;
        private VoxelMeshWorkspace _workspace;
        private MaterialPropertyBlock _propertyBlock;
        private float? _cutawayLocalY;
        private Vector4 _appliedCutawayParams;

        public VoxelModelAsset Model
        {
            get => model;
            set
            {
                if (model == value)
                {
                    return;
                }
                model = value;
                Rebuild();
            }
        }

        public Mesh PrebakedMesh
        {
            get => prebakedMesh;
            set
            {
                if (prebakedMesh == value)
                {
                    return;
                }
                prebakedMesh = value;
                Rebuild();
            }
        }

        public bool IsGreedyMeshingEnabled
        {
            get => isGreedyMeshingEnabled;
            set
            {
                if (isGreedyMeshingEnabled == value)
                {
                    return;
                }
                isGreedyMeshingEnabled = value;
                Rebuild();
            }
        }

        public Color TintColor
        {
            get => tintColor;
            set
            {
                tintColor = value;
                ApplyPropertyBlock();
            }
        }

        public Color BlockLightColor
        {
            get => blockLightColor;
            set
            {
                blockLightColor = value;
                ApplyPropertyBlock();
            }
        }

        public float SkyLightLevel
        {
            get => skyLightLevel;
            set
            {
                skyLightLevel = Mathf.Clamp01(value);
                ApplyPropertyBlock();
            }
        }

        public float DirectionalShading
        {
            get => directionalShading;
            set
            {
                directionalShading = Mathf.Clamp01(value);
                ApplyPropertyBlock();
            }
        }

        public Landscape CutawayLandscape
        {
            get => cutawayLandscape;
            set
            {
                if (cutawayLandscape == value)
                {
                    return;
                }
                cutawayLandscape = value;
                ApplyMaterialAndProperties();
            }
        }

        /// <summary>
        /// Optional local-Y cutaway override in this prop's own object space. When unassigned, defers to
        /// <see cref="CutawayLandscape"/> if configured.
        /// </summary>
        public float? CutawayLocalY
        {
            get => _cutawayLocalY;
            set
            {
                float? sanitized = value.HasValue && float.IsNaN(value.Value) ? null : value;
                if (_cutawayLocalY == sanitized)
                {
                    return;
                }
                _cutawayLocalY = sanitized;
                ApplyMaterialAndProperties();
            }
        }

        public Mesh ActiveMesh => prebakedMesh != null ? prebakedMesh : _generatedMesh;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnSubsystemRegistration()
        {
            ClearSharedMaterials();
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void ResetOnEditorLoad()
        {
            ClearSharedMaterials();
        }
#endif

        internal static void ClearSharedMaterials()
        {
            foreach (Material material in SharedMaterials.Values)
            {
                UnityObjectLifecycle.Destroy(material);
            }
            SharedMaterials.Clear();
        }

        /// <summary>Updates lighting properties in one MaterialPropertyBlock submission with zero allocations.</summary>
        public void SetLighting(float skyLevel, Color localBlockLight)
        {
            skyLightLevel = Mathf.Clamp01(skyLevel);
            blockLightColor = localBlockLight;
            ApplyPropertyBlock();
        }

        /// <summary>Rebuilds the runtime voxel mesh (when PrebakedMesh is unassigned) and refreshes shared material bindings.</summary>
        public void Rebuild()
        {
            if (!isActiveAndEnabled)
            {
                return;
            }
            EnsureComponents();
            BlockLighting.Apply();

            if (prebakedMesh != null)
            {
                ReleaseGeneratedMesh();
                if (_meshFilter != null)
                {
                    _meshFilter.sharedMesh = prebakedMesh;
                }
                ApplyMaterialAndProperties();
                return;
            }

            if (model == null)
            {
                ReleaseGeneratedMesh();
                if (_meshFilter != null)
                {
                    _meshFilter.sharedMesh = null;
                }
                return;
            }

            if (_workspace == null || _workspace.IsDisposed)
            {
                _workspace = new VoxelMeshWorkspace(model.Volume);
            }

            if (_generatedMesh == null || !_generatedMesh.isReadable)
            {
                ReleaseGeneratedMesh();
                _generatedMesh = new Mesh
                {
                    name = model.name,
                    hideFlags = UnityObjectLifecycle.TransientAssetHideFlags,
                };
            }

            var settings = new VoxelBuildSettings
            {
                IsGreedyMeshingEnabled = isGreedyMeshingEnabled,
                PixelsPerUnit = model.PixelsPerUnit,
                HasPivotOverride = true,
                Pivot = model.Pivot,
                ShouldMarkNoLongerReadable = Application.isPlaying && UnityObjectLifecycle.IsGraphicsDeviceAvailable,
            };

            _workspace.BuildInto(model, _generatedMesh, settings);

            if (_meshFilter != null)
            {
                _meshFilter.sharedMesh = _generatedMesh;
            }
            ApplyMaterialAndProperties();
        }

        private void OnEnable()
        {
            Rebuild();
        }

        private void OnDisable()
        {
            ReleaseGeneratedMesh();
            if (_meshFilter != null && prebakedMesh == null)
            {
                _meshFilter.sharedMesh = null;
            }
            if (_workspace != null)
            {
                _workspace.Dispose();
                _workspace = null;
            }
        }

        private void LateUpdate()
        {
            if (cutawayLandscape == null || _cutawayLocalY.HasValue)
            {
                return;
            }
            Vector4 desiredCutaway = ResolveCutawayParams(out _);
            if (desiredCutaway != _appliedCutawayParams)
            {
                ApplyMaterialAndProperties();
            }
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            skyLightLevel = Mathf.Clamp01(skyLightLevel);
            directionalShading = Mathf.Clamp01(directionalShading);
            if (propShader == null)
            {
                propShader = Shader.Find(VoxelMeshBuilder.ShaderName);
            }
            if (!isActiveAndEnabled)
            {
                return;
            }
            UnityEditor.EditorApplication.delayCall += HandleEditorValidate;
        }

        private void HandleEditorValidate()
        {
            if (this == null || !isActiveAndEnabled)
            {
                return;
            }
            Rebuild();
        }
#endif

        private void EnsureComponents()
        {
            if (_meshFilter == null)
            {
                _meshFilter = GetComponent<MeshFilter>();
            }
            if (_meshRenderer == null)
            {
                _meshRenderer = GetComponent<MeshRenderer>();
            }
            if (_propertyBlock == null && UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                _propertyBlock = new MaterialPropertyBlock();
            }
        }

        private void ApplyMaterialAndProperties()
        {
            if (_meshRenderer == null || !UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                return;
            }

            Shader activeShader = propShader != null ? propShader : Shader.Find(VoxelMeshBuilder.ShaderName);
            if (activeShader == null)
            {
                return;
            }

            Vector4 cutawayParams = ResolveCutawayParams(out bool isCutawayActive);
            Material sharedMaterial = GetOrCreateSharedMaterial(activeShader, isCutawayActive);
            if (_meshRenderer.sharedMaterial != sharedMaterial)
            {
                _meshRenderer.sharedMaterial = sharedMaterial;
            }
            ApplyPropertyBlockWithCutaway(cutawayParams);
        }

        private void ApplyPropertyBlock()
        {
            if (_meshRenderer == null || !UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                return;
            }
            Vector4 cutawayParams = ResolveCutawayParams(out bool isCutawayActive);
            Shader activeShader = propShader != null ? propShader : Shader.Find(VoxelMeshBuilder.ShaderName);
            if (activeShader != null)
            {
                Material sharedMaterial = GetOrCreateSharedMaterial(activeShader, isCutawayActive);
                if (_meshRenderer.sharedMaterial != sharedMaterial)
                {
                    _meshRenderer.sharedMaterial = sharedMaterial;
                }
            }
            ApplyPropertyBlockWithCutaway(cutawayParams);
        }

        private void ApplyPropertyBlockWithCutaway(Vector4 cutawayParams)
        {
            if (_propertyBlock == null)
            {
                _propertyBlock = new MaterialPropertyBlock();
            }
            _meshRenderer.GetPropertyBlock(_propertyBlock);
            _propertyBlock.SetColor(BaseColorPropertyId, tintColor);
            _propertyBlock.SetColor(BlockLightColorPropertyId, blockLightColor);
            _propertyBlock.SetFloat(SkyLightLevelPropertyId, Mathf.Clamp01(skyLightLevel));
            _propertyBlock.SetFloat(DirectionalShadingPropertyId, Mathf.Clamp01(directionalShading));
            _propertyBlock.SetVector(CutawayParamsPropertyId, cutawayParams);
            _meshRenderer.SetPropertyBlock(_propertyBlock);
            _appliedCutawayParams = cutawayParams;
        }

        private Vector4 ResolveCutawayParams(out bool isCutawayActive)
        {
            if (_cutawayLocalY.HasValue)
            {
                isCutawayActive = true;
                return new Vector4(0f, 1f, 0f, _cutawayLocalY.Value);
            }
            if (cutawayLandscape != null && cutawayLandscape.CutawayLocalY.HasValue)
            {
                Matrix4x4 propToLandscape = cutawayLandscape.transform.worldToLocalMatrix * transform.localToWorldMatrix;
                Vector4 rowY = propToLandscape.GetRow(1);
                isCutawayActive = true;
                return new Vector4(rowY.x, rowY.y, rowY.z, cutawayLandscape.CutawayLocalY.Value - rowY.w);
            }
            isCutawayActive = false;
            return Vector4.zero;
        }

        private void ReleaseGeneratedMesh()
        {
            if (_generatedMesh != null)
            {
                UnityObjectLifecycle.Destroy(_generatedMesh);
                _generatedMesh = null;
            }
        }

        private static Material GetOrCreateSharedMaterial(Shader activeShader, bool isCutawayEnabled)
        {
            var key = new MaterialCacheKey(activeShader, isCutawayEnabled);
            if (SharedMaterials.TryGetValue(key, out Material cached) && cached != null && cached.shader == activeShader)
            {
                return cached;
            }

            var material = new Material(activeShader)
            {
                name = isCutawayEnabled ? "BlockyProp (Cutaway)" : "BlockyProp",
                hideFlags = UnityObjectLifecycle.TransientAssetHideFlags,
                enableInstancing = true,
            };
            if (isCutawayEnabled)
            {
                material.EnableKeyword(CutawayKeyword);
            }
            else
            {
                material.DisableKeyword(CutawayKeyword);
            }
            SharedMaterials[key] = material;
            return material;
        }
    }
}

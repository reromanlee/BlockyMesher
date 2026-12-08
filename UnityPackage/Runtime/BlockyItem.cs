using System;
using System.Collections.Generic;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Items;
using reromanlee.BlockyMesher.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher
{
    /// <summary>
    /// Renders a 2D pixel texture or atlas Sprite as a Minecraft-style 3D extruded item mesh.
    /// Shares instancing-enabled materials per (Texture2D, Shader) and updates per-item tint and
    /// cave/skylight overrides via MaterialPropertyBlock with zero steady-state allocations.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    [AddComponentMenu("BlockyMesher/Blocky Item")]
    public sealed class BlockyItem : MonoBehaviour
    {
        private readonly struct MaterialCacheKey : IEquatable<MaterialCacheKey>
        {
#if UNITY_6000_3_OR_NEWER
            public readonly EntityId TextureId;
            public readonly EntityId ShaderId;

            public MaterialCacheKey(Texture2D texture, Shader shader)
            {
                TextureId = texture != null ? texture.GetEntityId() : default;
                ShaderId = shader != null ? shader.GetEntityId() : default;
            }
#else
            public readonly int TextureId;
            public readonly int ShaderId;

            public MaterialCacheKey(Texture2D texture, Shader shader)
            {
                TextureId = texture != null ? texture.GetInstanceID() : 0;
                ShaderId = shader != null ? shader.GetInstanceID() : 0;
            }
#endif

            public bool Equals(MaterialCacheKey other)
            {
                return TextureId.Equals(other.TextureId) && ShaderId.Equals(other.ShaderId);
            }

            public override bool Equals(object other)
            {
                return other is MaterialCacheKey key && Equals(key);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return (TextureId.GetHashCode() * 397) ^ ShaderId.GetHashCode();
                }
            }
        }

        private static readonly int MainTexPropertyId = Shader.PropertyToID("_MainTex");
        private static readonly int BaseColorPropertyId = Shader.PropertyToID("_BaseColor");
        private static readonly int BlockLightColorPropertyId = Shader.PropertyToID("_BlockLightColor");
        private static readonly int SkyLightLevelPropertyId = Shader.PropertyToID("_SkyLightLevel");
        private static readonly int DirectionalShadingPropertyId = Shader.PropertyToID("_DirectionalShading");
        private static readonly Dictionary<MaterialCacheKey, Material> SharedMaterials = new Dictionary<MaterialCacheKey, Material>();

        [Tooltip("Optional Sprite source; when assigned, extrudes sprite.textureRect so one atlas shares one material.")]
        [SerializeField] private Sprite sprite;

        [Tooltip("Readable 2D texture extruded when Sprite is unassigned.")]
        [SerializeField] private Texture2D texture;

        [Tooltip("Optional prebaked item mesh; skips runtime extrusion when assigned.")]
        [SerializeField] private Mesh prebakedMesh;

        [Tooltip("Item shader; defaults to reromanlee/BlockyMesher/Item.")]
        [SerializeField] private Shader itemShader;

        [Header("Extrusion")]
        [SerializeField, Range(1, 255)] private byte alphaThreshold = 128;
        [SerializeField] private Vector3 pivot = new Vector3(0.5f, 0.5f, 0.5f);
        [SerializeField] private bool preserveAspectRatio = true;

        [Header("Lighting")]
        [SerializeField] private Color tintColor = Color.white;
        [SerializeField] private Color blockLightColor = Color.black;
        [SerializeField, Range(0f, 1f)] private float skyLightLevel = 1f;
        [SerializeField, Range(0f, 1f)] private float directionalShading = 0.5f;

        private MeshFilter _meshFilter;
        private MeshRenderer _meshRenderer;
        private Mesh _generatedMesh;
        private ItemMeshWorkspace _workspace;
        private MaterialPropertyBlock _propertyBlock;

        public Sprite Sprite
        {
            get => sprite;
            set
            {
                if (sprite == value)
                {
                    return;
                }
                sprite = value;
                Rebuild();
            }
        }

        public Texture2D Texture
        {
            get => texture;
            set
            {
                if (texture == value)
                {
                    return;
                }
                texture = value;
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

        /// <summary>Rebuilds the extruded item mesh and refreshes material bindings.</summary>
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

            Texture2D sourceTexture = ResolveSourceTexture();
            if (sourceTexture == null || !sourceTexture.isReadable)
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
                _workspace = new ItemMeshWorkspace(sourceTexture.width * sourceTexture.height);
            }

            if (_generatedMesh == null || !_generatedMesh.isReadable)
            {
                ReleaseGeneratedMesh();
                _generatedMesh = new Mesh
                {
                    name = sprite != null ? sprite.name : sourceTexture.name,
                    hideFlags = UnityObjectLifecycle.TransientAssetHideFlags,
                };
            }

            var settings = new ItemBuildSettings
            {
                AlphaThreshold = alphaThreshold < 1 ? (byte)1 : alphaThreshold,
                Pivot = pivot,
                PreserveAspectRatio = preserveAspectRatio,
                ShouldMarkNoLongerReadable = Application.isPlaying && UnityObjectLifecycle.IsGraphicsDeviceAvailable,
            };

            if (sprite != null)
            {
                _workspace.BuildInto(sprite, _generatedMesh, settings);
            }
            else
            {
                _workspace.BuildInto(sourceTexture, _generatedMesh, settings);
            }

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

#if UNITY_EDITOR
        private void OnValidate()
        {
            alphaThreshold = alphaThreshold < 1 ? (byte)1 : alphaThreshold;
            skyLightLevel = Mathf.Clamp01(skyLightLevel);
            directionalShading = Mathf.Clamp01(directionalShading);
            if (itemShader == null)
            {
                itemShader = Shader.Find(ItemMeshBuilder.ShaderName);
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
            if (_propertyBlock == null)
            {
                _propertyBlock = new MaterialPropertyBlock();
            }
        }

        private Texture2D ResolveSourceTexture()
        {
            return sprite != null ? sprite.texture : texture;
        }

        private void ApplyMaterialAndProperties()
        {
            if (_meshRenderer == null || !UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                return;
            }

            Texture2D sourceTexture = ResolveSourceTexture();
            Shader activeShader = itemShader != null ? itemShader : Shader.Find(ItemMeshBuilder.ShaderName);
            if (activeShader == null)
            {
                return;
            }

            Material sharedMaterial = GetOrCreateSharedMaterial(sourceTexture, activeShader);
            sharedMaterial.SetFloat(DirectionalShadingPropertyId, Mathf.Clamp01(directionalShading));
            if (_meshRenderer.sharedMaterial != sharedMaterial)
            {
                _meshRenderer.sharedMaterial = sharedMaterial;
            }
            ApplyPropertyBlock();
        }

        private void ApplyPropertyBlock()
        {
            if (_meshRenderer == null || !UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                return;
            }
            if (_propertyBlock == null)
            {
                _propertyBlock = new MaterialPropertyBlock();
            }
            _meshRenderer.GetPropertyBlock(_propertyBlock);
            _propertyBlock.SetColor(BaseColorPropertyId, tintColor);
            _propertyBlock.SetColor(BlockLightColorPropertyId, blockLightColor);
            _propertyBlock.SetFloat(SkyLightLevelPropertyId, Mathf.Clamp01(skyLightLevel));
            _meshRenderer.SetPropertyBlock(_propertyBlock);
        }

        private void ReleaseGeneratedMesh()
        {
            if (_generatedMesh != null)
            {
                UnityObjectLifecycle.Destroy(_generatedMesh);
                _generatedMesh = null;
            }
        }

        private static Material GetOrCreateSharedMaterial(Texture2D sourceTexture, Shader activeShader)
        {
            var key = new MaterialCacheKey(sourceTexture, activeShader);
            if (SharedMaterials.TryGetValue(key, out Material cached) && cached != null && cached.shader == activeShader)
            {
                return cached;
            }

            var material = new Material(activeShader)
            {
                name = sourceTexture != null ? $"BlockyItem ({sourceTexture.name})" : "BlockyItem",
                hideFlags = UnityObjectLifecycle.TransientAssetHideFlags,
                enableInstancing = true,
            };
            if (sourceTexture != null)
            {
                material.SetTexture(MainTexPropertyId, sourceTexture);
            }
            SharedMaterials[key] = material;
            return material;
        }
    }
}

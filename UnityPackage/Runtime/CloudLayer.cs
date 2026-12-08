using System;
using reromanlee.BlockyMesher.Clouds;
using reromanlee.BlockyMesher.Common.Lifecycle;
using reromanlee.BlockyMesher.Contracts;
using reromanlee.BlockyMesher.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace reromanlee.BlockyMesher
{
    /// <summary>
    /// Renders an infinite animated Minecraft-style volumetric or flat sky cloud layer in a single draw call.
    /// Translates smoothly every frame with zero allocations and triggers a Burst greedy remesh only when
    /// the camera focus or wrapped drift crosses a cloud cell boundary.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    [AddComponentMenu("BlockyMesher/Cloud Layer")]
    public sealed class CloudLayer : MonoBehaviour
    {
        private const string DefaultPatternAssetGuid = "c1a2b3d4e5f647899012345678900101";
        private const string DefaultShaderAssetGuid = "c1a2b3d4e5f647899012345678900102";

        private static readonly int CloudColorPropertyId = Shader.PropertyToID("_CloudColor");
        private static readonly int OpacityPropertyId = Shader.PropertyToID("_Opacity");
        private static readonly int DirectionalShadingPropertyId = Shader.PropertyToID("_DirectionalShading");
        private static readonly int MinimumLightPropertyId = Shader.PropertyToID("_MinimumLight");
        private static readonly int CloudFadeParamsPropertyId = Shader.PropertyToID("_CloudFadeParams");

        [Header("Pattern & Shader")]
        [Tooltip("Readable tileable 2D cloud pattern texture (alpha or luminance mask).")]
        [SerializeField] private Texture2D cloudPattern;

        [Tooltip("Cloud shader; defaults to reromanlee/BlockyMesher/Clouds.")]
        [SerializeField] private Shader cloudShader;

        [Tooltip("Transform tracked by the sliding cloud window; falls back to Camera.main when unassigned.")]
        [SerializeField] private Transform focusTarget;

        [Header("Geometry")]
        [SerializeField] private CloudRenderMode renderMode = CloudRenderMode.Volumetric;
        [SerializeField] private float altitudeMeters = 118f;
        [SerializeField, Min(CloudSettings.MinimumCellSizeMeters)] private float cellSizeMeters = 12f;
        [SerializeField, Min(CloudSettings.MinimumThicknessMeters)] private float thicknessMeters = 4f;
        [SerializeField, Range(1, CloudSettings.MaximumViewRadiusCells)] private int viewRadiusCells = 24;
        [SerializeField, Range(1, 255)] private byte alphaThreshold = 128;

        [Header("Animation & Shading")]
        [SerializeField] private Vector2 driftSpeedMetersPerSecond = new Vector2(1.6f, 0f);
        [SerializeField] private Color cloudColor = Color.white;
        [SerializeField, Range(0f, 1f)] private float opacity = 0.8f;
        [SerializeField, Range(0f, 1f)] private float directionalShading = 1f;
        [SerializeField, Range(0f, 1f)] private float minimumLight = 0.12f;
        [SerializeField, Range(0.1f, 0.95f)] private float fadeStartFraction = 0.68f;

        private MeshFilter _meshFilter;
        private MeshRenderer _meshRenderer;
        private Mesh _mesh;
        private Material _material;
        private MaterialPropertyBlock _propertyBlock;
        private CloudMeshWorkspace _workspace;
        private CloudPatternMask _patternMask;
        private bool _ownsPatternMask;
        private Texture2D _patternSourceTexture;
        private byte _patternSourceThreshold;

        private bool _hasBuiltMesh;
        private int _lastOriginCellX;
        private int _lastOriginCellZ;
        private CloudSettings _lastSettings;
        private Vector2 _driftOffsetMeters;
        private int _rebuildCount;

        public Texture2D CloudPattern
        {
            get => cloudPattern;
            set
            {
                if (cloudPattern == value && _patternSourceTexture == value)
                {
                    return;
                }
                cloudPattern = value;
                ReleasePatternMask();
                _hasBuiltMesh = false;
                if (isActiveAndEnabled)
                {
                    Step(0f);
                }
            }
        }

        public Transform FocusTarget
        {
            get => focusTarget;
            set => focusTarget = value;
        }

        public CloudRenderMode RenderMode
        {
            get => renderMode;
            set
            {
                if (renderMode == value)
                {
                    return;
                }
                renderMode = value;
                if (isActiveAndEnabled)
                {
                    Step(0f);
                }
            }
        }

        public float AltitudeMeters
        {
            get => altitudeMeters;
            set => altitudeMeters = value;
        }

        public float CellSizeMeters
        {
            get => cellSizeMeters;
            set => cellSizeMeters = Mathf.Max(CloudSettings.MinimumCellSizeMeters, value);
        }

        public float ThicknessMeters
        {
            get => thicknessMeters;
            set => thicknessMeters = Mathf.Max(CloudSettings.MinimumThicknessMeters, value);
        }

        public int ViewRadiusCells
        {
            get => viewRadiusCells;
            set => viewRadiusCells = Mathf.Clamp(value, 1, CloudSettings.MaximumViewRadiusCells);
        }

        public Vector2 DriftSpeedMetersPerSecond
        {
            get => driftSpeedMetersPerSecond;
            set => driftSpeedMetersPerSecond = value;
        }

        public Color CloudColor
        {
            get => cloudColor;
            set
            {
                cloudColor = value;
                ApplyMaterialSettings();
            }
        }

        public float Opacity
        {
            get => opacity;
            set
            {
                opacity = Mathf.Clamp01(value);
                ApplyMaterialSettings();
            }
        }

        public float DirectionalShading
        {
            get => directionalShading;
            set
            {
                directionalShading = Mathf.Clamp01(value);
                ApplyMaterialSettings();
            }
        }

        public float MinimumLight
        {
            get => minimumLight;
            set
            {
                minimumLight = Mathf.Clamp01(value);
                ApplyMaterialSettings();
            }
        }

        public float FadeStartFraction
        {
            get => fadeStartFraction;
            set => fadeStartFraction = Mathf.Clamp(value, 0.1f, 0.95f);
        }

        public Mesh ActiveMesh => _mesh;
        public int RebuildCount => _rebuildCount;
        public Vector2Int CurrentOriginCell => new Vector2Int(_lastOriginCellX, _lastOriginCellZ);
        public Vector2 DriftOffsetMeters => _driftOffsetMeters;
        public int PatternWidth => _patternMask != null && !_patternMask.IsDisposed ? _patternMask.Width : 0;
        public int PatternHeight => _patternMask != null && !_patternMask.IsDisposed ? _patternMask.Height : 0;

        /// <summary>Assigns a custom native CloudPatternMask directly without requiring a Texture2D.</summary>
        public void SetPatternMask(CloudPatternMask mask, bool takeOwnership = false)
        {
            ReleasePatternMask();
            _patternMask = mask;
            _ownsPatternMask = takeOwnership;
            _patternSourceTexture = null;
            _hasBuiltMesh = false;
            if (isActiveAndEnabled)
            {
                Step(0f);
            }
        }

        /// <summary>Forces an immediate Burst rebuild of the sliding cloud window at the current focus and drift.</summary>
        public void ForceRebuild()
        {
            _hasBuiltMesh = false;
            if (isActiveAndEnabled)
            {
                Step(0f);
            }
        }

        /// <summary>
        /// Advances wrapped cloud drift by deltaSeconds, updates transform and horizon fade parameters
        /// with zero allocations, and runs a Burst mesh rebuild only on cell-boundary crossings or config changes.
        /// </summary>
        public void Step(float deltaSeconds)
        {
            if (!isActiveAndEnabled)
            {
                return;
            }

            EnsureComponents();
            CloudSettings settings = BuildSettings();
            if (!EnsurePatternMask(settings.AlphaThreshold))
            {
                ClearRenderedMesh();
                return;
            }

            float spanX = _patternMask.Width * settings.CellSizeMeters;
            float spanZ = _patternMask.Height * settings.CellSizeMeters;
            if (deltaSeconds != 0f)
            {
                _driftOffsetMeters.x = PositiveModuloFloat(_driftOffsetMeters.x + driftSpeedMetersPerSecond.x * deltaSeconds, spanX);
                _driftOffsetMeters.y = PositiveModuloFloat(_driftOffsetMeters.y + driftSpeedMetersPerSecond.y * deltaSeconds, spanZ);
            }
            else
            {
                _driftOffsetMeters.x = PositiveModuloFloat(_driftOffsetMeters.x, spanX);
                _driftOffsetMeters.y = PositiveModuloFloat(_driftOffsetMeters.y, spanZ);
            }

            Vector3 focusPosition = ResolveFocusPosition();
            int originCellX = Mathf.FloorToInt((focusPosition.x - _driftOffsetMeters.x) / settings.CellSizeMeters);
            int originCellZ = Mathf.FloorToInt((focusPosition.z - _driftOffsetMeters.y) / settings.CellSizeMeters);

            bool shouldRebuild = !_hasBuiltMesh
                || originCellX != _lastOriginCellX
                || originCellZ != _lastOriginCellZ
                || !_lastSettings.Equals(settings);

            if (shouldRebuild)
            {
                EnsureMeshAndWorkspace(settings.ViewRadiusCells);
                _workspace.BuildInto(_patternMask, originCellX, originCellZ, _mesh, settings);
                _lastOriginCellX = originCellX;
                _lastOriginCellZ = originCellZ;
                _lastSettings = settings;
                _hasBuiltMesh = true;
                _rebuildCount++;

                if (_meshFilter.sharedMesh != _mesh)
                {
                    _meshFilter.sharedMesh = _mesh;
                }
                EnsureMaterial();
                BlockLighting.Apply();
            }

            transform.position = new Vector3(
                originCellX * settings.CellSizeMeters + _driftOffsetMeters.x,
                altitudeMeters,
                originCellZ * settings.CellSizeMeters + _driftOffsetMeters.y);

            UpdateFadeParameters(focusPosition.x, focusPosition.z, settings);
        }

        private void OnEnable()
        {
            EnsureComponents();
            ConfigureRenderer();
            BlockLighting.Apply();
            Step(0f);
        }

        private void Update()
        {
            float deltaSeconds = Application.isPlaying ? Time.deltaTime : 0f;
            Step(deltaSeconds);
        }

        private void OnDisable()
        {
            ClearRenderedMesh();
            if (_mesh != null)
            {
                UnityObjectLifecycle.Destroy(_mesh);
                _mesh = null;
            }
            if (_material != null)
            {
                if (_meshRenderer != null && _meshRenderer.sharedMaterial == _material)
                {
                    _meshRenderer.sharedMaterial = null;
                }
                UnityObjectLifecycle.Destroy(_material);
                _material = null;
            }
            if (_workspace != null)
            {
                _workspace.Dispose();
                _workspace = null;
            }
            ReleasePatternMask();
            _hasBuiltMesh = false;
        }

#if UNITY_EDITOR
        private void Reset()
        {
            AssignDefaultEditorAssets();
        }

        private void OnValidate()
        {
            cellSizeMeters = Mathf.Max(CloudSettings.MinimumCellSizeMeters, cellSizeMeters);
            thicknessMeters = Mathf.Max(CloudSettings.MinimumThicknessMeters, thicknessMeters);
            viewRadiusCells = Mathf.Clamp(viewRadiusCells, 1, CloudSettings.MaximumViewRadiusCells);
            alphaThreshold = alphaThreshold < 1 ? (byte)1 : alphaThreshold;
            opacity = Mathf.Clamp01(opacity);
            directionalShading = Mathf.Clamp01(directionalShading);
            minimumLight = Mathf.Clamp01(minimumLight);
            fadeStartFraction = Mathf.Clamp(fadeStartFraction, 0.1f, 0.95f);

            AssignDefaultEditorAssets();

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
            ApplyMaterialSettings();
            Step(0f);
        }

        private void AssignDefaultEditorAssets()
        {
            if (cloudPattern == null)
            {
                string patternPath = UnityEditor.AssetDatabase.GUIDToAssetPath(DefaultPatternAssetGuid);
                if (!string.IsNullOrEmpty(patternPath))
                {
                    cloudPattern = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(patternPath);
                }
            }
            if (cloudShader == null)
            {
                string shaderPath = UnityEditor.AssetDatabase.GUIDToAssetPath(DefaultShaderAssetGuid);
                if (!string.IsNullOrEmpty(shaderPath))
                {
                    cloudShader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                }
                if (cloudShader == null)
                {
                    cloudShader = Shader.Find(CloudMeshWorkspace.ShaderName);
                }
            }
        }
#endif

        private CloudSettings BuildSettings()
        {
            return new CloudSettings
            {
                RenderMode = renderMode,
                CellSizeMeters = cellSizeMeters,
                ThicknessMeters = thicknessMeters,
                ViewRadiusCells = viewRadiusCells,
                AlphaThreshold = alphaThreshold,
            }.Sanitized();
        }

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

        private void ConfigureRenderer()
        {
            if (_meshRenderer == null)
            {
                return;
            }
            _meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _meshRenderer.receiveShadows = false;
            _meshRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            _meshRenderer.lightProbeUsage = LightProbeUsage.Off;
            _meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        private bool EnsurePatternMask(byte threshold)
        {
            if (_patternMask != null && !_patternMask.IsDisposed)
            {
                if (!_ownsPatternMask || (_patternSourceTexture == cloudPattern && _patternSourceThreshold == threshold))
                {
                    return true;
                }
            }

            if (cloudPattern == null || !cloudPattern.isReadable)
            {
                return false;
            }

            ReleasePatternMask();
            _patternMask = CloudPatternMask.FromTexture(cloudPattern, threshold);
            _ownsPatternMask = true;
            _patternSourceTexture = cloudPattern;
            _patternSourceThreshold = threshold;
            return true;
        }

        private void EnsureMeshAndWorkspace(int radiusCells)
        {
            if (_workspace == null || _workspace.IsDisposed)
            {
                _workspace = new CloudMeshWorkspace(radiusCells);
            }
            if (_mesh == null)
            {
                _mesh = new Mesh
                {
                    name = "BlockyMesher Clouds",
                    hideFlags = UnityObjectLifecycle.TransientAssetHideFlags,
                };
                _mesh.MarkDynamic();
            }
        }

        private void EnsureMaterial()
        {
            if (_meshRenderer == null || !UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                return;
            }

            Shader activeShader = cloudShader != null ? cloudShader : Shader.Find(CloudMeshWorkspace.ShaderName);
            if (activeShader == null)
            {
                return;
            }

            if (_material == null || _material.shader != activeShader)
            {
                if (_material != null)
                {
                    UnityObjectLifecycle.Destroy(_material);
                }
                _material = new Material(activeShader)
                {
                    name = "BlockyMesher Clouds",
                    hideFlags = UnityObjectLifecycle.TransientAssetHideFlags,
                };
            }

            ApplyMaterialSettings();
            if (_meshRenderer.sharedMaterial != _material)
            {
                _meshRenderer.sharedMaterial = _material;
            }
        }

        private void ApplyMaterialSettings()
        {
            if (_material == null || !UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                return;
            }
            _material.SetColor(CloudColorPropertyId, cloudColor);
            _material.SetFloat(OpacityPropertyId, Mathf.Clamp01(opacity));
            _material.SetFloat(DirectionalShadingPropertyId, Mathf.Clamp01(directionalShading));
            _material.SetFloat(MinimumLightPropertyId, Mathf.Clamp01(minimumLight));
        }

        private void UpdateFadeParameters(float focusX, float focusZ, CloudSettings settings)
        {
            if (_meshRenderer == null || !UnityObjectLifecycle.IsGraphicsDeviceAvailable)
            {
                return;
            }
            float maxRadiusMeters = settings.ViewRadiusCells * settings.CellSizeMeters;
            float fadeEndMeters = Mathf.Max(settings.CellSizeMeters, maxRadiusMeters * 0.96f);
            float fadeStartMeters = Mathf.Clamp(maxRadiusMeters * fadeStartFraction, 0f, fadeEndMeters - 0.01f);

            _meshRenderer.GetPropertyBlock(_propertyBlock);
            _propertyBlock.SetVector(CloudFadeParamsPropertyId, new Vector4(focusX, focusZ, fadeStartMeters, fadeEndMeters));
            _meshRenderer.SetPropertyBlock(_propertyBlock);
        }

        private Vector3 ResolveFocusPosition()
        {
            if (focusTarget != null)
            {
                return focusTarget.position;
            }
            Camera mainCamera = Camera.main;
            return mainCamera != null ? mainCamera.transform.position : Vector3.zero;
        }

        private void ClearRenderedMesh()
        {
            if (_meshFilter != null && _meshFilter.sharedMesh == _mesh)
            {
                _meshFilter.sharedMesh = null;
            }
        }

        private void ReleasePatternMask()
        {
            if (_ownsPatternMask && _patternMask != null)
            {
                _patternMask.Dispose();
            }
            _patternMask = null;
            _ownsPatternMask = false;
            _patternSourceTexture = null;
        }

        private static float PositiveModuloFloat(float value, float divisor)
        {
            if (divisor <= 0f)
            {
                return 0f;
            }
            float remainder = value % divisor;
            return remainder < 0f ? remainder + divisor : remainder;
        }
    }
}

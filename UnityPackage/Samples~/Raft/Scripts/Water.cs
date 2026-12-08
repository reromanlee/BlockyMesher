using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>A flat tiled voxel sea with a slow vertical swell and zero-allocation ripple drift.</summary>
    public sealed class Water : MonoBehaviour
    {
        private static readonly int BaseMapScaleOffsetPropertyId = Shader.PropertyToID("_BaseMap_ST");

        [SerializeField] private float swellHeight = 0.25f;
        [SerializeField, Min(0.1f)] private float swellSeconds = 5f;
        [SerializeField] private Vector2 uvDriftTilesPerSecond = new Vector2(0.16f, 0.08f);

        private float _baseHeight;
        private MeshRenderer _meshRenderer;
        private MaterialPropertyBlock _propertyBlock;
        private Vector2 _tileScale = new Vector2(400f, 400f);
        private Vector2 _uvOffset;

        public float SurfaceHeight => transform.position.y;

        private void Awake()
        {
            _baseHeight = transform.position.y;
            _meshRenderer = GetComponent<MeshRenderer>();
            if (_meshRenderer != null && _meshRenderer.sharedMaterial != null)
            {
                _tileScale = _meshRenderer.sharedMaterial.GetTextureScale("_BaseMap");
                if (_tileScale.x <= 0f || _tileScale.y <= 0f)
                {
                    _tileScale = new Vector2(400f, 400f);
                }
            }
            _propertyBlock = new MaterialPropertyBlock();
        }

        private void Update()
        {
            if (_meshRenderer == null || _propertyBlock == null)
            {
                return;
            }
            _uvOffset.x = Mathf.Repeat(_uvOffset.x + uvDriftTilesPerSecond.x * Time.deltaTime, 1f);
            _uvOffset.y = Mathf.Repeat(_uvOffset.y + uvDriftTilesPerSecond.y * Time.deltaTime, 1f);
            _meshRenderer.GetPropertyBlock(_propertyBlock);
            _propertyBlock.SetVector(BaseMapScaleOffsetPropertyId, new Vector4(_tileScale.x, _tileScale.y, _uvOffset.x, _uvOffset.y));
            _meshRenderer.SetPropertyBlock(_propertyBlock);
        }

        private void FixedUpdate()
        {
            if (swellSeconds <= 0f)
            {
                return;
            }
            Vector3 position = transform.position;
            position.y = _baseHeight + swellHeight * Mathf.Sin(Time.time * 2f * Mathf.PI / swellSeconds);
            transform.position = position;
        }
    }
}

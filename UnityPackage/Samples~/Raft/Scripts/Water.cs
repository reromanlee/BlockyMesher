using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>A flat sea with a slow vertical swell.</summary>
    public sealed class Water : MonoBehaviour
    {
        [SerializeField] private float swellHeight = 0.25f;
        [SerializeField, Min(0.1f)] private float swellSeconds = 5f;

        private float _baseHeight;

        public float SurfaceHeight => transform.position.y;

        private void Awake()
        {
            _baseHeight = transform.position.y;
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

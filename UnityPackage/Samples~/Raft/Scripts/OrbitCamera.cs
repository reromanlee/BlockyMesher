using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>Hold the middle mouse button (or Alt + left mouse button) to orbit, scroll to zoom.</summary>
    public sealed class OrbitCamera : MonoBehaviour
    {
        private const float ScrollZoomScale = 1.2f;

        [SerializeField] private Transform target;

        [Tooltip("Look target offset in the target transform's local space.")]
        [SerializeField] private Vector3 offset;

        [SerializeField] private float distance = 18f;
        [SerializeField] private float sensitivity = 0.25f;

        private float _yawDegrees = 30f;
        private float _pitchDegrees = 25f;
        private Vector3 _focusPosition;

        private void Start()
        {
            _focusPosition = ResolveFocusPosition();
        }

        private void LateUpdate()
        {
            IRaftInputBackend input = RaftInput.Current;
            Vector2 orbitDelta = input.ReadOrbitDelta(sensitivity);
            float scrollDelta = input.ScrollDelta;

            _yawDegrees += orbitDelta.x;
            _pitchDegrees = Mathf.Clamp(_pitchDegrees - orbitDelta.y, 5f, 85f);
            distance = Mathf.Clamp(distance - scrollDelta * ScrollZoomScale, 5f, 60f);

            // Follow the bobbing target smoothly rather than rigidly.
            _focusPosition = Vector3.Lerp(_focusPosition, ResolveFocusPosition(), 1f - Mathf.Exp(-5f * Time.deltaTime));
            Quaternion rotation = Quaternion.Euler(_pitchDegrees, _yawDegrees, 0f);
            transform.SetPositionAndRotation(_focusPosition - rotation * Vector3.forward * distance, rotation);
        }

        private Vector3 ResolveFocusPosition()
        {
            return target != null ? target.TransformPoint(offset) : offset;
        }
    }
}

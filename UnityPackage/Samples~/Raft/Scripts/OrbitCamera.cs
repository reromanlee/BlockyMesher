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

#if ENABLE_LEGACY_INPUT_MANAGER
        private bool _wasOrbiting;
        private Vector3 _previousMousePosition;
#endif

        private void Start()
        {
            _focusPosition = ResolveFocusPosition();
        }

        private void LateUpdate()
        {
            Vector2 orbitDelta = Vector2.zero;
            float scrollDelta = 0f;

#if ENABLE_LEGACY_INPUT_MANAGER
            Vector3 mousePosition = Input.mousePosition;
            bool isAltHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool isOrbiting = Input.GetMouseButton(2) || (Input.GetMouseButton(0) && isAltHeld);
            if (isOrbiting && _wasOrbiting)
            {
                Vector3 pixelDelta = (mousePosition - _previousMousePosition) * sensitivity;
                orbitDelta = new Vector2(pixelDelta.x, pixelDelta.y);
            }
            _wasOrbiting = isOrbiting;
            _previousMousePosition = mousePosition;
            scrollDelta = Input.mouseScrollDelta.y;
#endif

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

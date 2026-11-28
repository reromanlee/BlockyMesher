using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>
    /// Click the game view to look around with the mouse, press Esc to release the cursor.
    /// Move with WASD, rise and sink with Space and Left Control, hold Left Shift to move faster.
    /// </summary>
    public sealed class FlyCamera : MonoBehaviour
    {
#if ENABLE_LEGACY_INPUT_MANAGER
        private const float LegacyMouseLookScale = 16f;
#endif

        [SerializeField] private float speed = 10f;
        [SerializeField] private float fastSpeed = 40f;
        [SerializeField] private float lookSensitivity = 0.12f;

        private float _yawDegrees;
        private float _pitchDegrees;

        private void Start()
        {
            Vector3 angles = transform.eulerAngles;
            _yawDegrees = angles.y;
            _pitchDegrees = angles.x > 180f ? angles.x - 360f : angles.x;
        }

        private void Update()
        {
            bool isCapturePressed = false;
            bool isReleasePressed = false;
            Vector2 lookDelta = Vector2.zero;
            float horizontalInput = 0f;
            float forwardInput = 0f;
            float verticalInput = 0f;
            bool isFastHeld = false;

#if ENABLE_LEGACY_INPUT_MANAGER
            isCapturePressed = Input.GetMouseButtonDown(0);
            isReleasePressed = Input.GetKeyDown(KeyCode.Escape);
            if (Cursor.lockState == CursorLockMode.Locked)
            {
                lookDelta = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * (lookSensitivity * LegacyMouseLookScale);
            }
            horizontalInput = ReadKeyAxis(KeyCode.D, KeyCode.A);
            forwardInput = ReadKeyAxis(KeyCode.W, KeyCode.S);
            verticalInput = ReadKeyAxis(KeyCode.Space, KeyCode.LeftControl);
            isFastHeld = Input.GetKey(KeyCode.LeftShift);
#endif

            if (isCapturePressed && Cursor.lockState != CursorLockMode.Locked)
            {
                Cursor.lockState = CursorLockMode.Locked;
            }
            if (isReleasePressed)
            {
                Cursor.lockState = CursorLockMode.None;
            }

            if (Cursor.lockState == CursorLockMode.Locked)
            {
                _yawDegrees += lookDelta.x;
                _pitchDegrees = Mathf.Clamp(_pitchDegrees - lookDelta.y, -89f, 89f);
                transform.rotation = Quaternion.Euler(_pitchDegrees, _yawDegrees, 0f);
            }

            // Forward and sideways follow yaw; rise and sink stay vertical.
            Quaternion horizontalRotation = Quaternion.Euler(0f, _yawDegrees, 0f);
            Vector3 moveDirection = horizontalRotation * new Vector3(horizontalInput, 0f, forwardInput)
                + Vector3.up * verticalInput;
            float currentSpeed = isFastHeld ? fastSpeed : speed;
            transform.position += moveDirection * (currentSpeed * Time.deltaTime);
        }

#if ENABLE_LEGACY_INPUT_MANAGER
        private static float ReadKeyAxis(KeyCode positiveKey, KeyCode negativeKey)
        {
            float value = 0f;
            if (Input.GetKey(positiveKey))
            {
                value += 1f;
            }
            if (Input.GetKey(negativeKey))
            {
                value -= 1f;
            }
            return value;
        }
#endif
    }
}

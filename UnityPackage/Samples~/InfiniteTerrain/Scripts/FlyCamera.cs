using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>
    /// Click the game view to look around with the mouse, press Esc to release the cursor.
    /// Move with WASD, rise and sink with Space and Left Control, hold Left Shift to move faster.
    /// </summary>
    public sealed class FlyCamera : MonoBehaviour
    {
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
            IInfiniteTerrainInputBackend input = InfiniteTerrainInput.Current;
            bool isCapturePressed = input.IsCapturePressed;
            bool isReleasePressed = input.IsReleasePressed;
            Vector2 lookDelta = Cursor.lockState == CursorLockMode.Locked ? input.ReadLookDelta(lookSensitivity) : Vector2.zero;
            float horizontalInput = input.HorizontalAxis;
            float forwardInput = input.ForwardAxis;
            float verticalInput = input.VerticalAxis;
            bool isFastHeld = input.IsFastHeld;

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
    }
}

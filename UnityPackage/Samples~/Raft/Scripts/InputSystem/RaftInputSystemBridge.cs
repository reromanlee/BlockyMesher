#if BLOCKY_MESHER_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using UnityEngine;
using UnityEngine.InputSystem;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>Registers Unity Input System backend for the Raft sample when com.unity.inputsystem is active.</summary>
    internal sealed class RaftInputSystemBridge : IRaftInputBackend
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            RaftInput.RegisterBackend(new RaftInputSystemBridge());
        }

        public Vector3 PointerPosition
        {
            get
            {
                if (Mouse.current == null)
                {
                    return Vector3.zero;
                }
                Vector2 position = Mouse.current.position.ReadValue();
                return new Vector3(position.x, position.y, 0f);
            }
        }

        public bool IsAltHeld => Keyboard.current != null && (Keyboard.current.leftAltKey.isPressed || Keyboard.current.rightAltKey.isPressed);
        public bool IsOrbitHeld => Mouse.current != null && (Mouse.current.middleButton.isPressed || (Mouse.current.leftButton.isPressed && IsAltHeld));
        public float ScrollDelta => Mouse.current != null ? Mouse.current.scroll.ReadValue().y / 120f : 0f;
        public bool IsRemovePressed => Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
        public bool IsAddPressed => Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
        public bool IsSavePressed => Keyboard.current != null && Keyboard.current.sKey.wasPressedThisFrame;
        public bool IsLaunchPressed => Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;

        public Vector2 ReadOrbitDelta(float sensitivity)
        {
            return Mouse.current != null && IsOrbitHeld ? Mouse.current.delta.ReadValue() * sensitivity : Vector2.zero;
        }
    }
}
#endif

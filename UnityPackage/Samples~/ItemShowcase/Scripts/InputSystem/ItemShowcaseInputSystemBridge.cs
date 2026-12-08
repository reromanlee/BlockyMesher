#if BLOCKY_MESHER_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using UnityEngine;
using UnityEngine.InputSystem;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>Registers Unity Input System backend for the ItemShowcase sample when com.unity.inputsystem is active.</summary>
    internal sealed class ItemShowcaseInputSystemBridge : IItemShowcaseInputBackend
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            ItemShowcaseInput.RegisterBackend(new ItemShowcaseInputSystemBridge());
        }

        public bool IsOrbitHeld => Mouse.current != null && (Mouse.current.leftButton.isPressed || Mouse.current.rightButton.isPressed || Mouse.current.middleButton.isPressed);
        public float ScrollDelta => Mouse.current != null ? Mouse.current.scroll.ReadValue().y / 120f : 0f;
        public bool IsToggleSpinPressed => Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
        public bool IsToggleLightingPressed => Keyboard.current != null && Keyboard.current.lKey.wasPressedThisFrame;
        public bool IsDecreaseShadingPressed => Keyboard.current != null && Keyboard.current.qKey.wasPressedThisFrame;
        public bool IsIncreaseShadingPressed => Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame;

        public Vector2 ReadOrbitDelta(float sensitivity)
        {
            return Mouse.current != null && IsOrbitHeld ? Mouse.current.delta.ReadValue() * sensitivity : Vector2.zero;
        }
    }
}
#endif

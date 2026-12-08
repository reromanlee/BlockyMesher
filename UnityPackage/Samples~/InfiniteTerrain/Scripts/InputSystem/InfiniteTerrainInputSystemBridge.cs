#if BLOCKY_MESHER_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using UnityEngine;
using UnityEngine.InputSystem;

namespace reromanlee.BlockyMesher.Samples
{
    /// <summary>Registers Unity Input System backend for the InfiniteTerrain sample when com.unity.inputsystem is active.</summary>
    internal sealed class InfiniteTerrainInputSystemBridge : IInfiniteTerrainInputBackend
    {
        private static readonly Key[] HotbarKeys =
        {
            Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
            Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9,
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            InfiniteTerrainInput.RegisterBackend(new InfiniteTerrainInputSystemBridge());
        }

        public bool IsCapturePressed => Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
        public bool IsReleasePressed => Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
        public float HorizontalAxis => ReadAxis(Key.D, Key.A);
        public float ForwardAxis => ReadAxis(Key.W, Key.S);
        public float VerticalAxis => ReadAxis(Key.Space, Key.LeftCtrl);
        public bool IsFastHeld => Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed;
        public float ScrollDelta => Mouse.current != null ? Mouse.current.scroll.ReadValue().y / 120f : 0f;
        public bool IsSavePressed => Keyboard.current != null && Keyboard.current.f5Key.wasPressedThisFrame;
        public bool IsLoadPressed => Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame;
        public bool IsBreakHeld => Mouse.current != null && Mouse.current.leftButton.isPressed;
        public bool IsPlacePressed => Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
        public bool IsToggleCyclePressed => Keyboard.current != null && Keyboard.current.tKey.wasPressedThisFrame;
        public bool IsToggleMetricsPressed => Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame;

        public Vector2 ReadLookDelta(float sensitivity)
        {
            return Mouse.current != null ? Mouse.current.delta.ReadValue() * sensitivity : Vector2.zero;
        }

        public int ReadHotbarSelection(int maxCount)
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return -1;
            }
            int limit = Mathf.Min(maxCount, HotbarKeys.Length);
            for (int index = 0; index < limit; index++)
            {
                if (keyboard[HotbarKeys[index]].wasPressedThisFrame)
                {
                    return index;
                }
            }
            return -1;
        }

        private static float ReadAxis(Key positiveKey, Key negativeKey)
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return 0f;
            }
            float value = 0f;
            if (keyboard[positiveKey].isPressed)
            {
                value += 1f;
            }
            if (keyboard[negativeKey].isPressed)
            {
                value -= 1f;
            }
            return value;
        }
    }
}
#endif

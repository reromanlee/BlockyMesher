using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    public interface IInfiniteTerrainInputBackend
    {
        bool IsCapturePressed { get; }
        bool IsReleasePressed { get; }
        Vector2 ReadLookDelta(float sensitivity);
        float HorizontalAxis { get; }
        float ForwardAxis { get; }
        float VerticalAxis { get; }
        bool IsFastHeld { get; }
        int ReadHotbarSelection(int maxCount);
        float ScrollDelta { get; }
        bool IsSavePressed { get; }
        bool IsLoadPressed { get; }
        bool IsBreakHeld { get; }
        bool IsPlacePressed { get; }
        bool IsToggleCyclePressed { get; }
        bool IsToggleMetricsPressed { get; }
    }

    /// <summary>Dual-input facade defaulting to Legacy Input Manager and upgraded by the optional InputSystem bridge.</summary>
    public static class InfiniteTerrainInput
    {
        private static readonly LegacyBackend DefaultBackend = new LegacyBackend();
        private static IInfiniteTerrainInputBackend _backend = DefaultBackend;

        public static IInfiniteTerrainInputBackend Current => _backend ?? DefaultBackend;

        public static void RegisterBackend(IInfiniteTerrainInputBackend backend)
        {
            _backend = backend ?? DefaultBackend;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnSubsystemRegistration()
        {
            _backend = DefaultBackend;
        }

        private sealed class LegacyBackend : IInfiniteTerrainInputBackend
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            private const float LegacyMouseLookScale = 16f;
#endif
            public bool IsCapturePressed
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetMouseButtonDown(0);
#else
                    return false;
#endif
                }
            }

            public bool IsReleasePressed
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetKeyDown(KeyCode.Escape);
#else
                    return false;
#endif
                }
            }

            public Vector2 ReadLookDelta(float sensitivity)
            {
#if ENABLE_LEGACY_INPUT_MANAGER
                return new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * (sensitivity * LegacyMouseLookScale);
#else
                return Vector2.zero;
#endif
            }

            public float HorizontalAxis
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return ReadKeyAxis(KeyCode.D, KeyCode.A);
#else
                    return 0f;
#endif
                }
            }

            public float ForwardAxis
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return ReadKeyAxis(KeyCode.W, KeyCode.S);
#else
                    return 0f;
#endif
                }
            }

            public float VerticalAxis
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return ReadKeyAxis(KeyCode.Space, KeyCode.LeftControl);
#else
                    return 0f;
#endif
                }
            }

            public bool IsFastHeld
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetKey(KeyCode.LeftShift);
#else
                    return false;
#endif
                }
            }

            public int ReadHotbarSelection(int maxCount)
            {
#if ENABLE_LEGACY_INPUT_MANAGER
                int shortcutCount = Mathf.Min(maxCount, 9);
                for (int index = 0; index < shortcutCount; index++)
                {
                    if (Input.GetKeyDown(KeyCode.Alpha1 + index))
                    {
                        return index;
                    }
                }
#endif
                return -1;
            }

            public float ScrollDelta
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.mouseScrollDelta.y;
#else
                    return 0f;
#endif
                }
            }

            public bool IsSavePressed
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetKeyDown(KeyCode.F5);
#else
                    return false;
#endif
                }
            }

            public bool IsLoadPressed
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetKeyDown(KeyCode.F9);
#else
                    return false;
#endif
                }
            }

            public bool IsBreakHeld
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetMouseButton(0);
#else
                    return false;
#endif
                }
            }

            public bool IsPlacePressed
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetMouseButtonDown(1);
#else
                    return false;
#endif
                }
            }

            public bool IsToggleCyclePressed
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetKeyDown(KeyCode.T);
#else
                    return false;
#endif
                }
            }

            public bool IsToggleMetricsPressed
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetKeyDown(KeyCode.F1);
#else
                    return false;
#endif
                }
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
}

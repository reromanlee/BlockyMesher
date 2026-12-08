using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    public interface IItemShowcaseInputBackend
    {
        bool IsOrbitHeld { get; }
        Vector2 ReadOrbitDelta(float sensitivity);
        float ScrollDelta { get; }
        bool IsToggleSpinPressed { get; }
        bool IsToggleLightingPressed { get; }
        bool IsDecreaseShadingPressed { get; }
        bool IsIncreaseShadingPressed { get; }
    }

    /// <summary>Dual-input facade defaulting to Legacy Input Manager and upgraded by the optional InputSystem bridge.</summary>
    public static class ItemShowcaseInput
    {
        private static readonly LegacyBackend DefaultBackend = new LegacyBackend();
        private static IItemShowcaseInputBackend _backend = DefaultBackend;

        public static IItemShowcaseInputBackend Current => _backend ?? DefaultBackend;

        public static void RegisterBackend(IItemShowcaseInputBackend backend)
        {
            _backend = backend ?? DefaultBackend;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnSubsystemRegistration()
        {
            _backend = DefaultBackend;
            DefaultBackend.Reset();
        }

        private sealed class LegacyBackend : IItemShowcaseInputBackend
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            private bool _wasOrbiting;
            private Vector3 _previousMousePosition;
#endif

            public void Reset()
            {
#if ENABLE_LEGACY_INPUT_MANAGER
                _wasOrbiting = false;
                _previousMousePosition = Vector3.zero;
#endif
            }

            public bool IsOrbitHeld
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);
#else
                    return false;
#endif
                }
            }

            public Vector2 ReadOrbitDelta(float sensitivity)
            {
#if ENABLE_LEGACY_INPUT_MANAGER
                Vector3 mousePosition = Input.mousePosition;
                bool isOrbiting = IsOrbitHeld;
                Vector2 delta = Vector2.zero;
                if (isOrbiting && _wasOrbiting)
                {
                    Vector3 pixelDelta = (mousePosition - _previousMousePosition) * sensitivity;
                    delta = new Vector2(pixelDelta.x, pixelDelta.y);
                }
                _wasOrbiting = isOrbiting;
                _previousMousePosition = mousePosition;
                return delta;
#else
                return Vector2.zero;
#endif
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

            public bool IsToggleSpinPressed
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetKeyDown(KeyCode.Space);
#else
                    return false;
#endif
                }
            }

            public bool IsToggleLightingPressed
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetKeyDown(KeyCode.L);
#else
                    return false;
#endif
                }
            }

            public bool IsDecreaseShadingPressed
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetKeyDown(KeyCode.Q);
#else
                    return false;
#endif
                }
            }

            public bool IsIncreaseShadingPressed
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetKeyDown(KeyCode.E);
#else
                    return false;
#endif
                }
            }
        }
    }
}

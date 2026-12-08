using UnityEngine;

namespace reromanlee.BlockyMesher.Samples
{
    public interface IRaftInputBackend
    {
        Vector3 PointerPosition { get; }
        bool IsAltHeld { get; }
        bool IsOrbitHeld { get; }
        Vector2 ReadOrbitDelta(float sensitivity);
        float ScrollDelta { get; }
        bool IsRemovePressed { get; }
        bool IsAddPressed { get; }
        bool IsSavePressed { get; }
        bool IsLaunchPressed { get; }
    }

    /// <summary>Dual-input facade defaulting to Legacy Input Manager and upgraded by the optional InputSystem bridge.</summary>
    public static class RaftInput
    {
        private static readonly LegacyBackend DefaultBackend = new LegacyBackend();
        private static IRaftInputBackend _backend = DefaultBackend;

        public static IRaftInputBackend Current => _backend ?? DefaultBackend;

        public static void RegisterBackend(IRaftInputBackend backend)
        {
            _backend = backend ?? DefaultBackend;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnSubsystemRegistration()
        {
            _backend = DefaultBackend;
            DefaultBackend.Reset();
        }

        private sealed class LegacyBackend : IRaftInputBackend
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

            public Vector3 PointerPosition
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.mousePosition;
#else
                    return Vector3.zero;
#endif
                }
            }

            public bool IsAltHeld
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
#else
                    return false;
#endif
                }
            }

            public bool IsOrbitHeld
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetMouseButton(2) || (Input.GetMouseButton(0) && IsAltHeld);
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

            public bool IsRemovePressed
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

            public bool IsAddPressed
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

            public bool IsSavePressed
            {
                get
                {
#if ENABLE_LEGACY_INPUT_MANAGER
                    return Input.GetKeyDown(KeyCode.S);
#else
                    return false;
#endif
                }
            }

            public bool IsLaunchPressed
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
        }
    }
}

using System.Threading;
using UnityEngine;

namespace reromanlee.BlockyMesher.Common.Lifecycle
{
    /// <summary>Captures the Unity main-thread ID across Domain Reload and Edit Mode transitions.</summary>
    internal static class UnityMainThread
    {
        private static int _threadId = -1;

        public static bool IsCurrent => Thread.CurrentThread.ManagedThreadId == Volatile.Read(ref _threadId);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void CaptureOnSubsystemRegistration()
        {
            Capture();
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void CaptureOnEditorLoad()
        {
            Capture();
        }
#endif

        private static void Capture()
        {
            Volatile.Write(ref _threadId, Thread.CurrentThread.ManagedThreadId);
        }
    }
}

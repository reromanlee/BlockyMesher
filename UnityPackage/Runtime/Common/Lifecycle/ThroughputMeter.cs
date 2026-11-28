using UnityEngine;

namespace reromanlee.BlockyMesher.Common.Lifecycle
{
    /// <summary>Measures per-second throughput of a monotonic counter over one-second windows.</summary>
    internal sealed class ThroughputMeter
    {
        private long _previousTotalCount;
        private float _windowStartSeconds;

        public float PerSecond { get; private set; }

        public void Sample(long totalCount)
        {
            float elapsedSeconds = Time.unscaledTime - _windowStartSeconds;
            if (elapsedSeconds < 1f)
            {
                return;
            }
            PerSecond = (totalCount - _previousTotalCount) / elapsedSeconds;
            _previousTotalCount = totalCount;
            _windowStartSeconds = Time.unscaledTime;
        }

        public void Reset()
        {
            _previousTotalCount = 0;
            _windowStartSeconds = Time.unscaledTime;
            PerSecond = 0f;
        }
    }
}

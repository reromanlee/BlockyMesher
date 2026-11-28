using System;
using System.Diagnostics;
using UnityEngine;

namespace reromanlee.BlockyMesher.Common.Lifecycle
{
    /// <summary>
    /// Tracks monotonic main-thread frame time across Begin/End intervals and rolling 1-second windows.
    /// </summary>
    internal sealed class FrameBudgetClock
    {
        private static readonly double MillisecondsPerTick = 1000.0 / Stopwatch.Frequency;

        private long _intervalStartTicks;
        private bool _isTiming;
        private double _currentFrameMilliseconds;
        private int _trackedFrameIndex = -1;
        private double _windowSumMilliseconds;
        private double _windowPeakMilliseconds;
        private int _windowFrameCount;
        private float _windowStartSeconds;

        public float AverageMilliseconds { get; private set; }
        public float PeakMilliseconds { get; private set; }
        public float LastFrameMilliseconds { get; private set; }

        public double CurrentMilliseconds => _currentFrameMilliseconds
            + (_isTiming ? (Stopwatch.GetTimestamp() - _intervalStartTicks) * MillisecondsPerTick : 0.0);

        public void Begin()
        {
            if (Time.frameCount != _trackedFrameIndex)
            {
                AdvanceFrame();
            }
            _intervalStartTicks = Stopwatch.GetTimestamp();
            _isTiming = true;
        }

        public void End()
        {
            if (!_isTiming)
            {
                return;
            }
            _currentFrameMilliseconds += (Stopwatch.GetTimestamp() - _intervalStartTicks) * MillisecondsPerTick;
            _isTiming = false;
        }

        private void AdvanceFrame()
        {
            if (_trackedFrameIndex >= 0)
            {
                LastFrameMilliseconds = (float)_currentFrameMilliseconds;
                _windowSumMilliseconds += _currentFrameMilliseconds;
                _windowPeakMilliseconds = Math.Max(_windowPeakMilliseconds, _currentFrameMilliseconds);
                _windowFrameCount++;
            }
            _trackedFrameIndex = Time.frameCount;
            _currentFrameMilliseconds = 0.0;

            if (Time.unscaledTime - _windowStartSeconds < 1f)
            {
                return;
            }
            AverageMilliseconds = _windowFrameCount > 0 ? (float)(_windowSumMilliseconds / _windowFrameCount) : 0f;
            PeakMilliseconds = (float)_windowPeakMilliseconds;
            _windowSumMilliseconds = 0.0;
            _windowPeakMilliseconds = 0.0;
            _windowFrameCount = 0;
            _windowStartSeconds = Time.unscaledTime;
        }
    }
}

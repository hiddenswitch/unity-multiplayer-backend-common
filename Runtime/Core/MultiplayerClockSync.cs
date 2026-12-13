using System;

namespace HiddenSwitch.MultiplayerBackend
{
    /// <summary>
    /// Shared client-to-server clock offset estimator used by both Colyseus clock.ping/pong
    /// and WebRTC signaling room heartbeats. Uses minimum-RTT filtering on early samples
    /// followed by bounded EWMA smoothing so asymmetric jitter spikes do not warp gameplay clocks.
    /// </summary>
    public sealed class MultiplayerClockSync
    {
        private readonly double _smoothingAlpha;
        private long _bestRttMs = long.MaxValue;
        private double _offsetMs;
        private long _roundTripMs;
        private int _samples;

        public MultiplayerClockSync(double smoothingAlpha = 0.2)
        {
            _smoothingAlpha = Math.Clamp(smoothingAlpha, 0.05, 1.0);
        }

        public int SampleCount => _samples;
        public long RoundTripMs => _roundTripMs;
        public long ClockOffsetMs => (long)Math.Round(_offsetMs);

        public void Reset()
        {
            _bestRttMs = long.MaxValue;
            _offsetMs = 0;
            _roundTripMs = 0;
            _samples = 0;
        }

        public void RecordSample(long clientSendMs, long serverTimeMs, long clientReceiveMs)
        {
            long rtt = Math.Max(0L, clientReceiveMs - clientSendMs);
            long midpoint = clientSendMs + (rtt / 2L);
            double candidateOffset = serverTimeMs - midpoint;

            _roundTripMs = rtt;
            if (_samples == 0)
            {
                _bestRttMs = rtt;
                _offsetMs = candidateOffset;
                _samples = 1;
                return;
            }

            _samples++;
            if (rtt <= _bestRttMs)
            {
                _bestRttMs = rtt;
                _offsetMs = (_offsetMs * (1.0 - Math.Max(_smoothingAlpha, 0.5))) + (candidateOffset * Math.Max(_smoothingAlpha, 0.5));
            }
            else if (rtt <= (_bestRttMs * 2L) + 40L)
            {
                _offsetMs = (_offsetMs * (1.0 - _smoothingAlpha)) + (candidateOffset * _smoothingAlpha);
            }
        }

        public long ServerTimeMs(long localNowMs) => localNowMs + ClockOffsetMs;
        public double ServerTimeSeconds(long localNowMs) => ServerTimeMs(localNowMs) / 1000.0;
    }
}

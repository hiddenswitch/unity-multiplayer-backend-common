using System;

namespace HiddenSwitch.MultiplayerBackend
{
    public sealed class MultiplayerReconnectPolicy
    {
        public int BaseDelayMs { get; }
        public int MaxDelayMs { get; }
        public int MaxAttempts { get; }

        public MultiplayerReconnectPolicy(int baseDelayMs = 500, int maxDelayMs = 8000, int maxAttempts = 8)
        {
            BaseDelayMs = Math.Max(50, baseDelayMs);
            MaxDelayMs = Math.Max(BaseDelayMs, maxDelayMs);
            MaxAttempts = Math.Max(1, maxAttempts);
        }

        public bool CanRetry(int attempt) => attempt >= 0 && attempt < MaxAttempts;

        public int NextDelayMs(int attempt, double jitter01 = 0.5)
        {
            int clampedAttempt = Math.Clamp(attempt, 0, 16);
            long exponential = (long)BaseDelayMs << Math.Min(clampedAttempt, 10);
            int capped = (int)Math.Min(MaxDelayMs, exponential);
            double jitterFactor = 0.85 + (Math.Clamp(jitter01, 0.0, 1.0) * 0.30);
            return Math.Max(BaseDelayMs, (int)Math.Round(capped * jitterFactor));
        }
    }
}

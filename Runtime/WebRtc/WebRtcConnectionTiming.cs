namespace HiddenSwitch.WebRtcTransport
{
    /// <summary>Leave room for heartbeat failure detection plus the full ICE recovery grace.</summary>
    public static class WebRtcConnectionTiming
    {
        public const ushort PeerPortBase = 16000;
        public const int MaxRoomPeers = 8;
        public const int HeartbeatDetectionMs = 5000;
        public const int RecoveryGraceMs = 10000;
        public const int DisconnectTimeoutMs = HeartbeatDetectionMs + RecoveryGraceMs;
    }
}

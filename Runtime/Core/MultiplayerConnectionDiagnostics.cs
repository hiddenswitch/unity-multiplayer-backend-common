using System;

namespace HiddenSwitch.MultiplayerBackend
{
    [Serializable]
    public sealed class MultiplayerConnectionDiagnostics
    {
        public int version = 1;
        public long sequence;
        public long clientTimeMs;
        public string connectionState = string.Empty;
        public string backend = string.Empty;
        public string endpoint = string.Empty;
        public string room = string.Empty;
        public string roomId = string.Empty;
        public string sessionId = string.Empty;
        public string playerId = string.Empty;
        public int playerCount;
        public string leaderPlayerId = string.Empty;
        public bool isLeader;
        public string state = string.Empty;
        public int reconnectAttempt;
        public int lastCloseCode;
        public long lastStateChangeUnixMs;
        public long roundTripMs;
        public long clockOffsetMs;

        public MultiplayerConnectionDiagnostics Copy() => (MultiplayerConnectionDiagnostics)MemberwiseClone();
    }
}

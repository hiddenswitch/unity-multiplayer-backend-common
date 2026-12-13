using System;

namespace HiddenSwitch.MultiplayerBackend
{
    [Serializable]
    public sealed class SignalingIceServer
    {
        public string[] urls;
        public string username;
        public string credential;
    }

    [Serializable]
    public sealed class SignalingIceConfig
    {
        public SignalingIceServer[] iceServers;
    }

    [Serializable]
    public class MultiplayerMemberView
    {
        public string id;
        public string name;
        public int slot;
        public int colorIndex;
        public int connectionAttempt;
        public bool ready;
        public bool connected;
        public float rtt;
        public string traceparent;
    }

    [Serializable]
    public class MultiplayerRoomRulesView
    {
        public bool ballCollision;
        public int afkGraceSeconds = 25;
        public int maxHoleSeconds = 90;
        public string courseId;
        public string[] holeScenes;
    }

    [Serializable]
    public class MultiplayerRoomView
    {
        public string code;
        public string hostId;
        public string ownerId;
        public string state;
        public string mode;
        public int capacity = 4;
        public int lobbyRevision;
        public int seed;
        public int matchEpoch;
        public long serverTimeMs;
        public bool recoveringMatch;
        public bool quickMatch;
        public MultiplayerRoomRulesView rules;
        public MultiplayerMemberView[] members;
    }
}

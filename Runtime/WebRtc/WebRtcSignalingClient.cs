using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using HiddenSwitch.MultiplayerBackend;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

namespace HiddenSwitch.WebRtcTransport
{
    /// <summary>
    /// Shared signaling, room membership, Quick Match queue, and WebRTC peer coordinator.
    /// In WebGL builds, delegates SSE + browser RTCPeerConnection management to $HsBrowserRtc.
    /// In Editor/Standalone builds, drives HTTP signaling directly and invokes custom native/loopback peer hooks.
    /// </summary>
    public sealed class WebRtcSignalingClient : MonoBehaviour
    {
        [Serializable]
        public sealed class GuestAuthResponse
        {
            public string id;
            public string token;
            public string name;
            public long serverTimeMs;
            public SignalingIceConfig ice;
        }

        [Serializable]
        public sealed class EventEnvelope
        {
            public long id;
            public string type;
            public string json;
            public Newtonsoft.Json.Linq.JToken data;

            public string PayloadJson => !string.IsNullOrEmpty(json)
                ? json
                : (data == null ? string.Empty : (data.Type == Newtonsoft.Json.Linq.JTokenType.String ? data.ToObject<string>() : data.ToString(Formatting.None)));
        }

        [Serializable]
        public sealed class PollResponse
        {
            public long serverTimeMs;
            public long nextCursor;
            public EventEnvelope[] events;
        }

        [Serializable]
        public sealed class SignalMessage
        {
            public string code;
            public int matchEpoch;
            public string from;
            public int fromSlot;
            public string to;
            public string kind;
            public string sdp;
            public string candidateJson;
        }

        public event Action<string> StatusChanged;
        public event Action<MultiplayerRoomView> RoomChanged;
        public event Action<MultiplayerRoomView> MatchStarted;
        public event Action<string> MatchEnded;
        public event Action<SignalMessage> NativeSignalReceived;
        public event Action<int> QueueSizeChanged;

        public MultiplayerClockSync Clock { get; } = new MultiplayerClockSync();
        public MultiplayerConnectionDiagnostics Diagnostics { get; } = new MultiplayerConnectionDiagnostics { backend = "webrtc" };

        public string ApiUrl { get; private set; }
        public string GuestId { get; private set; }
        public string GuestToken { get; private set; }
        public string DisplayName { get; private set; } = "Golfer";
        public bool Connected { get; private set; }
        public int QueueSize { get; private set; }
        public MultiplayerRoomView Room { get; private set; }
        public SignalingIceConfig IceConfig { get; private set; }

        public int LocalSlot
        {
            get
            {
                if (Room?.members == null || string.IsNullOrEmpty(GuestId)) return -1;
                foreach (var m in Room.members)
                    if (m != null && m.id == GuestId) return m.slot;
                return -1;
            }
        }

        public bool IsHost => Room != null && !string.IsNullOrEmpty(GuestId) && Room.hostId == GuestId;

        private bool _connecting;
        private long _cursor;
        private Coroutine _pollRoutine;
        private string _persistedGuestSecret;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void HsRtc_Connect(string gameObjectName, string apiUrl, string displayName, string persistedGuestSecret);
        [DllImport("__Internal")] private static extern void HsRtc_Command(string path, string jsonBody);
        [DllImport("__Internal")] private static extern void HsRtc_Disconnect();
#endif

        public void Connect(string apiUrl, string displayName = "Golfer", string persistedGuestSecret = null)
        {
            if (Connected || _connecting) return;
            ApiUrl = (apiUrl ?? string.Empty).TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(displayName)) DisplayName = displayName.Trim();
            _persistedGuestSecret = persistedGuestSecret ?? PlayerPrefs.GetString("HsMultiplayer.GuestSecret", string.Empty);
            if (string.IsNullOrEmpty(_persistedGuestSecret))
            {
                _persistedGuestSecret = Guid.NewGuid().ToString("N");
                PlayerPrefs.SetString("HsMultiplayer.GuestSecret", _persistedGuestSecret);
            }

            _connecting = true;
            Diagnostics.endpoint = ApiUrl;
            UpdateDiagnosticsState("connecting", "connecting");
            StatusChanged?.Invoke("Connecting…");

#if UNITY_WEBGL && !UNITY_EDITOR
            HsRtc_Connect(gameObject.name, ApiUrl, DisplayName, _persistedGuestSecret);
#else
            StartCoroutine(ConnectHttpRoutine());
#endif
        }

        public void Disconnect()
        {
            _connecting = false;
            Connected = false;
            Room = null;
            QueueSize = 0;
            if (_pollRoutine != null)
            {
                StopCoroutine(_pollRoutine);
                _pollRoutine = null;
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            HsRtc_Disconnect();
#endif
            UpdateDiagnosticsState("disconnected", "idle");
            RoomChanged?.Invoke(null);
        }

        public void SendCommand(string path, object payload)
        {
            string json = payload == null ? "{}" : JsonConvert.SerializeObject(payload);
#if UNITY_WEBGL && !UNITY_EDITOR
            HsRtc_Command(path, json);
#else
            StartCoroutine(PostCommandRoutine(path, json));
#endif
        }

        // Invoked by WebGL $HsBrowserRtc via SendMessage(gameObject.name, "OnBrowserSignalingEvent", json)
        public void OnBrowserSignalingEvent(string envelopeJson)
        {
            if (string.IsNullOrEmpty(envelopeJson)) return;
            var env = JsonConvert.DeserializeObject<EventEnvelope>(envelopeJson);
            if (env != null) DispatchEvent(env);
        }

        private void DispatchEvent(EventEnvelope env)
        {
            string payloadJson = env.PayloadJson;
            switch (env.type)
            {
                case "guest":
                    var auth = JsonConvert.DeserializeObject<GuestAuthResponse>(payloadJson);
                    if (auth != null)
                    {
                        GuestId = auth.id;
                        GuestToken = auth.token;
                        if (!string.IsNullOrEmpty(auth.name)) DisplayName = auth.name;
                        IceConfig = auth.ice;
                        _connecting = false;
                        Connected = true;
                        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        if (auth.serverTimeMs > 0) Clock.RecordSample(now, auth.serverTimeMs, now);
                        Diagnostics.playerId = GuestId;
                        UpdateDiagnosticsState("connected", "lobby");
                        StatusChanged?.Invoke(string.Empty);
                    }
                    break;
                case "room":
                case "start":
                    var room = string.IsNullOrEmpty(payloadJson) || payloadJson == "null"
                        ? null
                        : JsonConvert.DeserializeObject<MultiplayerRoomView>(payloadJson);
                    Room = room;
                    if (room != null)
                    {
                        QueueSize = 0;
                        QueueSizeChanged?.Invoke(0);
                        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        if (room.serverTimeMs > 0) Clock.RecordSample(now, room.serverTimeMs, now);
                        Diagnostics.room = room.code ?? string.Empty;
                        Diagnostics.roomId = room.code ?? string.Empty;
                        Diagnostics.playerCount = room.members?.Length ?? 0;
                        Diagnostics.leaderPlayerId = room.hostId ?? string.Empty;
                        Diagnostics.isLeader = IsHost;
                        UpdateDiagnosticsState("connected", room.state ?? "lobby");
                    }
                    RoomChanged?.Invoke(room);
                    if (env.type == "start" && room != null)
                        MatchStarted?.Invoke(room);
                    break;
                case "queue":
                    var q = JsonConvert.DeserializeObject<Dictionary<string, int>>(payloadJson);
                    QueueSize = q != null && q.TryGetValue("size", out int sz) ? sz : 0;
                    QueueSizeChanged?.Invoke(QueueSize);
                    break;
                case "signal":
                    var sig = JsonConvert.DeserializeObject<SignalMessage>(payloadJson);
                    if (sig != null) NativeSignalReceived?.Invoke(sig);
                    break;
                case "ended":
                    Room = null;
                    UpdateDiagnosticsState("connected", "ended");
                    RoomChanged?.Invoke(null);
                    MatchEnded?.Invoke(string.IsNullOrEmpty(payloadJson) ? "ended" : payloadJson);
                    break;
                case "status":
                case "error":
                    StatusChanged?.Invoke(payloadJson ?? string.Empty);
                    break;
            }
        }

        private IEnumerator ConnectHttpRoutine()
        {
            long sendMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string body = JsonConvert.SerializeObject(new
            {
                name = DisplayName,
                secret = _persistedGuestSecret
            });
            using var req = BuildJsonPost($"{ApiUrl}/guest", body, null);
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                _connecting = false;
                UpdateDiagnosticsState("error", "auth_failed");
                StatusChanged?.Invoke($"Connection failed: {req.error}");
                yield break;
            }

            long recvMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var auth = JsonConvert.DeserializeObject<GuestAuthResponse>(req.downloadHandler.text);
            GuestId = auth.id;
            GuestToken = auth.token;
            IceConfig = auth.ice;
            if (auth.serverTimeMs > 0) Clock.RecordSample(sendMs, auth.serverTimeMs, recvMs);
            _connecting = false;
            Connected = true;
            Diagnostics.playerId = GuestId;
            UpdateDiagnosticsState("connected", "lobby");
            StatusChanged?.Invoke(string.Empty);
            _pollRoutine = StartCoroutine(PollEventsRoutine());
        }

        private IEnumerator PollEventsRoutine()
        {
            var wait = new WaitForSecondsRealtime(0.15f);
            while (Connected)
            {
                long sendMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                using var req = UnityWebRequest.Get($"{ApiUrl}/poll?cursor={_cursor}");
                req.SetRequestHeader("Authorization", $"Bearer {GuestToken}");
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    long recvMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    var poll = JsonConvert.DeserializeObject<PollResponse>(req.downloadHandler.text);
                    if (poll != null)
                    {
                        if (poll.serverTimeMs > 0) Clock.RecordSample(sendMs, poll.serverTimeMs, recvMs);
                        _cursor = poll.nextCursor;
                        if (poll.events != null)
                        {
                            foreach (var ev in poll.events)
                                DispatchEvent(ev);
                        }
                    }
                }
                yield return wait;
            }
        }

        private IEnumerator PostCommandRoutine(string path, string json)
        {
            if (string.IsNullOrEmpty(ApiUrl)) yield break;
            using var req = BuildJsonPost($"{ApiUrl}{path}", json, GuestToken);
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                StatusChanged?.Invoke(req.downloadHandler?.text ?? req.error);
            }
        }

        private static UnityWebRequest BuildJsonPost(string url, string json, string bearerToken)
        {
            var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
            byte[] bytes = Encoding.UTF8.GetBytes(json ?? "{}");
            req.uploadHandler = new UploadHandlerRaw(bytes);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            if (!string.IsNullOrEmpty(bearerToken))
                req.SetRequestHeader("Authorization", $"Bearer {bearerToken}");
            return req;
        }

        private void UpdateDiagnosticsState(string connectionState, string state)
        {
            Diagnostics.connectionState = connectionState;
            Diagnostics.state = state;
            Diagnostics.roundTripMs = Clock.RoundTripMs;
            Diagnostics.clockOffsetMs = Clock.ClockOffsetMs;
            Diagnostics.lastStateChangeUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            MultiplayerDiagnosticPublisher.Publish(Diagnostics);
        }
    }
}

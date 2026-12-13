using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Colyseus;
using Colyseus.Schema;

namespace HiddenSwitch.MultiplayerBackend.Colyseus
{
    /// <summary>
    /// Game-agnostic Colyseus room session extracted from Dinky Diner.
    /// Owns connection lifecycle, focus/menu policy, room switching, clock.ping/clock.pong sync,
    /// reconnect retention, and diagnostic publishing. Compiled only when io.colyseus.sdk >= 0.17.0 is present.
    /// </summary>
    public abstract class ColyseusSessionBase<TRoomState> : IDisposable where TRoomState : Schema
    {
        [Serializable]
        public sealed class ClockPingMessage
        {
            public long clientSendMs;
        }

        [Serializable]
        public sealed class ClockPongMessage
        {
            public long clientSendMs;
            public long serverTimeMs;
        }

        private readonly string _endpoint;
        private readonly string _roomType;
        private Client _client;
        private Room<TRoomState> _room;
        private bool _connecting;
        private bool _disposed;
        private bool _applicationFocused = true;
        private bool _onMenuScreen = true;

        public MultiplayerClockSync Clock { get; } = new MultiplayerClockSync();
        public MultiplayerReconnectPolicy ReconnectPolicy { get; } = new MultiplayerReconnectPolicy();
        public MultiplayerConnectionDiagnostics Diagnostics { get; } = new MultiplayerConnectionDiagnostics
        {
            backend = "colyseus",
            connectionState = "disconnected",
            state = "idle"
        };

        public string UserId { get; private set; }
        public string RoomName { get; private set; } = "public";
        public Room<TRoomState> ActiveRoom => _room;
        public bool IsInRoom => _room != null;
        public double ServerTimeSeconds => Clock.ServerTimeSeconds(NowMs());

        protected ColyseusSessionBase(string endpoint, string roomType)
        {
            _endpoint = string.IsNullOrWhiteSpace(endpoint) ? throw new ArgumentException("Endpoint is required.", nameof(endpoint)) : endpoint.Trim();
            _roomType = string.IsNullOrWhiteSpace(roomType) ? throw new ArgumentException("Room type is required.", nameof(roomType)) : roomType.Trim();
            Diagnostics.endpoint = _endpoint;
        }

        public void Configure(string userId, string roomName = "public")
        {
            UserId = userId;
            SetRoom(roomName);
            Diagnostics.playerId = userId ?? string.Empty;
        }

        public void SetRoom(string roomName)
        {
            RoomName = string.IsNullOrWhiteSpace(roomName) ? "public" : roomName.Trim();
            Diagnostics.room = RoomName;
        }

        public void SetApplicationFocused(bool focused)
        {
            _applicationFocused = focused;
            if (focused) EnsureConnected(connectWhileOnMenu: false);
        }

        public void SetOnMenuScreen(bool onMenuScreen) => _onMenuScreen = onMenuScreen;

        public void EnsureConnected(bool connectWhileOnMenu)
        {
            if (_disposed || _connecting || IsInRoom || !_applicationFocused || (!connectWhileOnMenu && _onMenuScreen))
                return;
            _ = ConnectAsync();
        }

        public async Task SwitchRoomAsync(string roomName)
        {
            await LeaveAsync();
            SetRoom(roomName);
            await ConnectAsync();
        }

        public async Task LeaveAsync()
        {
            var room = _room;
            _room = null;
            if (room != null)
            {
                try { await room.Leave(true); } catch { }
            }
            PublishDiagnostics("disconnected", "idle");
            OnRoomReset();
        }

        protected virtual Dictionary<string, object> BuildJoinOptions()
        {
            return new Dictionary<string, object>
            {
                ["userId"] = UserId ?? string.Empty,
                ["roomKey"] = RoomName ?? "public",
                ["protocolVersion"] = 1
            };
        }

        protected abstract void RegisterRoomHandlers(Room<TRoomState> room);
        protected abstract void OnRoomReset();

        public async Task SendClockPingAsync()
        {
            if (_room == null) return;
            await _room.Send("clock.ping", new ClockPingMessage { clientSendMs = NowMs() });
        }

        private async Task ConnectAsync()
        {
            if (_disposed || _connecting || IsInRoom) return;
            _connecting = true;
            PublishDiagnostics("connecting", "joining");
            try
            {
                _client ??= new Client(_endpoint);
                var room = await _client.JoinOrCreate<TRoomState>(_roomType, BuildJoinOptions());
                if (_disposed)
                {
                    await room.Leave(true);
                    return;
                }

                _room = room;
                Diagnostics.roomId = room.RoomId ?? string.Empty;
                Diagnostics.sessionId = room.SessionId ?? string.Empty;
                Diagnostics.reconnectAttempt = 0;

                room.OnMessage<ClockPongMessage>("clock.pong", pong =>
                {
                    if (pong != null)
                    {
                        Clock.RecordSample(pong.clientSendMs, pong.serverTimeMs, NowMs());
                        Diagnostics.roundTripMs = Clock.RoundTripMs;
                        Diagnostics.clockOffsetMs = Clock.ClockOffsetMs;
                    }
                });

                room.OnLeave += code =>
                {
                    Diagnostics.lastCloseCode = code;
                    _room = null;
                    PublishDiagnostics("disconnected", "left");
                    OnRoomReset();
                };

                RegisterRoomHandlers(room);
                PublishDiagnostics("connected", "in_room");
                await SendClockPingAsync();
            }
            catch
            {
                Diagnostics.reconnectAttempt++;
                PublishDiagnostics("error", "connect_failed");
            }
            finally
            {
                _connecting = false;
            }
        }

        protected void PublishDiagnostics(string connectionState, string state)
        {
            Diagnostics.connectionState = connectionState;
            Diagnostics.state = state;
            Diagnostics.roundTripMs = Clock.RoundTripMs;
            Diagnostics.clockOffsetMs = Clock.ClockOffsetMs;
            Diagnostics.lastStateChangeUnixMs = NowMs();
            MultiplayerDiagnosticPublisher.Publish(Diagnostics);
        }

        protected static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _ = LeaveAsync();
        }
    }
}

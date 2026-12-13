# com.hiddenswitch.multiplayer-backend-common

Shared multiplayer transport, signaling, clock synchronization, room code validation, and diagnostics primitives extracted from **Propaganda Tennis** (`games-tennis-academy`) and **Dinky Diner** (`games-dinkydiner`).

## Conditional Assemblies

| Assembly | Compiled When | Purpose |
| :--- | :--- | :--- |
| `HiddenSwitch.MultiplayerBackend.Core` | Always | Room codes (4-letter Tennis/MiniGolf & 8-char Crockford), EWMA/min-RTT `MultiplayerClockSync`, `MultiplayerReconnectPolicy`, `MultiplayerConnectionDiagnostics`, and `MultiplayerDiagnosticPublisher`. |
| `HiddenSwitch.MultiplayerBackend.WebRtc` | `com.unity.netcode >= 1.0.0` & `com.unity.transport >= 2.0.0` (`HIDDENSWITCH_NETCODE`, `HIDDENSWITCH_TRANSPORT`) | `IWebRtcDatagramBackend`, `WebRtcDriverConstructor`, `WebRtcNetworkInterface`, `LoopbackWebRtcDatagramBackend` (2–8 peer in-memory test mesh), `BrowserRtcDatagramBackend`, and HTTP/SSE `WebRtcSignalingClient`. |
| `HiddenSwitch.MultiplayerBackend.UnityWebRtc` | Above + `com.unity.webrtc >= 3.0.0` (`HIDDENSWITCH_UNITY_WEBRTC`) | Native `UnityWebRtcDatagramBackend` and `UnityWebRtcPeerMesh` for Editor and Standalone players. |
| `HiddenSwitch.MultiplayerBackend.Colyseus` | `io.colyseus.sdk >= 0.17.0` (`HIDDENSWITCH_COLYSEUS`) | Generic `ColyseusSessionBase<TState>` owning reconnect retention, focus/menu policy, `clock.ping`/`clock.pong` sync, correlated requests, and diagnostic publishing. |

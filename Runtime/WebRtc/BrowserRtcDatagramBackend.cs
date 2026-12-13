using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Networking.Transport;

namespace HiddenSwitch.WebRtcTransport
{
    /// <summary>
    /// Pairs a host's ServerWorld WebRTC backend (talking to remote browser/native peers 0..7)
    /// with an in-memory local ClientWorld backend (LocalHostClientSlot = 64) so host and guest
    /// clients share 100% identical Netcode ClientWorld replication and RPC code.
    /// </summary>
    public sealed unsafe class HostSplitWebRtcBackend : IDisposable
    {
        public const int LocalHostClientSlot = 64;
        private readonly object _gate = new object();
        private readonly IWebRtcDatagramBackend _remotePeersBackend;
        private readonly Queue<byte[]> _toServerFromLocalClient = new Queue<byte[]>();
        private readonly Queue<byte[]> _toLocalClientFromServer = new Queue<byte[]>();
        private readonly NetworkEndpoint _hostEndpoint;
        private readonly NetworkEndpoint _localClientEndpoint;
        private bool _disposed;

        public IWebRtcDatagramBackend ServerBackend { get; }
        public IWebRtcDatagramBackend LocalClientBackend { get; }

        public HostSplitWebRtcBackend(int hostSlot, IWebRtcDatagramBackend remotePeersBackend)
        {
            _remotePeersBackend = remotePeersBackend ?? throw new ArgumentNullException(nameof(remotePeersBackend));
            _hostEndpoint = WebRtcNetworkInterface.SlotEndpoint(hostSlot);
            _localClientEndpoint = WebRtcNetworkInterface.SlotEndpoint(LocalHostClientSlot);
            ServerBackend = new ServerSide(this);
            LocalClientBackend = new LocalClientSide(this);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _toServerFromLocalClient.Clear();
                _toLocalClientFromServer.Clear();
            }
            _remotePeersBackend.Dispose();
        }

        private sealed class ServerSide : IWebRtcDatagramBackend
        {
            private readonly HostSplitWebRtcBackend _owner;
            public ServerSide(HostSplitWebRtcBackend owner) => _owner = owner;
            public NetworkEndpoint LocalEndpoint => _owner._hostEndpoint;

            public int Receive(byte* destination, int capacity, out NetworkEndpoint remote)
            {
                lock (_owner._gate)
                {
                    if (_owner._disposed) { remote = default; return 0; }
                    if (_owner._toServerFromLocalClient.Count > 0)
                    {
                        var payload = _owner._toServerFromLocalClient.Dequeue();
                        remote = _owner._localClientEndpoint;
                        if (payload.Length > capacity) return -1;
                        payload.AsSpan().CopyTo(new Span<byte>(destination, capacity));
                        return payload.Length;
                    }
                }
                return _owner._remotePeersBackend.Receive(destination, capacity, out remote);
            }

            public bool Send(NetworkEndpoint remote, byte* data, int length)
            {
                if (length < 1 || length > WebRtcNetworkInterface.MaximumDatagramBytes) return false;
                if (remote == _owner._localClientEndpoint)
                {
                    lock (_owner._gate)
                    {
                        if (_owner._disposed) return false;
                        if (_owner._toLocalClientFromServer.Count >= 512)
                            _owner._toLocalClientFromServer.Dequeue();
                        var copy = new byte[length];
                        new ReadOnlySpan<byte>(data, length).CopyTo(copy);
                        _owner._toLocalClientFromServer.Enqueue(copy);
                        return true;
                    }
                }
                return _owner._remotePeersBackend.Send(remote, data, length);
            }

            public void Dispose() => _owner.Dispose();
        }

        private sealed class LocalClientSide : IWebRtcDatagramBackend
        {
            private readonly HostSplitWebRtcBackend _owner;
            public LocalClientSide(HostSplitWebRtcBackend owner) => _owner = owner;
            public NetworkEndpoint LocalEndpoint => _owner._localClientEndpoint;

            public int Receive(byte* destination, int capacity, out NetworkEndpoint remote)
            {
                lock (_owner._gate)
                {
                    remote = default;
                    if (_owner._disposed || _owner._toLocalClientFromServer.Count == 0) return 0;
                    var payload = _owner._toLocalClientFromServer.Dequeue();
                    remote = _owner._hostEndpoint;
                    if (payload.Length > capacity) return -1;
                    payload.AsSpan().CopyTo(new Span<byte>(destination, capacity));
                    return payload.Length;
                }
            }

            public bool Send(NetworkEndpoint remote, byte* data, int length)
            {
                if (length < 1 || length > WebRtcNetworkInterface.MaximumDatagramBytes || remote != _owner._hostEndpoint)
                    return false;
                lock (_owner._gate)
                {
                    if (_owner._disposed) return false;
                    if (_owner._toServerFromLocalClient.Count >= 512)
                        _owner._toServerFromLocalClient.Dequeue();
                    var copy = new byte[length];
                    new ReadOnlySpan<byte>(data, length).CopyTo(copy);
                    _owner._toServerFromLocalClient.Enqueue(copy);
                    return true;
                }
            }

            public void Dispose() { }
        }
    }

    /// <summary>
    /// Browser WebGL RTCPeerConnection datagram backend supporting 2-8 peers via MultiplayerBackendCommon.jslib.
    /// </summary>
    public sealed unsafe class BrowserRtcDatagramBackend : IWebRtcDatagramBackend
    {
        public NetworkEndpoint LocalEndpoint { get; }

        public BrowserRtcDatagramBackend(int localSlot)
        {
            LocalEndpoint = WebRtcNetworkInterface.SlotEndpoint(localSlot);
#if UNITY_WEBGL && !UNITY_EDITOR
            HsRtc_DatagramsOpen();
#endif
        }

        public int Receive(byte* destination, int capacity, out NetworkEndpoint remote)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            int slot = -1;
            int length = HsRtc_DatagramReceive(destination, capacity, &slot);
            remote = length > 0 ? WebRtcNetworkInterface.SlotEndpoint(slot) : default;
            return length;
#else
            remote = default;
            return 0;
#endif
        }

        public bool Send(NetworkEndpoint remote, byte* data, int length)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            int slot = WebRtcNetworkInterface.EndpointSlot(remote);
            bool reliable = WebRtcNetworkInterface.UsesReliableChannel(new ReadOnlySpan<byte>(data, length));
            return HsRtc_DatagramSend(slot, data, length, reliable ? 1 : 0) != 0;
#else
            return false;
#endif
        }

        public void Dispose()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            HsRtc_DatagramsClose();
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void HsRtc_DatagramsOpen();
        [DllImport("__Internal")] private static extern void HsRtc_DatagramsClose();
        [DllImport("__Internal")] private static extern int HsRtc_DatagramReceive(byte* destination, int capacity, int* remoteSlot);
        [DllImport("__Internal")] private static extern int HsRtc_DatagramSend(int remoteSlot, byte* data, int length, int reliable);
#endif
    }
}

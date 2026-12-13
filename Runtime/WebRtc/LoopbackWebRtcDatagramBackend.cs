using System;
using System.Collections.Generic;
using Unity.Networking.Transport;

namespace HiddenSwitch.WebRtcTransport
{
    /// <summary>
    /// In-memory virtual WebRTC peer mesh supporting 2-8 endpoints for deterministic
    /// single-process Netcode for Entities ServerWorld + multi-ClientWorld tests and host local-client loopback.
    /// </summary>
    public sealed class LoopbackWebRtcHub : IDisposable
    {
        internal readonly object Gate = new object();
        internal readonly Dictionary<NetworkEndpoint, LoopbackWebRtcDatagramBackend> Endpoints =
            new Dictionary<NetworkEndpoint, LoopbackWebRtcDatagramBackend>();
        private bool _disposed;

        public IWebRtcDatagramBackend CreatePeer(int slot)
        {
            var endpoint = WebRtcNetworkInterface.SlotEndpoint(slot);
            return CreatePeer(endpoint);
        }

        public IWebRtcDatagramBackend CreatePeer(NetworkEndpoint endpoint)
        {
            lock (Gate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(LoopbackWebRtcHub));
                if (Endpoints.ContainsKey(endpoint))
                    throw new InvalidOperationException($"Endpoint {endpoint} is already registered in LoopbackWebRtcHub.");
                var peer = new LoopbackWebRtcDatagramBackend(this, endpoint);
                Endpoints[endpoint] = peer;
                return peer;
            }
        }

        internal void Unregister(NetworkEndpoint endpoint)
        {
            lock (Gate)
            {
                Endpoints.Remove(endpoint);
            }
        }

        public void Dispose()
        {
            List<LoopbackWebRtcDatagramBackend> snapshot;
            lock (Gate)
            {
                if (_disposed) return;
                _disposed = true;
                snapshot = new List<LoopbackWebRtcDatagramBackend>(Endpoints.Values);
                Endpoints.Clear();
            }
            foreach (var peer in snapshot)
                peer.Dispose();
        }
    }

    public sealed unsafe class LoopbackWebRtcDatagramBackend : IWebRtcDatagramBackend
    {
        private const int MaxBufferedPackets = 512;
        private readonly LoopbackWebRtcHub _hub;
        private readonly Queue<(NetworkEndpoint Remote, byte[] Payload)> _inbox =
            new Queue<(NetworkEndpoint Remote, byte[] Payload)>();
        private bool _disposed;

        public NetworkEndpoint LocalEndpoint { get; }

        internal LoopbackWebRtcDatagramBackend(LoopbackWebRtcHub hub, NetworkEndpoint localEndpoint)
        {
            _hub = hub;
            LocalEndpoint = localEndpoint;
        }

        public int Receive(byte* destination, int capacity, out NetworkEndpoint remote)
        {
            lock (_hub.Gate)
            {
                remote = default;
                if (_disposed || _inbox.Count == 0) return 0;
                var item = _inbox.Dequeue();
                remote = item.Remote;
                if (item.Payload.Length > capacity) return -1;
                item.Payload.AsSpan().CopyTo(new Span<byte>(destination, capacity));
                return item.Payload.Length;
            }
        }

        public bool Send(NetworkEndpoint remote, byte* data, int length)
        {
            if (length < 1 || length > WebRtcNetworkInterface.MaximumDatagramBytes) return false;
            lock (_hub.Gate)
            {
                if (_disposed || !_hub.Endpoints.TryGetValue(remote, out var target) || target._disposed)
                    return false;
                if (target._inbox.Count >= MaxBufferedPackets)
                    target._inbox.Dequeue();
                var copy = new byte[length];
                new ReadOnlySpan<byte>(data, length).CopyTo(copy);
                target._inbox.Enqueue((LocalEndpoint, copy));
                return true;
            }
        }

        public void Dispose()
        {
            lock (_hub.Gate)
            {
                if (_disposed) return;
                _disposed = true;
                _inbox.Clear();
            }
            _hub.Unregister(LocalEndpoint);
        }
    }
}

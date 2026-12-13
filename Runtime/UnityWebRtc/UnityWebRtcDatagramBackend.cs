using System;
using System.Collections.Generic;
using Unity.Networking.Transport;
using Unity.WebRTC;

namespace HiddenSwitch.WebRtcTransport
{
    /// <summary>
    /// Native Unity.WebRTC adapter for Editor and Standalone players.
    /// Compiled only when com.unity.webrtc >= 3.0.0, com.unity.netcode, and com.unity.transport are installed.
    /// Supports 2-8 dynamic peer endpoints with separate reliable (control) and unordered (fast) channels.
    /// </summary>
    public sealed unsafe class UnityWebRtcDatagramBackend : IWebRtcDatagramBackend
    {
        private const int MaximumQueuedBytes = 16384;
        private const int MaximumReceivedDatagrams = 512;

        private readonly object _gate = new object();
        private readonly Dictionary<NetworkEndpoint, Binding> _channels = new Dictionary<NetworkEndpoint, Binding>();
        private readonly Queue<Datagram> _received = new Queue<Datagram>();
        private bool _disposed;

        private struct Datagram
        {
            public NetworkEndpoint Remote;
            public byte[] Bytes;
        }

        private sealed class Binding
        {
            public RTCDataChannel FastChannel;
            public RTCDataChannel ControlChannel;
            public DelegateOnMessage FastHandler;
            public DelegateOnMessage ControlHandler;
        }

        public NetworkEndpoint LocalEndpoint { get; }

        public UnityWebRtcDatagramBackend(NetworkEndpoint localEndpoint) => LocalEndpoint = localEndpoint;

        public void AddPeer(NetworkEndpoint endpoint, RTCDataChannel fastChannel, RTCDataChannel controlChannel = null)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UnityWebRtcDatagramBackend));
            if (fastChannel == null && controlChannel == null)
                throw new ArgumentNullException(nameof(fastChannel));

            RemovePeer(endpoint);
            var binding = new Binding
            {
                FastChannel = fastChannel ?? controlChannel,
                ControlChannel = controlChannel ?? fastChannel
            };

            DelegateOnMessage MakeHandler() => bytes =>
            {
                if (bytes == null || bytes.Length == 0 || bytes.Length > WebRtcNetworkInterface.MaximumDatagramBytes)
                    return;
                lock (_gate)
                {
                    if (_disposed) return;
                    if (_received.Count >= MaximumReceivedDatagrams) _received.Dequeue();
                    _received.Enqueue(new Datagram { Remote = endpoint, Bytes = (byte[])bytes.Clone() });
                }
            };

            if (fastChannel != null)
            {
                binding.FastHandler = MakeHandler();
                fastChannel.OnMessage += binding.FastHandler;
            }
            if (controlChannel != null && controlChannel != fastChannel)
            {
                binding.ControlHandler = MakeHandler();
                controlChannel.OnMessage += binding.ControlHandler;
            }
            _channels[endpoint] = binding;
        }

        public void RemovePeer(NetworkEndpoint endpoint)
        {
            if (!_channels.TryGetValue(endpoint, out var binding)) return;
            if (binding.FastChannel != null && binding.FastHandler != null)
                binding.FastChannel.OnMessage -= binding.FastHandler;
            if (binding.ControlChannel != null && binding.ControlHandler != null)
                binding.ControlChannel.OnMessage -= binding.ControlHandler;
            _channels.Remove(endpoint);
        }

        public int Receive(byte* destination, int capacity, out NetworkEndpoint remote)
        {
            lock (_gate)
            {
                remote = default;
                if (_received.Count == 0) return 0;
                var datagram = _received.Dequeue();
                remote = datagram.Remote;
                if (datagram.Bytes.Length > capacity) return -1;
                datagram.Bytes.AsSpan().CopyTo(new Span<byte>(destination, capacity));
                return datagram.Bytes.Length;
            }
        }

        public bool Send(NetworkEndpoint remote, byte* data, int length)
        {
            if (_disposed || length < 1 || length > WebRtcNetworkInterface.MaximumDatagramBytes ||
                !_channels.TryGetValue(remote, out var binding))
            {
                return false;
            }

            try
            {
                bool reliable = WebRtcNetworkInterface.UsesReliableChannel(new ReadOnlySpan<byte>(data, length));
                var channel = reliable ? binding.ControlChannel : binding.FastChannel;
                if ((channel == null || channel.ReadyState != RTCDataChannelState.Open) && binding.ControlChannel != null)
                    channel = binding.ControlChannel;
                if (channel == null || channel.ReadyState != RTCDataChannelState.Open ||
                    channel.BufferedAmount + (ulong)length > MaximumQueuedBytes)
                {
                    return false;
                }
                channel.Send(data, length);
                return true;
            }
            catch (ObjectDisposedException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _received.Clear();
            }
            foreach (var ep in new List<NetworkEndpoint>(_channels.Keys))
                RemovePeer(ep);
        }
    }
}

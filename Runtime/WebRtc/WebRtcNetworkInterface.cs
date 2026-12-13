using System;
using Unity.Jobs;
using Unity.Networking.Transport;

namespace HiddenSwitch.WebRtcTransport
{
    /// <summary>
    /// Unity Transport socket adapter for browser or native WebRTC data channels.
    /// Browser APIs run on the main thread; only bounded packet copy and channel send occur here.
    /// UTP owns framing, reliability, fragmentation, simulation, and connection state.
    /// </summary>
    public sealed unsafe class WebRtcNetworkInterface : INetworkInterface
    {
        public const int MaximumDatagramBytes = 1400;
        private readonly IWebRtcDatagramBackend _backend;
        private readonly byte[] _receiveBuffer = new byte[MaximumDatagramBytes];
        private bool _disposed;

        public int DroppedDatagrams { get; private set; }
        public NetworkEndpoint LocalEndpoint => _backend.LocalEndpoint;

        public WebRtcNetworkInterface(IWebRtcDatagramBackend backend)
            => _backend = backend ?? throw new ArgumentNullException(nameof(backend));

        public static NetworkEndpoint SlotEndpoint(int slot)
            => NetworkEndpoint.LoopbackIpv6.WithPort((ushort)(WebRtcConnectionTiming.PeerPortBase + slot));

        public static int EndpointSlot(NetworkEndpoint endpoint)
            => endpoint.Port - WebRtcConnectionTiming.PeerPortBase;

        // UTP 6.6 SimpleConnectionLayer data starts with message type (1) + 8-byte token, then TopLayer pipeline ID.
        // WebRtcDriverConstructor registers unreliable (1), reliable (2), then unreliableFragmented (3).
        public static bool UsesReliableChannel(ReadOnlySpan<byte> datagram)
        {
            const int pipelineOffset = 9;
            const byte dataMessage = 1;
            const byte reliablePipeline = 2;
            return datagram.Length > pipelineOffset &&
                   datagram[0] == dataMessage &&
                   datagram[pipelineOffset] == reliablePipeline;
        }

        public int Initialize(ref NetworkSettings settings, ref int packetPadding) => 0;
        public int Bind(NetworkEndpoint endpoint) => endpoint.Port == 0 || endpoint == LocalEndpoint ? 0 : -1;
        public int Listen() => 0;

        public JobHandle ScheduleReceive(ref ReceiveJobArguments arguments, JobHandle dependency)
        {
            dependency.Complete();
            fixed (byte* destination = _receiveBuffer)
            {
                for (int i = 0; i < arguments.ReceiveQueue.Capacity; i++)
                {
                    int length = _backend.Receive(destination, _receiveBuffer.Length, out var remote);
                    if (length == 0) break;
                    if (length < 0 || length > _receiveBuffer.Length) { DroppedDatagrams++; continue; }
                    if (!arguments.ReceiveQueue.EnqueuePacket(out var packet)) { DroppedDatagrams++; break; }
                    if (length > packet.BytesAvailableAtEnd) { packet.Drop(); DroppedDatagrams++; continue; }
                    packet.EndpointRef = remote;
                    packet.AppendToPayload(destination, length);
                }
            }
            return default;
        }

        public JobHandle ScheduleSend(ref SendJobArguments arguments, JobHandle dependency)
        {
            dependency.Complete();
            for (int i = 0; i < arguments.SendQueue.Count; i++)
            {
                var packet = arguments.SendQueue[i];
                if (packet.Length == 0) continue;
                if (packet.Length > MaximumDatagramBytes ||
                    !_backend.Send(packet.EndpointRef, (byte*)packet.GetUnsafePayloadPtr() + packet.Offset, packet.Length))
                {
                    DroppedDatagrams++;
                }
                packet.Drop();
            }
            return default;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _backend.Dispose();
        }
    }
}

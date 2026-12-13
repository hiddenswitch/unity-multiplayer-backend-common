using System;
using Unity.Networking.Transport;

namespace HiddenSwitch.WebRtcTransport
{
    /// <summary>
    /// Already-negotiated unordered/unreliable or reliable data channels. Signaling and peer
    /// authorization belong to the lobby; these endpoints are virtual peer IDs (slots 0..7),
    /// never OS socket bindings. Implementations copy payloads before returning.
    /// </summary>
    public unsafe interface IWebRtcDatagramBackend : IDisposable
    {
        NetworkEndpoint LocalEndpoint { get; }
        int Receive(byte* destination, int capacity, out NetworkEndpoint remote);
        bool Send(NetworkEndpoint remote, byte* data, int length);
    }
}

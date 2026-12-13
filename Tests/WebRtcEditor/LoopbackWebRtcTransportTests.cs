using NUnit.Framework;
using Unity.Networking.Transport;

namespace HiddenSwitch.WebRtcTransport.Tests
{
    public sealed unsafe class LoopbackWebRtcTransportTests
    {
        [Test]
        public void LoopbackHub_RoutesDatagramsAcrossEightPeersAndHostSplit()
        {
            using var hub = new LoopbackWebRtcHub();
            using var hostSplit = new HostSplitWebRtcBackend(hostSlot: 0, hub.CreatePeer(0));
            var remotes = new IWebRtcDatagramBackend[7];
            for (int i = 0; i < 7; i++)
                remotes[i] = hub.CreatePeer(i + 1);

            byte[] sample = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 2 };
            Assert.IsTrue(WebRtcNetworkInterface.UsesReliableChannel(sample));

            byte[] buffer = new byte[64];
            fixed (byte* src = sample)
            fixed (byte* dst = buffer)
            {
                // Local host client -> ServerWorld
                Assert.IsTrue(hostSplit.LocalClientBackend.Send(WebRtcNetworkInterface.SlotEndpoint(0), src, sample.Length));
                int len = hostSplit.ServerBackend.Receive(dst, buffer.Length, out NetworkEndpoint fromLocal);
                Assert.AreEqual(sample.Length, len);
                Assert.AreEqual(WebRtcNetworkInterface.SlotEndpoint(HostSplitWebRtcBackend.LocalHostClientSlot), fromLocal);

                // Remote peers 1..7 -> ServerWorld
                for (int slot = 1; slot <= 7; slot++)
                {
                    Assert.IsTrue(remotes[slot - 1].Send(WebRtcNetworkInterface.SlotEndpoint(0), src, sample.Length));
                    int rx = hostSplit.ServerBackend.Receive(dst, buffer.Length, out NetworkEndpoint fromPeer);
                    Assert.AreEqual(sample.Length, rx);
                    Assert.AreEqual(WebRtcNetworkInterface.SlotEndpoint(slot), fromPeer);
                }
            }
        }
    }
}

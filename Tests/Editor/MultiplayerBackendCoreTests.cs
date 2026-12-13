using NUnit.Framework;

namespace HiddenSwitch.MultiplayerBackend.Tests
{
    public sealed class MultiplayerBackendCoreTests
    {
        [Test]
        public void RoomCode_ValidatesFourLetterAndExtractsDeepLinks()
        {
            string generated = MultiplayerRoomCode.GenerateFourLetter(new byte[] { 0, 1, 2, 3 });
            Assert.AreEqual("ACFH", generated);
            Assert.AreEqual("KMNW", MultiplayerRoomCode.ValidFourLetterOrHexCode(" kmnw "));
            Assert.IsNull(MultiplayerRoomCode.ValidFourLetterOrHexCode("OOOO")); // O is excluded

            string url = "https://appmana.com/watch/minigolf-dots?room=KMNW";
            Assert.AreEqual("KMNW", MultiplayerRoomCode.ExtractRoomFromScannedOrUrl(url, "https://appmana.com/watch/minigolf-dots"));
            Assert.IsNull(MultiplayerRoomCode.ExtractRoomFromScannedOrUrl(url, "https://appmana.com/watch/other-game"));
        }

        [Test]
        public void RoomCode_GeneratesDeterministicCrockford8()
        {
            string id = MultiplayerRoomCode.GenerateCrockford8(new byte[] { 0x12, 0x34, 0x56, 0x78, 0x9A });
            Assert.AreEqual(8, id.Length);
            foreach (char c in id)
                Assert.GreaterOrEqual(MultiplayerRoomCode.CrockfordAlphabet.IndexOf(c), 0);
        }

        [Test]
        public void ClockSync_FiltersHighJitterOutliers()
        {
            var clock = new MultiplayerClockSync(0.25);
            // True server offset = +1000 ms, clean 20 ms RTT
            clock.RecordSample(clientSendMs: 100, serverTimeMs: 1110, clientReceiveMs: 120);
            Assert.AreEqual(20, clock.RoundTripMs);
            Assert.AreEqual(1000, clock.ClockOffsetMs);

            // Asymmetric 500 ms spike should be rejected because RTT >> 2 * bestRtt + 40
            clock.RecordSample(clientSendMs: 200, serverTimeMs: 1650, clientReceiveMs: 700);
            Assert.AreEqual(1000, clock.ClockOffsetMs);
        }

        [Test]
        public void ReconnectPolicy_CapsExponentialBackoff()
        {
            var policy = new MultiplayerReconnectPolicy(baseDelayMs: 500, maxDelayMs: 4000, maxAttempts: 5);
            Assert.IsTrue(policy.CanRetry(0));
            Assert.IsTrue(policy.CanRetry(4));
            Assert.IsFalse(policy.CanRetry(5));
            Assert.AreEqual(500, policy.NextDelayMs(0, jitter01: 0.5));
            Assert.LessOrEqual(policy.NextDelayMs(10, jitter01: 0.5), 4600);
        }
    }
}

using System;
using Unity.Entities;
using Unity.NetCode;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Utilities;

namespace HiddenSwitch.WebRtcTransport
{
    /// <summary>
    /// Real Netcode for Entities custom driver constructor for 2-8 peer WebRTC sessions.
    /// Can be installed as NetworkStreamReceiveSystem.DriverConstructor or per-world driver store.
    /// </summary>
    public sealed class WebRtcDriverConstructor : INetworkStreamDriverConstructor
    {
        private readonly Func<World, IWebRtcDatagramBackend> _createBackend;
        private readonly WebRtcSimulatorProfile _simulator;
        private readonly int _fixedFrameTimeMs;
        private readonly int _disconnectTimeoutMs;

        public WebRtcDriverConstructor(
            Func<World, IWebRtcDatagramBackend> createBackend,
            WebRtcSimulatorProfile simulator = default,
            int fixedFrameTimeMs = 0,
            int disconnectTimeoutMs = WebRtcConnectionTiming.DisconnectTimeoutMs)
        {
            _createBackend = createBackend ?? throw new ArgumentNullException(nameof(createBackend));
            _simulator = simulator;
            _fixedFrameTimeMs = fixedFrameTimeMs;
            _disconnectTimeoutMs = disconnectTimeoutMs;
        }

        public void CreateClientDriver(World world, ref NetworkDriverStore store, NetDebug netDebug)
            => Register(world, ref store, server: false);

        public void CreateServerDriver(World world, ref NetworkDriverStore store, NetDebug netDebug)
            => Register(world, ref store, server: true);

        private void Register(World world, ref NetworkDriverStore store, bool server)
        {
            var settings = server
                ? DefaultDriverBuilder.GetNetworkServerSettings()
                : DefaultDriverBuilder.GetNetworkClientSettings();
            try
            {
                settings.WithNetworkConfigParameters(
                    maxMessageSize: WebRtcNetworkInterface.MaximumDatagramBytes,
                    sendQueueCapacity: 256,
                    receiveQueueCapacity: 256,
                    disconnectTimeoutMS: _disconnectTimeoutMs,
                    heartbeatTimeoutMS: 500,
                    connectTimeoutMS: 100,
                    maxConnectAttempts: 100,
                    fixedFrameTimeMS: _fixedFrameTimeMs);
                settings.WithFragmentationStageParameters(payloadCapacity: 32768);
                settings.WithReliableStageParameters(windowSize: 64, maximumResendTime: 2000);
                if (_simulator.Enabled)
                {
                    settings.WithSimulatorStageParameters(
                        maxPacketCount: 512,
                        packetDelayMs: _simulator.LatencyMs,
                        packetJitterMs: _simulator.JitterMs,
                        packetDropPercentage: _simulator.LossPercent,
                        randomSeed: _simulator.Seed);
                }

                var instance = new NetworkDriverStore.NetworkDriverInstance
                {
                    driver = NetworkDriver.Create(new WebRtcNetworkInterface(_createBackend(world)), settings)
                };
                bool simulate = settings.TryGet<SimulatorUtility.Parameters>(out _);
                instance.unreliablePipeline = simulate
                    ? instance.driver.CreatePipeline(typeof(UnreliableSequencedPipelineStage), typeof(SimulatorPipelineStage))
                    : instance.driver.CreatePipeline(typeof(UnreliableSequencedPipelineStage));
                instance.reliablePipeline = simulate
                    ? instance.driver.CreatePipeline(typeof(FragmentationPipelineStage), typeof(ReliableSequencedPipelineStage), typeof(SimulatorPipelineStage))
                    : instance.driver.CreatePipeline(typeof(FragmentationPipelineStage), typeof(ReliableSequencedPipelineStage));
                instance.unreliableFragmentedPipeline = simulate
                    ? instance.driver.CreatePipeline(typeof(FragmentationPipelineStage), typeof(SimulatorPipelineStage))
                    : instance.driver.CreatePipeline(typeof(FragmentationPipelineStage));
                store.RegisterDriver(TransportType.Socket, instance);
            }
            finally
            {
                settings.Dispose();
            }
        }
    }

    [Serializable]
    public struct WebRtcSimulatorProfile
    {
        public int LatencyMs;
        public int JitterMs;
        public int LossPercent;
        public uint Seed;
        public bool Enabled => LatencyMs != 0 || JitterMs != 0 || LossPercent != 0;
    }
}

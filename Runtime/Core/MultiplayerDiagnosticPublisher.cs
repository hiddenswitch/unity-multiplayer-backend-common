using System.Runtime.InteropServices;
using Newtonsoft.Json;
using UnityEngine;

namespace HiddenSwitch.MultiplayerBackend
{
    public static class MultiplayerDiagnosticPublisher
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void HsMultiplayer_PublishDiagnostic(string eventName, string json);
#endif

        public static void Publish(MultiplayerConnectionDiagnostics diagnostics, string eventName = "appmana:multiplayer-diagnostic")
        {
            if (diagnostics == null) return;
            diagnostics.sequence++;
            diagnostics.clientTimeMs = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string json = JsonConvert.SerializeObject(diagnostics);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"MULTIPLAYER_DIAGNOSTICS [{diagnostics.backend}] {json}");
#endif
#if UNITY_WEBGL && !UNITY_EDITOR
            HsMultiplayer_PublishDiagnostic(eventName ?? "appmana:multiplayer-diagnostic", json);
#endif
        }
    }
}

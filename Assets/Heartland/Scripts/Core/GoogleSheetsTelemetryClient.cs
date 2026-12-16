using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Heartland.Core
{
    /// <summary>
    /// Shared HTTP POST helper for sending JSON telemetry (quiz responses and customization reports)
    /// to Google Apps Script endpoints across Desktop, WebGL, and VR.
    /// </summary>
    public static class GoogleSheetsTelemetryClient
    {
        public static Coroutine PostJson(MonoBehaviour host, string endpointUrl, string jsonPayload, string sourceLabel = "Telemetry")
        {
            if (host == null || string.IsNullOrWhiteSpace(endpointUrl) || string.IsNullOrEmpty(jsonPayload))
                return null;

            return host.StartCoroutine(PostRoutine(endpointUrl.Trim(), jsonPayload, sourceLabel));
        }

        private static IEnumerator PostRoutine(string url, string jsonPayload, string sourceLabel)
        {
            using UnityWebRequest www = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
            byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonPayload);
            www.uploadHandler = new UploadHandlerRaw(bodyRaw);
            www.downloadHandler = new DownloadHandlerBuffer();
            www.SetRequestHeader("Content-Type", "text/plain");

            yield return www.SendWebRequest();

            if (www.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[{sourceLabel}] Telemetry POST failed: {www.error}");
            }
        }
    }
}

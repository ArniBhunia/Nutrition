using UnityEngine;

namespace Heartland.Core
{
    /// <summary>
    /// Shared configuration asset for external Google Sheets / Apps Script URLs
    /// so endpoints can be updated in one place without modifying C# scripts.
    /// Optional: place at Resources/HeartlandEndpointsConfig for auto-loading.
    /// </summary>
    [CreateAssetMenu(fileName = "HeartlandEndpointsConfig", menuName = "Heartland/Endpoints Config", order = 2)]
    public class HeartlandEndpointsConfig : ScriptableObject
    {
        [Header("Google Apps Script Telemetry Endpoints")]
        public string quizTelemetryUrl = "";
        public string taskTelemetryUrl = "";
        public string customizationTelemetryUrl = "";

        [Header("Offline CSV Baking (Google Sheets Export URLs)")]
        public string textCsvExportUrl = "";
        public string quizCsvExportUrl = "";
        public string mediaCsvExportUrl = "";
        public string dialogueCsvExportUrl = "";

        public static HeartlandEndpointsConfig Resolve(HeartlandEndpointsConfig explicitOverride = null)
        {
            if (explicitOverride != null) return explicitOverride;
            return Resources.Load<HeartlandEndpointsConfig>("HeartlandEndpointsConfig");
        }
    }
}

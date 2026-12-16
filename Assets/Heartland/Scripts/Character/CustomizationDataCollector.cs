using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Bozo.ModularCharacters;
using Heartland.Core;
using UnityEngine;

namespace Heartland.Character
{
    /// <summary>
    /// Tracks customization choices (outfits, colors, shapes, body mods, time spent)
    /// and submits final reports via GoogleSheetsTelemetryClient, PlayerPrefs, or local JSON/CSV files.
    /// </summary>
    public class CustomizationDataCollector : MonoBehaviour
    {
        [Serializable]
        public class ChoiceEvent
        {
            public float elapsedSeconds;
            public string actionType;
            public string category;
            public string value;
        }

        [Serializable]
        public class FinalOutfitChoice
        {
            public string slot;
            public string outfitName;
            public string primaryColorHex;
            public List<string> allColorsHex = new List<string>();
            public string patternName;
            public int decalCount;
        }

        [Serializable]
        public class FinalFloatSetting
        {
            public string key;
            public float value;
        }

        [Serializable]
        public class FinalBodyModSetting
        {
            public string bone;
            public float scaleValue;
            public Vector3 scale;
            public Vector3 position;
            public float rotation;
        }

        [Serializable]
        public class CustomizationReport
        {
            public string userID;
            public string sessionID;
            public string timestampUtc;
            public string platform;
            public float totalCustomizationSeconds;
            public int totalOutfitChanges;
            public int totalColorChanges;
            public int totalShapeChanges;
            public string materialName;
            public List<FinalOutfitChoice> finalOutfits = new List<FinalOutfitChoice>();
            public List<FinalFloatSetting> finalBodyShapes = new List<FinalFloatSetting>();
            public List<FinalFloatSetting> finalFaceShapes = new List<FinalFloatSetting>();
            public List<FinalBodyModSetting> finalBodyMods = new List<FinalBodyModSetting>();
            public List<ChoiceEvent> choiceHistory = new List<ChoiceEvent>();
        }

        [Header("Target & Endpoints")]
        [SerializeField] private OutfitSystem character;
        [SerializeField] private HeartlandEndpointsConfig endpointsConfig;
        [SerializeField] private string googleScriptURLOverride = "";

        [Header("Session")]
        [SerializeField] private string userID = "Player1";
        [SerializeField] private bool recordHistoryEvents = true;
        [SerializeField] private float sliderDebounceSeconds = 0.5f;

        [Header("Local Persistence")]
        [SerializeField] private bool saveToPlayerPrefs = true;
        [SerializeField] private string playerPrefsReportKey = "Heartland_LastCustomizationReport";
        [SerializeField] private bool writeLocalFilesOnNonWebGL = true;
        [SerializeField] private bool logSummaryToConsole = true;

        private readonly List<ChoiceEvent> history = new List<ChoiceEvent>();
        private readonly Dictionary<string, float> lastLogTimeByKey = new Dictionary<string, float>();

        private float sessionStartTime;
        private int outfitChangeCount;
        private int colorChangeCount;
        private int shapeChangeCount;
        private bool isTracking;
        private bool hasSubmitted;

        public CustomizationReport LastReport { get; private set; }
        public string LastReportJson { get; private set; }

        private void Awake()
        {
            if (character == null) character = FindFirstObjectByType<OutfitSystem>();
        }

        private void OnEnable()
        {
            BeginSession();
            if (character != null)
            {
                character.OnOutfitChanged += HandleOutfitChanged;
                character.OnOutfitColorChanged += HandleColorChanged;
                character.OnShapeChanged += HandleShapeChanged;
            }
        }

        private void OnDisable()
        {
            if (character != null)
            {
                character.OnOutfitChanged -= HandleOutfitChanged;
                character.OnOutfitColorChanged -= HandleColorChanged;
                character.OnShapeChanged -= HandleShapeChanged;
            }
        }

        public void SetUserID(string id) { if (!string.IsNullOrWhiteSpace(id)) userID = id; }

        public void BeginSession()
        {
            sessionStartTime = Time.realtimeSinceStartup;
            history.Clear();
            lastLogTimeByKey.Clear();
            outfitChangeCount = colorChangeCount = shapeChangeCount = 0;
            isTracking = true;
            hasSubmitted = false;
        }

        private void HandleOutfitChanged(Outfit outfit)
        {
            if (!isTracking || character == null || character.isloading) return;
            outfitChangeCount++;
            if (!recordHistoryEvents || outfit == null) return;
            string slot = outfit.Type != null ? outfit.Type.name : "Unknown";
            LogEvent("OutfitChanged", slot, outfit.name.Replace("(Clone)", string.Empty).Trim());
        }

        private void HandleColorChanged(Outfit outfit)
        {
            if (!isTracking || outfit == null || character == null || character.isloading) return;
            string slot = outfit.Type != null ? outfit.Type.name : outfit.name;
            if (!ShouldLogDebounced("Color_" + slot)) return;
            colorChangeCount++;
            if (recordHistoryEvents) LogEvent("ColorChanged", slot, "#" + ColorUtility.ToHtmlStringRGB(outfit.GetColor(1)));
        }

        private void HandleShapeChanged(string shapeName, float value)
        {
            if (!isTracking || character == null || character.isloading) return;
            if (!ShouldLogDebounced("Shape_" + shapeName)) return;
            shapeChangeCount++;
            if (recordHistoryEvents) LogEvent("ShapeChanged", shapeName, value.ToString("F1"));
        }

        private bool ShouldLogDebounced(string key)
        {
            float now = Time.realtimeSinceStartup;
            if (lastLogTimeByKey.TryGetValue(key, out float last) && (now - last) < sliderDebounceSeconds) return false;
            lastLogTimeByKey[key] = now;
            return true;
        }

        private void LogEvent(string actionType, string category, string value) =>
            history.Add(new ChoiceEvent
            {
                elapsedSeconds = Mathf.Round((Time.realtimeSinceStartup - sessionStartTime) * 100f) / 100f,
                actionType = actionType,
                category = category,
                value = value
            });

        public CustomizationReport SubmitFinalCustomization()
        {
            if (hasSubmitted && LastReport != null) return LastReport;
            hasSubmitted = true;
            isTracking = false;

            CustomizationReport report = BuildReport();
            LastReport = report;
            LastReportJson = JsonUtility.ToJson(report, false);

            if (logSummaryToConsole)
                Debug.Log($"[CustomizationDataCollector] Collected {report.finalOutfits.Count} outfits, {report.choiceHistory.Count} events in {report.totalCustomizationSeconds:F1}s.");

            if (saveToPlayerPrefs)
            {
                PlayerPrefs.SetString(playerPrefsReportKey, LastReportJson);
                PlayerPrefs.Save();
            }

            if (writeLocalFilesOnNonWebGL) TryWriteLocalFiles(report);

            HeartlandEndpointsConfig cfg = HeartlandEndpointsConfig.Resolve(endpointsConfig);
            string url = !string.IsNullOrWhiteSpace(googleScriptURLOverride) ? googleScriptURLOverride : (cfg != null ? cfg.customizationTelemetryUrl : string.Empty);
            GoogleSheetsTelemetryClient.PostJson(this, url, LastReportJson, nameof(CustomizationDataCollector));

            return report;
        }

        public CustomizationReport BuildReport()
        {
            var report = new CustomizationReport
            {
                userID = userID,
                sessionID = Guid.NewGuid().ToString("N").Substring(0, 8),
                timestampUtc = DateTime.UtcNow.ToString("o"),
                platform = Application.platform.ToString(),
                totalCustomizationSeconds = Mathf.Round((Time.realtimeSinceStartup - sessionStartTime) * 100f) / 100f,
                totalOutfitChanges = outfitChangeCount,
                totalColorChanges = colorChangeCount,
                totalShapeChanges = shapeChangeCount,
                choiceHistory = new List<ChoiceEvent>(history)
            };

            if (character == null) return report;
            CharacterData data = BMAC_SaveSystem.GetCharacterData(character);
            report.materialName = data.material;

            if (data.outfitDatas != null)
            {
                foreach (OutfitData od in data.outfitDatas)
                {
                    string slot = "Unknown", outfitName = od.outfit;
                    int slash = od.outfit != null ? od.outfit.IndexOf('/') : -1;
                    if (slash >= 0) { slot = od.outfit.Substring(0, slash); outfitName = od.outfit.Substring(slash + 1); }

                    var item = new FinalOutfitChoice { slot = slot, outfitName = outfitName, patternName = od.pattern ?? string.Empty, decalCount = od.decalDatas != null ? od.decalDatas.Count : 0 };
                    if (od.colors != null && od.colors.Count > 0)
                    {
                        foreach (Color c in od.colors) item.allColorsHex.Add("#" + ColorUtility.ToHtmlStringRGB(c));
                        item.primaryColorHex = item.allColorsHex[0];
                    }
                    report.finalOutfits.Add(item);
                }
            }

            if (data.bodyIDs != null && data.bodyShapes != null)
                for (int i = 0; i < Mathf.Min(data.bodyIDs.Count, data.bodyShapes.Count); i++)
                    report.finalBodyShapes.Add(new FinalFloatSetting { key = data.bodyIDs[i], value = data.bodyShapes[i] });

            if (data.faceIDs != null && data.faceShapes != null)
                for (int i = 0; i < Mathf.Min(data.faceIDs.Count, data.faceShapes.Count); i++)
                    report.finalFaceShapes.Add(new FinalFloatSetting { key = data.faceIDs[i], value = data.faceShapes[i] });

            if (data.bodyModsKeys != null && data.bodyMods != null)
            {
                for (int i = 0; i < Mathf.Min(data.bodyModsKeys.Count, data.bodyMods.Count); i++)
                {
                    BodyModData mod = data.bodyMods[i];
                    if (mod == null) continue;
                    report.finalBodyMods.Add(new FinalBodyModSetting { bone = data.bodyModsKeys[i], scaleValue = mod.scaleValue, scale = mod.scale, position = mod.position, rotation = mod.rotation });
                }
            }

            return report;
        }

        private static void TryWriteLocalFiles(CustomizationReport report)
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            try
            {
                string folder = Path.Combine(Application.persistentDataPath, "CustomizationLogs");
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);

                File.WriteAllText(Path.Combine(folder, $"{report.userID}_{report.sessionID}.json"), JsonUtility.ToJson(report, true));
                string csvPath = Path.Combine(folder, "customization_summary.csv");
                if (!File.Exists(csvPath))
                    File.WriteAllText(csvPath, "timestampUtc,userID,sessionID,platform,totalSeconds,outfitChanges,colorChanges,shapeChanges,outfitsSummary\n");

                var outfitsSummary = new StringBuilder();
                foreach (var o in report.finalOutfits)
                {
                    if (outfitsSummary.Length > 0) outfitsSummary.Append(" | ");
                    outfitsSummary.Append($"{o.slot}:{o.outfitName}({o.primaryColorHex})");
                }
                string row = $"{report.timestampUtc},{EscapeCsv(report.userID)},{report.sessionID},{report.platform},{report.totalCustomizationSeconds:F1},{report.totalOutfitChanges},{report.totalColorChanges},{report.totalShapeChanges},{EscapeCsv(outfitsSummary.ToString())}\n";
                File.AppendAllText(csvPath, row);
            }
            catch (Exception ex) { Debug.LogWarning($"[CustomizationDataCollector] Local write skipped: {ex.Message}"); }
#endif
        }

        private static string EscapeCsv(string v) => string.IsNullOrEmpty(v) ? "\"\"" : $"\"{v.Replace("\"", "\"\"")}\"";
    }
}

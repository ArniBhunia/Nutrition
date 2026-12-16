using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Tracks player customization choices (outfits, colors, shapes, body mods, time spent)
    /// and exports a final report to Google Apps Script (matching UnifiedQuizController),
    /// PlayerPrefs (WebGL-safe), and/or local JSON/CSV files (Desktop/VR).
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

        [Header("Target Character")]
        [SerializeField] private OutfitSystem character;

        [Header("Participant / Session Info")]
        [SerializeField] private string userID = "Player1";
        [SerializeField] private bool recordHistoryEvents = true;
        [Tooltip("Minimum seconds between logging continuous slider/color drags for the same item.")]
        [SerializeField] private float sliderDebounceSeconds = 0.5f;

        [Header("1. Google Apps Script Endpoint (Works on WebGL / VR / WebXR)")]
        [Tooltip("Optional: paste your Google Apps Script /exec URL (same pattern as UnifiedQuizController).")]
        [SerializeField] private string googleScriptURL = "";

        [Header("2. Local Persistence")]
        [SerializeField] private bool saveToPlayerPrefs = true;
        [SerializeField] private string playerPrefsReportKey = "BoZo_LastCustomizationReport";
        [Tooltip("Writes JSON & CSV files to Application.persistentDataPath on non-WebGL platforms.")]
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
            if (character == null)
                character = FindFirstObjectByType<OutfitSystem>();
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

        public void SetUserID(string id)
        {
            if (!string.IsNullOrWhiteSpace(id))
                userID = id;
        }

        public void BeginSession()
        {
            sessionStartTime = Time.realtimeSinceStartup;
            history.Clear();
            lastLogTimeByKey.Clear();
            outfitChangeCount = 0;
            colorChangeCount = 0;
            shapeChangeCount = 0;
            isTracking = true;
            hasSubmitted = false;
        }

        private void HandleOutfitChanged(Outfit outfit)
        {
            if (!isTracking || character == null || character.isloading) return;

            outfitChangeCount++;
            if (!recordHistoryEvents || outfit == null) return;

            string slot = outfit.Type != null ? outfit.Type.name : "Unknown";
            string outfitName = outfit.name.Replace("(Clone)", "").Trim();
            LogEvent("OutfitChanged", slot, outfitName);
        }

        private void HandleColorChanged(Outfit outfit)
        {
            if (!isTracking || outfit == null || character == null || character.isloading) return;

            string slot = outfit.Type != null ? outfit.Type.name : outfit.name;
            string debounceKey = "Color_" + slot;
            if (!ShouldLogDebounced(debounceKey)) return;

            colorChangeCount++;
            if (!recordHistoryEvents) return;

            string hex = "#" + ColorUtility.ToHtmlStringRGB(outfit.GetColor(1));
            LogEvent("ColorChanged", slot, hex);
        }

        private void HandleShapeChanged(string shapeName, float value)
        {
            if (!isTracking || character == null || character.isloading) return;

            string debounceKey = "Shape_" + shapeName;
            if (!ShouldLogDebounced(debounceKey)) return;

            shapeChangeCount++;
            if (!recordHistoryEvents) return;

            LogEvent("ShapeChanged", shapeName, value.ToString("F1"));
        }

        private bool ShouldLogDebounced(string key)
        {
            float now = Time.realtimeSinceStartup;
            if (lastLogTimeByKey.TryGetValue(key, out float last) && (now - last) < sliderDebounceSeconds)
                return false;

            lastLogTimeByKey[key] = now;
            return true;
        }

        private void LogEvent(string actionType, string category, string value)
        {
            history.Add(new ChoiceEvent
            {
                elapsedSeconds = Mathf.Round((Time.realtimeSinceStartup - sessionStartTime) * 100f) / 100f,
                actionType = actionType,
                category = category,
                value = value
            });
        }

        /// <summary>
        /// Builds the final customization report and saves/uploads it.
        /// Safe to call from BedroomToKitchenTransition or a "Done" button.
        /// </summary>
        public CustomizationReport SubmitFinalCustomization()
        {
            if (hasSubmitted && LastReport != null)
                return LastReport;

            hasSubmitted = true;
            isTracking = false;

            CustomizationReport report = BuildReport();
            LastReport = report;
            LastReportJson = JsonUtility.ToJson(report, false);

            if (logSummaryToConsole)
                Debug.Log($"[CustomizationDataCollector] Collected {report.finalOutfits.Count} outfits, {report.choiceHistory.Count} events in {report.totalCustomizationSeconds:F1}s.\n{LastReportJson}");

            if (saveToPlayerPrefs)
            {
                PlayerPrefs.SetString(playerPrefsReportKey, LastReportJson);
                PlayerPrefs.Save();
            }

            if (writeLocalFilesOnNonWebGL)
                TryWriteLocalFiles(report, LastReportJson);

            if (!string.IsNullOrWhiteSpace(googleScriptURL))
                StartCoroutine(SendReportToGoogle(LastReportJson));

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

            // Outfits + colors + patterns + decals
            if (data.outfitDatas != null)
            {
                foreach (OutfitData od in data.outfitDatas)
                {
                    string slot = "Unknown";
                    string outfitName = od.outfit;
                    int slash = od.outfit != null ? od.outfit.IndexOf('/') : -1;
                    if (slash >= 0)
                    {
                        slot = od.outfit.Substring(0, slash);
                        outfitName = od.outfit.Substring(slash + 1);
                    }

                    var item = new FinalOutfitChoice
                    {
                        slot = slot,
                        outfitName = outfitName,
                        patternName = od.pattern ?? "",
                        decalCount = od.decalDatas != null ? od.decalDatas.Count : 0
                    };

                    if (od.colors != null && od.colors.Count > 0)
                    {
                        foreach (Color c in od.colors)
                            item.allColorsHex.Add("#" + ColorUtility.ToHtmlStringRGB(c));
                        item.primaryColorHex = item.allColorsHex[0];
                    }

                    report.finalOutfits.Add(item);
                }
            }

            // Body & Face blendshapes
            if (data.bodyIDs != null && data.bodyShapes != null)
            {
                int count = Mathf.Min(data.bodyIDs.Count, data.bodyShapes.Count);
                for (int i = 0; i < count; i++)
                    report.finalBodyShapes.Add(new FinalFloatSetting { key = data.bodyIDs[i], value = data.bodyShapes[i] });
            }

            if (data.faceIDs != null && data.faceShapes != null)
            {
                int count = Mathf.Min(data.faceIDs.Count, data.faceShapes.Count);
                for (int i = 0; i < count; i++)
                    report.finalFaceShapes.Add(new FinalFloatSetting { key = data.faceIDs[i], value = data.faceShapes[i] });
            }

            // Bone modifiers (height, head scale, etc.)
            if (data.bodyModsKeys != null && data.bodyMods != null)
            {
                int count = Mathf.Min(data.bodyModsKeys.Count, data.bodyMods.Count);
                for (int i = 0; i < count; i++)
                {
                    BodyModData mod = data.bodyMods[i];
                    if (mod == null) continue;
                    report.finalBodyMods.Add(new FinalBodyModSetting
                    {
                        bone = data.bodyModsKeys[i],
                        scaleValue = mod.scaleValue,
                        scale = mod.scale,
                        position = mod.position,
                        rotation = mod.rotation
                    });
                }
            }

            return report;
        }

        private void TryWriteLocalFiles(CustomizationReport report, string json)
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            try
            {
                string folder = Path.Combine(Application.persistentDataPath, "CustomizationLogs");
                if (!Directory.Exists(folder))
                    Directory.CreateDirectory(folder);

                string jsonPath = Path.Combine(folder, $"{report.userID}_{report.sessionID}.json");
                File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true));

                string csvPath = Path.Combine(folder, "customization_summary.csv");
                bool writeHeader = !File.Exists(csvPath);
                var sb = new StringBuilder();
                if (writeHeader)
                    sb.AppendLine("timestamp_utc,user_id,session_id,platform,duration_s,outfit_changes,color_changes,shape_changes,outfits_summary");

                var outfitPairs = new List<string>();
                foreach (var o in report.finalOutfits)
                    outfitPairs.Add($"{o.slot}:{o.outfitName}({o.primaryColorHex})");

                string summary = string.Join(" | ", outfitPairs).Replace(",", ";");
                sb.AppendLine($"{report.timestampUtc},{EscapeCsv(report.userID)},{report.sessionID},{report.platform},{report.totalCustomizationSeconds:F2},{report.totalOutfitChanges},{report.totalColorChanges},{report.totalShapeChanges},{EscapeCsv(summary)}");
                File.AppendAllText(csvPath, sb.ToString());
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CustomizationDataCollector] Local file export failed: {ex.Message}");
            }
#endif
        }

        private static string EscapeCsv(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            if (value.Contains(",") || value.Contains("\""))
                return "\"" + value.Replace("\"", "\"\"") + "\"";
            return value;
        }

        private IEnumerator SendReportToGoogle(string jsonData)
        {
            using (UnityWebRequest www = new UnityWebRequest(googleScriptURL, "POST"))
            {
                byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonData);
                www.uploadHandler = new UploadHandlerRaw(bodyRaw);
                www.downloadHandler = new DownloadHandlerBuffer();
                www.SetRequestHeader("Content-Type", "text/plain");

                yield return www.SendWebRequest();

                if (www.result != UnityWebRequest.Result.Success)
                    Debug.LogError("[CustomizationDataCollector] Error sending customization data: " + www.error);
            }
        }
    }
}

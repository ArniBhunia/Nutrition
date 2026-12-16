using System.IO;
using System.Text;
using Heartland.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace Heartland.Editor
{
    /// <summary>
    /// Editor utility (Tools -> Heartland -> Bake Offline CSVs) that pulls Google Sheets export URLs
    /// from HeartlandEndpointsConfig (if assigned) or manual inputs and saves UTF-8 CSVs into Assets/Resources/.
    /// </summary>
    public class HeartlandOfflineDataBaker : EditorWindow
    {
        private HeartlandEndpointsConfig endpointsConfig;
        private string textURL = "";
        private string quizURL = "";
        private string mediaURL = "";
        private string dialogueURL = "";

        private const double DownloadTimeoutSeconds = 15.0;

        [MenuItem("Tools/Heartland/Bake Offline CSVs")]
        public static void ShowWindow() => GetWindow<HeartlandOfflineDataBaker>("Heartland Data Baker");

        private void OnEnable()
        {
            if (endpointsConfig == null) endpointsConfig = HeartlandEndpointsConfig.Resolve();
            LoadFromConfigIfPresent();
        }

        private void LoadFromConfigIfPresent()
        {
            if (endpointsConfig == null) return;
            if (string.IsNullOrEmpty(textURL)) textURL = endpointsConfig.textCsvExportUrl;
            if (string.IsNullOrEmpty(quizURL)) quizURL = endpointsConfig.quizCsvExportUrl;
            if (string.IsNullOrEmpty(mediaURL)) mediaURL = endpointsConfig.mediaCsvExportUrl;
            if (string.IsNullOrEmpty(dialogueURL)) dialogueURL = endpointsConfig.dialogueCsvExportUrl;
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Heartland CSV Data Baker", EditorStyles.boldLabel);
            HeartlandEndpointsConfig newCfg = (HeartlandEndpointsConfig)EditorGUILayout.ObjectField("Endpoints Config Asset", endpointsConfig, typeof(HeartlandEndpointsConfig), false);
            if (newCfg != endpointsConfig) { endpointsConfig = newCfg; LoadFromConfigIfPresent(); }

            EditorGUILayout.Space(4);
            textURL = EditorGUILayout.TextField("Text CSV URL", textURL);
            quizURL = EditorGUILayout.TextField("Quiz CSV URL", quizURL);
            mediaURL = EditorGUILayout.TextField("Media ADA CSV URL", mediaURL);
            dialogueURL = EditorGUILayout.TextField("Dialogue CSV URL", dialogueURL);

            EditorGUILayout.Space(8);
            if (GUILayout.Button("Download & Save to Resources", GUILayout.Height(36)))
            {
                try
                {
                    DownloadAndSave(textURL, "AquaData_Text");
                    DownloadAndSave(quizURL, "AquaData_Questions");
                    DownloadAndSave(mediaURL, "AquaData_Media");
                    DownloadAndSave(dialogueURL, "AquaData_Dialogue");
                    AssetDatabase.Refresh();
                }
                finally { EditorUtility.ClearProgressBar(); }
            }

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("Or Import Local CSVs into Resources", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Import Text")) ImportLocalCSV("AquaData_Text");
            if (GUILayout.Button("Import Quiz")) ImportLocalCSV("AquaData_Questions");
            if (GUILayout.Button("Import Media")) ImportLocalCSV("AquaData_Media");
            if (GUILayout.Button("Import Dialogue")) ImportLocalCSV("AquaData_Dialogue");
            EditorGUILayout.EndHorizontal();
        }

        private static void DownloadAndSave(string url, string fileName)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            using UnityWebRequest req = UnityWebRequest.Get(url);
            req.timeout = Mathf.CeilToInt((float)DownloadTimeoutSeconds);
            var op = req.SendWebRequest();
            double startTime = EditorApplication.timeSinceStartup;

            while (!op.isDone)
            {
                double elapsed = EditorApplication.timeSinceStartup - startTime;
                if (EditorUtility.DisplayCancelableProgressBar("Downloading CSV", $"Fetching {fileName}.csv...", Mathf.Clamp01((float)(elapsed / DownloadTimeoutSeconds))) ||
                    elapsed > DownloadTimeoutSeconds)
                {
                    req.Abort();
                    return;
                }
                System.Threading.Thread.Sleep(25);
            }

            if (req.result == UnityWebRequest.Result.Success) SaveCSVToResources(fileName, req.downloadHandler.text);
            else Debug.LogError($"Failed {fileName}: {req.error}");
        }

        private static void ImportLocalCSV(string targetName)
        {
            string src = EditorUtility.OpenFilePanel($"Select {targetName}.csv", Application.dataPath, "csv");
            if (string.IsNullOrEmpty(src) || !File.Exists(src)) return;
            SaveCSVToResources(targetName, File.ReadAllText(src, Encoding.UTF8));
            AssetDatabase.Refresh();
        }

        private static void SaveCSVToResources(string fileName, string content)
        {
            string dir = Path.Combine(Application.dataPath, "Resources");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, $"{fileName}.csv"), content, new UTF8Encoding(false));
        }
    }
}

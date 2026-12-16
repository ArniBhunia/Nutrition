using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Heartland.Accessibility;
using UnityEngine;

namespace Heartland.Localization
{
    [Serializable]
    public class QuizAnswerRecord
    {
        public string baseAnswerText;
        public string translationID;
        public bool isCorrect;
    }

    [Serializable]
    public class QuizQuestionRecord
    {
        public string questionID;
        public string baseQuestionText;
        public string translationID;
        public bool isFinalQuestion;
        public List<QuizAnswerRecord> answers = new List<QuizAnswerRecord>();
        public AudioClip customCorrectSound;
        public AudioClip customIncorrectSound;
    }

    /// <summary>
    /// Central runtime localization and CSV database for UI text, media alt-text,
    /// quiz questions, and multi-language audio lookup across WebGL and VR.
    /// Subscribers react via OnLanguageChanged (no tight coupling to UI/Quiz classes).
    /// </summary>
    public class TranslationManager : MonoBehaviour
    {
        public static TranslationManager Instance { get; private set; }

        [Header("Language Settings")]
        public string currentLanguage = "en";
        [SerializeField] private string playerPrefsLanguageKey = "SelectedLanguage";
        [SerializeField] private bool loadSavedLanguageOnAwake = true;
        [SerializeField] private bool persistAcrossScenes = false;

        [Header("CSV Sources (Resources Names)")]
        public string textCSVResourceName = "AquaData_Text";
        public string quizCSVResourceName = "AquaData_Questions";
        public string mediaCSVResourceName = "AquaData_Media";
        public string dialogueCSVResourceName = "AquaData_Dialogue";

        [Header("Optional Direct CSV Overrides")]
        public TextAsset textCSVOverride;
        public TextAsset quizCSVOverride;
        public TextAsset mediaCSVOverride;
        public TextAsset dialogueCSVOverride;

        public event Action<string> OnLanguageChanged;

        private readonly Dictionary<string, (string type, Dictionary<string, string> texts)> textDatabase = new();
        private readonly Dictionary<string, (string type, Dictionary<string, string> alts)> mediaDatabase = new();
        private readonly List<string> availableLanguages = new List<string>();
        private readonly List<string> orderedDialogueIDs = new List<string>();
        private readonly List<string> orderedTextIDs = new List<string>();
        private string rawQuizCSV = "";

        public IReadOnlyList<string> AvailableLanguages => availableLanguages;

        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
                if (persistAcrossScenes) DontDestroyOnLoad(gameObject);
            }
            else
            {
                Destroy(gameObject);
                return;
            }

            if (loadSavedLanguageOnAwake)
                currentLanguage = PlayerPrefs.GetString(playerPrefsLanguageKey, currentLanguage);

            LoadDatabases();
        }

        public void LoadDatabases()
        {
            textDatabase.Clear();
            mediaDatabase.Clear();
            availableLanguages.Clear();
            orderedDialogueIDs.Clear();
            orderedTextIDs.Clear();
            rawQuizCSV = "";

            TextAsset textCSV = textCSVOverride != null ? textCSVOverride : Resources.Load<TextAsset>(textCSVResourceName);
            TextAsset mediaCSV = mediaCSVOverride != null ? mediaCSVOverride : Resources.Load<TextAsset>(mediaCSVResourceName);
            TextAsset quizCSV = quizCSVOverride != null ? quizCSVOverride : Resources.Load<TextAsset>(quizCSVResourceName);
            TextAsset dialogueCSV = dialogueCSVOverride != null ? dialogueCSVOverride : Resources.Load<TextAsset>(dialogueCSVResourceName);

            if (textCSV != null) ParseTextCSV(textCSV.text);
            if (dialogueCSV != null) ParseDialogueCSV(dialogueCSV.text);
            if (quizCSV != null)
            {
                rawQuizCSV = quizCSV.text;
                ParseQuizTranslations(quizCSV.text);
            }
            if (mediaCSV != null) ParseMediaCSV(mediaCSV.text);
        }

        private void RegisterLanguageCodes(string[] headers, int startCol)
        {
            for (int c = startCol; c < headers.Length; c++)
            {
                string code = headers[c].Trim();
                if (string.IsNullOrEmpty(code) || string.Equals(code, "id", StringComparison.OrdinalIgnoreCase)) continue;
                if (!availableLanguages.Contains(code))
                    availableLanguages.Add(code);
            }
        }

        private static string StripBom(string s) => string.IsNullOrEmpty(s) ? s : s.TrimStart('\uFEFF');

        private void ParseTextCSV(string csv)
        {
            string[] rows = Regex.Split(StripBom(csv), "\r\n|\r|\n");
            if (rows.Length <= 1) return;

            string[] headers = rows[0].Split(',');
            for (int i = 0; i < headers.Length; i++) headers[i] = headers[i].Trim().Trim('"');
            RegisterLanguageCodes(headers, 2);

            for (int r = 1; r < rows.Length; r++)
            {
                if (string.IsNullOrWhiteSpace(rows[r])) continue;
                string[] cols = Regex.Split(rows[r], ",(?=(?:[^\"]*\"[^\"]*\")*(?![^\"]*\"))");
                if (cols.Length < 3) continue;

                string rawType = cols[0].Trim().Trim('"');
                string id = cols[1].Trim().Trim('"');
                if (string.IsNullOrEmpty(id)) continue;

                var langDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int c = 2; c < cols.Length && c < headers.Length; c++)
                {
                    if (!string.IsNullOrEmpty(headers[c]))
                        langDict[headers[c]] = UnescapeCSVCell(cols[c]);
                }

                textDatabase[id] = (MapHTMLToADARole(rawType), langDict);
                if (!orderedTextIDs.Contains(id)) orderedTextIDs.Add(id);

                if (rawType.Equals("dialogue", StringComparison.OrdinalIgnoreCase) ||
                    rawType.Equals("speech", StringComparison.OrdinalIgnoreCase) ||
                    rawType.Equals("line", StringComparison.OrdinalIgnoreCase))
                {
                    if (!orderedDialogueIDs.Contains(id)) orderedDialogueIDs.Add(id);
                }
            }
        }

        private void ParseDialogueCSV(string csv)
        {
            string[] rows = Regex.Split(StripBom(csv), "\r\n|\r|\n");
            if (rows.Length <= 1) return;

            string[] headers = rows[0].Split(',');
            for (int i = 0; i < headers.Length; i++) headers[i] = headers[i].Trim().Trim('"');

            int idCol = 0;
            for (int i = 0; i < headers.Length; i++)
            {
                if (string.Equals(headers[i], "id", StringComparison.OrdinalIgnoreCase)) { idCol = i; break; }
            }

            int firstLangCol = idCol + 1;
            RegisterLanguageCodes(headers, firstLangCol);

            for (int r = 1; r < rows.Length; r++)
            {
                if (string.IsNullOrWhiteSpace(rows[r])) continue;
                string[] cols = Regex.Split(rows[r], ",(?=(?:[^\"]*\"[^\"]*\")*(?![^\"]*\"))");
                if (cols.Length <= firstLangCol) continue;

                string id = cols[idCol].Trim().Trim('"');
                if (string.IsNullOrEmpty(id)) continue;

                var langDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int c = firstLangCol; c < cols.Length && c < headers.Length; c++)
                {
                    if (!string.IsNullOrEmpty(headers[c]))
                        langDict[headers[c]] = UnescapeCSVCell(cols[c]);
                }

                textDatabase[id] = ("Dialogue", langDict);
                if (!orderedDialogueIDs.Contains(id)) orderedDialogueIDs.Add(id);
                if (!orderedTextIDs.Contains(id)) orderedTextIDs.Add(id);
            }
        }

        private void ParseQuizTranslations(string csv)
        {
            string[] rows = Regex.Split(StripBom(csv), "\r\n|\r|\n");
            if (rows.Length <= 1) return;

            string[] headers = rows[0].Split(',');
            for (int i = 0; i < headers.Length; i++) headers[i] = headers[i].Trim().Trim('"');
            RegisterLanguageCodes(headers, 3);

            for (int r = 1; r < rows.Length; r++)
            {
                if (string.IsNullOrWhiteSpace(rows[r])) continue;
                string[] cols = Regex.Split(rows[r], ",(?=(?:[^\"]*\"[^\"]*\")*(?![^\"]*\"))");
                if (cols.Length < 4) continue;

                string id = cols[0].Trim().Trim('"');
                if (string.IsNullOrEmpty(id)) continue;

                var langDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int c = 3; c < cols.Length && c < headers.Length; c++)
                {
                    if (!string.IsNullOrEmpty(headers[c]))
                        langDict[headers[c]] = UnescapeCSVCell(cols[c]);
                }

                textDatabase[id] = ("Text", langDict);
            }
        }

        private void ParseMediaCSV(string csv)
        {
            string[] rows = Regex.Split(StripBom(csv), "\r\n|\r|\n");
            if (rows.Length <= 1) return;

            string[] headers = rows[0].Split(',');
            for (int i = 0; i < headers.Length; i++) headers[i] = headers[i].Trim().Trim('"');
            RegisterLanguageCodes(headers, 2);

            for (int r = 1; r < rows.Length; r++)
            {
                if (string.IsNullOrWhiteSpace(rows[r])) continue;
                string[] cols = Regex.Split(rows[r], ",(?=(?:[^\"]*\"[^\"]*\")*(?![^\"]*\"))");
                if (cols.Length < 3) continue;

                string id = cols[0].Trim().Trim('"');
                if (string.IsNullOrEmpty(id)) continue;

                var langDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int c = 2; c < cols.Length && c < headers.Length; c++)
                {
                    if (!string.IsNullOrEmpty(headers[c]))
                        langDict[headers[c]] = UnescapeCSVCell(cols[c]);
                }

                mediaDatabase[id] = (cols[1].Trim().Trim('"'), langDict);
            }
        }

        private static string UnescapeCSVCell(string raw) =>
            string.IsNullOrEmpty(raw) ? string.Empty : raw.Trim().Trim('"').Replace("\"\"", "\"").Replace("\\n", "\n");

        private static string MapHTMLToADARole(string htmlTag) => htmlTag.ToLowerInvariant() switch
        {
            "h1" or "h2" or "h3" => "Heading",
            "p" => "Text",
            "button" => "Button",
            _ => string.IsNullOrEmpty(htmlTag) ? "Auto" : htmlTag
        };

        public string GetText(string id) =>
            textDatabase.TryGetValue(id, out var data) && data.texts.TryGetValue(currentLanguage, out var val) && !string.IsNullOrEmpty(val)
                ? val : id;

        public bool TryGetText(string id, out string localizedValue)
        {
            localizedValue = GetText(id);
            return !string.IsNullOrEmpty(id) && localizedValue != id;
        }

        public string GetRole(string id) =>
            textDatabase.TryGetValue(id, out var data) && !string.IsNullOrEmpty(data.type) ? data.type : "Auto";

        public string GetMediaAltText(string id) =>
            mediaDatabase.TryGetValue(id, out var data) && data.alts.TryGetValue(currentLanguage, out var val) ? val : string.Empty;

        public string GetMediaRole(string id) =>
            mediaDatabase.TryGetValue(id, out var data) && !string.IsNullOrEmpty(data.type) ? data.type : "Image";

        public List<string> GetDialogueIDs(string prefix = "")
        {
            var result = new List<string>();
            if (!string.IsNullOrEmpty(prefix))
            {
                foreach (string id in orderedDialogueIDs)
                    if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !result.Contains(id)) result.Add(id);
                foreach (string id in orderedTextIDs)
                    if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !result.Contains(id)) result.Add(id);
                return result;
            }

            result.AddRange(orderedDialogueIDs);
            return result;
        }

        public AudioClip GetLocalizedAudioClip(string id, string languageOverride = null)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string lang = string.IsNullOrEmpty(languageOverride) ? currentLanguage : languageOverride;

            return Resources.Load<AudioClip>($"Audio/{id}_{lang}")
                ?? Resources.Load<AudioClip>($"Audio/{id}")
                ?? Resources.Load<AudioClip>($"{id}_{lang}")
                ?? Resources.Load<AudioClip>(id);
        }

        public void SwitchLanguage(string newLang)
        {
            if (string.IsNullOrWhiteSpace(newLang)) return;

            currentLanguage = newLang.Trim();
            PlayerPrefs.SetString(playerPrefsLanguageKey, currentLanguage);
            PlayerPrefs.Save();

            OnLanguageChanged?.Invoke(currentLanguage);
            AccessibleObject.Speak($"Language changed to {currentLanguage}.");
        }

        public void CycleLanguage()
        {
            if (availableLanguages.Count == 0) return;
            int idx = availableLanguages.FindIndex(l => string.Equals(l, currentLanguage, StringComparison.OrdinalIgnoreCase));
            SwitchLanguage(availableLanguages[(idx + 1) % availableLanguages.Count]);
        }

        public void SwitchLanguageByIndex(int index)
        {
            if (index >= 0 && index < availableLanguages.Count)
                SwitchLanguage(availableLanguages[index]);
        }

        public List<QuizQuestionRecord> GetQuizQuestions(string targetQuizID)
        {
            var list = new List<QuizQuestionRecord>();
            string[] rows = Regex.Split(StripBom(rawQuizCSV), "\r\n|\r|\n");
            if (rows.Length <= 1) return list;

            QuizQuestionRecord currentQ = null;
            for (int i = 1; i < rows.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(rows[i])) continue;
                string[] cols = Regex.Split(rows[i], ",(?=(?:[^\"]*\"[^\"]*\")*(?![^\"]*\"))");
                if (cols.Length < 4) continue;

                string id = cols[0].Trim().Trim('"');
                string finalQCol = cols[1].Trim().Trim('"').ToUpperInvariant();
                string answerCol = cols[2].Trim().Trim('"').ToUpperInvariant();
                string enText = UnescapeCSVCell(cols[3]);

                if (!string.IsNullOrEmpty(targetQuizID) && !id.StartsWith(targetQuizID, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (string.IsNullOrEmpty(answerCol))
                {
                    currentQ = new QuizQuestionRecord
                    {
                        questionID = id,
                        baseQuestionText = enText,
                        translationID = id,
                        isFinalQuestion = finalQCol == "TRUE" || finalQCol == "1"
                    };
                    list.Add(currentQ);
                }
                else if (currentQ != null && id.StartsWith(currentQ.questionID, StringComparison.OrdinalIgnoreCase))
                {
                    currentQ.answers.Add(new QuizAnswerRecord
                    {
                        baseAnswerText = enText,
                        translationID = id,
                        isCorrect = answerCol == "TRUE" || answerCol == "1"
                    });
                }
            }
            return list;
        }
    }
}

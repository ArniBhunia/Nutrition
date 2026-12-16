using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Central runtime localization and quiz CSV database for UI text, media alt-text,
/// quiz questions, and multi-language character/audio switching across WebGL and VR.
/// Loads baked CSVs from Resources (created via Tools -> Bake Offline CSVs) or direct TextAssets.
/// </summary>
public class TranslationManager : MonoBehaviour
{
    public static TranslationManager Instance { get; private set; }

    [Header("Language Settings")]
    [Tooltip("Active ISO language code matching CSV column headers (e.g. 'en', 'it', 'fr').")]
    public string currentLanguage = "en";
    [SerializeField] private string playerPrefsLanguageKey = "SelectedLanguage";
    [SerializeField] private bool loadSavedLanguageOnAwake = true;
    [SerializeField] private bool persistAcrossScenes = false;

    [Header("CSV Sources (Resources Names)")]
    [Tooltip("CSV in Resources containing columns: type, id, <lang1>, <lang2>, ...")]
    public string textCSVResourceName = "AquaData_Text";
    [Tooltip("CSV in Resources containing columns: id, Final Question, Answer, <lang1>, <lang2>, ...")]
    public string quizCSVResourceName = "AquaData_Questions";
    [Tooltip("CSV in Resources containing columns: id, type, <lang1>, <lang2>, ...")]
    public string mediaCSVResourceName = "AquaData_Media";
    [Tooltip("Optional dedicated Dialogue CSV in Resources (id, <lang1>, ... OR type, id, <lang1>, ...).")]
    public string dialogueCSVResourceName = "AquaData_Dialogue";

    [Header("Optional Direct CSV Overrides")]
    [Tooltip("Optional: assign a TextAsset directly instead of loading from Resources.")]
    public TextAsset textCSVOverride;
    public TextAsset quizCSVOverride;
    public TextAsset mediaCSVOverride;
    public TextAsset dialogueCSVOverride;

    /// <summary>
    /// Fired whenever SwitchLanguage changes the active language code.
    /// Subscribers (e.g. CharacterDialogueController) update subtitles, audio, and lip-sync.
    /// </summary>
    public event Action<string> OnLanguageChanged;

    // Parsed lookup tables keyed by CSV row ID.
    private readonly Dictionary<string, (string type, Dictionary<string, string> texts)> textDatabase = new();
    private readonly Dictionary<string, (string type, Dictionary<string, string> alts)> mediaDatabase = new();
    private readonly List<string> availableLanguages = new List<string>();
    private readonly List<string> orderedDialogueIDs = new List<string>();
    private readonly List<string> orderedTextIDs = new List<string>();
    private string rawQuizCSV = "";

    // Active runtime listeners refreshed automatically when SwitchLanguage is called.
    private readonly List<AccessibleObject> activeAccessibleObjects = new();
    private readonly List<UnifiedQuizController> activeQuizzes = new();
    private readonly List<LocalizedElement> activeElements = new();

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

        // Load saved language preference (IndexedDB-backed in WebGL) or keep Inspector default.
        if (loadSavedLanguageOnAwake)
            currentLanguage = PlayerPrefs.GetString(playerPrefsLanguageKey, currentLanguage);

        LoadDatabases();
    }

    /// <summary>
    /// Reloads all CSV databases from Inspector overrides or Resources.
    /// Safe to call if CSV assets are swapped at runtime.
    /// </summary>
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
            ParseQuizTranslations(quizCSV.text); // Also indexes quiz prompts/answers into textDatabase
        }
        if (mediaCSV != null) ParseMediaCSV(mediaCSV.text);
    }

    private void RegisterLanguageCodes(string[] headers, int startCol)
    {
        for (int c = startCol; c < headers.Length; c++)
        {
            string code = headers[c].Trim();
            if (string.IsNullOrEmpty(code)) continue;
            // Ignore empty trailing columns or accidental duplicate 'id' headers.
            if (string.Equals(code, "id", StringComparison.OrdinalIgnoreCase)) continue;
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

            // Text CSV Structure: [0] Type, [1] ID, [2+] Language columns
            string rawType = cols[0].Trim().Trim('"');
            string id = cols[1].Trim().Trim('"');
            if (string.IsNullOrEmpty(id)) continue;

            string adaRole = MapHTMLToADARole(rawType);
            var langDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int c = 2; c < cols.Length && c < headers.Length; c++)
            {
                string langCode = headers[c];
                if (string.IsNullOrEmpty(langCode)) continue;
                langDict[langCode] = UnescapeCSVCell(cols[c]);
            }

            textDatabase[id] = (adaRole, langDict);
            if (!orderedTextIDs.Contains(id))
                orderedTextIDs.Add(id);

            if (rawType.Equals("dialogue", StringComparison.OrdinalIgnoreCase) ||
                rawType.Equals("speech", StringComparison.OrdinalIgnoreCase) ||
                rawType.Equals("line", StringComparison.OrdinalIgnoreCase))
            {
                if (!orderedDialogueIDs.Contains(id))
                    orderedDialogueIDs.Add(id);
            }
        }
    }

    /// <summary>
    /// Parses a dedicated Dialogue CSV supporting either (id, lang1, ...) or (type, id, lang1, ...).
    /// </summary>
    private void ParseDialogueCSV(string csv)
    {
        string[] rows = Regex.Split(StripBom(csv), "\r\n|\r|\n");
        if (rows.Length <= 1) return;

        string[] headers = rows[0].Split(',');
        for (int i = 0; i < headers.Length; i++) headers[i] = headers[i].Trim().Trim('"');

        int idCol = -1;
        for (int i = 0; i < headers.Length; i++)
        {
            if (string.Equals(headers[i], "id", StringComparison.OrdinalIgnoreCase))
            {
                idCol = i;
                break;
            }
        }
        if (idCol < 0) idCol = 0;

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
                string langCode = headers[c];
                if (string.IsNullOrEmpty(langCode)) continue;
                langDict[langCode] = UnescapeCSVCell(cols[c]);
            }

            textDatabase[id] = ("Dialogue", langDict);
            if (!orderedDialogueIDs.Contains(id))
                orderedDialogueIDs.Add(id);
            if (!orderedTextIDs.Contains(id))
                orderedTextIDs.Add(id);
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
            // Columns: [0] id, [1] Final Question, [2] Answer, [3+] language text
            for (int c = 3; c < cols.Length && c < headers.Length; c++)
            {
                string langCode = headers[c];
                if (string.IsNullOrEmpty(langCode)) continue;
                langDict[langCode] = UnescapeCSVCell(cols[c]);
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

            string type = cols[1].Trim().Trim('"');
            var langDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int c = 2; c < cols.Length && c < headers.Length; c++)
            {
                string langCode = headers[c];
                if (string.IsNullOrEmpty(langCode)) continue;
                langDict[langCode] = UnescapeCSVCell(cols[c]);
            }

            mediaDatabase[id] = (type, langDict);
        }
    }

    private static string UnescapeCSVCell(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        return raw.Trim().Trim('"').Replace("\"\"", "\"").Replace("\\n", "\n");
    }

    private static string MapHTMLToADARole(string htmlTag)
    {
        switch (htmlTag.ToLower())
        {
            case "h1": case "h2": case "h3": return "Heading";
            case "p": return "Text";
            case "button": return "Button";
            default: return string.IsNullOrEmpty(htmlTag) ? "Auto" : htmlTag;
        }
    }

    public string GetText(string id) =>
        textDatabase.TryGetValue(id, out var data) &&
        data.texts.TryGetValue(currentLanguage, out var val) &&
        !string.IsNullOrEmpty(val)
            ? val
            : id;

    public bool TryGetText(string id, out string localizedValue)
    {
        localizedValue = GetText(id);
        return !string.IsNullOrEmpty(id) && localizedValue != id;
    }

    public string GetRole(string id) =>
        textDatabase.TryGetValue(id, out var data) && !string.IsNullOrEmpty(data.type)
            ? data.type
            : "Auto";

    public string GetMediaAltText(string id) =>
        mediaDatabase.TryGetValue(id, out var data) && data.alts.TryGetValue(currentLanguage, out var val)
            ? val
            : "";

    public string GetMediaRole(string id) =>
        mediaDatabase.TryGetValue(id, out var data) && !string.IsNullOrEmpty(data.type)
            ? data.type
            : "Image";

    /// <summary>
    /// Returns ordered CSV row IDs for character dialogue.
    /// If prefix is specified, matches rows from Dialogue or Text CSVs whose ID starts with prefix;
    /// otherwise returns rows explicitly imported from Dialogue CSV or marked type 'dialogue'/'speech'/'line'.
    /// </summary>
    public List<string> GetDialogueIDs(string prefix = "")
    {
        var result = new List<string>();
        List<string> source = string.IsNullOrEmpty(prefix) ? orderedDialogueIDs : (orderedDialogueIDs.Count > 0 ? orderedDialogueIDs : orderedTextIDs);

        if (!string.IsNullOrEmpty(prefix))
        {
            foreach (string id in orderedDialogueIDs)
            {
                if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !result.Contains(id))
                    result.Add(id);
            }
            foreach (string id in orderedTextIDs)
            {
                if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !result.Contains(id))
                    result.Add(id);
            }
            return result;
        }

        result.AddRange(source);
        return result;
    }

    /// <summary>
    /// Loads a language-specific AudioClip named by ID from Resources/Audio/{id}_{lang}, Resources/Audio/{id},
    /// Resources/{id}_{lang}, or Resources/{id}.
    /// </summary>
    public AudioClip GetLocalizedAudioClip(string id, string languageOverride = null)
    {
        if (string.IsNullOrEmpty(id)) return null;
        string lang = string.IsNullOrEmpty(languageOverride) ? currentLanguage : languageOverride;

        AudioClip clip = Resources.Load<AudioClip>($"Audio/{id}_{lang}");
        if (clip != null) return clip;

        clip = Resources.Load<AudioClip>($"Audio/{id}");
        if (clip != null) return clip;

        clip = Resources.Load<AudioClip>($"{id}_{lang}");
        if (clip != null) return clip;

        return Resources.Load<AudioClip>(id);
    }

    /// <summary>
    /// Switches the active project language, persists to PlayerPrefs, refreshes all UI/Quiz/ADA elements,
    /// and notifies character dialogue controllers so spoken audio and subtitles switch languages too.
    /// </summary>
    public void SwitchLanguage(string newLang)
    {
        if (string.IsNullOrWhiteSpace(newLang)) return;

        currentLanguage = newLang.Trim();
        PlayerPrefs.SetString(playerPrefsLanguageKey, currentLanguage);
        PlayerPrefs.Save();

        foreach (var a in activeAccessibleObjects) if (a != null) a.RefreshAccessibility();
        foreach (var q in activeQuizzes) if (q != null) q.RefreshQuizText();
        foreach (var e in activeElements) if (e != null) e.Refresh();

        OnLanguageChanged?.Invoke(currentLanguage);
        AccessibleObject.Speak($"Language changed to {currentLanguage}.");
    }

    /// <summary>
    /// Cycles through the languages discovered in the loaded CSV headers (useful for a single toggle button).
    /// </summary>
    public void CycleLanguage()
    {
        if (availableLanguages.Count == 0) return;
        int idx = availableLanguages.FindIndex(l => string.Equals(l, currentLanguage, StringComparison.OrdinalIgnoreCase));
        int nextIdx = (idx + 1) % availableLanguages.Count;
        SwitchLanguage(availableLanguages[nextIdx]);
    }

    /// <summary>
    /// Switches language by index in AvailableLanguages (useful for TMP_Dropdown.onValueChanged).
    /// </summary>
    public void SwitchLanguageByIndex(int index)
    {
        if (index < 0 || index >= availableLanguages.Count) return;
        SwitchLanguage(availableLanguages[index]);
    }

    public void RegisterAccessibleObject(AccessibleObject a) { if (a != null && !activeAccessibleObjects.Contains(a)) activeAccessibleObjects.Add(a); }
    public void DeregisterAccessibleObject(AccessibleObject a) => activeAccessibleObjects.Remove(a);
    public void RegisterQuiz(UnifiedQuizController q) { if (q != null && !activeQuizzes.Contains(q)) activeQuizzes.Add(q); }
    public void DeregisterQuiz(UnifiedQuizController q) => activeQuizzes.Remove(q);
    public void RegisterElement(LocalizedElement e) { if (e != null && !activeElements.Contains(e)) activeElements.Add(e); }
    public void DeregisterElement(LocalizedElement e) => activeElements.Remove(e);

    /// <summary>
    /// Parses vertical quiz format (AquaData_Questions): rows whose ID starts with targetQuizID
    /// with an empty Answer column define questions, followed by answer rows sharing that questionID prefix.
    /// </summary>
    public List<UnifiedQuizController.QuestionData> GetQuizQuestions(string targetQuizID)
    {
        var list = new List<UnifiedQuizController.QuestionData>();
        string[] rows = Regex.Split(StripBom(rawQuizCSV), "\r\n|\r|\n");
        if (rows.Length <= 1) return list;

        UnifiedQuizController.QuestionData currentQ = null;

        for (int i = 1; i < rows.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(rows[i])) continue;
            string[] cols = Regex.Split(rows[i], ",(?=(?:[^\"]*\"[^\"]*\")*(?![^\"]*\"))");
            if (cols.Length < 4) continue;

            string id = cols[0].Trim().Trim('"');
            string finalQCol = cols[1].Trim().Trim('"').ToUpper();
            string answerCol = cols[2].Trim().Trim('"').ToUpper();
            string enText = UnescapeCSVCell(cols[3]);

            if (!string.IsNullOrEmpty(targetQuizID) && !id.StartsWith(targetQuizID, StringComparison.OrdinalIgnoreCase))
                continue;

            if (string.IsNullOrEmpty(answerCol))
            {
                currentQ = new UnifiedQuizController.QuestionData
                {
                    questionID = id,
                    baseQuestionText = enText,
                    translationID = id,
                    isFinalQuestion = (finalQCol == "TRUE" || finalQCol == "1")
                };
                list.Add(currentQ);
            }
            else if (currentQ != null && id.StartsWith(currentQ.questionID, StringComparison.OrdinalIgnoreCase))
            {
                var ans = new UnifiedQuizController.AnswerData
                {
                    baseAnswerText = enText,
                    translationID = id,
                    isCorrect = (answerCol == "TRUE" || answerCol == "1")
                };
                currentQ.answers.Add(ans);
            }
        }
        return list;
    }
}

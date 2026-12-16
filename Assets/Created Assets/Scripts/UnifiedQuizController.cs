using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.Networking;

/// <summary>
/// Controls a multi-question quiz panel with localization, audio playback, ADA screen-reader
/// announcements, keyboard Tab sync, and Google Apps Script response logging.
/// Works both with TranslationManager CSVs and standalone Inspector-configured questions.
/// </summary>
public class UnifiedQuizController : MonoBehaviour
{
    [System.Serializable]
    public class AnswerData
    {
        public string baseAnswerText;
        public string translationID;
        public bool isCorrect;
    }

    [System.Serializable]
    public class QuestionData
    {
        public string questionID;
        public string baseQuestionText;
        public string translationID;
        [Tooltip("Marks the last question in this quiz section so Next hides or restarts cleanly.")]
        public bool isFinalQuestion;
        public List<AnswerData> answers = new();

        [Header("SFX Overrides")]
        public AudioClip customCorrectSound;
        public AudioClip customIncorrectSound;
    }

    [Header("Quiz Configuration")]
    [Tooltip("Row ID prefix in AquaData_Questions CSV (e.g. 'System', 'Plant', 'Fish', 'FoodSafety').")]
    public string quizID = "System1";

    [Header("Data Sending")]
    [Tooltip("Google Apps Script Web App URL receiving JSON quiz telemetry.")]
    public string googleScriptURL = "https://script.google.com/macros/s/AKfycbwjO-oG53-_kMeeK0JC8EGOM6knbAu7oBgTWMlZ1_7KKnjrAJdN4NL0QWM9ewcMMsYF/exec";

    [Header("UI References")]
    public TMP_Text questionTitleText;
    public List<Button> answerButtons;
    public Button submitButton;
    public Button nextButton;
    public GameObject objectToEnableOnCompletion;

    [Header("Global Audio & Settings")]
    public AudioSource audioSource;
    public AudioSource questionAudioSource;
    public AudioClip defaultCorrectSound;
    public AudioClip defaultIncorrectSound;
    public bool showCorrectAnswerImmediately = true;

    [Header("Optional Audio UI Controls")]
    public Button replayAudioButton;
    public List<Button> stopAudioButtons = new List<Button>();

    [Header("Standardized UI Theme (Font, Opacity, Color, Size, ADA)")]
    [Tooltip("Optional shared UIThemeSettings asset (falls back to scene UIThemeManager or ADA defaults).")]
    public UIThemeSettings uiTheme;
    public bool applyUIThemeOnStart = true;
    public bool overrideQuizScaleFromTheme = false;
    [Tooltip("Optional background panel Image for the quiz root (auto-detected if left empty).")]
    public Image quizPanelBackground;

    // Runtime state tracking
    public List<QuestionData> questions = new();
    private int currentQuestionIndex = 0;
    private int attemptCount = 0;
    private int selectedAnswerIndex = -1;
    private bool isCurrentQuestionAnswered = false;
    private string[] baseAnswerNames;

    private void OnEnable()
    {
        if (TranslationManager.Instance != null) TranslationManager.Instance.RegisterQuiz(this);
        RefreshNextButtonVisibility();
    }

    private void OnDisable()
    {
        if (TranslationManager.Instance != null) TranslationManager.Instance.DeregisterQuiz(this);
    }

    private void Start()
    {
        if (audioSource == null) audioSource = AutoAddedComponentTracker.AddComponentTracked<AudioSource>(gameObject, nameof(UnifiedQuizController));
        if (questionAudioSource == null)
        {
            questionAudioSource = AutoAddedComponentTracker.AddComponentTracked<AudioSource>(gameObject, nameof(UnifiedQuizController));
            questionAudioSource.playOnAwake = false;
        }

        // Bind answer choice buttons.
        for (int i = 0; i < answerButtons.Count; i++)
        {
            int index = i;
            if (answerButtons[i] != null)
                answerButtons[i].onClick.AddListener(() => OnAnswerSelected(index));
        }

        if (submitButton != null) submitButton.onClick.AddListener(OnSubmit);
        if (nextButton != null) nextButton.onClick.AddListener(OnNextClicked);

        if (replayAudioButton != null) replayAudioButton.onClick.AddListener(PlayCurrentQuestionAudio);
        foreach (Button btn in stopAudioButtons)
        {
            if (btn != null) btn.onClick.AddListener(StopCurrentQuestionAudio);
        }

        // Cache base accessibility labels (e.g. "Button A") before text is populated.
        baseAnswerNames = new string[answerButtons.Count];
        for (int i = 0; i < answerButtons.Count; i++)
        {
            if (answerButtons[i] != null)
            {
                AccessibleObject accObj = answerButtons[i].GetComponent<AccessibleObject>();
                if (accObj != null) baseAnswerNames[i] = accObj.accessibleName;
            }
        }

        if (applyUIThemeOnStart)
            ApplyQuizTheme();

        // Load questions from CSV if available; otherwise keep Inspector-configured questions.
        if (TranslationManager.Instance != null)
        {
            var csvQuestions = TranslationManager.Instance.GetQuizQuestions(quizID);
            if (csvQuestions != null && csvQuestions.Count > 0)
            {
                questions = csvQuestions;
            }
        }

        if (questions != null && questions.Count > 0)
        {
            LoadQuestion(0);
        }
    }

    private void LoadQuestion(int index)
    {
        currentQuestionIndex = index;
        isCurrentQuestionAnswered = false;
        attemptCount = 0;
        selectedAnswerIndex = -1;

        QuestionData currentData = questions[index];

        UIThemeSettings theme = ResolveQuizTheme();
        // Show only the buttons needed for this question's answer count.
        for (int i = 0; i < answerButtons.Count; i++)
        {
            if (answerButtons[i] == null) continue;
            if (i < currentData.answers.Count)
            {
                answerButtons[i].gameObject.SetActive(true);
                ApplyAnswerButtonVisualState(answerButtons[i], theme.buttonNormalColor, theme);
            }
            else
            {
                answerButtons[i].gameObject.SetActive(false);
            }
        }

        if (submitButton != null) submitButton.gameObject.SetActive(true);
        if (nextButton != null) nextButton.gameObject.SetActive(false);

        RefreshQuizText();

        // Reset keyboard Tab cursor to the question title so screen readers start at the top.
        if (questionTitleText != null)
        {
            AccessibleObject titleAccObj = questionTitleText.GetComponent<AccessibleObject>();
            if (titleAccObj != null)
            {
                titleAccObj.accessibleRole = "Text";
                titleAccObj.accessibleFunction = "Quiz Question";

                AccessibilityTabManager[] allManagers = FindObjectsByType<AccessibilityTabManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var manager in allManagers)
                {
                    if (manager.navigableItems.Contains(titleAccObj))
                    {
                        manager.SetSilentTabIndex(titleAccObj);
                        break;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Resolves localized CSV text first, falling back to Inspector baseText, then existing UI label text.
    /// </summary>
    private static string ResolveText(string translationID, string baseText, string fallback = "")
    {
        if (!string.IsNullOrEmpty(translationID) && TranslationManager.Instance != null)
        {
            string translated = TranslationManager.Instance.GetText(translationID);
            if (!string.IsNullOrEmpty(translated) && translated != translationID)
                return translated;
        }

        if (!string.IsNullOrEmpty(baseText))
            return baseText;

        return fallback;
    }

    /// <summary>
    /// Refreshes question/answer text, ADA accessibility names, and localized question audio.
    /// Called automatically when switching questions or changing languages.
    /// </summary>
    public void RefreshQuizText()
    {
        if (questions == null || questions.Count == 0 || currentQuestionIndex >= questions.Count) return;
        QuestionData currentData = questions[currentQuestionIndex];

        string existingTitle = questionTitleText != null ? questionTitleText.text : "";
        string finalTitleText = ResolveText(currentData.translationID, currentData.baseQuestionText, existingTitle);
        if (questionTitleText != null) questionTitleText.text = finalTitleText;

        for (int i = 0; i < currentData.answers.Count && i < answerButtons.Count; i++)
        {
            if (answerButtons[i] == null) continue;
            TMP_Text btnText = answerButtons[i].GetComponentInChildren<TMP_Text>(true);
            string existingAns = btnText != null ? btnText.text : "";
            string finalText = ResolveText(currentData.answers[i].translationID, currentData.answers[i].baseAnswerText, existingAns);

            if (btnText != null) btnText.text = finalText;

            AccessibleObject accObj = answerButtons[i].GetComponent<AccessibleObject>();
            if (accObj != null && baseAnswerNames != null && i < baseAnswerNames.Length)
            {
                accObj.accessibleName = string.IsNullOrEmpty(baseAnswerNames[i])
                    ? finalText
                    : $"{baseAnswerNames[i]}, {finalText}";
            }
        }

        if (questionTitleText != null)
        {
            AccessibleObject titleAccObj = questionTitleText.GetComponent<AccessibleObject>();
            if (titleAccObj != null) titleAccObj.accessibleName = finalTitleText;
        }
        AccessibleObject.Speak(finalTitleText);

        PlayCurrentQuestionAudio();
    }

    private void OnAnswerSelected(int index)
    {
        if (isCurrentQuestionAnswered) return;
        selectedAnswerIndex = index;

        UIThemeSettings theme = ResolveQuizTheme();
        for (int i = 0; i < questions[currentQuestionIndex].answers.Count && i < answerButtons.Count; i++)
        {
            if (answerButtons[i] != null)
                ApplyAnswerButtonVisualState(answerButtons[i], theme.buttonNormalColor, theme);
        }

        if (answerButtons[index] != null)
            ApplyAnswerButtonVisualState(answerButtons[index], theme.quizSelectedColor, theme);

        TMP_Text btnText = answerButtons[index] != null ? answerButtons[index].GetComponentInChildren<TMP_Text>(true) : null;
        string answerText = ResolveText(
            questions[currentQuestionIndex].answers[index].translationID,
            questions[currentQuestionIndex].answers[index].baseAnswerText,
            btnText != null ? btnText.text : ""
        );

        AccessibleObject.Speak($"Selected: {answerText}, tab further for submit button");
    }

    private void OnSubmit()
    {
        if (selectedAnswerIndex == -1)
        {
            AccessibleObject.Speak("Please select an answer before submitting.");
            return;
        }

        attemptCount++;
        QuestionData currentData = questions[currentQuestionIndex];
        bool isCorrect = currentData.answers[selectedAnswerIndex].isCorrect;
        string announcement = isCorrect ? "Correct. " : "Incorrect. ";

        int correctAnswerIndex = -1;
        for (int i = 0; i < currentData.answers.Count; i++)
        {
            if (currentData.answers[i].isCorrect)
            {
                correctAnswerIndex = i;
                break;
            }
        }

        UIThemeSettings theme = ResolveQuizTheme();
        if (isCorrect)
        {
            if (answerButtons[selectedAnswerIndex] != null)
                ApplyAnswerButtonVisualState(answerButtons[selectedAnswerIndex], theme.quizCorrectColor, theme);
            PlaySound(currentData.customCorrectSound != null ? currentData.customCorrectSound : defaultCorrectSound);
            MarkQuestionAsAnswered(true, currentData);
        }
        else
        {
            if (answerButtons[selectedAnswerIndex] != null)
                ApplyAnswerButtonVisualState(answerButtons[selectedAnswerIndex], theme.quizIncorrectColor, theme);
            PlaySound(currentData.customIncorrectSound != null ? currentData.customIncorrectSound : defaultIncorrectSound);

            if (showCorrectAnswerImmediately && correctAnswerIndex != -1 && answerButtons[correctAnswerIndex] != null)
            {
                ApplyAnswerButtonVisualState(answerButtons[correctAnswerIndex], theme.quizCorrectColor, theme);
                MarkQuestionAsAnswered(false, currentData);
            }
        }

        if (nextButton != null && nextButton.gameObject.activeInHierarchy)
        {
            AccessibleObject nextAcc = nextButton.GetComponent<AccessibleObject>();
            if (nextAcc != null)
            {
                announcement += $"{nextAcc.accessibleName}, {nextAcc.accessibleRole}. {nextAcc.accessibleFunction}";
                AccessibilityTabManager[] allManagers = FindObjectsByType<AccessibilityTabManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var manager in allManagers)
                {
                    if (manager.navigableItems.Contains(nextAcc))
                    {
                        manager.SetSilentTabIndex(nextAcc);
                        break;
                    }
                }
            }
        }
        else if (currentData.isFinalQuestion)
        {
            announcement += "Quiz Complete.";
        }

        AccessibleObject.Speak(announcement);
    }

    private void MarkQuestionAsAnswered(bool correct, QuestionData currentData)
    {
        isCurrentQuestionAnswered = true;
        if (submitButton != null) submitButton.gameObject.SetActive(false);
        RefreshNextButtonVisibility();

        if (currentData.isFinalQuestion && objectToEnableOnCompletion != null)
            objectToEnableOnCompletion.SetActive(true);

        if (string.IsNullOrEmpty(googleScriptURL)) return;

        string playerID = "Player1";
        string selectedAnswerText = ResolveText(
            currentData.answers[selectedAnswerIndex].translationID,
            currentData.answers[selectedAnswerIndex].baseAnswerText
        );
        string buttonName = answerButtons[selectedAnswerIndex] != null ? answerButtons[selectedAnswerIndex].gameObject.name : "";

        StartCoroutine(SendDataToGoogle(
            playerID, quizID, currentData.questionID, correct, attemptCount, buttonName, selectedAnswerText, currentData.baseQuestionText
        ));
    }

    private void OnNextClicked()
    {
        if (!questions[currentQuestionIndex].isFinalQuestion && currentQuestionIndex < questions.Count - 1)
        {
            LoadQuestion(currentQuestionIndex + 1);
        }
        else
        {
            LoadQuestion(0);
        }
    }

    public void PlayCurrentQuestionAudio()
    {
        if (questionAudioSource == null || questions == null || currentQuestionIndex >= questions.Count) return;

        QuestionData currentData = questions[currentQuestionIndex];
        if (string.IsNullOrEmpty(currentData.translationID) || TranslationManager.Instance == null)
            return;

        AudioClip clipToPlay = TranslationManager.Instance.GetLocalizedAudioClip(currentData.translationID);
        if (clipToPlay != null)
        {
            if (questionAudioSource.isPlaying && questionAudioSource.clip == clipToPlay) return;
            questionAudioSource.clip = clipToPlay;
            questionAudioSource.Play();
        }
        else
        {
            questionAudioSource.Stop();
            questionAudioSource.clip = null;
        }
    }

    public void StopCurrentQuestionAudio()
    {
        if (questionAudioSource != null && questionAudioSource.isPlaying) questionAudioSource.Stop();
    }

    private void RefreshNextButtonVisibility()
    {
        if (nextButton == null) return;
        nextButton.gameObject.SetActive(isCurrentQuestionAnswered);
    }

    private void PlaySound(AudioClip clip)
    {
        if (clip != null && audioSource != null) audioSource.PlayOneShot(clip);
    }

    private UIThemeSettings ResolveQuizTheme(UIThemeSettings overrideSettings = null)
    {
        return UIThemeSettings.Resolve(overrideSettings != null ? overrideSettings : uiTheme);
    }

    [ContextMenu("Apply Quiz UI Theme Now")]
    public void ApplyQuizTheme(UIThemeSettings overrideSettings = null)
    {
        if (overrideSettings != null)
            uiTheme = overrideSettings;

        UIThemeSettings theme = ResolveQuizTheme();
        if (theme == null) return;

        if (overrideQuizScaleFromTheme)
        {
            Canvas rootCanvas = GetComponentInParent<Canvas>()?.rootCanvas;
            if (rootCanvas != null)
                rootCanvas.transform.localScale = Vector3.one * (0.001f * Mathf.Max(0.5f, theme.quizCanvasScaleMultiplier));
        }

        Image panelImg = quizPanelBackground != null
            ? quizPanelBackground
            : (GetComponent<Image>() ?? (questionTitleText != null ? questionTitleText.GetComponentInParent<Image>() : null));

        Color panelColor = theme.GetQuizPanelBackground();
        if (panelImg != null)
            panelImg.color = panelColor;

        if (questionTitleText != null)
        {
            theme.ApplyTextStyle(
                questionTitleText,
                theme.quizQuestionFontSize,
                theme.headingFontStyle,
                panelColor,
                theme.primaryTextColor);
        }

        for (int i = 0; i < answerButtons.Count; i++)
        {
            if (answerButtons[i] == null) continue;
            ApplyAnswerButtonVisualState(answerButtons[i], theme.buttonNormalColor, theme);
        }

        if (submitButton != null)
            theme.ApplyButtonStyle(submitButton, theme.buttonActiveColor, theme.quizAnswerFontSize);
        if (nextButton != null)
            theme.ApplyButtonStyle(nextButton, theme.buttonConfirmColor, theme.quizAnswerFontSize);
        if (replayAudioButton != null)
            theme.ApplyButtonStyle(replayAudioButton, theme.buttonNormalColor, theme.buttonFontSize);

        for (int i = 0; i < stopAudioButtons.Count; i++)
        {
            if (stopAudioButtons[i] != null)
                theme.ApplyButtonStyle(stopAudioButtons[i], theme.buttonDangerColor, theme.buttonFontSize);
        }
    }

    private static void ApplyAnswerButtonVisualState(Button btn, Color baseStateColor, UIThemeSettings theme)
    {
        if (btn == null || theme == null) return;
        theme.ApplyButtonStyle(btn, baseStateColor, theme.quizAnswerFontSize);
    }

    private IEnumerator SendDataToGoogle(string userID, string quizID, string questionID, bool correct, int attempts, string answerObjName, string answerText, string qText)
    {
        string jsonData = JsonUtility.ToJson(new QuizData
        {
            userID = userID, quizID = quizID, questionID = questionID, correct = correct,
            attempts = attempts, selectedAnswerObjectName = answerObjName,
            selectedAnswerText = answerText, questionText = qText
        });

        using (UnityWebRequest www = new UnityWebRequest(googleScriptURL, "POST"))
        {
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(jsonData);
            www.uploadHandler = new UploadHandlerRaw(bodyRaw);
            www.downloadHandler = new DownloadHandlerBuffer();
            www.SetRequestHeader("Content-Type", "text/plain");

            yield return www.SendWebRequest();

            if (www.result != UnityWebRequest.Result.Success) Debug.LogError("Error sending data: " + www.error);
        }
    }

    [System.Serializable]
    public class QuizData
    {
        public string userID; public string quizID; public string questionID;
        public bool correct; public int attempts; public string selectedAnswerObjectName;
        public string selectedAnswerText; public string questionText;
    }
}

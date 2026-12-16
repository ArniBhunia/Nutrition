using System;
using System.Collections.Generic;
using Heartland.Accessibility;
using Heartland.Core;
using Heartland.Localization;
using Heartland.Theming;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Heartland.Quiz
{
    using AccessibleObject = Heartland.Accessibility.AccessibleObject;
    using AccessibilityTabManager = Heartland.Accessibility.AccessibilityTabManager;
    using TranslationManager = Heartland.Localization.TranslationManager;
    using UIThemeSettings = Heartland.Theming.UIThemeSettings;
    /// <summary>
    /// Standardized localized quiz controller using TranslationManager CSVs, UIThemeSettings,
    /// AccessibilityTabManager, and GoogleSheetsTelemetryClient + HeartlandEndpointsConfig.
    /// </summary>
    public class UnifiedQuizController : MonoBehaviour, IThemeableUI
    {
        [Header("Quiz Configuration")]
        public string quizID = "System1";

        [Header("Data Sending")]
        [SerializeField] private HeartlandEndpointsConfig endpointsConfig;
        [SerializeField] private string googleScriptURLOverride = "";

        [Header("UI References")]
        public TMP_Text questionTitleText;
        public List<Button> answerButtons = new List<Button>();
        public Button submitButton;
        public Button nextButton;
        public GameObject objectToEnableOnCompletion;

        [Header("Audio & Settings")]
        public AudioSource audioSource;
        public AudioSource questionAudioSource;
        public AudioClip defaultCorrectSound;
        public AudioClip defaultIncorrectSound;
        public bool showCorrectAnswerImmediately = true;

        [Header("Optional Audio UI Controls")]
        public Button replayAudioButton;
        public List<Button> stopAudioButtons = new List<Button>();

        [Header("Standardized UI Theme")]
        public UIThemeSettings uiTheme;
        public bool applyUIThemeOnStart = true;
        public bool overrideQuizScaleFromTheme = false;
        public Image quizPanelBackground;

        public List<QuizQuestionRecord> questions = new List<QuizQuestionRecord>();

        [Header("Completion Events")]
        public UnityEvent OnQuizCompleted;
        public event Action QuizCompleted;

        private int currentQuestionIndex;
        private int attemptCount;
        private int selectedAnswerIndex = -1;
        private bool isCurrentQuestionAnswered;
        private string[] baseAnswerNames;

        private void OnEnable()
        {
            if (TranslationManager.Instance != null)
                TranslationManager.Instance.OnLanguageChanged += HandleLanguageChanged;
            if (nextButton != null) nextButton.gameObject.SetActive(isCurrentQuestionAnswered);
        }

        private void OnDisable()
        {
            if (TranslationManager.Instance != null)
                TranslationManager.Instance.OnLanguageChanged -= HandleLanguageChanged;
        }

        private void HandleLanguageChanged(string _) => RefreshQuizText();

        private void Start()
        {
            if (audioSource == null)
                audioSource = HeartlandComponentTracker.AddComponentTracked<AudioSource>(gameObject, nameof(UnifiedQuizController));
            if (questionAudioSource == null)
            {
                questionAudioSource = HeartlandComponentTracker.AddComponentTracked<AudioSource>(gameObject, nameof(UnifiedQuizController));
                questionAudioSource.playOnAwake = false;
            }

            for (int i = 0; i < answerButtons.Count; i++)
            {
                int index = i;
                if (answerButtons[i] != null) answerButtons[i].onClick.AddListener(() => OnAnswerSelected(index));
            }
            if (submitButton != null) submitButton.onClick.AddListener(OnSubmit);
            if (nextButton != null) nextButton.onClick.AddListener(OnNextClicked);
            if (replayAudioButton != null) replayAudioButton.onClick.AddListener(PlayCurrentQuestionAudio);
            foreach (Button btn in stopAudioButtons) if (btn != null) btn.onClick.AddListener(StopCurrentQuestionAudio);

            baseAnswerNames = new string[answerButtons.Count];
            for (int i = 0; i < answerButtons.Count; i++)
                if (answerButtons[i] != null && answerButtons[i].GetComponent<AccessibleObject>() is AccessibleObject ao)
                    baseAnswerNames[i] = ao.accessibleName;

            if (applyUIThemeOnStart) ApplyTheme(null);

            if (TranslationManager.Instance != null)
            {
                var csvQuestions = TranslationManager.Instance.GetQuizQuestions(quizID);
                if (csvQuestions != null && csvQuestions.Count > 0) questions = csvQuestions;
            }

            if (questions != null && questions.Count > 0) LoadQuestion(0);
        }

        public void ResetAndStartQuiz()
        {
            if (questions != null && questions.Count > 0)
                LoadQuestion(0);
        }

        private void LoadQuestion(int index)
        {
            currentQuestionIndex = index;
            isCurrentQuestionAnswered = false;
            attemptCount = 0;
            selectedAnswerIndex = -1;

            QuizQuestionRecord currentData = questions[index];
            UIThemeSettings theme = UIThemeSettings.Resolve(uiTheme);

            for (int i = 0; i < answerButtons.Count; i++)
            {
                if (answerButtons[i] == null) continue;
                bool active = i < currentData.answers.Count;
                answerButtons[i].gameObject.SetActive(active);
                if (active) theme.ApplyButtonStyle(answerButtons[i], theme.buttonNormalColor, theme.quizAnswerFontSize);
            }

            if (submitButton != null) submitButton.gameObject.SetActive(true);
            if (nextButton != null) nextButton.gameObject.SetActive(false);

            RefreshQuizText();

            if (questionTitleText != null && questionTitleText.GetComponent<AccessibleObject>() is AccessibleObject titleAcc)
            {
                titleAcc.accessibleRole = "Text";
                titleAcc.accessibleFunction = "Quiz Question";
                foreach (var mgr in FindObjectsByType<AccessibilityTabManager>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (mgr.navigableItems.Contains(titleAcc)) { mgr.SetSilentTabIndex(titleAcc); break; }
            }
        }

        private static string ResolveText(string translationID, string baseText, string fallback = "")
        {
            if (!string.IsNullOrEmpty(translationID) && TranslationManager.Instance != null)
            {
                string translated = TranslationManager.Instance.GetText(translationID);
                if (!string.IsNullOrEmpty(translated) && translated != translationID) return translated;
            }
            return !string.IsNullOrEmpty(baseText) ? baseText : fallback;
        }

        public void RefreshQuizText()
        {
            if (questions == null || questions.Count == 0 || currentQuestionIndex >= questions.Count) return;
            QuizQuestionRecord q = questions[currentQuestionIndex];

            string finalTitle = ResolveText(q.translationID, q.baseQuestionText, questionTitleText != null ? questionTitleText.text : string.Empty);
            if (questionTitleText != null) questionTitleText.text = finalTitle;

            for (int i = 0; i < q.answers.Count && i < answerButtons.Count; i++)
            {
                if (answerButtons[i] == null) continue;
                TMP_Text btnText = answerButtons[i].GetComponentInChildren<TMP_Text>(true);
                string finalAns = ResolveText(q.answers[i].translationID, q.answers[i].baseAnswerText, btnText != null ? btnText.text : string.Empty);
                if (btnText != null) btnText.text = finalAns;

                if (answerButtons[i].GetComponent<AccessibleObject>() is AccessibleObject ao && baseAnswerNames != null && i < baseAnswerNames.Length)
                    ao.accessibleName = string.IsNullOrEmpty(baseAnswerNames[i]) ? finalAns : $"{baseAnswerNames[i]}, {finalAns}";
            }

            if (questionTitleText != null && questionTitleText.GetComponent<AccessibleObject>() is AccessibleObject titleAcc)
                titleAcc.accessibleName = finalTitle;

            AccessibleObject.Speak(finalTitle);
            PlayCurrentQuestionAudio();
        }

        private void OnAnswerSelected(int index)
        {
            if (isCurrentQuestionAnswered) return;
            selectedAnswerIndex = index;

            UIThemeSettings theme = UIThemeSettings.Resolve(uiTheme);
            for (int i = 0; i < questions[currentQuestionIndex].answers.Count && i < answerButtons.Count; i++)
                if (answerButtons[i] != null) theme.ApplyButtonStyle(answerButtons[i], theme.buttonNormalColor, theme.quizAnswerFontSize);

            if (answerButtons[index] != null)
                theme.ApplyButtonStyle(answerButtons[index], theme.quizSelectedColor, theme.quizAnswerFontSize);

            TMP_Text btnText = answerButtons[index]?.GetComponentInChildren<TMP_Text>(true);
            string ansText = ResolveText(questions[currentQuestionIndex].answers[index].translationID, questions[currentQuestionIndex].answers[index].baseAnswerText, btnText != null ? btnText.text : string.Empty);
            AccessibleObject.Speak($"Selected: {ansText}, tab further for submit button");
        }

        private void OnSubmit()
        {
            if (selectedAnswerIndex == -1) { AccessibleObject.Speak("Please select an answer before submitting."); return; }

            attemptCount++;
            QuizQuestionRecord currentData = questions[currentQuestionIndex];
            bool isCorrect = currentData.answers[selectedAnswerIndex].isCorrect;
            string announcement = isCorrect ? "Correct. " : "Incorrect. ";

            int correctIdx = currentData.answers.FindIndex(a => a.isCorrect);
            UIThemeSettings theme = UIThemeSettings.Resolve(uiTheme);

            if (isCorrect)
            {
                if (answerButtons[selectedAnswerIndex] != null) theme.ApplyButtonStyle(answerButtons[selectedAnswerIndex], theme.quizCorrectColor, theme.quizAnswerFontSize);
                if ((currentData.customCorrectSound ?? defaultCorrectSound) is AudioClip c && audioSource != null) audioSource.PlayOneShot(c);
                MarkQuestionAsAnswered(true, currentData);
            }
            else
            {
                if (answerButtons[selectedAnswerIndex] != null) theme.ApplyButtonStyle(answerButtons[selectedAnswerIndex], theme.quizIncorrectColor, theme.quizAnswerFontSize);
                if ((currentData.customIncorrectSound ?? defaultIncorrectSound) is AudioClip c && audioSource != null) audioSource.PlayOneShot(c);

                if (showCorrectAnswerImmediately && correctIdx >= 0 && answerButtons[correctIdx] != null)
                {
                    theme.ApplyButtonStyle(answerButtons[correctIdx], theme.quizCorrectColor, theme.quizAnswerFontSize);
                    MarkQuestionAsAnswered(false, currentData);
                }
            }

            if (nextButton != null && nextButton.gameObject.activeInHierarchy && nextButton.GetComponent<AccessibleObject>() is AccessibleObject nextAcc)
            {
                announcement += $"{nextAcc.accessibleName}, {nextAcc.accessibleRole}. {nextAcc.accessibleFunction}";
                foreach (var mgr in FindObjectsByType<AccessibilityTabManager>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (mgr.navigableItems.Contains(nextAcc)) { mgr.SetSilentTabIndex(nextAcc); break; }
            }
            else if (currentData.isFinalQuestion) announcement += "Quiz Complete.";

            AccessibleObject.Speak(announcement);
        }

        private void MarkQuestionAsAnswered(bool correct, QuizQuestionRecord currentData)
        {
            isCurrentQuestionAnswered = true;
            if (submitButton != null) submitButton.gameObject.SetActive(false);
            if (nextButton != null) nextButton.gameObject.SetActive(true);
            if (currentData.isFinalQuestion)
            {
                if (objectToEnableOnCompletion != null) objectToEnableOnCompletion.SetActive(true);
                QuizCompleted?.Invoke();
                OnQuizCompleted?.Invoke();
            }

            HeartlandEndpointsConfig cfg = HeartlandEndpointsConfig.Resolve(endpointsConfig);
            string url = !string.IsNullOrWhiteSpace(googleScriptURLOverride) ? googleScriptURLOverride : (cfg != null ? cfg.quizTelemetryUrl : string.Empty);
            if (string.IsNullOrEmpty(url)) return;

            string ansText = ResolveText(currentData.answers[selectedAnswerIndex].translationID, currentData.answers[selectedAnswerIndex].baseAnswerText);
            string payload = JsonUtility.ToJson(new QuizData
            {
                userID = "Player1", quizID = quizID, questionID = currentData.questionID,
                correct = correct, attempts = attemptCount,
                selectedAnswerObjectName = answerButtons[selectedAnswerIndex] != null ? answerButtons[selectedAnswerIndex].gameObject.name : string.Empty,
                selectedAnswerText = ansText, questionText = currentData.baseQuestionText
            });
            GoogleSheetsTelemetryClient.PostJson(this, url, payload, nameof(UnifiedQuizController));
        }

        private void OnNextClicked() => LoadQuestion(!questions[currentQuestionIndex].isFinalQuestion && currentQuestionIndex < questions.Count - 1 ? currentQuestionIndex + 1 : 0);

        public void PlayCurrentQuestionAudio()
        {
            if (questionAudioSource == null || questions == null || currentQuestionIndex >= questions.Count) return;
            QuizQuestionRecord q = questions[currentQuestionIndex];
            if (string.IsNullOrEmpty(q.translationID) || TranslationManager.Instance == null) return;

            AudioClip clip = TranslationManager.Instance.GetLocalizedAudioClip(q.translationID);
            if (clip != null)
            {
                if (questionAudioSource.isPlaying && questionAudioSource.clip == clip) return;
                questionAudioSource.clip = clip;
                questionAudioSource.Play();
            }
            else { questionAudioSource.Stop(); questionAudioSource.clip = null; }
        }

        public void StopCurrentQuestionAudio() { if (questionAudioSource != null && questionAudioSource.isPlaying) questionAudioSource.Stop(); }

        [ContextMenu("Apply Quiz UI Theme Now")]
        public void ApplyThemeMenu() => ApplyTheme(null);

        public void ApplyTheme(UIThemeSettings overrideSettings)
        {
            if (overrideSettings != null) uiTheme = overrideSettings;
            UIThemeSettings theme = UIThemeSettings.Resolve(uiTheme);
            if (theme == null) return;

            if (overrideQuizScaleFromTheme && GetComponentInParent<Canvas>()?.rootCanvas is Canvas rootCanvas)
                rootCanvas.transform.localScale = Vector3.one * (0.001f * Mathf.Max(0.5f, theme.quizCanvasScaleMultiplier));

            Image panelImg = quizPanelBackground != null ? quizPanelBackground : (GetComponent<Image>() ?? questionTitleText?.GetComponentInParent<Image>());
            Color panelColor = theme.GetQuizPanelBackground();
            if (panelImg != null) panelImg.color = panelColor;

            if (questionTitleText != null)
                theme.ApplyTextStyle(questionTitleText, theme.quizQuestionFontSize, theme.headingFontStyle, panelColor, theme.primaryTextColor);

            foreach (Button b in answerButtons)
                if (b != null) theme.ApplyButtonStyle(b, theme.buttonNormalColor, theme.quizAnswerFontSize);

            if (submitButton != null) theme.ApplyButtonStyle(submitButton, theme.buttonActiveColor, theme.quizAnswerFontSize);
            if (nextButton != null) theme.ApplyButtonStyle(nextButton, theme.buttonConfirmColor, theme.quizAnswerFontSize);
            if (replayAudioButton != null) theme.ApplyButtonStyle(replayAudioButton, theme.buttonNormalColor, theme.buttonFontSize);
            foreach (Button b in stopAudioButtons) if (b != null) theme.ApplyButtonStyle(b, theme.buttonDangerColor, theme.buttonFontSize);
        }

        [Serializable]
        public class QuizData
        {
            public string userID; public string quizID; public string questionID;
            public bool correct; public int attempts; public string selectedAnswerObjectName;
            public string selectedAnswerText; public string questionText;
        }
    }
}

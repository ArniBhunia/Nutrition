using UnityEngine;
using Bozo.ModularCharacters.CrossPlatform;

/// <summary>
/// Scene-level coordinator for UIThemeSettings. Assign a single UIThemeSettings asset here
/// (or tweak values and apply) to standardize Font, Opacity, Color, Size, and ADA compliance
/// across the Customizer UI, Subtitle UI, Quiz Prefab UI, and any UIThemeApplier components.
/// </summary>
[DisallowMultipleComponent]
public class UIThemeManager : MonoBehaviour
{
    public static UIThemeManager Instance { get; private set; }

    [Header("Shared Theme Asset")]
    [SerializeField] private UIThemeSettings activeTheme;
    [SerializeField] private bool applyToAllSceneUIsOnStart = true;

    public UIThemeSettings ActiveTheme => activeTheme;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
    }

    private void Start()
    {
        if (applyToAllSceneUIsOnStart)
            ApplyThemeToAllSceneUIs();
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        Instance = this;
    }
#endif

    public void SetTheme(UIThemeSettings newTheme, bool applyImmediately = true)
    {
        activeTheme = newTheme;
        if (applyImmediately)
            ApplyThemeToAllSceneUIs();
    }

    [ContextMenu("Apply UI Theme To All Scene UIs")]
    public void ApplyThemeToAllSceneUIs()
    {
        UIThemeSettings resolved = UIThemeSettings.Resolve(activeTheme);

        foreach (PresetOutfitCarouselCustomizer customizer in FindObjectsByType<PresetOutfitCarouselCustomizer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (customizer != null)
                customizer.ApplyUITheme(resolved);
        }

        foreach (CharacterDialogueController dialogue in FindObjectsByType<CharacterDialogueController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (dialogue != null)
                dialogue.ApplySubtitleTheme(resolved);
        }

        foreach (UnifiedQuizController quiz in FindObjectsByType<UnifiedQuizController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (quiz != null)
                quiz.ApplyQuizTheme(resolved);
        }

        foreach (UIThemeApplier applier in FindObjectsByType<UIThemeApplier>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (applier != null)
                applier.ApplyTheme(resolved);
        }
    }
}

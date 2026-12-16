using System;
using UnityEngine;

namespace Heartland.Theming
{
    public interface IThemeableUI
    {
        void ApplyTheme(UIThemeSettings theme);
    }

    /// <summary>
    /// Scene-level coordinator for UIThemeSettings. Broadcasts theme updates cleanly via IThemeableUI
    /// (decoupled from specific Customizer, Dialogue, or Quiz classes).
    /// </summary>
    [DisallowMultipleComponent]
    public class UIThemeManager : MonoBehaviour
    {
        public static UIThemeManager Instance { get; private set; }

        [Header("Shared Theme Asset")]
        [SerializeField] private UIThemeSettings activeTheme;
        [SerializeField] private bool applyToAllSceneUIsOnStart = true;

        public event Action<UIThemeSettings> OnThemeApplied;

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
        private void OnValidate() => Instance = this;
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
            foreach (MonoBehaviour mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (mb is IThemeableUI themeable)
                    themeable.ApplyTheme(resolved);
            }
            OnThemeApplied?.Invoke(resolved);
        }
    }
}

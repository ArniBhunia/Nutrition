using System.Threading.Tasks;
using Bozo.ModularCharacters;
using Heartland.Dialogue;
using UnityEngine;
using UnityEngine.Events;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Heartland.Character
{
    /// <summary>
    /// Owns single-character customization session state:
    /// - PlayerPrefs persistence (WebGL IndexedDB-safe)
    /// - Switching Animator between CharacterCreatorCTRL (Stance/Expression) and gameplay Animator
    /// - Capping merged texture size on WebGL / standalone XR
    /// - Coordinating UI roots and BoZoULipSyncBridge look-at state.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class CharacterCustomizationSession : MonoBehaviour
    {
        private const string DefaultCreatorCtrlPath = "Assets/BoZo_StylizedModularCharacters/Animations/CharacterCreatorCTRL.controller";

        [Header("Core References")]
        [SerializeField] private OutfitSystem character;
        [SerializeField] private BoZoULipSyncBridge uLipSyncBridge;

        [Header("Animator Controllers")]
        [SerializeField] private RuntimeAnimatorController customizationAnimatorController;
        [SerializeField] private RuntimeAnimatorController gameplayAnimatorController;
        [SerializeField] private bool switchAnimatorControllerForCustomization = true;

        [Header("UI Roots")]
        [SerializeField] private GameObject creatorUIRoot;
        [SerializeField] private GameObject dialogueUIRoot;

        [Header("Persistence (WebGL / VR Safe)")]
        [SerializeField] private string playerPrefsKey = "Heartland_Character_Save";
        [SerializeField] private bool loadSavedOnStart = true;
        [SerializeField] private bool saveOnFinishCustomization = true;

        [Header("Platform Performance")]
#pragma warning disable CS0414
        [SerializeField] private OutfitSystem.TextureSize webGLMaxTextureSize = OutfitSystem.TextureSize._1024;
        [SerializeField] private OutfitSystem.TextureSize xrMaxTextureSize = OutfitSystem.TextureSize._1024;
#pragma warning restore CS0414

        [Header("Mode")]
        [SerializeField] private bool startInCustomizationMode = true;

        [Header("Events")]
        public UnityEvent OnCustomizationStarted;
        public UnityEvent OnCustomizationFinished;
        public UnityEvent OnCharacterReadyToTalk;

        public OutfitSystem Character => character;
        public RuntimeAnimatorController CustomizationAnimatorController => customizationAnimatorController;
        public bool IsCustomizing { get; private set; }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (customizationAnimatorController == null)
                customizationAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(DefaultCreatorCtrlPath);
        }
#endif

        private void Awake()
        {
            if (character == null) character = PresetCarouselStageController.FindSceneMainCharacter();
            if (uLipSyncBridge == null && character != null) uLipSyncBridge = character.GetComponent<BoZoULipSyncBridge>();

            if (gameplayAnimatorController == null && character != null && character.animator != null)
            {
                RuntimeAnimatorController current = character.animator.runtimeAnimatorController;
                if (current != null && current != customizationAnimatorController)
                    gameplayAnimatorController = current;
            }

            ApplyPlatformTextureCap();
        }

        private async void Start()
        {
            bool managedByStage = startInCustomizationMode && FindFirstObjectByType<PresetCarouselStageController>() != null;
            if (!managedByStage && loadSavedOnStart && HasSavedCharacter())
                await LoadCharacterFromPrefs();

            if (startInCustomizationMode) EnterCustomizationMode();
            else FinishCustomization();
        }

        public void SetCreatorUIRoot(GameObject root) => creatorUIRoot = root;

        private void ApplyPlatformTextureCap()
        {
            if (character == null) return;
#if UNITY_WEBGL && !UNITY_EDITOR
            if ((int)character._textureSize > (int)webGLMaxTextureSize) character._textureSize = webGLMaxTextureSize;
            character.async = false;
#elif UNITY_ANDROID && !UNITY_EDITOR
            if ((int)character._textureSize > (int)xrMaxTextureSize) character._textureSize = xrMaxTextureSize;
#endif
        }

        public void EnterCustomizationMode()
        {
            IsCustomizing = true;

            if (switchAnimatorControllerForCustomization && character != null && character.animator != null && customizationAnimatorController != null)
            {
                if (gameplayAnimatorController == null && character.animator.runtimeAnimatorController != customizationAnimatorController)
                    gameplayAnimatorController = character.animator.runtimeAnimatorController;

                if (character.animator.runtimeAnimatorController != customizationAnimatorController)
                {
                    character.animator.runtimeAnimatorController = customizationAnimatorController;
                    character.animator.Rebind();
                    character.SetStance(character.stance);
                }
            }

            if (creatorUIRoot != null) creatorUIRoot.SetActive(true);
            if (dialogueUIRoot != null) dialogueUIRoot.SetActive(false);
            uLipSyncBridge?.SetLookAtEnabled(false);

            OnCustomizationStarted?.Invoke();
        }

        public void FinishCustomization()
        {
            if (saveOnFinishCustomization) SaveCharacterToPrefs();
            IsCustomizing = false;

            if (switchAnimatorControllerForCustomization && character != null && character.animator != null && gameplayAnimatorController != null)
            {
                if (character.animator.runtimeAnimatorController != gameplayAnimatorController)
                {
                    character.animator.runtimeAnimatorController = gameplayAnimatorController;
                    character.animator.Rebind();
                }
            }

            if (creatorUIRoot != null) creatorUIRoot.SetActive(false);
            if (dialogueUIRoot != null) dialogueUIRoot.SetActive(true);

            if (uLipSyncBridge != null)
            {
                uLipSyncBridge.RefreshRigBindings();
                uLipSyncBridge.SetLookAtEnabled(true);
            }

            OnCustomizationFinished?.Invoke();
            OnCharacterReadyToTalk?.Invoke();
        }

        public void SaveCharacterToPrefs()
        {
            if (character == null) return;
            CharacterData data = BMAC_SaveSystem.GetCharacterData(character);
            if (string.IsNullOrEmpty(data.characterName)) data.characterName = "PlayerCompanion";
            PlayerPrefs.SetString(playerPrefsKey, JsonUtility.ToJson(data));
            PlayerPrefs.Save();
        }

        public async Task<bool> LoadCharacterFromPrefs()
        {
            if (character == null || !HasSavedCharacter()) return false;
            string json = PlayerPrefs.GetString(playerPrefsKey, string.Empty);
            if (string.IsNullOrEmpty(json)) return false;

            CharacterData data = JsonUtility.FromJson<CharacterData>(json);
            if (data == null) return false;

            await character.LoadCharacter(data);
            uLipSyncBridge?.RefreshRigBindings();
            return true;
        }

        public bool HasSavedCharacter() =>
            PlayerPrefs.HasKey(playerPrefsKey) && !string.IsNullOrEmpty(PlayerPrefs.GetString(playerPrefsKey));

        public void DeleteSavedCharacter()
        {
            PlayerPrefs.DeleteKey(playerPrefsKey);
            PlayerPrefs.Save();
        }
    }
}

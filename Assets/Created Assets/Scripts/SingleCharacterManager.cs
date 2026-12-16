using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Bozo.ModularCharacters.CrossPlatform
{
    /// <summary>
    /// Manages a single customizable character across URP, VR, WebXR, and WebGL.
    /// Replaces file-system JSON/PNG saving with PlayerPrefs (IndexedDB-backed on WebGL)
    /// and coordinates switching between Customization mode (with Stance/Expression Animator support)
    /// and Talking/Gameplay mode (restoring Main.controller).
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class SingleCharacterManager : MonoBehaviour
    {
        private const string DefaultCreatorCtrlPath = "Assets/BoZo_StylizedModularCharacters/Animations/CharacterCreatorCTRL.controller";

        [Header("Core References")]
        [SerializeField] private OutfitSystem character;
        [SerializeField] private CharacterCreator characterCreator;
        [SerializeField] private BoZoULipSyncBridge uLipSyncBridge;

        [Header("Animator Controllers (Stance/Expression vs Talking)")]
        [Tooltip("Used during Bedroom customization so Stance and Expression sliders work (CharacterCreatorCTRL).")]
        [SerializeField] private RuntimeAnimatorController customizationAnimatorController;
        [Tooltip("Used after clicking Done (e.g. Main.controller). Auto-captured from the character Animator on Awake if empty.")]
        [SerializeField] private RuntimeAnimatorController gameplayAnimatorController;
        [SerializeField] private bool switchAnimatorControllerForCustomization = true;

        [Header("UI & Stage Roots")]
        [Tooltip("Root GameObject of the Character Creator UI (hidden when talking mode starts).")]
        [SerializeField] private GameObject creatorUIRoot;
        [Tooltip("Optional UI root shown during talking/interaction mode.")]
        [SerializeField] private GameObject dialogueUIRoot;

        [Header("Persistence (WebGL / VR Safe)")]
        [SerializeField] private string playerPrefsKey = "BoZo_SingleCharacter_Save";
        [SerializeField] private bool loadSavedOnStart = true;
        [SerializeField] private bool saveOnFinishCustomization = true;

        [Header("Platform Performance")]
        [Tooltip("Caps texture atlas resolution on WebGL/mobile VR to avoid GPU memory spikes.")]
        [SerializeField] private OutfitSystem.TextureSize webGLMaxTextureSize = OutfitSystem.TextureSize._1024;
        [SerializeField] private OutfitSystem.TextureSize xrMaxTextureSize = OutfitSystem.TextureSize._1024;

        [Header("Mode")]
        [SerializeField] private bool startInCustomizationMode = true;

        [Header("Events")]
        public UnityEvent OnCustomizationStarted;
        public UnityEvent OnCustomizationFinished;
        public UnityEvent OnCharacterReadyToTalk;

        public OutfitSystem Character => character;
        public bool IsCustomizing { get; private set; }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (customizationAnimatorController == null)
            {
                customizationAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(DefaultCreatorCtrlPath);
            }
        }
#endif

        private void Awake()
        {
            if (character == null)
                character = FindFirstObjectByType<OutfitSystem>();

            if (characterCreator == null)
                characterCreator = FindFirstObjectByType<CharacterCreator>();

            if (uLipSyncBridge == null && character != null)
                uLipSyncBridge = character.GetComponent<BoZoULipSyncBridge>();

            if (gameplayAnimatorController == null && character != null && character.animator != null)
            {
                RuntimeAnimatorController currentCtrl = character.animator.runtimeAnimatorController;
                if (currentCtrl != null && currentCtrl != customizationAnimatorController)
                    gameplayAnimatorController = currentCtrl;
            }

            ApplyPlatformTextureCap();
        }

        private async void Start()
        {
            if (loadSavedOnStart && HasSavedCharacter())
            {
                await LoadCharacterFromPrefs();
            }

            if (startInCustomizationMode)
                EnterCustomizationMode();
            else
                FinishCustomization();
        }

        private void ApplyPlatformTextureCap()
        {
            if (character == null) return;

#if UNITY_WEBGL && !UNITY_EDITOR
            if ((int)character._textureSize > (int)webGLMaxTextureSize)
                character._textureSize = webGLMaxTextureSize;
            character.async = false;
#elif UNITY_ANDROID && !UNITY_EDITOR
            if ((int)character._textureSize > (int)xrMaxTextureSize)
                character._textureSize = xrMaxTextureSize;
#endif
        }

        /// <summary>
        /// Enters customization mode: activates CharacterCreatorCTRL (so Stance and Expression sliders work),
        /// shows creator UI, and pauses active dialogue.
        /// </summary>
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

            if (characterCreator != null && character != null)
            {
                foreach (ExpressionSelect expr in characterCreator.GetComponentsInChildren<ExpressionSelect>(true))
                {
                    expr.outfitSystem = character;
                    expr.animator = character.animator;
                }
            }

            if (creatorUIRoot != null) creatorUIRoot.SetActive(true);
            if (dialogueUIRoot != null) dialogueUIRoot.SetActive(false);

            if (uLipSyncBridge != null)
                uLipSyncBridge.SetLookAtEnabled(false);

            OnCustomizationStarted?.Invoke();
        }

        /// <summary>
        /// Locks in the customized character, saves to PlayerPrefs, restores gameplayAnimatorController (Main.controller),
        /// hides the creator UI, and enables talking/look-at behavior.
        /// </summary>
        public void FinishCustomization()
        {
            if (saveOnFinishCustomization)
                SaveCharacterToPrefs();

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
            if (string.IsNullOrEmpty(data.characterName))
                data.characterName = "PlayerCompanion";

            string json = JsonUtility.ToJson(data);
            PlayerPrefs.SetString(playerPrefsKey, json);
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

            if (uLipSyncBridge != null)
                uLipSyncBridge.RefreshRigBindings();

            return true;
        }

        public bool HasSavedCharacter()
        {
            return PlayerPrefs.HasKey(playerPrefsKey) && !string.IsNullOrEmpty(PlayerPrefs.GetString(playerPrefsKey));
        }

        public void DeleteSavedCharacter()
        {
            PlayerPrefs.DeleteKey(playerPrefsKey);
            PlayerPrefs.Save();
        }
    }
}

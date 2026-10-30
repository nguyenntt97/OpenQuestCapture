# nullable enable

using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using RealityLog.Common;
using RealityLog.Network;
using OVR;

namespace RealityLog.UI
{
    /// <summary>
    /// Controls the recording menu visibility with Y button input.
    /// </summary>
    public class RecordingMenuController : MonoBehaviour
    {
        [Header("UI Elements")]
        [Tooltip("The recording menu panel GameObject (should have Canvas with OVROverlayCanvas)")]
        [SerializeField] private GameObject menuPanel = default!;

        [Tooltip("WorldSpaceMenuPositioner component to position menu in front of player when opened")]
        [SerializeField] private WorldSpaceMenuPositioner? menuPositioner = default!;

        [Header("Input Settings")]
        [Tooltip("Button to toggle menu (Y button on Quest controllers)")]
        [SerializeField] private OVRInput.Button toggleButton = OVRInput.Button.Four;

        [Tooltip("Controller to check for button input")]
        [SerializeField] private OVRInput.Controller controller = OVRInput.Controller.All;

        [Header("Exit Application")]
        [Tooltip("Button on Right Controller to exit the app by holding (Button.Two = B button)")]
        [SerializeField] private OVRInput.Button exitButton = OVRInput.Button.Two;

        [Tooltip("Hold duration in seconds to trigger app exit")]
        [SerializeField] private float exitHoldDuration = 1.2f;

        private float exitHoldTimer = 0f;
        private bool isMenuVisible = false;

        private CanvasGroup? menuCanvasGroup;
        private RecordingListManager? listManager;
        private Image? audioSlateBtnImage;
        private Button? audioSlateBtn;
        private TextMeshProUGUI? audioSlateBtnText;

        private void Start()
        {
            if (menuPanel != null)
            {
                // Ensure we have a CanvasGroup
                menuCanvasGroup = menuPanel.GetComponent<CanvasGroup>();

                // Ensure the GameObject is active so Oculus tracker works
                menuPanel.SetActive(true);
                
                // Add an explicit Exit App button in the menu header
                CreateExitButton();

                // Add Audio Slate (FM chirp sync) enable/disable option button in the menu header
                CreateAudioSlateToggleButton();

                // Add smart Server IP autofill & configuration bar at the bottom
                if (menuPanel.GetComponent<ServerSettingsUI>() == null)
                {
                    menuPanel.AddComponent<ServerSettingsUI>();
                }

                // Initialize state (hidden)
                UpdateMenuVisibility();
            }

            listManager = GetComponent<RecordingListManager>();
        }

        private void CreateExitButton()
        {
            try
            {
                if (menuPanel == null) return;

                var exitBtnObj = new GameObject("ExitAppButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
                exitBtnObj.transform.SetParent(menuPanel.transform, false);
                exitBtnObj.layer = menuPanel.layer;

                var rect = exitBtnObj.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(380f, 446f);
                rect.sizeDelta = new Vector2(160f, 55f);

                var img = exitBtnObj.GetComponent<Image>();
                img.color = new Color(0.85f, 0.2f, 0.2f, 0.95f);
                img.raycastTarget = true;

                var btn = exitBtnObj.GetComponent<Button>();
                var colors = btn.colors;
                colors.normalColor = new Color(0.85f, 0.2f, 0.2f, 0.95f);
                colors.highlightedColor = new Color(1.0f, 0.35f, 0.35f, 1f);
                colors.pressedColor = new Color(0.6f, 0.1f, 0.1f, 1f);
                btn.colors = colors;
                btn.onClick.AddListener(QuitApplication);

                var textObj = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                textObj.transform.SetParent(exitBtnObj.transform, false);
                textObj.layer = menuPanel.layer;

                var textRect = textObj.GetComponent<RectTransform>();
                textRect.anchorMin = Vector2.zero;
                textRect.anchorMax = Vector2.one;
                textRect.sizeDelta = Vector2.zero;

                var tmp = textObj.GetComponent<TextMeshProUGUI>();
                tmp.text = "Exit App";
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.fontSize = 24;
                tmp.fontStyle = FontStyles.Bold;
                tmp.color = Color.white;
                tmp.raycastTarget = false;

                // Copy font asset from existing TMP in menu to ensure proper rendering
                var existingTmp = menuPanel.GetComponentInChildren<TextMeshProUGUI>();
                if (existingTmp != null)
                {
                    tmp.font = existingTmp.font;
                    tmp.fontSharedMaterial = existingTmp.fontSharedMaterial;
                }

                Debug.Log($"[{Constants.LOG_TAG}] RecordingMenuController: Created Exit button successfully at {rect.anchoredPosition}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingMenuController: Could not create Exit button: {ex.Message}");
            }
        }

        private void CreateAudioSlateToggleButton()
        {
            try
            {
                if (menuPanel == null) return;

                // Ensure config is loaded so PlayerPrefs is synced
                var cfg = ServerConfig.LoadOrCreateDefault();
                AudioSlatePlayer.IsAudioSlateEnabled = cfg.EnableAudioSlate;

                var slateBtnObj = new GameObject("AudioSlateToggleButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
                slateBtnObj.transform.SetParent(menuPanel.transform, false);
                slateBtnObj.layer = menuPanel.layer;

                var rect = slateBtnObj.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(-340f, 446f);
                rect.sizeDelta = new Vector2(240f, 55f);

                audioSlateBtnImage = slateBtnObj.GetComponent<Image>();
                audioSlateBtnImage.raycastTarget = true;

                audioSlateBtn = slateBtnObj.GetComponent<Button>();
                audioSlateBtn.onClick.AddListener(ToggleAudioSlate);

                var textObj = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                textObj.transform.SetParent(slateBtnObj.transform, false);
                textObj.layer = menuPanel.layer;

                var textRect = textObj.GetComponent<RectTransform>();
                textRect.anchorMin = Vector2.zero;
                textRect.anchorMax = Vector2.one;
                textRect.sizeDelta = Vector2.zero;

                audioSlateBtnText = textObj.GetComponent<TextMeshProUGUI>();
                audioSlateBtnText.alignment = TextAlignmentOptions.Center;
                audioSlateBtnText.fontSize = 22;
                audioSlateBtnText.fontStyle = FontStyles.Bold;
                audioSlateBtnText.color = Color.white;
                audioSlateBtnText.raycastTarget = false;

                var existingTmp = menuPanel.GetComponentInChildren<TextMeshProUGUI>();
                if (existingTmp != null)
                {
                    audioSlateBtnText.font = existingTmp.font;
                    audioSlateBtnText.fontSharedMaterial = existingTmp.fontSharedMaterial;
                }

                UpdateAudioSlateButtonVisuals();
                Debug.Log($"[{Constants.LOG_TAG}] RecordingMenuController: Created Audio Slate toggle button at {rect.anchoredPosition}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingMenuController: Could not create Audio Slate button: {ex.Message}");
            }
        }

        public void ToggleAudioSlate()
        {
            bool newState = !AudioSlatePlayer.IsAudioSlateEnabled;
            AudioSlatePlayer.IsAudioSlateEnabled = newState;

            var cfg = ServerConfig.LoadOrCreateDefault();
            cfg.EnableAudioSlate = newState;
            cfg.Save();

            UpdateAudioSlateButtonVisuals();

            if (newState)
            {
                var player = FindFirstObjectByType<AudioSlatePlayer>();
                if (player == null)
                {
                    var rm = FindFirstObjectByType<RecordingManager>();
                    if (rm != null)
                    {
                        player = rm.gameObject.AddComponent<AudioSlatePlayer>();
                    }
                }
                if (player != null)
                {
                    player.PlayPreview();
                }
            }
        }

        private void UpdateAudioSlateButtonVisuals()
        {
            bool enabled = AudioSlatePlayer.IsAudioSlateEnabled;
            Color bgColor = enabled
                ? new Color(0.18f, 0.65f, 0.32f, 0.95f)
                : new Color(0.32f, 0.32f, 0.36f, 0.95f);

            if (audioSlateBtnImage != null)
            {
                audioSlateBtnImage.color = bgColor;
            }

            if (audioSlateBtn != null)
            {
                var colors = audioSlateBtn.colors;
                colors.normalColor = bgColor;
                colors.highlightedColor = Color.Lerp(bgColor, Color.white, 0.2f);
                colors.pressedColor = Color.Lerp(bgColor, Color.black, 0.2f);
                audioSlateBtn.colors = colors;
            }

            if (audioSlateBtnText != null)
            {
                audioSlateBtnText.text = enabled ? "Audio Slate: ON" : "Audio Slate: OFF";
            }
        }

        /// <summary>
        /// Quits the application cleanly.
        /// </summary>
        public void QuitApplication()
        {
            Debug.Log($"[{Constants.LOG_TAG}] RecordingMenuController: Quitting application...");
            Application.Quit();
        }

        private void Update()
        {
            if (OVRInput.GetDown(toggleButton, controller))
            {
                ToggleMenu();
            }

            // Hold B button on the Right Controller to exit immediately
            if (OVRInput.Get(exitButton, OVRInput.Controller.RTouch))
            {
                exitHoldTimer += Time.unscaledDeltaTime;
                if (exitHoldTimer >= exitHoldDuration)
                {
                    QuitApplication();
                }
            }
            else
            {
                exitHoldTimer = 0f;
            }
        }

        /// <summary>
        /// Toggles the recording menu visibility.
        /// </summary>
        public void ToggleMenu()
        {
            isMenuVisible = !isMenuVisible;
            
            if (menuPanel != null)
            {
                if (listManager != null)
                {
                    listManager.RefreshRecordings();
                }
                UpdateMenuVisibility();
                
                if (isMenuVisible)
                {
                    Debug.Log($"[{Constants.LOG_TAG}] RecordingMenuController: Menu opened");
                    
                    // Position menu in front of player when opening
                    if (menuPositioner != null)
                    {
                        menuPositioner.PositionInFront();
                    }
                    else
                    {
                        Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingMenuController: Menu opened but menuPositioner is null!");
                    }
                }
                else
                {
                    Debug.Log($"[{Constants.LOG_TAG}] RecordingMenuController: Menu closed");
                    if (menuPositioner != null)
                    {
                        menuPositioner.PositionAway();
                    }
                }
            }
        }

        private void UpdateMenuVisibility()
        {
            if (menuCanvasGroup != null)
            {
                menuCanvasGroup.alpha = isMenuVisible ? 1f : 0f;
                menuCanvasGroup.interactable = isMenuVisible;
                menuCanvasGroup.blocksRaycasts = isMenuVisible;
            }
        }

        /// <summary>
        /// Shows the recording menu.
        /// </summary>
        public void ShowMenu()
        {
            if (!isMenuVisible)
            {
                ToggleMenu();
            }
        }

        /// <summary>
        /// Hides the recording menu.
        /// </summary>
        public void HideMenu()
        {
            if (isMenuVisible)
            {
                ToggleMenu();
            }
        }

        private void OnValidate()
        {
            if (menuPanel == null)
                Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingMenuController: Missing menu panel GameObject reference!");
            if (menuPositioner == null)
                Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingMenuController: Missing menu positioner reference!");
        }
    }
}

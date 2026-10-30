# nullable enable

using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using RealityLog.Common;

namespace RealityLog.UI
{
    /// <summary>
    /// UI component representing a single recording in the list.
    /// </summary>
    public class RecordingListItemUI : MonoBehaviour
    {
        [Header("UI Elements")]
        [Tooltip("Text component displaying the recording directory name")]
        [SerializeField] private TextMeshProUGUI directoryNameText = default!;

        [Tooltip("Text component displaying the recording date/time")]
        [SerializeField] private TextMeshProUGUI dateText = default!;

        [Tooltip("Text component displaying the recording size")]
        [SerializeField] private TextMeshProUGUI sizeText = default!;

        [Header("Buttons")]
        [Tooltip("Button to delete this recording")]
        [SerializeField] private Button deleteButton = default!;

        [Tooltip("Button to export this recording (compress and move to Downloads)")]
        [SerializeField] private Button exportButton = default!;

        [Tooltip("Button to upload this recording to server over TCP")]
        [SerializeField] private Button? uploadButton = default;

        private TextMeshProUGUI? uploadButtonText;
        private Image? uploadButtonImage;
        private Color defaultUploadColor = new Color(0.2f, 0.45f, 0.75f, 1f);

        private string recordingDirectoryName = string.Empty;
        private RecordingListManager.RecordingInfo? recordingInfo = null;

        /// <summary>
        /// Event fired when delete button is clicked. Passes directory name.
        /// </summary>
        public event Action<string>? OnDeleteClicked;

        /// <summary>
        /// Event fired when export button is clicked. Passes directory name.
        /// </summary>
        public event Action<string>? OnExportClicked;

        /// <summary>
        /// Event fired when upload button is clicked. Passes directory name.
        /// </summary>
        public event Action<string>? OnUploadClicked;

        private void Awake()
        {
            if (deleteButton != null)
                deleteButton.onClick.AddListener(() => OnDeleteClicked?.Invoke(recordingDirectoryName));

            if (exportButton != null)
                exportButton.onClick.AddListener(() => OnExportClicked?.Invoke(recordingDirectoryName));

            if (uploadButton != null)
            {
                uploadButtonText = uploadButton.GetComponentInChildren<TextMeshProUGUI>();
                uploadButtonImage = uploadButton.GetComponent<Image>();
                if (uploadButtonImage != null) defaultUploadColor = uploadButtonImage.color;
                uploadButton.onClick.AddListener(() => OnUploadClicked?.Invoke(recordingDirectoryName));
            }
            else if (exportButton != null)
            {
                CreateDynamicUploadButton();
            }
        }

        private void CreateDynamicUploadButton()
        {
            try
            {
                var newBtnObj = Instantiate(exportButton.gameObject, exportButton.transform.parent);
                newBtnObj.name = "UploadButton";

                var rect = newBtnObj.GetComponent<RectTransform>();
                var exportRect = exportButton.GetComponent<RectTransform>();
                if (rect != null && exportRect != null)
                {
                    rect.anchoredPosition = new Vector2(exportRect.anchoredPosition.x - 105f, exportRect.anchoredPosition.y);
                }

                uploadButtonText = newBtnObj.GetComponentInChildren<TextMeshProUGUI>();
                if (uploadButtonText != null)
                {
                    uploadButtonText.text = "Upload";
                    uploadButtonText.fontSize = 18;
                }

                uploadButtonImage = newBtnObj.GetComponent<Image>();
                if (uploadButtonImage != null)
                {
                    uploadButtonImage.color = new Color(0.2f, 0.45f, 0.75f, 1f);
                    defaultUploadColor = uploadButtonImage.color;
                }

                uploadButton = newBtnObj.GetComponent<Button>();
                if (uploadButton != null)
                {
                    uploadButton.onClick.RemoveAllListeners();
                    uploadButton.onClick.AddListener(() => OnUploadClicked?.Invoke(recordingDirectoryName));
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingListItemUI: Could not create dynamic upload button: {ex.Message}");
            }
        }

        /// <summary>
        /// Updates the upload button visuals with live progress.
        /// </summary>
        public void SetUploadProgress(string stage, float progress)
        {
            if (uploadButton != null)
            {
                uploadButton.interactable = false;
            }

            if (uploadButtonText != null)
            {
                string prefix = stage.StartsWith("Comp", StringComparison.OrdinalIgnoreCase) ? "Zip" : "Up";
                uploadButtonText.text = $"{prefix} {progress:P0}";
            }

            if (uploadButtonImage != null)
            {
                uploadButtonImage.color = new Color(0.75f, 0.5f, 0.15f, 1f); // Amber / in-progress
            }
        }

        /// <summary>
        /// Updates the upload button on completion or failure.
        /// </summary>
        public void SetUploadComplete(bool success, string message)
        {
            if (uploadButtonText != null)
            {
                uploadButtonText.text = success ? "✓ Sent" : "✗ Fail";
            }

            if (uploadButtonImage != null)
            {
                uploadButtonImage.color = success
                    ? new Color(0.2f, 0.65f, 0.3f, 1f)
                    : new Color(0.85f, 0.2f, 0.2f, 1f);
            }

            // Restore button after delay
            StartCoroutine(RestoreButtonCoroutine());
        }

        private System.Collections.IEnumerator RestoreButtonCoroutine()
        {
            yield return new WaitForSecondsRealtime(4f);
            ResetUploadButtonState();
        }

        public void ResetUploadButtonState()
        {
            if (uploadButton != null)
            {
                uploadButton.interactable = true;
            }

            if (uploadButtonText != null)
            {
                uploadButtonText.text = "Upload";
            }

            if (uploadButtonImage != null)
            {
                uploadButtonImage.color = defaultUploadColor;
            }
        }

        /// <summary>
        /// Sets the recording information to display.
        /// </summary>
        public void SetRecording(RecordingListManager.RecordingInfo info)
        {
            recordingInfo = info;
            recordingDirectoryName = info.DirectoryName;

            if (directoryNameText != null)
                directoryNameText.text = info.DirectoryName;

            if (dateText != null)
                dateText.text = info.FormattedDate;

            if (sizeText != null)
                sizeText.text = info.FormattedSize;
        }

        /// <summary>
        /// Gets the directory name of this recording.
        /// </summary>
        public string GetDirectoryName() => recordingDirectoryName;
    }
}


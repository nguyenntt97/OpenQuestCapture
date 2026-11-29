# nullable enable

using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using RealityLog.Camera;
using RealityLog.Common;
using RealityLog.Depth;
using RealityLog.OVR;

namespace RealityLog
{
    /// <summary>
    /// Central coordinator for all recording subsystems.
    /// Handles proper sequencing and lifecycle management of depth, camera, and pose recording.
    /// </summary>
    public class RecordingManager : MonoBehaviour
    {
        [Header("Recording Components")]
        [Tooltip("Manages depth map export")]
        [SerializeField] private DepthMapExporter depthMapExporter = default!;
        
        [Tooltip("Manages camera image capture (left, right, etc.)")]
        [SerializeField] private ImageReaderSurfaceProvider[] cameraProviders = default!;
        
        [Tooltip("Manages pose logging (HMD, controllers, etc.)")]
        [SerializeField] private PoseLogger[] poseLoggers = default!;
        
        [Tooltip("Manages FPS timing for synchronized capture")]
        [SerializeField] private CaptureTimer captureTimer = default!;

        [Tooltip("Plays FM chirp audio slate on recording start for cross-camera synchronization")]
        [SerializeField] private AudioSlatePlayer? audioSlatePlayer;

        [Tooltip("Streams slow passthrough preview frames to the server before recording")]
        [SerializeField] private PreviewStreamController? previewStreamController;

        [Header("Recording Settings")]
        [SerializeField] private bool generateTimestampedDirectories = true;

        [Header("Events")]
        [Tooltip("Invoked when recording stops and files are saved. Passes the directory name where files were saved.")]
        [SerializeField] private UnityEvent<string> onRecordingSaved = default!;

        [Tooltip("Invoked when recording starts.")]
        [SerializeField] private UnityEvent onRecordingStarted = default!;

        private bool isRecording = false;
        private bool isStoppingWithSlate = false;
        private float recordingStartTime = 0f;
        private string? currentSessionDirectory = null;

        public bool IsRecording => isRecording;
        public UnityEvent<string> OnRecordingSavedEvent => onRecordingSaved;

        private void Start()
        {
            if (previewStreamController == null)
            {
                previewStreamController = GetComponent<PreviewStreamController>();
                if (previewStreamController == null)
                {
                    previewStreamController = gameObject.AddComponent<PreviewStreamController>();
                }
            }

            var primaryProvider = (cameraProviders != null && cameraProviders.Length > 0) ? cameraProviders[0] : null;
            previewStreamController.Initialize(this, primaryProvider);
        }
        
        /// <summary>
        /// Gets the elapsed recording time in seconds.
        /// Returns 0 if not currently recording.
        /// </summary>
        public float RecordingDuration => isRecording ? Time.time - recordingStartTime : 0f;

        /// <summary>
        /// Starts recording from all subsystems in the proper order.
        /// </summary>
        public void StartRecording()
        {
            if (isRecording)
            {
                Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingManager: Already recording!");
                return;
            }

            // Suspend live preview stream before redirecting camera output directory
            previewStreamController?.SuspendForRecording();

            // Generate session directory name if needed
            if (generateTimestampedDirectories)
            {
                var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                currentSessionDirectory = timestamp;
                depthMapExporter.DirectoryName = timestamp;
                foreach (var provider in cameraProviders)
                {
                    provider.DataDirectoryName = timestamp;
                }
                foreach (var logger in poseLoggers)
                {
                    logger.DirectoryName = timestamp;
                }
            }
            else
            {
                currentSessionDirectory = depthMapExporter.DirectoryName;
            }

            Debug.Log($"[{Constants.LOG_TAG}] RecordingManager: Starting recording session '{currentSessionDirectory}'");

            // Step 1: Update camera paths for new session
            // This ensures format info and images are written to the new directory
            foreach (var provider in cameraProviders)
            {
                provider.UpdateDirectoryPaths();
            }

            // Step 2: Setup file writers and directories
            // (Depth and camera systems are already initialized from app start)
            depthMapExporter.StartExport();
            foreach (var logger in poseLoggers)
            {
                logger.StartLogging();
            }
            
            // Optional: Reset camera base time to sync with depth timestamps
            // Currently commented out as both use system monotonic clock
            // Uncomment if timestamp alignment issues occur
            // foreach (var provider in cameraProviders)
            // {
            //     provider.ResetBaseTime();
            // }

            // Step 3: Start synchronized capture
            // This begins the actual frame capture loop
            captureTimer.StartCapture();

            // Step 4: Play FM chirp audio slate (if enabled in Options) and log sync_slate.csv
            if (audioSlatePlayer == null)
            {
                audioSlatePlayer = GetComponent<AudioSlatePlayer>();
                if (audioSlatePlayer == null)
                {
                    audioSlatePlayer = gameObject.AddComponent<AudioSlatePlayer>();
                }
            }
            if (!string.IsNullOrEmpty(currentSessionDirectory))
            {
                audioSlatePlayer.OnStartRecording(currentSessionDirectory);
            }

            isRecording = true;
            recordingStartTime = Time.time;

            onRecordingStarted?.Invoke();

            Debug.Log($"[{Constants.LOG_TAG}] RecordingManager: Recording started successfully");
        }

        /// <summary>
        /// Stops recording from all subsystems in the proper order.
        /// If Audio Slate is enabled, plays the end_slate chirp first while cameras are still recording.
        /// </summary>
        public void StopRecording()
        {
            if (!isRecording)
            {
                Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingManager: Not currently recording!");
                return;
            }

            if (isStoppingWithSlate)
            {
                Debug.Log($"[{Constants.LOG_TAG}] RecordingManager: End audio slate is already playing before stop...");
                return;
            }

            if (audioSlatePlayer != null && AudioSlatePlayer.IsAudioSlateEnabled)
            {
                float waitSec = audioSlatePlayer.OnStopRecording(currentSessionDirectory);
                if (waitSec > 0f && gameObject.activeInHierarchy)
                {
                    StartCoroutine(DelayedStopAfterSlateCoroutine(waitSec));
                    return;
                }
            }

            FinalizeStopRecording();
        }

        private IEnumerator DelayedStopAfterSlateCoroutine(float waitSeconds)
        {
            isStoppingWithSlate = true;
            Debug.Log($"[{Constants.LOG_TAG}] RecordingManager: Playing end_slate chirp ({waitSeconds:F2}s) before closing session...");
            yield return new WaitForSecondsRealtime(waitSeconds);
            isStoppingWithSlate = false;
            if (isRecording)
            {
                FinalizeStopRecording();
            }
        }

        private void FinalizeStopRecording()
        {
            isStoppingWithSlate = false;
            Debug.Log($"[{Constants.LOG_TAG}] RecordingManager: Stopping recording session");

            // Stop in reverse order
            // Step 1: Stop capture loop first
            captureTimer.StopCapture();

            // Step 2: Close file writers and cleanup
            depthMapExporter.StopExport();
            foreach (var logger in poseLoggers)
            {
                logger.StopLogging();
            }

            // Store directory name before resetting state
            string savedDirectory = currentSessionDirectory ?? string.Empty;

            isRecording = false;
            recordingStartTime = 0f;
            currentSessionDirectory = null;

            // Invoke event after files are saved
            if (!string.IsNullOrEmpty(savedDirectory))
            {
                onRecordingSaved?.Invoke(savedDirectory);
            }

            Debug.Log($"[{Constants.LOG_TAG}] RecordingManager: Recording stopped successfully. Files saved to '{savedDirectory}'");

            previewStreamController?.ResumeAfterRecording();
        }

        /// <summary>
        /// Toggle recording on/off. Useful for UI buttons.
        /// </summary>
        public void ToggleRecording()
        {
            if (isRecording)
                StopRecording();
            else
                StartRecording();
        }

        private void OnValidate()
        {
            // Validate required references in editor
            if (depthMapExporter == null)
                Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingManager: Missing DepthMapExporter reference!");
            
            if (cameraProviders == null || cameraProviders.Length == 0)
                Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingManager: No ImageReaderSurfaceProviders assigned! Add left and right camera providers.");
            
            if (poseLoggers == null || poseLoggers.Length == 0)
                Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingManager: No PoseLoggers assigned! Add HMD, controllers, etc.");
            
            if (captureTimer == null)
                Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingManager: Missing CaptureTimer reference!");
        }

        private void OnDestroy()
        {
            // Safety: ensure recording stops immediately on cleanup
            if (isRecording)
                FinalizeStopRecording();
        }
    }
}


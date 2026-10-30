# nullable enable

using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using UnityEngine;
using RealityLog.Common;
using RealityLog.Network;

namespace RealityLog.FileOperations
{
    /// <summary>
    /// Handles file operations on recordings: delete, move to downloads, compress.
    /// </summary>
    public class RecordingOperations : MonoBehaviour
    {
        [Header("Settings")]
        [Tooltip("Base path for downloads folder on Android")]
        [SerializeField] private string downloadsBasePath = "/sdcard/Download";

        [Header("Network Server Settings")]
        [Tooltip("Client for uploading recordings to server machine over TCP")]
        [SerializeField] private RecordingNetworkClient? networkClient = default;

        public RecordingNetworkClient NetworkClient
        {
            get
            {
                if (networkClient == null)
                {
                    networkClient = GetComponent<RecordingNetworkClient>();
                    if (networkClient == null)
                    {
                        networkClient = gameObject.AddComponent<RecordingNetworkClient>();
                    }
                }
                return networkClient;
            }
        }

        /// <summary>
        /// Event fired when an operation completes. Passes (operation, success, message).
        /// </summary>
        public event Action<string, bool, string>? OnOperationComplete;

        /// <summary>
        /// Deletes a recording directory and all its contents.
        /// </summary>
        public void DeleteRecording(string directoryName)
        {
            try
            {
                string fullPath = Path.Join(Application.persistentDataPath, directoryName);
                
                if (!Directory.Exists(fullPath))
                {
                    OnOperationComplete?.Invoke("Delete", false, $"Directory not found: {directoryName}");
                    return;
                }

                Directory.Delete(fullPath, true);
                Debug.Log($"[{Constants.LOG_TAG}] RecordingOperations: Deleted recording {directoryName}");
                OnOperationComplete?.Invoke("Delete", true, $"Deleted {directoryName}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[{Constants.LOG_TAG}] RecordingOperations: Error deleting {directoryName}: {e.Message}");
                OnOperationComplete?.Invoke("Delete", false, $"Error: {e.Message}");
            }
        }

        /// <summary>
        /// Moves a recording from app data to the Downloads folder.
        /// </summary>
        public void MoveToDownloads(string directoryName)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.ExternalStorageWrite))
            {
                // Request permission with callback
                var callbacks = new UnityEngine.Android.PermissionCallbacks();
                callbacks.PermissionGranted += (string permission) =>
                {
                    if (permission == UnityEngine.Android.Permission.ExternalStorageWrite)
                    {
                        ExecuteMoveToDownloads(directoryName);
                    }
                };
                callbacks.PermissionDenied += (string permission) =>
                {
                    if (permission == UnityEngine.Android.Permission.ExternalStorageWrite)
                    {
                        OnOperationComplete?.Invoke("MoveToDownloads", false, "Permission denied. Cannot move to Downloads.");
                    }
                };
                callbacks.PermissionDeniedAndDontAskAgain += (string permission) =>
                {
                    if (permission == UnityEngine.Android.Permission.ExternalStorageWrite)
                    {
                        OnOperationComplete?.Invoke("MoveToDownloads", false, "Permission denied permanently. Please enable in app settings.");
                    }
                };
                
                UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.ExternalStorageWrite, callbacks);
                return;
            }
#endif
            // Permission already granted, execute move directly
            ExecuteMoveToDownloads(directoryName);
        }

        private void ExecuteMoveToDownloads(string directoryName)
        {
            try
            {
                string sourcePath = Path.Join(Application.persistentDataPath, directoryName);
                string destPath = Path.Join(downloadsBasePath, directoryName);

                if (!Directory.Exists(sourcePath))
                {
                    OnOperationComplete?.Invoke("MoveToDownloads", false, $"Directory not found: {directoryName}");
                    return;
                }

                // Create downloads directory if it doesn't exist
                if (!Directory.Exists(downloadsBasePath))
                {
                    Directory.CreateDirectory(downloadsBasePath);
                }

                // If destination exists, add timestamp suffix
                if (Directory.Exists(destPath))
                {
                    string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    destPath = Path.Join(downloadsBasePath, $"{directoryName}_{timestamp}");
                }

                // Move directory
                Directory.Move(sourcePath, destPath);
                
                // Trigger media scan so file appears in Quest Files app immediately
                ScanDirectory(destPath);
                
                Debug.Log($"[{Constants.LOG_TAG}] RecordingOperations: Moved {directoryName} to Downloads");
                OnOperationComplete?.Invoke("MoveToDownloads", true, $"Moved to Downloads: {Path.GetFileName(destPath)}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[{Constants.LOG_TAG}] RecordingOperations: Error moving {directoryName}: {e.Message}");
                OnOperationComplete?.Invoke("MoveToDownloads", false, $"Error: {e.Message}");
            }
        }

        /// <summary>
        /// Event fired when an operation reports progress. Passes (operation, progress 0-1).
        /// </summary>
        public event Action<string, float>? OnOperationProgress;

        /// <summary>
        /// Compresses a recording directory into a ZIP file asynchronously.
        /// </summary>
        public void CompressRecordingAsync(string directoryName)
        {
            StartCoroutine(CompressCoroutine(directoryName, false));
        }

        /// <summary>
        /// Exports a recording by compressing it and moving the ZIP to Downloads asynchronously.
        /// </summary>
        public void ExportRecordingAsync(string directoryName)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.ExternalStorageWrite))
            {
                // Request permission with callback
                var callbacks = new UnityEngine.Android.PermissionCallbacks();
                callbacks.PermissionGranted += (string permission) =>
                {
                    if (permission == UnityEngine.Android.Permission.ExternalStorageWrite)
                    {
                        StartCoroutine(CompressCoroutine(directoryName, true));
                    }
                };
                callbacks.PermissionDenied += (string permission) =>
                {
                    if (permission == UnityEngine.Android.Permission.ExternalStorageWrite)
                    {
                        OnOperationComplete?.Invoke("Export", false, "Permission denied. Cannot export to Downloads.");
                    }
                };
                callbacks.PermissionDeniedAndDontAskAgain += (string permission) =>
                {
                    if (permission == UnityEngine.Android.Permission.ExternalStorageWrite)
                    {
                        OnOperationComplete?.Invoke("Export", false, "Permission denied permanently. Please enable in app settings.");
                    }
                };
                
                UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.ExternalStorageWrite, callbacks);
                return;
            }
#endif
            // Permission already granted, execute export directly
            StartCoroutine(CompressCoroutine(directoryName, true));
        }

        private System.Collections.IEnumerator CompressCoroutine(string directoryName, bool isExport)
        {
            string operationName = isExport ? "Export" : "Compress";
            string sourcePath = Path.Join(Application.persistentDataPath, directoryName);
            string zipName = $"{directoryName}.zip";
            string zipPath = Path.Join(Application.persistentDataPath, zipName);

            // Enable runInBackground to ensure operation continues if headset is removed
            bool originalRunInBackground = Application.runInBackground;
            Application.runInBackground = true;

            try
            {
                if (!Directory.Exists(sourcePath))
                {
                    OnOperationComplete?.Invoke(operationName, false, $"Directory not found: {directoryName}");
                    yield break;
                }

                // Delete existing zip or temp zip if they exist
                string tempZipPath = $"{zipPath}.tmp";
                if (File.Exists(tempZipPath))
                {
                    File.Delete(tempZipPath);
                }
                if (File.Exists(zipPath))
                {
                    File.Delete(zipPath);
                }

                bool success = false;
                string message = "";

                Exception? threadException = null;

                // Get file list on main thread
                string[] files;
                try
                {
                    files = Directory.GetFiles(sourcePath, "*", SearchOption.AllDirectories);
                }
                catch (Exception e)
                {
                    OnOperationComplete?.Invoke(operationName, false, $"Error listing files: {e.Message}");
                    yield break;
                }

                int totalFiles = files.Length;
                // Shared state for progress reporting
                // We use a class or closure to share state safely
                var progressState = new ProgressState();

                // Start background task writing to tempZipPath first, then moving atomically to zipPath
                var task = System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        using (var zipToOpen = new FileStream(tempZipPath, FileMode.Create))
                        using (var archive = new ZipArchive(zipToOpen, ZipArchiveMode.Create))
                        {
                            foreach (var file in files)
                            {
                                if (progressState.IsCancelled) break;

                                string entryName = Path.GetRelativePath(sourcePath, file);
                                // Use Fastest compression to speed up the process on Quest
                                archive.CreateEntryFromFile(file, entryName, System.IO.Compression.CompressionLevel.Fastest);
                                
                                System.Threading.Interlocked.Increment(ref progressState.ProcessedFiles);
                            }
                        }

                        if (!progressState.IsCancelled)
                        {
                            File.Move(tempZipPath, zipPath);
                        }
                    }
                    catch (Exception e)
                    {
                        progressState.Exception = e;
                    }
                    finally
                    {
                        progressState.IsDone = true;
                    }
                });

                // Poll for progress on main thread
                while (!progressState.IsDone)
                {
                    float progress = (float)progressState.ProcessedFiles / totalFiles;
                    OnOperationProgress?.Invoke(operationName, progress);
                    yield return null;
                }

                // Final progress update
                OnOperationProgress?.Invoke(operationName, 1.0f);

                if (progressState.Exception != null)
                {
                    OnOperationComplete?.Invoke(operationName, false, $"Error: {progressState.Exception.Message}");
                    yield break;
                }

                if (isExport)
                {
                    try
                    {
                        // Create downloads directory if it doesn't exist
                        if (!Directory.Exists(downloadsBasePath))
                        {
                            Directory.CreateDirectory(downloadsBasePath);
                        }

                        string destZipPath = Path.Join(downloadsBasePath, zipName);

                        // If destination zip exists, add timestamp suffix
                        if (File.Exists(destZipPath))
                        {
                            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                            string zipNameWithoutExt = Path.GetFileNameWithoutExtension(zipName);
                            destZipPath = Path.Join(downloadsBasePath, $"{zipNameWithoutExt}_{timestamp}.zip");
                        }

                        // Move zip to downloads
                        File.Move(zipPath, destZipPath);
                        
                        // Trigger media scan so file appears in Quest Files app immediately
                        ScanFile(destZipPath);
                        
                        Debug.Log($"[{Constants.LOG_TAG}] RecordingOperations: Exported {directoryName} to {destZipPath}");
                        OnOperationComplete?.Invoke("Export", true, $"Exported to Downloads: {Path.GetFileName(destZipPath)}");
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[{Constants.LOG_TAG}] RecordingOperations: Error exporting {directoryName}: {e.Message}");
                        OnOperationComplete?.Invoke("Export", false, $"Error: {e.Message}");
                    }
                }
                else
                {
                    Debug.Log($"[{Constants.LOG_TAG}] RecordingOperations: Compressed {directoryName} to {zipPath}");
                    OnOperationComplete?.Invoke("Compress", true, $"Compressed to {directoryName}.zip");
                }
            }
            finally
            {
                // Restore original runInBackground setting
                Application.runInBackground = originalRunInBackground;
            }
        }

        private class ProgressState
        {
            public int ProcessedFiles;
            public bool IsDone;
            public bool IsCancelled;
            public Exception? Exception;
        }

        // Keeping synchronous methods for compatibility if needed, or we can remove them.
        // The user asked to "compress and export in a coroutine", implying replacement or addition.
        // I will remove the old synchronous bodies to avoid confusion, or redirect them.
        // For now, I have replaced them in the file content range.

        /// <summary>
        /// Compresses a recording directory into a ZIP file.
        /// </summary>
        public void CompressRecording(string directoryName)
        {
           CompressRecordingAsync(directoryName);
        }

        /// <summary>
        /// Exports a recording by compressing it and moving the ZIP to Downloads.
        /// </summary>
        public void ExportRecording(string directoryName)
        {
            ExportRecordingAsync(directoryName);
        }

        /// <summary>
        /// Uploads a recording to the TCP server machine. Compresses the directory if not already zipped.
        /// </summary>
        public void UploadRecording(string directoryName)
        {
            StartCoroutine(UploadCoroutine(directoryName));
        }

        /// <summary>
        /// Asynchronously uploads a recording to the TCP server machine.
        /// </summary>
        public void UploadRecordingAsync(string directoryName)
        {
            UploadRecording(directoryName);
        }

        /// <summary>
        /// Hookable by RecordingManager.onRecordingSaved to automatically upload sessions when saved.
        /// </summary>
        public void OnRecordingSaved(string directoryName)
        {
            if (NetworkClient.AutoUploadOnFinish)
            {
                Debug.Log($"[{Constants.LOG_TAG}] RecordingOperations: Auto-uploading session '{directoryName}'");
                UploadRecording(directoryName);
            }
        }

        private bool isUploading = false;

        private static bool IsValidZipFile(string zipPath)
        {
            try
            {
                var info = new FileInfo(zipPath);
                if (!info.Exists || info.Length < 22) return false;
                using var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                long tailLen = Math.Min(info.Length, 1024);
                fs.Seek(-tailLen, SeekOrigin.End);
                byte[] buf = new byte[tailLen];
                int read = fs.Read(buf, 0, (int)tailLen);
                for (int i = read - 22; i >= 0; i--)
                {
                    if (buf[i] == 0x50 && buf[i + 1] == 0x4B && buf[i + 2] == 0x05 && buf[i + 3] == 0x06)
                        return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        private System.Collections.IEnumerator UploadCoroutine(string directoryName)
        {
            const string opName = "Upload";
            if (isUploading)
            {
                Debug.LogWarning($"[{Constants.LOG_TAG}] RecordingOperations: Upload already in progress, ignoring duplicate request.");
                yield break;
            }

            isUploading = true;
            bool originalRunInBackground = Application.runInBackground;
            Application.runInBackground = true;

            try
            {
                string sourcePath = Path.Join(Application.persistentDataPath, directoryName);
                string zipName = $"{directoryName}.zip";
                string zipPath = Path.Join(Application.persistentDataPath, zipName);
                string tempZipPath = $"{zipPath}.tmp";

                // Resolve NetworkClient and refresh config on main thread before background task
                var client = NetworkClient;
                client.RefreshConfig();

                bool needCompress = !IsValidZipFile(zipPath);
                string[] filesToCompress = Array.Empty<string>();
                if (needCompress)
                {
                    if (!Directory.Exists(sourcePath))
                    {
                        OnOperationComplete?.Invoke(opName, false, $"Directory or archive not found: {directoryName}");
                        yield break;
                    }
                    filesToCompress = Directory.GetFiles(sourcePath, "*", SearchOption.AllDirectories);
                }

                // Run BOTH compression and TCP upload in a single background Task.Run
                // so that removing the Quest headset (which pauses Unity's main-thread coroutines)
                // never stalls the transition from compression to TCP transmission.
                string currentStage = needCompress ? "Compress" : opName;
                float currentProgress = 0f;
                bool isDone = false;
                bool success = false;
                string resultMessage = "";

                var progressReporter = new Progress<float>(p =>
                {
                    currentStage = opName;
                    currentProgress = p;
                });

                var uploadTask = Task.Run(async () =>
                {
                    try
                    {
                        if (needCompress)
                        {
                            currentStage = "Compress";
                            if (File.Exists(tempZipPath)) File.Delete(tempZipPath);
                            if (File.Exists(zipPath)) File.Delete(zipPath);

                            int total = Math.Max(1, filesToCompress.Length);
                            int processed = 0;

                            using (var zipToOpen = new FileStream(tempZipPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                            using (var archive = new ZipArchive(zipToOpen, ZipArchiveMode.Create))
                            {
                                foreach (var file in filesToCompress)
                                {
                                    string entryName = Path.GetRelativePath(sourcePath, file);
                                    archive.CreateEntryFromFile(file, entryName, System.IO.Compression.CompressionLevel.Fastest);
                                    processed++;
                                    currentProgress = (float)processed / total;
                                }
                            }

                            File.Move(tempZipPath, zipPath);
                        }

                        currentStage = opName;
                        currentProgress = 0f;
                        var result = await client.UploadZipFileAsync(zipPath, zipName, progressReporter);
                        success = result.success;
                        resultMessage = result.message;
                    }
                    catch (Exception ex)
                    {
                        success = false;
                        resultMessage = ex.Message;
                    }
                    finally
                    {
                        isDone = true;
                    }
                });

                while (!isDone)
                {
                    OnOperationProgress?.Invoke(currentStage, currentProgress);
                    yield return null;
                }

                OnOperationProgress?.Invoke(opName, success ? 1.0f : currentProgress);
                OnOperationComplete?.Invoke(opName, success, resultMessage);
            }
            finally
            {
                isUploading = false;
                Application.runInBackground = originalRunInBackground;
            }
        }

        /// <summary>
        /// Gets the Downloads folder path for the current platform.
        /// </summary>
        public string GetDownloadsPath()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return downloadsBasePath;
#else
            // For editor/testing, use a local downloads folder
            return Path.Join(Application.persistentDataPath, "Downloads");
#endif
        }

        /// <summary>
        /// Notify Android's MediaStore about a new file so it appears immediately in file browsers.
        /// </summary>
        private void ScanFile(string filePath)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (AndroidJavaObject currentActivity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (AndroidJavaObject context = currentActivity.Call<AndroidJavaObject>("getApplicationContext"))
                using (AndroidJavaClass mediaScanner = new AndroidJavaClass("android.media.MediaScannerConnection"))
                {
                    mediaScanner.CallStatic("scanFile", context, new string[] { filePath }, null, null);
                }
                
                Debug.Log($"[{Constants.LOG_TAG}] Triggered media scan for: {filePath}");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[{Constants.LOG_TAG}] Failed to trigger media scan: {e.Message}");
            }
#endif
        }

        /// <summary>
        /// Notify Android's MediaStore about all files in a directory.
        /// </summary>
        private void ScanDirectory(string directoryPath)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                // Get all files in directory recursively
                string[] files = Directory.GetFiles(directoryPath, "*", SearchOption.AllDirectories);
                
                if (files.Length == 0)
                    return;

                using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (AndroidJavaObject currentActivity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (AndroidJavaObject context = currentActivity.Call<AndroidJavaObject>("getApplicationContext"))
                using (AndroidJavaClass mediaScanner = new AndroidJavaClass("android.media.MediaScannerConnection"))
                {
                    mediaScanner.CallStatic("scanFile", context, files, null, null);
                }
                
                Debug.Log($"[{Constants.LOG_TAG}] Triggered media scan for {files.Length} files in: {directoryPath}");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[{Constants.LOG_TAG}] Failed to trigger media scan for directory: {e.Message}");
            }
#endif
        }
    }
}


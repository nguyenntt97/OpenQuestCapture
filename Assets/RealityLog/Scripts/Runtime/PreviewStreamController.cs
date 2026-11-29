# nullable enable

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using RealityLog.Camera;
using RealityLog.Common;
using RealityLog.Network;

namespace RealityLog
{
    /// <summary>
    /// Captures and streams low-rate passthrough preview frames (1-2 FPS) over TCP
    /// to the server before recording starts. Automatically suspends during recording.
    /// </summary>
    public class PreviewStreamController : MonoBehaviour
    {
        public const string PREVIEW_DIR_NAME = "_preview_tmp";

        private const float CAPTURE_TIMEOUT_SECONDS = 1.5f;
        private const float FILE_POLL_INTERVAL_SECONDS = 0.05f;
        private const float FAILURE_BACKOFF_SECONDS = 3.0f;

        [Serializable]
        private class PlaneFormatData
        {
            public int rowStride;
            public int pixelStride;
            public int bufferSize;
        }

        [Serializable]
        private class ImageFormatData
        {
            public int width;
            public int height;
            public string format = string.Empty;
            public PlaneFormatData[]? planes;
        }

        private RecordingManager? recordingManager;
        private ImageReaderSurfaceProvider? cameraProvider;
        private RecordingNetworkClient? networkClient;

        private float previewFps = 1.5f;
        private int previewMaxSize = 432;

        private bool isSuspendedForRecording = false;
        private bool previewDirConfigured = false;
        private bool isWaitingForFile = false;
        private volatile bool isSending = false;

        private float captureRequestedAt = 0f;
        private float nextPollTime = 0f;
        private float nextCaptureTime = 0f;

        private ImageFormatData? cachedFormat;
        private CancellationTokenSource cts = new CancellationTokenSource();

        public static bool IsPreviewStreamEnabled
        {
            get => PlayerPrefs.GetInt(ServerConfig.PREF_PREVIEW_STREAM, 1) == 1;
            set
            {
                PlayerPrefs.SetInt(ServerConfig.PREF_PREVIEW_STREAM, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        public void Initialize(RecordingManager manager, ImageReaderSurfaceProvider? provider)
        {
            recordingManager = manager;
            cameraProvider = provider != null ? provider : FindFirstObjectByType<ImageReaderSurfaceProvider>();
            ResolveNetworkClient();
            RefreshSettingsFromConfig();
            nextCaptureTime = Time.unscaledTime + 1.0f;
        }

        public void RefreshSettingsFromConfig()
        {
            var cfg = ServerConfig.LoadOrCreateDefault();
            IsPreviewStreamEnabled = cfg.EnablePreviewStream;
            previewFps = Mathf.Clamp(cfg.PreviewFps, 0.2f, 5.0f);
            previewMaxSize = Mathf.Clamp(cfg.PreviewMaxSize, 128, 1080);
            networkClient?.RefreshConfig();
        }

        public void SuspendForRecording()
        {
            isSuspendedForRecording = true;
            isWaitingForFile = false;
            previewDirConfigured = false;
            ResetCancellationToken();
        }

        public void ResumeAfterRecording()
        {
            RefreshSettingsFromConfig();
            isSuspendedForRecording = false;
            isWaitingForFile = false;
            previewDirConfigured = false;
            nextCaptureTime = Time.unscaledTime + 0.5f;
        }

        private void Update()
        {
            if (!IsPreviewStreamEnabled || isSuspendedForRecording || isSending)
                return;

            if (recordingManager == null || recordingManager.IsRecording)
                return;

            if (cameraProvider == null)
            {
                cameraProvider = FindFirstObjectByType<ImageReaderSurfaceProvider>();
                if (cameraProvider == null)
                    return;
            }

            if (!cameraProvider.IsInitialized)
                return;

            if (networkClient == null)
            {
                ResolveNetworkClient();
                if (networkClient == null)
                    return;
            }

            float now = Time.unscaledTime;
            if (now < nextCaptureTime)
                return;

            if (!isWaitingForFile)
            {
                if (!previewDirConfigured)
                {
                    cameraProvider.SetPreviewDirectory(PREVIEW_DIR_NAME);
                    CleanupPreviewYuvFiles();
                    cachedFormat = null;
                    previewDirConfigured = true;
                }

                cameraProvider.CaptureSingleFrame();
                isWaitingForFile = true;
                captureRequestedAt = now;
                nextPollTime = now + FILE_POLL_INTERVAL_SECONDS;
                return;
            }

            if (now - captureRequestedAt > CAPTURE_TIMEOUT_SECONDS)
            {
                isWaitingForFile = false;
                nextCaptureTime = now + GetIntervalSeconds();
                return;
            }

            if (now < nextPollTime)
                return;

            nextPollTime = now + FILE_POLL_INTERVAL_SECONDS;
            TryConsumeCapturedFrame(now);
        }

        private void TryConsumeCapturedFrame(float now)
        {
            if (cameraProvider == null || networkClient == null)
                return;

            string previewRoot = Path.Join(Application.persistentDataPath, PREVIEW_DIR_NAME);
            string imageDir = Path.Join(previewRoot, cameraProvider.ImageSubdirName);
            string formatPath = Path.Join(previewRoot, cameraProvider.FormatInfoFileName);

            if (!Directory.Exists(imageDir) || !File.Exists(formatPath))
                return;

            string? newestYuv = FindNewestYuvFile(imageDir);
            if (newestYuv == null)
                return;

            var format = GetOrLoadFormatInfo(formatPath);
            if (format == null || format.planes == null || format.planes.Length < 3 || format.width <= 0 || format.height <= 0)
                return;

            long expectedSize = (long)format.planes[0].bufferSize
                              + format.planes[1].bufferSize
                              + format.planes[2].bufferSize;

            try
            {
                var info = new FileInfo(newestYuv);
                if (!info.Exists || info.Length < expectedSize)
                    return;
            }
            catch (Exception)
            {
                return;
            }

            isWaitingForFile = false;
            isSending = true;

            string targetPath = newestYuv;
            int maxDim = previewMaxSize;
            float interval = GetIntervalSeconds();
            var token = cts.Token;
            var client = networkClient;

            _ = ProcessAndSendAsync(targetPath, format, maxDim, interval, client, token);
        }

        private async Task ProcessAndSendAsync(
            string yuvPath,
            ImageFormatData format,
            int maxDim,
            float intervalSeconds,
            RecordingNetworkClient client,
            CancellationToken token)
        {
            bool sentOk = false;
            try
            {
                (byte[] rgb24, ushort outW, ushort outH)? frame = await Task.Run<(byte[], ushort, ushort)?>(() =>
                {
                    if (token.IsCancellationRequested || !File.Exists(yuvPath))
                        return null;

                    byte[] rawYuv = File.ReadAllBytes(yuvPath);
                    TryDeleteFile(yuvPath);

                    byte[]? pixels = DownsampleYuv420ToRgb24(rawYuv, format, maxDim, out int w, out int h);
                    if (pixels == null || w <= 0 || h <= 0)
                        return null;

                    return (pixels, (ushort)w, (ushort)h);
                }, token);

                if (frame.HasValue && !token.IsCancellationRequested)
                {
                    sentOk = await client.SendPreviewFrameAsync(
                        RecordingNetworkClient.PREVIEW_FMT_RGB24,
                        frame.Value.outW,
                        frame.Value.outH,
                        frame.Value.rgb24,
                        2000,
                        token);
                }
            }
            catch (OperationCanceledException)
            {
                sentOk = false;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{Constants.LOG_TAG}] PreviewStreamController: Failed to send preview frame: {ex.Message}");
                sentOk = false;
            }
            finally
            {
                TryDeleteFile(yuvPath);
                nextCaptureTime = Time.unscaledTime + (sentOk ? intervalSeconds : FAILURE_BACKOFF_SECONDS);
                isSending = false;
            }
        }

        private static byte[]? DownsampleYuv420ToRgb24(
            byte[] raw,
            ImageFormatData fmt,
            int maxDim,
            out int outWidth,
            out int outHeight)
        {
            outWidth = 0;
            outHeight = 0;

            if (fmt.planes == null || fmt.planes.Length < 3)
                return null;

            var p0 = fmt.planes[0];
            var p1 = fmt.planes[1];
            var p2 = fmt.planes[2];

            int expectedTotal = p0.bufferSize + p1.bufferSize + p2.bufferSize;
            if (raw.Length < expectedTotal)
                return null;

            int width = fmt.width;
            int height = fmt.height;
            int step = Math.Max(1, Math.Max(width, height) / maxDim);

            outWidth = width / step;
            outHeight = height / step;
            if (outWidth <= 0 || outHeight <= 0)
                return null;

            int uOffset = p0.bufferSize;
            int vOffset = p0.bufferSize + p1.bufferSize;
            byte[] rgb = new byte[outWidth * outHeight * 3];

            int dst = 0;
            for (int oy = 0; oy < outHeight; oy++)
            {
                int sy = oy * step;
                int cy = sy >> 1;
                int yRowBase = sy * p0.rowStride;
                int uRowBase = uOffset + cy * p1.rowStride;
                int vRowBase = vOffset + cy * p2.rowStride;

                for (int ox = 0; ox < outWidth; ox++)
                {
                    int sx = ox * step;
                    int cx = sx >> 1;

                    int yIdx = yRowBase + sx * p0.pixelStride;
                    int uIdx = uRowBase + cx * p1.pixelStride;
                    int vIdx = vRowBase + cx * p2.pixelStride;

                    int yVal = (yIdx >= 0 && yIdx < raw.Length) ? raw[yIdx] : 0;
                    int uVal = (uIdx >= 0 && uIdx < raw.Length) ? raw[uIdx] - 128 : 0;
                    int vVal = (vIdx >= 0 && vIdx < raw.Length) ? raw[vIdx] - 128 : 0;

                    // BT.601 full-range YUV -> RGB
                    int r = yVal + ((359 * vVal) >> 8);
                    int g = yVal - ((88 * uVal + 183 * vVal) >> 8);
                    int b = yVal + ((454 * uVal) >> 8);

                    rgb[dst++] = (byte)(r < 0 ? 0 : (r > 255 ? 255 : r));
                    rgb[dst++] = (byte)(g < 0 ? 0 : (g > 255 ? 255 : g));
                    rgb[dst++] = (byte)(b < 0 ? 0 : (b > 255 ? 255 : b));
                }
            }

            return rgb;
        }

        private ImageFormatData? GetOrLoadFormatInfo(string formatPath)
        {
            if (cachedFormat != null)
                return cachedFormat;

            try
            {
                string json = File.ReadAllText(formatPath);
                cachedFormat = JsonUtility.FromJson<ImageFormatData>(json);
                return cachedFormat;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string? FindNewestYuvFile(string imageDir)
        {
            string? newest = null;
            DateTime newestWrite = DateTime.MinValue;

            foreach (string entry in Directory.EnumerateFiles(imageDir))
            {
                if (Directory.Exists(entry))
                    continue;

                if (!entry.EndsWith(".yuv", StringComparison.OrdinalIgnoreCase))
                    continue;

                DateTime writeTime = File.GetLastWriteTimeUtc(entry);
                if (newest == null || writeTime > newestWrite)
                {
                    newest = entry;
                    newestWrite = writeTime;
                }
            }

            return newest;
        }

        private void CleanupPreviewYuvFiles()
        {
            if (cameraProvider == null)
                return;

            string imageDir = Path.Join(Application.persistentDataPath, PREVIEW_DIR_NAME, cameraProvider.ImageSubdirName);
            if (!Directory.Exists(imageDir))
                return;

            try
            {
                foreach (string entry in Directory.EnumerateFiles(imageDir))
                {
                    if (Directory.Exists(entry))
                        continue;

                    if (!entry.EndsWith(".yuv", StringComparison.OrdinalIgnoreCase))
                        continue;

                    TryDeleteFile(entry);
                }
            }
            catch (Exception)
            {
                // Ignore transient cleanup issues
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception)
            {
                // Ignore if already deleted or locked
            }
        }

        private void ResolveNetworkClient()
        {
            networkClient = FindFirstObjectByType<RecordingNetworkClient>();
            if (networkClient == null)
            {
                var ops = FindFirstObjectByType<RealityLog.FileOperations.RecordingOperations>();
                if (ops != null)
                {
                    networkClient = ops.NetworkClient;
                }
            }
        }

        private float GetIntervalSeconds()
        {
            return 1.0f / Mathf.Clamp(previewFps, 0.2f, 5.0f);
        }

        private void ResetCancellationToken()
        {
            try
            {
                cts.Cancel();
                cts.Dispose();
            }
            catch (Exception)
            {
                // Ignore
            }
            cts = new CancellationTokenSource();
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus)
            {
                isWaitingForFile = false;
                previewDirConfigured = false;
                ResetCancellationToken();
                CleanupPreviewYuvFiles();
            }
            else
            {
                previewDirConfigured = false;
                nextCaptureTime = Time.unscaledTime + 1.0f;
            }
        }

        private void OnDestroy()
        {
            ResetCancellationToken();
            CleanupPreviewYuvFiles();
        }
    }
}

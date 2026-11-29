#nullable enable

using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using RealityLog.Common;

namespace RealityLog.Network
{
    /// <summary>
    /// TCP Client responsible for connecting to a remote server machine and transferring
    /// recorded session zip archives.
    /// Uses OpenQuestCapture Protocol (OQCP).
    /// </summary>
    public class RecordingNetworkClient : MonoBehaviour
    {
        // Protocol constants
        public static readonly byte[] MAGIC_HEADER = Encoding.ASCII.GetBytes("OQCP");
        public const byte PROTOCOL_VERSION = 0x01;
        public const byte CMD_UPLOAD = 0x01;
        public const byte CMD_PING = 0x02;
        public const byte CMD_PREVIEW_FRAME = 0x03;

        public const byte PREVIEW_FMT_JPEG = 0x01;
        public const byte PREVIEW_FMT_RGB24 = 0x02;

        public const byte STATUS_OK = 0x00;
        public const byte STATUS_ERROR = 0x01;

        [Header("Configuration")]
        [Tooltip("Server IP address (can also be loaded from server_config.json)")]
        [SerializeField] private string serverIp = "192.168.1.100";

        [Tooltip("Server TCP port")]
        [SerializeField] private int serverPort = 9001;

        [Tooltip("Automatically upload sessions when recording stops")]
        [SerializeField] private bool autoUploadOnFinish = false;

        [Tooltip("Connection and transmission timeout in seconds")]
        [SerializeField] private int timeoutSeconds = 30;

        private ServerConfig config = new ServerConfig();

        public string ServerIp
        {
            get => config.ServerIp;
            set
            {
                config.ServerIp = value;
                serverIp = value;
                config.Save();
            }
        }

        public int ServerPort
        {
            get => config.ServerPort;
            set
            {
                config.ServerPort = value;
                serverPort = value;
                config.Save();
            }
        }

        public bool AutoUploadOnFinish
        {
            get => config.AutoUploadOnFinish;
            set
            {
                config.AutoUploadOnFinish = value;
                autoUploadOnFinish = value;
                config.Save();
            }
        }

        public int TimeoutSeconds
        {
            get => config.TimeoutSeconds;
            set
            {
                config.TimeoutSeconds = value;
                timeoutSeconds = value;
                config.Save();
            }
        }

        private void Awake()
        {
            RefreshConfig();
        }

        /// <summary>
        /// Reloads server settings from server_config.json or PlayerPrefs.
        /// </summary>
        public void RefreshConfig()
        {
            config = ServerConfig.LoadOrCreateDefault();
            serverIp = config.ServerIp;
            serverPort = config.ServerPort;
            autoUploadOnFinish = config.AutoUploadOnFinish;
            timeoutSeconds = config.TimeoutSeconds;
        }

        /// <summary>
        /// Tests TCP connectivity with the configured server using a PING command.
        /// </summary>
        public async Task<bool> TestConnectionAsync(string? host = null, int? port = null, int timeoutMs = 5000)
        {
            string targetHost = host ?? config.ServerIp;
            int targetPort = port ?? config.ServerPort;

            try
            {
                using var client = new TcpClient();
                var connectTask = client.ConnectAsync(targetHost, targetPort);
                var timeoutTask = Task.Delay(timeoutMs);

                if (await Task.WhenAny(connectTask, timeoutTask) == timeoutTask)
                {
                    Debug.LogWarning($"[{Constants.LOG_TAG}] TestConnection: Timed out connecting to {targetHost}:{targetPort}");
                    return false;
                }

                await connectTask;

                using var stream = client.GetStream();
                stream.ReadTimeout = timeoutMs;
                stream.WriteTimeout = timeoutMs;

                // Send Ping: Magic (4) + Version (1) + CMD_PING (1)
                byte[] packet = new byte[6];
                Buffer.BlockCopy(MAGIC_HEADER, 0, packet, 0, 4);
                packet[4] = PROTOCOL_VERSION;
                packet[5] = CMD_PING;

                await stream.WriteAsync(packet, 0, packet.Length);
                await stream.FlushAsync();

                // Expect 1 byte STATUS_OK (0x00)
                byte[] response = new byte[1];
                int bytesRead = await stream.ReadAsync(response, 0, 1);
                return bytesRead == 1 && response[0] == STATUS_OK;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{Constants.LOG_TAG}] TestConnection failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Sends a single low-rate passthrough preview frame over TCP using CMD_PREVIEW_FRAME (0x03).
        /// </summary>
        public async Task<bool> SendPreviewFrameAsync(
            byte format,
            ushort width,
            ushort height,
            byte[] payload,
            int timeoutMs = 2000,
            CancellationToken cancellationToken = default)
        {
            if (payload == null || payload.Length == 0 || width == 0 || height == 0)
            {
                return false;
            }

            TcpClient? client = null;
            try
            {
                client = new TcpClient
                {
                    NoDelay = true,
                    SendBufferSize = Math.Max(8192, Math.Min(payload.Length + 64, config.BufferSizeBytes)),
                    ReceiveBufferSize = 1024
                };

                var connectTask = client.ConnectAsync(config.ServerIp, config.ServerPort);
                var timeoutTask = Task.Delay(timeoutMs, cancellationToken);
                if (await Task.WhenAny(connectTask, timeoutTask) == timeoutTask)
                {
                    return false;
                }

                await connectTask;

                using var stream = client.GetStream();
                stream.ReadTimeout = timeoutMs;
                stream.WriteTimeout = timeoutMs;

                // 15-byte Header:
                // Magic (4) + Version (1) + CMD_PREVIEW_FRAME (1) + Format (1) + Width (2 BE) + Height (2 BE) + PayloadLen (4 BE)
                byte[] header = new byte[15];
                Buffer.BlockCopy(MAGIC_HEADER, 0, header, 0, 4);
                header[4] = PROTOCOL_VERSION;
                header[5] = CMD_PREVIEW_FRAME;
                header[6] = format;
                header[7] = (byte)((width >> 8) & 0xFF);
                header[8] = (byte)(width & 0xFF);
                header[9] = (byte)((height >> 8) & 0xFF);
                header[10] = (byte)(height & 0xFF);

                uint payloadLen = (uint)payload.Length;
                header[11] = (byte)((payloadLen >> 24) & 0xFF);
                header[12] = (byte)((payloadLen >> 16) & 0xFF);
                header[13] = (byte)((payloadLen >> 8) & 0xFF);
                header[14] = (byte)(payloadLen & 0xFF);

                await stream.WriteAsync(header, 0, header.Length, cancellationToken);
                await stream.WriteAsync(payload, 0, payload.Length, cancellationToken);
                await stream.FlushAsync(cancellationToken);

                byte[] ack = new byte[1];
                int bytesRead = await stream.ReadAsync(ack, 0, 1, cancellationToken);
                return bytesRead == 1 && ack[0] == STATUS_OK;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                client?.Close();
            }
        }

        /// <summary>
        /// Uploads a zip file to the server machine over TCP.
        /// </summary>
        public async Task<(bool success, string message)> UploadZipFileAsync(
            string zipFilePath,
            string? remoteFileName = null,
            IProgress<float>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (!File.Exists(zipFilePath))
            {
                return (false, $"File does not exist: {zipFilePath}");
            }

            string fileName = remoteFileName ?? Path.GetFileName(zipFilePath);
            var fileInfo = new FileInfo(zipFilePath);
            long fileSize = fileInfo.Length;

            Debug.Log($"[{Constants.LOG_TAG}] UploadZipFileAsync: Connecting to {config.ServerIp}:{config.ServerPort} for '{fileName}' ({fileSize} bytes)...");

            TcpClient? client = null;
            try
            {
                client = new TcpClient
                {
                    NoDelay = true,
                    SendBufferSize = config.BufferSizeBytes,
                    ReceiveBufferSize = 8192
                };

                // Connect with timeout
                var connectTask = client.ConnectAsync(config.ServerIp, config.ServerPort);
                var timeoutTask = Task.Delay(config.TimeoutSeconds * 1000, cancellationToken);
                if (await Task.WhenAny(connectTask, timeoutTask) == timeoutTask)
                {
                    return (false, $"Connection to {config.ServerIp}:{config.ServerPort} timed out ({config.TimeoutSeconds}s)");
                }

                await connectTask;

                using var stream = client.GetStream();
                stream.ReadTimeout = config.TimeoutSeconds * 1000;
                stream.WriteTimeout = config.TimeoutSeconds * 1000;

                // Prepare Header:
                // Magic (4) + Version (1) + Command (1) + FileNameLen (2 big-endian) + FileName (N UTF-8) + FileSize (8 big-endian)
                byte[] fileNameBytes = Encoding.UTF8.GetBytes(fileName);
                if (fileNameBytes.Length > ushort.MaxValue)
                {
                    return (false, "Filename exceeds maximum length");
                }

                ushort nameLen = (ushort)fileNameBytes.Length;
                int headerSize = 4 + 1 + 1 + 2 + nameLen + 8;
                byte[] header = new byte[headerSize];
                int offset = 0;

                // Magic
                Buffer.BlockCopy(MAGIC_HEADER, 0, header, offset, 4);
                offset += 4;
                // Version
                header[offset++] = PROTOCOL_VERSION;
                // Command
                header[offset++] = CMD_UPLOAD;
                // Name length (big endian)
                header[offset++] = (byte)((nameLen >> 8) & 0xFF);
                header[offset++] = (byte)(nameLen & 0xFF);
                // Name bytes
                Buffer.BlockCopy(fileNameBytes, 0, header, offset, nameLen);
                offset += nameLen;
                // File size (8 bytes big endian)
                long tempSize = fileSize;
                for (int i = 7; i >= 0; i--)
                {
                    header[offset + i] = (byte)(tempSize & 0xFF);
                    tempSize >>= 8;
                }
                offset += 8;

                // Send header
                await stream.WriteAsync(header, 0, header.Length, cancellationToken);
                await stream.FlushAsync(cancellationToken);

                // Stream file payload in chunks
                byte[] buffer = new byte[config.BufferSizeBytes];
                long totalBytesSent = 0;
                using (var fileStream = new FileStream(zipFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, config.BufferSizeBytes, true))
                {
                    int bytesRead;
                    while ((bytesRead = await fileStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
                    {
                        await stream.WriteAsync(buffer, 0, bytesRead, cancellationToken);
                        totalBytesSent += bytesRead;

                        float currentProgress = (float)totalBytesSent / fileSize;
                        progress?.Report(currentProgress);
                    }
                }

                await stream.FlushAsync(cancellationToken);
                Debug.Log($"[{Constants.LOG_TAG}] Sent {totalBytesSent}/{fileSize} bytes. Awaiting server acknowledgment...");

                // Read server response:
                // Status (1 byte) + MessageLen (2 bytes big-endian) + Message (M bytes UTF-8)
                byte[] statusBuf = new byte[1];
                await ReadExactAsync(stream, statusBuf, 0, 1, cancellationToken);
                byte status = statusBuf[0];

                byte[] msgLenBuf = new byte[2];
                await ReadExactAsync(stream, msgLenBuf, 0, 2, cancellationToken);
                ushort msgLen = (ushort)((msgLenBuf[0] << 8) | msgLenBuf[1]);

                string responseMsg = "";
                if (msgLen > 0)
                {
                    byte[] msgBuf = new byte[msgLen];
                    await ReadExactAsync(stream, msgBuf, 0, msgLen, cancellationToken);
                    responseMsg = Encoding.UTF8.GetString(msgBuf);
                }

                bool isSuccess = (status == STATUS_OK);
                Debug.Log($"[{Constants.LOG_TAG}] Server response: status={status}, message='{responseMsg}'");
                return (isSuccess, responseMsg);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{Constants.LOG_TAG}] Upload failed: {ex.Message}");
                return (false, ex.Message);
            }
            finally
            {
                client?.Close();
            }
        }

        private static async Task ReadExactAsync(NetworkStream stream, byte[] buffer, int offset, int count, CancellationToken ct)
        {
            int totalRead = 0;
            while (totalRead < count)
            {
                int read = await stream.ReadAsync(buffer, offset + totalRead, count - totalRead, ct);
                if (read == 0)
                {
                    throw new EndOfStreamException($"Socket closed unexpectedly before reading {count} bytes (read {totalRead})");
                }
                totalRead += read;
            }
        }
    }
}


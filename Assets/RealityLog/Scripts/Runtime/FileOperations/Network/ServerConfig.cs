#nullable enable

using System;
using System.IO;
using UnityEngine;
using RealityLog.Common;

namespace RealityLog.Network
{
    /// <summary>
    /// Configuration settings for the TCP server connection.
    /// Supports loading/saving from persistent JSON file and PlayerPrefs.
    /// </summary>
    [Serializable]
    public class ServerConfig
    {
        public const string CONFIG_FILENAME = "server_config.json";
        public const string PREF_SERVER_IP = "OQC_Server_IP";
        public const string PREF_SERVER_PORT = "OQC_Server_Port";
        public const string PREF_AUTO_UPLOAD = "OQC_Auto_Upload";
        public const string PREF_AUDIO_SLATE = "OQC_Audio_Slate";

        [SerializeField] private string serverIp = "192.168.1.100";
        [SerializeField] private int serverPort = 9001;
        [SerializeField] private bool autoUploadOnFinish = false;
        [SerializeField] private bool enableAudioSlate = true;
        [SerializeField] private int timeoutSeconds = 30;
        [SerializeField] private int bufferSizeBytes = 65536; // 64 KB

        public string ServerIp
        {
            get => serverIp;
            set => serverIp = value;
        }

        public int ServerPort
        {
            get => serverPort;
            set => serverPort = value;
        }

        public bool AutoUploadOnFinish
        {
            get => autoUploadOnFinish;
            set => autoUploadOnFinish = value;
        }

        public bool EnableAudioSlate
        {
            get => enableAudioSlate;
            set => enableAudioSlate = value;
        }

        public int TimeoutSeconds
        {
            get => timeoutSeconds;
            set => timeoutSeconds = value;
        }

        public int BufferSizeBytes
        {
            get => bufferSizeBytes;
            set => bufferSizeBytes = value;
        }

        public static string GetConfigFilePath()
        {
            return Path.Combine(Application.persistentDataPath, CONFIG_FILENAME);
        }

        public static ServerConfig LoadOrCreateDefault()
        {
            var config = new ServerConfig();
            var netInfo = NetworkHelper.GetHeadsetNetworkInfo();

            // Set smart default based on detected headset subnet
            if (netInfo.IsDetected)
            {
                config.serverIp = $"{netInfo.SubnetPrefix}100";
            }

            string path = GetConfigFilePath();

            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    JsonUtility.FromJsonOverwrite(json, config);
                    if (PlayerPrefs.HasKey(PREF_AUDIO_SLATE))
                    {
                        config.EnableAudioSlate = PlayerPrefs.GetInt(PREF_AUDIO_SLATE, 1) == 1;
                    }
                    else
                    {
                        PlayerPrefs.SetInt(PREF_AUDIO_SLATE, config.EnableAudioSlate ? 1 : 0);
                        PlayerPrefs.Save();
                    }
                    Debug.Log($"[{Constants.LOG_TAG}] ServerConfig: Loaded from {path} -> {config.ServerIp}:{config.ServerPort} (AudioSlate={config.EnableAudioSlate})");
                    return config;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{Constants.LOG_TAG}] ServerConfig: Failed to load {path}, using defaults. Error: {ex.Message}");
            }

            // Fallback to PlayerPrefs if available
            if (PlayerPrefs.HasKey(PREF_SERVER_IP))
            {
                config.ServerIp = PlayerPrefs.GetString(PREF_SERVER_IP, config.ServerIp);
            }
            if (PlayerPrefs.HasKey(PREF_SERVER_PORT))
            {
                config.ServerPort = PlayerPrefs.GetInt(PREF_SERVER_PORT, config.ServerPort);
            }
            if (PlayerPrefs.HasKey(PREF_AUTO_UPLOAD))
            {
                config.AutoUploadOnFinish = PlayerPrefs.GetInt(PREF_AUTO_UPLOAD, 0) == 1;
            }
            if (PlayerPrefs.HasKey(PREF_AUDIO_SLATE))
            {
                config.EnableAudioSlate = PlayerPrefs.GetInt(PREF_AUDIO_SLATE, 1) == 1;
            }

            // Save default config file so user can easily inspect and edit it on Quest
            config.Save();
            return config;
        }

        public void Save()
        {
            try
            {
                string path = GetConfigFilePath();
                string json = JsonUtility.ToJson(this, true);
                File.WriteAllText(path, json);

                PlayerPrefs.SetString(PREF_SERVER_IP, serverIp);
                PlayerPrefs.SetInt(PREF_SERVER_PORT, serverPort);
                PlayerPrefs.SetInt(PREF_AUTO_UPLOAD, autoUploadOnFinish ? 1 : 0);
                PlayerPrefs.SetInt(PREF_AUDIO_SLATE, enableAudioSlate ? 1 : 0);
                PlayerPrefs.Save();

                Debug.Log($"[{Constants.LOG_TAG}] ServerConfig: Saved to {path} ({serverIp}:{serverPort}, AudioSlate={enableAudioSlate})");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{Constants.LOG_TAG}] ServerConfig: Failed to save config: {ex.Message}");
            }
        }
    }
}


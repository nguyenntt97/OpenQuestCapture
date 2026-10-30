#nullable enable

using System;
using System.Globalization;
using System.IO;
using UnityEngine;
using RealityLog.Common;

namespace RealityLog
{
    /// <summary>
    /// Plays an acoustic FM chirp slate ("research_audio_slate") through the Quest 3 speakers
    /// when a recording session starts (and optionally stops), and logs exact Quest hardware
    /// timestamps to sync_slate.csv for sub-millisecond cross-camera synchronization.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class AudioSlatePlayer : MonoBehaviour
    {
        public const string PREF_AUDIO_SLATE = "OQC_Audio_Slate";
        public const string SLATE_RESOURCE_NAME = "research_audio_slate";
        public const string SLATE_CSV_FILENAME = "sync_slate.csv";

        // Exact chirp parameters matching gen_chirp.py
        public const int SAMPLE_RATE = 48000;
        public const double LEAD_IN_SEC = 0.5;
        public const double CHIRP_DURATION_SEC = 0.5;
        public const double LEAD_OUT_SEC = 0.5;
        public const double F0_HZ = 1000.0;
        public const double F1_HZ = 10000.0;
        public const double TUKEY_ALPHA = 0.05;
        public const float AMPLITUDE = 0.85f;

        private AudioSource? audioSource;
        private AudioClip? slateClip;
        private string? activeSessionDirPath;

        public static bool IsAudioSlateEnabled
        {
            get => PlayerPrefs.GetInt(PREF_AUDIO_SLATE, 1) == 1;
            set
            {
                PlayerPrefs.SetInt(PREF_AUDIO_SLATE, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        private void Awake()
        {
            EnsureInitialized();
        }

        private void EnsureInitialized()
        {
            if (audioSource == null)
            {
                audioSource = GetComponent<AudioSource>();
                if (audioSource == null)
                {
                    audioSource = gameObject.AddComponent<AudioSource>();
                }
                audioSource.playOnAwake = false;
                audioSource.loop = false;
                audioSource.spatialBlend = 0f; // 2D stereo at full volume across both Quest speakers
                audioSource.volume = 1.0f;
                audioSource.priority = 0; // Highest priority
            }

            if (slateClip == null)
            {
                slateClip = Resources.Load<AudioClip>(SLATE_RESOURCE_NAME);
                if (slateClip == null)
                {
                    slateClip = SynthesizeChirpSlateClip();
                    Debug.Log($"[{Constants.LOG_TAG}] AudioSlatePlayer: Synthesized 48kHz FM chirp slate clip in memory.");
                }
                else
                {
                    Debug.Log($"[{Constants.LOG_TAG}] AudioSlatePlayer: Loaded '{SLATE_RESOURCE_NAME}' from Resources ({slateClip.frequency}Hz, {slateClip.length:F2}s).");
                }
            }
        }

        /// <summary>
        /// Triggers the FM chirp audio slate at the start of a recording session and writes sync_slate.csv.
        /// </summary>
        public void OnStartRecording(string sessionDirectoryName)
        {
            if (!IsAudioSlateEnabled)
            {
                Debug.Log($"[{Constants.LOG_TAG}] AudioSlatePlayer: Audio Slate is disabled in Options. Skipping chirp.");
                activeSessionDirPath = null;
                return;
            }

            EnsureInitialized();

            if (string.IsNullOrEmpty(sessionDirectoryName))
            {
                return;
            }

            activeSessionDirPath = Path.Combine(Application.persistentDataPath, sessionDirectoryName);
            Directory.CreateDirectory(activeSessionDirPath);

            string csvPath = Path.Combine(activeSessionDirPath, SLATE_CSV_FILENAME);
            WriteCsvHeaderIfNeeded(csvPath);

            PlayAndLogSlate("start_slate", csvPath);
        }

        /// <summary>
        /// Triggers the FM chirp audio slate at the end of a recording session (before streams close)
        /// and logs an "end_slate" row to sync_slate.csv for clock drift/skew estimation.
        /// Returns the duration in seconds to wait for the chirp to finish before stopping capture.
        /// </summary>
        public float OnStopRecording(string? sessionDirectoryName)
        {
            if (!IsAudioSlateEnabled)
            {
                return 0f;
            }

            EnsureInitialized();

            string? dirPath = activeSessionDirPath;
            if (string.IsNullOrEmpty(dirPath) && !string.IsNullOrEmpty(sessionDirectoryName))
            {
                dirPath = Path.Combine(Application.persistentDataPath, sessionDirectoryName);
            }

            if (string.IsNullOrEmpty(dirPath))
            {
                return 0f;
            }

            Directory.CreateDirectory(dirPath);
            string csvPath = Path.Combine(dirPath, SLATE_CSV_FILENAME);
            WriteCsvHeaderIfNeeded(csvPath);

            PlayAndLogSlate("end_slate", csvPath);

            // Wait for 0.05s schedule delay + 0.5s lead-in + 0.5s chirp + 0.1s tail margin = 1.15s
            return (float)(0.05 + LEAD_IN_SEC + CHIRP_DURATION_SEC + 0.10);
        }

        /// <summary>
        /// Optionally triggers a preview chirp from the Options menu when toggled ON.
        /// </summary>
        public void PlayPreview()
        {
            EnsureInitialized();
            if (audioSource != null && slateClip != null)
            {
                audioSource.Stop();
                audioSource.clip = slateClip;
                audioSource.Play();
            }
        }

        private void PlayAndLogSlate(string eventType, string csvPath)
        {
            if (audioSource == null || slateClip == null)
                return;

            const double scheduleDelaySec = 0.05; // 50 ms DSP buffer lookahead

            double nowOvrSec = OVRPlugin.GetTimeInSeconds();
            long nowUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            double dspStart = AudioSettings.dspTime + scheduleDelaySec;

            audioSource.Stop();
            audioSource.clip = slateClip;
            audioSource.PlayScheduled(dspStart);

            double clipStartOvrSec = nowOvrSec + scheduleDelaySec;
            double chirpStartOvrSec = clipStartOvrSec + LEAD_IN_SEC;
            double chirpEndOvrSec = chirpStartOvrSec + CHIRP_DURATION_SEC;

            long clipStartUnixMs = nowUnixMs + (long)Math.Round(scheduleDelaySec * 1000.0);
            long chirpStartUnixMs = clipStartUnixMs + (long)Math.Round(LEAD_IN_SEC * 1000.0);
            long chirpEndUnixMs = chirpStartUnixMs + (long)Math.Round(CHIRP_DURATION_SEC * 1000.0);

            try
            {
                string row = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3},{4:F6},{5:F6},{6:F6},{7},{8:F1},{9:F1},{10},{11}\n",
                    eventType,
                    clipStartUnixMs,
                    chirpStartUnixMs,
                    chirpEndUnixMs,
                    clipStartOvrSec,
                    chirpStartOvrSec,
                    chirpEndOvrSec,
                    SAMPLE_RATE,
                    F0_HZ,
                    F1_HZ,
                    (int)(CHIRP_DURATION_SEC * 1000),
                    (int)(LEAD_IN_SEC * 1000)
                );

                File.AppendAllText(csvPath, row);
                Debug.Log($"[{Constants.LOG_TAG}] AudioSlatePlayer: Played '{eventType}' FM chirp (chirp_start_unix_ms={chirpStartUnixMs}, chirp_start_ovr_sec={chirpStartOvrSec:F6})");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{Constants.LOG_TAG}] AudioSlatePlayer: Failed to write {csvPath}: {ex.Message}");
            }
        }

        private static void WriteCsvHeaderIfNeeded(string csvPath)
        {
            try
            {
                if (!File.Exists(csvPath))
                {
                    const string header = "event_type,clip_start_unix_ms,chirp_start_unix_ms,chirp_end_unix_ms,clip_start_ovr_sec,chirp_start_ovr_sec,chirp_end_ovr_sec,sample_rate_hz,f0_hz,f1_hz,chirp_duration_ms,lead_in_ms\n";
                    File.WriteAllText(csvPath, header);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{Constants.LOG_TAG}] AudioSlatePlayer: Failed to write CSV header: {ex.Message}");
            }
        }

        /// <summary>
        /// Exact procedural synthesis matching gen_chirp.py (48kHz, 0.5s lead-in, 0.5s 1-10kHz linear FM chirp with Tukey alpha=0.05 window, 0.5s lead-out).
        /// Used as a guaranteed fallback if Resources/research_audio_slate.wav is not yet imported by Unity.
        /// </summary>
        private static AudioClip SynthesizeChirpSlateClip()
        {
            int leadInSamples = (int)(SAMPLE_RATE * LEAD_IN_SEC);
            int chirpSamples = (int)(SAMPLE_RATE * CHIRP_DURATION_SEC);
            int leadOutSamples = (int)(SAMPLE_RATE * LEAD_OUT_SEC);
            int totalSamples = leadInSamples + chirpSamples + leadOutSamples;

            float[] samples = new float[totalSamples];
            double k = (F1_HZ - F0_HZ) / CHIRP_DURATION_SEC;

            for (int i = 0; i < chirpSamples; i++)
            {
                double t = (double)i / SAMPLE_RATE;
                double phase = 2.0 * Math.PI * (F0_HZ * t + 0.5 * k * t * t);
                double window = TukeyWindow(i, chirpSamples, TUKEY_ALPHA);
                samples[leadInSamples + i] = (float)(Math.Sin(phase) * window * AMPLITUDE);
            }

            AudioClip clip = AudioClip.Create("research_audio_slate", totalSamples, 1, SAMPLE_RATE, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static double TukeyWindow(int index, int length, double alpha)
        {
            if (length <= 1 || alpha <= 0.0)
                return 1.0;

            double x = (double)index / (length - 1);
            if (x < alpha / 2.0)
            {
                return 0.5 * (1.0 + Math.Cos(Math.PI * (2.0 * x / alpha - 1.0)));
            }
            if (x > 1.0 - alpha / 2.0)
            {
                return 0.5 * (1.0 + Math.Cos(Math.PI * (2.0 * x / alpha - 2.0 / alpha + 1.0)));
            }
            return 1.0;
        }
    }
}


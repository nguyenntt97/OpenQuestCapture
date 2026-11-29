#nullable enable

using System;
using System.Net;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using RealityLog.Common;
using RealityLog.Network;

namespace RealityLog.UI
{
    /// <summary>
    /// In-VR UI component that displays the headset's current IP and provides fast,
    /// smart autofill input + an on-canvas VR Numpad for configuring Server IP and Port.
    /// </summary>
    public class ServerSettingsUI : MonoBehaviour
    {
        private RecordingNetworkClient? networkClient;
        private ServerConfig config = new ServerConfig();

        private string headsetIp = "Unknown";
        private string subnetPrefix = "192.168.1.";
        private int lastOctet = 100;
        private int serverPort = 9001;

        private TextMeshProUGUI? infoText;
        private TextMeshProUGUI? statusText;

        // In-VR on-canvas Numpad state (works reliably in Quest passthrough without OS keyboard overlay)
        private GameObject? numpadPanel;
        private TextMeshProUGUI? numpadDisplayText;
        private bool isEditingPort = false;
        private string numpadBuffer = "";

        private TMP_FontAsset? sharedFont;
        private Material? sharedFontMaterial;

        private void Start()
        {
            Initialize();
        }

        public void Initialize()
        {
            // Find network client
            networkClient = FindFirstObjectByType<RecordingNetworkClient>();
            if (networkClient == null)
            {
                var operations = FindFirstObjectByType<RealityLog.FileOperations.RecordingOperations>();
                if (operations != null)
                {
                    networkClient = operations.NetworkClient;
                }
            }

            config = ServerConfig.LoadOrCreateDefault();
            serverPort = config.ServerPort;

            // Detect headset IP and subnet
            var netInfo = NetworkHelper.GetHeadsetNetworkInfo();
            headsetIp = netInfo.IpAddress;

            if (netInfo.IsDetected)
            {
                subnetPrefix = netInfo.SubnetPrefix;
            }

            // Extract last octet from saved server IP if on same prefix, or smart default
            var (savedPrefix, savedOctet) = NetworkHelper.SplitIp(config.ServerIp);
            if (savedPrefix == subnetPrefix)
            {
                lastOctet = savedOctet;
            }
            else if (netInfo.IsDetected && config.ServerIp == "192.168.1.100")
            {
                // Never edited before, auto-suggest last octet near headset or default
                lastOctet = (netInfo.LastOctet == 100) ? 101 : 100;
                config.ServerIp = $"{subnetPrefix}{lastOctet}";
                config.Save();
            }
            else
            {
                subnetPrefix = savedPrefix;
                lastOctet = savedOctet;
            }

            CreateUI();
            UpdateLabels();
        }

        private void CreateUI()
        {
            // Reference font
            var sampleTmp = GetComponentInChildren<TextMeshProUGUI>();
            sharedFont = sampleTmp?.font;
            sharedFontMaterial = sampleTmp?.fontSharedMaterial;

            // Container Panel
            var container = new GameObject("ServerSettingsBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            container.transform.SetParent(transform, false);
            container.layer = gameObject.layer;

            var rect = container.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(0f, -425f);
            rect.sizeDelta = new Vector2(940f, 110f);

            var bg = container.GetComponent<Image>();
            bg.color = new Color(0.12f, 0.12f, 0.14f, 0.95f);
            bg.raycastTarget = false;

            // Row 1: Header Info & IP Display
            var infoObj = new GameObject("InfoText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            infoObj.transform.SetParent(container.transform, false);
            infoObj.layer = gameObject.layer;

            var infoRect = infoObj.GetComponent<RectTransform>();
            infoRect.anchorMin = new Vector2(0f, 1f);
            infoRect.anchorMax = new Vector2(1f, 1f);
            infoRect.pivot = new Vector2(0.5f, 1f);
            infoRect.anchoredPosition = new Vector2(0f, -10f);
            infoRect.sizeDelta = new Vector2(-30f, 36f);

            infoText = infoObj.GetComponent<TextMeshProUGUI>();
            infoText.fontSize = 20;
            infoText.alignment = TextAlignmentOptions.MidlineLeft;
            infoText.color = Color.white;
            infoText.raycastTarget = false;
            if (sharedFont != null) { infoText.font = sharedFont; infoText.fontSharedMaterial = sharedFontMaterial; }

            // Row 1 Right: Status
            var statusObj = new GameObject("StatusText", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            statusObj.transform.SetParent(container.transform, false);
            statusObj.layer = gameObject.layer;

            var statusRect = statusObj.GetComponent<RectTransform>();
            statusRect.anchorMin = new Vector2(1f, 1f);
            statusRect.anchorMax = new Vector2(1f, 1f);
            statusRect.pivot = new Vector2(1f, 1f);
            statusRect.anchoredPosition = new Vector2(-15f, -10f);
            statusRect.sizeDelta = new Vector2(280f, 36f);

            statusText = statusObj.GetComponent<TextMeshProUGUI>();
            statusText.fontSize = 19;
            statusText.alignment = TextAlignmentOptions.MidlineRight;
            statusText.color = new Color(0.7f, 0.7f, 0.7f, 1f);
            statusText.text = "";
            statusText.raycastTarget = false;
            if (sharedFont != null) { statusText.font = sharedFont; statusText.fontSharedMaterial = sharedFontMaterial; }

            // Row 2: Buttons
            float buttonY = -72f;
            float buttonH = 46f;

            // Stepper buttons (step IP last octet or Port depending on active mode)
            CreateButton(container.transform, "BtnMinus10", "-10", new Vector2(15f, buttonY), new Vector2(68f, buttonH), new Color(0.24f, 0.24f, 0.28f, 1f), () => StepActiveValue(-10), sharedFont, sharedFontMaterial);
            CreateButton(container.transform, "BtnMinus1", "-1", new Vector2(90f, buttonY), new Vector2(58f, buttonH), new Color(0.24f, 0.24f, 0.28f, 1f), () => StepActiveValue(-1), sharedFont, sharedFontMaterial);
            CreateButton(container.transform, "BtnPlus1", "+1", new Vector2(155f, buttonY), new Vector2(58f, buttonH), new Color(0.24f, 0.24f, 0.28f, 1f), () => StepActiveValue(1), sharedFont, sharedFontMaterial);
            CreateButton(container.transform, "BtnPlus10", "+10", new Vector2(220f, buttonY), new Vector2(68f, buttonH), new Color(0.24f, 0.24f, 0.28f, 1f), () => StepActiveValue(10), sharedFont, sharedFontMaterial);

            // Action buttons (Type IP, Set Port, Test Connection, Save)
            CreateButton(container.transform, "BtnTypeIp", "Type IP", new Vector2(300f, buttonY), new Vector2(120f, buttonH), new Color(0.2f, 0.45f, 0.75f, 1f), OpenIpNumpad, sharedFont, sharedFontMaterial);
            CreateButton(container.transform, "BtnSetPort", "Set Port", new Vector2(430f, buttonY), new Vector2(125f, buttonH), new Color(0.45f, 0.3f, 0.72f, 1f), OpenPortNumpad, sharedFont, sharedFontMaterial);
            CreateButton(container.transform, "BtnTest", "Test Conn", new Vector2(565f, buttonY), new Vector2(175f, buttonH), new Color(0.75f, 0.5f, 0.15f, 1f), () => _ = TestConnection(), sharedFont, sharedFontMaterial);
            CreateButton(container.transform, "BtnSave", "Save IP/Port", new Vector2(750f, buttonY), new Vector2(175f, buttonH), new Color(0.2f, 0.65f, 0.3f, 1f), SaveConfig, sharedFont, sharedFontMaterial);

            CreateNumpadPopup();
        }

        private void CreateNumpadPopup()
        {
            numpadPanel = new GameObject("VRNumpadPopup", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            numpadPanel.transform.SetParent(transform, false);
            numpadPanel.layer = gameObject.layer;

            var rect = numpadPanel.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(0f, -210f);
            rect.sizeDelta = new Vector2(680f, 260f);

            var bg = numpadPanel.GetComponent<Image>();
            bg.color = new Color(0.08f, 0.09f, 0.12f, 0.98f);
            bg.raycastTarget = true;

            // Display header inside Numpad
            var dispObj = new GameObject("NumpadDisplay", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            dispObj.transform.SetParent(numpadPanel.transform, false);
            dispObj.layer = gameObject.layer;

            var dispRect = dispObj.GetComponent<RectTransform>();
            dispRect.anchorMin = new Vector2(0f, 1f);
            dispRect.anchorMax = new Vector2(1f, 1f);
            dispRect.pivot = new Vector2(0.5f, 1f);
            dispRect.anchoredPosition = new Vector2(0f, -10f);
            dispRect.sizeDelta = new Vector2(-30f, 44f);

            numpadDisplayText = dispObj.GetComponent<TextMeshProUGUI>();
            numpadDisplayText.fontSize = 24;
            numpadDisplayText.fontStyle = FontStyles.Bold;
            numpadDisplayText.alignment = TextAlignmentOptions.MidlineLeft;
            numpadDisplayText.color = Color.white;
            numpadDisplayText.raycastTarget = false;
            if (sharedFont != null) { numpadDisplayText.font = sharedFont; numpadDisplayText.fontSharedMaterial = sharedFontMaterial; }

            Color digitColor = new Color(0.22f, 0.24f, 0.30f, 1f);
            Color actionColor = new Color(0.35f, 0.25f, 0.25f, 1f);
            Color presetColor = new Color(0.25f, 0.32f, 0.48f, 1f);

            float row1Y = -85f;
            float row2Y = -145f;
            float row3Y = -205f;
            float btnH = 50f;
            float btnW = 72f;
            float startX = 18f;
            float gap = 80f;

            // Row 1: 1 2 3 4 5 | Bksp | Apply
            string[] r1 = { "1", "2", "3", "4", "5" };
            for (int i = 0; i < r1.Length; i++)
            {
                string d = r1[i];
                CreateButton(numpadPanel.transform, $"Key_{d}", d, new Vector2(startX + i * gap, row1Y), new Vector2(btnW, btnH), digitColor, () => AppendNumpadChar(d), sharedFont, sharedFontMaterial);
            }
            CreateButton(numpadPanel.transform, "Key_Bksp", "Bksp", new Vector2(startX + 5 * gap, row1Y), new Vector2(105f, btnH), actionColor, BackspaceNumpad, sharedFont, sharedFontMaterial);
            CreateButton(numpadPanel.transform, "Key_Apply", "Apply", new Vector2(startX + 5 * gap + 115f, row1Y), new Vector2(125f, btnH), new Color(0.18f, 0.65f, 0.3f, 1f), ApplyNumpadInput, sharedFont, sharedFontMaterial);

            // Row 2: 6 7 8 9 0 | Clear | Close
            string[] r2 = { "6", "7", "8", "9", "0" };
            for (int i = 0; i < r2.Length; i++)
            {
                string d = r2[i];
                CreateButton(numpadPanel.transform, $"Key_{d}", d, new Vector2(startX + i * gap, row2Y), new Vector2(btnW, btnH), digitColor, () => AppendNumpadChar(d), sharedFont, sharedFontMaterial);
            }
            CreateButton(numpadPanel.transform, "Key_Clear", "Clear", new Vector2(startX + 5 * gap, row2Y), new Vector2(105f, btnH), actionColor, ClearNumpad, sharedFont, sharedFontMaterial);
            CreateButton(numpadPanel.transform, "Key_Close", "Cancel", new Vector2(startX + 5 * gap + 115f, row2Y), new Vector2(125f, btnH), new Color(0.5f, 0.2f, 0.2f, 1f), CloseNumpad, sharedFont, sharedFontMaterial);

            // Row 3: . (dot) and Quick Port Presets (9001, 9002, 8000, 5000)
            CreateButton(numpadPanel.transform, "Key_Dot", ".", new Vector2(startX, row3Y), new Vector2(btnW, btnH), digitColor, () => AppendNumpadChar("."), sharedFont, sharedFontMaterial);
            CreateButton(numpadPanel.transform, "Preset_9001", "Port 9001", new Vector2(startX + gap, row3Y), new Vector2(130f, btnH), presetColor, () => SetPortPreset(9001), sharedFont, sharedFontMaterial);
            CreateButton(numpadPanel.transform, "Preset_9002", "Port 9002", new Vector2(startX + gap + 140f, row3Y), new Vector2(130f, btnH), presetColor, () => SetPortPreset(9002), sharedFont, sharedFontMaterial);
            CreateButton(numpadPanel.transform, "Preset_8080", "Port 8080", new Vector2(startX + gap + 280f, row3Y), new Vector2(130f, btnH), presetColor, () => SetPortPreset(8080), sharedFont, sharedFontMaterial);
            CreateButton(numpadPanel.transform, "Preset_5000", "Port 5000", new Vector2(startX + gap + 420f, row3Y), new Vector2(130f, btnH), presetColor, () => SetPortPreset(5000), sharedFont, sharedFontMaterial);

            numpadPanel.SetActive(false);
        }

        private GameObject CreateButton(
            Transform parent,
            string name,
            string label,
            Vector2 position,
            Vector2 size,
            Color bgColor,
            Action onClick,
            TMP_FontAsset? fontAsset,
            Material? fontMaterial)
        {
            var btnObj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            btnObj.transform.SetParent(parent, false);
            btnObj.layer = gameObject.layer;

            var rect = btnObj.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;

            var img = btnObj.GetComponent<Image>();
            img.color = bgColor;
            img.raycastTarget = true;

            var btn = btnObj.GetComponent<Button>();
            var colors = btn.colors;
            colors.normalColor = bgColor;
            colors.highlightedColor = Color.Lerp(bgColor, Color.white, 0.25f);
            colors.pressedColor = Color.Lerp(bgColor, Color.black, 0.25f);
            btn.colors = colors;
            btn.onClick.AddListener(() => onClick());

            var textObj = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            textObj.transform.SetParent(btnObj.transform, false);
            textObj.layer = gameObject.layer;

            var textRect = textObj.GetComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.sizeDelta = Vector2.zero;

            var tmp = textObj.GetComponent<TextMeshProUGUI>();
            tmp.text = label;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.fontSize = 19;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = Color.white;
            tmp.raycastTarget = false;
            if (fontAsset != null) { tmp.font = fontAsset; tmp.fontSharedMaterial = fontMaterial; }

            return btnObj;
        }

        private void StepActiveValue(int delta)
        {
            if (isEditingPort)
            {
                serverPort = Mathf.Clamp(serverPort + delta, 1, 65535);
                numpadBuffer = serverPort.ToString();
                UpdateNumpadDisplay();
                UpdateLabels();
                AutoSave();
                SetStatus($"Port: {serverPort}", Color.cyan);
            }
            else
            {
                lastOctet = Mathf.Clamp(lastOctet + delta, 1, 254);
                numpadBuffer = $"{subnetPrefix}{lastOctet}";
                UpdateNumpadDisplay();
                UpdateLabels();
                AutoSave();
            }
        }

        private void OpenIpNumpad()
        {
            isEditingPort = false;
            numpadBuffer = $"{subnetPrefix}{lastOctet}";
            if (numpadPanel != null)
            {
                numpadPanel.SetActive(true);
            }
            UpdateNumpadDisplay();
            UpdateLabels();
            SetStatus("Editing IP on VR Keypad", Color.yellow);
        }

        private void OpenPortNumpad()
        {
            isEditingPort = true;
            numpadBuffer = serverPort.ToString();
            if (numpadPanel != null)
            {
                numpadPanel.SetActive(true);
            }
            UpdateNumpadDisplay();
            UpdateLabels();
            SetStatus("Editing Port (-/+ or Keypad)", Color.yellow);
        }

        private void AppendNumpadChar(string ch)
        {
            if (isEditingPort && ch == ".")
                return; // Port only uses digits

            if (numpadBuffer.Length < 21)
            {
                numpadBuffer += ch;
                UpdateNumpadDisplay();
            }
        }

        private void BackspaceNumpad()
        {
            if (numpadBuffer.Length > 0)
            {
                numpadBuffer = numpadBuffer.Substring(0, numpadBuffer.Length - 1);
                UpdateNumpadDisplay();
            }
        }

        private void ClearNumpad()
        {
            numpadBuffer = isEditingPort ? "" : subnetPrefix;
            UpdateNumpadDisplay();
        }

        private void SetPortPreset(int presetPort)
        {
            serverPort = presetPort;
            numpadBuffer = serverPort.ToString();
            UpdateNumpadDisplay();
            UpdateLabels();
            SaveConfig();
            SetStatus($"✓ Port set to {serverPort}", Color.green);
            if (numpadPanel != null)
            {
                numpadPanel.SetActive(false);
            }
        }

        private void ApplyNumpadInput()
        {
            string input = numpadBuffer.Trim();
            if (isEditingPort)
            {
                if (int.TryParse(input, out int parsedPort) && parsedPort >= 1 && parsedPort <= 65535)
                {
                    serverPort = parsedPort;
                    UpdateLabels();
                    SaveConfig();
                    SetStatus($"✓ Port set to {serverPort}", Color.green);
                    if (numpadPanel != null) numpadPanel.SetActive(false);
                }
                else
                {
                    SetStatus("Invalid Port (1-65535)", Color.red);
                }
            }
            else
            {
                // Allow either full IP ("192.168.101.33") or just the last octet ("33")
                if (int.TryParse(input, out int singleOctet) && singleOctet >= 1 && singleOctet <= 254)
                {
                    lastOctet = singleOctet;
                    UpdateLabels();
                    SaveConfig();
                    SetStatus($"✓ IP set to {subnetPrefix}{lastOctet}", Color.green);
                    if (numpadPanel != null) numpadPanel.SetActive(false);
                }
                else if (IPAddress.TryParse(input, out _))
                {
                    var (p, o) = NetworkHelper.SplitIp(input);
                    subnetPrefix = p;
                    lastOctet = o;
                    UpdateLabels();
                    SaveConfig();
                    SetStatus($"✓ IP set to {subnetPrefix}{lastOctet}", Color.green);
                    if (numpadPanel != null) numpadPanel.SetActive(false);
                }
                else
                {
                    SetStatus("Invalid IP address", Color.red);
                }
            }
        }

        private void CloseNumpad()
        {
            if (numpadPanel != null)
            {
                numpadPanel.SetActive(false);
            }
            SetStatus("", Color.white);
        }

        private void UpdateNumpadDisplay()
        {
            if (numpadDisplayText != null)
            {
                string modeLabel = isEditingPort ? "Enter Server Port (1-65535)" : "Enter Server IP";
                numpadDisplayText.text = $"{modeLabel}:  <color=#ffff66>{numpadBuffer}_</color>";
            }
        }

        private void UpdateLabels()
        {
            if (infoText != null)
            {
                string ipHighlight = isEditingPort ? $"{subnetPrefix}<b>{lastOctet}</b>" : $"<color=#ffaa44><b>{subnetPrefix}{lastOctet}</b></color>";
                string portHighlight = isEditingPort ? $"<color=#ffaa44><b>{serverPort}</b></color>" : $"<color=#88ddff><b>{serverPort}</b></color>";
                infoText.text = $"Headset: <color=#88ff88>{headsetIp}</color>   |   Server: {ipHighlight}:{portHighlight}";
            }
        }

        private void AutoSave()
        {
            string targetIp = $"{subnetPrefix}{lastOctet}";
            config.ServerIp = targetIp;
            config.ServerPort = serverPort;
            config.EnableAudioSlate = AudioSlatePlayer.IsAudioSlateEnabled;
            config.EnablePreviewStream = PreviewStreamController.IsPreviewStreamEnabled;
            config.Save();

            if (networkClient != null)
            {
                networkClient.ServerIp = targetIp;
                networkClient.ServerPort = serverPort;
            }
        }

        public void SaveConfig()
        {
            AutoSave();
            SetStatus($"✓ Saved ({subnetPrefix}{lastOctet}:{serverPort})", Color.green);
        }

        private async Task TestConnection()
        {
            string targetIp = $"{subnetPrefix}{lastOctet}";
            SetStatus("Connecting...", Color.yellow);

            if (networkClient == null)
            {
                networkClient = FindFirstObjectByType<RecordingNetworkClient>();
            }

            if (networkClient != null)
            {
                bool success = await networkClient.TestConnectionAsync(targetIp, serverPort, 3000);
                if (success)
                {
                    SetStatus($"✓ Connected to {targetIp}:{serverPort}!", Color.green);
                }
                else
                {
                    SetStatus($"✗ Failed to reach {targetIp}:{serverPort}", Color.red);
                }
            }
            else
            {
                SetStatus("✗ Network client not found", Color.red);
            }
        }

        public void SetStatus(string message, Color color)
        {
            if (statusText != null)
            {
                statusText.text = message;
                statusText.color = color;
            }
        }
    }
}

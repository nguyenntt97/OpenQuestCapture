# Server Machine Setup & Wireless Session Transfer

This guide explains how to connect your Meta Quest 3 running **OpenQuestCapture** to a PC/server machine on your local Wi-Fi network and stream/transfer recorded sessions automatically over TCP.

---

## 1. Quick Start

### Step 1: Start the Python Receiver Server on your PC
On your server machine (Linux, macOS, or Windows):
```bash
python3 server/openquest_server.py --port 9001 --extract
```
When started, the script automatically prints your machine's local IP address (e.g. `192.168.1.100` or `192.168.101.33`).

Options:
- `--host`: Host IP to bind (default: `0.0.0.0`)
- `--port`: Port number (default: `9001`)
- `--preview-port`: HTTP port for live passthrough preview viewer (`0` to disable, default: `9002`)
- `--output` / `-o`: Directory to save recordings (default: `./received_recordings`)
- `--extract` / `-x`: Automatically extract `.zip` archives into subfolders (default: `True`)
- `--no-extract`: Keep archives as `.zip` without unzipping

---

## 2. Configuring Server IP on Meta Quest 3

The app stores its connection settings in:
```
/sdcard/Android/data/com.samusynth.OpenQuestCapture/files/server_config.json
```

On first launch, the app generates a default configuration file if it does not already exist:
```json
{
  "serverIp": "192.168.101.33",
  "serverPort": 9001,
  "autoUploadOnFinish": false,
  "timeoutSeconds": 30,
  "bufferSizeBytes": 65536
}
```

### Editing via ADB:
You can pull, edit, and push the config file over USB or Wi-Fi:
```bash
# Pull existing config
adb pull /sdcard/Android/data/com.samusynth.OpenQuestCapture/files/server_config.json ./server_config.json

# (Edit serverIp and serverPort in server_config.json)

# Push updated config back to Quest
adb push ./server_config.json /sdcard/Android/data/com.samusynth.OpenQuestCapture/files/server_config.json
```

---

## 3. How to Upload Recordings in the App

### Manual Upload via In-Headset UI
1. Put on your Meta Quest 3 and launch **OpenQuestCapture**.
2. Press the **Y button** on the left controller to open the **Recordings Menu**.
3. In the list of recorded sessions, you will see three buttons per recording:
   - **Upload**: Compresses the recording session and streams it directly to the server machine over TCP.
   - **Export**: Compresses and moves the recording to the Quest's `/sdcard/Download/` folder.
   - **Delete**: Deletes the recording.
4. While uploading, the status bar will display real-time progress:
   ```
   Upload: 45%
   ```
5. When finished, a green status message confirms completion:
   ```
   Upload: Saved 20261025_160534.zip (45.2 MB) (extracted to 20261025_160534/)
   ```

### Automatic Upload on Recording Stop
If you set `"autoUploadOnFinish": true` in `server_config.json`, every time you stop recording (by pressing the Menu button on the left controller), the app will automatically compress and upload the capture session to your server machine in the background!

### Live Pre-Recording Passthrough Preview (Slow Stream)
When **Preview: ON** (enabled by default in the Recordings Menu header and via `"enablePreviewStream": true` / `"previewFps": 1.5` in `server_config.json`), the headset streams a downsampled left-camera passthrough frame over TCP before recording starts and automatically pauses as soon as recording begins.
Open `http://localhost:9002` (or `http://<server-ip>:9002`) in any browser to view the live MJPEG preview.

---

## 4. Network Protocol Details (OQCP)

The app communicates with the server over raw TCP using the **OpenQuestCapture Protocol (OQCP)**:
- **Magic Header**: `OQCP` (4 bytes ASCII: `0x4F 0x51 0x43 0x50`)
- **Version**: `0x01` (1 byte)
- **Commands**:
  - `0x02` (PING): Health check probe. Server replies with `0x00`.
  - `0x03` (PREVIEW_FRAME):
    - `Format`: 1 byte (`0x01` = JPEG, `0x02` = RGB24)
    - `Width`: 2-byte unsigned short (big-endian)
    - `Height`: 2-byte unsigned short (big-endian)
    - `PayloadLength`: 4-byte unsigned int (big-endian)
    - `Payload`: Image bytes
    - Server replies with `0x00` (OK) or `0x01` (Error).
  - `0x01` (UPLOAD):
    - `FilenameLength`: 2-byte unsigned short (big-endian)
    - `Filename`: UTF-8 encoded string
    - `FileSize`: 8-byte signed integer (big-endian)
    - `Payload`: Streamed file bytes (in 64 KB chunks)
  - **Server Acknowledgment**:
    - `Status`: `0x00` (OK) or `0x01` (Error)
    - `MessageLength`: 2-byte unsigned short (big-endian)
    - `Message`: UTF-8 status message


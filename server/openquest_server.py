#!/usr/bin/env python3
"""
OpenQuestCapture Server
-----------------------
TCP Server to receive recorded session zip files from Meta Quest 3 running OpenQuestCapture.

Protocol (OQCP - OpenQuestCapture Protocol):
  [Client -> Server]
    Magic:      4 bytes ASCII 'OQCP' (0x4F 0x51 0x43 0x50)
    Version:    1 byte (0x01)
    Command:    1 byte (0x01 = Upload, 0x02 = Ping)
    
    If Command == 0x02 (Ping):
      [Server -> Client] 1 byte 0x00 (PONG)

    If Command == 0x03 (Preview Frame):
      Format:     1 byte (0x01 = JPEG, 0x02 = RGB24)
      Width:      2 bytes unsigned short (big-endian)
      Height:     2 bytes unsigned short (big-endian)
      PayloadLen: 4 bytes unsigned int (big-endian)
      Data:       PayloadLen bytes

      [Server -> Client] 1 byte 0x00 (OK) or 0x01 (Error)

    If Command == 0x01 (Upload):
      NameLen:  2 bytes unsigned short (big-endian)
      FileName: UTF-8 string (NameLen bytes)
      FileSize: 8 bytes unsigned/signed int64 (big-endian)
      Data:     FileSize bytes
      
      [Server -> Client]
        Status:     1 byte (0x00 = OK, 0x01 = Error)
        MsgLen:     2 bytes unsigned short (big-endian)
        Message:    UTF-8 string (MsgLen bytes)
"""

import argparse
import io
import json
import os
import socket
import struct
import sys
import threading
import time
import zipfile
import zlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Optional

try:
    from PIL import Image
except ImportError:
    Image = None

MAGIC = b"OQCP"
VERSION = 1
CMD_UPLOAD = 1
CMD_PING = 2
CMD_PREVIEW_FRAME = 3

PREVIEW_FMT_JPEG = 1
PREVIEW_FMT_RGB24 = 2
MAX_PREVIEW_PAYLOAD_BYTES = 20 * 1024 * 1024

STATUS_OK = 0
STATUS_ERROR = 1


def get_local_ips():
    """Returns a list of local IP addresses on the machine."""
    ips = []
    try:
        # Connect to an external address (doesn't send data) to determine outbound IP
        s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        s.connect(("8.8.8.8", 80))
        ips.append(s.getsockname()[0])
        s.close()
    except Exception:
        pass

    try:
        for info in socket.getaddrinfo(socket.gethostname(), None):
            ip = info[4][0]
            if ip not in ips and not ip.startswith("127."):
                ips.append(ip)
    except Exception:
        pass

    return ips if ips else ["127.0.0.1"]


def read_exact(sock, n):
    """Reads exactly n bytes from the socket."""
    buf = bytearray()
    while len(buf) < n:
        chunk = sock.recv(n - len(buf))
        if not chunk:
            raise ConnectionError(f"Connection closed before reading {n} bytes (read {len(buf)})")
        buf.extend(chunk)
    return bytes(buf)


def send_response(sock, status: int, message: str):
    """Sends a formatted status response back to the client."""
    msg_bytes = message.encode("utf-8")
    resp = struct.pack(f">BH{len(msg_bytes)}s", status, len(msg_bytes), msg_bytes)
    sock.sendall(resp)


def stream_recover_zip(zip_path: Path, extract_folder: Path) -> int:
    """Fallback stream extractor for zip files missing the central directory footer."""
    data = zip_path.read_bytes()
    offset = 0
    extracted = 0
    while offset + 30 <= len(data):
        if data[offset : offset + 4] != b"PK\x03\x04":
            break
        ver, flags, method, mtime, mdate, crc, csize, usize, namelen, extralen = struct.unpack(
            "<HHHHHIIIHH", data[offset + 4 : offset + 30]
        )
        name = data[offset + 30 : offset + 30 + namelen].decode("utf-8", errors="replace")
        data_start = offset + 30 + namelen + extralen
        if method == 0:
            raw = data[data_start : data_start + csize]
            next_offset = data_start + csize
        elif method == 8:
            dobj = zlib.decompressobj(-15)
            try:
                slice_buf = memoryview(data)[data_start : data_start + 16 * 1024 * 1024]
                raw = dobj.decompress(slice_buf)
                if not dobj.eof:
                    break
                consumed = len(slice_buf) - len(dobj.unused_data)
                next_offset = data_start + consumed
            except Exception:
                break
        else:
            break

        if flags & 0x08:
            next_offset += 16 if data[next_offset : next_offset + 4] == b"PK\x07\x08" else 12

        target = extract_folder / name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(raw)
        extracted += 1
        offset = next_offset
    return extracted


class PreviewState:
    """Thread-safe holder for the latest passthrough preview JPEG frame."""

    def __init__(self):
        self.cond = threading.Condition()
        self.latest_jpeg: Optional[bytes] = None
        self.width: int = 0
        self.height: int = 0
        self.frame_count: int = 0
        self.last_update: float = 0.0

    def update(self, jpeg_bytes: bytes, width: int, height: int) -> int:
        with self.cond:
            self.latest_jpeg = jpeg_bytes
            self.width = width
            self.height = height
            self.frame_count += 1
            self.last_update = time.time()
            self.cond.notify_all()
            return self.frame_count

    def snapshot(self):
        with self.cond:
            return self.latest_jpeg, self.frame_count, self.width, self.height, self.last_update

    def wait_next(self, last_seen_seq: int, timeout: float = 1.0):
        with self.cond:
            if self.frame_count == last_seen_seq:
                self.cond.wait(timeout=timeout)
            return self.latest_jpeg, self.frame_count


PREVIEW_HTML = """<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <title>OpenQuestCapture — Live Passthrough Preview</title>
  <style>
    body { margin: 0; background: #111318; color: #e6edf3; font-family: system-ui, sans-serif; display: flex; flex-direction: column; align-items: center; min-height: 100vh; }
    header { width: 100%; max-width: 960px; padding: 16px 20px; display: flex; justify-content: space-between; align-items: center; box-sizing: border-box; }
    h1 { font-size: 18px; margin: 0; font-weight: 600; }
    .badge { padding: 4px 10px; border-radius: 999px; font-size: 13px; background: #2d333b; color: #9da7b3; }
    .badge.live { background: #1f4d2e; color: #7ee787; }
    .stage { background: #000; border: 1px solid #30363d; border-radius: 8px; overflow: hidden; max-width: 90vw; max-height: 80vh; display: flex; align-items: center; justify-content: center; }
    img { display: block; max-width: 90vw; max-height: 80vh; object-fit: contain; }
    .meta { margin-top: 10px; font-size: 13px; color: #8b949e; }
  </style>
</head>
<body>
  <header>
    <h1>OpenQuestCapture Passthrough Preview</h1>
    <span id="status" class="badge">Waiting for Quest...</span>
  </header>
  <div class="stage">
    <img id="stream" src="/stream.mjpg" alt="Passthrough stream" />
  </div>
  <div id="meta" class="meta">No frames received yet (paused automatically while recording).</div>
  <script>
    async function pollStatus() {
      try {
        const res = await fetch('/status.json', { cache: 'no-store' });
        const s = await res.json();
        const badge = document.getElementById('status');
        const meta = document.getElementById('meta');
        if (s.active) {
          badge.textContent = 'LIVE';
          badge.className = 'badge live';
        } else if (s.frame_count > 0) {
          badge.textContent = 'PAUSED / IDLE';
          badge.className = 'badge';
        } else {
          badge.textContent = 'Waiting for Quest...';
          badge.className = 'badge';
        }
        if (s.frame_count > 0) {
          meta.textContent = `Resolution: ${s.width}x${s.height} | Frames: ${s.frame_count} | Last frame: ${s.age_sec.toFixed(1)}s ago`;
        }
      } catch (_) {}
    }
    setInterval(pollStatus, 1000);
    pollStatus();
  </script>
</body>
</html>
"""


def make_preview_handler(preview_state: PreviewState):
    class PreviewHTTPHandler(BaseHTTPRequestHandler):
        def log_message(self, format, *args):
            return

        def do_GET(self):
            path = self.path.split("?", 1)[0]
            if path == "/" or path == "/index.html":
                body = PREVIEW_HTML.encode("utf-8")
                self.send_response(200)
                self.send_header("Content-Type", "text/html; charset=utf-8")
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)
                return

            if path == "/status.json":
                _, count, w, h, last_ts = preview_state.snapshot()
                age = (time.time() - last_ts) if last_ts > 0 else None
                payload = json.dumps(
                    {
                        "active": age is not None and age < 4.0,
                        "frame_count": count,
                        "width": w,
                        "height": h,
                        "age_sec": round(age, 2) if age is not None else None,
                    }
                ).encode("utf-8")
                self.send_response(200)
                self.send_header("Content-Type", "application/json")
                self.send_header("Cache-Control", "no-store")
                self.send_header("Content-Length", str(len(payload)))
                self.end_headers()
                self.wfile.write(payload)
                return

            if path == "/latest.jpg":
                jpeg, _, _, _, _ = preview_state.snapshot()
                if jpeg is None:
                    self.send_response(204)
                    self.end_headers()
                    return
                self.send_response(200)
                self.send_header("Content-Type", "image/jpeg")
                self.send_header("Cache-Control", "no-store")
                self.send_header("Content-Length", str(len(jpeg)))
                self.end_headers()
                self.wfile.write(jpeg)
                return

            if path == "/stream.mjpg":
                self.send_response(200)
                self.send_header("Content-Type", "multipart/x-mixed-replace; boundary=frame")
                self.send_header("Cache-Control", "no-store, no-cache, must-revalidate")
                self.end_headers()
                last_seq = -1
                try:
                    while True:
                        jpeg, seq = preview_state.wait_next(last_seq, timeout=1.0)
                        if jpeg is None or seq == last_seq:
                            continue
                        last_seq = seq
                        part_header = (
                            b"--frame\r\n"
                            b"Content-Type: image/jpeg\r\n"
                            + f"Content-Length: {len(jpeg)}\r\n\r\n".encode("ascii")
                        )
                        self.wfile.write(part_header)
                        self.wfile.write(jpeg)
                        self.wfile.write(b"\r\n")
                        self.wfile.flush()
                except (BrokenPipeError, ConnectionResetError, OSError):
                    return

            self.send_response(404)
            self.end_headers()

    return PreviewHTTPHandler


def encode_preview_jpeg(fmt: int, width: int, height: int, payload: bytes) -> bytes:
    """Normalizes incoming preview frame payload into JPEG bytes."""
    if fmt == PREVIEW_FMT_JPEG:
        return payload

    if fmt == PREVIEW_FMT_RGB24:
        expected = width * height * 3
        if len(payload) != expected:
            raise ValueError(f"RGB24 payload size mismatch: expected {expected}, got {len(payload)}")
        if Image is None:
            raise RuntimeError("Pillow (PIL) is required to encode RGB24 preview frames")
        img = Image.frombytes("RGB", (width, height), payload)
        buf = io.BytesIO()
        img.save(buf, format="JPEG", quality=75)
        return buf.getvalue()

    raise ValueError(f"Unsupported preview format: {fmt}")


def handle_client(client_sock, client_addr, output_dir: Path, auto_extract: bool, preview_state: PreviewState):
    """Handles an incoming client TCP connection."""
    client_ip, client_port = client_addr
    cmd = None

    try:
        client_sock.settimeout(60.0)

        # 1. Read Magic (4 bytes)
        magic = read_exact(client_sock, 4)
        if magic != MAGIC:
            print(f"\n[\033[94mINFO\033[0m] Connected: {client_ip}:{client_port}")
            print(f"[\033[91mERROR\033[0m] Invalid magic header: {magic!r}")
            send_response(client_sock, STATUS_ERROR, "Invalid protocol magic header")
            return

        # 2. Read Version (1 byte)
        ver = read_exact(client_sock, 1)[0]
        if ver != VERSION:
            print(f"\n[\033[94mINFO\033[0m] Connected: {client_ip}:{client_port}")
            print(f"[\033[91mERROR\033[0m] Unsupported protocol version: {ver}")
            send_response(client_sock, STATUS_ERROR, f"Unsupported version: {ver}")
            return

        # 3. Read Command (1 byte)
        cmd = read_exact(client_sock, 1)[0]

        # Handle PREVIEW_FRAME (quiet path to avoid log spam at 1-2 FPS)
        if cmd == CMD_PREVIEW_FRAME:
            fmt, width, height, payload_size = struct.unpack(">BHHI", read_exact(client_sock, 9))
            if width <= 0 or height <= 0 or payload_size <= 0 or payload_size > MAX_PREVIEW_PAYLOAD_BYTES:
                client_sock.sendall(bytes([STATUS_ERROR]))
                return
            payload = read_exact(client_sock, payload_size)
            jpeg_bytes = encode_preview_jpeg(fmt, width, height, payload)
            seq = preview_state.update(jpeg_bytes, width, height)
            client_sock.sendall(bytes([STATUS_OK]))
            if seq == 1 or seq % 30 == 0:
                print(f"[\033[96mPREVIEW\033[0m] Frame #{seq} ({width}x{height}, {len(jpeg_bytes) / 1024:.1f} KB JPEG) from {client_ip}")
            return

        print(f"\n[\033[94mINFO\033[0m] Connected: {client_ip}:{client_port}")

        # Handle PING
        if cmd == CMD_PING:
            print(f"[\033[92mPING\033[0m] Health check from {client_ip}. Sending PONG.")
            client_sock.sendall(bytes([STATUS_OK]))
            return

        # Handle UPLOAD
        if cmd == CMD_UPLOAD:
            # 4. Read filename length (2 bytes, big-endian)
            name_len = struct.unpack(">H", read_exact(client_sock, 2))[0]
            # 5. Read filename
            file_name = read_exact(client_sock, name_len).decode("utf-8", errors="replace")
            # Sanitize filename (prevent path traversal)
            safe_name = os.path.basename(file_name)
            if not safe_name:
                safe_name = f"capture_{int(time.time())}.zip"

            # 6. Read filesize (8 bytes, big-endian)
            file_size = struct.unpack(">q", read_exact(client_sock, 8))[0]
            print(f"[\033[93mRECEIVING\033[0m] File: \033[1m{safe_name}\033[0m ({file_size / (1024*1024):.2f} MB)")

            output_dir.mkdir(parents=True, exist_ok=True)
            target_path = output_dir / safe_name

            # 7. Stream payload directly into destination file
            bytes_received = 0
            start_time = time.time()
            last_report_time = start_time

            with open(target_path, "wb") as f:
                while bytes_received < file_size:
                    chunk_to_read = min(65536, file_size - bytes_received)
                    chunk = client_sock.recv(chunk_to_read)
                    if not chunk:
                        raise ConnectionError("Connection lost while receiving file stream.")
                    f.write(chunk)
                    bytes_received += len(chunk)

                    # Progress report every 0.5 seconds
                    now = time.time()
                    if now - last_report_time >= 0.5 or bytes_received == file_size:
                        pct = (bytes_received / file_size) * 100.0
                        elapsed = max(0.001, now - start_time)
                        speed_mb = (bytes_received / (1024 * 1024)) / elapsed
                        sys.stdout.write(f"\r  Progress: {pct:5.1f}% [{bytes_received / (1024*1024):.1f}/{file_size / (1024*1024):.1f} MB] @ {speed_mb:.2f} MB/s")
                        sys.stdout.flush()
                        last_report_time = now

            print() # newline
            duration = max(0.001, time.time() - start_time)
            avg_speed = (bytes_received / (1024 * 1024)) / duration
            print(f"[\033[92mSAVED\033[0m] {target_path} ({bytes_received / (1024*1024):.2f} MB in {duration:.1f}s, avg {avg_speed:.2f} MB/s)")

            # Send success acknowledgment back to Quest client immediately so it doesn't time out during extraction
            success_message = f"Saved {safe_name} ({file_size / (1024*1024):.1f} MB)"
            send_response(client_sock, STATUS_OK, success_message)
            print(f"[\033[92mDONE\033[0m] Upload confirmed to client.")

            # Optional auto-extract
            if auto_extract and safe_name.lower().endswith(".zip"):
                extract_folder = output_dir / target_path.stem
                print(f"[\033[94mEXTRACTING\033[0m] Extracting to {extract_folder} ...")
                try:
                    extract_folder.mkdir(parents=True, exist_ok=True)
                    with zipfile.ZipFile(target_path, "r") as zf:
                        zf.extractall(extract_folder)
                    print(f"[\033[92mEXTRACTED\033[0m] Successfully unzipped {len(zf.namelist())} files.")
                except Exception as ex:
                    print(f"[\033[93mRECOVERY\033[0m] Standard unzip failed ({ex}), running stream recovery...")
                    recovered = stream_recover_zip(target_path, extract_folder)
                    print(f"[\033[92mEXTRACTED\033[0m] Recovered {recovered} files into {extract_folder}.")

        else:
            print(f"[\033[91mERROR\033[0m] Unknown command: {cmd}")
            send_response(client_sock, STATUS_ERROR, f"Unknown command code: {cmd}")

    except Exception as e:
        if cmd == CMD_PREVIEW_FRAME:
            print(f"[\033[91mPREVIEW ERROR\033[0m] {e}")
            try:
                client_sock.sendall(bytes([STATUS_ERROR]))
            except Exception:
                pass
        else:
            print(f"\n[\033[91mERROR\033[0m] Client exception: {e}")
            try:
                send_response(client_sock, STATUS_ERROR, str(e))
            except Exception:
                pass
    finally:
        try:
            client_sock.close()
        except Exception:
            pass
        if cmd != CMD_PREVIEW_FRAME:
            print(f"[\033[94mINFO\033[0m] Disconnected: {client_ip}:{client_port}\n")


def run_server(host: str, port: int, output_dir: Path, auto_extract: bool, preview_port: int = 9002):
    """Runs the TCP server and optional HTTP MJPEG preview viewer."""
    preview_state = PreviewState()
    http_server = None
    if preview_port > 0:
        try:
            http_server = ThreadingHTTPServer((host, preview_port), make_preview_handler(preview_state))
            http_thread = threading.Thread(target=http_server.serve_forever, daemon=True)
            http_thread.start()
        except Exception as ex:
            print(f"[\033[93mWARN\033[0m] Failed to start preview HTTP viewer on {host}:{preview_port}: {ex}")
            http_server = None

    server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)

    try:
        server.bind((host, port))
        server.listen(5)
    except Exception as ex:
        print(f"[\033[91mFATAL\033[0m] Failed to bind server on {host}:{port}: {ex}")
        if http_server is not None:
            http_server.shutdown()
            http_server.server_close()
        sys.exit(1)

    ips = get_local_ips()
    print("=" * 65)
    print("       \033[1mOpenQuestCapture TCP Receiver Server\033[0m")
    print("=" * 65)
    print(f" Listening on:       \033[92m{host}:{port}\033[0m")
    print(f" Output folder:      \033[93m{output_dir.resolve()}\033[0m")
    print(f" Auto-extract ZIP:   \033[94m{auto_extract}\033[0m")
    if http_server is not None:
        print(f" Live preview URL:   \033[96mhttp://localhost:{preview_port}\033[0m")
    else:
        print(" Live preview URL:   disabled")
    print("-" * 65)
    print(" \033[1mServer Machine IP(s) to use in Quest 3 config:\033[0m")
    for ip in ips:
        print(f"   -> \033[92m{ip}\033[0m (Port: \033[92m{port}\033[0m)")
    print("=" * 65)
    print("Waiting for connections from Meta Quest 3 (Press Ctrl+C to stop)...")

    try:
        while True:
            client_sock, client_addr = server.accept()
            t = threading.Thread(
                target=handle_client,
                args=(client_sock, client_addr, output_dir, auto_extract, preview_state),
                daemon=True,
            )
            t.start()
    except KeyboardInterrupt:
        print("\nServer shutting down.")
    finally:
        server.close()
        if http_server is not None:
            http_server.shutdown()
            http_server.server_close()


def main():
    parser = argparse.ArgumentParser(description="OpenQuestCapture TCP Session Transfer Server")
    parser.add_argument("--host", default="0.0.0.0", help="Host IP to bind (default: 0.0.0.0)")
    parser.add_argument("--port", type=int, default=9001, help="TCP port to listen on (default: 9001)")
    parser.add_argument(
        "--preview-port",
        type=int,
        default=9002,
        help="HTTP port for live passthrough preview viewer (0 to disable, default: 9002)",
    )
    parser.add_argument(
        "--output",
        "-o",
        type=Path,
        default=Path("received_recordings"),
        help="Directory to save received recordings (default: ./received_recordings)",
    )
    parser.add_argument(
        "--extract",
        "-x",
        action="store_true",
        default=True,
        help="Automatically extract received .zip files into folders (default: True)",
    )
    parser.add_argument(
        "--no-extract",
        dest="extract",
        action="store_false",
        help="Do not automatically extract received .zip files",
    )

    args = parser.parse_args()
    run_server(args.host, args.port, args.output, args.extract, args.preview_port)


if __name__ == "__main__":
    main()


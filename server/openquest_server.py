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
import os
import socket
import struct
import sys
import threading
import time
import zipfile
import zlib
from pathlib import Path

MAGIC = b"OQCP"
VERSION = 1
CMD_UPLOAD = 1
CMD_PING = 2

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


def handle_client(client_sock, client_addr, output_dir: Path, auto_extract: bool):
    """Handles an incoming client TCP connection."""
    client_ip, client_port = client_addr
    print(f"\n[\033[94mINFO\033[0m] Connected: {client_ip}:{client_port}")

    try:
        client_sock.settimeout(60.0)

        # 1. Read Magic (4 bytes)
        magic = read_exact(client_sock, 4)
        if magic != MAGIC:
            print(f"[\033[91mERROR\033[0m] Invalid magic header: {magic!r}")
            send_response(client_sock, STATUS_ERROR, "Invalid protocol magic header")
            return

        # 2. Read Version (1 byte)
        ver = read_exact(client_sock, 1)[0]
        if ver != VERSION:
            print(f"[\033[91mERROR\033[0m] Unsupported protocol version: {ver}")
            send_response(client_sock, STATUS_ERROR, f"Unsupported version: {ver}")
            return

        # 3. Read Command (1 byte)
        cmd = read_exact(client_sock, 1)[0]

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
        print(f"[\033[94mINFO\033[0m] Disconnected: {client_ip}:{client_port}\n")


def run_server(host: str, port: int, output_dir: Path, auto_extract: bool):
    """Runs the TCP server."""
    server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)

    try:
        server.bind((host, port))
        server.listen(5)
    except Exception as ex:
        print(f"[\033[91mFATAL\033[0m] Failed to bind server on {host}:{port}: {ex}")
        sys.exit(1)

    ips = get_local_ips()
    print("=" * 65)
    print("       \033[1mOpenQuestCapture TCP Receiver Server\033[0m")
    print("=" * 65)
    print(f" Listening on:       \033[92m{host}:{port}\033[0m")
    print(f" Output folder:      \033[93m{output_dir.resolve()}\033[0m")
    print(f" Auto-extract ZIP:   \033[94m{auto_extract}\033[0m")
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
                args=(client_sock, client_addr, output_dir, auto_extract),
                daemon=True,
            )
            t.start()
    except KeyboardInterrupt:
        print("\nServer shutting down.")
    finally:
        server.close()


def main():
    parser = argparse.ArgumentParser(description="OpenQuestCapture TCP Session Transfer Server")
    parser.add_argument("--host", default="0.0.0.0", help="Host IP to bind (default: 0.0.0.0)")
    parser.add_argument("--port", type=int, default=9001, help="TCP port to listen on (default: 9001)")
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
    run_server(args.host, args.port, args.output, args.extract)


if __name__ == "__main__":
    main()


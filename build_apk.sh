#!/usr/bin/env bash
set -e

PROJECT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export XDG_CACHE_HOME="${XDG_CACHE_HOME:-$HOME/.cache}"
# Prevent Unity.ILPP.Runner from crashing when Linux fs.inotify.max_user_instances (128) is reached
export DOTNET_USE_POLLING_FILE_WATCHER=1
export DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE=false
UNITY_BIN="${UNITY_BIN:-/home/elchris/Unity/Hub/Editor/6000.0.65f1/Editor/Unity}"
OUTPUT_APK="${1:-$PROJECT_DIR/Build/OpenQuestCapture.apk}"
LOG_FILE="$PROJECT_DIR/unity_build.log"

if [ ! -f "$UNITY_BIN" ]; then
    echo "Error: Unity binary not found at $UNITY_BIN"
    echo "Please set UNITY_BIN to your Unity executable path."
    exit 1
fi

echo "=== Building OpenQuestCapture Android APK ==="
echo "Unity:      $UNITY_BIN"
echo "Project:    $PROJECT_DIR"
echo "Output APK: $OUTPUT_APK"
echo "Log file:   $LOG_FILE"
echo "============================================="

mkdir -p "$(dirname "$OUTPUT_APK")"

"$UNITY_BIN" \
  -batchmode \
  -quit \
  -nographics \
  -projectPath "$PROJECT_DIR" \
  -buildTarget Android \
  -executeMethod BuildScript.BuildAndroid \
  -customBuildPath "$OUTPUT_APK" \
  -logFile "$LOG_FILE"

EXIT_CODE=$?

if [ $EXIT_CODE -eq 0 ] && [ -f "$OUTPUT_APK" ]; then
    echo ""
    echo "=== BUILD SUCCESSFUL ==="
    echo "APK created at: $OUTPUT_APK"
    echo "To install on your Quest 3, run:"
    echo "  adb install -r \"$OUTPUT_APK\""
else
    echo ""
    echo "=== BUILD FAILED (exit code: $EXIT_CODE) ==="
    echo "Check log file for errors: $LOG_FILE"
    echo "Last 30 lines of log:"
    tail -n 30 "$LOG_FILE" 2>/dev/null || true
    exit 1
fi


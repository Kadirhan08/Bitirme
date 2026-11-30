#!/usr/bin/env bash
# Streams a USB webcam from a Raspberry Pi to the VR app (Unity or the SDL desktop app).
#
#   ./pi-camera-stream.sh                  # first USB camera, MJPEG 1280x720@30 on TCP port 5000
#   SIZE=640x480 PORT=5001 ./pi-camera-stream.sh
#   MODE=h264 ./pi-camera-stream.sh        # re-encode to H.264 on the CPU (less bandwidth, more CPU)
#
# The app connects to it (vr_command.json → cameras → "url": "tcp://<pi-name>.local:5000").
# MJPEG mode passes the camera's own JPEG frames through untouched (-c:v copy), so the Pi does almost no
# work; it matters because the Pi 5 has no hardware video encoder. ffmpeg's TCP listener serves one viewer
# and exits when that viewer disconnects, so the loop starts it again.
set -u

DEVICE="${DEVICE:-}"
SIZE="${SIZE:-1280x720}"
FPS="${FPS:-30}"
PORT="${PORT:-5000}"
MODE="${MODE:-mjpeg}"

command -v ffmpeg >/dev/null || { echo "ffmpeg is missing: sudo apt install ffmpeg" >&2; exit 1; }

# Wait for the camera instead of failing, so a camera plugged in after boot is picked up.
find_camera() {
  if [ -n "$DEVICE" ]; then [ -e "$DEVICE" ] && echo "$DEVICE"; return; fi
  ls /dev/v4l/by-id/*-video-index0 2>/dev/null | head -n 1
}

case "$MODE" in
  mjpeg) ENCODE=(-c:v copy -f mjpeg) ;;
  h264)  ENCODE=(-c:v libx264 -preset ultrafast -tune zerolatency -g "$FPS" -pix_fmt yuv420p -b:v 3M -f h264) ;;
  *) echo "MODE must be mjpeg or h264" >&2; exit 1 ;;
esac

# [::] listens on IPv6 and IPv4 (Linux dual-stack), so <name>.local works whichever address it resolves to.
# With IPv6 turned off, listen on IPv4 only.
if [ -e /proc/net/if_inet6 ]; then HOST="[::]"; else HOST="0.0.0.0"; fi
URL="tcp://${HOST}:${PORT}?listen=1"
trap 'exit 0' INT TERM
LAST=""
while true; do
  CAMERA="$(find_camera)"     # looked up again each time, so an unplugged or swapped camera is picked up
  if [ -z "$CAMERA" ]; then
    [ "$LAST" != "none" ] && echo "waiting for a USB camera (set DEVICE=/dev/v4l/by-id/... to pick one)" >&2
    LAST="none"; sleep 2; continue
  fi
  [ "$LAST" != "$CAMERA" ] && echo "streaming $CAMERA ($SIZE@$FPS, $MODE) on port $PORT; Ctrl+C to stop"
  LAST="$CAMERA"
  ffmpeg -hide_banner -loglevel warning -nostdin \
    -f v4l2 -input_format mjpeg -video_size "$SIZE" -framerate "$FPS" -i "$CAMERA" \
    "${ENCODE[@]}" "$URL"
  sleep 1
done

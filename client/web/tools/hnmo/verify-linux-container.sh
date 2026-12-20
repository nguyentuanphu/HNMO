#!/usr/bin/env bash
# Runs the packaged HNMO Linux release inside clean Linux containers to verify startup readiness
# (HTTP 200 on web & admin, bundled PostgreSQL PG_VERSION=16) without polluting the host.
#
# Examples:
#   verify-linux-container.sh --archive dist/HNMO-linux-x64.tar.gz --image ubuntu:22.04 --mode tarball --arch amd64
#   verify-linux-container.sh --archive dist/HNMO-linux.deb --image debian:12 --mode deb --arch arm64
#   verify-linux-container.sh --dry-run --image ubuntu:26.04 --mode deb --arch amd64 --archive HNMO-linux.deb
set -euo pipefail

IMAGE=""
MODE=""
ARCH=""
ARCHIVE=""
DRY_RUN=0
TIMEOUT_S=240

usage() {
  cat <<'EOF'
Usage: verify-linux-container.sh --archive <path> --image <distro:tag> --mode <tarball|portable|deb> [--arch <amd64|arm64>] [--timeout <sec>] [--dry-run]
EOF
}

while [ "$#" -gt 0 ]; do
  case "$1" in
    --image) IMAGE="${2:-}"; shift 2 ;;
    --mode) MODE="${2:-}"; shift 2 ;;
    --arch) ARCH="${2:-}"; shift 2 ;;
    --archive) ARCHIVE="${2:-}"; shift 2 ;;
    --timeout) TIMEOUT_S="${2:-}"; shift 2 ;;
    --dry-run) DRY_RUN=1; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown argument: $1" >&2; usage >&2; exit 2 ;;
  esac
done

if [ -z "$IMAGE" ] || [ -z "$MODE" ] || [ -z "$ARCHIVE" ]; then
  echo "ERROR: --image, --mode, and --archive are required" >&2
  usage >&2
  exit 2
fi

case "$MODE" in
  tarball|portable|deb) ;;
  *) echo "ERROR: unsupported --mode '$MODE' (expected tarball, portable, or deb)" >&2; exit 2 ;;
esac

if [ -z "$ARCH" ]; then
  case "$IMAGE" in
    *-arm64|*:arm64|*/arm64*) ARCH="arm64" ;;
    *) ARCH="amd64" ;;
  esac
fi

case "$ARCH" in
  amd64|x64) ARCH="amd64"; PLATFORM="linux/amd64" ;;
  arm64|aarch64) ARCH="arm64"; PLATFORM="linux/arm64" ;;
  *) echo "ERROR: unsupported --arch '$ARCH' (expected amd64 or arm64)" >&2; exit 2 ;;
esac

case "$TIMEOUT_S" in
  ''|*[!0-9]*) echo "ERROR: invalid --timeout '$TIMEOUT_S'" >&2; exit 2 ;;
esac

SUPPORTED_IMAGES=("ubuntu:26.04" "ubuntu:22.04" "ubuntu:24.04" "debian:12" "oraclelinux:9")
base_image="${IMAGE%-arm64}"
image_known=0
for known in "${SUPPORTED_IMAGES[@]}"; do
  if [ "$base_image" = "$known" ] || [ "$IMAGE" = "$known" ]; then
    image_known=1
    break
  fi
done
if [ "$image_known" -eq 0 ]; then
  echo "ERROR: unsupported matrix image '$IMAGE' (supported bases: ${SUPPORTED_IMAGES[*]})" >&2
  exit 2
fi

if [ "$DRY_RUN" -eq 0 ] && [ ! -f "$ARCHIVE" ]; then
  echo "ERROR: archive not found: $ARCHIVE" >&2
  exit 1
fi

ARCHIVE_ABS="$(cd "$(dirname "$ARCHIVE")" 2>/dev/null && pwd)/$(basename "$ARCHIVE")"
if [ "$DRY_RUN" -eq 1 ] && [ ! -e "$ARCHIVE" ]; then
  ARCHIVE_ABS="$ARCHIVE"
fi

CONTAINER_SCRIPT="$(cat <<'IN_CONTAINER'
set -euo pipefail
export DEBIAN_FRONTEND=noninteractive
if command -v apt-get >/dev/null 2>&1; then
  apt-get update -qq
  apt-get install -y -qq --no-install-recommends bash ca-certificates curl unzip tar dpkg libicu-dev libssl3 zlib1g procps >/dev/null 2>&1 \
    || apt-get install -y -qq --no-install-recommends bash ca-certificates curl unzip tar dpkg libicu-dev libssl3t64 zlib1g procps >/dev/null
elif command -v dnf >/dev/null 2>&1; then
  dnf install -y -q bash ca-certificates curl unzip tar libicu openssl-libs zlib procps-ng >/dev/null
fi

if ! id -u hnmo >/dev/null 2>&1; then
  useradd -m -s /bin/bash hnmo 2>/dev/null || adduser -D hnmo 2>/dev/null || true
fi

WORK=/tmp/hnmo-container-verify
mkdir -p "$WORK"
if [ "$VERIFY_MODE" = "deb" ]; then
  dpkg-deb -x /verify/archive "$WORK/debroot"
  cp -a "$WORK/debroot/usr/lib/hnmo/." "$WORK/"
  if [ -f "$WORK/HNMO.zip" ]; then
    unzip -q "$WORK/HNMO.zip" -d "$WORK/pkg"
    APP_DIR="$WORK/pkg/HNMO"
    [ -d "$APP_DIR" ] || APP_DIR="$WORK/pkg"
  else
    APP_DIR="$WORK/pkg"
  fi
elif [ "$VERIFY_MODE" = "portable" ]; then
  unzip -q /verify/archive -d "$WORK/pkg"
  APP_DIR="$WORK/pkg/HNMO"
  [ -d "$APP_DIR" ] || APP_DIR="$WORK/pkg"
else
  mkdir -p "$WORK/pkg"
  tar -xzf /verify/archive -C "$WORK/pkg"
  APP_DIR="$WORK/pkg/HNMO"
  [ -d "$APP_DIR" ] || APP_DIR="$WORK/pkg"
fi

chmod -R a+rX "$WORK"
chown -R hnmo:hnmo "$APP_DIR" 2>/dev/null || true
if [ ! -d "$APP_DIR/Data/packs" ] && [ ! -d "$APP_DIR/Data/Monsters" ]; then
  mkdir -p "$APP_DIR/Data/Monsters"
fi

run_as_hnmo() {
  if command -v runuser >/dev/null 2>&1 && id -u hnmo >/dev/null 2>&1; then
    runuser -u hnmo -- env HOME=/home/hnmo PATH="$PATH" bash -c "cd '$APP_DIR' && $1"
  else
    bash -c "cd '$APP_DIR' && $1"
  fi
}

trap 'run_as_hnmo "./stop-hnmo.sh || true"' EXIT
run_as_hnmo "HNMO_DEVELOPER_HUB=off HNMO_NO_BROWSER=1 ./start-hnmo.sh"

deadline=$((SECONDS + VERIFY_TIMEOUT))
until curl --max-time 3 -fsS http://127.0.0.1:8080/index.html -o /dev/null \
  && curl --max-time 3 -fsS http://127.0.0.1:8095/ -o /dev/null \
  && [ -f "$APP_DIR/save/database/PG_VERSION" ]; do
  if [ "$SECONDS" -ge "$deadline" ]; then
    echo "[smoke] FAIL readiness inside $VERIFY_IMAGE ($VERIFY_MODE/$VERIFY_ARCH)" >&2
    tail -n 60 "$APP_DIR/save/logs/"*.log 2>/dev/null >&2 || true
    exit 1
  fi
  sleep 2
done

pg_ver="$(tr -d '[:space:]' < "$APP_DIR/save/database/PG_VERSION")"
if [ "$pg_ver" != "16" ]; then
  echo "[smoke] FAIL unexpected PG_VERSION='$pg_ver'" >&2
  exit 1
fi
printf '[smoke] container-start-ok %s %s %s\n' "$VERIFY_IMAGE" "$VERIFY_MODE" "$VERIFY_ARCH"
IN_CONTAINER
)"

if [ "$DRY_RUN" -eq 1 ]; then
  printf '[dry-run] docker run --rm --platform %s -e VERIFY_IMAGE=%q -e VERIFY_MODE=%q -e VERIFY_ARCH=%q -e VERIFY_TIMEOUT=%q -v %q:/verify/archive:ro %q bash -c <container-verify>\n' \
    "$PLATFORM" "$IMAGE" "$MODE" "$ARCH" "$TIMEOUT_S" "$ARCHIVE_ABS" "$base_image"
  printf '[smoke] container-start-ok %s %s %s (dry-run)\n' "$IMAGE" "$MODE" "$ARCH"
  exit 0
fi

command -v docker >/dev/null 2>&1 || { echo "ERROR: docker is required (or pass --dry-run)" >&2; exit 1; }

exec docker run --rm \
  --platform "$PLATFORM" \
  -e "VERIFY_IMAGE=$IMAGE" \
  -e "VERIFY_MODE=$MODE" \
  -e "VERIFY_ARCH=$ARCH" \
  -e "VERIFY_TIMEOUT=$TIMEOUT_S" \
  -v "$ARCHIVE_ABS:/verify/archive:ro" \
  "$base_image" \
  bash -c "$CONTAINER_SCRIPT"

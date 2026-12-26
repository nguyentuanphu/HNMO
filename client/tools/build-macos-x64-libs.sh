#!/bin/bash
# Build static x86_64 dependencies for the macOS Intel client without Homebrew.
# Sources are downloaded from official release pages with pinned versions and SHA-256 checksums.
# No ccache is used. Every library's build output and elapsed time are printed to the log.
set -euo pipefail

# Pinned official releases and SHA-256 checksums.
JPEG_TURBO_VERSION="3.2.2"
JPEG_TURBO_FILE="libjpeg-turbo-${JPEG_TURBO_VERSION}.tar.gz"
JPEG_TURBO_URL="https://github.com/libjpeg-turbo/libjpeg-turbo/releases/download/${JPEG_TURBO_VERSION}/${JPEG_TURBO_FILE}"
JPEG_TURBO_SHA256="6d47c2b56790451c118a7a5d6a905c7a0f0ca51ba7adeaf5321f576d95ed385a"

BROTLI_VERSION="1.2.1"
BROTLI_FILE="brotli-v${BROTLI_VERSION}.tar.gz"
BROTLI_URL="https://github.com/google/brotli/archive/refs/tags/v${BROTLI_VERSION}.tar.gz"
BROTLI_SHA256="98d35d11a78dc453aebb7d10c3748f3f73ff78c8267c0dc697b8631f67bf7e8f"

GLSLANG_VERSION="16.7.0"
GLSLANG_FILE="glslang-${GLSLANG_VERSION}.tar.gz"
GLSLANG_URL="https://github.com/KhronosGroup/glslang/archive/refs/tags/${GLSLANG_VERSION}.tar.gz"
GLSLANG_SHA256="68b6beb0d4575fdac61b0530a46a427993543124f751fd08954048b4bf6ec04e"

SPIRV_CROSS_VERSION="1.4.370.0"
SPIRV_CROSS_FILE="spirv-cross-vulkan-sdk-${SPIRV_CROSS_VERSION}.tar.gz"
SPIRV_CROSS_URL="https://github.com/KhronosGroup/SPIRV-Cross/archive/refs/tags/vulkan-sdk-${SPIRV_CROSS_VERSION}.tar.gz"
SPIRV_CROSS_SHA256="b18cbcbc564ba21853e2d77956de949157cf70cf50928a7f97a5287e70494093"

CRYPTOPP_VERSION="8.9.0"
CRYPTOPP_FILE="cryptopp890.zip"
CRYPTOPP_URL="https://github.com/weidai11/cryptopp/releases/download/CRYPTOPP_8_9_0/${CRYPTOPP_FILE}"
CRYPTOPP_SHA256="4cc0ccc324625b80b695fcd3dee63a66f1a460d3e51b71640cdbfc4cd1a3779c"

OPENSSL_VERSION="3.5.10"
OPENSSL_FILE="openssl-${OPENSSL_VERSION}.tar.gz"
OPENSSL_URL="https://github.com/openssl/openssl/releases/download/openssl-${OPENSSL_VERSION}/${OPENSSL_FILE}"
OPENSSL_SHA256="809c73022dfbda5dc7c6c6908cb838d59cbbace61c02f4e6b5cbf0b3c456ca03"

usage() {
  cat <<'EOF'
Usage: build-macos-x64-libs.sh [options]

Options:
  --prefix <dir>             Output install prefix (required unless --fetch-only)
  --work-dir <dir>           Directory for downloads and build trees (default: temp dir)
  --fetch-only               Download and verify SHA-256 checksums only; do not build
  --jobs <n>                 Parallel build jobs (default: CPU count)
  --deployment-target <ver>  macOS deployment target (default: host major.0)
  --keep-work                Keep temporary work directory created when --work-dir is omitted
  -h, --help                 Show this help
EOF
}

PREFIX=""
WORK_DIR=""
FETCH_ONLY=0
JOBS=""
DEPLOY_TARGET="${MACOSX_DEPLOYMENT_TARGET:-}"
KEEP_WORK=0
CREATED_TEMP_WORK=0

while [ "$#" -gt 0 ]; do
  case "$1" in
    --prefix)
      [ "$#" -ge 2 ] || { echo "ERROR: --prefix requires a directory argument" >&2; exit 2; }
      PREFIX="$2"
      shift 2
      ;;
    --work-dir)
      [ "$#" -ge 2 ] || { echo "ERROR: --work-dir requires a directory argument" >&2; exit 2; }
      WORK_DIR="$2"
      shift 2
      ;;
    --fetch-only)
      FETCH_ONLY=1
      shift
      ;;
    --jobs)
      [ "$#" -ge 2 ] || { echo "ERROR: --jobs requires a positive integer" >&2; exit 2; }
      JOBS="$2"
      shift 2
      ;;
    --deployment-target)
      [ "$#" -ge 2 ] || { echo "ERROR: --deployment-target requires a version like 15.0" >&2; exit 2; }
      DEPLOY_TARGET="$2"
      shift 2
      ;;
    --keep-work)
      KEEP_WORK=1
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "ERROR: Unknown option: $1" >&2
      usage >&2
      exit 2
      ;;
  esac
done

if [ "$FETCH_ONLY" -eq 0 ] && [ -z "$PREFIX" ]; then
  echo "ERROR: --prefix is required unless --fetch-only is set" >&2
  usage >&2
  exit 2
fi

if [ -n "$WORK_DIR" ]; then
  mkdir -p "$WORK_DIR"
else
  WORK_DIR="$(mktemp -d "${TMPDIR:-/tmp}/hnmo-macos-x64-libs.XXXXXX")"
  CREATED_TEMP_WORK=1
fi

cleanup() {
  if [ "$CREATED_TEMP_WORK" -eq 1 ] && [ "$KEEP_WORK" -eq 0 ] && [ -d "$WORK_DIR" ]; then
    rm -rf "$WORK_DIR"
  fi
}
trap cleanup EXIT

DOWNLOADS_DIR="${WORK_DIR}/downloads"
SRC_DIR="${WORK_DIR}/src"
BUILD_DIR="${WORK_DIR}/build"
mkdir -p "$DOWNLOADS_DIR"

sha256_of() {
  local file="$1"
  if command -v shasum >/dev/null 2>&1; then
    shasum -a 256 "$file" | awk '{print $1}'
  elif command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$file" | awk '{print $1}'
  else
    echo "ERROR: Neither shasum nor sha256sum is available" >&2
    exit 1
  fi
}

verify_sha256() {
  local label="$1"
  local file="$2"
  local expected="$3"
  local actual
  actual="$(sha256_of "$file")"
  if [ "$actual" != "$expected" ]; then
    echo "ERROR: SHA-256 mismatch for ${label} (${file})" >&2
    echo "  expected: ${expected}" >&2
    echo "  actual:   ${actual}" >&2
    rm -f "$file"
    exit 1
  fi
  echo "OK SHA-256 verified for ${label}: ${actual}"
}

download_and_verify() {
  local label="$1"
  local filename="$2"
  local url="$3"
  local expected_sha256="$4"
  local dest="${DOWNLOADS_DIR}/${filename}"
  local start_sec="$SECONDS"

  echo "=== [fetch] ${label} ==="
  echo "URL: ${url}"
  if [ -f "$dest" ]; then
    echo "Found existing archive: ${dest}; verifying checksum..."
    verify_sha256 "$label" "$dest" "$expected_sha256"
  else
    local partial="${dest}.part"
    rm -f "$partial"
    curl -fL --retry 3 --retry-delay 2 -o "$partial" "$url"
    verify_sha256 "$label" "$partial" "$expected_sha256"
    mv "$partial" "$dest"
  fi
  local elapsed=$((SECONDS - start_sec))
  echo "TIME [fetch] ${label}: ${elapsed}s"
}

TOTAL_START="$SECONDS"
echo "=== HNMO macOS x86_64 static libraries (no Homebrew, no ccache) ==="
echo "Started UTC: $(date -u '+%Y-%m-%dT%H:%M:%SZ')"
echo "Work dir: ${WORK_DIR}"
if [ "$FETCH_ONLY" -eq 0 ]; then
  mkdir -p "$PREFIX"
  PREFIX="$(cd "$PREFIX" && pwd)"
  echo "Install prefix: ${PREFIX}"
fi

# Always download and verify every archive before building anything.
download_and_verify "jpeg-turbo ${JPEG_TURBO_VERSION}" "$JPEG_TURBO_FILE" "$JPEG_TURBO_URL" "$JPEG_TURBO_SHA256"
download_and_verify "brotli ${BROTLI_VERSION}" "$BROTLI_FILE" "$BROTLI_URL" "$BROTLI_SHA256"
download_and_verify "glslang ${GLSLANG_VERSION}" "$GLSLANG_FILE" "$GLSLANG_URL" "$GLSLANG_SHA256"
download_and_verify "spirv-cross ${SPIRV_CROSS_VERSION}" "$SPIRV_CROSS_FILE" "$SPIRV_CROSS_URL" "$SPIRV_CROSS_SHA256"
download_and_verify "cryptopp ${CRYPTOPP_VERSION}" "$CRYPTOPP_FILE" "$CRYPTOPP_URL" "$CRYPTOPP_SHA256"
download_and_verify "openssl ${OPENSSL_VERSION}" "$OPENSSL_FILE" "$OPENSSL_URL" "$OPENSSL_SHA256"

if [ "$FETCH_ONLY" -eq 1 ]; then
  echo "Fetch and SHA-256 verification completed for all 6 libraries in $((SECONDS - TOTAL_START))s."
  exit 0
fi

if [ "$(uname -s)" != "Darwin" ]; then
  echo "ERROR: Building macOS x86_64 libraries requires macOS (Darwin)." >&2
  exit 1
fi

for tool in cmake make perl clang clang++ tar unzip; do
  if ! command -v "$tool" >/dev/null 2>&1; then
    echo "ERROR: Required build tool not found on PATH: ${tool}" >&2
    exit 1
  fi
done

if [ -z "$JOBS" ]; then
  JOBS="$(sysctl -n hw.ncpu 2>/dev/null || echo 4)"
fi

if [ -z "$DEPLOY_TARGET" ]; then
  DEPLOY_TARGET="$(sw_vers -productVersion | cut -d. -f1).0"
fi
export MACOSX_DEPLOYMENT_TARGET="$DEPLOY_TARGET"

CMAKE_GENERATOR="Unix Makefiles"
if command -v ninja >/dev/null 2>&1; then
  CMAKE_GENERATOR="Ninja"
fi

echo "=== Build environment ==="
echo "cmake: $(command -v cmake) ($(cmake --version | head -n 1))"
echo "generator: ${CMAKE_GENERATOR}"
if [ "$CMAKE_GENERATOR" = "Ninja" ]; then
  echo "ninja: $(command -v ninja) ($(ninja --version))"
else
  echo "ninja: not found; falling back to Unix Makefiles"
fi
echo "clang++: $(command -v clang++) ($(clang++ --version | head -n 1))"
echo "perl: $(command -v perl)"
echo "jobs: ${JOBS}"
echo "MACOSX_DEPLOYMENT_TARGET: ${MACOSX_DEPLOYMENT_TARGET}"
echo "arch: x86_64"
echo "ccache: disabled"

mkdir -p "$SRC_DIR" "$BUILD_DIR"

TIMING_LABELS=()
TIMING_SECS=()
record_time() {
  local label="$1"
  local elapsed="$2"
  TIMING_LABELS+=("$label")
  TIMING_SECS+=("$elapsed")
  echo "TIME [build] ${label}: ${elapsed}s"
}

extract_tarball() {
  local archive="$1"
  local dest="$2"
  rm -rf "$dest"
  mkdir -p "$dest"
  tar -xzf "$archive" -C "$dest" --strip-components=1
}

build_cmake_lib() {
  local label="$1"
  local short="$2"
  local archive="$3"
  shift 3
  local src="${SRC_DIR}/${short}"
  local bld="${BUILD_DIR}/${short}"
  local start_sec="$SECONDS"

  echo ""
  echo "================================================================"
  echo "=== [build] ${label} (start UTC: $(date -u '+%Y-%m-%dT%H:%M:%SZ')) ==="
  echo "================================================================"
  extract_tarball "${DOWNLOADS_DIR}/${archive}" "$src"
  rm -rf "$bld"

  cmake -S "$src" -B "$bld" -G "$CMAKE_GENERATOR" \
    -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_INSTALL_PREFIX="$PREFIX" \
    -DCMAKE_INSTALL_LIBDIR=lib \
    -DCMAKE_OSX_ARCHITECTURES=x86_64 \
    -DCMAKE_OSX_DEPLOYMENT_TARGET="$DEPLOY_TARGET" \
    -DCMAKE_POSITION_INDEPENDENT_CODE=ON \
    -DCMAKE_C_COMPILER=clang \
    -DCMAKE_CXX_COMPILER=clang++ \
    -DCMAKE_C_COMPILER_LAUNCHER="" \
    -DCMAKE_CXX_COMPILER_LAUNCHER="" \
    "$@"

  if [ "$CMAKE_GENERATOR" = "Ninja" ]; then
    cmake --build "$bld" --parallel "$JOBS" -- -v
  else
    cmake --build "$bld" --parallel "$JOBS" -- VERBOSE=1
  fi
  cmake --install "$bld"
  record_time "$label" "$((SECONDS - start_sec))"
}

# 1. libjpeg-turbo (static, no SIMD so nasm/yasm is not required on Intel runners)
build_cmake_lib "jpeg-turbo ${JPEG_TURBO_VERSION}" "jpeg-turbo" "$JPEG_TURBO_FILE" \
  -DENABLE_SHARED=OFF \
  -DENABLE_STATIC=ON \
  -DWITH_TURBOJPEG=ON \
  -DWITH_SIMD=OFF \
  -DWITH_TOOLS=OFF \
  -DWITH_TESTS=OFF \
  -DWITH_FUZZ=OFF

# 2. brotli (static)
build_cmake_lib "brotli ${BROTLI_VERSION}" "brotli" "$BROTLI_FILE" \
  -DBUILD_SHARED_LIBS=OFF \
  -DBROTLI_DISABLE_TESTS=ON \
  -DBROTLI_BUNDLED_MODE=OFF

# 3. glslang (static, no external SPIRV-Tools/gtest)
build_cmake_lib "glslang ${GLSLANG_VERSION}" "glslang" "$GLSLANG_FILE" \
  -DBUILD_SHARED_LIBS=OFF \
  -DENABLE_OPT=OFF \
  -DALLOW_EXTERNAL_SPIRV_TOOLS=OFF \
  -DGLSLANG_TESTS=OFF \
  -DBUILD_EXTERNAL=OFF \
  -DENABLE_GLSLANG_BINARIES=ON \
  -DENABLE_HLSL=ON \
  -DENABLE_SPIRV=ON

# 4. SPIRV-Cross (static + CLI)
build_cmake_lib "spirv-cross ${SPIRV_CROSS_VERSION}" "spirv-cross" "$SPIRV_CROSS_FILE" \
  -DSPIRV_CROSS_SHARED=OFF \
  -DSPIRV_CROSS_STATIC=ON \
  -DSPIRV_CROSS_CLI=ON \
  -DSPIRV_CROSS_ENABLE_TESTS=OFF

# 5. Crypto++ (static archive + headers + libcryptopp.pc via GNUmakefile)
start_sec="$SECONDS"
echo ""
echo "================================================================"
echo "=== [build] cryptopp ${CRYPTOPP_VERSION} (start UTC: $(date -u '+%Y-%m-%dT%H:%M:%SZ')) ==="
echo "================================================================"
CRYPTOPP_SRC="${SRC_DIR}/cryptopp"
rm -rf "$CRYPTOPP_SRC"
mkdir -p "$CRYPTOPP_SRC"
unzip -q "${DOWNLOADS_DIR}/${CRYPTOPP_FILE}" -d "$CRYPTOPP_SRC"
(
  cd "$CRYPTOPP_SRC"
  export CXX="clang++ -arch x86_64 -mmacosx-version-min=${DEPLOY_TARGET}"
  export CXXFLAGS="-DNDEBUG -g2 -O3 -fPIC"
  make -j"$JOBS" static
  make libcryptopp.pc \
    PREFIX="$PREFIX" LIBDIR="${PREFIX}/lib" INCLUDEDIR="${PREFIX}/include" \
    PC_PREFIX="$PREFIX" PC_LIBDIR="${PREFIX}/lib" PC_INCLUDEDIR="${PREFIX}/include"
  make install-lib \
    PREFIX="$PREFIX" LIBDIR="${PREFIX}/lib" INCLUDEDIR="${PREFIX}/include"
)
echo "Installed libcryptopp.pc:"
cat "${PREFIX}/lib/pkgconfig/libcryptopp.pc"
record_time "cryptopp ${CRYPTOPP_VERSION}" "$((SECONDS - start_sec))"

# 6. OpenSSL 3 (static libraries only)
start_sec="$SECONDS"
echo ""
echo "================================================================"
echo "=== [build] openssl ${OPENSSL_VERSION} (start UTC: $(date -u '+%Y-%m-%dT%H:%M:%SZ')) ==="
echo "================================================================"
OPENSSL_SRC="${SRC_DIR}/openssl"
OPENSSL_BLD="${BUILD_DIR}/openssl"
extract_tarball "${DOWNLOADS_DIR}/${OPENSSL_FILE}" "$OPENSSL_SRC"
rm -rf "$OPENSSL_BLD"
mkdir -p "$OPENSSL_BLD"
(
  cd "$OPENSSL_BLD"
  CC=clang perl "${OPENSSL_SRC}/Configure" darwin64-x86_64-cc \
    no-shared no-tests no-docs \
    --prefix="$PREFIX" \
    --openssldir="${PREFIX}/ssl" \
    --libdir=lib \
    "-mmacosx-version-min=${DEPLOY_TARGET}"
  make -j"$JOBS" build_libs
  make install_dev
)
record_time "openssl ${OPENSSL_VERSION}" "$((SECONDS - start_sec))"

echo ""
echo "=== Verifying static x86_64 outputs in ${PREFIX}/lib ==="
REQUIRED_ARCHIVES=(
  libturbojpeg.a
  libbrotlicommon.a
  libbrotlidec.a
  libbrotlienc.a
  libglslang.a
  libspirv-cross-core.a
  libcryptopp.a
  libcrypto.a
  libssl.a
)
for archive in "${REQUIRED_ARCHIVES[@]}"; do
  path="${PREFIX}/lib/${archive}"
  if [ ! -f "$path" ]; then
    echo "ERROR: Expected static archive missing: ${path}" >&2
    exit 1
  fi
  if command -v lipo >/dev/null 2>&1; then
    archs="$(lipo -archs "$path")"
    echo "OK ${archive}: ${archs}"
    case " ${archs} " in
      *" x86_64 "*) ;;
      *) echo "ERROR: Archive ${archive} is not x86_64 (got: ${archs})" >&2; exit 1 ;;
    esac
  else
    echo "OK ${archive}"
  fi
done

DYLIBS="$(find "${PREFIX}/lib" -maxdepth 2 -name '*.dylib' -print)"
if [ -n "$DYLIBS" ]; then
  echo "ERROR: Unexpected shared libraries found in ${PREFIX}/lib:" >&2
  echo "$DYLIBS" >&2
  exit 1
fi
echo "OK: zero .dylib files in ${PREFIX}/lib"

echo ""
echo "=== Build time summary ==="
i=0
while [ "$i" -lt "${#TIMING_LABELS[@]}" ]; do
  printf "  %-28s %6ds\n" "${TIMING_LABELS[$i]}" "${TIMING_SECS[$i]}"
  i=$((i + 1))
done
printf "  %-28s %6ds\n" "TOTAL" "$((SECONDS - TOTAL_START))"
echo "Finished UTC: $(date -u '+%Y-%m-%dT%H:%M:%SZ')"

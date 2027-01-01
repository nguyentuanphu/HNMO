#!/usr/bin/env bash
# Pre-flight verification for HNMO VPS / gateway deployments on Ubuntu hosts (EN / VI).
# Kiểm tra điều kiện trước khi triển khai HNMO trên VPS / gateway Ubuntu (EN / VI).
# Checks TCP/UDP port bindings, UFW/iptables/nft firewall rules, strict public IPv4 + DNS A/no-AAAA,
# TLS certificate expiry and SAN/CN domain match, free disk GiB, backup writability/recency/realms (i273), and PostgreSQL.
# Exits 0 only when all required checks pass; exits 1 on failure; exits 2 on invalid arguments.
set -euo pipefail

DOMAIN=""
EXPECTED_IP=""
PUBLIC_TCP_PORTS="80,443,44406,45901,45902,45903,45904,45905,45906,45980"
PUBLIC_UDP_PORTS=""
INTERNAL_TCP_PORTS="8080,8095,8096,8097,55432,30405,30406,31901,31902,31903,31904,31905,31906,31980"
INCLUDE_S9=0
INCLUDE_ARENA=0
INCLUDE_CLASSIC=0
ALLOW_BOUND_PORTS=0
ALLOW_RUNNING_PG_PORT=0
SKIP_FIREWALL=0
PUBLIC_IP_OVERRIDE=""
DNS_A_OVERRIDE=""
DNS_AAAA_OVERRIDE=""
SKIP_PUBLIC_IP=0
CERT_FILE=""
TLS_HOST=""
TLS_PORT=443
MIN_CERT_DAYS=14
SKIP_TLS=0
ALLOW_SELF_SIGNED_FOR_TESTS=0
TARGET_PATH="."
MIN_DISK_GIB=15
BACKUP_DIR=""
SKIP_EXISTING_BACKUP=0
BACKUP_MAX_AGE_HOURS=48
EXPECTED_DATABASES=""
VERIFY_BACKUP_REALMS=0
PG_HOST="127.0.0.1"
PG_PORT=55432
PG_MODE="auto"
JSON_OUT=""
JSON_STDOUT=0

usage() {
  cat <<'EOF'
Usage / Cách dùng: vps-preflight.sh [options]
  --domain <host>                  Public DNS name / Tên miền công khai (verifies A, no AAAA, TLS SAN/CN)
  --expected-ip <ipv4>             Expected public IPv4 / IPv4 công khai kỳ vọng
  --public-tcp-ports <csv>         Public inbound TCP ports / Cổng TCP mở công khai (mặc định S6.3)
  --public-udp-ports <csv>         Optional public UDP ports / Cổng UDP mở công khai (tùy chọn)
  --internal-tcp-ports <csv>       Internal loopback TCP ports / Cổng TCP nội bộ chỉ nghe loopback
  --include-s9                     Add Season 9 ports (+100) / Thêm cổng Season 9 (+100)
  --include-arena                  Add Arena ports (+200) / Thêm cổng Arena (+200)
  --include-classic                Add Classic 0.97d ports (+300) / Thêm cổng Classic 0.97d (+300)
  --allow-bound-ports              Allow bound ports / Cho phép cổng đang nghe (vẫn chặn nội bộ mở ngoài)
  --allow-running-pg-port          Allow loopback PG port / Cho phép PostgreSQL đang chạy trên loopback
  --skip-firewall                  Skip firewall check / Bỏ qua kiểm tra tường lửa
  --public-ip-override <ipv4>      Override public IP / Ghi đè IPv4 công khai (kiểm thử)
  --dns-a-override <csv>           Override DNS A records / Ghi đè bản ghi DNS A (kiểm thử)
  --dns-aaaa-override <csv>        Override DNS AAAA records / Ghi đè bản ghi DNS AAAA (kiểm thử)
  --skip-public-ip                 Skip external IPv4 discovery / Bỏ qua bước hỏi IP công khai
  --cert-file <path>               Inspect local PEM certificate / Kiểm tra tệp chứng chỉ PEM cục bộ
  --tls-host <host>                Host to dial for TLS check / Server kết nối kiểm tra TLS
  --tls-port <port>                TLS port (default 443) / Cổng TLS (mặc định 443)
  --min-cert-days <days>           Minimum cert days remaining (default 14) / Số ngày chứng chỉ còn hiệu lực tối thiểu
  --skip-tls                       Skip TLS check / Bỏ qua kiểm tra chứng chỉ TLS
  --allow-self-signed-for-tests    Allow self-signed TLS (tests only) / Cho phép chứng chỉ tự ký khi kiểm thử
  --target-path <dir>              Install directory for disk check / Thư mục cài đặt để kiểm tra ổ đĩa (mặc định .)
  --min-disk-gib <gib>             Minimum free disk GiB (default 15) / Dung lượng trống tối thiểu (GiB)
  --backup-dir <dir>               Backup folder / Thư mục sao lưu (mặc định <target-path>/save/backups)
  --skip-existing-backup           Check backup dir writable only / Chỉ kiểm tra quyền ghi thư mục sao lưu
  --backup-max-age-hours <hours>   Max backup age in hours (default 48) / Tuổi tối đa bản sao lưu (giờ)
  --expected-databases <csv>       Expected realm DBs (hnmo,hnmo_s9,hnmo_arena,hnmo_classic) / DB cụm cần có (i273)
  --verify-backup-realms           Require i273 combined backup DB sections / Bắt buộc kiểm tra DB cụm trong bản sao lưu gộp
  --pg-host <host>                 PostgreSQL host / Server PostgreSQL (mặc định 127.0.0.1)
  --pg-port <port>                 PostgreSQL port (default 55432) / Cổng PostgreSQL (mặc định 55432)
  --pg-mode <auto|pg_isready|tcp|skip>  PostgreSQL check mode / Kiểu kiểm tra PostgreSQL
  --json                           Print JSON report to stdout / Xuất báo cáo JSON ra stdout
  --json-out <file>                Write JSON report to file / Ghi báo cáo JSON ra tệp
  -h, --help                       Show help (EN / VI) / Hiện hướng dẫn (EN / VI)

Exit codes / Mã thoát: 0 = pass / đạt, 1 = check failed / kiểm tra lỗi, 2 = invalid args / tham số sai.
EOF
}

require_arg() {
  local opt="$1" argc="$2"
  if [ "$argc" -lt 2 ]; then
    echo "Option '$opt' requires a value. / Tham số '$opt' cần có giá trị đi kèm." >&2
    exit 2
  fi
}

while [ "$#" -gt 0 ]; do
  case "$1" in
    --domain) require_arg "$1" "$#"; DOMAIN="${2}"; shift 2 ;;
    --expected-ip) require_arg "$1" "$#"; EXPECTED_IP="${2}"; shift 2 ;;
    --public-tcp-ports) require_arg "$1" "$#"; PUBLIC_TCP_PORTS="${2}"; shift 2 ;;
    --public-udp-ports) require_arg "$1" "$#"; PUBLIC_UDP_PORTS="${2}"; shift 2 ;;
    --internal-tcp-ports) require_arg "$1" "$#"; INTERNAL_TCP_PORTS="${2}"; shift 2 ;;
    --include-s9) INCLUDE_S9=1; shift ;;
    --include-arena) INCLUDE_ARENA=1; shift ;;
    --include-classic) INCLUDE_CLASSIC=1; shift ;;
    --allow-bound-ports) ALLOW_BOUND_PORTS=1; shift ;;
    --allow-running-pg-port) ALLOW_RUNNING_PG_PORT=1; shift ;;
    --skip-firewall) SKIP_FIREWALL=1; shift ;;
    --public-ip-override) require_arg "$1" "$#"; PUBLIC_IP_OVERRIDE="${2}"; shift 2 ;;
    --dns-a-override) require_arg "$1" "$#"; DNS_A_OVERRIDE="${2}"; shift 2 ;;
    --dns-aaaa-override) require_arg "$1" "$#"; DNS_AAAA_OVERRIDE="${2}"; shift 2 ;;
    --skip-public-ip) SKIP_PUBLIC_IP=1; shift ;;
    --cert-file) require_arg "$1" "$#"; CERT_FILE="${2}"; shift 2 ;;
    --tls-host) require_arg "$1" "$#"; TLS_HOST="${2}"; shift 2 ;;
    --tls-port) require_arg "$1" "$#"; TLS_PORT="${2}"; shift 2 ;;
    --min-cert-days) require_arg "$1" "$#"; MIN_CERT_DAYS="${2}"; shift 2 ;;
    --skip-tls) SKIP_TLS=1; shift ;;
    --allow-self-signed-for-tests) ALLOW_SELF_SIGNED_FOR_TESTS=1; shift ;;
    --target-path) require_arg "$1" "$#"; TARGET_PATH="${2}"; shift 2 ;;
    --min-disk-gib) require_arg "$1" "$#"; MIN_DISK_GIB="${2}"; shift 2 ;;
    --backup-dir) require_arg "$1" "$#"; BACKUP_DIR="${2}"; shift 2 ;;
    --skip-existing-backup) SKIP_EXISTING_BACKUP=1; shift ;;
    --backup-max-age-hours) require_arg "$1" "$#"; BACKUP_MAX_AGE_HOURS="${2}"; shift 2 ;;
    --expected-databases) require_arg "$1" "$#"; EXPECTED_DATABASES="${2}"; shift 2 ;;
    --verify-backup-realms) VERIFY_BACKUP_REALMS=1; shift ;;
    --pg-host) require_arg "$1" "$#"; PG_HOST="${2}"; shift 2 ;;
    --pg-port) require_arg "$1" "$#"; PG_PORT="${2}"; shift 2 ;;
    --pg-mode) require_arg "$1" "$#"; PG_MODE="${2}"; shift 2 ;;
    --json) JSON_STDOUT=1; shift ;;
    --json-out) require_arg "$1" "$#"; JSON_OUT="${2}"; shift 2 ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown option: $1 / Tham số không hợp lệ: $1" >&2; usage >&2; exit 2 ;;
  esac
done

case "$PG_MODE" in
  auto|pg_isready|tcp|skip) ;;
  *) echo "Invalid --pg-mode '$PG_MODE' / --pg-mode '$PG_MODE' không hợp lệ." >&2; exit 2 ;;
esac

if [ "$INCLUDE_S9" -eq 1 ]; then
  PUBLIC_TCP_PORTS="${PUBLIC_TCP_PORTS},44506,46001,46002,46003,46004,46005,46006,46080"
  INTERNAL_TCP_PORTS="${INTERNAL_TCP_PORTS},30505,30506,32001,32002,32003,32004,32005,32006,32080"
fi
if [ "$INCLUDE_ARENA" -eq 1 ]; then
  PUBLIC_TCP_PORTS="${PUBLIC_TCP_PORTS},44606,46101,46102,46103,46104,46105,46106,46180"
  INTERNAL_TCP_PORTS="${INTERNAL_TCP_PORTS},30605,30606,32101,32102,32103,32104,32105,32106,32180"
fi
if [ "$INCLUDE_CLASSIC" -eq 1 ]; then
  PUBLIC_TCP_PORTS="${PUBLIC_TCP_PORTS},44706,46201,46202,46203,46204,46205,46206,46280"
  INTERNAL_TCP_PORTS="${INTERNAL_TCP_PORTS},8098,30705,30706,32201,32202,32203,32204,32205,32206,32280"
fi

RESOLVED_EXPECTED_DBS=()
SHOULD_ENFORCE_BACKUP_REALMS="$VERIFY_BACKUP_REALMS"
if [ -n "$EXPECTED_DATABASES" ]; then
  SHOULD_ENFORCE_BACKUP_REALMS=1
  db_raw="$(printf '%s' "$EXPECTED_DATABASES" | tr ', ' '\n' | sed '/^$/d')"
  if [ -z "$db_raw" ]; then
    echo "Invalid --expected-databases: empty list. / --expected-databases không được rỗng." >&2
    exit 2
  fi
  while IFS= read -r db_item; do
    db_item="$(printf '%s' "$db_item" | tr '[:upper:]' '[:lower:]')"
    case "$db_item" in
      hnmo|hnmo_s9|hnmo_arena|hnmo_classic|classic) ;;
      *)
        echo "Invalid database identifier '$db_item' (allowed: hnmo, hnmo_s9, hnmo_arena, hnmo_classic, classic). / Tên DB không hợp lệ '$db_item'." >&2
        exit 2
        ;;
    esac
    RESOLVED_EXPECTED_DBS+=("$db_item")
  done <<< "$db_raw"
else
  RESOLVED_EXPECTED_DBS=("hnmo")
  [ "$INCLUDE_S9" -eq 1 ] && RESOLVED_EXPECTED_DBS+=("hnmo_s9")
  [ "$INCLUDE_ARENA" -eq 1 ] && RESOLVED_EXPECTED_DBS+=("hnmo_arena")
  [ "$INCLUDE_CLASSIC" -eq 1 ] && RESOLVED_EXPECTED_DBS+=("hnmo_classic")
fi

if ! [[ "$TLS_PORT" =~ ^[0-9]+$ ]] || [ "$TLS_PORT" -lt 1 ] || [ "$TLS_PORT" -gt 65535 ]; then
  echo "Invalid --tls-port '$TLS_PORT': expected 1..65535. / --tls-port '$TLS_PORT' không hợp lệ (1..65535)." >&2
  exit 2
fi
if ! [[ "$PG_PORT" =~ ^[0-9]+$ ]] || [ "$PG_PORT" -lt 1 ] || [ "$PG_PORT" -gt 65535 ]; then
  echo "Invalid --pg-port '$PG_PORT': expected 1..65535. / --pg-port '$PG_PORT' không hợp lệ (1..65535)." >&2
  exit 2
fi
if ! [[ "$MIN_CERT_DAYS" =~ ^[0-9]+$ ]]; then
  echo "Invalid --min-cert-days '$MIN_CERT_DAYS': expected >= 0 integer. / --min-cert-days '$MIN_CERT_DAYS' không hợp lệ." >&2
  exit 2
fi
if ! [[ "$MIN_DISK_GIB" =~ ^[0-9]+$ ]]; then
  echo "Invalid --min-disk-gib '$MIN_DISK_GIB': expected >= 0 integer. / --min-disk-gib '$MIN_DISK_GIB' không hợp lệ." >&2
  exit 2
fi
if ! [[ "$BACKUP_MAX_AGE_HOURS" =~ ^[0-9]+$ ]] || [ "$BACKUP_MAX_AGE_HOURS" -lt 1 ]; then
  echo "Invalid --backup-max-age-hours '$BACKUP_MAX_AGE_HOURS': expected >= 1 integer. / --backup-max-age-hours '$BACKUP_MAX_AGE_HOURS' không hợp lệ." >&2
  exit 2
fi

if [ -z "$BACKUP_DIR" ]; then
  BACKUP_DIR="$TARGET_PATH/save/backups"
fi

HAS_FAILURE=0
CHECK_RECORDS=()

json_escape() {
  local s="$1"
  s="${s//\\/\\\\}"
  s="${s//\"/\\\"}"
  s="${s//$'\n'/ }"
  s="${s//$'\r'/}"
  s="${s//$'\t'/ }"
  printf '%s' "$s"
}

add_result() {
  local name="$1" status="$2" detail="$3" detail_vi="${4:-}"
  if [ -z "$detail_vi" ]; then
    detail_vi="$detail"
  fi
  if [ "$status" = "FAIL" ]; then
    HAS_FAILURE=1
  fi
  CHECK_RECORDS+=("{\"name\":\"$(json_escape "$name")\",\"status\":\"$(json_escape "$status")\",\"detail\":\"$(json_escape "$detail")\",\"detailVi\":\"$(json_escape "$detail_vi")\"}")
  if [ "$JSON_STDOUT" -eq 0 ]; then
    printf '[%s] %s: %s\n  [VI] %s\n' "$status" "$name" "$detail" "$detail_vi"
  fi
}

is_strict_ipv4_literal() {
  local val="$1"
  [[ "$val" =~ ^([0-9]{1,3}\.){3}[0-9]{1,3}$ ]] || return 1
  local o1 o2 o3 o4
  IFS='.' read -r o1 o2 o3 o4 <<< "$val"
  for oct in "$o1" "$o2" "$o3" "$o4"; do
    case "$oct" in
      ''|*[!0-9]*) return 1 ;;
    esac
    if [ "${#oct}" -gt 1 ] && [ "${oct#0}" != "$oct" ]; then
      # Reject leading zeros like 010
      return 1
    fi
    if [ "$oct" -lt 0 ] || [ "$oct" -gt 255 ]; then
      return 1
    fi
  done
  return 0
}

parse_strict_ipv4_body() {
  local raw="$1"
  local trimmed
  trimmed="$(printf '%s' "$raw" | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//')"
  [ -n "$trimmed" ] || return 1
  [ "${#trimmed}" -le 128 ] || return 1
  if is_strict_ipv4_literal "$trimmed"; then
    printf '%s' "$trimmed"
    return 0
  fi
  # Reject HTML/XML/JSON, multi-line bodies, and IPv6 literals before scanning plain text
  case "$trimmed" in
    *'<'*|*'>'*|*'{'*|*'}'*|*'['*|*']'*|*$'\n'*|*$'\r'*|*"::"*) return 1 ;;
  esac
  if printf '%s' "$trimmed" | grep -Eq '(^|:)[0-9a-fA-F]{1,4}:[0-9a-fA-F]{1,4}|:[0-9a-fA-F]*\.'; then
    return 1
  fi
  local matches count candidate
  matches="$(printf '%s' "$trimmed" | grep -Eo '(^|[^0-9.])((25[0-5]|2[0-4][0-9]|1[0-9][0-9]|[1-9]?[0-9])\.){3}(25[0-5]|2[0-4][0-9]|1[0-9][0-9]|[1-9]?[0-9])([^0-9.]|$)' | sed -E 's/^[^0-9]+//; s/[^0-9]+$//' || true)"
  count="$(printf '%s\n' "$matches" | sed '/^$/d' | wc -l | tr -d ' ')"
  [ "$count" = "1" ] || return 1
  candidate="$(printf '%s\n' "$matches" | sed '/^$/d' | head -n 1)"
  is_strict_ipv4_literal "$candidate" || return 1
  printf '%s' "$candidate"
}

if [ -n "$EXPECTED_IP" ] && ! is_strict_ipv4_literal "$EXPECTED_IP"; then
  echo "Invalid --expected-ip '$EXPECTED_IP': expected strict IPv4 literal. / --expected-ip '$EXPECTED_IP' không hợp lệ: cần địa chỉ IPv4 chuẩn." >&2
  exit 2
fi

split_ports() {
  local csv="$1"
  printf '%s' "$csv" | tr ',' '\n' | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//' -e '/^$/d' | awk '!seen[$0]++'
}

extract_port_from_endpoint() {
  local ep="$1"
  printf '%s' "${ep##*:}"
}

extract_host_from_endpoint() {
  local ep="$1"
  local host="${ep%:*}"
  host="${host#[}"
  host="${host%]}"
  printf '%s' "$host"
}

is_loopback_host() {
  local h="$1"
  case "$h" in
    127.*|::1|localhost) return 0 ;;
    *) return 1 ;;
  esac
}

# 1. Ports check (TCP & UDP)
check_ports() {
  if ! command -v ss >/dev/null 2>&1; then
    add_result "ports" "FAIL" "'ss' command not found (install iproute2)."
    return
  fi

  local ss_tcp ss_udp
  ss_tcp="$(ss -H -ltn 2>/dev/null || true)"
  ss_udp="$(ss -H -lun 2>/dev/null || true)"

  local busy_pub=() exposed_int=() busy_int=()
  local ep port host p
  while IFS= read -r p; do
    [ -n "$p" ] || continue
    while IFS= read -r line; do
      [ -n "$line" ] || continue
      ep="$(awk '{print $4}' <<< "$line")"
      if [ "$(extract_port_from_endpoint "$ep")" = "$p" ]; then
        busy_pub+=("tcp/${p}($(extract_host_from_endpoint "$ep"))")
      fi
    done <<< "$ss_tcp"
  done < <(split_ports "$PUBLIC_TCP_PORTS")

  while IFS= read -r p; do
    [ -n "$p" ] || continue
    while IFS= read -r line; do
      [ -n "$line" ] || continue
      ep="$(awk '{print $4}' <<< "$line")"
      if [ "$(extract_port_from_endpoint "$ep")" = "$p" ]; then
        busy_pub+=("udp/${p}($(extract_host_from_endpoint "$ep"))")
      fi
    done <<< "$ss_udp"
  done < <(split_ports "$PUBLIC_UDP_PORTS")

  local allow_loopback_pg=0
  if [ "$ALLOW_RUNNING_PG_PORT" -eq 1 ] || { [ "$PG_MODE" != "skip" ] && is_loopback_host "$PG_HOST"; }; then
    allow_loopback_pg=1
  fi

  while IFS= read -r p; do
    [ -n "$p" ] || continue
    while IFS= read -r line; do
      [ -n "$line" ] || continue
      ep="$(awk '{print $4}' <<< "$line")"
      if [ "$(extract_port_from_endpoint "$ep")" = "$p" ]; then
        host="$(extract_host_from_endpoint "$ep")"
        if ! is_loopback_host "$host"; then
          busy_int+=("tcp/${p}(${host})")
          exposed_int+=("tcp/${p}(${host})")
        elif ! { [ "$allow_loopback_pg" -eq 1 ] && [ "$p" = "$PG_PORT" ]; }; then
          busy_int+=("tcp/${p}(${host})")
        fi
      fi
    done <<< "$ss_tcp"
  done < <(split_ports "$INTERNAL_TCP_PORTS")

  if [ "${#exposed_int[@]}" -gt 0 ]; then
    add_result "ports" "FAIL" "Internal port(s) bound non-loopback: ${exposed_int[*]}" "Cổng nội bộ đang mở ra ngoài loopback: ${exposed_int[*]}"
  elif [ "$ALLOW_BOUND_PORTS" -eq 0 ] && { [ "${#busy_pub[@]}" -gt 0 ] || [ "${#busy_int[@]}" -gt 0 ]; }; then
    add_result "ports" "FAIL" "Port(s) already in use (pass --allow-bound-ports for running stack): ${busy_pub[*]:-} ${busy_int[*]:-}" "Cổng đang được sử dụng (thêm --allow-bound-ports nếu kiểm tra hệ thống đang chạy): ${busy_pub[*]:-} ${busy_int[*]:-}"
  else
    add_result "ports" "PASS" "Verified public TCP/UDP and loopback-only internal port bindings" "Đã kiểm tra cổng TCP/UDP công khai và cổng nội bộ chỉ nghe loopback"
  fi
}

ufw_rule_matches_port() {
  local rule_target="$1" proto="$2" port="$3"
  local tok default_proto items sub sub_port sub_proto lo hi old_ifs
  for tok in $rule_target; do
    default_proto=""
    items="$tok"
    if [[ "$tok" =~ ^(.*)/([A-Za-z]+)$ ]]; then
      items="${BASH_REMATCH[1]}"
      default_proto="${BASH_REMATCH[2]}"
    fi
    old_ifs="$IFS"
    IFS=','
    for sub in $items; do
      IFS="$old_ifs"
      [ -n "$sub" ] || continue
      sub_proto="$default_proto"
      sub_port="$sub"
      if [[ "$sub" == */* ]]; then
        sub_port="${sub%/*}"
        sub_proto="${sub#*/}"
      fi
      if [ -n "$sub_proto" ] && [ "$(printf '%s' "$sub_proto" | tr '[:upper:]' '[:lower:]')" != "$proto" ]; then
        continue
      fi
      if [ "$sub_port" = "$port" ]; then
        return 0
      fi
      if [[ "$sub_port" =~ ^([0-9]+):([0-9]+)$ ]] || [[ "$sub_port" =~ ^([0-9]+)-([0-9]+)$ ]]; then
        lo="${BASH_REMATCH[1]}"
        hi="${BASH_REMATCH[2]}"
        if [ "$port" -ge "$lo" ] && [ "$port" -le "$hi" ]; then
          return 0
        fi
      fi
    done
    IFS="$old_ifs"
  done
  return 1
}

ipt_port_matches_spec() {
  local spec="$1" port="$2"
  local item lo hi old_ifs
  old_ifs="$IFS"
  IFS=','
  for item in $spec; do
    IFS="$old_ifs"
    [ -n "$item" ] || continue
    if [ "$item" = "$port" ]; then
      return 0
    fi
    if [[ "$item" =~ ^([0-9]+):([0-9]+)$ ]] || [[ "$item" =~ ^([0-9]+)-([0-9]+)$ ]]; then
      lo="${BASH_REMATCH[1]}"
      hi="${BASH_REMATCH[2]}"
      if [ "$port" -ge "$lo" ] && [ "$port" -le "$hi" ]; then
        return 0
      fi
    fi
  done
  IFS="$old_ifs"
  return 1
}

ipt_rule_matches_port() {
  local rule="$1" proto="$2" port="$3"
  local rule_proto=""
  if [[ "$rule" =~ [[:space:]]-p[[:space:]]+([^[:space:]]+) ]]; then
    rule_proto="$(printf '%s' "${BASH_REMATCH[1]}" | tr '[:upper:]' '[:lower:]')"
    if [ "$rule_proto" != "all" ] && [ "$rule_proto" != "$proto" ]; then
      return 1
    fi
  fi
  if [[ "$rule" =~ [[:space:]]--(dports|destination-ports)[[:space:]]+([^[:space:]]+) ]]; then
    ipt_port_matches_spec "${BASH_REMATCH[2]}" "$port"
    return $?
  fi
  if [[ "$rule" =~ [[:space:]]--dport[[:space:]]+([^[:space:]]+) ]]; then
    ipt_port_matches_spec "${BASH_REMATCH[1]}" "$port"
    return $?
  fi
  return 0
}

ipt_rule_is_loopback_only() {
  local rule="$1"
  if [[ "$rule" =~ [[:space:]]-i[[:space:]]+lo([[:space:]]|$) ]]; then
    return 0
  fi
  if [[ "$rule" =~ [[:space:]]-s[[:space:]]+(127\.0\.0\.0/8|127\.0\.0\.1(/32)?|::1(/128)?)([[:space:]]|$) ]]; then
    return 0
  fi
  return 1
}

ipt_rule_is_established_only() {
  local rule="$1"
  local states
  if [[ "$rule" =~ --(ct)?state[[:space:]]+([^[:space:]]+) ]]; then
    states="$(printf '%s' "${BASH_REMATCH[2]}" | tr '[:lower:]' '[:upper:]')"
    if [[ "$states" == *ESTABLISHED* || "$states" == *RELATED* ]] && [[ "$states" != *NEW* ]]; then
      return 0
    fi
  fi
  return 1
}

ipt_rule_is_unconditional_drop() {
  local rule="$1"
  local target=""
  if [[ "$rule" =~ [[:space:]]-j[[:space:]]+(DROP|REJECT)([[:space:]]|$) ]]; then
    target="${BASH_REMATCH[1]}"
  fi
  [ -n "$target" ] || return 1
  if [[ "$rule" =~ [[:space:]]-(p|s|d|i|o|m)[[:space:]] ]] || [[ "$rule" =~ --dports? ]]; then
    return 1
  fi
  return 0
}

# 2. Firewall check (UFW / iptables / nft)
check_firewall() {
  if [ "$SKIP_FIREWALL" -eq 1 ]; then
    add_result "firewall" "SKIP" "Skipped by --skip-firewall (ensure cloud security group enforces inbound rules)." "Đã bỏ qua kiểm tra tường lửa bằng --skip-firewall (đảm bảo cloud firewall lọc kết nối vào)."
    return
  fi

  if command -v ufw >/dev/null 2>&1; then
    local ufw_out rc=0
    ufw_out="$(ufw status 2>&1)" || rc=$?
    if [ "$rc" -ne 0 ] || printf '%s' "$ufw_out" | grep -qiE 'need to be root|permission denied|you must be root'; then
      add_result "firewall" "FAIL" "Cannot read UFW status (run as root/sudo or pass --skip-firewall if cloud firewall applies): $ufw_out"
      return
    fi
    if ! printf '%s' "$ufw_out" | grep -qi 'Status:[[:space:]]*active'; then
      add_result "firewall" "FAIL" "UFW firewall is not active."
      return
    fi

    local allow_records=() deny_records=()
    local line rule_to rule_verb rule_dir rule_from is_v6 is_pub_from
    while IFS= read -r line; do
      [ -n "$line" ] || continue
      if [[ "$line" =~ ^(.+)[[:space:]]+(ALLOW|LIMIT|DENY|REJECT)([[:space:]]+(IN|OUT|FWD))?[[:space:]]+(.+)$ ]]; then
        rule_to="${BASH_REMATCH[1]}"
        rule_verb="${BASH_REMATCH[2]}"
        rule_dir="${BASH_REMATCH[4]}"
        rule_from="${BASH_REMATCH[5]}"
        # Ignore outbound / forwarded rules (e.g. ALLOW OUT, DENY FWD).
        if [ -n "$rule_dir" ] && [ "$rule_dir" != "IN" ]; then
          continue
        fi
        is_v6=0
        if [[ "$rule_to" =~ \(v6\)[[:space:]]*$ ]] || [[ "$rule_from" =~ \(v6\)[[:space:]]*$ ]]; then
          is_v6=1
        fi
        rule_to="$(printf '%s' "$rule_to" | sed -E 's/[[:space:]]+$//' | sed -E 's/[[:space:]]*\(v6\)[[:space:]]*$//' | sed -E 's/[[:space:]]+$//')"
        rule_from="$(printf '%s' "$rule_from" | sed -E 's/^[[:space:]]+//; s/[[:space:]]+$//')"
        is_pub_from=0
        if printf '%s' "$rule_from" | grep -qiE '(^|[[:space:]])(Anywhere|0\.0\.0\.0/0|::/0)([[:space:]]|$|\()'; then
          is_pub_from=1
        fi
        if [ "$rule_verb" = "ALLOW" ] || [ "$rule_verb" = "LIMIT" ]; then
          allow_records+=("${rule_to}|${is_v6}|${is_pub_from}")
        else
          deny_records+=("${rule_to}|${is_v6}|${is_pub_from}")
        fi
      fi
    done <<< "$ufw_out"

    local missing=() denied=() exposed=() p rec rec_to rec_v6 rec_pub
    check_ufw_pub() {
      local proto="$1" port="$2" allowed=0 blocked=0
      for rec in "${allow_records[@]}"; do
        IFS='|' read -r rec_to rec_v6 rec_pub <<< "$rec"
        if [ "$rec_v6" -eq 0 ] && [ "$rec_pub" -eq 1 ] && ufw_rule_matches_port "$rec_to" "$proto" "$port"; then
          allowed=1
          break
        fi
      done
      for rec in "${deny_records[@]}"; do
        IFS='|' read -r rec_to rec_v6 rec_pub <<< "$rec"
        if [ "$rec_v6" -eq 0 ] && [ "$rec_pub" -eq 1 ] && ufw_rule_matches_port "$rec_to" "$proto" "$port"; then
          blocked=1
          break
        fi
      done
      if [ "$blocked" -eq 1 ]; then
        denied+=("${proto}/${port}")
      fi
      if [ "$allowed" -eq 0 ]; then
        missing+=("${proto}/${port}")
      fi
    }

    while IFS= read -r p; do
      [ -n "$p" ] || continue
      check_ufw_pub "tcp" "$p"
    done < <(split_ports "$PUBLIC_TCP_PORTS")
    while IFS= read -r p; do
      [ -n "$p" ] || continue
      check_ufw_pub "udp" "$p"
    done < <(split_ports "$PUBLIC_UDP_PORTS")
    while IFS= read -r p; do
      [ -n "$p" ] || continue
      for rec in "${allow_records[@]}"; do
        IFS='|' read -r rec_to rec_v6 rec_pub <<< "$rec"
        if [ "$rec_pub" -eq 1 ] && ufw_rule_matches_port "$rec_to" "tcp" "$p"; then
          exposed+=("tcp/${p}")
          break
        fi
      done
    done < <(split_ports "$INTERNAL_TCP_PORTS")

    if [ "${#missing[@]}" -gt 0 ] || [ "${#denied[@]}" -gt 0 ] || [ "${#exposed[@]}" -gt 0 ]; then
      add_result "firewall" "FAIL" "UFW check failed (missing=${missing[*]:-none} denied=${denied[*]:-none} internal_exposed=${exposed[*]:-none})" "Kiểm tra UFW không đạt (thiếu=${missing[*]:-none} bị_chặn=${denied[*]:-none} nội_bộ_mở_ngoài=${exposed[*]:-none})"
    else
      add_result "firewall" "PASS" "UFW active; required public ports allowed and internal ports not exposed" "UFW đang bật; đã mở đủ cổng công khai và không lộ cổng nội bộ"
    fi
    return
  fi

  if command -v iptables >/dev/null 2>&1; then
    local ipt rc=0
    ipt="$(iptables -S INPUT 2>&1)" || rc=$?
    if [ "$rc" -ne 0 ]; then
      add_result "firewall" "FAIL" "Cannot read iptables rules (run as root/sudo or pass --skip-firewall): $ipt"
      return
    fi

    local policy="" has_catchall_drop=0 ipt_rules=() line
    while IFS= read -r line; do
      [ -n "$line" ] || continue
      if [[ "$line" =~ ^-P[[:space:]]+INPUT[[:space:]]+([A-Za-z]+) ]]; then
        policy="$(printf '%s' "${BASH_REMATCH[1]}" | tr '[:lower:]' '[:upper:]')"
      elif [[ "$line" =~ ^-A[[:space:]]+INPUT[[:space:]]+ ]]; then
        ipt_rules+=("$line")
        if ipt_rule_is_unconditional_drop "$line"; then
          has_catchall_drop=1
        fi
      fi
    done <<< "$ipt"

    if [ "$policy" != "DROP" ] && [ "$policy" != "REJECT" ] && [ "$has_catchall_drop" -eq 0 ]; then
      add_result "firewall" "FAIL" "iptables INPUT default policy is '${policy:-unknown}' without a catch-all DROP/REJECT rule (ports remain exposed)."
      return
    fi

    local missing=() denied=() exposed=() p rule target src_restricted
    check_ipt_pub() {
      local proto="$1" port="$2" allowed=0 blocked=0
      for rule in "${ipt_rules[@]}"; do
        if ipt_rule_is_unconditional_drop "$rule"; then
          break
        fi
        ipt_rule_is_established_only "$rule" && continue
        ipt_rule_is_loopback_only "$rule" && continue
        src_restricted=0
        if [[ "$rule" =~ [[:space:]]-s[[:space:]]+([^[:space:]]+) ]] && [ "${BASH_REMATCH[1]}" != "0.0.0.0/0" ]; then
          src_restricted=1
        fi
        [ "$src_restricted" -eq 0 ] || continue
        if [[ "$rule" =~ [[:space:]]-j[[:space:]]+(ACCEPT|DROP|REJECT)([[:space:]]|$) ]]; then
          target="${BASH_REMATCH[1]}"
          if ipt_rule_matches_port "$rule" "$proto" "$port"; then
            if [ "$target" = "ACCEPT" ]; then
              allowed=1
            else
              blocked=1
            fi
            break
          fi
        fi
      done
      if [ "$blocked" -eq 1 ]; then
        denied+=("${proto}/${port}")
      elif [ "$allowed" -eq 0 ]; then
        missing+=("${proto}/${port}")
      fi
    }

    while IFS= read -r p; do
      [ -n "$p" ] || continue
      check_ipt_pub "tcp" "$p"
    done < <(split_ports "$PUBLIC_TCP_PORTS")
    while IFS= read -r p; do
      [ -n "$p" ] || continue
      check_ipt_pub "udp" "$p"
    done < <(split_ports "$PUBLIC_UDP_PORTS")
    while IFS= read -r p; do
      [ -n "$p" ] || continue
      for rule in "${ipt_rules[@]}"; do
        if ipt_rule_is_unconditional_drop "$rule"; then
          break
        fi
        ipt_rule_is_established_only "$rule" && continue
        ipt_rule_is_loopback_only "$rule" && continue
        if [[ "$rule" =~ [[:space:]]-j[[:space:]]+(DROP|REJECT)([[:space:]]|$) ]]; then
          if [ ! -z "$rule" ] && ipt_rule_matches_port "$rule" "tcp" "$p"; then
            break
          fi
        elif [[ "$rule" =~ [[:space:]]-j[[:space:]]+ACCEPT([[:space:]]|$) ]]; then
          if [[ "$rule" =~ [[:space:]]-s[[:space:]]+([^[:space:]]+) ]] && [ "${BASH_REMATCH[1]}" != "0.0.0.0/0" ]; then
            continue
          fi
          if ipt_rule_matches_port "$rule" "tcp" "$p"; then
            exposed+=("tcp/${p}")
            break
          fi
        fi
      done
    done < <(split_ports "$INTERNAL_TCP_PORTS")

    if [ "${#missing[@]}" -gt 0 ] || [ "${#denied[@]}" -gt 0 ] || [ "${#exposed[@]}" -gt 0 ]; then
      add_result "firewall" "FAIL" "iptables INPUT check failed (missing=${missing[*]:-none} denied=${denied[*]:-none} internal_exposed=${exposed[*]:-none})" "Kiểm tra iptables INPUT không đạt (thiếu=${missing[*]:-none} bị_chặn=${denied[*]:-none} nội_bộ_mở_ngoài=${exposed[*]:-none})"
    else
      add_result "firewall" "PASS" "iptables INPUT active (policy=${policy:-$has_catchall_drop}); required public ports accepted and internal ports protected" "iptables INPUT đang bật; đã mở đủ cổng công khai và bảo vệ cổng nội bộ"
    fi
    return
  fi

  if command -v nft >/dev/null 2>&1; then
    local nft_out rc=0 input_block
    nft_out="$(nft list ruleset 2>&1)" || rc=$?
    if [ "$rc" -ne 0 ]; then
      add_result "firewall" "FAIL" "Cannot read nftables ruleset (run as root/sudo or pass --skip-firewall): $nft_out"
      return
    fi
    input_block="$(printf '%s\n' "$nft_out" | awk '
      /hook[[:space:]]+input/{in_input=1; depth=1; print; next}
      in_input{
        print
        if ($0 ~ /\{/) depth++
        if ($0 ~ /\}/) { depth--; if (depth <= 0) exit }
      }
    ')"
    if [ -z "$input_block" ] || ! printf '%s' "$input_block" | grep -qE 'policy[[:space:]]+(drop|reject)'; then
      add_result "firewall" "FAIL" "nftables input hook chain does not enforce default policy drop/reject (pass --skip-firewall only if cloud firewall filters externally)."
      return
    fi
    add_result "firewall" "PASS" "nftables input hook chain enforces default drop/reject policy"
    return
  fi

  add_result "firewall" "FAIL" "No supported firewall CLI (ufw/iptables/nft) found; install/enable ufw or pass --skip-firewall if cloud firewall applies."
}

# 3. Public IPv4 + DNS A/no-AAAA check
check_public_ip_dns() {
  if [ "$SKIP_PUBLIC_IP" -eq 1 ] && [ -z "$DOMAIN" ]; then
    add_result "public-ip-dns" "SKIP" "Skipped by --skip-public-ip with no --domain." "Đã bỏ qua bằng --skip-public-ip khi không truyền --domain."
    return
  fi

  local resolved_ip="" provider="override" url body parsed
  if [ -n "$PUBLIC_IP_OVERRIDE" ]; then
    if ! resolved_ip="$(parse_strict_ipv4_body "$PUBLIC_IP_OVERRIDE")"; then
      add_result "public-ip-dns" "FAIL" "--public-ip-override '$PUBLIC_IP_OVERRIDE' is not strict IPv4." "--public-ip-override '$PUBLIC_IP_OVERRIDE' không phải địa chỉ IPv4 chuẩn."
      return
    fi
  elif [ "$SKIP_PUBLIC_IP" -eq 0 ]; then
    if ! command -v curl >/dev/null 2>&1; then
      add_result "public-ip-dns" "FAIL" "'curl' is required for public IP lookup."
      return
    fi
    for url in "https://api.ipify.org/?format=text" "https://ipv4.icanhazip.com/" "https://checkip.amazonaws.com/"; do
      body="$(curl -fsSL --max-time 4 "$url" 2>/dev/null || true)"
      if parsed="$(parse_strict_ipv4_body "$body" 2>/dev/null)"; then
        resolved_ip="$parsed"
        provider="$url"
        break
      fi
    done
    if [ -z "$resolved_ip" ]; then
      add_result "public-ip-dns" "FAIL" "All public IPv4 lookup providers failed or returned non-IPv4 content." "Mọi dịch vụ tra IPv4 công khai đều thất bại hoặc trả về nội dung không phải IPv4."
      return
    fi
  fi

  if [ -n "$EXPECTED_IP" ] && [ -n "$resolved_ip" ] && [ "$resolved_ip" != "$EXPECTED_IP" ]; then
    add_result "public-ip-dns" "FAIL" "Resolved public IPv4 '$resolved_ip' ($provider) != expected '$EXPECTED_IP'." "IPv4 công khai '$resolved_ip' ($provider) không khớp kỳ vọng '$EXPECTED_IP'."
    return
  fi

  local target_ip="${EXPECTED_IP:-$resolved_ip}"
  if [ -n "$DOMAIN" ]; then
    local a_records="" aaaa_records=""
    if [ -n "$DNS_A_OVERRIDE" ] || [ -n "$DNS_AAAA_OVERRIDE" ]; then
      a_records="$(printf '%s' "$DNS_A_OVERRIDE" | tr ',' '\n' | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//' -e '/^$/d')"
      aaaa_records="$(printf '%s' "$DNS_AAAA_OVERRIDE" | tr ',' '\n' | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//' -e '/^$/d')"
    elif command -v dig >/dev/null 2>&1; then
      a_records="$(dig +short A "$DOMAIN" 2>/dev/null | grep -E '^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$' || true)"
      aaaa_records="$(dig +short AAAA "$DOMAIN" 2>/dev/null | grep -E ':' || true)"
    elif command -v getent >/dev/null 2>&1; then
      a_records="$(getent ahostsv4 "$DOMAIN" 2>/dev/null | awk '{print $1}' | awk '!seen[$0]++' || true)"
      aaaa_records="$(getent ahostsv6 "$DOMAIN" 2>/dev/null | awk '{print $1}' | awk '!seen[$0]++' || true)"
    else
      add_result "public-ip-dns" "FAIL" "Neither 'dig' nor 'getent' is installed for DNS lookup."
      return
    fi

    if [ -z "$a_records" ]; then
      add_result "public-ip-dns" "FAIL" "Domain '$DOMAIN' has no DNS A record." "Tên miền '$DOMAIN' chưa có bản ghi DNS A."
      return
    fi
    if [ -n "$aaaa_records" ]; then
      add_result "public-ip-dns" "FAIL" "Domain '$DOMAIN' has AAAA record(s) ($(echo "$aaaa_records" | tr '\n' ' ')); HNMO listeners are IPv4-only." "Tên miền '$DOMAIN' đang có bản ghi AAAA; server HNMO chỉ nghe IPv4."
      return
    fi
    if [ -n "$target_ip" ] && ! printf '%s\n' "$a_records" | grep -Fxq "$target_ip"; then
      add_result "public-ip-dns" "FAIL" "Domain '$DOMAIN' A record(s) do not include public IPv4 '$target_ip'." "Bản ghi DNS A của '$DOMAIN' không khớp IPv4 công khai '$target_ip'."
      return
    fi
    add_result "public-ip-dns" "PASS" "Public IPv4=$target_ip ($provider); DNS '$DOMAIN' A matches and AAAA=none" "IPv4 công khai=$target_ip ($provider); DNS '$DOMAIN' khớp A và không có AAAA"
  else
    add_result "public-ip-dns" "PASS" "Public IPv4=$target_ip ($provider)" "IPv4 công khai=$target_ip ($provider)"
  fi
}

cert_hostname_matches() {
  local host="$1"
  shift
  local target="${host%.}" pat suffix prefix
  target="$(printf '%s' "$target" | tr '[:upper:]' '[:lower:]')"
  for pat in "$@"; do
    pat="${pat%.}"
    pat="$(printf '%s' "$pat" | tr '[:upper:]' '[:lower:]')"
    [ -n "$pat" ] || continue
    if [ "$pat" = "$target" ]; then
      return 0
    fi
    if [[ "$pat" == \*.* ]]; then
      suffix="${pat#\*}"
      if [[ "$target" == *"$suffix" ]]; then
        prefix="${target%"$suffix"}"
        if [ -n "$prefix" ] && [[ "$prefix" != *.* ]]; then
          return 0
        fi
      fi
    fi
  done
  return 1
}

# 4. TLS certificate domain/expiry/CN check
check_tls_cert() {
  if [ "$SKIP_TLS" -eq 1 ]; then
    add_result "tls-cert" "SKIP" "Skipped by --skip-tls." "Đã bỏ qua kiểm tra TLS bằng --skip-tls."
    return
  fi

  if ! command -v openssl >/dev/null 2>&1; then
    add_result "tls-cert" "FAIL" "'openssl' command not found."
    return
  fi

  local pem_tmp="" cert_src=""
  if [ -n "$CERT_FILE" ]; then
    if [ ! -f "$CERT_FILE" ]; then
      add_result "tls-cert" "FAIL" "Certificate file not found: $CERT_FILE"
      return
    fi
    cert_src="$CERT_FILE"
  else
    local dial_host="${TLS_HOST:-$DOMAIN}"
    if [ -z "$dial_host" ]; then
      add_result "tls-cert" "FAIL" "Specify --domain, --tls-host, or --cert-file (or --skip-tls)."
      return
    fi
    local sni_host="${DOMAIN:-$dial_host}"
    pem_tmp="$(mktemp)"
    local verify_args=(-verify_return_error)
    if [ "$ALLOW_SELF_SIGNED_FOR_TESTS" -eq 1 ]; then
      verify_args=()
    fi
    local s_client_out s_client_rc=0
    s_client_out="$(printf '' | timeout 5 openssl s_client "${verify_args[@]}" -connect "${dial_host}:${TLS_PORT}" -servername "$sni_host" 2>&1)" || s_client_rc=$?
    printf '%s\n' "$s_client_out" | awk '/-----BEGIN CERTIFICATE-----/,/-----END CERTIFICATE-----/{print}' > "$pem_tmp"
    if [ "$ALLOW_SELF_SIGNED_FOR_TESTS" -eq 0 ] && [ "$s_client_rc" -ne 0 ]; then
      local verify_msg
      verify_msg="$(printf '%s\n' "$s_client_out" | grep -E 'Verify return code:|verify error:' | tail -n 1 || true)"
      rm -f "$pem_tmp"
      add_result "tls-cert" "FAIL" "TLS trust chain verification failed for ${dial_host}:${TLS_PORT} (${verify_msg:-exit=${s_client_rc}})."
      return
    fi
    if [ ! -s "$pem_tmp" ]; then
      rm -f "$pem_tmp"
      add_result "tls-cert" "FAIL" "Failed to retrieve TLS certificate from ${dial_host}:${TLS_PORT}."
      return
    fi
    cert_src="$pem_tmp"
  fi

  local enddate_raw not_after_str now_epoch end_epoch days_left san_raw subj_raw
  enddate_raw="$(openssl x509 -in "$cert_src" -noout -enddate 2>/dev/null || true)"
  not_after_str="${enddate_raw#notAfter=}"
  if [ -z "$not_after_str" ]; then
    if [ -n "$pem_tmp" ]; then rm -f "$pem_tmp"; fi
    add_result "tls-cert" "FAIL" "Unable to parse certificate expiry from $cert_src."
    return
  fi

  now_epoch="$(date -u +%s)"
  end_epoch="$(date -u -d "$not_after_str" +%s 2>/dev/null || date -u -j -f "%b %e %H:%M:%S %Y %Z" "$not_after_str" +%s 2>/dev/null || true)"
  if [ -z "$end_epoch" ]; then
    if [ -n "$pem_tmp" ]; then rm -f "$pem_tmp"; fi
    add_result "tls-cert" "FAIL" "Failed to convert certificate expiry '$not_after_str' to timestamp."
    return
  fi

  days_left=$(( (end_epoch - now_epoch) / 86400 ))
  if [ "$days_left" -lt "$MIN_CERT_DAYS" ]; then
    if [ -n "$pem_tmp" ]; then rm -f "$pem_tmp"; fi
    add_result "tls-cert" "FAIL" "Certificate expires in ${days_left}d ($not_after_str; requires >= ${MIN_CERT_DAYS}d)." "Chứng chỉ sắp hết hạn trong ${days_left} ngày (cần >= ${MIN_CERT_DAYS} ngày)."
    return
  fi

  local names=() san_item cn_val
  san_raw="$(openssl x509 -in "$cert_src" -noout -ext subjectAltName 2>/dev/null || true)"
  while IFS= read -r san_item; do
    san_item="$(printf '%s' "$san_item" | sed -e 's/^[[:space:]]*DNS://' -e 's/[[:space:]]*$//')"
    if [ -n "$san_item" ]; then names+=("$san_item"); fi
  done < <(printf '%s' "$san_raw" | tr ',' '\n' | grep -E 'DNS:' || true)

  if [ "${#names[@]}" -eq 0 ]; then
    subj_raw="$(openssl x509 -in "$cert_src" -noout -subject 2>/dev/null || true)"
    cn_val="$(printf '%s' "$subj_raw" | sed -n 's/.*CN[[:space:]]*=[[:space:]]*\([^,/]*\).*/\1/p' | sed -e 's/[[:space:]]*$//')"
    if [ -n "$cn_val" ]; then names+=("$cn_val"); fi
  fi

  if [ -n "$pem_tmp" ]; then rm -f "$pem_tmp"; fi

  if [ -n "$DOMAIN" ] && ! cert_hostname_matches "$DOMAIN" ${names[@]+"${names[@]}"}; then
    add_result "tls-cert" "FAIL" "Certificate names [${names[*]:-none}] do not match domain '$DOMAIN'." "Tên trong chứng chỉ [${names[*]:-none}] không khớp tên miền '$DOMAIN'."
    return
  fi

  add_result "tls-cert" "PASS" "Valid (${days_left}d left until $not_after_str); names=[${names[*]:-none}]" "Chứng chỉ hợp lệ (còn ${days_left} ngày tới $not_after_str); tên=[${names[*]:-none}]"
}

# 5. Disk space check
check_disk_space() {
  local probe="$TARGET_PATH"
  while [ ! -e "$probe" ] && [ "$probe" != "/" ] && [ "$probe" != "." ]; do
    probe="$(dirname "$probe")"
  done
  [ -e "$probe" ] || probe="."

  local avail_kb avail_gib
  avail_kb="$(df -Pk "$probe" 2>/dev/null | awk 'NR==2 {print $4}')"
  if [ -z "$avail_kb" ]; then
    add_result "disk-space" "FAIL" "Unable to inspect disk free space for '$probe'."
    return
  fi
  avail_gib=$(( avail_kb / 1024 / 1024 ))
  if [ "$avail_gib" -lt "$MIN_DISK_GIB" ]; then
    add_result "disk-space" "FAIL" "Free space on '$probe' is ${avail_gib} GiB (< required ${MIN_DISK_GIB} GiB)." "Dung lượng trống trên '$probe' là ${avail_gib} GiB (< tối thiểu ${MIN_DISK_GIB} GiB)."
  else
    add_result "disk-space" "PASS" "Free space on '$probe' is ${avail_gib} GiB (>= ${MIN_DISK_GIB} GiB)." "Dung lượng trống trên '$probe' là ${avail_gib} GiB (>= ${MIN_DISK_GIB} GiB)."
  fi
}

find_python() {
  local cand
  for cand in python3 python; do
    if command -v "$cand" >/dev/null 2>&1 && "$cand" -c "import sys" >/dev/null 2>&1; then
      printf '%s' "$cand"
      return 0
    fi
  done
  return 1
}

extract_i273_sql_from_backup() {
  local backup_file="$1"
  local lower="$(printf '%s' "$backup_file" | tr '[:upper:]' '[:lower:]')"
  if [[ "$lower" == *.sql ]]; then
    cat "$backup_file"
    return 0
  fi
  if [[ "$lower" == *.zip ]]; then
    local py_cmd=""
    py_cmd="$(find_python || true)"
    if [ -n "$py_cmd" ]; then
      "$py_cmd" -c "
import io, sys, zipfile
data = sys.stdin.buffer.read()
with zipfile.ZipFile(io.BytesIO(data)) as zf:
    sql_names = [n for n in zf.namelist() if n.lower().endswith('.sql')]
    if sql_names:
        sys.stdout.write(zf.read(sql_names[0]).decode('utf-8', errors='replace'))
" < "$backup_file"
      return $?
    elif command -v unzip >/dev/null 2>&1; then
      local entry
      entry="$(unzip -Z -1 "$backup_file" 2>/dev/null | grep -i '\.sql$' | head -n 1 || true)"
      if [ -n "$entry" ]; then
        unzip -p "$backup_file" "$entry"
      fi
      return 0
    else
      echo "__NEED_ZIP_TOOL__"
      return 0
    fi
  fi
  return 0
}

parse_i273_sql_databases() {
  local line db current_db="" seen_dbs=" "
  local -a found=()
  while IFS= read -r line; do
    if [[ "$line" == "-- HNMO_DB_BEGIN "* ]]; then
      db="${line#-- HNMO_DB_BEGIN }"
      db="$(printf '%s' "$db" | tr -d '\r' | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//')"
      if [ -n "$current_db" ]; then
        echo "__ERR__:Nested i273 section inside '$current_db'"
        return 1
      fi
      case "$seen_dbs" in
        *" $db "*)
          echo "__ERR__:Duplicate i273 section '$db'"
          return 1
          ;;
      esac
      seen_dbs="${seen_dbs}${db} "
      current_db="$db"
      found+=("$db")
    elif [[ "$line" == "-- HNMO_DB_END "* ]]; then
      db="${line#-- HNMO_DB_END }"
      db="$(printf '%s' "$db" | tr -d '\r' | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//')"
      if [ -z "$current_db" ] || [ "$current_db" != "$db" ]; then
        echo "__ERR__:Mismatched i273 section footer '$db'"
        return 1
      fi
      current_db=""
    fi
  done
  if [ -n "$current_db" ]; then
    echo "__ERR__:Unterminated i273 section '$current_db'"
    return 1
  fi
  if [ "${#found[@]}" -gt 0 ]; then
    printf '%s\n' "${found[@]}"
  fi
}

# 6. Backup directory writability + pre-deploy backup & i273 multi-realm verification
check_backup() {
  if [ ! -d "$BACKUP_DIR" ]; then
    add_result "backup" "FAIL" "Backup directory does not exist: $BACKUP_DIR" "Thư mục sao lưu không tồn tại: $BACKUP_DIR"
    return
  fi

  local probe_file="$BACKUP_DIR/.hnmo-preflight-$$.tmp"
  if ! printf 'ok\n' > "$probe_file" 2>/dev/null; then
    add_result "backup" "FAIL" "Backup directory is not writable: $BACKUP_DIR" "Không thể ghi vào thư mục sao lưu: $BACKUP_DIR"
    return
  fi
  rm -f "$probe_file"

  if [ "$SKIP_EXISTING_BACKUP" -eq 1 ]; then
    add_result "backup" "PASS" "Backup directory writable ($BACKUP_DIR); existing backup check skipped (--skip-existing-backup)" "Thư mục sao lưu ghi được ($BACKUP_DIR); đã bỏ qua kiểm tra tệp sao lưu có sẵn"
    return
  fi

  local now_epoch max_age_sec latest_path="" latest_file="" latest_size=0 latest_mtime=-1 f mtime size
  now_epoch="$(date -u +%s)"
  max_age_sec=$(( BACKUP_MAX_AGE_HOURS * 3600 ))
  for f in "$BACKUP_DIR"/*.zip "$BACKUP_DIR"/*.sql "$BACKUP_DIR"/*.dump "$BACKUP_DIR"/*.bak "$BACKUP_DIR"/*.tar.gz "$BACKUP_DIR"/*.tgz "$BACKUP_DIR"/*.gz; do
    [ -f "$f" ] || continue
    size="$(wc -c < "$f" | tr -d ' ')"
    [ "$size" -gt 0 ] || continue
    mtime="$(stat -c %Y "$f" 2>/dev/null || date -u -r "$f" +%s 2>/dev/null || echo 0)"
    if [ $(( now_epoch - mtime )) -le "$max_age_sec" ] && [ "$mtime" -gt "$latest_mtime" ]; then
      latest_mtime="$mtime"
      latest_path="$f"
      latest_file="$(basename "$f")"
      latest_size="$size"
    fi
  done

  if [ -z "$latest_file" ]; then
    add_result "backup" "FAIL" "No non-empty pre-deploy backup (.zip/.sql/.dump/.bak/.tar.gz/.tgz/.gz) newer than ${BACKUP_MAX_AGE_HOURS}h in '$BACKUP_DIR'." "Không tìm thấy bản sao lưu hợp lệ mới hơn ${BACKUP_MAX_AGE_HOURS}h trong '$BACKUP_DIR'."
    return
  fi

  local lower_latest="$(printf '%s' "$latest_file" | tr '[:upper:]' '[:lower:]')" found_raw="" err_line="" exp_db missing_dbs=() found_dbs=()
  if [[ "$lower_latest" == *.sql ]] || [[ "$lower_latest" == *.zip ]]; then
    local sql_content=""
    sql_content="$(extract_i273_sql_from_backup "$latest_path" 2>/dev/null || true)"
    if [ "$sql_content" = "__NEED_ZIP_TOOL__" ]; then
      if [ "$SHOULD_ENFORCE_BACKUP_REALMS" -eq 1 ]; then
        add_result "backup" "FAIL" "Neither python3 nor unzip is available to inspect '$latest_file' for i273 realm sections." "Cần python3 hoặc unzip để kiểm tra các cụm DB trong '$latest_file'."
        return
      fi
    elif [ -n "$sql_content" ]; then
      found_raw="$(printf '%s\n' "$sql_content" | parse_i273_sql_databases || true)"
      err_line="$(printf '%s\n' "$found_raw" | grep '^__ERR__:' | head -n 1 || true)"
      if [ -n "$err_line" ]; then
        add_result "backup" "FAIL" "Invalid i273 SQL sections in '$latest_file': ${err_line#__ERR__:}" "Cấu trúc phần SQL i273 trong '$latest_file' không hợp lệ: ${err_line#__ERR__:}"
        return
      fi
      while IFS= read -r db_line; do
        [ -n "$db_line" ] && found_dbs+=("$db_line")
      done <<< "$found_raw"
    fi
  fi

  local realms_verified=0
  if [ "$SHOULD_ENFORCE_BACKUP_REALMS" -eq 1 ] || [ "${#found_dbs[@]}" -gt 0 ]; then
    if [ "${#found_dbs[@]}" -eq 0 ]; then
      add_result "backup" "FAIL" "Backup '$latest_file' has no i273 combined SQL realm markers (-- HNMO_DB_BEGIN <db>) covering [${RESOLVED_EXPECTED_DBS[*]}]." "Bản sao lưu '$latest_file' chưa có phần SQL theo cụm (-- HNMO_DB_BEGIN <db>) cho [${RESOLVED_EXPECTED_DBS[*]}]."
      return
    fi
    for exp_db in "${RESOLVED_EXPECTED_DBS[@]}"; do
      local matched=0 fd
      for fd in "${found_dbs[@]}"; do
        if [ "$fd" = "$exp_db" ]; then
          matched=1
          break
        fi
      done
      if [ "$matched" -eq 0 ]; then
        missing_dbs+=("$exp_db")
      fi
    done
    if [ "${#missing_dbs[@]}" -gt 0 ]; then
      add_result "backup" "FAIL" "Backup '$latest_file' is missing realm database(s): [${missing_dbs[*]}] (found: [${found_dbs[*]}])." "Bản sao lưu '$latest_file' thiếu cơ sở dữ liệu cụm: [${missing_dbs[*]}] (hiện có: [${found_dbs[*]}])."
      return
    fi
    realms_verified=1
  fi

  local realms_desc="uninspected-format" realms_desc_vi="chưa quét phần SQL"
  if [ "$realms_verified" -eq 1 ]; then
    realms_desc="${found_dbs[*]}"
    realms_desc_vi="${found_dbs[*]}"
  fi
  add_result "backup" "PASS" "Backup directory writable; latest pre-deploy backup '$latest_file' (${latest_size} bytes; realm DBs=$realms_desc)" "Thư mục sao lưu ghi được; bản sao lưu mới nhất '$latest_file' (${latest_size} byte; DB cụm=$realms_desc_vi)"
}

# 7. PostgreSQL availability check
check_postgres() {
  if [ "$PG_MODE" = "skip" ]; then
    add_result "postgres" "SKIP" "Skipped by --pg-mode skip." "Đã bỏ qua kiểm tra PostgreSQL bằng --pg-mode skip."
    return
  fi

  if [ "$PG_MODE" = "pg_isready" ] || { [ "$PG_MODE" = "auto" ] && command -v pg_isready >/dev/null 2>&1; }; then
    if ! command -v pg_isready >/dev/null 2>&1; then
      add_result "postgres" "FAIL" "pg_isready not found on PATH." "Không tìm thấy lệnh pg_isready trong PATH."
      return
    fi
    if pg_isready -h "$PG_HOST" -p "$PG_PORT" -t 3 >/dev/null 2>&1; then
      add_result "postgres" "PASS" "pg_isready accepting connections on ${PG_HOST}:${PG_PORT}" "pg_isready đang nhận kết nối tại ${PG_HOST}:${PG_PORT}"
    else
      add_result "postgres" "FAIL" "pg_isready failed on ${PG_HOST}:${PG_PORT}" "pg_isready kết nối thất bại tại ${PG_HOST}:${PG_PORT}"
    fi
    return
  fi

  local py_cmd=""
  py_cmd="$(find_python || true)"
  if [ -n "$py_cmd" ]; then
    if "$py_cmd" -c "import socket,sys; s=socket.create_connection((sys.argv[1],int(sys.argv[2])),3); s.close()" "$PG_HOST" "$PG_PORT" 2>/dev/null; then
      add_result "postgres" "PASS" "PostgreSQL TCP endpoint reachable on ${PG_HOST}:${PG_PORT}" "Kết nối TCP tới PostgreSQL thành công tại ${PG_HOST}:${PG_PORT}"
    else
      add_result "postgres" "FAIL" "PostgreSQL TCP endpoint unreachable on ${PG_HOST}:${PG_PORT}" "Không kết nối được TCP tới PostgreSQL tại ${PG_HOST}:${PG_PORT}"
    fi
  elif timeout 3 bash -c ">/dev/tcp/${PG_HOST}/${PG_PORT}" 2>/dev/null; then
    add_result "postgres" "PASS" "PostgreSQL TCP endpoint reachable on ${PG_HOST}:${PG_PORT}" "Kết nối TCP tới PostgreSQL thành công tại ${PG_HOST}:${PG_PORT}"
  else
    add_result "postgres" "FAIL" "PostgreSQL TCP endpoint unreachable on ${PG_HOST}:${PG_PORT}" "Không kết nối được TCP tới PostgreSQL tại ${PG_HOST}:${PG_PORT}"
  fi
}

check_ports
check_firewall
check_public_ip_dns
check_tls_cert
check_disk_space
check_backup
check_postgres

OK_JSON="true"
if [ "$HAS_FAILURE" -ne 0 ]; then
  OK_JSON="false"
fi
NOW_ISO="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
CHECKS_JOINED="$(IFS=,; echo "${CHECK_RECORDS[*]}")"
PUB_TCP_JSON="[$(split_ports "$PUBLIC_TCP_PORTS" | awk 'NR>1{printf ","} {printf "%s", $0}')]"
INT_TCP_JSON="[$(split_ports "$INTERNAL_TCP_PORTS" | awk 'NR>1{printf ","} {printf "%s", $0}')]"
EXP_DB_JSON=""
for db_item in "${RESOLVED_EXPECTED_DBS[@]}"; do
  [ -n "$EXP_DB_JSON" ] && EXP_DB_JSON="${EXP_DB_JSON},"
  EXP_DB_JSON="${EXP_DB_JSON}\"$(json_escape "$db_item")\""
done
REPORT_JSON="{\"ok\":${OK_JSON},\"os\":\"ubuntu\",\"timestampUtc\":\"${NOW_ISO}\",\"publicTcpPorts\":${PUB_TCP_JSON},\"internalTcpPorts\":${INT_TCP_JSON},\"expectedDatabases\":[${EXP_DB_JSON}],\"checks\":[${CHECKS_JOINED}]}"

if [ -n "$JSON_OUT" ]; then
  mkdir -p "$(dirname "$JSON_OUT")"
  printf '%s\n' "$REPORT_JSON" > "$JSON_OUT"
fi

if [ "$JSON_STDOUT" -eq 1 ]; then
  printf '%s\n' "$REPORT_JSON"
fi

[ "$HAS_FAILURE" -eq 0 ] || exit 1
exit 0

#!/usr/bin/env bash
# Pre-flight verification for HNMO VPS / gateway deployments on Ubuntu hosts.
# Checks TCP/UDP port bindings, UFW/iptables/nft firewall rules, strict public IPv4 + DNS A/no-AAAA,
# TLS certificate expiry and SAN/CN domain match, free disk GiB, backup writability/recency, and PostgreSQL.
# Exits 0 only when all required checks pass; exits 1 on failure; exits 2 on invalid arguments.
set -euo pipefail

DOMAIN=""
EXPECTED_IP=""
PUBLIC_TCP_PORTS="80,443,44406,45901,45902,45903,45904,45905,45906,45980"
PUBLIC_UDP_PORTS=""
INTERNAL_TCP_PORTS="8080,8095,8096,8097,55432,54406,55901,55902,55903,55904,55905,55906,55980"
INCLUDE_S9=0
INCLUDE_ARENA=0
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
PG_HOST="127.0.0.1"
PG_PORT=55432
PG_MODE="auto"
JSON_OUT=""
JSON_STDOUT=0

usage() {
  cat <<'EOF'
Usage: vps-preflight.sh [options]
  --domain <host>                  Public DNS name (verifies A, no AAAA, and TLS SAN/CN match)
  --expected-ip <ipv4>             Expected public IPv4 address
  --public-tcp-ports <csv>         Public inbound TCP ports (default S6.3 set)
  --public-udp-ports <csv>         Optional public inbound UDP ports
  --internal-tcp-ports <csv>       Internal loopback-only TCP ports
  --include-s9                     Add Season 9 ports (+100 offset)
  --include-arena                  Add Arena ports (+200 offset)
  --allow-bound-ports              Allow target ports to be listening (still fails non-loopback internal ports)
  --allow-running-pg-port          Allow PostgreSQL port to listen on loopback when checking an existing DB
  --skip-firewall                  Skip firewall inspection (when cloud security group filters externally)
  --public-ip-override <ipv4>      Override public IP lookup (for isolated/disposable testing)
  --dns-a-override <csv>           Override DNS A record result (for testing)
  --dns-aaaa-override <csv>        Override DNS AAAA record result (for testing)
  --skip-public-ip                 Skip external IPv4 discovery
  --cert-file <path>               Inspect local X.509 PEM certificate instead of dialing --tls-host
  --tls-host <host>                Host to dial for TLS check (defaults to --domain)
  --tls-port <port>                TLS port (default 443)
  --min-cert-days <days>           Minimum certificate validity remaining in days (default 14)
  --skip-tls                       Skip TLS certificate check
  --allow-self-signed-for-tests    Allow untrusted/self-signed TLS chains (disposable test fixtures only)
  --target-path <dir>              Install/storage directory for disk check (default .)
  --min-disk-gib <gib>             Minimum free disk space in GiB (default 15)
  --backup-dir <dir>               Backup directory (default <target-path>/save/backups)
  --skip-existing-backup           Check directory writability only (use before backup #1)
  --backup-max-age-hours <hours>   Maximum age of pre-deploy backup file (default 48)
  --pg-host <host>                 PostgreSQL host (default 127.0.0.1)
  --pg-port <port>                 PostgreSQL port (default 55432)
  --pg-mode <auto|pg_isready|tcp|skip>  PostgreSQL probe method (default auto)
  --json                           Print JSON report to stdout
  --json-out <file>                Write JSON report to file
EOF
}

while [ "$#" -gt 0 ]; do
  case "$1" in
    --domain) DOMAIN="${2:-}"; shift 2 ;;
    --expected-ip) EXPECTED_IP="${2:-}"; shift 2 ;;
    --public-tcp-ports) PUBLIC_TCP_PORTS="${2:-}"; shift 2 ;;
    --public-udp-ports) PUBLIC_UDP_PORTS="${2:-}"; shift 2 ;;
    --internal-tcp-ports) INTERNAL_TCP_PORTS="${2:-}"; shift 2 ;;
    --include-s9) INCLUDE_S9=1; shift ;;
    --include-arena) INCLUDE_ARENA=1; shift ;;
    --allow-bound-ports) ALLOW_BOUND_PORTS=1; shift ;;
    --allow-running-pg-port) ALLOW_RUNNING_PG_PORT=1; shift ;;
    --skip-firewall) SKIP_FIREWALL=1; shift ;;
    --public-ip-override) PUBLIC_IP_OVERRIDE="${2:-}"; shift 2 ;;
    --dns-a-override) DNS_A_OVERRIDE="${2:-}"; shift 2 ;;
    --dns-aaaa-override) DNS_AAAA_OVERRIDE="${2:-}"; shift 2 ;;
    --skip-public-ip) SKIP_PUBLIC_IP=1; shift ;;
    --cert-file) CERT_FILE="${2:-}"; shift 2 ;;
    --tls-host) TLS_HOST="${2:-}"; shift 2 ;;
    --tls-port) TLS_PORT="${2:-}"; shift 2 ;;
    --min-cert-days) MIN_CERT_DAYS="${2:-}"; shift 2 ;;
    --skip-tls) SKIP_TLS=1; shift ;;
    --allow-self-signed-for-tests) ALLOW_SELF_SIGNED_FOR_TESTS=1; shift ;;
    --target-path) TARGET_PATH="${2:-}"; shift 2 ;;
    --min-disk-gib) MIN_DISK_GIB="${2:-}"; shift 2 ;;
    --backup-dir) BACKUP_DIR="${2:-}"; shift 2 ;;
    --skip-existing-backup) SKIP_EXISTING_BACKUP=1; shift ;;
    --backup-max-age-hours) BACKUP_MAX_AGE_HOURS="${2:-}"; shift 2 ;;
    --pg-host) PG_HOST="${2:-}"; shift 2 ;;
    --pg-port) PG_PORT="${2:-}"; shift 2 ;;
    --pg-mode) PG_MODE="${2:-}"; shift 2 ;;
    --json) JSON_STDOUT=1; shift ;;
    --json-out) JSON_OUT="${2:-}"; shift 2 ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown option: $1" >&2; usage >&2; exit 2 ;;
  esac
done

case "$PG_MODE" in
  auto|pg_isready|tcp|skip) ;;
  *) echo "Invalid --pg-mode '$PG_MODE'" >&2; exit 2 ;;
esac

if [ "$INCLUDE_S9" -eq 1 ]; then
  PUBLIC_TCP_PORTS="${PUBLIC_TCP_PORTS},44506,46001,46002,46003,46004,46005,46006,46080"
  INTERNAL_TCP_PORTS="${INTERNAL_TCP_PORTS},54506,56001,56002,56003,56004,56005,56006,56080"
fi
if [ "$INCLUDE_ARENA" -eq 1 ]; then
  PUBLIC_TCP_PORTS="${PUBLIC_TCP_PORTS},44606,46101,46102,46103,46104,46105,46106,46180"
  INTERNAL_TCP_PORTS="${INTERNAL_TCP_PORTS},54606,56101,56102,56103,56104,56105,56106,56180"
fi
if ! [[ "$TLS_PORT" =~ ^[0-9]+$ ]] || [ "$TLS_PORT" -lt 1 ] || [ "$TLS_PORT" -gt 65535 ]; then
  echo "Invalid --tls-port '$TLS_PORT': expected 1..65535." >&2
  exit 2
fi
if ! [[ "$PG_PORT" =~ ^[0-9]+$ ]] || [ "$PG_PORT" -lt 1 ] || [ "$PG_PORT" -gt 65535 ]; then
  echo "Invalid --pg-port '$PG_PORT': expected 1..65535." >&2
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
  local name="$1" status="$2" detail="$3"
  if [ "$status" = "FAIL" ]; then
    HAS_FAILURE=1
  fi
  CHECK_RECORDS+=("{\"name\":\"$(json_escape "$name")\",\"status\":\"$(json_escape "$status")\",\"detail\":\"$(json_escape "$detail")\"}")
  if [ "$JSON_STDOUT" -eq 0 ]; then
    printf '[%s] %s: %s\n' "$status" "$name" "$detail"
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
  echo "Invalid --expected-ip '$EXPECTED_IP': expected strict IPv4 literal." >&2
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
    add_result "ports" "FAIL" "Internal port(s) bound non-loopback: ${exposed_int[*]}"
  elif [ "$ALLOW_BOUND_PORTS" -eq 0 ] && { [ "${#busy_pub[@]}" -gt 0 ] || [ "${#busy_int[@]}" -gt 0 ]; }; then
    add_result "ports" "FAIL" "Port(s) already in use (pass --allow-bound-ports for running stack): ${busy_pub[*]} ${busy_int[*]}"
  else
    add_result "ports" "PASS" "Verified public TCP/UDP and loopback-only internal port bindings"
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
      if [ -n "$sub_proto" ] && [ "${sub_proto,,}" != "$proto" ]; then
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
    rule_proto="${BASH_REMATCH[1],,}"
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
    states="${BASH_REMATCH[2]^^}"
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
    add_result "firewall" "SKIP" "Skipped by --skip-firewall (ensure cloud security group enforces inbound rules)."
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
      add_result "firewall" "FAIL" "UFW check failed (missing=${missing[*]:-none} denied=${denied[*]:-none} internal_exposed=${exposed[*]:-none})"
    else
      add_result "firewall" "PASS" "UFW active; required public ports allowed and internal ports not exposed"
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
        policy="${BASH_REMATCH[1]^^}"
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
      add_result "firewall" "FAIL" "iptables INPUT check failed (missing=${missing[*]:-none} denied=${denied[*]:-none} internal_exposed=${exposed[*]:-none})"
    else
      add_result "firewall" "PASS" "iptables INPUT active (policy=${policy:-$has_catchall_drop}); required public ports accepted and internal ports protected"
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
    add_result "public-ip-dns" "SKIP" "Skipped by --skip-public-ip with no --domain."
    return
  fi

  local resolved_ip="" provider="override" url body parsed
  if [ -n "$PUBLIC_IP_OVERRIDE" ]; then
    if ! resolved_ip="$(parse_strict_ipv4_body "$PUBLIC_IP_OVERRIDE")"; then
      add_result "public-ip-dns" "FAIL" "--public-ip-override '$PUBLIC_IP_OVERRIDE' is not strict IPv4."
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
      add_result "public-ip-dns" "FAIL" "All public IPv4 lookup providers failed or returned non-IPv4 content."
      return
    fi
  fi

  if [ -n "$EXPECTED_IP" ] && [ -n "$resolved_ip" ] && [ "$resolved_ip" != "$EXPECTED_IP" ]; then
    add_result "public-ip-dns" "FAIL" "Resolved public IPv4 '$resolved_ip' ($provider) != expected '$EXPECTED_IP'."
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
      add_result "public-ip-dns" "FAIL" "Domain '$DOMAIN' has no DNS A record."
      return
    fi
    if [ -n "$aaaa_records" ]; then
      add_result "public-ip-dns" "FAIL" "Domain '$DOMAIN' has AAAA record(s) ($(echo "$aaaa_records" | tr '\n' ' ')); HNMO listeners are IPv4-only."
      return
    fi
    if [ -n "$target_ip" ] && ! printf '%s\n' "$a_records" | grep -Fxq "$target_ip"; then
      add_result "public-ip-dns" "FAIL" "Domain '$DOMAIN' A record(s) do not include public IPv4 '$target_ip'."
      return
    fi
    add_result "public-ip-dns" "PASS" "Public IPv4=$target_ip ($provider); DNS '$DOMAIN' A matches and AAAA=none"
  else
    add_result "public-ip-dns" "PASS" "Public IPv4=$target_ip ($provider)"
  fi
}

cert_hostname_matches() {
  local host="$1"
  shift
  local target="${host%.}" pat suffix prefix
  target="${target,,}"
  for pat in "$@"; do
    pat="${pat%.}"
    pat="${pat,,}"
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
    add_result "tls-cert" "SKIP" "Skipped by --skip-tls."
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
  end_epoch="$(date -u -d "$not_after_str" +%s 2>/dev/null || true)"
  if [ -z "$end_epoch" ]; then
    if [ -n "$pem_tmp" ]; then rm -f "$pem_tmp"; fi
    add_result "tls-cert" "FAIL" "Failed to convert certificate expiry '$not_after_str' to timestamp."
    return
  fi

  days_left=$(( (end_epoch - now_epoch) / 86400 ))
  if [ "$days_left" -lt "$MIN_CERT_DAYS" ]; then
    if [ -n "$pem_tmp" ]; then rm -f "$pem_tmp"; fi
    add_result "tls-cert" "FAIL" "Certificate expires in ${days_left}d ($not_after_str; requires >= ${MIN_CERT_DAYS}d)."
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

  if [ -n "$DOMAIN" ] && ! cert_hostname_matches "$DOMAIN" "${names[@]}"; then
    add_result "tls-cert" "FAIL" "Certificate names [${names[*]:-none}] do not match domain '$DOMAIN'."
    return
  fi

  add_result "tls-cert" "PASS" "Valid (${days_left}d left until $not_after_str); names=[${names[*]:-none}]"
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
    add_result "disk-space" "FAIL" "Free space on '$probe' is ${avail_gib} GiB (< required ${MIN_DISK_GIB} GiB)."
  else
    add_result "disk-space" "PASS" "Free space on '$probe' is ${avail_gib} GiB (>= ${MIN_DISK_GIB} GiB)."
  fi
}

# 6. Backup directory writability + pre-deploy backup verification
check_backup() {
  if [ ! -d "$BACKUP_DIR" ]; then
    add_result "backup" "FAIL" "Backup directory does not exist: $BACKUP_DIR"
    return
  fi

  local probe_file="$BACKUP_DIR/.hnmo-preflight-$$.tmp"
  if ! printf 'ok\n' > "$probe_file" 2>/dev/null; then
    add_result "backup" "FAIL" "Backup directory is not writable: $BACKUP_DIR"
    return
  fi
  rm -f "$probe_file"

  if [ "$SKIP_EXISTING_BACKUP" -eq 1 ]; then
    add_result "backup" "PASS" "Backup directory writable ($BACKUP_DIR); existing backup check skipped (--skip-existing-backup)"
    return
  fi

  local now_epoch max_age_sec latest_file="" latest_size=0 latest_mtime=-1 f mtime size
  now_epoch="$(date -u +%s)"
  max_age_sec=$(( BACKUP_MAX_AGE_HOURS * 3600 ))
  for f in "$BACKUP_DIR"/*.zip "$BACKUP_DIR"/*.sql "$BACKUP_DIR"/*.dump "$BACKUP_DIR"/*.bak "$BACKUP_DIR"/*.tar.gz "$BACKUP_DIR"/*.tgz "$BACKUP_DIR"/*.gz; do
    [ -f "$f" ] || continue
    size="$(wc -c < "$f" | tr -d ' ')"
    [ "$size" -gt 0 ] || continue
    mtime="$(stat -c %Y "$f" 2>/dev/null || date -u -r "$f" +%s 2>/dev/null || echo 0)"
    if [ $(( now_epoch - mtime )) -le "$max_age_sec" ] && [ "$mtime" -gt "$latest_mtime" ]; then
      latest_mtime="$mtime"
      latest_file="$(basename "$f")"
      latest_size="$size"
    fi
  done

  if [ -z "$latest_file" ]; then
    add_result "backup" "FAIL" "No non-empty pre-deploy backup (.zip/.sql/.dump/.bak/.tar.gz/.tgz/.gz) newer than ${BACKUP_MAX_AGE_HOURS}h in '$BACKUP_DIR'."
  else
    add_result "backup" "PASS" "Backup directory writable; latest pre-deploy backup '$latest_file' (${latest_size} bytes)"
  fi
}

# 7. PostgreSQL availability check
check_postgres() {
  if [ "$PG_MODE" = "skip" ]; then
    add_result "postgres" "SKIP" "Skipped by --pg-mode skip."
    return
  fi

  if [ "$PG_MODE" = "pg_isready" ] || { [ "$PG_MODE" = "auto" ] && command -v pg_isready >/dev/null 2>&1; }; then
    if ! command -v pg_isready >/dev/null 2>&1; then
      add_result "postgres" "FAIL" "pg_isready not found on PATH."
      return
    fi
    if pg_isready -h "$PG_HOST" -p "$PG_PORT" -t 3 >/dev/null 2>&1; then
      add_result "postgres" "PASS" "pg_isready accepting connections on ${PG_HOST}:${PG_PORT}"
    else
      add_result "postgres" "FAIL" "pg_isready failed on ${PG_HOST}:${PG_PORT}"
    fi
    return
  fi

  if command -v python3 >/dev/null 2>&1; then
    if python3 -c "import socket,sys; s=socket.create_connection((sys.argv[1],int(sys.argv[2])),3); s.close()" "$PG_HOST" "$PG_PORT" 2>/dev/null; then
      add_result "postgres" "PASS" "PostgreSQL TCP endpoint reachable on ${PG_HOST}:${PG_PORT}"
    else
      add_result "postgres" "FAIL" "PostgreSQL TCP endpoint unreachable on ${PG_HOST}:${PG_PORT}"
    fi
  elif timeout 3 bash -c ">/dev/tcp/${PG_HOST}/${PG_PORT}" 2>/dev/null; then
    add_result "postgres" "PASS" "PostgreSQL TCP endpoint reachable on ${PG_HOST}:${PG_PORT}"
  else
    add_result "postgres" "FAIL" "PostgreSQL TCP endpoint unreachable on ${PG_HOST}:${PG_PORT}"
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
REPORT_JSON="{\"ok\":${OK_JSON},\"os\":\"ubuntu\",\"timestampUtc\":\"${NOW_ISO}\",\"checks\":[${CHECKS_JOINED}]}"

if [ -n "$JSON_OUT" ]; then
  mkdir -p "$(dirname "$JSON_OUT")"
  printf '%s\n' "$REPORT_JSON" > "$JSON_OUT"
fi

if [ "$JSON_STDOUT" -eq 1 ]; then
  printf '%s\n' "$REPORT_JSON"
fi

[ "$HAS_FAILURE" -eq 0 ] || exit 1
exit 0

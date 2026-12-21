#!/usr/bin/env python3
"""Validate HNMO Core packet capture corpus manifests, metadata, coverage, and hygiene."""

from __future__ import annotations

import argparse
import dataclasses
import datetime as dt
import ipaddress
import json
import pathlib
import re
import sys
from typing import Any

EXPECTED_REALMS = ("s6", "s9", "arena", "classic")
EXPECTED_CLIENTS = ("desktop", "web")
REQUIRED_METADATA_FIELDS = ("realm", "client", "scenario", "seed", "clockUtc", "hubOff")
DEFAULT_CAPTURE_EXTENSIONS = (".mucap", ".jsonl", ".cap", ".bin")

# Constructed dynamically so this validator file itself never embeds the restricted token.
BANNED_TOKEN = "".join(("i", "g", "c"))
BANNED_TOKEN_RE = re.compile(re.escape(BANNED_TOKEN), re.IGNORECASE)

IPV4_CANDIDATE_RE = re.compile(r"(?<![A-Za-z0-9.])(\d{1,3}(?:\.\d{1,3}){3})(?![A-Za-z0-9.])")
IPV6_BRACKET_RE = re.compile(r"\[([0-9A-Fa-f:]{2,39})\]")
IPV6_CANDIDATE_RE = re.compile(r"(?<![A-Za-z0-9:])((?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f]{0,4})(?![A-Za-z0-9:])")

WINDOWS_PATH_RE = re.compile(r"(?<![A-Za-z0-9_])[A-Za-z]:[\\/][^\s\"'`<>|;,]+")
UNIX_HOME_PATH_RE = re.compile(
    r"(?:^|[\s\"'=:(])(/(?:Users|home|root|var/lib|opt|mnt/[a-z]|private/var)/[^\s\"'`<>|;,]+)"
)
UNC_PATH_RE = re.compile(r"\\\\[A-Za-z0-9._-]+\\[A-Za-z0-9._$-]+")

SECRET_KV_RE = re.compile(
    r"""(?ix)
    (?:"?\b(?:
        password|passwd|pwd|
        secret|
        token|
        api[-_]?key|
        access[-_]?token|
        auth[-_]?token|
        refresh[-_]?token|
        client[-_]?secret|
        private[-_]?key|
        signing[-_]?key|
        publish[-_]?key|
        connection[-_]?string
    )\b"?)
    \s*[:=]\s*
    "?([^\s",;}\]]+)"?
    """
)
BEARER_RE = re.compile(r"\bbearer\s+([A-Za-z0-9\-._~+/]+=*)", re.IGNORECASE)
PRIVATE_KEY_BLOCK_RE = re.compile(r"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----")
TOKEN_PREFIX_RE = re.compile(
    r"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}"
    r"|\bgithub_pat_[A-Za-z0-9_]{20,}"
    r"|\bsk-[A-Za-z0-9]{20,}"
    r"|\bAKIA[0-9A-Z]{16}\b"
    r"|\beyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}"
)
URL_CREDS_RE = re.compile(r"\b[a-z][a-z0-9+.-]*://[^/\s:@]+:[^/\s:@]+@[^\s/]+", re.IGNORECASE)
PRINTABLE_ASCII_RE = re.compile(rb"[\x20-\x7e]{4,}")
HEX_BYTE_RE = re.compile(r"^[0-9A-Fa-f]{2}$")

SAFE_SECRET_PLACEHOLDERS = frozenset({
    "",
    "<redacted>",
    "[redacted]",
    "redacted",
    "null",
    "none",
    "***",
})


@dataclasses.dataclass
class ValidationResult:
    """Aggregated validation diagnostics and coverage stats."""

    errors: list[str] = dataclasses.field(default_factory=list)
    warnings: list[str] = dataclasses.field(default_factory=list)
    required_count: int = 0
    covered_count: int = 0
    missing_triples: list[tuple[str, str, str]] = dataclasses.field(default_factory=list)
    coverage_by_realm: dict[str, dict[str, int]] = dataclasses.field(default_factory=dict)
    coverage_by_client: dict[str, dict[str, int]] = dataclasses.field(default_factory=dict)
    recording_count: int = 0

    @property
    def ok(self) -> bool:
        return not self.errors

    def to_dict(self) -> dict[str, Any]:
        return {
            "ok": self.ok,
            "errors": self.errors,
            "warnings": self.warnings,
            "recordingCount": self.recording_count,
            "requiredCount": self.required_count,
            "coveredCount": self.covered_count,
            "missingTriples": [
                {"realm": r, "client": c, "scenario": s} for r, c, s in self.missing_triples
            ],
            "coverageByRealm": self.coverage_by_realm,
            "coverageByClient": self.coverage_by_client,
        }


def load_json_file(path: pathlib.Path) -> Any:
    with path.open("r", encoding="utf-8") as handle:
        return json.load(handle)


def validate_manifest(manifest: Any) -> list[str]:
    """Validate manifest structure, realm/client matrices, and N/A justification rules."""
    errors: list[str] = []
    if not isinstance(manifest, dict):
        return ["Manifest root must be a JSON object."]

    realms = manifest.get("realms")
    if not isinstance(realms, dict):
        errors.append("Manifest 'realms' must be an object.")
        return errors

    missing_realms = [r for r in EXPECTED_REALMS if r not in realms]
    extra_realms = [r for r in realms if r not in EXPECTED_REALMS]
    if missing_realms:
        errors.append(f"Manifest is missing required realm(s): {', '.join(missing_realms)}.")
    if extra_realms:
        errors.append(f"Manifest has unexpected realm(s): {', '.join(extra_realms)}.")

    clients = manifest.get("clients")
    if not isinstance(clients, list) or tuple(clients) != EXPECTED_CLIENTS:
        errors.append(
            f"Manifest 'clients' must be {list(EXPECTED_CLIENTS)}, got {clients!r}."
        )

    req_meta = manifest.get("requiredMetadata")
    if not isinstance(req_meta, list):
        errors.append("Manifest 'requiredMetadata' must be a list.")
    else:
        missing_meta = [k for k in REQUIRED_METADATA_FIELDS if k not in req_meta]
        if missing_meta:
            errors.append(
                f"Manifest 'requiredMetadata' is missing key(s): {', '.join(missing_meta)}."
            )

    policy = manifest.get("capturePolicy")
    if not isinstance(policy, dict) or policy.get("requireHubOff") is not True:
        errors.append("Manifest 'capturePolicy.requireHubOff' must be true.")

    scenarios = manifest.get("scenarios")
    if not isinstance(scenarios, list) or not scenarios:
        errors.append("Manifest 'scenarios' must be a non-empty list.")
        return errors

    seen_ids: set[str] = set()
    for index, entry in enumerate(scenarios):
        if not isinstance(entry, dict):
            errors.append(f"Scenario index {index} must be an object.")
            continue

        scenario_id = entry.get("id")
        if not isinstance(scenario_id, str) or not re.fullmatch(r"[a-z0-9_]+", scenario_id):
            errors.append(f"Scenario index {index} has invalid id: {scenario_id!r}.")
            continue

        if scenario_id in seen_ids:
            errors.append(f"Duplicate scenario id: '{scenario_id}'.")
            continue
        seen_ids.add(scenario_id)

        for field in ("category", "title", "description"):
            val = entry.get(field)
            if not isinstance(val, str) or not val.strip():
                errors.append(f"Scenario '{scenario_id}' missing non-empty '{field}'.")

        realm_map = entry.get("realms")
        if not isinstance(realm_map, dict):
            errors.append(f"Scenario '{scenario_id}' must define a 'realms' object.")
            continue

        for realm in EXPECTED_REALMS:
            if realm not in realm_map:
                errors.append(f"Scenario '{scenario_id}' missing realm entry '{realm}'.")
                continue

            spec = realm_map[realm]
            if not isinstance(spec, dict):
                errors.append(f"Scenario '{scenario_id}' realm '{realm}' must be an object.")
                continue

            status = spec.get("status")
            spec_clients = spec.get("clients")
            if status == "required":
                if (
                    not isinstance(spec_clients, list)
                    or not spec_clients
                    or any(c not in EXPECTED_CLIENTS for c in spec_clients)
                ):
                    errors.append(
                        f"Scenario '{scenario_id}' realm '{realm}' status='required' must list valid clients."
                    )
            elif status == "na":
                reason = spec.get("reason")
                if not isinstance(reason, str) or not reason.strip():
                    errors.append(
                        f"Scenario '{scenario_id}' realm '{realm}' status='na' requires a non-empty 'reason'."
                    )
                if spec_clients not in ([], None):
                    errors.append(
                        f"Scenario '{scenario_id}' realm '{realm}' status='na' must have empty 'clients'."
                    )
            else:
                errors.append(
                    f"Scenario '{scenario_id}' realm '{realm}' has invalid status: {status!r}."
                )

    # Guardrail: Castle Siege must remain s6/s9 required and arena/classic explicitly N/A.
    if "castle_siege" not in seen_ids:
        errors.append("Manifest must include scenario 'castle_siege'.")
    else:
        siege = next(s for s in scenarios if isinstance(s, dict) and s.get("id") == "castle_siege")
        siege_realms = siege.get("realms", {})
        for realm in ("s6", "s9"):
            if siege_realms.get(realm, {}).get("status") != "required":
                errors.append(f"Scenario 'castle_siege' must be 'required' for realm '{realm}'.")
        for realm in ("arena", "classic"):
            spec = siege_realms.get(realm, {})
            if spec.get("status") != "na" or not str(spec.get("reason", "")).strip():
                errors.append(
                    f"Scenario 'castle_siege' must be 'na' with a non-empty reason for realm '{realm}'."
                )

    return errors


def _parse_utc_timestamp(value: Any) -> bool:
    if not isinstance(value, str) or not value.strip():
        return False
    text = value.strip()
    if text.endswith("Z"):
        iso = text[:-1] + "+00:00"
    elif text.endswith("+00:00") or text.endswith("-00:00"):
        iso = text
    else:
        return False
    try:
        parsed = dt.datetime.fromisoformat(iso)
    except ValueError:
        return False
    return parsed.tzinfo is not None and parsed.utcoffset() == dt.timedelta(0)


def _is_safe_placeholder(value: str) -> bool:
    return value.strip().lower() in SAFE_SECRET_PLACEHOLDERS


def scan_text_for_forbidden_content(text: str, source_label: str) -> list[str]:
    """Scan text for banned tokens, non-loopback IPs, secrets/tokens, and local paths."""
    findings: list[str] = []

    if BANNED_TOKEN_RE.search(text):
        findings.append(f"{source_label}: contains banned 3-letter token.")

    for match in IPV4_CANDIDATE_RE.finditer(text):
        candidate = match.group(1)
        try:
            addr = ipaddress.IPv4Address(candidate)
        except ValueError:
            continue
        if not addr.is_loopback:
            findings.append(f"{source_label}: contains non-loopback IPv4 address.")
            break

    ipv6_seen_bad = False
    for pattern in (IPV6_BRACKET_RE, IPV6_CANDIDATE_RE):
        if ipv6_seen_bad:
            break
        for match in pattern.finditer(text):
            candidate = match.group(1)
            if "::" not in candidate and candidate.count(":") < 3:
                continue
            try:
                addr = ipaddress.IPv6Address(candidate)
            except ValueError:
                continue
            if not addr.is_loopback:
                findings.append(f"{source_label}: contains non-loopback IPv6 address.")
                ipv6_seen_bad = True
                break

    if PRIVATE_KEY_BLOCK_RE.search(text):
        findings.append(f"{source_label}: contains private key PEM block.")

    if TOKEN_PREFIX_RE.search(text):
        findings.append(f"{source_label}: contains token/API-key signature pattern.")

    if URL_CREDS_RE.search(text):
        findings.append(f"{source_label}: contains URL with embedded credentials.")

    for match in BEARER_RE.finditer(text):
        val = match.group(1)
        if not _is_safe_placeholder(val):
            findings.append(f"{source_label}: contains bearer token pattern.")
            break

    for match in SECRET_KV_RE.finditer(text):
        val = match.group(1)
        if not _is_safe_placeholder(val):
            findings.append(f"{source_label}: contains password/secret/token/key value pattern.")
            break

    if WINDOWS_PATH_RE.search(text) or UNC_PATH_RE.search(text):
        findings.append(f"{source_label}: contains local Windows/UNC path.")
    elif UNIX_HOME_PATH_RE.search(text):
        findings.append(f"{source_label}: contains local Unix path.")

    return findings


def _validate_mucap_and_decode_ascii(path: pathlib.Path, source_label: str) -> tuple[list[str], str]:
    errors: list[str] = []
    ascii_chunks: list[str] = []
    try:
        raw = path.read_text(encoding="utf-8", errors="strict")
    except UnicodeDecodeError:
        errors.append(f"{source_label}: .mucap file must be valid UTF-8 text.")
        return errors, ""

    lines = [line.strip() for line in raw.splitlines() if line.strip()]
    if not lines:
        errors.append(f"{source_label}: .mucap file is empty.")
        return errors, ""

    # Line 1 is the session start timestamp header; scan it too.
    ascii_chunks.append(lines[0])
    packet_lines = lines[1:]
    if not packet_lines:
        errors.append(f"{source_label}: .mucap file contains no packet rows.")
        return errors, "\n".join(ascii_chunks)

    for line_no, line in enumerate(packet_lines, start=2):
        parts = line.split(";")
        if len(parts) < 4:
            errors.append(f"{source_label}:{line_no}: malformed .mucap row (expected >= 4 fields).")
            continue

        ticks_str, to_server_str, size_str, hex_str = parts[:4]
        if not re.fullmatch(r"-?\d+", ticks_str):
            errors.append(f"{source_label}:{line_no}: invalid ticks value.")
        if to_server_str not in ("True", "False", "true", "false"):
            errors.append(f"{source_label}:{line_no}: invalid direction flag.")
        try:
            declared_size = int(size_str)
            if declared_size < 1:
                raise ValueError
        except ValueError:
            errors.append(f"{source_label}:{line_no}: invalid packet size.")
            continue

        hex_tokens = [tok for tok in hex_str.split(" ") if tok]
        if len(hex_tokens) != declared_size or any(not HEX_BYTE_RE.fullmatch(tok) for tok in hex_tokens):
            errors.append(f"{source_label}:{line_no}: packet hex bytes do not match declared size.")
            continue

        if len(parts) >= 5 and parts[4] and not re.fullmatch(r"\d+", parts[4]):
            errors.append(f"{source_label}:{line_no}: invalid sequence number.")

        payload = bytes(int(tok, 16) for tok in hex_tokens)
        for run in PRINTABLE_ASCII_RE.findall(payload):
            ascii_chunks.append(run.decode("ascii"))

    return errors, "\n".join(ascii_chunks)


def _scan_file(path: pathlib.Path, source_label: str) -> list[str]:
    errors: list[str] = []
    if path.suffix.lower() == ".mucap":
        mucap_errors, decoded = _validate_mucap_and_decode_ascii(path, source_label)
        errors.extend(mucap_errors)
        if decoded:
            errors.extend(scan_text_for_forbidden_content(decoded, f"{source_label} (decoded payload)"))
        return errors

    raw_bytes = path.read_bytes()
    try:
        text = raw_bytes.decode("utf-8")
        errors.extend(scan_text_for_forbidden_content(text, source_label))
    except UnicodeDecodeError:
        ascii_runs = "\n".join(m.decode("ascii") for m in PRINTABLE_ASCII_RE.findall(raw_bytes))
        if ascii_runs:
            errors.extend(scan_text_for_forbidden_content(ascii_runs, f"{source_label} (ascii runs)"))
    return errors


def _build_required_triples(manifest: dict[str, Any]) -> tuple[
    set[tuple[str, str, str]],
    dict[str, set[str]],
]:
    required: set[tuple[str, str, str]] = set()
    scenario_realms: dict[str, set[str]] = {}
    for entry in manifest["scenarios"]:
        scenario_id = entry["id"]
        allowed: set[str] = set()
        for realm, spec in entry["realms"].items():
            if spec["status"] == "required":
                allowed.add(realm)
                for client in spec["clients"]:
                    required.add((realm, client, scenario_id))
        scenario_realms[scenario_id] = allowed
    return required, scenario_realms


def _discover_recording_dirs(corpus_root: pathlib.Path) -> list[pathlib.Path]:
    dirs: list[pathlib.Path] = []
    for meta_path in sorted(corpus_root.rglob("metadata.json")):
        if meta_path.is_file():
            dirs.append(meta_path.parent)
    return dirs


def validate_corpus(
    corpus_root: pathlib.Path,
    manifest: dict[str, Any],
    *,
    strict_coverage: bool = True,
) -> ValidationResult:
    """Validate all recordings in corpus_root against manifest and hygiene policies."""
    result = ValidationResult()
    manifest_errors = validate_manifest(manifest)
    if manifest_errors:
        result.errors.extend(manifest_errors)
        return result

    required_triples, scenario_realms = _build_required_triples(manifest)
    capture_exts = tuple(
        ext.lower() for ext in manifest.get("captureExtensions", DEFAULT_CAPTURE_EXTENSIONS)
    )

    if not corpus_root.exists() or not corpus_root.is_dir():
        result.errors.append(f"Corpus directory does not exist: {corpus_root.name}")
        return result

    # Scan manifest file content itself? Caller scans manifest via --check-manifest-only; here scan corpus files.
    recording_dirs = _discover_recording_dirs(corpus_root)
    if not recording_dirs:
        result.errors.append("No recording directories containing metadata.json were found.")

    covered_triples: set[tuple[str, str, str]] = set()
    seen_files: set[pathlib.Path] = set()

    for rec_dir in recording_dirs:
        rel_dir = rec_dir.relative_to(corpus_root).as_posix()
        result.recording_count += 1
        result.errors.extend(scan_text_for_forbidden_content(rel_dir, f"path '{rel_dir}'"))

        meta_path = rec_dir / "metadata.json"
        seen_files.add(meta_path.resolve())
        try:
            meta_raw = meta_path.read_text(encoding="utf-8")
        except (OSError, UnicodeDecodeError) as exc:
            result.errors.append(f"{rel_dir}/metadata.json: unable to read UTF-8 JSON ({type(exc).__name__}).")
            continue

        result.errors.extend(scan_text_for_forbidden_content(meta_raw, f"{rel_dir}/metadata.json"))
        try:
            meta = json.loads(meta_raw)
        except json.JSONDecodeError as exc:
            result.errors.append(f"{rel_dir}/metadata.json: invalid JSON ({exc.msg}).")
            continue

        if not isinstance(meta, dict):
            result.errors.append(f"{rel_dir}/metadata.json: root must be a JSON object.")
            continue

        for key in REQUIRED_METADATA_FIELDS:
            if key not in meta:
                result.errors.append(f"{rel_dir}/metadata.json: missing required field '{key}'.")

        realm = meta.get("realm")
        client = meta.get("client")
        scenario = meta.get("scenario")
        seed = meta.get("seed")
        clock_utc = meta.get("clockUtc")
        hub_off = meta.get("hubOff")

        valid_triple = True
        if realm not in EXPECTED_REALMS:
            result.errors.append(
                f"{rel_dir}/metadata.json: invalid realm {realm!r} (expected one of {', '.join(EXPECTED_REALMS)})."
            )
            valid_triple = False
        if client not in EXPECTED_CLIENTS:
            result.errors.append(
                f"{rel_dir}/metadata.json: invalid client {client!r} (expected one of {', '.join(EXPECTED_CLIENTS)})."
            )
            valid_triple = False
        if not isinstance(scenario, str) or scenario not in scenario_realms:
            result.errors.append(f"{rel_dir}/metadata.json: unknown scenario {scenario!r}.")
            valid_triple = False
        elif valid_triple and realm not in scenario_realms[scenario]:
            result.errors.append(
                f"{rel_dir}/metadata.json: scenario '{scenario}' is N/A for realm '{realm}'."
            )
            valid_triple = False

        # Reject bools explicitly because isinstance(True, int) is True in Python.
        seed_valid = (
            (isinstance(seed, int) and not isinstance(seed, bool))
            or (isinstance(seed, str) and bool(seed.strip()))
        )
        if "seed" in meta and not seed_valid:
            result.errors.append(f"{rel_dir}/metadata.json: 'seed' must be an integer or non-empty string.")

        if "clockUtc" in meta and not _parse_utc_timestamp(clock_utc):
            result.errors.append(
                f"{rel_dir}/metadata.json: 'clockUtc' must be an ISO-8601 UTC timestamp ending in 'Z' or '+00:00'."
            )

        if "hubOff" in meta and not (isinstance(hub_off, bool) and hub_off is True):
            result.errors.append(
                f"{rel_dir}/metadata.json: 'hubOff' must be strictly boolean true."
            )

        capture_files: list[pathlib.Path] = []
        for child in sorted(rec_dir.rglob("*")):
            if not child.is_file():
                continue
            rel_file = child.relative_to(corpus_root).as_posix()
            result.errors.extend(scan_text_for_forbidden_content(rel_file, f"path '{rel_file}'"))
            resolved = child.resolve()
            if resolved != meta_path.resolve():
                seen_files.add(resolved)
                result.errors.extend(_scan_file(child, rel_file))
            if child.suffix.lower() in capture_exts:
                capture_files.append(child)

        if not capture_files:
            result.errors.append(
                f"{rel_dir}: missing capture file (expected one of {', '.join(capture_exts)})."
            )

        if valid_triple and realm in EXPECTED_REALMS and client in EXPECTED_CLIENTS and isinstance(scenario, str):
            triple = (realm, client, scenario)
            if triple in covered_triples:
                result.warnings.append(
                    f"{rel_dir}: duplicate recording for ({realm}, {client}, {scenario})."
                )
            covered_triples.add(triple)

    # Also scan any stray files outside recording directories.
    for stray in sorted(corpus_root.rglob("*")):
        if not stray.is_file():
            continue
        if stray.resolve() in seen_files:
            continue
        rel_stray = stray.relative_to(corpus_root).as_posix()
        result.errors.extend(scan_text_for_forbidden_content(rel_stray, f"path '{rel_stray}'"))
        result.errors.extend(_scan_file(stray, rel_stray))

    missing = sorted(required_triples - covered_triples)
    result.required_count = len(required_triples)
    result.covered_count = len(required_triples & covered_triples)
    result.missing_triples = missing

    for realm in EXPECTED_REALMS:
        req_r = sum(1 for r, _, _ in required_triples if r == realm)
        cov_r = sum(1 for r, _, _ in (required_triples & covered_triples) if r == realm)
        result.coverage_by_realm[realm] = {"covered": cov_r, "required": req_r}

    for client in EXPECTED_CLIENTS:
        req_c = sum(1 for _, c, _ in required_triples if c == client)
        cov_c = sum(1 for _, c, _ in (required_triples & covered_triples) if c == client)
        result.coverage_by_client[client] = {"covered": cov_c, "required": req_c}

    if missing and strict_coverage:
        preview = ", ".join(f"{r}/{c}/{s}" for r, c, s in missing[:10])
        suffix = f" (+{len(missing) - 10} more)" if len(missing) > 10 else ""
        result.errors.append(
            f"Coverage gap: missing {len(missing)} required recording(s): {preview}{suffix}."
        )

    return result


def _default_manifest_path() -> pathlib.Path:
    return pathlib.Path(__file__).resolve().parent / "corpus-manifest.json"


def _print_human_summary(result: ValidationResult, *, allow_partial: bool) -> None:
    print(
        f"Recordings: {result.recording_count} | Coverage: {result.covered_count}/{result.required_count}"
    )
    if result.coverage_by_realm:
        realm_parts = [
            f"{realm}={stats['covered']}/{stats['required']}"
            for realm, stats in result.coverage_by_realm.items()
        ]
        print("By realm:  " + "  ".join(realm_parts))
    if result.coverage_by_client:
        client_parts = [
            f"{client}={stats['covered']}/{stats['required']}"
            for client, stats in result.coverage_by_client.items()
        ]
        print("By client: " + "  ".join(client_parts))
    if result.missing_triples and allow_partial:
        print(f"Missing ({len(result.missing_triples)}):")
        for realm, client, scenario in result.missing_triples:
            print(f"  - {realm}/{client}/{scenario}")
    for warning in result.warnings:
        print(f"WARNING: {warning}")
    for error in result.errors:
        print(f"ERROR: {error}")


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description="Validate HNMO Core packet capture corpus manifests and recordings."
    )
    parser.add_argument(
        "--manifest",
        type=pathlib.Path,
        default=_default_manifest_path(),
        help="Path to corpus-manifest.json (defaults to alongside this script).",
    )
    parser.add_argument(
        "--check-manifest-only",
        action="store_true",
        help="Validate only the manifest schema and hygiene, without scanning a corpus directory.",
    )
    parser.add_argument(
        "--corpus",
        type=pathlib.Path,
        help="Path to the private corpus root directory (e.g. HNMspare core-corpus/).",
    )
    parser.add_argument(
        "--allow-partial",
        action="store_true",
        help="Report missing coverage triples without failing exit code.",
    )
    parser.add_argument(
        "--json",
        action="store_true",
        help="Emit validation report as JSON.",
    )
    args = parser.parse_args(argv)

    if not args.check_manifest_only and args.corpus is None:
        parser.error("Either --check-manifest-only or --corpus PATH is required.")

    try:
        manifest_text = args.manifest.read_text(encoding="utf-8")
        manifest = json.loads(manifest_text)
    except (OSError, UnicodeDecodeError, json.JSONDecodeError) as exc:
        print(f"ERROR: Unable to load manifest '{args.manifest.name}': {exc}", file=sys.stderr)
        return 2

    if args.check_manifest_only:
        errors = validate_manifest(manifest)
        errors.extend(scan_text_for_forbidden_content(manifest_text, args.manifest.name))
        required_triples, _ = _build_required_triples(manifest) if not errors else (set(), {})
        if args.json:
            print(
                json.dumps(
                    {
                        "ok": not errors,
                        "errors": errors,
                        "scenarioCount": len(manifest.get("scenarios", []))
                        if isinstance(manifest, dict)
                        else 0,
                        "requiredTriples": len(required_triples),
                    },
                    indent=2,
                )
            )
        elif errors:
            for error in errors:
                print(f"ERROR: {error}")
        else:
            print(
                f"Manifest OK: {len(manifest['scenarios'])} scenarios, "
                f"{len(EXPECTED_REALMS)} realms, {len(EXPECTED_CLIENTS)} clients, "
                f"{len(required_triples)} required recordings."
            )
        return 0 if not errors else 1

    result = validate_corpus(
        args.corpus,
        manifest,
        strict_coverage=not args.allow_partial,
    )
    if args.json:
        print(json.dumps(result.to_dict(), indent=2))
    else:
        _print_human_summary(result, allow_partial=args.allow_partial)
    return 0 if result.ok else 1


if __name__ == "__main__":
    raise SystemExit(main())

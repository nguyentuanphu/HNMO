#!/usr/bin/env python3
"""Pre-flight checker for macOS Dual-Arch (arm64/x64) .dmg signing, notarization, and write-once R2 layout (1.1.1 / 1.2)."""
from __future__ import annotations

import re
import xml.etree.ElementTree as ET
from dataclasses import dataclass
from typing import Iterable

ALLOWED_ARCHES = frozenset({"arm64", "x64"})
EXPECTED_BUNDLE_NAME = "HNMO Launcher"
FORBIDDEN_BUNDLE_NAMES = frozenset({"Avalonia Application"})
REQUIRED_ENTITLEMENTS = frozenset({"com.apple.security.network.client"})
FORBIDDEN_ENTITLEMENTS = frozenset({
    "com.apple.security.get-task-allow",
    "com.apple.security.cs.disable-library-validation",
})
EXPECTED_SIGNING_ORDER = ("dylib", "framework", "HNMO.app", "HNMO Launcher.app", "dmg")
VERSION_RE = re.compile(r"^\d+\.\d+\.\d+$")
GITHUB_URL_RE = re.compile(r"https?://(?:www\.)?github\.com", re.IGNORECASE)


@dataclass(frozen=True)
class MacOsPreflightInput:
    version: str
    arch: str
    bundle_name: str
    high_resolution_capable: bool
    entitlements_plist_xml: str
    signing_order: tuple[str, ...]
    uses_runtime_and_timestamp: bool
    r2_object_path: str
    existing_r2_paths: frozenset[str]
    ui_strings: tuple[str, ...]


@dataclass(frozen=True)
class MacOsPreflightResult:
    ok: bool
    errors: tuple[str, ...]


def parse_plist_entitlements(xml_text: str) -> dict[str, bool]:
    """Parses a minimal Apple entitlements XML plist dict into boolean key/value pairs."""
    root = ET.fromstring(xml_text)
    plist_dict = root.find("dict")
    if plist_dict is None:
        raise ValueError("Missing <dict> root in entitlements plist.")
    children = list(plist_dict)
    result: dict[str, bool] = {}
    i = 0
    while i < len(children):
        if children[i].tag != "key" or i + 1 >= len(children):
            raise ValueError("Malformed <key>/<value> pair in entitlements plist.")
        key = (children[i].text or "").strip()
        val_tag = children[i + 1].tag
        if val_tag not in ("true", "false"):
            raise ValueError(f"Entitlement '{key}' must be boolean <true/> or <false/>.")
        result[key] = val_tag == "true"
        i += 2
    return result


def validate_preflight(inp: MacOsPreflightInput) -> MacOsPreflightResult:
    """Runs fail-closed macOS dual-arch .dmg signing & notarization pre-flight checks."""
    errors: list[str] = []

    if not VERSION_RE.match(inp.version):
        errors.append(f"Invalid version '{inp.version}' (expected X.Y.Z).")

    if inp.arch not in ALLOWED_ARCHES:
        errors.append(f"Unsupported macOS arch '{inp.arch}' (expected arm64 or x64).")

    if inp.bundle_name in FORBIDDEN_BUNDLE_NAMES or inp.bundle_name != EXPECTED_BUNDLE_NAME:
        errors.append(f"Bundle name must be '{EXPECTED_BUNDLE_NAME}', got '{inp.bundle_name}'.")

    if not inp.high_resolution_capable:
        errors.append("NSHighResolutionCapable must be true for Retina rendering.")

    try:
        ents = parse_plist_entitlements(inp.entitlements_plist_xml)
        for req in REQUIRED_ENTITLEMENTS:
            if not ents.get(req, False):
                errors.append(f"Missing required entitlement '{req}'.")
        for forb in FORBIDDEN_ENTITLEMENTS:
            if ents.get(forb, False):
                errors.append(f"Forbidden entitlement '{forb}' enabled.")
    except (ET.ParseError, ValueError) as exc:
        errors.append(f"Invalid entitlements plist: {exc}")

    if tuple(inp.signing_order) != EXPECTED_SIGNING_ORDER:
        errors.append(
            f"Signing order must be strictly inside-out {EXPECTED_SIGNING_ORDER}, got {tuple(inp.signing_order)}."
        )

    if not inp.uses_runtime_and_timestamp:
        errors.append("codesign MUST pass --options runtime --timestamp.")

    expected_r2 = f"releases/{inp.version}/macos/HNMO-{inp.version}-macos-{inp.arch}.dmg"
    if inp.r2_object_path != expected_r2:
        errors.append(f"R2 path must be write-once '{expected_r2}', got '{inp.r2_object_path}'.")
    elif inp.r2_object_path in inp.existing_r2_paths:
        errors.append(f"Write-once R2 violation: '{inp.r2_object_path}' already exists.")

    for text in inp.ui_strings:
        if GITHUB_URL_RE.search(text):
            errors.append("UI strings must contain zero GitHub links.")
            break

    return MacOsPreflightResult(ok=len(errors) == 0, errors=tuple(errors))

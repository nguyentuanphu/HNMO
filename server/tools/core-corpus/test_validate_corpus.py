"""Unit tests for the HNMO Core packet capture corpus manifest and validator."""

from __future__ import annotations

import copy
import json
import pathlib
import subprocess
import sys
import tempfile
import unittest

TOOLS_DIR = pathlib.Path(__file__).resolve().parent
if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

import validate_corpus as vc  # noqa: E402


MANIFEST_PATH = TOOLS_DIR / "corpus-manifest.json"
VALIDATOR_PATH = TOOLS_DIR / "validate_corpus.py"


def _hex_bytes(payload: bytes) -> str:
    return " ".join(f"{byte:02X}" for byte in payload)


def _write_mucap(path: pathlib.Path, packets: list[tuple[bool, bytes]] | None = None) -> None:
    rows = ["2026-01-01T00:00:00.0000000Z"]
    items = packets if packets is not None else [
        (True, bytes([0xC1, 0x04, 0xF3, 0x00])),
        (False, bytes([0xC1, 0x04, 0xF3, 0x01])),
    ]
    for idx, (to_server, raw) in enumerate(items, start=1):
        rows.append(f"{idx * 10000};{to_server};{len(raw)};{_hex_bytes(raw)};{idx}")
    path.write_text("\n".join(rows) + "\n", encoding="utf-8")


def _write_recording(
    root: pathlib.Path,
    realm: str,
    client: str,
    scenario: str,
    *,
    meta_overrides: dict | None = None,
    drop_meta_keys: tuple[str, ...] = (),
    packets: list[tuple[bool, bytes]] | None = None,
    include_capture: bool = True,
) -> pathlib.Path:
    rec_dir = root / realm / client / scenario
    rec_dir.mkdir(parents=True, exist_ok=True)
    meta = {
        "realm": realm,
        "client": client,
        "scenario": scenario,
        "seed": 42,
        "clockUtc": "2026-01-01T00:00:00Z",
        "hubOff": True,
        "remoteEndPoint": "127.0.0.1",
        "accountAlias": "qa_synthetic_01",
    }
    for key in drop_meta_keys:
        meta.pop(key, None)
    if meta_overrides:
        meta.update(meta_overrides)
    (rec_dir / "metadata.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    if include_capture:
        _write_mucap(rec_dir / "part-000.mucap", packets=packets)
    return rec_dir


def _build_full_synthetic_corpus(root: pathlib.Path, manifest: dict) -> list[tuple[str, str, str]]:
    created: list[tuple[str, str, str]] = []
    for entry in manifest["scenarios"]:
        scenario_id = entry["id"]
        for realm, spec in entry["realms"].items():
            if spec["status"] != "required":
                continue
            for client in spec["clients"]:
                _write_recording(root, realm, client, scenario_id)
                created.append((realm, client, scenario_id))
    return created


class CorpusManifestAndValidatorTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.manifest_text = MANIFEST_PATH.read_text(encoding="utf-8")
        cls.manifest = json.loads(cls.manifest_text)

    def test_repo_manifest_integrity_and_hygiene(self) -> None:
        self.assertEqual(vc.validate_manifest(self.manifest), [])
        self.assertEqual(
            vc.scan_text_for_forbidden_content(self.manifest_text, "corpus-manifest.json"),
            [],
        )
        self.assertEqual(set(self.manifest["realms"].keys()), {"s6", "s9", "arena", "classic"})
        self.assertEqual(self.manifest["clients"], ["desktop", "web"])

        by_id = {entry["id"]: entry for entry in self.manifest["scenarios"]}

        # Core plan scenarios must exist.
        expected_ids = {
            "login",
            "character_create",
            "character_delete",
            "walk",
            "fight",
            "skills_dark_wizard",
            "skills_dark_knight",
            "skills_fairy_elf",
            "skills_magic_gladiator",
            "skills_dark_lord",
            "skills_summoner",
            "skills_rage_fighter",
            "skills_master_tree",
            "item_pick",
            "item_drop",
            "item_move",
            "item_upgrade",
            "item_mix",
            "trade",
            "party",
            "guild",
            "chat_and_commands",
            "vault",
            "npc_shop",
            "quests_class_change",
            "event_blood_castle",
            "event_devil_square",
            "event_chaos_castle",
            "event_illusion_temple",
            "event_s6_extras",
            "event_s9_acheron_guardian",
            "event_s9_arca_battle",
            "event_s9_chaos_castle_survival",
            "event_s9_tormented_square",
            "event_arena_ranked_duel",
            "event_arena_team_battle",
            "event_arena_battle_royale",
            "event_arena_guild_war",
            "arena_rules_refusal",
            "castle_siege",
            "disconnect_relog",
        }
        self.assertTrue(expected_ids.issubset(by_id.keys()))

        # Castle Siege is s6/s9 only; arena/classic must be explicitly N/A with reason.
        siege = by_id["castle_siege"]["realms"]
        self.assertEqual(siege["s6"]["status"], "required")
        self.assertEqual(siege["s9"]["status"], "required")
        for na_realm in ("arena", "classic"):
            self.assertEqual(siege[na_realm]["status"], "na")
            self.assertTrue(siege[na_realm]["reason"].strip())

        # Classic excludes DL, SUM, RF and master tree.
        for excluded in ("skills_dark_lord", "skills_summoner", "skills_rage_fighter", "skills_master_tree"):
            classic_spec = by_id[excluded]["realms"]["classic"]
            self.assertEqual(classic_spec["status"], "na")
            self.assertTrue(classic_spec["reason"].strip())

        # Arena excludes non-Arena economy actions and marks them N/A with reasons.
        for excluded in ("item_pick", "item_drop", "item_upgrade", "item_mix", "trade", "vault", "npc_shop", "quests_class_change"):
            arena_spec = by_id[excluded]["realms"]["arena"]
            self.assertEqual(arena_spec["status"], "na")
            self.assertTrue(arena_spec["reason"].strip())

        # Every N/A cell across the entire matrix must state a reason.
        for entry in self.manifest["scenarios"]:
            for realm, spec in entry["realms"].items():
                if spec["status"] == "na":
                    self.assertTrue(
                        spec.get("reason", "").strip(),
                        f"Missing reason for {entry['id']}/{realm}",
                    )

    def test_manifest_rejects_castle_siege_without_na_reason(self) -> None:
        broken = copy.deepcopy(self.manifest)
        for entry in broken["scenarios"]:
            if entry["id"] == "castle_siege":
                entry["realms"]["classic"]["reason"] = "   "
        errors = vc.validate_manifest(broken)
        self.assertTrue(any("castle_siege" in err and "classic" in err for err in errors))

    def test_valid_synthetic_corpus_passes_full_coverage(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            created = _build_full_synthetic_corpus(root, self.manifest)
            result = vc.validate_corpus(root, self.manifest)
            self.assertTrue(result.ok, msg="\n".join(result.errors))
            self.assertEqual(result.recording_count, len(created))
            self.assertEqual(result.covered_count, result.required_count)
            self.assertEqual(result.missing_triples, [])
            for realm in ("s6", "s9", "arena", "classic"):
                stats = result.coverage_by_realm[realm]
                self.assertGreater(stats["required"], 0)
                self.assertEqual(stats["covered"], stats["required"])
            for client in ("desktop", "web"):
                stats = result.coverage_by_client[client]
                self.assertGreater(stats["required"], 0)
                self.assertEqual(stats["covered"], stats["required"])

    def test_missing_scenario_detected_and_allow_partial_reports_gap(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            created = _build_full_synthetic_corpus(root, self.manifest)
            victim = root / "s6" / "web" / "castle_siege"
            for child in victim.iterdir():
                child.unlink()
            victim.rmdir()

            strict_result = vc.validate_corpus(root, self.manifest, strict_coverage=True)
            self.assertFalse(strict_result.ok)
            self.assertIn(("s6", "web", "castle_siege"), strict_result.missing_triples)
            self.assertEqual(strict_result.covered_count, len(created) - 1)
            self.assertTrue(any("Coverage gap" in err for err in strict_result.errors))

            partial_result = vc.validate_corpus(root, self.manifest, strict_coverage=False)
            self.assertTrue(partial_result.ok, msg="\n".join(partial_result.errors))
            self.assertIn(("s6", "web", "castle_siege"), partial_result.missing_triples)

    def test_hub_off_false_non_bool_and_missing_rejected(self) -> None:
        bad_cases = [
            ("false", {"hubOff": False}, ()),
            ("string", {"hubOff": "true"}, ()),
            ("int", {"hubOff": 1}, ()),
            ("missing", None, ("hubOff",)),
        ]
        for label, overrides, drop_keys in bad_cases:
            with self.subTest(case=label):
                with tempfile.TemporaryDirectory() as tmp:
                    root = pathlib.Path(tmp)
                    _build_full_synthetic_corpus(root, self.manifest)
                    _write_recording(
                        root,
                        "s6",
                        "desktop",
                        "login",
                        meta_overrides=overrides,
                        drop_meta_keys=drop_keys,
                    )
                    result = vc.validate_corpus(root, self.manifest)
                    self.assertFalse(result.ok)
                    self.assertTrue(
                        any("hubOff" in err for err in result.errors),
                        msg=f"Expected hubOff error for {label}, got {result.errors}",
                    )

    def test_invalid_metadata_and_mucap_rejected(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            _write_recording(root, "arena", "web", "castle_siege")
            _write_recording(root, "s6", "web", "walk", meta_overrides={"clockUtc": "2026-01-01T10:00:00+10:00", "seed": True})
            _write_recording(root, "s6", "desktop", "fight", include_capture=False)
            bad_cap_dir = _write_recording(root, "classic", "desktop", "login")
            (bad_cap_dir / "part-000.mucap").write_text(
                "2026-01-01T00:00:00Z\n1000;True;4;C1 02\n",
                encoding="utf-8",
            )
            result = vc.validate_corpus(root, self.manifest, strict_coverage=False)
            self.assertFalse(result.ok)
            joined = "\n".join(result.errors)
            self.assertIn("N/A for realm 'arena'", joined)
            self.assertIn("'clockUtc'", joined)
            self.assertIn("'seed'", joined)
            self.assertIn("missing capture file", joined)
            self.assertIn("do not match declared size", joined)

    def test_non_loopback_ip_rejected_and_loopback_allowed(self) -> None:
        # Build non-loopback test addresses dynamically so static hygiene scans see zero literals.
        pub_v4 = ".".join(("203", "0", "113", "7"))
        priv_v4 = ".".join(("10", "20", "30", "40"))
        pub_v6 = ":".join(("2001", "db8", "", "1"))

        for label, payload in (("pub_v4", pub_v4), ("priv_v4", priv_v4), ("pub_v6", pub_v6)):
            with self.subTest(ip=label):
                with tempfile.TemporaryDirectory() as tmp:
                    root = pathlib.Path(tmp)
                    _write_recording(root, "s6", "web", "login", meta_overrides={"remoteEndPoint": payload})
                    result = vc.validate_corpus(root, self.manifest, strict_coverage=False)
                    self.assertFalse(result.ok)
                    self.assertTrue(any("non-loopback IP" in err for err in result.errors))

        # Non-loopback IP embedded inside decoded .mucap packet bytes.
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            packet_bytes = b"\xC1\x10\x00" + pub_v4.encode("ascii")
            _write_recording(root, "s6", "web", "login", packets=[(False, packet_bytes)])
            result = vc.validate_corpus(root, self.manifest, strict_coverage=False)
            self.assertFalse(result.ok)
            self.assertTrue(any("non-loopback IPv4" in err for err in result.errors))

        # Loopback IPv4 and IPv6 are allowed.
        for loopback in ("127.0.0.1", "::1"):
            with self.subTest(loopback=loopback):
                self.assertEqual(
                    vc.scan_text_for_forbidden_content(f'{{"remoteEndPoint": "{loopback}"}}', "meta"),
                    [],
                )

    def test_secret_token_and_key_patterns_rejected(self) -> None:
        # Construct synthetic secret-like patterns dynamically so static scanners stay clean.
        pw_key = "pass" + "word"
        pw_val = "Super" + "Fake" + "123"
        tok_key = "access_" + "token"
        tok_val = "abc" + "def" + "123456"
        bearer_val = "Bearer " + "x" * 24
        pem_hdr = "-----BEGIN " + "PRIVATE " + "KEY-----"
        gh_pat = "gh" + "p_" + "A" * 24
        db_url = "post" + "gres://" + "user" + ":" + "fake" + "@" + "localhost/hnmo"

        samples = [
            f'{{"{pw_key}": "{pw_val}"}}',
            f'{tok_key}={tok_val}',
            bearer_val,
            pem_hdr,
            gh_pat,
            db_url,
        ]
        for sample in samples:
            with self.subTest(sample_prefix=sample[:10]):
                findings = vc.scan_text_for_forbidden_content(sample, "test")
                self.assertTrue(findings, msg=f"Expected rejection for synthetic secret sample")

        # Explicit redaction placeholders remain valid.
        self.assertEqual(
            vc.scan_text_for_forbidden_content(f'{{"{pw_key}": "<redacted>"}}', "test"),
            [],
        )

    def test_banned_token_and_local_paths_rejected(self) -> None:
        banned = "".join(("i", "g", "c"))
        for variant in (banned.lower(), banned.upper(), banned.capitalize()):
            with self.subTest(variant=variant):
                with tempfile.TemporaryDirectory() as tmp:
                    root = pathlib.Path(tmp)
                    _write_recording(root, "s6", "web", "login", meta_overrides={"notes": f"bad {variant} tag"})
                    result = vc.validate_corpus(root, self.manifest, strict_coverage=False)
                    self.assertFalse(result.ok)
                    self.assertTrue(any("banned 3-letter token" in err for err in result.errors))

        # Banned token hidden inside .mucap hex bytes.
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            raw = b"\xC1\x0A\x00" + f"xx{banned}yy".encode("ascii")
            _write_recording(root, "s6", "web", "login", packets=[(True, raw)])
            result = vc.validate_corpus(root, self.manifest, strict_coverage=False)
            self.assertFalse(result.ok)
            self.assertTrue(any("banned 3-letter token" in err for err in result.errors))

        # Local Windows and Unix paths constructed dynamically.
        win_path = "C:" + "\\Users" + "\\someone\\captures"
        unix_path = "/" + "home" + "/someone/captures"
        for label, bad_path in (("win", win_path), ("unix", unix_path)):
            with self.subTest(path_kind=label):
                with tempfile.TemporaryDirectory() as tmp:
                    root = pathlib.Path(tmp)
                    _write_recording(root, "s6", "web", "login", meta_overrides={"notes": bad_path})
                    result = vc.validate_corpus(root, self.manifest, strict_coverage=False)
                    self.assertFalse(result.ok)
                    self.assertTrue(any("local" in err and "path" in err for err in result.errors))

    def test_cli_check_manifest_only_and_incomplete_corpus(self) -> None:
        ok_proc = subprocess.run(
            [sys.executable, str(VALIDATOR_PATH), "--check-manifest-only"],
            capture_output=True,
            text=True,
            check=False,
        )
        self.assertEqual(ok_proc.returncode, 0, msg=ok_proc.stdout + ok_proc.stderr)
        self.assertIn("Manifest OK:", ok_proc.stdout)

        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            _write_recording(root, "s6", "web", "login")
            fail_proc = subprocess.run(
                [sys.executable, str(VALIDATOR_PATH), "--corpus", str(root)],
                capture_output=True,
                text=True,
                check=False,
            )
            self.assertEqual(fail_proc.returncode, 1)
            self.assertIn("Coverage gap:", fail_proc.stdout)


if __name__ == "__main__":
    unittest.main()

#!/usr/bin/env python3
"""Unit tests for the pattern engine. No Adobe install, no network, no admin."""
from __future__ import annotations

import io
import json
import os
import sys
import tempfile
import unittest
from contextlib import redirect_stdout

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, REPO)

import adobe_patch as ap  # noqa: E402

CONFIG_TEMPLATE = """[Info]
ConfigVer="test"

[Default]
Path={root}

[TargetFiles]
1="target.bin"

[CustomPatterns]
target.bin="P1","P2","P_BAD"

[Patches]
P1="4142????44"|"4142AAAA44"
P2="DEADBEEF"|"CAFEBABE"
P_BAD="4142"|"41424344"
"""

# 00 00 | 41 42 ?? ?? 44 | FE  -> the wildcard pattern matches at offset 2
ORIGINAL = bytes.fromhex("00004142 123444FE".replace(" ", ""))
PATCHED = bytes.fromhex("00004142 AAAA44FE".replace(" ", ""))


class Fixture(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.root = self.tmp.name
        self.target = os.path.join(self.root, "target.bin")
        self.config = os.path.join(self.root, "config.ini")
        with open(self.target, "wb") as fh:
            fh.write(ORIGINAL)
        with open(self.config, "w", encoding="utf-8") as fh:
            fh.write(CONFIG_TEMPLATE.format(root=self.root))

    def tearDown(self) -> None:
        self.tmp.cleanup()

    def read(self) -> bytes:
        with open(self.target, "rb") as fh:
            return fh.read()

    def run_cli(self, *args: str) -> tuple[int, str]:
        buf = io.StringIO()
        with redirect_stdout(buf):
            code = ap.main([*args, "--config", self.config, "--root", self.root])
        return code, buf.getvalue()


class TestPattern(unittest.TestCase):
    def test_wildcard_matches(self) -> None:
        pat = ap.Pattern("4142????44")
        self.assertEqual(pat.find(ORIGINAL), [2])

    def test_wildcard_is_any_byte(self) -> None:
        pat = ap.Pattern("41????")
        self.assertEqual(len(pat.find(b"\x41\x00\x41\x00\x41")), 2)

    def test_write_keeps_wildcard_bytes(self) -> None:
        pat = ap.Pattern("4142AAAA44")
        buf = bytearray(ORIGINAL)
        pat.write(buf, 2)
        self.assertEqual(bytes(buf), PATCHED)

    def test_odd_length_rejected(self) -> None:
        with self.assertRaises(ap.PatternError):
            ap.Pattern("414")

    def test_bad_hex_rejected(self) -> None:
        with self.assertRaises(ap.PatternError):
            ap.Pattern("41ZZ")


class TestDatabase(Fixture):
    def test_unequal_length_patch_is_dropped(self) -> None:
        patches, custom, root = ap.load_db(self.config)
        self.assertIn("P1", patches)
        self.assertNotIn("P_BAD", patches)
        self.assertEqual(custom["target.bin"], ["P1", "P2", "P_BAD"])
        self.assertEqual(root, self.root)


class TestCli(Fixture):
    def test_scan_finds_original_and_exits_2(self) -> None:
        code, out = self.run_cli("scan")
        self.assertEqual(code, 2)
        self.assertIn("ORIGINAL", out)

    def test_apply_patches_and_exits_0(self) -> None:
        code, _ = self.run_cli("apply")
        self.assertEqual(code, 0)
        self.assertEqual(self.read(), PATCHED)

    def test_apply_creates_backup(self) -> None:
        self.run_cli("apply")
        baks = [f for f in os.listdir(self.root) if f.startswith("target.bin.") and f.endswith(".bak")]
        self.assertEqual(len(baks), 1, os.listdir(self.root))
        with open(os.path.join(self.root, baks[0]), "rb") as fh:
            self.assertEqual(fh.read(), ORIGINAL)

    def test_apply_is_idempotent(self) -> None:
        self.assertEqual(self.run_cli("apply")[0], 0)
        self.assertEqual(self.run_cli("apply")[0], 0)
        self.assertEqual(self.read(), PATCHED)

    def test_scan_clean_after_apply(self) -> None:
        self.run_cli("apply")
        code, out = self.run_cli("scan")
        self.assertEqual(code, 0)
        self.assertIn("PATCHED", out)

    def test_dry_run_writes_nothing(self) -> None:
        code, _ = self.run_cli("apply", "--dry-run")
        self.assertEqual(code, 2)
        self.assertEqual(self.read(), ORIGINAL)
        self.assertFalse([f for f in os.listdir(self.root) if f.endswith(".bak")])

    def test_missing_pattern_reported(self) -> None:
        _, out = self.run_cli("scan")
        self.assertIn("P2", out)
        self.assertIn("MISSING", out)

    def test_undefined_pattern_reported_as_skipped(self) -> None:
        _, out = self.run_cli("scan")
        self.assertIn("P_BAD", out)
        self.assertIn("SKIPPED", out)

    def test_json_output_parses(self) -> None:
        buf = io.StringIO()
        with redirect_stdout(buf):
            ap.main(["scan", "--config", self.config, "--root", self.root, "--json", "--quiet"])
        payload = json.loads(buf.getvalue())
        self.assertEqual(payload["root"], self.root)
        self.assertEqual(len(payload["files"]), 1)
        statuses = {r["pattern"]: r["status"] for r in payload["files"][0]["results"]}
        self.assertEqual(statuses["P1"], "ORIGINAL")
        self.assertEqual(statuses["P2"], "MISSING")
        self.assertEqual(statuses["P_BAD"], "SKIPPED")

    def test_list_mode(self) -> None:
        code, out = self.run_cli("list")
        self.assertEqual(code, 0)
        self.assertIn("target.bin", out)

    def test_missing_config_errors(self) -> None:
        code = ap.main(["scan", "--config", os.path.join(self.root, "nope.ini"), "--root", self.root])
        self.assertEqual(code, 1)


class TestLiteralReplacement(unittest.TestCase):
    """A patch that rewrites a literal byte: the original shape disappears."""

    CONFIG = """[Default]
Path={root}

[CustomPatterns]
hard.bin="P3"

[Patches]
P3="4142"|"4143"
"""

    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.root = self.tmp.name
        self.target = os.path.join(self.root, "hard.bin")
        self.config = os.path.join(self.root, "config.ini")
        with open(self.target, "wb") as fh:
            fh.write(b"\x00\x41\x42\x00")
        with open(self.config, "w", encoding="utf-8") as fh:
            fh.write(self.CONFIG.format(root=self.root))

    def tearDown(self) -> None:
        self.tmp.cleanup()

    def run_cli(self, *args: str) -> tuple[int, str]:
        buf = io.StringIO()
        with redirect_stdout(buf):
            code = ap.main([*args, "--config", self.config, "--root", self.root])
        return code, buf.getvalue()

    def test_scan_before(self) -> None:
        code, out = self.run_cli("scan")
        self.assertEqual(code, 2)
        self.assertIn("ORIGINAL", out)

    def test_after_apply_replacement_is_found(self) -> None:
        self.assertEqual(self.run_cli("apply")[0], 0)
        with open(self.target, "rb") as fh:
            self.assertEqual(fh.read(), b"\x00\x41\x43\x00")
        code, out = self.run_cli("scan")
        self.assertEqual(code, 0)
        self.assertIn("PATCHED", out)
        self.assertNotIn("MISSING", out)


if __name__ == "__main__":
    unittest.main(verbosity=2)
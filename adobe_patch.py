#!/usr/bin/env python3
"""
adobe-patch-audit - audit and apply GenP patch definitions to Adobe binaries.

The patch database is GenP's config.ini (hex patterns with '??' wildcards).
This tool is the engine only: no GUI, no bundled binaries, no network.

  scan    report ORIGINAL / PATCHED / MISSING for every pattern that applies
  apply   write the patches, keeping a versioned backup, then verify

Exit codes
  0  clean (scan: nothing left to patch; apply: verified clean)
  2  scan found ORIGINAL bytes (patching needed)
  3  apply ran but ORIGINAL bytes remain
  1  usage / IO error

Wildcards
  '??' in an original pattern matches any byte.
  '??' in a replacement means "leave that byte untouched".
"""
from __future__ import annotations

import argparse
import configparser
import json
import os
import re
import shutil
import sys
from dataclasses import dataclass, field

DEFAULT_CONFIG = os.path.join(os.path.dirname(os.path.abspath(__file__)), "config.ini")

ORIGINAL = "ORIGINAL"
PATCHED = "PATCHED"
MISSING = "MISSING"
SKIPPED = "SKIPPED"


class PatternError(ValueError):
    pass


@dataclass
class Pattern:
    """A hex pattern with '??' wildcards."""

    raw: str
    buf: bytearray = field(default_factory=bytearray)
    mask: bytearray = field(default_factory=bytearray)
    _rx: bytes | None = None

    def __post_init__(self) -> None:
        raw = self.raw.strip().strip('"')
        if len(raw) % 2:
            raise PatternError(f"odd-length hex string: {raw!r}")
        i = 0
        while i < len(raw):
            pair = raw[i:i + 2]
            if pair == "??":
                self.buf.append(0)
                self.mask.append(0)
            else:
                try:
                    self.buf.append(int(pair, 16))
                except ValueError as exc:
                    raise PatternError(f"bad byte {pair!r} in {raw!r}") from exc
                self.mask.append(1)
            i += 2
        if not self.buf:
            raise PatternError("empty pattern")

    @property
    def size(self) -> int:
        return len(self.buf)

    def regex(self) -> bytes:
        if self._rx is None:
            parts = []
            for byte, keep in zip(self.buf, self.mask):
                parts.append(re.escape(bytes([byte])) if keep else b".")
            self._rx = b"".join(parts)
        return self._rx

    def find(self, data: bytes) -> list[int]:
        # lookahead so overlapping sites are not missed
        rx = b"(?=" + self.regex() + b")"
        return [m.start() for m in re.finditer(rx, data, re.DOTALL)]

    def write(self, buf: bytearray, offset: int) -> None:
        for n, (byte, keep) in enumerate(zip(self.buf, self.mask)):
            if keep:
                buf[offset + n] = byte


@dataclass
class Patch:
    name: str
    original: Pattern
    replacement: Pattern

    def sites(self, data: bytes) -> list[tuple[int, bool]]:
        """Every place the original shape occurs, with a per-site verdict.

        A site counts as patched when the bytes already equal what the
        replacement would write. Comparing bytes beats comparing patterns:
        a replacement can still match the original shape whenever wildcards
        cover the changed positions, and then pattern counting alone reports
        a patched file as unpatched forever.
        """
        size = self.original.size
        out: list[tuple[int, bool]] = []
        for offset in self.original.find(data):
            current = data[offset:offset + size]
            if len(current) != size:
                continue
            want = bytearray(current)
            self.replacement.write(want, 0)
            out.append((offset, bytes(want) == bytes(current)))
        return out


def load_db(path: str) -> tuple[dict[str, Patch], dict[str, list[str]], str]:
    cfg = configparser.RawConfigParser(strict=False)
    cfg.optionxform = str
    with open(path, encoding="utf-8-sig", errors="replace") as fh:
        cfg.read_file(fh)

    patches: dict[str, Patch] = {}
    for name, value in cfg.items("Patches"):
        if "|" not in value:
            continue
        orig, repl = (part.strip().strip('"') for part in value.split("|", 1))
        if len(orig) != len(repl):
            continue
        try:
            patches[name] = Patch(name, Pattern(orig), Pattern(repl))
        except PatternError:
            continue

    custom: dict[str, list[str]] = {}
    if cfg.has_section("CustomPatterns"):
        for fname, value in cfg.items("CustomPatterns"):
            names = [p.strip().strip('"') for p in value.split(",") if p.strip()]
            if names:
                custom[fname.lower()] = names

    root = cfg.get("Default", "Path", fallback=r"C:\Program Files\Adobe")
    return patches, custom, root


def locate(root: str, filename: str) -> list[str]:
    want = filename.lower()
    hits: list[str] = []
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames[:] = [d for d in dirnames if d not in {".", ".."}]
        if want in (f.lower() for f in filenames):
            hits.append(os.path.join(dirpath, filename))
    return hits


@dataclass
class Result:
    path: str
    pattern: str
    status: str
    offsets: list[int]

    def as_dict(self) -> dict:
        return {"pattern": self.pattern, "status": self.status,
                "offsets": [hex(o) for o in self.offsets]}


def analyse(path: str, names: list[str], patches: dict[str, Patch]) -> tuple[list[Result], bytes]:
    with open(path, "rb") as fh:
        data = fh.read()
    out: list[Result] = []
    for name in names:
        patch = patches.get(name)
        if patch is None:
            out.append(Result(path, name, SKIPPED, []))
            continue
        sites = patch.sites(data)
        if sites:
            pending = [offset for offset, done in sites if not done]
            if pending:
                out.append(Result(path, name, ORIGINAL, pending))
            else:
                out.append(Result(path, name, PATCHED, [offset for offset, _ in sites]))
            continue
        # most patches rewrite literal bytes, so the original shape disappears
        # once applied - fall back to looking for the replacement itself
        done = patch.replacement.find(data)
        out.append(Result(path, name, PATCHED if done else MISSING, done))
    return out, data


def backup_path(path: str) -> str:
    version = ""
    try:
        import win32api  # type: ignore
        info = win32api.GetFileVersionInfo(path, "\\")
        ms, ls = info["FileVersionMS"], info["FileVersionLS"]
        version = f"{ms >> 16}.{ms & 0xFFFF}.{ls >> 16}.{ls & 0xFFFF}"
    except Exception:
        version = ""
    suffix = f".{version}.bak" if version else ".bak"
    return path + suffix


def apply_file(path: str, names: list[str], patches: dict[str, Patch], dry: bool) -> list[Result]:
    results, data = analyse(path, names, patches)
    todo = [r for r in results if r.status == ORIGINAL]
    if not todo:
        return results
    if dry:
        return results

    buf = bytearray(data)
    for result in todo:
        patch = patches[result.pattern]
        for offset in result.offsets:
            patch.replacement.write(buf, offset)
    if len(buf) != len(data):
        raise RuntimeError(f"size changed while patching {path}")

    bak = backup_path(path)
    if not os.path.exists(bak):
        try:
            shutil.copy2(path, bak)
        except OSError as exc:
            raise PermissionError(f"cannot create backup {bak} ({exc})") from exc

    try:
        with open(path, "r+b") as fh:
            fh.seek(0)
            fh.write(buf)
            fh.truncate()
    except PermissionError as exc:
        raise PermissionError(
            f"cannot write {path} - close the application first ({exc})") from exc
    return analyse(path, names, patches)[0]


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(
        prog="adobe_patch.py",
        description="Audit/apply GenP patch definitions to Adobe binaries.")
    ap.add_argument("mode", choices=["scan", "apply", "list"])
    ap.add_argument("--config", default=DEFAULT_CONFIG, help="path to GenP config.ini")
    ap.add_argument("--root", default=None, help="Adobe install root (default: config [Default] Path)")
    ap.add_argument("--only", action="append", default=[], metavar="FILE",
                    help="restrict to a target file name (repeatable)")
    ap.add_argument("--json", action="store_true", help="machine readable output")
    ap.add_argument("--dry-run", action="store_true", help="apply: report without writing")
    ap.add_argument("--quiet", action="store_true")
    args = ap.parse_args(argv)

    if not os.path.isfile(args.config):
        print(f"error: config not found: {args.config}\n"
              f"       run fetch_config.py or pass --config", file=sys.stderr)
        return 1

    patches, custom, config_root = load_db(args.config)
    root = args.root or config_root
    if not patches or not custom:
        print(f"error: {args.config} has no usable [Patches]/[CustomPatterns]", file=sys.stderr)
        return 1
    if not os.path.isdir(root):
        print(f"error: root not found: {root}", file=sys.stderr)
        return 1

    targets = sorted(custom)
    if args.only:
        wanted = {n.lower() for n in args.only}
        targets = [t for t in targets if t in wanted]

    report: dict = {"root": root, "config": args.config, "mode": args.mode, "files": []}
    found_original = 0
    found_missing = 0
    touched = 0

    for fname in targets:
        if "\\" in fname or "$" in fname:
            continue  # nested-path entries are out of scope by design
        names = custom[fname]
        for path in locate(root, fname):
            if not os.path.isfile(path):
                continue
            if args.mode == "list":
                report["files"].append({"path": path, "patterns": names})
                if not args.quiet:
                    print(path)
                continue
            try:
                if args.mode == "apply":
                    results = apply_file(path, names, patches, args.dry_run)
                else:
                    results = analyse(path, names, patches)[0]
            except (OSError, PermissionError, RuntimeError) as exc:
                print(f"error: {path}: {exc}", file=sys.stderr)
                return 1

            entry = {"path": path, "results": [r.as_dict() for r in results]}
            report["files"].append(entry)
            if any(r.status == ORIGINAL for r in results):
                found_original += 1
            if args.mode == "apply" and not args.dry_run:
                touched += 1
            found_missing += sum(1 for r in results if r.status == MISSING)

            if not args.quiet:
                print(f"=== {path}")
                for r in results:
                    where = " ".join(hex(o) for o in r.offsets[:6])
                    print(f"  {r.pattern:<16} {r.status:<9} {where}")
                print()

    if args.json:
        print(json.dumps(report, indent=2))

    if args.mode == "list":
        return 0
    if args.mode == "scan" or args.dry_run:
        return 2 if found_original else 0
    return 3 if found_original else 0


if __name__ == "__main__":
    sys.exit(main())
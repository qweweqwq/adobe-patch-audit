#!/usr/bin/env python3
"""
Fetch a GenP config.ini (the patch database) without bundling it.

The patch definitions belong to the GenP project. This script pulls the file at
runtime from an upstream mirror so the database can move independently of this
tool, and nothing is redistributed here.

    python fetch_config.py                  # writes ./config.ini
    python fetch_config.py --out my.ini
    python fetch_config.py --url https://.../config.ini
"""
from __future__ import annotations

import argparse
import os
import sys
import urllib.request

CANDIDATES = [
    "https://raw.githubusercontent.com/Mojszli/GenP/main/config.ini",
    "https://cdn.jsdelivr.net/gh/Mojszli/GenP@main/config.ini",
    "https://raw.githubusercontent.com/etherized/GenP/main/config.ini",
]

UA = "adobe-patch-audit/1.0 (+config fetcher)"


def grab(url: str, timeout: float = 25.0) -> bytes:
    req = urllib.request.Request(url, headers={"User-Agent": UA})
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        return resp.read()


def validate(text: str) -> tuple[bool, str]:
    if "[Patches]" not in text:
        return False, "no [Patches] section"
    if "[CustomPatterns]" not in text:
        return False, "no [CustomPatterns] section"
    version = ""
    for line in text.splitlines():
        if line.strip().lower().startswith("configver"):
            version = line.split("=", 1)[-1].strip().strip('"')
            break
    if len(text) < 2000:
        return False, f"suspiciously small ({len(text)} bytes)"
    return True, version


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(prog="fetch_config.py", description="Fetch a GenP config.ini")
    ap.add_argument("--out", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "config.ini"))
    ap.add_argument("--url", default=None)
    args = ap.parse_args(argv)

    urls = [args.url] if args.url else CANDIDATES
    for url in urls:
        try:
            raw = grab(url)
        except Exception as exc:  # noqa: BLE001 - network stack variety
            print(f"  fail {url}: {exc}", file=sys.stderr)
            continue
        try:
            text = raw.decode("utf-8-sig")
        except UnicodeDecodeError:
            text = raw.decode("latin-1")
        ok, note = validate(text)
        if not ok:
            print(f"  reject {url}: {note}", file=sys.stderr)
            continue
        with open(args.out, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(text)
        print(f"ok {args.out}  {len(raw)} bytes  ConfigVer={note or '?'}  <- {url}")
        return 0
    print("error: no usable config.ini found; pass --url", file=sys.stderr)
    return 1


if __name__ == "__main__":
    sys.exit(main())
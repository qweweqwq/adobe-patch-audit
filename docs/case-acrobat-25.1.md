# Case: a half-patched Acrobat 25.1.20467

A real machine, December 2026. Acrobat Pro reports "trial expired / sign in" every
few days even though it was patched. Here is what the audit found and why it
matters for this tool.

## Symptoms

- Acrobat starts, tools appear usable, no banner at launch
- After a while (or after a network re-check) it falls back to trial / sign-in
- `Acrobat.dll` Authenticode: `HashMismatch` - so *something* was patched
- `Acrobat.dll.bak` next to it: genuine `24.1.20604`, valid signature

So the machine had been patched once at 24.1, then auto-updated to 25.1.

## Audit output

```
=== C:\Program Files\Adobe\Acrobat DC\Acrobat\Acrobat.dll  (85,872,544 bytes)
  Acrobat3       already patched x1
  Acrobat5       already patched x1
  AcroTegrity1   ORIGINAL x3   0xDF118 0xDF20E 0xDF69B
  Good1          ORIGINAL x1   0xC6BB28
```

`Acrobat3` and `Acrobat5` were applied. `AcroTegrity1` and `Good1` were not.

## Why that specific combination fails

- `Acrobat3` / `Acrobat5` neutralise the licence check itself
- `AcroTegrity1` neutralises the self-integrity check over the application DLLs
- `Good1` rewrites the licence-state assignment

With the licence check off but the integrity check on, the application sees its
own code modified and treats the licence state as untrusted. The result is not a
crash - it is the periodic downgrade back to trial. A GUI patcher reports
"patched" because at least one pattern matched; it does not report that two of
the four are still original.

## Why the GUI reported success

GenP applies every pattern listed for the file. If a run is interrupted, or the
binary is replaced by an update mid-run, or the tool is an older build that does
not know a newer pattern name, the remaining patterns simply do not match and
are skipped silently.

## Resolution

```
python adobe_patch.py scan                 # exit 2 -> originals present
python adobe_patch.py apply                # writes, creates *.25.1.20467.0.bak
python adobe_patch.py scan                 # exit 0 -> clean
```

After applying `AcroTegrity1` (3 sites) and `Good1` (1 site):

```
Acrobat3       already patched x1
Acrobat5       already patched x1
AcroTegrity1   already patched x3
Good1          already patched x1
```

Five bytes across four sites. File size unchanged, PE layout untouched. The
application then starts normally and stays out of trial mode.

## Second, independent cause of the popups

The licence check inside the binary is only half the story. A separate service
re-checks entitlement and shows its own notification:

```
Genuine Platform Service(v4)
  C:\Program Files (x86)\GenuinePlatform 4\gpservice.exe
  -> https://genuine.adobe.com/server/services/check/v1
```

Patching the DLL does nothing to that process. `tools/lockdown.ps1` stops and
disables it, disables the updater, and null-routes the endpoints.

Note what that implies: after the lockdown, Adobe sign-in and cloud features are
unreachable by design. Local editing, OCR, redaction, forms, signing with a local
certificate all keep working.

## Takeaways encoded in this repo

1. `scan` is the primary command, not `apply`. Coverage, not success or failure.
2. Exit code 2 means "originals remain" - usable from CI and scheduled checks.
3. Missing patterns are reported as `MISSING`, not as an error: most builds do
   not contain every pattern in the database, and that is normal.
4. Versioned backups (`<file>.<version>.bak`) so the pre-patch binary for *this*
   build survives a later re-patch.
5. The binary fix and the service/hosts lockdown are separate steps because they
   fail independently.
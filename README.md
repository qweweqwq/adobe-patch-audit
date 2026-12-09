# adobe-patch-audit

**Audit and apply GenP patch definitions from the command line.** No GUI, no bundled
executables, no network.

[中文说明](#中文) · [Case study: a half-patched Acrobat](docs/case-acrobat-25.1.md)

---

## Why this exists

[GenP](https://github.com/etherized/GenP) is the reference Adobe patcher, but it is
AutoIt, GUI-only, and ships as a compiled exe. That leaves three gaps:

1. **No CLI** - unusable on remote machines, headless boxes, batch fleets, or CI.
2. **No coverage report** - it does not tell you that 2 of the 4 patterns for a
   build were applied and 2 were skipped.
3. **Not auditable** - the patch database is public, the engine is not.

Gap 2 is the one that bites. A machine here had `Acrobat3` and `Acrobat5` applied
but `AcroTegrity1` and `Good1` still original. The GUI said "patched" because at
least one pattern matched. The application then re-verified its own integrity,
distrusted the licence state, and dropped back to trial every few days. Full writeup
in [docs/case-acrobat-25.1.md](docs/case-acrobat-25.1.md).

## Install

No dependencies beyond CPython 3.10+.

```bash
git clone https://github.com/qweweqwq/adobe-patch-audit
cd adobe-patch-audit
python fetch_config.py       # pull the patch database into ./config.ini
```

## Use

```bash
python adobe_patch.py scan                  # per-pattern coverage report
python adobe_patch.py apply                 # write patches, versioned backup, re-verify
python adobe_patch.py scan                  # confirm
python adobe_patch.py list                  # files that would be processed
```

Windows hardening (separate concern: the service and update channels):

```powershell
# elevated
.\tools\lockdown.ps1
.\tools\verify.ps1
.\tools\lockdown.ps1 -Revert                # undo hosts block and service changes
```

## Commands

| Command | Action | Exit code |
|---|---|---|
| `scan` | read-only coverage report | `0` clean / `2` original bytes remain |
| `apply` | write patches, back up, verify | `0` clean / `3` originals remain |
| `list` | print target files | `0` |

| Option | Meaning |
|---|---|
| `--config PATH` | patch database (default `./config.ini`) |
| `--root PATH` | Adobe install root (default: config `[Default] Path`) |
| `--only FILE` | restrict to one target file, repeatable |
| `--json` | machine readable report |
| `--dry-run` | `apply` without writing (exit `2` behaves like `scan`) |
| `--quiet` | suppress per-file output |

## Statuses

| Status | Meaning |
|---|---|
| `PATCHED` | replacement bytes present |
| `ORIGINAL` | site still in original form - **needs patching** |
| `MISSING` | neither form present; this build simply does not contain that pattern |
| `SKIPPED` | referenced by `[CustomPatterns]` but not defined in `[Patches]` |

`MISSING` is normal. The database spans many product versions; any single build
matches a subset. Only `ORIGINAL` means work is unfinished.

## Wildcard semantics

Same as GenP:

- `??` in the original pattern matches any byte.
- `??` in the replacement means **keep the existing byte**.
- Original and replacement must be the same length; unequal entries are dropped
  at load time and reported as `SKIPPED`.

## How a site is classified

Not by counting patterns. Each match of the original shape is compared against
what the replacement would write at that exact offset:

```
current = data[offset : offset + size]
want    = replacement applied to a copy of current
patched = (want == current)
```

Counting alone is wrong in both directions. If wildcards cover the changed bytes,
a patched file still matches the original pattern and would be reported unpatched
forever. If the patch rewrites a literal byte, the original shape disappears and
pattern counting reports `MISSING`. The per-site comparison handles both.

## Safety

- backup before write: `<file>.<version>.bak`, never overwriting an existing one
- size is asserted unchanged across the write
- locked files (application running) raise a clear error instead of failing silently
- `apply` re-reads and re-classifies after writing; the exit code reflects reality,
  not "I tried"
- no downloads, no execution - only reads and writes the files you point it at

## Not included

- **Office / Windows activation** - use
  [MAS](https://github.com/massgravel/Microsoft-Activation-Scripts); its ohook
  implementation is more mature than any rewrite
- **the patch database** - `config.ini` belongs to the GenP project; this tool
  fetches it at runtime and never redistributes it
- **proxy interception** - GenP 4.x rewrites Adobe traffic at the TLS layer with
  mitmproxy, which is stronger than a hosts block; this repo only does hosts

## Limitations

- only handles plain-filename entries in `[CustomPatterns]`; entries containing
  `\` or `$` (nested paths) are skipped by design
- writing under `Program Files` needs administrator on Windows
- after patching, Authenticode reports `HashMismatch` - that is the expected
  state, not corruption
- CPython 3.10+, no third-party packages

## Tested

| Component | Version | Result |
|---|---|---|
| Adobe Acrobat (64-bit) | 25.1.20467 | 4/4 patterns, starts and works after apply |
| Windows | 11 26200 x64 | ok |

19 unit tests cover the pattern engine, classification, backups, dry-run and
exit codes; CI runs them on Python 3.10 and 3.12.

## License

MIT - see [LICENSE](LICENSE).

The patch definitions (`config.ini`) are part of the
[GenP](https://github.com/etherized/GenP) project. This repository ships the engine
only and does not include or redistribute that file.

---

## 中文

Adobe 补丁覆盖率检查器 —— 命令行里比对 GenP 的补丁库，告诉你哪几条打上了、哪几条没打，需要时把没打的写进去。

GenP 本身是 AutoIt + 图形界面 + 打包 exe。远程机器、无桌面环境、批量巡检、CI 里都用不了，而且它只告诉你"打过了"，不告诉你"这个 build 里有几条补丁没打上"。

### 为什么需要 scan 而不是 patch

真实案例见 [docs/case-acrobat-25.1.md](docs/case-acrobat-25.1.md)：一台机器的 Acrobat
被打了 2/4 条补丁，界面正常但每隔几天掉回试用。原因是许可校验被关掉了，完整性自检没关，
应用判定自身代码被改 → 许可状态不可信 → 降级。

GUI 工具会说"已修补"（因为匹配到了至少一条），不会告诉你另外两条还是原样。

### 快速开始

```bash
git clone https://github.com/qweweqwq/adobe-patch-audit
cd adobe-patch-audit

python fetch_config.py          # 拉取 GenP 的补丁库到 ./config.ini
python adobe_patch.py scan      # 体检：哪些打了、哪些没打
python adobe_patch.py apply     # 打补丁（Windows 需管理员）
python adobe_patch.py scan      # 复查
```

Windows 上的加固（停 Adobe Genuine Service、关自动更新、封授权端点）：

```powershell
# 管理员 PowerShell
.\tools\lockdown.ps1
.\tools\verify.ps1
.\tools\lockdown.ps1 -Revert    # 撤销
```

### 状态含义

| 状态 | 含义 |
|---|---|
| `PATCHED` | 替换后的字节在文件里，已打 |
| `ORIGINAL` | 原始字节还在，**需要打** |
| `MISSING` | 两种都不在 —— 这个 build 没有该 pattern，正常 |
| `SKIPPED` | config 里引用了但 [Patches] 里没有定义 |

`MISSING` 不是错误。GenP 的库覆盖很多版本，单个 build 命中一部分是常态。只有 `ORIGINAL`
意味着动作没做完。

### 判定方式

不数 pattern，逐点比对：把替换串套到每个命中位置上，和那里的实际字节比。两个方向都会数错 ——
通配符盖住改动位置时，打过的文件仍然匹配原 pattern，永远报没打；补丁改写字面字节时，原形
消失了，永远报 MISSING。

### 安全设计

- 先备份再写：`<file>.<version>.bak`，已存在则不覆盖（保护更早的原始版本）
- 校验写入前后文件长度一致
- 写失败（文件被占用）报明确错误，不静默失败
- `apply` 写完自动重扫，返回值反映真实状态而不是"我试着写了"
- 不下载、不执行任何二进制，只读写你指定的文件

### 测试过的环境

| 组件 | 版本 | 结果 |
|---|---|---|
| Adobe Acrobat (64-bit) | 25.1.20467 | 4/4 pattern，apply 后启动正常，功能可用 |
| Windows | 11 26200 x64 | 通过 |

### 许可

MIT，见 [LICENSE](LICENSE)。

补丁定义（`config.ini`）版权属于 [GenP](https://github.com/etherized/GenP) 项目，
本项目只提供引擎，不包含、不再分发该文件。
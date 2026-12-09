# genp-headless

GenP 补丁库的无 GUI 引擎 —— 审计和打补丁，跑在命令行里。

GenP 是好东西，但它是 AutoIt + 图形界面 + 打包 exe。远程机器、无桌面环境、批量巡检、
CI 里都用不了，而且它只告诉你"打过了"，不告诉你"这个 build 里有几条补丁没打上"。

这个工具只做引擎：读同一份 `config.ini`，逐条比对，报覆盖率，需要时写字节。

```
$ python adobe_patch.py scan
=== C:\Program Files\Adobe\Acrobat DC\Acrobat\Acrobat.dll  (85,872,544 bytes)
  Acrobat3       already patched x1
  Acrobat5       already patched x1
  AcroTegrity1   ORIGINAL x3   0xDF118 0xDF20E 0xDF69B
  Good1          ORIGINAL x1   0xC6BB28
```

## 为什么需要 scan 而不是 patch

真实案例见 [docs/case-acrobat-25.1.md](docs/case-acrobat-25.1.md)：一台机器的 Acrobat
被打了 2/4 条补丁，界面正常但每隔几天掉回试用。原因是许可校验被关掉了，完整性自检没关，
应用判定自身代码被改 → 许可状态不可信 → 降级。

GUI 工具会说"已修补"（因为匹配到了至少一条），不会告诉你另外两条还是原样。

## 快速开始

```bash
git clone https://github.com/<you>/genp-headless
cd genp-headless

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

## 命令

| 命令 | 作用 | 退出码 |
|---|---|---|
| `scan` | 只读比对，报告每条 pattern 的状态 | `0` 干净 / `2` 有未打的原字节 |
| `apply` | 写入补丁，建版本化备份，写完复查 | `0` 干净 / `3` 仍有残留 |
| `list` | 列出会处理的目标文件 | `0` |

参数：

```
--config PATH    补丁库路径（默认 ./config.ini）
--root PATH      Adobe 安装根（默认读 config [Default] Path）
--only FILE      只处理某个文件，可重复
--json           机器可读输出
--dry-run        apply 时只报告不写
--quiet          静默
```

## 状态含义

| 状态 | 含义 |
|---|---|
| `PATCHED` | 替换后的字节在文件里，已打 |
| `ORIGINAL` | 原始字节还在，**需要打** |
| `MISSING` | 两种都不在 —— 这个 build 没有该 pattern，正常 |
| `SKIPPED` | config 里引用了但 [Patches] 里没有定义 |

`MISSING` 不是错误。GenP 的库覆盖很多版本，单个 build 命中一部分是常态。只有 `ORIGINAL`
意味着动作没做完。

## 通配符语义

和 GenP 一致：

- 原 pattern 里的 `??` = 任意字节
- 替换 pattern 里的 `??` = **保留原字节不动**

所以替换串和原串必须等长，工具在装载时就校验，不等长的条目直接跳过。

## 安全设计

- 先备份再写：`<file>.<version>.bak`，已存在则不覆盖（保护更早的原始版本）
- 校验写入前后文件长度一致
- 写失败（文件被占用）报明确错误，不静默失败
- `apply` 写完自动重扫，返回值反映真实状态而不是"我试着写了"
- 不下载、不执行任何二进制，只读写你指定的文件

## 不包含什么

- **Office/Windows 激活**：用 [MAS](https://github.com/massgravel/Microsoft-Activation-Scripts)，
  它的 ohook 实现比任何重写都成熟
- **补丁库**：`config.ini` 属于 GenP 项目，这里运行时拉取或由你提供，不转分发
- **代理拦截**：GenP 4.x 用 mitmproxy 在 TLS 层改包，比 hosts 更彻底；本仓库只用 hosts

## 已知限制

- 只处理 `[CustomPatterns]` 里**纯文件名**的条目；带 `\` 或 `$` 的嵌套路径条目跳过
- Windows 上写 `Program Files` 需要管理员
- 打完补丁后 Authenticode 一定是 `HashMismatch`，这是预期状态，不是损坏
- 依赖 CPython 3.10+，无第三方库

## 测试过的环境

| 组件 | 版本 | 结果 |
|---|---|---|
| Adobe Acrobat (64-bit) | 25.1.20467 | 4/4 pattern，apply 后启动正常，功能可用 |
| Windows | 11 26200 x64 | 通过 |

## 许可

MIT，见 [LICENSE](LICENSE)。

补丁定义（`config.ini`）版权属于 [GenP](https://github.com/etherized/GenP) 项目，
本项目只提供引擎，不包含、不再分发该文件。
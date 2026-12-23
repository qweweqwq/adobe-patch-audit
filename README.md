<div align="center">

# Adobe Patch Audit

**Has this file changed? Keep a verified copy and get it back in a few clicks.**

[**Download for Windows x64**](https://github.com/qweweqwq/adobe-patch-audit/releases/download/v0.4.0/AdobePatchAudit.exe) &nbsp; · &nbsp; [中文说明](#中文) &nbsp; · &nbsp; [Release notes and checksums](https://github.com/qweweqwq/adobe-patch-audit/releases/tag/v0.4.0)

Windows desktop · English / 简体中文 · Single EXE · No Python required for the GUI

![A temporary design brief restored with its previous contents retained as a safety copy](docs/desktop-en.png)

</div>

## Try a real restore in 30 seconds

Open **AdobePatchAudit.exe** and choose **Try a sample**. The app creates a temporary text file, saves its first draft and changes the working copy. Choose **Restore**, review the destination and confirm. You can now restore the **Safety copy** to undo that change. The sample stays separate from your files and is cleared on normal exit.

## Use your own files

| Task | In the desktop app |
| --- | --- |
| Inspect | Drop a file or press **Ctrl+O**. Compare its SHA-256 with a trusted value, check the Windows signature on program files and see which backups match. Press **F5** after an update. |
| Back up | Select **Create backup**. Each version gets a separate folder. The app checks the saved contents before adding the copy to your library. |
| Restore | Choose a version and confirm the destination. The app rechecks the source and target, saves the current file if present, stages the replacement and checks the result. |
| Recover a deleted file | Open the original path in **Library**. If the parent folder still exists, you can recreate the missing file. |
| Use older CLI backups | Select the original, or drop an adjacent `name.bak` or `name.1.2.3.4.bak`. Review the inferred path. These older copies have no stored checksum. |

### What the checks mean

A different fingerprint can reflect a normal update. Matching a copy establishes agreement with that copy only. The desktop app checks program signatures with local Windows trust information, without live revocation lookups. A trusted signature alone does not identify the specific version you need.

Damaged snapshots and program copies without a verifiable signature are blocked from restoration. This includes unsigned programs backed up by the app. A safety copy of an unverified program is retained for inspection. Ordinary data files can be restored without a signature. Verify the origin of any older `.bak` before using it.

### Storage and requirements

- **Windows x64** with .NET Framework 4.8 or later. The EXE is unsigned. Check its SHA-256 against the [release checksum](https://github.com/qweweqwq/adobe-patch-audit/releases/download/v0.4.0/SHA256SUMS.txt) or build from source.
- The library is under `%LOCALAPPDATA%\AdobePatchAudit\Backups`. Copies are unencrypted, use local disk space and include the original path in their metadata. There is no automatic deletion of personal backups. Keep a separate backup against disk failure.
- Choose one regular local file at a time. Network paths, alternate data streams and linked paths are unsupported. Close programs using the target before restoring. Restoring requires write access to the original directory. The app does not request elevation.
- **Scope** · This desktop app works on the actual files. It shares the existing CLI backup naming conventions and leaves the Python CLI unchanged. It does not run the CLI or system scripts. The [v0.3 report viewer](https://github.com/qweweqwq/adobe-patch-audit/tree/v0.3.0/viewer) remains available for earlier JSON reports.

## 中文

**更新后文件变了，想找回之前能用的版本？** 把文件拖进窗口，就能查看它和哪一份备份相同，再选一个版本恢复。

[**下载 Windows 桌面版**](https://github.com/qweweqwq/adobe-patch-audit/releases/download/v0.4.0/AdobePatchAudit.exe) · [版本说明和校验值](https://github.com/qweweqwq/adobe-patch-audit/releases/tag/v0.4.0)

![中文版桌面程序恢复示例，恢复前版本已单独保留](docs/desktop-zh.png)

1. **先试一次。** 双击程序，点「体验示例」再点「恢复此版本」。程序会操作临时文件，关掉窗口后清理示例。想撤销刚才的恢复，可以选择「恢复前留存」的那一行。
2. **检测文件。** 拖入一份文件，检查 SHA-256、程序签名和备份差异。按 F5 可以重新检测。正常更新也会改变文件指纹。
3. **创建备份。** 确认文件来源可信后，点「创建备份」。每次单独存一份，写完还会检查副本内容。
4. **找回版本。** 在备份历史里选择版本并核对目标路径。恢复前会先保存当前内容。原文件误删后，可以从「备份库」进入原路径恢复，前提是原目录还在。
5. **兼容旧备份。** 可以直接拖入旧工具生成的 `.bak` 或带四段版本号的 `.bak`。旧备份没有创建时的校验记录，请确认来源和推断出的文件名。

桌面版适用于安装了 .NET Framework 4.8 或以上版本的 64 位 Windows，无需 Python。程序本身未签名。已有命令行功能保持不变，桌面版只做文件检测、备份和恢复。

**使用边界**　每次处理一个本地普通文件。程序类副本必须通过 Windows 本机签名验证才可恢复，损坏的备份也会被拦截。受保护的目录需要写入权限。备份保存在 `%LOCALAPPDATA%\AdobePatchAudit\Backups`，未加密，不会自动删除。请预留空间，重要资料另存一份到其他磁盘。

## Build and test

Use Windows PowerShell in the repository root on Windows x64.

```powershell
.\desktop\build.ps1 -Test
.\desktop\bin\AdobePatchAudit.exe
```

The build uses the .NET Framework C# compiler and WPF. It downloads no packages. See the [desktop source](desktop/) and [Windows CI](https://github.com/qweweqwq/adobe-patch-audit/actions/workflows/desktop.yml).

[MIT License](LICENSE) · Independent project, unaffiliated with Adobe.

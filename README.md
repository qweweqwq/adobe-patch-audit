<div align="center">

# Adobe Patch Audit

**Which files deserve a second look?**<br>
Review a scan, spot mixed results, and compare a file with a trusted copy. All in your browser.

**[Try Audit Lens →](https://qweweqwq.github.io/adobe-patch-audit/)** &nbsp; · &nbsp; [Download offline HTML](https://github.com/qweweqwq/adobe-patch-audit/releases/download/v0.3.0/audit-lens.html) &nbsp; · &nbsp; [中文说明](#中文) &nbsp; · &nbsp; [Release notes](https://github.com/qweweqwq/adobe-patch-audit/releases/tag/v0.3.0)

[![Audit Lens with the sample report filtered to two flagged files out of eight](docs/audit-lens.png)](https://qweweqwq.github.io/adobe-patch-audit/)

</div>

## Try it in 30 seconds

1. **[Open the demo](https://qweweqwq.github.io/adobe-patch-audit/)** and select **Flagged**. The sample contains eight fictional results. No scan runs when you open the page.
2. **Expand Acrobat.exe.** Two checks suggest a change and two show original patterns. The file counts once. Select **Inconclusive** to see what happens when none of the checks return usable evidence.
3. **Select Compare files.** Choose a trusted copy and the file you want to check, or paste a SHA-256 from the publisher. Flip a single character in the expected digest to see a mismatch.

You can use the comparison tool on its own, without Adobe software, Python or a scan report. For a fully offline session, download [audit-lens.html](https://github.com/qweweqwq/adobe-patch-audit/releases/download/v0.3.0/audit-lens.html) and open it in a current browser.

## Bring your own report

Already using the Python CLI with a trusted local configuration? Save a read-only scan from the repository directory.

```sh
python adobe_patch.py scan --json --quiet > report.json
```

Drop `report.json` onto **Scan report**. Search by filename and expand a row to see its original report index. **Export summary** saves a Markdown file with the counts for the whole report, even when a filter is active.

| File label | What the scan reported |
| --- | --- |
| **Flagged** | At least one `PATCHED` result, including files with mixed results. |
| **Inconclusive** | No flags, but some checks were `MISSING` or `SKIPPED`, or the file had no checks. |
| **No flags** | At least one check ran and every result was `ORIGINAL`. |

A pattern match alone cannot establish tampering or authenticity. A SHA-256 comparison checks the content against your reference. Get that reference from a source you trust and match the version and platform.

<details>
<summary>CLI compatibility, limits and privacy</summary>

- **Viewer** · A single [HTML file](viewer/index.html) with embedded JavaScript, CSS and icons. No dependencies, analytics, uploads or local storage. Opening the hosted page requests the page from GitHub Pages. The viewer reads selected files locally.
- **Reports** · One `scan` JSON up to 8 MiB and 5,000 file entries. Supports UTF-8 and BOM-marked UTF-16, including Windows PowerShell output. `--quiet` keeps human-readable output out of the JSON. Exit code `2` can accompany a valid report when the CLI encounters an `ORIGINAL` result. Neither exit code `0` nor `2` certifies integrity.
- **Comparison** · Up to 256 MiB per file. The browser computes SHA-256 using Web Crypto, one file at a time. An expected digest must contain exactly 64 hexadecimal characters.
- **Sharing** · Raw reports can include personal paths. The exported summary excludes filenames, paths, rule names, offsets and fingerprints. The interface itself displays filenames.
- **Scope** · The viewer is read-only. The existing Python 3.10+ CLI also contains write operations. The viewer never invokes them. The CLI still requires a separate local configuration for scanning. No definitions are included.
- **Development** · Open `viewer/index.html` directly. Run `node --test tests/viewer.test.cjs` on Node 22+ to test the embedded report model. [Viewer CI](https://github.com/qweweqwq/adobe-patch-audit/actions/workflows/viewer.yml) publishes only the viewer after tests pass on main.

</details>

## 中文

**同一个文件，有的检查项显示改过，有的还保持原样。到底该先看哪一个？**

[打开在线示例](https://qweweqwq.github.io/adobe-patch-audit/) · [下载离线版](https://github.com/qweweqwq/adobe-patch-audit/releases/download/v0.3.0/audit-lens.html)

打开后点「可疑」，再展开第一行。示例里的 8 个文件中有 2 个值得复查，另有 1 个因检查结果不足，暂时无法判断。**示例数据是虚构的，打开页面不会自动扫描你的电脑。**

[![中文版示例，展开首行查看同一文件里的两类检查结果](docs/audit-lens-zh.png)](https://qweweqwq.github.io/adobe-patch-audit/)

- **只想核对一份文件？** 打开「文件比对」，选择一份同版本的可信副本，或粘贴发布方提供的 SHA-256 校验值，再选择待核对的文件。每份最大 256 MiB，无需安装 Python。
- **已有扫描报告？** 把 JSON 拖进「扫描报告」。如果已经配好旧版命令行工具，可运行 `python adobe_patch.py scan --json --quiet > report.json` 生成。报告最大 8 MiB，最多 5,000 个文件。
- **想把结果发给别人？** 点「导出摘要」。导出的 Markdown 只列整份报告的分类统计和说明，不包含文件名、路径、规则、偏移量或文件指纹。原始 JSON 可能包含个人路径，请谨慎分享。

「可疑」表示匹配到了变更特征。「无法判断」表示没有可疑信号，但存在缺失或跳过的检查，或根本没有检查项。「未见异常信号」只说明本次检查都报告了原始特征。**扫描结果不能证明文件一定是原版。**

网页版只在本机读取你选择的文件，不上传、执行或改写文件。离线版下载后用浏览器打开即可。原有 Python 命令行工具仍保留独立的写入功能，网页不会调用它。

---

[MIT License](LICENSE) · Independent project, unaffiliated with Adobe.

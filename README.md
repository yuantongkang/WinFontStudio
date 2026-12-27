<p align="center"><img src="src/WinFontStudio.App/Assets/WinFontStudio.png" width="80" alt=""></p>
<h1 align="center">WinFont Studio</h1>
<p align="center">Windows 11 字体替换、字号调整与备份还原</p>

<p align="center">
  <a href="https://github.com/yuantongkang/WinFontStudio/releases/latest/download/WinFontStudio-win-x64.exe"><img alt="下载 Windows x64 版，适合 Intel 和 AMD 电脑" src="https://img.shields.io/badge/%E4%B8%8B%E8%BD%BD_Windows_x64-Intel_%C2%B7_AMD-0969DA?style=for-the-badge"></a>
  <a href="https://github.com/yuantongkang/WinFontStudio/releases/latest/download/WinFontStudio-win-arm64.exe"><img alt="下载 Windows ARM64 版，适合骁龙等 ARM 电脑" src="https://img.shields.io/badge/%E4%B8%8B%E8%BD%BD_Windows_ARM64-%E9%AA%81%E9%BE%99%E7%AD%89_ARM_%E7%94%B5%E8%84%91-475569?style=for-the-badge"></a>
</p>

<p align="center">
  <a href="https://github.com/yuantongkang/WinFontStudio/releases/latest">发行说明与校验文件</a> ·
  <a href="#替换系统字体">替换字体</a> · <a href="#备份与还原">还原</a> ·
  <a href="#检查更新">更新</a> · <a href="#卸载">卸载</a>
</p>

Intel、AMD 电脑下载 x64 版，骁龙等 ARM 电脑下载 ARM64 版。双击 EXE，按提示授予管理员权限。

<details>
<summary>界面截图（v0.1.6，部分按钮名称已调整）</summary>

![选择在线字体或导入本地文件](docs/screenshots/01-replace.png)
![按类别勾选系统字体](docs/screenshots/02-targets.png)
![分项调整字号和字重](docs/screenshots/03-metrics.png)
![调整 ClearType 和对比度](docs/screenshots/04-rendering.png)
![校验首次备份和管理历史快照](docs/screenshots/05-backup.png)
![查看字体映射和文件校验结果](docs/screenshots/06-verify.png)
![选择更新下载线路](docs/screenshots/07-update.png)

</details>

## 替换系统字体

> [!IMPORTANT]
> 替换会修改系统文件和注册表，字体损坏可能影响登录或启动。首次替换前，建议先到「备份与还原」点「建立备份」，再点该行的「校验」。通过后，用「导出 ZIP」存一份到其他磁盘。

1. 在「替换系统字体」点「下载并加载」，或拖入字体文件、ZIP 或文件夹。支持 TTF、OTF 和 TTC。加载后就能看样字。
2. 先选预设，再打开「系统字体清单」。取消勾选可保留原字体，点「指定字体」可单独设置这一行。
3. 回到「替换系统字体」。从 v0.1.9 起，两种预设都默认保留斜体文件。想保留原有字号，可取消勾选「6 项界面字体统一改为 9 pt 常规」。
4. 点「备份并替换」。开始写入系统设置后无法取消。按提示保存工作并重启。若只想生成文件，改点「仅导出替换包」。

**两种预设都可能影响文档排版。** 它们都选中宋体、黑体和等线。默认的全量替换还包括 Arial、Calibri 等西文字体。宋体和新宋体共用 `simsun.ttc`，取消勾选这一项就能同时保留两款字体。

### 单独调整字号和渲染

只想把菜单的字调大，在「界面字体微调」找到「菜单字体」，把字号从 9 pt 调到 11 pt，点下方「应用修改」。上方的统一设置会同时改动全部 6 项。

「渲染与平滑」从显示器 1 读取 ClearType 强度和对比度。从 v0.1.8 起，选好预设或调好参数后，点「应用到所有显示器」才会生效。

## 备份与还原

每次替换前都会自动保存快照。从 MiSans 换成霞鹜文楷后，想换回 MiSans，就在「更换为霞鹜文楷前」那一行点「还原」。**还原更早的本机快照也会撤销后来的替换。**

要从头恢复，点「还原到首次备份」。首次备份保存清单内当时可替换的字体和相关注册表，包括此前用其他工具改过的字体。

备份保存在 `%ProgramData%\WinFontStudio\Backups`。多份快照可能通过 NTFS 硬链接共用文件，请勿直接编辑。用「导出 ZIP」可另存完整副本。导入 ZIP 后，点「还原」才会写入系统。

### 替换中断或重启后字体没变

在「验证与高级工具」里，「文件校验」核对磁盘文件与上次操作记录。「当前字体映射」显示 DirectWrite 按常规字重查询到的字体。应用还可能从缓存中选用其他字形。

操作中断时，Windows 可能已经登记了部分文件。请保留备份和暂存目录。若有文件等待重启，先重启，再点「重新核验」。

### 「网络和 Internet」里的英文变成了斜体

1. 在「验证与高级工具」点「重新核验」。如果提示「Segoe UI 斜体安装不完整」，记下缺少文件或注册项的字体文件名。
2. 打开 `%ProgramData%\WinFontStudio\Backups\baseline-original\fonts`，在本机首次备份中选中这些文件，右键选择「为所有用户安装」。
3. 重新打开 Windows「设置」查看效果。升级程序只会更改今后的默认选项，已移除的文件需要手动装回。

<details>
<summary>无法进入桌面时的离线恢复</summary>

在 Windows 恢复环境中打开「疑难解答 → 高级选项 → 命令提示符」。恢复环境中的盘符可能与平时不同。找到 Windows 分区下的 `ProgramData\WinFontStudio\Backups`，首次备份的目录名为 `baseline-original`。

运行快照中的 `WinRE-Restore.cmd` 可复制备份的字体文件并清理缓存。注册表和后来新增的字体需进入 Windows 后处理。替换包中的 `WinRE-Apply.cmd` 用于安装新字体。

**多系统电脑**上，v0.1.8 新生成的脚本检测到多个匹配的 Windows 分区时，会在写入前停止。旧备份中的脚本仍会自动选中第一个匹配的分区，可能选错盘。

</details>

## 检查更新

点左下角「检查更新」，可选「GitHub 直连」或「加速下载」。后者依次尝试 `gh-proxy.com`、`ghproxy.net` 和 GitHub。下载中再次点击可取消。

校验通过后，新版 EXE 会保存在 `%USERPROFILE%\Downloads`，文件名带版本号。退出旧版，再双击新文件。

<details>
<summary>手动核对下载文件</summary>

从[同一版本的发布页](https://github.com/yuantongkang/WinFontStudio/releases)下载 `SHA256SUMS.txt`。在下载目录打开 PowerShell，按实际文件名计算校验值。

```powershell
Get-FileHash .\WinFontStudio-win-x64.exe -Algorithm SHA256
```

将结果与清单中同名文件的 SHA-256 逐位比对。校验值不一致时请重新下载。

</details>

<details>
<summary>用 PowerShell 下载并启动</summary>

先退出旧版。[安装脚本](scripts/install.ps1)会自动选择架构，从镜像或 GitHub 下载并校验，随后**覆盖 `%USERPROFILE%\Downloads\WinFontStudio.exe` 并启动**。

```powershell
irm https://raw.githubusercontent.com/yuantongkang/WinFontStudio/main/scripts/install.ps1 | iex
```

</details>

## 卸载

删除程序后，已应用的字体设置仍然生效。如需撤销，请先还原备份，按提示重启并核验。确认没有等待重启的操作后，退出程序，删除下载的 EXE 和 `%LOCALAPPDATA%\WinFontStudio`。

`%ProgramData%\WinFontStudio` 里还保留着备份、下载的字体和暂存文件。需要保留的快照请先导出，再清理这个目录。

## 开发与反馈

在 Windows 11 上安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和 [Visual Studio C++ 桌面开发工具](https://learn.microsoft.com/zh-cn/dotnet/core/deploying/native-aot/)，在仓库根目录运行以下命令。

```powershell
.\scripts\build-win-x64.ps1 -Configuration Release -Runtime win-x64
```

输出文件为 `artifacts\win-x64-Release\WinFontStudio.exe`。构建 ARM64 版本时安装对应的 C++ 工具链，把 `-Runtime` 改为 `win-arm64`。

<details>
<summary>字体文件如何生成</summary>

程序先按目标字重选取同一字体家族的字形，重写 OpenType 的 `name` 和 `OS/2` 表，再按目标格式生成单字体文件或 TTC 字体集。只有可变字体时，可以用本机的 fontTools 生成静态字重。缺少可用字重时，多个粗细档位可能显示相同。

替换前会校验生成的文件，备份相关字体和注册表。默认通过 `MoveFileExW` 在下次启动时移动文件。重启后可用 DirectWrite 查看字体映射，用 SHA-256 核对文件内容。

</details>

[提交问题](https://github.com/yuantongkang/WinFontStudio/issues/new)时请附上 Windows 版本、程序版本、字体名称、操作步骤和报错原文。

项目代码采用 [MIT 许可证](LICENSE)。字体的商用和分发权限以各自的授权条款为准。

## Code signing policy

正式版由 [GitHub Actions](https://github.com/yuantongkang/WinFontStudio/actions/workflows/build.yml) 从版本标签构建。v0.1.9 未签名。

The signing workflow is configured for [SignPath.io](https://about.signpath.io) and the [SignPath Foundation](https://signpath.org). When enabled, signing requires manual approval.

- **Committers and reviewers:** [yuantongkang](https://github.com/yuantongkang)
- **Approvers:** [yuantongkang](https://github.com/yuantongkang)

## Privacy

程序不收集使用统计。下载字体时会访问字体提供方或指定的链接。手动检查更新时会访问 GitHub。使用加速下载时，第三方镜像会收到公开的下载地址和网络请求信息。

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

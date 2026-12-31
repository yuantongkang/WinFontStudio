# ![WinFont Studio · Windows 11 系统字体替换工具](docs/winfont-studio.png)

<p align="center"><strong>把喜欢的字体用在 Windows 11 的开始菜单、任务栏和文件资源管理器里。</strong></p>

<p align="center">
  <a href="https://github.com/yuantongkang/WinFontStudio/releases/latest/download/WinFontStudio-win-x64.exe"><img alt="下载 Windows x64 版，适合 Intel 和 AMD 电脑" src="https://img.shields.io/badge/%E4%B8%8B%E8%BD%BD_Windows_x64-Intel_%C2%B7_AMD-0969DA?style=for-the-badge&amp;labelColor=103465"></a>
  <a href="https://github.com/yuantongkang/WinFontStudio/releases/latest/download/WinFontStudio-win-arm64.exe"><img alt="下载 Windows ARM64 版，适合骁龙等 ARM 电脑" src="https://img.shields.io/badge/%E4%B8%8B%E8%BD%BD_Windows_ARM64-%E9%AA%81%E9%BE%99%E7%AD%89_ARM_%E7%94%B5%E8%84%91-166F83?style=for-the-badge&amp;labelColor=103465"></a>
</p>

<p align="center">
  <a href="https://github.com/yuantongkang/WinFontStudio/releases/latest">最新版本与校验文件</a> ·
  <a href="#替换系统字体">开始使用</a> ·
  <a href="#备份与还原">换回原字体</a> ·
  <a href="#常见问题">常见问题</a> ·
  <a href="#检查更新">更新</a> · <a href="#卸载">卸载</a> ·
  <a href="#english">English</a>
</p>

封面上的「永」和下面的样字，都取自 **WinFont Studio** 导出的字体文件。看「文件资源管理器」这七个字，笔画来自**霞鹜文楷**，字宽和行高沿用**微软雅黑**的设置。

![霞鹜文楷替换微软雅黑后的字样，包含文件资源管理器、简繁中文、英文和数字](docs/wenkai-sample.png)

默认用你选的字体覆盖原字体里共有的字形，保留原字体名、字宽和行高。新字体没收录的字，仍用原来的字形。程序不会另外安装你选的字体，也不会更改 Windows 的字体映射，除非你手动勾选相关选项。

## 替换系统字体

Intel 和 AMD 电脑下载 **x64**，骁龙等 ARM 电脑下载 **ARM64**。双击 EXE，按提示授予管理员权限即可，免安装。

### 先看样字

在「替换系统字体」里找到 **霞鹜文楷 · 标准版**，点「下载并加载」。留意预览最小一行里的 `I l 1` 和 `O 0`，看看能不能一眼分清。

程序里还可以下载 OPPO Sans、鸿蒙黑体、MiSans 和思源黑体。用本地字体时，直接拖入 TTF、OTF、TTC、ZIP 或文件夹。把同一款字体的常规、细体和粗体一起拖进来，程序会自动匹配字重。

**预览和「仅导出替换包」都不会修改系统字体。**

### 换掉微软雅黑，保留宋体

1. 先选「界面预设」，再点「编辑字体清单」。切换预设会重置勾选。
2. 保留微软雅黑常规、粗体和细体的勾选。取消勾选「宋体 / 新宋体」这一行，两款字体共用 `simsun.ttc`。
3. 想让英文用另一款字体，可以在 Segoe UI 对应的行点「指定字体」，单独选一个文件。

两个预设都会选中宋体、黑体和等线。默认的「全量替换」还包括 Arial、Calibri 等西文字体。系统图标和 Emoji 字体已锁定。

替换和导出都会跳过本机和备份里都找不到原件的字体，并列出文件名。如果所有替换项都缺少原件，程序会停止，不会把新字体改名后当作原件使用。

> [!IMPORTANT]
> 替换会修改系统文件和注册表，使用这些字体的文档、打印件和 PDF 也可能变样。损坏的字体可能影响登录或启动。第一次替换前，建议到「备份与还原」点「建立备份」，校验通过后用「导出 ZIP」另存到其他磁盘。

回到「替换系统字体」，点 **「备份并替换」**，核对范围后确认。标题栏、菜单等 6 项默认保留当前字号和字重。写入期间请保持窗口打开，完成后按提示重启。

<details>
<summary>查看 7 张界面截图</summary>

截图取自 v0.1.6，部分按钮名称和默认选项已更新。

![选择在线字体或导入本地文件](docs/screenshots/01-replace.png)
![在系统字体清单中按类别勾选](docs/screenshots/02-targets.png)
![分项调整字号和字重](docs/screenshots/03-metrics.png)
![调整 ClearType 和对比度](docs/screenshots/04-rendering.png)
![校验首次备份和管理历史快照](docs/screenshots/05-backup.png)
![查看字体映射和文件校验结果](docs/screenshots/06-verify.png)
![选择更新下载线路](docs/screenshots/07-update.png)

</details>

### 调整界面字号和 ClearType

- **放大右键菜单**　打开「界面字体微调」，把「菜单字体」从 9 pt 调到 11 pt，点「应用修改」。图标、标题栏和对话框的字号也可以单独调，无需替换字体文件。
- **调整小字的清晰度**　在「渲染与平滑」预览 ClearType、Gamma 和对比度，选好后点「应用到所有显示器」。多屏电脑会从显示器 1 读取初始强度和对比度。

## 备份与还原

每次替换前，程序都会留一份快照。比如从霞鹜文楷换成了 MiSans，想用回文楷，就在「备份与还原」里找到 **「更换为 MiSans 前」**，点「还原」。

点 **「还原到首次备份」** 可以恢复首次备份时的字体和注册表。如果那时已经换过字体，恢复的也是当时的版本。还原较早的本机快照会一并撤销后来的替换。

<details>
<summary>备份放在哪里？怎样导入 ZIP？</summary>

备份目录是 `%ProgramData%\WinFontStudio\Backups`。多份快照可能通过 NTFS 硬链接共用同一份字体文件，请勿直接编辑。

点快照旁的「导出 ZIP」可以另存一份完整备份。需要使用时，在「备份与还原」点「导入 ZIP」，核对导入的快照，再点「还原」并按提示重启。

</details>

<details>
<summary>进不了桌面时，怎样从 Windows 恢复环境还原字体？</summary>

1. 在 Windows 恢复环境打开「疑难解答 → 高级选项 → 命令提示符」。恢复环境中的盘符可能与平时不同，先确认 Windows 所在分区。
2. 找到该分区下的 `ProgramData\WinFontStudio\Backups`。首次备份的目录名为 `baseline-original`。
3. 运行所选备份里的 `WinRE-Restore.cmd`，复制备份的字体文件并清理缓存。注册表和后来新增的字体需进入 Windows 后处理。

**多系统电脑请先核对分区。** v0.1.8 起生成的脚本遇到多个匹配的 Windows 分区时会在写入前停止。更早的脚本会自动选中第一个匹配的分区，可能选错盘。

</details>

## 常见问题

**换完字体，为什么字体菜单里还写着「微软雅黑」？**

WinFont Studio 保留原字体名。应用照常请求「微软雅黑」时，读到的就是合并后的字形。在「验证与高级工具」里可以看「字体示例」，也可以从「当前字体映射」查看 DirectWrite 按常规字重找到的文件。

**有些应用或网页看起来没变化？**

先重新打开应用，再到「验证与高级工具」点「重新核验」，检查磁盘文件是否与上次替换记录一致。使用自带字体的应用、加载网页字体的网站可能保持原样。

**替换中断了怎么办？**

保留备份和暂存目录，打开「验证与高级工具」。有文件等待重启时，先重启，再点「重新核验」。需要撤销时，选择本次操作前的快照还原。

## 检查更新

点左下角「检查更新」，选择「GitHub 直连」或「加速下载」。加速下载依次尝试 `gh-proxy.com`、`ghproxy.net` 和 GitHub。下载中再次点击即可取消。

校验通过后，带版本号的 EXE 会保存在 `%USERPROFILE%\Downloads`。退出旧版，双击新文件。

**用旧版替换过字体？** 更新程序不会撤销旧版写入的字体映射。如果想恢复原来的映射，先[还原到更改前的备份](#备份与还原)，按提示重启，再用新版默认选项执行「备份并替换」。

<details>
<summary>手动校验下载文件</summary>

从[同一版本的发布页](https://github.com/yuantongkang/WinFontStudio/releases)下载 `SHA256SUMS.txt`，在下载目录打开 PowerShell。以 x64 版为例，运行以下命令。

```powershell
Get-FileHash .\WinFontStudio-win-x64.exe -Algorithm SHA256
```

核对清单中同名文件的 SHA-256。校验值不一致时请重新下载。

</details>

<details>
<summary>用 PowerShell 下载并启动</summary>

先退出旧版。[安装脚本](scripts/install.ps1)会自动选择架构，从镜像或 GitHub 下载并校验，随后**覆盖 `%USERPROFILE%\Downloads\WinFontStudio.exe` 并启动**。

```powershell
irm https://raw.githubusercontent.com/yuantongkang/WinFontStudio/main/scripts/install.ps1 | iex
```

</details>

## 卸载

删除 EXE 后，已经换上的字体仍然生效。想换回原字体，先[还原备份](#备份与还原)，按提示重启并核验。

确认没有等待重启的操作后，退出程序，删除下载的 EXE 和 `%LOCALAPPDATA%\WinFontStudio`。`%ProgramData%\WinFontStudio` 中还有备份、下载的字体和暂存文件，请先导出要保留的快照，再清理该目录。

## English

WinFont Studio is a portable **Windows 11 system font changer** with a Chinese interface. Download the [x64 EXE](https://github.com/yuantongkang/WinFontStudio/releases/latest/download/WinFontStudio-win-x64.exe) for Intel or AMD, or the [ARM64 EXE](https://github.com/yuantongkang/WinFontStudio/releases/latest/download/WinFontStudio-win-arm64.exe) for Windows on Arm. Run it as administrator.

Drag a font file, folder or ZIP into **替换系统字体** to preview it. Choose which fonts to keep in **系统字体清单**. By default, the app overlays shared glyphs onto the original fonts, preserving their names, spacing and missing-glyph coverage. It skips unavailable originals and does not install the selected font separately or change font mappings. Applying changes modifies system files and can modify the registry. Save a backup in **备份与还原**, click **备份并替换** and restart when prompted. To undo a change, click **还原** next to the snapshot taken before it.

## 开发与反馈

[提交问题](https://github.com/yuantongkang/WinFontStudio/issues/new)时，请附上 Windows 版本、程序版本、字体名和操作步骤。遇到进度停顿，请附上当时的步骤、已用时间和操作记录截图。

<details>
<summary>字形合并原理与实测数据</summary>

程序优先读取本机备份中的原字体，按 Unicode 匹配共有字符，再根据常用汉字估算缩放比例和垂直位置，并保留原字体的名称、字宽和行高。框线和容易变形的几何符号沿用原字形。TTC 字体集里的各个字面按字体族分别处理。

没有备份时，程序会读取本机系统字体。对于 Segoe UI Variable，两个预设都只覆盖主文件 `SegUIVar.ttf`，不再默认添加 Text、Display 和 Small 三个独立文件。需要这些文件时，在「系统字体清单」里单独勾选。勾选 FontLink、MS Shell Dlg 或统一 6 项界面字体时，程序会另外安装所选字体，供这些设置使用。

可变字体可以用本机的 fontTools 生成静态字重。可用字重不足时，多个粗细档位可能显示相同。

替换前会校验生成的文件，备份相关字体和注册表。默认通过 `MoveFileExW` 在下次启动时移动文件。替换包中的 `WinRE-Apply.cmd` 可在恢复环境中安装字体。

**样张实测**　「文件资源管理器」的 7 个字形全部替换成功，总字宽保持在 14,336 个设计单位，正好占 7 个全角字的位置。

**全量导出实测**　在 Windows 11 上用 v0.1.13 的内置引擎和 OPPO Sans 4.0 生成了 45 个字体文件。逐项核对的 718,082 处字宽全部保留。对新字体缺少的字符，检查了 47,872 个非复合字形，轮廓均与原件一致。

</details>

<details>
<summary>从源码构建</summary>

在 Windows 11 上安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和 [Visual Studio C++ 桌面开发工具](https://learn.microsoft.com/zh-cn/dotnet/core/deploying/native-aot/)，在仓库根目录运行以下命令。

```powershell
.\scripts\build-win-x64.ps1 -Configuration Release -Runtime win-x64
```

输出文件为 `artifacts\win-x64-Release\WinFontStudio.exe`。构建 ARM64 版本时安装对应的 C++ 工具链，把 `-Runtime` 改为 `win-arm64`。

</details>

项目代码采用 [MIT 许可证](LICENSE)。字体的商用和分发权限以各自的授权条款为准。

## Code signing policy

正式版由 [GitHub Actions](https://github.com/yuantongkang/WinFontStudio/actions/workflows/build.yml) 从版本标签构建。v0.1.14 未签名。

The signing workflow is configured for [SignPath.io](https://about.signpath.io) and the [SignPath Foundation](https://signpath.org). When enabled, signing requires manual approval.

- **Committers and reviewers:** [yuantongkang](https://github.com/yuantongkang)
- **Approvers:** [yuantongkang](https://github.com/yuantongkang)

## Privacy

程序不收集使用统计。下载字体时会访问字体提供方或指定的链接。手动检查更新时会访问 GitHub。使用加速下载时，第三方镜像会收到公开的下载地址和网络请求信息。

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

<p align="center">
  <img src="src/WinFontStudio.App/Assets/WinFontStudio.png" width="96" alt="WinFont Studio" />
</p>

<h1 align="center">WinFont Studio</h1>

<p align="center">
  Windows 11 系统字体替换、界面字号微调、显示清晰度优化与安全还原工具
</p>

## 界面预览

以下六张截图来自 Windows 11 上运行的 **WinFont Studio v0.1.6**，系统字体已替换为 OPPO Sans 4.0。左侧栏底部可以切换主题和[检查更新](#检查更新)。

### 1. 替换系统字体（内置字体下载或本地导入）
![替换系统字体](docs/screenshots/01-replace.png)

### 2. 系统字体清单（逐项勾选，图标字体自动锁定）
![系统字体清单](docs/screenshots/02-targets.png)

### 3. 界面字体微调（调整标题栏、桌面图标、菜单等字体与字号）
![界面字体微调](docs/screenshots/03-metrics.png)

### 4. 字体渲染与平滑（调整 ClearType、Gamma 与对比度）
![字体渲染与平滑](docs/screenshots/04-rendering.png)

### 5. 备份与还原（校验原版备份、管理快照与增量还原）
![备份与还原页面，原版备份的 63 个字体文件全部通过校验，另有 5 组注册表备份](docs/screenshots/05-backup.png)

### 6. 验证与高级工具（替换效果预览、文件校验与维护工具）
![验证与高级工具](docs/screenshots/06-verify.png)

## 下载

### 方式一：一行命令下载并打开（推荐）

打开 Windows 终端（PowerShell），下面的命令会从 GitHub 获取最新正式版 `SHA256SUMS.txt`，依次尝试 `gh-proxy.com`、`ghproxy.net` 和 GitHub 下载对应架构的 `WinFontStudio.exe`。文件校验通过后保存到「下载」文件夹并启动，全部失败会保留已有版本。执行前请确认脚本来源可信。

```powershell
irm https://raw.githubusercontent.com/yuantongkang/WinFontStudio/main/scripts/install.ps1 | iex
```

### 方式二：手动下载单文件 `.exe`

前往 [Releases](https://github.com/yuantongkang/WinFontStudio/releases) 直接下载单个 `.exe`，**不用解压、不用装运行库，双击就能用**：

- **`WinFontStudio-win-x64.exe`**：绝大多数 Intel / AMD 电脑（推荐）
- **`WinFontStudio-win-arm64.exe`**：ARM 处理器 Windows 11 电脑

> Windows 可能提示首次下载的程序尚未被识别。请先核对下载来源、版本和 `SHA256SUMS.txt`；如有疑问请停止运行。代码签名政策见 [Code signing policy](#code-signing-policy)。

### 检查更新

在左侧栏底部点击「检查更新」。程序按系统架构检查 GitHub 最新正式版，发现新版本后可选「加速下载」或「GitHub 直连」。加速模式依次尝试 `gh-proxy.com`、`ghproxy.net` 和 GitHub，下载时再次点击可取消。程序只信任 GitHub 官方 API 的 SHA-256 或该版本官方 `SHA256SUMS.txt`，不会从镜像获取校验依据。

校验通过的独立 EXE 会保存到 `%USERPROFILE%\Downloads`。关闭旧版后打开新版即可，不会自动执行或覆盖原程序。更新检查需要能访问 GitHub 的 API 或发布页，公共镜像无法保证在所有网络下都更快。

![WinFont Studio v0.1.5 检测到 v0.1.6，可选择加速下载、GitHub 直连或稍后更新](docs/screenshots/07-update.png)

### 卸载

本工具是绿色单文件，没有安装程序。需要移除时，先在软件「备份与还原」中还原原版字体，再删除 `WinFontStudio.exe` 和 `%LOCALAPPDATA%\WinFontStudio` 目录即可。

## 替换系统字体步骤（4 步搞定）

1. **打开软件并允许管理员权限**
   - 修改系统字体需要管理员权限，启动时点「是」放行即可。
2. **选择你想换成的字体**
   - 在首页「根源替换」里，可以直接点击下载内置的免费可商用字体（**OPPO Sans 4.0**、**华为鸿蒙黑体**、**小米 MiSans**、**思源黑体**、**霞鹜文楷**）；
   - 也可以直接把本地的 `.ttf / .otf / .ttc / .zip` 字体文件或字体文件夹拖进来。
3. **确认方案并点击「备份并替换」**
   - 首次替换会保存当前系统字体作为基线。若之前已经换过字体，这份备份会保留当时的状态。建议先将基线导出到其他磁盘，只还原自己信任的备份；
   - 想精细控制哪些字体要换、哪些保留，可以在左侧「系统字体清单」里按需勾选（系统图标和 Emoji 字体已自动锁定保护，不用担心图标变方块）。
4. **重启电脑，全系统生效**
   - 替换准备完成后按提示重启，在“验证与高级工具”检查文件校验和 DirectWrite 命中情况。自带字体的应用可能不受影响。
   - **想改回原版？** 打开左侧「备份与还原」，点「还原到原版字体」并重启即可恢复。

## Windows 11 换系统字体，后台到底要经历哪些步骤？（原理解析）

在 Windows 11 里，**不能**简单把新字体改个文件名直接覆盖进 `C:\Windows\Fonts`，否则轻则不生效、图标变方块，重则导致无法开机。一套安全完整的系统字体替换，底层需要依次完成以下 6 个步骤（WinFont Studio 已全部自动处理）：

1. **先备份原厂字库和字体注册表**
   - 替换前备份系统字体、`Fonts`、`FontLink`、`FontSubstitutes`、`WindowMetrics` 和已存在的 `Avalon.Graphics` 分支。新备份会记录字体和注册表文件的 SHA-256。`FontAssoc` 用于读取开机所需字体信息。
   - 首次备份保留完整基线。之后的快照按 SHA-256 匹配本机已有备份，内容一致时通过 NTFS 硬链接复用磁盘空间，不支持硬链接时自动复制。资源管理器仍会列出完整文件。删除某一快照不影响其他快照，导出 ZIP 也是完整副本。请勿手工编辑备份文件，硬链接共享同一份内容。旧快照不会被自动改写。
   - 应用内还原时，只有缺失或内容改变的字体会进入重启队列，未改变的注册表分支也会跳过。若全部一致，不清缓存、不要求重启。每份快照均附带应急恢复脚本（`WinRE-Restore.cmd`）。

2. **修改字体文件「内部名称」并封装成 Windows 识别的格式**
   - Windows 识别字体看的是字体文件内部的 OpenType 元数据，而不是文件名本身：
     - **重写 `name` 表**：把目标字体的英文名（`0x0409`）、简体中文名（`0x0804`）、繁体中文名（`0x0404`）准确写成系统原名（如 `Segoe UI`、`Microsoft YaHei` / `微软雅黑`、`SimSun` / `宋体`、`NSimSun` / `新宋体`、`SimHei` / `黑体`、`DengXian` / `等线`）。
     - **修正 `OS/2` 等元数据表**：匹配对应粗细（`usWeightClass` 100–700），确保简体中文代码页标记（`CP936`）开启，并移除修改后已失效的数字签名表（`DSIG`）；静态目标字体会剥离可变字体表（`fvar / gvar / STAT`），而 Windows 11 的可变界面字体（`SegUIVar*.ttf`）则保留可变轴。
     - **合并 `.ttc` 字体合集**：微软雅黑（`msyh.ttc`）、宋体（`simsun.ttc`）等系统字体其实是「一个文件里打包多个字面」的 `.ttc` 合集（例如 `simsun.ttc` 同时包含 `宋体` 和 `新宋体`），工具会自动生成表共享的双字面 `.ttc`。

3. **开机前安全检查（防蓝屏 & 防图标变方块）**
   - **防止简体中文开机蓝屏**：Windows 11 启动时，系统内核会读取注册表 `HKLM\SYSTEM\CurrentControlSet\Control\FontAssoc\Associated DefaultFonts` 来加载默认关联中文字体（简体中文系统指向 `simsun.ttc` 里的 `新宋体`）。如果 `simsun.ttc` 丢失了中文族名 `新宋体`，内核在启动阶段会直接蓝屏。因此工具在动手前会逐个检查二进制文件，确认包含匹配中文族名才会继续。
   - **锁定保护系统图标字体**：Windows 11 的窗口按钮、设置图标、复选框、Emoji 都依赖专门的图标字体（`Segoe Fluent Icons`、`Segoe MDL2 Assets`、`Segoe UI Emoji`、`Marlett`、`Symbol`），工具会强制跳过这些文件，避免界面图标全部变成方框。

4. **给新字体补齐系统开机读取权限（NTFS ACL）**
   - 这是 Windows 换字体最容易踩的坑：**在同一个盘（`C:`）内移动或重命名文件时，新文件会保留它原来的 NTFS 权限，而不会自动继承 `C:\Windows\Fonts` 的权限**。
   - 开机阶段，字体渲染进程（`fontdrvhost`）和字体缓存服务（`FontCache`）运行在受限系统账号下，如果新字体缺少它们的读取权限，就会开机加载失败。
   - 因此在替换前，工具会自动为每个待部署字体写入并核验全部 6 组开机必需权限：`SYSTEM`、`Administrators`、`Users`、`LOCAL SERVICE`、`ALL APPLICATION PACKAGES`（`S-1-15-2-1`）和 `ALL RESTRICTED APPLICATION PACKAGES`（`S-1-15-2-2`）。

5. **按文件安排下次启动时替换**
   - 进入注册表写入阶段后不能再取消。Windows 会逐项登记文件移动，整批操作没有统一回滚保证。若中途失败，请保留备份和暂存目录，核对待重启项目，避免连续提交多批替换。
   - 电脑正常运行时，系统字体正被桌面和各种软件锁住，无法直接覆盖。
   - 标准做法是调用 Windows API `MoveFileExW(..., MOVEFILE_DELAY_UNTIL_REBOOT)`，把「暂存新字体 → `C:\Windows\Fonts\目标字体`」登记到注册表 `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\PendingFileRenameOperations`。
   - 同时同步更新 `Fonts`、`FontLink`、`FontSubstitutes`、`WindowMetrics` 注册表，清理多余原生斜体，并清空旧的 `FontCache` 字体缓存。下次重启时，Windows 会话管理器（`SMSS`）会在桌面和字库加载之前，自动把新字体安全替换到位。

6. **重启后验收与防更新回写**
   - 重启进入桌面后，工具通过 Windows 原生 DirectWrite 接口（`dwrite.dll`）实时查询每个系统字体族当前实际命中的磁盘文件与字面编号，配合 Restart Manager（`rstrtmgr.dll`）排查文件占用进程；后续如果 Windows 更新把个别系统字体覆盖回微软默认，也可通过 SHA-256 校验一键发现并重新应用。

## 主要功能

- **一键全系统替换**：内置 OPPO Sans 4.0、华为鸿蒙黑体、小米 MiSans、思源黑体、霞鹜文楷等免费可商用字体直链，也支持导入本地任意字体文件或文件夹。
- **界面字号即时微调**：无需替换系统文件，就能直接调整标题栏、桌面图标、菜单、对话框、状态栏的字体与大小，即时生效。
- **字体清晰度与平滑调优**：调节 Windows ClearType、笔画浓淡和对比度，改善发虚、发细、发毛问题，提供浅色/深色背景实时预览。
- **高可靠备份与还原**：自动锁定原厂字体基线，支持备份压缩包导出/导入，并提供 Windows 高级启动恢复脚本。
- **效果验收与排查工具**：直观展示各系统字体当前实际渲染效果，支持查看哪些程序占用了字体以及修复字体权限。

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

- **Committers and reviewers:** [yuantongkang](https://github.com/yuantongkang)
- **Approvers:** [yuantongkang](https://github.com/yuantongkang)
- Release binaries are built by GitHub Actions from tagged commits and signed only after manual approval by the approver.

### Privacy

程序没有遥测、统计或后台自动检查更新。点击检查更新时访问 GitHub；选择加速下载时，第三方镜像会收到公开的发布文件地址和普通网络请求信息。下载字体时访问内置字体的官方地址或你填写的字体 URL。第三方服务适用各自的服务条款与隐私政策。

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

## 本地源码构建

环境要求：Windows 11 + [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。

```powershell
.\scripts\build-win-x64.ps1 -Configuration Release -Runtime win-x64
```

输出位于 `artifacts\win-x64-Release\WinFontStudio.exe`。

<p align="center">
  <img src="src/WinFontStudio.App/Assets/WinFontStudio.png" width="96" alt="WinFont Studio" />
</p>

<h1 align="center">WinFont Studio</h1>

<p align="center">
  原生 Windows 11 系统字体彻底替换、界面微调、渲染调优与安全备份还原工具
</p>

## 下载

### 方式一：一行命令直接下载并启动（推荐 · 免去浏览器「解除锁定」弹窗）

在 Windows 终端（PowerShell）中粘贴回车，自动识别架构下载最新版单文件 `WinFontStudio.exe` 到下载目录并立即启动：

```powershell
irm https://raw.githubusercontent.com/yuantongkang/WinFontStudio/main/scripts/install.ps1 | iex
```

### 方式二：直接下载单文件 `.exe`

前往 [Releases](https://github.com/yuantongkang/WinFontStudio/releases) 直接下载单个可执行文件，**无需解压、无需安装运行库，双击即用**：

- **`WinFontStudio-win-x64.exe`**：常规 Intel / AMD Windows 11 电脑（推荐）
- **`WinFontStudio-win-arm64.exe`**：ARM64 Windows 11 设备

> 提示：因个人开源项目未购买商业代码签名证书，通过浏览器下载后首次双击可能触发 Windows SmartScreen 提示，点「更多信息 → 仍要运行」即可；若遇到系统 SmartScreen 弹窗异常，使用上方方式一或右键文件「属性 → 勾选解除锁定」即可正常打开。

## 界面预览

以下截图均来自 Windows 11 实机运行（已应用 OPPO Sans 4.0 全系统替换效果）：

### 1. 根源替换（内置国内主流免费商用字体直链）
![系统字体根源替换](docs/screenshots/01-replace.png)

### 2. 系统字体替换清单（支持逐项勾选与图标字体锁定保护）
![系统字体替换清单](docs/screenshots/02-targets.png)

### 3. 界面字体微调（WindowMetrics 6 项即时同步）
![界面字体微调](docs/screenshots/03-metrics.png)

### 4. 字体渲染与平滑调优（ClearType / Gamma / DirectWrite）
![字体渲染与平滑调优](docs/screenshots/04-rendering.png)

### 5. 备份与一键还原中心（出厂基线保护与独立快照校验）
![备份与一键还原中心](docs/screenshots/05-backup.png)

### 6. 系统验收与 Windows 11 高级工具（DirectWrite 实景对照与进程扫描）
![系统验收与高级工具](docs/screenshots/06-verify.png)

## 功能概览

1. **根源系统字体彻底替换**
   - 内置纯 C# OpenType/TrueType 二进制重写引擎（`SfntFont`、`NameTableEditor`、`TtcBuilder`）：重写 `name`（含英文 `0x0409` + 简中 `0x0804` + 繁中 `0x0404`）、`OS/2`、`head`、`post`，剥离失效 `DSIG`，并生成表共享双 Face `.ttc`。
   - 原生支持 Windows 11 `Segoe UI Variable`（`SegUIVar.ttf` + `Small/Text/Display` 独立可变族）与 `Segoe UI` 全权重替换、原生斜体清理（自动合成斜体）。
   - 严格锁定保护系统图标/符号字体（`Segoe Fluent Icons` / `MDL2 Assets` / `Emoji` / `Symbol` / `Marlett` 等），防止系统图标变方块。
   - 默认采用 `MoveFileExW(MOVEFILE_DELAY_UNTIL_REBOOT)` 启动前原子替换，无需强杀工作进程；同时支持强制热替换、**独立替换字体包导出**及 **WinRE 高级启动离线脚本（`WinRE-Apply.cmd`）**。

2. **内置国内主流免费可商用字体一键下载**
   - **OPPO Sans 4.0（可变字体）** — 官方直链（15.6 MB ZIP）
   - **HarmonyOS Sans（华为鸿蒙黑体）** — 华为官方直链（49.7 MB ZIP，自动匹配 SC 多静态字重）
   - **MiSans（小米澎湃 OS 字体）** — 小米官方直链（217 MB ZIP，含 10 静态字重 + 可变字体）
   - **思源黑体 / Noto Sans CJK SC（VF）** — GitHub 直链（34.5 MB TTF）
   - **霞鹜文楷 · 屏幕阅读版 / 标准版** — GitHub 直链（~25 MB TTF）
   - 支持任意自定义 URL、本地 `.ttf/.otf/.ttc/.zip` 拖放或多字重文件夹加载。

3. **界面字体即时微调（noMeiryoUI / DesktopOK 风格）**
   - 统一设定或分项调整标题栏、桌面图标、菜单、消息框/对话框、小标题、状态栏 6 项字体与字号（pt），即时广播生效，一键恢复 Windows 11 默认。

4. **字体渲染与平滑调优（MacType 风格）**
   - 调节 ClearType / 灰度平滑、RGB/BGR 子像素排列、笔画浓度 Gamma（1000–2200）及 DirectWrite `Avalon.Graphics` 对比度增强，提供浅色/深色双背景实景对比。

5. **高可靠备份与一键还原体系**
   - **锁定出厂基线（Golden Baseline）**：首次修改前自动将原始微软字体与 5 组注册表备份至 `C:\ProgramData\WinFontStudio\Backups\baseline-original\`，默认锁定防误删，反复换字体后仍可无损回滚。
   - **每次部署独立快照**：完整原字体 + SHA-256 校验清单 + 5 组 `.reg` + **`EmergencyRestore.ps1`** + 自动识别系统盘符的 **`WinRE-Restore.cmd`**（支持在 Windows 11 高级启动恢复命令行中一键离线恢复）。
   - 支持备份 ZIP 导出/导入、重启后一键恢复 `NT SERVICE\TrustedInstaller` 标准字体 ACL。

6. **Windows 11 原生诊断与验收**
   - 直接调用 `dwrite.dll`（DirectWrite COM）实时解析每个系统字体族当前命中的磁盘文件与 TTC Face 编号。
   - 调用 `rstrtmgr.dll`（Restart Manager）扫描当前占用系统字体的 Windows 进程。
   - 核验磁盘 SHA-256，及时发现 Windows 更新回写漂移。

## 字体替换技术流程

WinFont Studio 采用「**二进制字库重写 → 双重安全校验 → 启动前原子落盘**」的 6 阶段流程，确保在不破坏系统稳定性的前提下完成全系统替换：

1. **源字体加载与解析**
   - 从内置官方直链或本地 `.ttf / .otf / .ttc / .zip`、多字重文件夹加载源字体。
   - 通过 `FontInspector` 解析 OpenType SFNT 表，自动识别字重分布、可变字体轴（`fvar`）以及简/繁体中文字符覆盖度。

2. **出厂基线锁定与独立快照备份**
   - 首次替换前自动将原始微软系统字体与 5 组注册表项备份至 `C:\ProgramData\WinFontStudio\Backups\baseline-original\` 并锁定，防止反复换字体后丢失原版文件。
   - 每次部署额外生成独立快照目录（含原字体、SHA-256 校验清单、5 组 `.reg`、`EmergencyRestore.ps1` 与自动识别系统盘符的 `WinRE-Restore.cmd`）。

3. **纯 C# OpenType 二进制重写与打包**
   - 采用 Copy-on-Write 复用不可变字形表，大幅降低内存占用并提速打包。
   - 重写 `name` 表（完整写入英文 `0x0409`、简体中文 `0x0804`、繁体中文 `0x0404`，保留 `宋体 / 新宋体 / 微软雅黑 / 黑体 / 等线` 等关键中文族名）。
   - 修正 `OS/2`（含 `usWeightClass` 与 `CP936` 位 18）、`head`、`post`，剥离失效的 `DSIG` 签名；静态字体目标自动剥离可变字体表（`fvar / gvar / STAT`）。
   - 构建表共享的双 Face `.ttc`（`msyh`、`simsun`、`msjh`），并生成 Windows 11 专属可变界面字体族（`SegUIVar` 及 `Small / Text / Display`）。

4. **开机安全双重 Fail-Closed 校验（任一项不通过即中止，绝不修改系统）**
   - **内核 `FontAssoc` 校验**：实时读取 `HKLM\SYSTEM\CurrentControlSet\Control\FontAssoc\Associated DefaultFonts`（简体中文系统为 `simsun.ttc` → `新宋体`），二进制验证待替换字库包含匹配中文族名，彻底防止 `win32kfull.sys` 启动阶段蓝屏。
   - **进程内 6-SID ACL 授权与校验**：由于同分区（`C:`）`MoveFileExW` 会保留源文件的 NTFS 权限而不会继承 `C:\Windows\Fonts`，部署前通过 `SeTakeOwnershipPrivilege` + `FileSecurity` 在进程内毫秒级赋予并核验全部 6 组开机必需 SID（`SYSTEM`、`Administrators`、`Users`、`LOCAL SERVICE`、`ALL APPLICATION PACKAGES`、`ALL RESTRICTED APPLICATION PACKAGES`），避免 `fontdrvhost`（UMFD）与 `FontCache` 启动时拒访。

5. **原子替换与系统联动**
   - 自动跳过受保护的系统图标与符号字体（`Segoe Fluent Icons`、`Segoe MDL2 Assets`、`Segoe UI Emoji`、`Marlett`、`Symbol`），防止系统界面图标变方块。
   - 同步更新 `Fonts`、`FontLink`、`FontSubstitutes` 与 `WindowMetrics` 注册表，清理多余原生斜体并触发字体缓存重建。
   - 通过 `MoveFileExW(MOVEFILE_DELAY_UNTIL_REBOOT)` 写入 `PendingFileRenameOperations`，重启阶段由 Windows `SMSS` 在字库被进程锁定前完成原子落盘替换（亦支持热替换与 WinRE 离线脚本）。

6. **重启后验收与一键回滚**
   - 通过原生 `dwrite.dll`（DirectWrite COM）实时探测各系统字体族当前命中的磁盘文件与 TTC Face，配合 `rstrtmgr.dll` 进程占用扫描与 SHA-256 核验，随时发现 Windows 更新回写漂移并一键还原。

## 本地源码构建

环境要求：Windows 11 + [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（基于 Windows App SDK 2.7 / WinUI 3）。

```powershell
.\scripts\build-win-x64.ps1 -Configuration Release -Runtime win-x64
```

输出位于 `artifacts\win-x64-Release\WinFontStudio.exe`。

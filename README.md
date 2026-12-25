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

```mermaid
flowchart TD
    A["1. 源字体加载与解析\n内置直链 / 本地 TTF·OTF·TTC·ZIP / 多字重目录"] --> B["FontInspector 解析 SFNT 表\n检测字重分布 · 可变轴 fvar · 简繁 CJK 覆盖"]
    B --> C["2. 备份与防丢快照\n首次锁定 Golden Baseline + 本次部署独立快照\n原字体 · SHA-256 · 5 组 .reg · WinRE-Restore.cmd"]

    C --> D["3. 纯 C# OpenType 二进制重写引擎\nCopy-on-Write 共享不可变字形表"]
    D --> D1["重写 name 表\n英文 0x0409 + 简中 0x0804 + 繁中 0x0404\n(宋体 / 新宋体 / 微软雅黑 / 黑体 / 等线)"]
    D --> D2["修正 OS/2 · head · post\n保障 CP936 位 18 · 剥离失效 DSIG\n静态字体剥离 fvar / gvar / STAT"]
    D --> D3["构建双 Face 表共享 TTC\nmsyh / simsun / msjh\n+ Win11 可变字体族 SegUIVar*"]

    D1 --> E
    D2 --> E
    D3 --> E

    E{"4. 开机安全双重 Fail-Closed 校验\n任一失败立即中止，不修改系统"}
    E -- "闸门 A: 校验内核 FontAssoc\n验证 simsun.ttc 含中文族名「新宋体」\n防 win32kfull.sys 启动蓝屏" --> E1["通过"]
    E -- "闸门 B: 进程内 6-SID ACL 授权与核验\nSYSTEM / Admins / Users / LocalService\nALL APPLICATION PACKAGES / RESTRICTED\n防 UMFD 与 FontCache 拒访" --> E2["通过"]

    E1 --> F
    E2 --> F

    F["5. 原子部署与系统联动\n跳过受保护图标字体 (Fluent Icons / Emoji / Symbol)"]
    F --> F1["写入暂存目录并登记\nMoveFileExW (DELAY_UNTIL_REBOOT)\nPendingFileRenameOperations"]
    F --> F2["联动注册表\nFonts · FontLink · FontSubstitutes · WindowMetrics\n清理原生斜体 · 重建 FontCache"]

    F1 --> G["6. 系统重启阶段\nWindows SMSS 在字库锁定前完成原子落盘替换"]
    F2 --> G
    G --> H["7. 开机验收与可逆回滚\nDirectWrite (dwrite.dll) 实景探测 · SHA-256 核验\n一键还原出厂基线 / WinRE 离线恢复"]
```

**关键设计说明：**
- **为什么不是简单改名覆盖？** Windows 11 的 GDI、DirectWrite 与内核 `win32kfull.sys` 通过字体内部 OpenType `name` 表（含 `0x0804` 简体中文族名）、`OS/2` 字符集位（CP936）和双 Face `.ttc` 索引来识别系统字体。简单改文件名无法生效，缺失 `新宋体` 中文族名甚至会导致简体中文 Windows 11 在启动阶段蓝屏。
- **为什么同卷替换前必须预写 6 组 SID 权限？** `MoveFileExW` 在同一分区（`C:`）移动文件时会**保留源文件的 NTFS ACL** 而不会继承 `C:\Windows\Fonts` 的权限。WinFont Studio 在进程内通过 `SeTakeOwnershipPrivilege` + `FileSecurity` 毫秒级赋予并校验全部 6 组开机必需 SID，彻底避免 `fontdrvhost`（UMFD）与 `FontCache` 启动时权限拒绝。
- **为什么需要锁定保护图标字体？** `Segoe Fluent Icons`、`Segoe MDL2 Assets`、`Segoe UI Emoji`、`Marlett`、`Symbol` 承载了窗口最小化/关闭按钮与系统设置图标，工具已强制锁定保护，绝不会被误替换导致方块乱码。

## 本地源码构建

环境要求：Windows 11 + [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（基于 Windows App SDK 2.7 / WinUI 3）。

```powershell
.\scripts\build-win-x64.ps1 -Configuration Release -Runtime win-x64
```

输出位于 `artifacts\win-x64-Release\WinFontStudio.exe`。

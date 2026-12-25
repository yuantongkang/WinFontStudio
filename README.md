# WinFont Studio (WinUI 3)

[![Build and Release WinFontStudio](https://github.com/yuantongkang/WinFontStudio/actions/workflows/build.yml/badge.svg)](https://github.com/yuantongkang/WinFontStudio/actions/workflows/build.yml)

基于 **Windows App SDK 1.8 / WinUI 3 (.NET 8)** 构建的原生 Windows 11 系统字体彻底替换、界面微调、渲染调优与安全备份还原工具。

## 下载与自动构建（GitHub Actions）

- 每次推送到 `main` 分支，GitHub Actions 会自动在 `windows-latest` 上运行核心引擎单元测试并构建独立绿色版（`win-x64` 与 `win-arm64`，内置 Windows App Runtime 与 .NET 8，解压即用）。
- 前往仓库的 [Actions](https://github.com/yuantongkang/WinFontStudio/actions) 或 [Releases](https://github.com/yuantongkang/WinFontStudio/releases) 下载 `WinFontStudio-win-x64.zip`（或 `win-arm64.zip`），解压后运行 `WinFontStudio.exe` 即可。

## 功能概览（融合四类经典字体工具优势）

1. **根源系统字体彻底替换（FontsReplace 思路 + 原生 OpenType 二进制引擎）**
   - 内置纯 C# OpenType/TrueType 二进制重写引擎（`SfntFont`、`NameTableEditor`、`TtcBuilder`）：重写 `name`（含英文 `0x0409` + 简中 `0x0804` 如“微软雅黑/宋体/黑体/等线” + 繁中 `0x0404`）、`OS/2`、`head`、`post`，剥离失效 `DSIG`，并生成带 SHA-256 表共享的双 Face `.ttc`。
   - 原生支持 Windows 11 `Segoe UI Variable`（`SegUIVar.ttf` + `Small/Text/Display` 独立可变族）与 `Segoe UI` 全权重替换、原生斜体清理（自动合成斜体）。
   - 严格锁定保护系统图标/符号字体（`Segoe Fluent Icons` / `MDL2 Assets` / `Emoji` / `Symbol` / `Marlett` 等），杜绝系统图标变方块。
   - 默认采用 `MoveFileExW(MOVEFILE_DELAY_UNTIL_REBOOT)` 启动前原子替换，无需强杀用户工作进程；亦支持热替换+锁定自动降级重启。
   - 支持**仅导出独立替换字体包**。

2. **内置国内主流免费可商用字体一键下载**
   - **OPPO Sans 4.0（可变字体）** — 官方直链（15.6 MB ZIP）
   - **HarmonyOS Sans（华为鸿蒙黑体）** — 华为开发者官网直链（49.7 MB ZIP，自动识别 SC 多静态字重并映射）
   - **MiSans（小米澎湃 OS 字体）** — 小米官网直链（217 MB ZIP，含 10 静态字重 + 可变字体）
   - **思源黑体 / Noto Sans CJK SC（VF）** — GitHub 直链（34.5 MB TTF）
   - **霞鹜文楷 · 屏幕阅读版 / 标准版** — GitHub Release 直链（~25 MB TTF）
   - 支持任意自定义 URL、本地 `.ttf/.otf/.ttc/.zip` 拖放或多字重文件夹加载。

3. **界面字体即时微调（noMeiryoUI / DesktopOK 风格）**
   - 支持「统一设定全部 6 项」和「分项微调」（标题栏、桌面图标、菜单、消息框/对话框、小标题、状态栏）的字体家族、字号（pt）与字重。
   - 通过 `SystemParametersInfoW` + `WM_SETTINGCHANGE` 即时广播生效，支持一键恢复 Windows 11 默认（Microsoft YaHei UI 9pt）。

4. **字体渲染与平滑调优（MacType 风格）**
   - 调节 ClearType / 灰度平滑、RGB/BGR 子像素排列、笔画浓度 Gamma（1000–2200）及 DirectWrite `Avalon.Graphics` 对比度增强。
   - 内置「类 macOS / MacType 饱满锐利预设」与「Windows 11 默认预设」，并检测本机 MacType 状态，提供浅色/深色双背景多字号实景对比。

5. **高可靠备份与一键还原体系**
   - **锁定出厂基线（Golden Baseline）**：首次替换前自动将原始微软系统字体与 5 组注册表备份至 `C:\ProgramData\WinFontStudio\Backups\baseline-original\`，默认锁定防误删，反复换字体后仍可无损回到系统出厂状态。
   - **每次部署独立快照**：完整原字体 + SHA-256 清单 + 5 组 `.reg`（`Fonts`、`FontSubstitutes`、`FontLink`、`WindowMetrics`、`Avalon.Graphics`）+ 独立 **`EmergencyRestore.ps1`** 应急恢复脚本（即使进安全模式/命令行也可一键恢复）。
   - 支持 SHA-256 备份完整性校验、备份 ZIP 导出/导入、以及重启后一键还原 `NT SERVICE\TrustedInstaller` 标准字体 ACL（避免永久 `Everyone:F` 安全降级）。

## 项目结构

```text
WinFontStudio/
├── WinFontStudio.sln
├── scripts/build-win-x64.ps1        # Windows 一键测试与独立打包脚本
├── src/
│   ├── WinFontStudio.Core/          # 跨平台 .NET 8 核心引擎（OpenType/TTC/注册表/备份还原/Metrics/渲染）
│   └── WinFontStudio.App/           # WinUI 3 (Windows App SDK 1.8) Unpackaged 桌面应用（含 UAC 提权）
└── tests/
    └── WinFontStudio.Core.Tests/    # xUnit 单元测试（含真实 OPPO Sans 4.0 二进制重写测试）
```

## 在 Windows 上构建与运行

环境要求：Windows 10 2004+ / Windows 11，安装 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（或 Visual Studio 2022 含「Windows 应用 SDK C# 模板」工作负载）。

```powershell
# 一键运行核心单测并发布独立运行的 WinFontStudio.exe（无需预装 Windows App Runtime）
.\scripts\build-win-x64.ps1 -Configuration Release -Runtime win-x64
```

生成产物位于 `artifacts\win-x64-Release\WinFontStudio.exe`（启动时自动请求 UAC 管理员权限）。

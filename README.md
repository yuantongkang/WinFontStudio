# WinFont Studio

原生 Windows 11 系统字体彻底替换、界面微调、渲染调优与安全备份还原工具。

## 下载

前往 [Releases](https://github.com/yuantongkang/WinFontStudio/releases) 按需选择下载：

- **`WinFontStudio-win-x64-portable.zip`（推荐 · 免安装绿色版）**：已内置精简运行时，解压即运行 `WinFontStudio.exe`（ARM64 设备选 `win-arm64-portable.zip`）。
- **`WinFontStudio-win-x64-lite.zip`（超轻量版）**：体积仅几 MB，适合系统已安装 .NET 10 Desktop Runtime 与 Windows App Runtime 的机器。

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

## 本地源码构建

环境要求：Windows 11 + [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（基于 Windows App SDK 2.7 / WinUI 3）。

```powershell
.\scripts\build-win-x64.ps1 -Configuration Release -Runtime win-x64
```

输出位于 `artifacts\win-x64-Release\WinFontStudio.exe`。

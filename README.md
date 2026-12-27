<p align="center">
  <img src="src/WinFontStudio.App/Assets/WinFontStudio.png" width="88" alt="WinFont Studio">
</p>

<h1 align="center">WinFont Studio</h1>

<p align="center">
  Windows 11 系统字体工具，支持字体替换、字号调整、渲染设置和备份还原。
</p>

<p align="center">
  <a href="https://github.com/yuantongkang/WinFontStudio/releases/latest/download/WinFontStudio-win-x64.exe"><img alt="下载 Windows x64 版，适合 Intel 和 AMD 电脑" src="https://img.shields.io/badge/%E4%B8%8B%E8%BD%BD_Windows_x64-Intel_%C2%B7_AMD-0969DA?style=for-the-badge"></a>
  <a href="https://github.com/yuantongkang/WinFontStudio/releases/latest/download/WinFontStudio-win-arm64.exe"><img alt="下载 Windows ARM64 版，适合骁龙等 ARM 电脑" src="https://img.shields.io/badge/%E4%B8%8B%E8%BD%BD_Windows_ARM64-%E9%AA%81%E9%BE%99%E7%AD%89_ARM_%E7%94%B5%E8%84%91-475569?style=for-the-badge"></a>
</p>

<p align="center">
  <a href="https://github.com/yuantongkang/WinFontStudio/releases/latest">最新正式版</a> ·
  <a href="#第一次换字体">上手指南</a> ·
  <a href="#备份与还原">怎么换回来</a> ·
  <a href="#检查更新">国内加速</a> ·
  <a href="LICENSE">MIT 开源</a>
</p>

![WinFont Studio 首页：选择 OPPO Sans、鸿蒙黑体、MiSans、思源黑体或霞鹜文楷，也可导入本地字体](docs/screenshots/01-replace.png)

<p align="center"><i>Windows 11 实机截图 · WinFont Studio v0.1.6 · 界面文字使用 OPPO Sans 4.0</i></p>

## 替换范围

默认的「全量替换」会改动 Windows 界面字体，也会替换 Arial、Calibri 等网页和文档常用的字体。只想换菜单、任务栏和对话框的字体，选「仅替换系统界面字体」。

两种预设都能在「系统字体清单」里逐项调整。系统图标和 Emoji 已锁定。应用自带的字体、网页单独加载的字体不受影响。

替换后，字体名会保留。比如用 OPPO Sans 换掉微软雅黑，Word 的字体栏里仍写着「微软雅黑」，正文显示的是 OPPO Sans 的字形。

<details>
<summary><strong>字体清单、字号和渲染设置截图</strong></summary>

**系统字体清单**

![按分类选择替换目标，查看已选、清理和锁定数量](docs/screenshots/02-targets.png)

**界面字体微调** · 只改菜单或标题栏的字号，可以在这里分项调整。

![统一设置或逐项调整界面字体、字号和字重](docs/screenshots/03-metrics.png)

**渲染与平滑** · 调整 ClearType、Gamma 和对比度。

![切换字体平滑方式、子像素排列并调整 Gamma 和对比度](docs/screenshots/04-rendering.png)

</details>

## 第一次换字体

**大多数电脑选 [x64 下载](https://github.com/yuantongkang/WinFontStudio/releases/latest/download/WinFontStudio-win-x64.exe)**。骁龙等 ARM 电脑选 [ARM64 下载](https://github.com/yuantongkang/WinFontStudio/releases/latest/download/WinFontStudio-win-arm64.exe)。拿不准时，到 Windows「设置 → 系统 → 系统信息」查看「系统类型」。下载的是单个 `.exe`，不用解压或另装运行库。

> [!IMPORTANT]
> 程序启动时需要管理员权限。替换系统字体会修改系统文件和注册表，操作异常可能影响登录或启动。第一次使用，建议先到「备份与还原」点击「建立备份」，校验通过后把 ZIP 导出到另一块磁盘。

1. 在「替换系统字体」点「下载并加载」，或拖入字体文件（TTF、OTF、TTC）、ZIP 或文件夹。加载后可以先看预览。
2. 选好范围，在「系统字体清单」核对勾选项。单独给某一项换字体，点该行的「指定字体」。
3. 回到「替换系统字体」，点「备份并替换」。程序会先保存快照，开始写入系统设置后就无法取消了。
4. 看到重启提示后，保存手头的工作并重启电脑。重启后可在「验证与高级工具」核对结果。

<details>
<summary><strong>查看字体映射和文件校验</strong></summary>

![验证与高级工具：对比中英文示例，查看系统字体映射](docs/screenshots/06-verify.png)

「当前字体映射」显示 Windows 为每个字体名称找到的文件。「重新核验」会比较磁盘文件和最近一次替换或还原的记录。Windows 更新后如果字体变了，也可以在这里检查。

如果操作中途报错，请保留备份和暂存目录，先检查是否已有字体在等待重启，避免重复提交替换。Windows 逐个登记文件移动，整批操作无法保证一起回滚。

</details>

## 备份与还原

撤销上一次替换，在「备份与还原」里找到对应的快照，点「还原」。要撤销历次替换，点「还原到首次备份」。

首次备份保存的是当时电脑上的字体。此前用其他工具换过的字体也会一并保存。

![备份与还原：实机校验通过，63 个字体文件完整，另有 5 组注册表备份](docs/screenshots/05-backup.png)

### 增量备份

从 **v0.1.6** 开始，内容相同的字体可以共用一份磁盘空间。用 56 个真实字体文件在 Windows 11 的 NTFS 临时目录中测试，结果如下：

| 场景 | 实际处理 |
| :--- | :--- |
| 56 个字体都没变，再备份一次 | 复用 56 个，新增 **0 个**字体副本，少复制约 **233.5 MiB** |
| 改动 1 个字体，再备份 | 复用 55 个，只复制 **1 个** |
| 1 个字体改变、1 个缺失，再还原 | 只还原 **2 个**，复查剩余差异为 **0** |

还原也会跳过内容相同的注册表分支。全部一致时，不清缓存，也不要求重启。

<details>
<summary><strong>快照、ZIP 导出与离线恢复</strong></summary>

NTFS 硬链接让不同快照各自保留完整的文件列表，同时共享相同的内容。删除一份快照不会让其他快照丢失字体。**请勿手动编辑备份文件**，修改共享内容会影响引用它的快照。

旧备份仍可使用，不会自动改写或删除。不支持硬链接时会自动复制。导出的 ZIP 始终包含完整副本，可以独立保存。请只还原来源可信的备份。

每份备份都附带 `EmergencyRestore.ps1` 和 `WinRE-Restore.cmd`。无法正常进入桌面时，可在 Windows 恢复环境中使用后者恢复字体文件。多系统电脑请先确认目标 Windows 分区。

</details>

## 检查更新

点击左下角的「检查更新」，程序会按电脑架构查找 GitHub 最新正式版。**加速下载**会依次尝试 `gh-proxy.com`、`ghproxy.net` 和 GitHub；也可以直接选 **GitHub 直连**。下载中再次点击可取消。

![从 v0.1.5 检测到 v0.1.6，提供加速下载、GitHub 直连和稍后更新](docs/screenshots/07-update.png)

程序从 GitHub 官方 API 或该版本的 `SHA256SUMS.txt` 获取校验值。校验通过后，新版会保存到 `%USERPROFILE%\Downloads`。关闭旧版，再打开新下载的 EXE 即可。程序不会自动运行新版或覆盖旧版。

<details>
<summary><strong>用 PowerShell 下载并启动</strong></summary>

先查看[安装脚本](scripts/install.ps1)，确认来源和内容可信后，在 PowerShell 运行：

```powershell
irm https://raw.githubusercontent.com/yuantongkang/WinFontStudio/main/scripts/install.ps1 | iex
```

脚本会从 GitHub 获取正式版校验值，依次尝试两条镜像线路和 GitHub。校验通过后会**替换下载目录中的同名 `WinFontStudio.exe` 并启动**。全部失败会保留已有版本。脚本和官方校验值仍需能访问 GitHub。

</details>

<details>
<summary><strong>Windows 提示无法识别应用，如何核对下载文件？</strong></summary>

从[同一版本的发布页](https://github.com/yuantongkang/WinFontStudio/releases)下载 `SHA256SUMS.txt`。在下载目录打开 PowerShell，按实际文件名运行：

```powershell
Get-FileHash .\WinFontStudio-win-x64.exe -Algorithm SHA256
```

对照清单中同一文件名的校验值。来源不明或校验不一致时，请勿运行。SHA-256 可以核对文件内容，发布者身份请另行查看[代码签名说明](#code-signing-policy)。

</details>

## 常见问题

**如何只预览或导出？**

加载字体后就能看预览。点「仅导出替换包」可保存生成的文件，这两步都不会改动系统字体。

**下载的字体可以商用吗？**

请以各款字体的授权条款为准。WinFont Studio 的 [MIT 许可证](LICENSE) 适用于项目代码，不授予第三方字体的使用或分发权。

**怎么卸载？**

先还原想保留的字体状态，按提示重启并检查结果，再删除下载的 EXE 和 `%LOCALAPPDATA%\WinFontStudio`。删除程序不会撤销已应用的修改。备份保存在 `%ProgramData%\WinFontStudio\Backups`，建议保留一份已校验的副本。

[提交 Issue](https://github.com/yuantongkang/WinFontStudio/issues/new) 时请附上 Windows 版本、软件版本、字体名称和复现步骤。截图前请遮住个人信息。

## 技术原理

<details>
<summary><strong>从生成字体包到重启生效，程序做了什么？</strong></summary>

1. **记录替换前的状态。** 备份目标字体并导出 `Fonts`、`FontLink`、`FontSubstitutes`、`WindowMetrics` 和已存在的 `Avalon.Graphics` 分支。新备份记录 SHA-256，便于还原前核验。
2. **生成 Windows 能识别的字体。** 重写 OpenType `name` 表中的中英文名称，调整 `OS/2` 字重和样式标记，移除失效的 `DSIG`。对于 `simsun.ttc` 等合集，保留「宋体」「新宋体」等多个名称，并让它们共享相同的字形数据。
3. **匹配粗细。** 优先使用同一字体家族中最接近的现有字重。只有可变字体时，可选用本机 Python 和 fontTools 生成指定字重。没有 fontTools 时，静态目标可能沿用默认字形，粗细差异会受限。
4. **检查启动所需条件。** 校验字体结构和校验和，依据 `FontAssoc` 检查系统需要的字体族名，并核验暂存文件的读取权限。跳过受保护的图标、符号及 Emoji 字体。
5. **安排替换。** 按所选选项更新字体映射、回退顺序和界面字体。默认通过 `MoveFileExW` 登记下次启动时的文件移动，避免直接覆盖正在使用的字体。可按需清理字体缓存。
6. **核验结果。** 通过 DirectWrite 查询字体对应的文件和字面编号，使用 SHA-256 检查文件变化，并可通过 Restart Manager 查看占用字体的程序。

</details>

## 本地源码构建

在 Windows 11 上安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和支持 NativeAOT 的 [Visual Studio C++ 桌面开发工具](https://learn.microsoft.com/zh-cn/dotnet/core/deploying/native-aot/)，在仓库根目录运行：

```powershell
.\scripts\build-win-x64.ps1 -Configuration Release -Runtime win-x64
```

输出文件：`artifacts\win-x64-Release\WinFontStudio.exe`。构建 ARM64 版时，将 `-Runtime` 改为 `win-arm64`，并安装相应的 ARM64 工具链。

## Code signing policy

正式版由 [GitHub Actions](https://github.com/yuantongkang/WinFontStudio/actions/workflows/build.yml) 从版本标签构建。**v0.1.7 未启用 SignPath 签名**。具体版本的签名状态请以该版本的构建记录和文件数字签名为准。

The signing workflow is configured for [SignPath.io](https://about.signpath.io) and the [SignPath Foundation](https://signpath.org). When enabled, signing requires manual approval.

- **Committers and reviewers:** [yuantongkang](https://github.com/yuantongkang)
- **Approvers:** [yuantongkang](https://github.com/yuantongkang)

## Privacy

程序没有遥测、使用统计或后台自动检查更新。主动下载字体时，程序会访问字体提供方或你填写的地址。检查更新时会访问 GitHub；选择加速下载时，第三方镜像会收到公开的发布文件地址和普通网络请求信息。

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

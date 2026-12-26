<p align="center">
  <img src="src/WinFontStudio.App/Assets/WinFontStudio.png" width="88" alt="WinFont Studio">
</p>

<h1 align="center">WinFont Studio</h1>

<p align="center">
  <strong>把你喜欢的字体，换到每天都在看的 Windows 11 里。</strong><br>
  从开始菜单到文件资源管理器，换字体、调字号，也能随时查看备份。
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

## 为什么能换得更彻底？

你可能遇到过：桌面图标的字换了，打开一个对话框，里面还是微软雅黑。原因很简单，有些软件会点名要用「微软雅黑」，改默认字体对它们没用。

**WinFont Studio 保留软件认得的字体名，换掉它实际读取的字形。** 比如你选了 OPPO Sans 来替换微软雅黑，重启后，软件照常请求「微软雅黑」，屏幕上显示的就是 OPPO Sans 的字形。

你可以逐项选择替换范围。系统图标和 Emoji 字体默认锁定；自带字体的应用、使用网页字体的网站可能保持原样。

## 先选一种你想要的效果

| 你想做什么 | 从哪里开始 |
| :--- | :--- |
| 想看看手机上喜欢的字体放到电脑上好不好看 | 在 **根源替换** 选一款字体，先看中英文、数字和小字号预览。只看预览不会替换系统字体。 |
| 想换 Windows 界面，尽量少影响文档和网页 | 选 **仅替换系统界面字体**，再到 **系统字体清单** 确认哪些字体要保留。 |
| 菜单、标题栏或桌面图标的字太小 | 直接打开 **界面字体微调**，单独调大一项，或统一调整 6 项。无需替换字体文件。 |
| 文字看起来发细、发虚 | 打开 **渲染与平滑**，对照预览调整 ClearType、Gamma 和对比度。 |

<details>
<summary><strong>看实机截图：替换范围、字号微调、渲染设置</strong></summary>

**系统字体清单** · 可以单独指定某个系统字体用哪款字体替换。

![按分类选择替换目标，查看已选、清理和锁定数量](docs/screenshots/02-targets.png)

**界面字体微调** · 标题栏、桌面图标和菜单可以设置不同的字号和粗细。

![统一设置或逐项调整界面字体、字号和字重](docs/screenshots/03-metrics.png)

**渲染与平滑** · 可以从预设开始，也能逐项微调。

![切换字体平滑方式、子像素排列并调整 Gamma 和对比度](docs/screenshots/04-rendering.png)

</details>

## 第一次换字体

**大多数电脑选 [x64 下载](https://github.com/yuantongkang/WinFontStudio/releases/latest/download/WinFontStudio-win-x64.exe)**。骁龙等 ARM 电脑选 [ARM64 下载](https://github.com/yuantongkang/WinFontStudio/releases/latest/download/WinFontStudio-win-arm64.exe)。拿不准时，到 Windows「设置 → 系统 → 系统信息」查看「系统类型」。下载的是单个 `.exe`，不用解压或另装运行库。

> [!IMPORTANT]
> 程序启动时需要管理员权限。替换系统字体会修改系统文件和注册表，操作异常可能影响登录或启动。第一次使用，建议先到「备份与还原」点击「建立备份」，校验通过后把 ZIP 导出到另一块磁盘。

1. **挑一款字体。** 在「根源替换」点击「下载并加载」，或拖入自己的 `.ttf`、`.otf`、`.ttc`、`.zip` 或字体文件夹。先看看小字和常用汉字是否清楚、齐全。
2. **选好范围。** 默认选中「全量替换」。第一次尝试，建议先切到「仅替换系统界面字体」。如果还想保留某款字体，到「系统字体清单」取消勾选。
3. **点击「备份并替换」。** 程序会保存替换前的快照。进入注册表写入阶段后无法取消，请等到提示准备完成，再保存手头工作并重启电脑。
4. **看看实际效果。** 打开开始菜单、资源管理器和常用软件。想确认某个字体是否生效，可以在「验证与高级工具」查看系统实际加载的文件。

<details>
<summary><strong>不确定替换是否生效？查看字体映射和文件校验</strong></summary>

![验证与高级工具：对比中英文示例，查看系统字体映射](docs/screenshots/06-verify.png)

「当前字体映射」显示 Windows 为每个字体名称找到的文件。「重新核验」会比较磁盘文件和最近一次替换或还原的记录。Windows 更新后如果字体变了，也可以在这里检查。

如果操作中途报错，请保留备份和暂存目录，先检查是否已有字体在等待重启，避免重复提交替换。Windows 逐个登记文件移动，整批操作无法保证一起回滚。

</details>

## 备份与还原

**想换回去？** 打开「备份与还原」，点「还原到原版字体」回到第一次备份的状态。只想撤销上一次替换，就选对应的历史快照，点「还原」。按提示决定是否需要重启。

首次备份保存的是**当时电脑上的字体**。如果之前用其他工具换过字体，首次备份也会保留那些改动。

![备份与还原：实机校验通过，63 个字体文件完整，另有 5 组注册表备份](docs/screenshots/05-backup.png)

### 经常换字体，备份会不会越存越多？

从 **v0.1.6** 开始，内容相同的字体可以共用一份磁盘空间。用 56 个真实字体文件在 Windows 11 的 NTFS 临时目录中测试，结果如下：

| 场景 | 实际处理 |
| :--- | :--- |
| 56 个字体都没变，再备份一次 | 复用 56 个，新增 **0 个**字体副本，少复制约 **233.5 MiB** |
| 改动 1 个字体，再备份 | 复用 55 个，只复制 **1 个** |
| 1 个字体改变、1 个缺失，再还原 | 只还原 **2 个**，复查剩余差异为 **0** |

还原也会跳过内容相同的注册表分支。全部一致时，不清缓存，也不要求重启。

<details>
<summary><strong>为什么文件数量没变？旧备份还能用吗？</strong></summary>

NTFS 硬链接让不同快照各自保留完整的文件列表，同时共享相同的内容。删除一份快照不会让其他快照丢失字体。**请勿手动编辑备份文件**，修改共享内容会影响引用它的快照。

旧备份仍可使用，不会自动改写或删除。不支持硬链接时会自动复制。导出的 ZIP 始终包含完整副本，可以独立保存。请只还原来源可信的备份。

每份备份都附带 `EmergencyRestore.ps1` 和 `WinRE-Restore.cmd`。无法正常进入桌面时，可在 Windows 恢复环境中使用后者恢复字体文件。多系统电脑请先确认目标 Windows 分区。

</details>

## 检查更新

点击左下角的「检查更新」，程序会按电脑架构查找 GitHub 最新正式版。**加速下载**会依次尝试 `gh-proxy.com`、`ghproxy.net` 和 GitHub；也可以直接选 **GitHub 直连**。下载中再次点击可取消。

![从 v0.1.5 检测到 v0.1.6，提供加速下载、GitHub 直连和稍后更新](docs/screenshots/07-update.png)

程序从 GitHub 官方 API 或该版本的 `SHA256SUMS.txt` 获取校验值。校验通过后，新版会保存到 `%USERPROFILE%\Downloads`。关闭旧版，再打开新下载的 EXE 即可。程序不会自动运行新版或覆盖旧版。

<details>
<summary><strong>首次下载慢？用 PowerShell 自动选择架构和下载线路</strong></summary>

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

**想先试试，不改系统文件，可以吗？**

可以。加载字体后直接看预览，或选「仅导出替换包」。导出本身不会应用替换包。

**下载的字体可以商用吗？**

请以各款字体的授权条款为准。WinFont Studio 的 [MIT 许可证](LICENSE) 适用于项目代码，不授予第三方字体的使用或分发权。

**怎么卸载？**

先还原想保留的字体状态，按提示重启并检查结果，再删除下载的 EXE 和 `%LOCALAPPDATA%\WinFontStudio`。删除程序不会撤销已应用的修改。备份保存在 `%ProgramData%\WinFontStudio\Backups`，建议保留一份已校验的副本。

还有问题？欢迎[提交 Issue](https://github.com/yuantongkang/WinFontStudio/issues/new)，附上 Windows 版本、软件版本、字体名称和复现步骤。截图前请遮住个人信息。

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

正式版由 [GitHub Actions](https://github.com/yuantongkang/WinFontStudio/actions/workflows/build.yml) 从版本标签构建。**v0.1.6 未启用 SignPath 签名**。具体版本的签名状态请以该版本的构建记录和文件数字签名为准。

The signing workflow is configured for [SignPath.io](https://about.signpath.io) and the [SignPath Foundation](https://signpath.org). When enabled, signing requires manual approval.

- **Committers and reviewers:** [yuantongkang](https://github.com/yuantongkang)
- **Approvers:** [yuantongkang](https://github.com/yuantongkang)

## Privacy

程序没有遥测、使用统计或后台自动检查更新。主动下载字体时，程序会访问字体提供方或你填写的地址。检查更新时会访问 GitHub；选择加速下载时，第三方镜像会收到公开的发布文件地址和普通网络请求信息。

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

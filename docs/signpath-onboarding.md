# SignPath Foundation 代码签名接入说明

本项目已按 SignPath Foundation 要求准备好签名策略、版本元数据和 GitHub Actions 签名流程；待 SignPath 账号申请通过并配置仓库变量后，打 `v*` 标签即可自动进入签名流程。

## 1. 申请与开通（维护者操作）

1. 访问 https://signpath.org/apply 提交开源项目申请（个人姓名 / 邮箱 / 同意条款需由维护者本人填写）：
   - Project Name: `WinFontStudio`
   - Repository URL: `https://github.com/yuantongkang/WinFontStudio`
   - Homepage URL: `https://github.com/yuantongkang/WinFontStudio`
   - Download URL: `https://github.com/yuantongkang/WinFontStudio/releases/latest`
   - Privacy Policy URL: `https://github.com/yuantongkang/WinFontStudio#privacy`
   - Tagline: `Windows 11 system font replacement and display tuning tool`
   - Category: `Developer Tools` / `Utilities`（以表单选项为准）
   - Description: `Open-source Windows 11 tool to replace system fonts with user-selected fonts, adjust UI fonts, tune ClearType/DirectWrite rendering, and safely back up/restore original fonts. Built with C#/.NET 10 and WinUI 3. MIT licensed, no telemetry, single-file portable exe distributed via GitHub Releases.`
   - Reputation: 如实填写现有 GitHub 发布版本（v0.1.0–v0.1.4）、V2EX 分享帖 `https://www.v2ex.com/t/1267737` 等；新项目通过率不保证。
   - Maintainer Type: `Individual`
   - Build System: `GitHub Actions`
   - 维护者需确保 GitHub 与 SignPath 账号均已开启 MFA。
   - README 已包含 `Code signing policy` 标题、维护者角色和隐私说明，以及卸载说明。
2. 安装 SignPath GitHub App（https://github.com/apps/signpath）并授权访问 `yuantongkang/WinFontStudio`。
3. 通过后，在 SignPath.io 创建项目并配置：
   - Signing policy：例如 `release-signing`（开启手动批准；开源项目每次签名请求需要批准）。
   - Artifact configuration：新建自定义 XML 配置，粘贴仓库内 `.signpath/artifact-configuration.xml` 的内容，slug 例如 `winfontstudio-exe`。
   - 生成一个具有提交签名权限的 API Token（保存到 GitHub Secrets）。
4. 在 GitHub 仓库 `Settings → Secrets and variables → Actions` 配置：
   - Secret：`SIGNPATH_API_TOKEN`
   - Variables：
     - `SIGNPATH_ENABLED` = `true`
     - `SIGNPATH_ORG_ID` = SignPath Organization ID（GUID）
     - `SIGNPATH_PROJECT_SLUG` = 例如 `WinFontStudio`
     - `SIGNPATH_SIGNING_POLICY_SLUG` = 例如 `release-signing`
     - `SIGNPATH_ARTIFACT_CONFIGURATION_SLUG` = 例如 `winfontstudio-exe`

## 2. 签名流程（自动）

仓库工作流 `.github/workflows/build.yml` 在推送 `v*` 标签且 `SIGNPATH_ENABLED=true` 时会执行内层、外层两步签名（两个架构共 4 个签名请求，需要在 SignPath 后台手动批准）：

1. **内层应用 exe**：WinUI 3 发布输出中的 `WinFontStudio.exe`，先上传 GitHub Artifact → SignPath 签名 → 签名后的 exe 再被压缩进单文件负载。
2. **外层单文件 exe**：NativeAOT 启动器生成的 `WinFontStudio-<rid>.exe`，逐个签名后生成 `SHA256SUMS.txt` 并上传 Release。

签名参数只使用标签版本号 `${version}`，Artifact Configuration 会校验 PE 元数据：

- `ProductName` = `WinFont Studio`
- `ProductVersion` = `${version}`（由 `-p:Version=<tag>` 注入）

## 3. 验证

签名完成后，工作流会用 `Get-AuthenticodeSignature` 校验状态为 `Valid`。本地可执行：

```powershell
Get-AuthenticodeSignature .\WinFontStudio-win-x64.exe | Format-List Status, SignerCertificate
(Get-Item .\WinFontStudio-win-x64.exe).VersionInfo | Format-List ProductName, ProductVersion, FileVersion
```

注意：签名只能解决“未知发布者”并让后续版本逐步积累 SmartScreen 信誉；新证书前几次从浏览器下载时仍可能提示一次，用户点「更多信息 → 仍要运行」即可。

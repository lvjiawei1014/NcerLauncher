# NcerLauncher 发布

两版都面向 Windows 11 x64，使用自包含的 .NET 和 Windows App SDK。两版可以同时安装。同一 Windows 会话只运行一版，切换前从托盘退出。假如两版均开启登录启动，先启动的一版运行。两个渠道各自保存数据。

## 构建 EXE

需要 Visual Studio C++ x64 工具链、.NET 10、Windows SDK 和 Inno Setup 6.5 或更高版本。将匹配 Inno Setup 版本的 `ChineseSimplified.isl` 放入其 `Languages` 目录。[Inno Setup 语言文件](https://jrsoftware.org/inno-setup/translations)

```powershell
.\scripts\Build.ps1 -Installer
```

使用 `artifacts/installer` 下的 EXE。官网正式发布前，用发布者证书签名发布文件和安装程序。安装器支持中英文，静默测试可传入 `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LANG=en` 或 `/LANG=zhcn`。可通过 `-InnoCompilerPath` 指定编译器，通过 `-OutputDirectory` 指定发布文件和安装包目录。

## GitHub Actions 发布

向 `master` 推送、提交面向 `master` 的 Pull Request，或在 GitHub Actions 的 **Build and release** 页面手动运行，都会在 Windows 云端运行核心测试、检查双语资源并打包。在运行详情的 **Artifacts** 下载 `windows-x64-installer`，其中包含双语 EXE 安装包。

工作流单独安装 Inno Setup 6.7.3，并从上游同版本的源码下载简体中文语言文件。两项下载均校验 SHA-256。

正式发布时，更新 `NcerLauncher/NcerLauncher.csproj` 的 `Version` 并将版本提交合并到 `master`。确认工作流已随发布提交进入仓库，再对该提交创建并推送对应标签。例如，发布 `0.3.6` 时运行以下命令。

```powershell
git tag -a v0.3.6 -m 'NcerLauncher 0.3.6'
git push origin refs/tags/v0.3.6
```

标签必须与项目版本一致。构建成功后，工作流会自动生成发布说明，在 GitHub **Releases** 发布该版本并附上未签名的 `NcerLauncher-0.3.6-win-x64-setup.exe`。

失败时，在 Actions 打开对应标签的运行详情并重跑失败作业。如果附件上传中断后留下草稿，先在 Releases 核对并删除该标签的未发布草稿，再重跑发布作业。已发布且包含预期安装包的 Release 会直接复用。

## 构建 MSIX

需要 Visual Studio 2026 的 MSBuild、.NET 10 和 Windows SDK 的 MSIX 打包工具。实验任务栏入口只随 EXE 发布。

本地测试使用主题为 `CN=NcerLauncher Development` 的代码签名证书。以下命令将私钥放入当前用户的个人证书库。

```powershell
$cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=NcerLauncher Development' -CertStoreLocation Cert:\CurrentUser\My
.\scripts\Build-Msix.ps1 -Mode Local -CertificateThumbprint $cert.Thumbprint
```

在测试机上信任该开发证书的公钥后，通过 App Installer 或 `Add-AppxPackage -Path <msix 文件>` 安装脚本报告的本地包。信任证书是测试机上的独立操作，通常需要管理员权限。请勿分发开发私钥。[微软 MSIX 签名说明](https://learn.microsoft.com/windows/msix/package/signing-package-overview)

商店包使用 Partner Center「产品标识」中的实际值。

```powershell
.\scripts\Build-Msix.ps1 -Mode Store -PackageName '<Package/Identity/Name>' `
    -Publisher '<Package/Identity/Publisher>' -PublisherDisplayName '<PublisherDisplayName>'
```

上传脚本报告的 `.msixupload`。以包身份相同且版本号更高的包测试升级。两个渠道的版本号来自项目的 `Version`。每次正式发布前递增版本。MSIX 默认输出到 `artifacts/msix`，可用 `-OutputDirectory` 将产物和中间文件放到其他磁盘。

## 提审前验收

- 在干净的 Windows 11 x64 上，以普通用户验证安装、登录启动、托盘、快捷键、搜索、启动传统和商店应用。覆盖同渠道重复启动、两版同时安装及交叉打开、同时登录启动、单独卸载和同渠道升级。用 Windows 应用认证工具检查通过正常安装流程部署的签名 MSIX，并保留报告。[微软认证工具说明](https://learn.microsoft.com/en-us/windows/uwp/debug-test-perf/windows-app-certification-kit)
- 商店文案、搜索词和截图配文见[简体中文和英文商品页草稿](STORE-LISTING.md)。
- 审核说明写明从开始菜单启动，使用 Alt+Space 或系统托盘打开，从托盘菜单退出。登录自启动默认关闭，可在设置中启用。填报年龄分级、支持联系方式和公开隐私政策 URL。
- [简体中文隐私政策草稿](PRIVACY.md)和[英文隐私政策草稿](PRIVACY.en-US.md)供发布方核对。补充实际联系方式，并发布为公开页面后在 Partner Center 填写地址。

## 双语回归

`Test-LocalizationResources.ps1` 检查两套字符串的键和值，并对发布包的 PRI 核对实际内容。要验证界面，以 `-UiLanguage zh-CN` 和 `-UiLanguage en-US` 分别运行 `Test-Interactions.ps1`，每次指定不同的 `-OutputDirectory`。用 `-Executable` 指向发布 EXE，或用 `-PackageFamilyName` 指向已经注册的开发 MSIX。测试使用独立配置，不会覆盖日常使用的数据。

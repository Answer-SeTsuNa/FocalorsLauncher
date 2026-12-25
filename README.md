# 芙卡洛斯启动器

本仓库维护 Windows 桌面端、更新程序、测试和安装工程。当前开发基线为离线本地版 V1.2.0。原有程序集名称、资源名称和用户数据路径保持不变。请保留 FufuLauncher.exe 与 FufuLauncher.pri 的配套文件名。

每次发布修复版时递增第三段版本号。例如，执行 `./ReleaseVersion.ps1 -SetVersion 1.1.6`，同步应用标题和本地更新信息，再更新 `ReleaseNotes.md` 正文。构建和安装脚本会检查版本一致性。芙芙原版基线与插件版本独立维护。中英文用户协议不随软件版本更新，修订条款时再更新协议正文和修订号。

## 目录

| 相对路径 | 内容 |
| --- | --- |
| FufuLauncher | 主程序和资源 |
| FufuLauncher.Tests | 主程序测试 |
| UpdateFufuLauncher、UpdateFufuLauncher.Tests | 更新程序及测试 |
| FufuLauncher.Installer | 打包脚本、安装说明和验证工具 |
| ../FocalorsLauncher.UnlockerIsland | 本地版主插件源码 |
| ../YuanShen-UnlockerLite | 轻量插件源码 |
| ../FocalorsLauncher-Plugins | 上游分发归档及本地版本依赖 |

## 开发

主程序可以在只有本仓库的工作区中独立构建。它需要 .NET 10 SDK、Windows SDK 和 .NET 8 桌面运行时，执行 `./build.ps1` 生成 `artifacts/desktop`。构建优先使用现有离线 NuGet 缓存，缺少缓存时使用 NuGet 官方源。

安装工程使用 Python 3 和 Inno Setup 6，入口为 `BuildInstaller.ps1`。编译器位置可通过 `-Compiler` 指定。安装工程在 `artifacts/installer/downloads` 中查找微软 .NET 8 桌面运行时、VC++ 和 WebView2 安装程序，以及 dotnet-metadata.json。已有工作区可复用原下载缓存。默认主程序安装包可以只依赖本仓库。正式发布包必须使用 `BuildInstaller.ps1 -WithPlugins`，此模式需要同级的 `FocalorsLauncher.UnlockerIsland` 和 `FocalorsLauncher-Plugins` 两个私有仓库，并按 `repositories.lock.json` 校验版本。保留签名和摘要校验。请勿将临时产物、个人配置、日志或凭据提交到仓库。

上游自动发布工作流作为资料保存在 `upstream-ci`，不会随推送自动发布。项目沿用原有许可，详见 LICENSE 和 NOTICE.md。

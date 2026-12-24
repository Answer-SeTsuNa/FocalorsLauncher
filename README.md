# 芙卡洛斯启动器

本仓库维护 Windows 桌面端、更新程序、测试和安装工程。当前开发基线为离线本地版 V1.1。原有程序集名称、资源名称和用户数据路径保持不变。请保留 FufuLauncher.exe 与 FufuLauncher.pri 的配套文件名。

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

在 Windows x64 上将四个仓库平行检出。主程序构建需要 .NET 10 SDK、Windows SDK 和同级分发仓库。运行环境使用 .NET 8 桌面运行时。执行 `./build.ps1` 生成 `artifacts/desktop`。构建优先使用现有离线 NuGet 缓存，缺少缓存时使用 NuGet 官方源。

安装工程使用 Python 3 和 Inno Setup 6，入口为 `BuildInstaller.ps1`。编译器位置可通过 `-Compiler` 指定。安装工程在 `artifacts/installer/downloads` 中查找微软 .NET 8 桌面运行时、VC++ 和 WebView2 安装程序，以及 dotnet-metadata.json。已有工作区可复用原下载缓存。打包时需要同级主插件源码仓库。保留签名和摘要校验。请勿将临时产物、个人配置、日志或凭据提交到仓库。

上游自动发布工作流作为资料保存在 `upstream-ci`，不会随推送自动发布。项目沿用原有许可，详见 LICENSE 和 NOTICE.md。

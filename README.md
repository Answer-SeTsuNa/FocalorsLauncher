<p align="center">
  <img src="docs/images/focalors.png" width="92" alt="芙卡洛斯启动器图标">
</p>

<h1 align="center">芙卡洛斯启动器</h1>

<p align="center">
  基于芙芙启动器独立维护的《原神》启动器<br>
  启动游戏、查看便签、管理插件，记录留在本机。
</p>

<p align="center">
  <a href="https://github.com/Answer-SeTsuNa/FocalorsLauncher/releases/latest"><img src="https://img.shields.io/github/v/release/Answer-SeTsuNa/FocalorsLauncher?label=Release&amp;color=7c69b1" alt="最新正式版"></a>
  <a href="https://github.com/Answer-SeTsuNa/FocalorsLauncher/releases"><img src="https://img.shields.io/github/downloads/Answer-SeTsuNa/FocalorsLauncher/total?label=Downloads&amp;color=397e8e" alt="GitHub 发布附件下载量"></a>
  <a href="https://github.com/Answer-SeTsuNa/FocalorsLauncher/stargazers"><img src="https://img.shields.io/github/stars/Answer-SeTsuNa/FocalorsLauncher?label=Stars&amp;color=b37731" alt="GitHub Star 数"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-526cab" alt="主程序 MIT 许可证"></a>
</p>

<p align="center">
  <strong><a href="https://github.com/Answer-SeTsuNa/FocalorsLauncher/releases/latest">GitHub 下载最新版</a></strong>　·　
  <strong><a href="https://pan.quark.cn/s/3697ec7349d8">夸克网盘下载 1.2.13</a></strong>　·　
  <strong>QQ 反馈交流群 553285099</strong>
</p>

<p align="center">
  <a href="#安装与更新">安装与更新</a> · <a href="#常见问题">常见问题</a> · <a href="ReleaseNotes.md">更新记录</a> · <a href="https://github.com/Answer-SeTsuNa/FocalorsLauncher/issues/new/choose">反馈与建议</a>
</p>

![芙卡洛斯启动器的标准模式，可按分类查找设置、切换预设和搜索功能](docs/images/plugin-settings.png)

## 安装与更新

适用于 Windows x64，当前版本为 V1.2.13。完整安装包已包含主插件和轻量插件。[查看详细安装、迁移与卸载指南](docs/installation.md)

1. **下载安装包。** 在 [GitHub Releases](https://github.com/Answer-SeTsuNa/FocalorsLauncher/releases/latest) 的 **Assets** 下选择以 `win-x64-setup.exe` 结尾的文件。下载较慢时，可用上方夸克网盘。请核对版本号，`Source code` 是源码压缩包。
2. **安装或升级。** 首次使用直接运行安装包。已有本地版的用户请先退出游戏，再右键点击系统托盘中的启动器图标，选择「退出」，然后覆盖安装。已有插件配置会保留。
3. **选择启动方式。** 首次启动游戏前，在「注入设置」检查「启用注入」。只想使用启动器、签到和记录管理时，可以关闭该开关。

> **插件使用提醒**　使用游戏插件可能导致账号受限或封禁。请先阅读[用户协议与免责声明](FufuLauncher/LocalFiles/CN-UserAgreement.txt)，再决定是否启用。

以后打开「设置中心 → 版本说明」，滚动到「检查更新」即可查询新版本。发现更新时，按钮旁会显示一个小点。启动器不会在启动时弹窗催更，也不会自动安装。

## 主要功能

| 功能 | 可以做什么 |
| --- | --- |
| 启动与联动 | 管理游戏启动选项，按需设置 BetterGI 随游戏启动。 |
| 便签与签到 | 查看树脂、委托等信息，分别设置游戏签到和米游社社区签到，查询最近 90 天的本机签到记录。 |
| 游戏记录 | 查看祈愿分析、成就进度和背包物品，管理本地记录。 |
| 插件与预设 | 在标准模式与轻量模式间切换。主插件支持分类搜索、收藏设置、备份和分享预设。 |
| 备份与诊断 | 升级时自动备份，也可手动备份和恢复。遇到异常时，预览并复制诊断报告。 |

<details>
<summary><strong>查看实机截图 · 版本更新与本地备份</strong></summary>

| 在设置中选择下载渠道 | 检查本地状态、备份和恢复 |
| :---: | :---: |
| ![从 1.2.12 检查更新至 1.2.13](docs/images/update.png) | ![本地状态与备份入口](docs/images/backup.png) |

</details>

## 常见问题

### 游戏更新后闪退，怎么处理？

先退出游戏，关闭「启用注入」后重试。如果普通启动正常，可在「注入设置」点击「标准模式」，切换到只提供帧率和视野调节的轻量模式。两种模式分别保存配置，都需要适配当前游戏版本。若仍有异常，请保持普通启动，等待适配。

### 游戏签到成功，为什么社区签到还没完成？

两项签到单独计算。在首页签到卡片点击齿轮，检查是否分别开启。启动器每次启动只自动尝试一轮，一直挂在托盘跨过零点时，可在次日点击「立即签到」。详见[签到设置与历史记录](FufuLauncher/LocalFiles/Help/signin.md)。

### 本地版会联网吗？备份能带到另一台电脑吗？

账号登录状态、配置和记录保存在本机。原芙芙云同步和遥测已停用。游戏登录、公告、米游社服务和检查更新等功能仍需联网。详见[本地数据与联网说明](PRIVACY.md)。

本地备份由当前 Windows 用户加密，适合同一账户下恢复数据。换机前，请使用对应功能的导出选项单独保存需要的记录或预设。详见[备份范围与恢复步骤](FufuLauncher/LocalFiles/Help/profile.md)。

### 怎么判断插件是否可信？

启动器在本机验证内置主插件、轻量插件和配套程序的签名，无需安装系统证书。验签失败会停止加载，请用完整安装包修复。第三方插件由你决定是否信任，代码文件变更后需要重新确认。仅加载来源可信的插件。

更多帮助　[插件与预设](FufuLauncher/LocalFiles/Help/desktop.md) · [背景与帧率](FufuLauncher/LocalFiles/Help/display.md) · [诊断与备份](FufuLauncher/LocalFiles/Help/profile.md)

## 反馈与参与

遇到问题可加入 **QQ 反馈交流群 553285099**，也可以[提交 Bug](https://github.com/Answer-SeTsuNa/FocalorsLauncher/issues/new?template=bug_report.yml) 或[提出建议](https://github.com/Answer-SeTsuNa/FocalorsLauncher/issues/new?template=feature_request.yml)。

反馈时请附上启动器版本、操作步骤和实际现象。如果还能打开启动器，先进入「设置中心 → 本地状态 → 查看」，预览完整报告后再复制诊断信息。**请遮挡截图中的账号和 UID，切勿公开登录凭据、验证码或完整祈愿链接。** 安全漏洞请按[安全说明](SECURITY.md)私下报告。

### 开发进展

- **正式版**　[`main`](https://github.com/Answer-SeTsuNa/FocalorsLauncher/tree/main) 对应稳定版本。可查看[版本记录](ReleaseNotes.md)和[历史安装包](https://github.com/Answer-SeTsuNa/FocalorsLauncher/releases)。
- **开发版**　[`dev`](https://github.com/Answer-SeTsuNa/FocalorsLauncher/tree/dev) 收录下一版的改动，包括成就导入、背包缓存、祈愿记录去重和本地恢复修复。可[比较两个分支](https://github.com/Answer-SeTsuNa/FocalorsLauncher/compare/main...dev)，查看尚未发布的内容。

欢迎参与测试、完善文档或提交代码。开发前请阅读[贡献指南](.github/CONTRIBUTING.md)和[社区行为准则](CODE_OF_CONDUCT.md)。

<details>
<summary><strong>开发者指南 · 独立构建与测试</strong></summary>

主程序可以只使用本仓库独立构建。请在 Windows 上准备 .NET 10 SDK、Windows SDK 和 .NET 8 桌面运行时，在仓库根目录使用 PowerShell 7.2 或更高版本执行以下命令。运行测试还需 Python 3。

```powershell
./build.ps1 -Destination artifacts/standalone
./ci/Test-Desktop.ps1 -TestsOnly
```

打开 `artifacts/standalone/FufuLauncher.exe` 查看主程序。请保留 `FufuLauncher.exe` 与 `FufuLauncher.pri` 的配套文件名。独立构建不含内置插件，需要完整安装包时请从 Releases 下载。

| 目录 | 内容 |
| --- | --- |
| `FufuLauncher` | 主程序、界面和资源 |
| `UpdateFufuLauncher` | 更新程序 |
| `FufuLauncher.Tests`、`UpdateFufuLauncher.Tests` | 自动化测试 |
| `FufuLauncher.Installer` | 安装工程、说明和校验工具 |

</details>

<details>
<summary><strong>维护者参考 · 预览、打包、签名与发布</strong></summary>

### 分支与版本

日常修改推送到 `dev`，沿用当前版本号，不打标签、不打包。正式发布时，在 `dev` 执行 `./ReleaseVersion.ps1 -SetVersion <新版本号>`，更新 `ReleaseNotes.md`，测试通过后合并到 `main`。将 `main` 和同一提交的 `vX.Y.Z` 标签一起推送。原版基线、插件版本和用户协议修订号独立维护。

公开仓库的 Desktop CI 运行测试、独立构建和文件清单检查。通过后，在私有分发库触发 Public release，核对完整安装包和 SHA-256 校验文件。请勿将个人配置、日志、凭据、签名私钥或临时产物提交到仓库。

### 完整预览

执行 `./build.ps1 -WithPlugins` 生成包含主插件和轻量插件的可运行预览。使用与完整包相同的文件清单及版本锁。首次使用默认标准模式，轻量 DLL 以 `.dll.disabled` 存放。后续构建补齐缺件，保留配置和启停状态，不写入信任记录。预览不生成安装包。

如需复用已经核准的编译产物，将完整的插件构建输入放在本机 `.preview-plugins/inputs/`，将独立核对过的 `inputs.json` SHA-256 写入 `.preview-plugins/inputs.sha256`。此目录不提交。此后向 `artifacts/desktop` 发布会自动要求两套插件，漏写 `-WithPlugins` 也会检查。版本锁、签名、清单或文件校验不通过时构建失败。更新插件时需同时更新核准的构建输入和摘要。无此缓存时，`-WithPlugins` 使用已签名的轻量插件及锁定仓库中的默认配置和许可。只测试独立主程序可指定 `-Destination artifacts/standalone`。

### 安装包与签名

安装工程使用 Python 3 和 Inno Setup 6，入口为 `BuildInstaller.ps1`。编译器位置可通过 `-Compiler` 指定。安装工程在 `artifacts/installer/downloads` 中查找微软 .NET 8 桌面运行时、VC++ 和 WebView2 安装程序，以及 dotnet-metadata.json。已有工作区可复用原下载缓存。默认主程序安装包可以只依赖本仓库。正式发布包必须使用 `BuildInstaller.ps1 -WithPlugins`，此模式需要同级的 `FocalorsLauncher.UnlockerIsland`、`FocalorsLauncher-Plugins`、`YuanShen-UnlockerLite` 三个仓库及已签名的插件构建输入，并按 `repositories.lock.json` 校验版本。保留签名和摘要校验。请勿将临时产物、个人配置、日志或凭据提交到仓库。

正式完整包必须同时包含主插件和轻量插件编译后的 DLL、配套运行文件、默认配置和许可声明。缺少任一插件时停止打包。禁止附带插件源码、源码压缩包、工程文件、调试符号或本机用户配置。

主插件取自锁定的发行仓库并离线验签。轻量插件使用已核准并签名的 Release x64 DLL、独立签名、默认 Config.ini 及两份许可声明。打包时不重新编译已签名的 DLL。完整包首次安装默认使用标准模式，轻量 DLL 以 .dll.disabled 存放。覆盖安装保留已有的模式和配置。两种模式共用同一套离线验签规则。

安装审计只允许经过校验的 WinUI 资源备份 ZIP。网络分发时，依据主插件 AGPL-3.0 第 6(d) 条，在下载处另行提供免费获取对应源码的明确入口。请勿直接分发开发目录。

维护者在核对发行文件和版本锁后，使用 `./SignOfficialPlugins.ps1 -Sign` 为主插件和两个配套程序签名。单独更新轻量插件时，将锁定版本编译的 x64 DLL 纳入本机已核准的预览输入，确认清单、版本和独立记录的 DLL 摘要一致，再执行 `./SignOfficialPlugins.ps1 -SignLite -ExpectedLiteSha256 <SHA256>`。将生成的 `.dll.sig` 与原 DLL 一起纳入构建输入并更新清单和摘要。常规构建不会自动签名。`./SignOfficialPlugins.ps1 -Verify` 使用公钥检查发行文件和签名。换机器时需带上 `artifacts/plugin-signing` 中的轻量 DLL 及四个匹配的签名文件。签名私钥保存在维护者的 Windows 当前用户密钥存储中，不能导出。若密钥丢失，后续版本需要更换公钥并重新发布启动器。

</details>

## 来源与致谢

芙卡洛斯基于芙芙启动器（FufuLauncher）独立维护。感谢原项目团队、贡献者以及参与测试和反馈的用户。本项目与米哈游、《原神》运营方及原项目团队无隶属关系。

主程序沿用 [MIT 许可证](LICENSE)。插件、字体、图像和其他第三方组件适用各自的许可，详见[来源与版本](NOTICE.md)。

如果芙卡洛斯对你有帮助，欢迎点击仓库右上角的 **Star** 支持项目。

<details>
<summary>查看 Star 增长趋势</summary>

[![芙卡洛斯启动器的 GitHub Star 历史](https://api.star-history.com/svg?repos=Answer-SeTsuNa/FocalorsLauncher&type=Date)](https://www.star-history.com/#Answer-SeTsuNa/FocalorsLauncher&Date)

</details>

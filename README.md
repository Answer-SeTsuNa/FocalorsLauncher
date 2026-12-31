# 芙卡洛斯启动器

本仓库维护 Windows 桌面端、更新程序、测试和安装工程。当前开发基线为离线本地版 V1.2.13。原有程序集名称、资源名称和用户数据路径保持不变。请保留 FufuLauncher.exe 与 FufuLauncher.pri 的配套文件名。

日常本地修改保持当前版本号。准备推送修复版到 Git 时，递增第三段版本号，执行 `./ReleaseVersion.ps1 -SetVersion <新版本号>`，同步应用标题和本地更新信息，再更新 `ReleaseNotes.md` 正文。构建和安装脚本会检查版本一致性。芙芙原版基线与插件版本独立维护。中英文用户协议不随软件版本更新，修订条款时再更新协议正文和修订号。

[项目主页](https://github.com/Answer-SeTsuNa/FocalorsLauncher) · [问题反馈](https://github.com/Answer-SeTsuNa/FocalorsLauncher/issues) · [提交修改](https://github.com/Answer-SeTsuNa/FocalorsLauncher/pulls)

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

### 维护者本地预览

执行 `./build.ps1 -WithPlugins` 生成包含主插件和轻量插件的可运行预览。使用与完整包相同的文件清单及版本锁。首次使用默认标准模式，轻量 DLL 以 `.dll.disabled` 存放。后续构建补齐缺件，保留配置和启停状态，不写入信任记录。预览不生成安装包。

如需复用已经核准的编译产物，将完整的插件构建输入放在本机 `.preview-plugins/inputs/`，将独立核对过的 `inputs.json` SHA-256 写入 `.preview-plugins/inputs.sha256`。此目录不提交。此后向 `artifacts/desktop` 发布会自动要求两套插件，漏写 `-WithPlugins` 也会检查。版本锁、签名、清单或文件校验不通过时构建失败。更新插件时需同时更新核准的构建输入和摘要。无此缓存时，`-WithPlugins` 使用已签名的轻量插件及锁定仓库中的默认配置和许可。只测试独立主程序可指定 `-Destination artifacts/standalone`。

### 安装包

安装工程使用 Python 3 和 Inno Setup 6，入口为 `BuildInstaller.ps1`。编译器位置可通过 `-Compiler` 指定。安装工程在 `artifacts/installer/downloads` 中查找微软 .NET 8 桌面运行时、VC++ 和 WebView2 安装程序，以及 dotnet-metadata.json。已有工作区可复用原下载缓存。默认主程序安装包可以只依赖本仓库。正式发布包必须使用 `BuildInstaller.ps1 -WithPlugins`，此模式需要同级的 `FocalorsLauncher.UnlockerIsland`、`FocalorsLauncher-Plugins`、`YuanShen-UnlockerLite` 三个仓库及已签名的插件构建输入，并按 `repositories.lock.json` 校验版本。保留签名和摘要校验。请勿将临时产物、个人配置、日志或凭据提交到仓库。

正式完整包必须同时包含主插件和轻量插件编译后的 DLL、配套运行文件、默认配置和许可声明。缺少任一插件时停止打包。禁止附带插件源码、源码压缩包、工程文件、调试符号或本机用户配置。

主插件取自锁定的发行仓库并离线验签。轻量插件使用已核准并签名的 Release x64 DLL、独立签名、默认 Config.ini 及两份许可声明。打包时不重新编译已签名的 DLL。完整包首次安装默认使用标准模式，轻量 DLL 以 .dll.disabled 存放。覆盖安装保留已有的模式和配置。两种模式共用同一套离线验签规则。

安装审计只允许经过校验的 WinUI 资源备份 ZIP。网络分发时，依据主插件 AGPL-3.0 第 6(d) 条，在下载处另行提供免费获取对应源码的明确入口。请勿直接分发开发目录。

本仓库的桌面 CI 只编译独立主程序、运行测试并检查文件清单，使用只读权限。它不读取私有仓库，也不上传安装包或创建 Release。仓库维护者可在独立的私有构建环境使用经过签名与摘要检查的插件输入，运行完整包安装验收。

上游自动发布工作流作为资料保存在 `upstream-ci`，不会随推送自动发布。项目沿用原有许可，详见 LICENSE 和 NOTICE.md。

## 本地预设

主插件设置可按分类、名称、配置项和开关状态筛选。在「预设管理」中备份、恢复或导入导出 JSON，操作方法见[本地版帮助](FufuLauncher/LocalFiles/Help/desktop.md)。导入和恢复会创建新预设。导出的文件不含插件程序和账号数据，分享前请自行检查预设名称和窗口标题。

## 插件信任

启动器内嵌项目的验签公钥。主插件、轻量插件与两个配套程序各自使用独立的离线签名，缺失或不匹配时停止加载，不提供手动信任选项。第三方插件按文件夹核对代码文件，首次使用和代码变更后需由用户确认，可在「插件管理」撤销。普通配置和日志不参与核对。信任记录仅用于当前 Windows 用户和当前安装位置。信任代表用户同意执行该版本的代码，无法保证第三方插件的行为安全。

维护者在核对发行文件和版本锁后，使用 `./SignOfficialPlugins.ps1 -Sign` 为主插件和两个配套程序签名。单独更新轻量插件时，将锁定版本编译的 x64 DLL 纳入本机已核准的预览输入，确认清单、版本和独立记录的 DLL 摘要一致，再执行 `./SignOfficialPlugins.ps1 -SignLite -ExpectedLiteSha256 <SHA256>`。将生成的 `.dll.sig` 与原 DLL 一起纳入构建输入并更新清单和摘要。常规构建不会自动签名。`./SignOfficialPlugins.ps1 -Verify` 使用公钥检查发行文件和签名。换机器时需带上 `artifacts/plugin-signing` 中的轻量 DLL 及四个匹配的签名文件。签名私钥保存在维护者的 Windows 当前用户密钥存储中，不能导出。若密钥丢失，后续版本需要更换公钥并重新发布启动器。

## 本地诊断和备份

在「设置 → 本地状态」查看当前资源、插件和签到状态，复制脱敏诊断信息，或备份和恢复本机数据。恢复会重新启动程序并先保存当前状态。范围与限制见[数据与备份](FufuLauncher/LocalFiles/Help/profile.md)。

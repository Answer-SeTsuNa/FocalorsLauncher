# 参与芙卡洛斯启动器的开发

欢迎参与测试、修订文档、完善翻译或提交代码。即使没有开发环境，提供一组能复现问题的操作步骤，也可以帮助我们定位故障。

| 想做什么 | 从这里开始 |
| --- | --- |
| 反馈闪退、界面异常或功能失效 | [提交 Bug](https://github.com/Answer-SeTsuNa/FocalorsLauncher/issues/new?template=bug_report.yml) |
| 建议增加功能或改进操作流程 | [提交建议](https://github.com/Answer-SeTsuNa/FocalorsLauncher/issues/new?template=feature_request.yml) |
| 确认安装、迁移或更新步骤 | [安装与更新](../docs/installation.md) · [常见问题](../README.md#常见问题) |
| 报告隐私泄露或其他安全风险 | [查看私下报告方式](../SECURITY.md) |

参与讨论时请遵守[社区行为准则](../CODE_OF_CONDUCT.md)。日常使用问题也可以在 QQ 反馈交流群 **553285099** 交流。

## 反馈问题

先[搜索已有讨论](https://github.com/Answer-SeTsuNa/FocalorsLauncher/issues?q=is%3Aissue)。如果遇到了相同的问题，可以直接补充版本、复现步骤和测试结果。旧版或偶发问题也欢迎反馈，请注明实际使用的版本。

以「插件设置看不到选项」为例，以下信息能帮助我们复现问题。

> 芙卡洛斯 1.2.13，Windows 11，繁体中文，显示缩放 175%。从插件管理打开主插件设置，缩小窗口后只能看到预设和搜索框。最大化后设置项重新出现。

能打开启动器时，可在「设置中心 → 本地状态 → 查看」预览诊断报告。只贴与问题有关的片段，先遮挡账号、UID、个人路径等信息。请勿公开验证码、Cookie、完整祈愿链接、数据库或备份文件。

## 提交修改

**请从 `dev` 创建工作分支，提交 Pull Request（PR）时也选择 `dev` 作为目标分支。** `main` 用于稳定版。需要了解两个分支的差异时，可以[查看尚未发布的改动](https://github.com/Answer-SeTsuNa/FocalorsLauncher/compare/main...dev)。

小范围修复、翻译或文档更正可以直接提交 PR。涉及新功能、数据格式变更或大范围重构时，请先开 Issue 讨论使用场景和兼容性。

### 1. 获取开发分支

先在 GitHub 上 [Fork 仓库](https://github.com/Answer-SeTsuNa/FocalorsLauncher/fork)。下面以修复插件设置布局为例，请替换自己的 GitHub 用户名和分支名。

```powershell
git clone https://github.com/你的用户名/FocalorsLauncher.git
cd FocalorsLauncher
git remote add upstream https://github.com/Answer-SeTsuNa/FocalorsLauncher.git
git fetch upstream dev
git switch --no-track -c fix/plugin-layout upstream/dev
```

### 2. 构建与验证

仅修改文档时，预览排版并检查链接即可。修改代码时，请在 Windows 10 或 11 上准备 PowerShell 7.2 或更高版本、.NET 10 SDK、Windows SDK、.NET 8 桌面运行时和 Python 3。涉及内嵌网页的功能还需 WebView2 运行时。

在仓库根目录执行以下命令。

```powershell
./build.ps1 -Destination artifacts/standalone
./ci/Test-Desktop.ps1 -TestsOnly
```

在 `artifacts/standalone` 中运行 `FufuLauncher.exe`。公开仓库可以独立构建主程序，**不需要访问私有插件仓库**。独立构建不附带内置插件。需要对照正式版表现时，请从 [Releases](https://github.com/Answer-SeTsuNa/FocalorsLauncher/releases) 下载完整安装包。

- 界面改动请沿用现有 WinUI 样式，检查小窗口、高缩放和键盘操作。建议附上修改前后的脱敏截图。
- 数据导入、迁移、备份或恢复请使用测试数据，覆盖失败和取消操作。
- 插件联动问题请说明插件模式和现象。无法验证的部分可以在 PR 中注明。

### 3. 发起 PR

每个 PR 尽量只解决一个问题。遵循现有代码风格和 [.editorconfig](../.editorconfig)，提交前检查暂存区。

```powershell
git diff --cached --stat
git diff --cached --check
```

完成本地提交后，执行 `git push -u origin HEAD`，再到 GitHub 发起 PR。

- **目标仓库**选 `Answer-SeTsuNa/FocalorsLauncher`，**目标分支（base）**选 `dev`，来源选择自己 Fork 中的工作分支。
- 说明改动原因、验证步骤和结果。如有对应的 Issue，请在正文中关联。
- 请勿提交个人配置、日志、凭据、签名私钥、插件源码或二进制文件、安装包及构建产物。
- 日常贡献无需修改版本号、创建标签或发布安装包。合并前如需同步上游，请同步 `upstream/dev`。

## 评审与许可

维护者会根据改动范围、兼容性和测试结果进行评审，可能请你补充信息或调整实现。评审意见超过两周未获回复时，PR 可能暂时关闭，后续可以继续沟通。

请勿提交与项目无关、违反游戏服务条款或用于作弊的改动。提交前请确认你有权贡献相关内容。主程序的贡献沿用仓库的 [MIT 许可](../LICENSE)，第三方资源须保留相应的许可和署名，详见[来源与版本](../NOTICE.md)。

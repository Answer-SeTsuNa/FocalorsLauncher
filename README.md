# 芙芙启动器 · 本地独立版 V4

面向 Windows x64 的第三方桌面启动器。基于 [FufuLauncher 1.7.3.0](https://github.com/FufuLauncher/FufuLauncher/tree/1f9e009bb0bd1e3134a608728b40019f5f5742fa) 修改，独立维护。请把本分支的问题留在本仓库。

## 功能范围

| 功能 | 开源版行为 |
| --- | --- |
| 游戏启动 | 使用普通启动。配置编辑器可以保留预设，修改帧率参数不会改变游戏内帧率。 |
| 米游社签到 | 可在签到卡片的设置中打开启动时自动签到，需要有效的登录状态和网络。 |
| 账号与记录 | 独立存放在本机。首次打开不会复制其他版本的账号。 |
| 首次使用 | 从本地加载中英文协议。阅读并选择同意后继续，协议修订后需要重新确认。 |
| 芙芙服务 | 移除芙芙公告轮询和旧链接回退。云同步、在线商城和插件分发停用。 |
| 祈愿与成就 | 保留文件导入功能。不附带祈愿抓取可执行文件，也不提供游戏进程内的自动读取。 |

游戏登录、米游社签到、游戏更新及外部资讯仍需联网。本仓库没有芙芙服务端代码、游戏注入器、反检测模块或已编译程序。

## 在 Windows 上构建

准备 Windows x64、.NET 10 SDK、.NET 8 桌面运行时和 WebView2。使用 PowerShell 在仓库根目录执行以下命令。首次还原需要访问 NuGet。

~~~powershell
.\build.ps1
~~~

完成后打开 `artifacts\desktop\FufuLauncher.exe`。如需使用本地 NuGet 缓存源，请向脚本的 `-Feed` 参数传入源目录的绝对路径。运行测试可使用以下命令。

~~~powershell
dotnet test .\FufuLauncher.Tests\FufuLauncher.Tests.csproj -c Release
~~~

如需查看首次使用的协议，请阅读[中文声明](FufuLauncher/LocalFiles/CN-UserAgreement.txt)或[英文声明](FufuLauncher/LocalFiles/EN-UserAgreement.txt)。

## 隐私与备份

本版默认数据目录为 `%LOCALAPPDATA%\FufuLauncher.Community`，也可在「设置 → 服务状态」核对实际位置。升级前退出程序并备份该目录。不要将应用直接运行在源码目录内。

提交问题时，请提供系统版本、复现步骤和已脱敏的错误信息。不要上传登录二维码、Cookie、令牌、账号文件、完整日志、数据库、祈愿链接或个人备份。

## 来源与许可

桌面端代码保留上游 [MIT 许可及原作者署名](LICENSE)。字体、图片、商标与第三方组件的权利归各自权利人所有，另见[随附许可](FufuLauncher/Licenses)。本修改版与原项目团队、米哈游及游戏运营方无隶属关系。

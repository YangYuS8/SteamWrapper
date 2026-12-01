# SteamWrapper v2

<p align="center">
  <img src="assets/brand/steamwrapper.svg" alt="SteamWrapper 图标" width="112" height="112" />
</p>

[English](README.md) | 简体中文

**配置一次，从 Steam 正常启动游戏。** SteamWrapper 将 Steam 库条目关联到你选择的游戏程序或启动器。Manager 负责配置，日常游玩由 Steam 调用独立、无界面的 Rust Runner。

[文档](https://yangyus8.top/SteamWrapper/zh-cn/) · [开始使用](https://yangyus8.top/SteamWrapper/zh-cn/guides/getting-started/) · [安装](https://yangyus8.top/SteamWrapper/zh-cn/guides/installation/) · [问题反馈](https://github.com/YangYuS8/SteamWrapper/issues)

## 当前状态

项目优先做好 Windows。**WinUI 3/C# Manager** 支持本地 Steam 发现、原生选择器、保留语法的配置编辑及高级参数。“**保存并应用到 Steam**”让你核对所选账户的启动项，再写入并备份原值，方便以后恢复；仍可选择“**仅保存**”或手动复制。WinUI 是唯一的 Manager。**[v0.2.9](https://github.com/YangYuS8/SteamWrapper/releases/tag/v0.2.9) 是最新稳定版**，提供内容相同的 [CNB 下载](https://cnb.cool/Nesoriel/SteamWrapper/-/releases/tag/v0.2.9)：Setup、完整便携 ZIP 和 `SHA256SUMS`。v0.2.7 是首个 Windows 稳定版。需要 Windows 11 24H2 x64，请使用平时运行 Steam 的 Windows 账户，按[安装指南](https://yangyus8.top/SteamWrapper/zh-cn/guides/installation/)使用。

Manager 首次启动跟随已支持的系统界面语言，不支持时回退英语，提供完整简体中文。已保存的手动语言选择优先。切换语言保留游戏名称、路径、参数与已保存配置。请将官方 Steam 安装与第三方汉化版分开放置，详见[汉化游戏、存档与成就](https://yangyus8.top/SteamWrapper/zh-cn/guides/translated-games/)。兼容性记录限定于具体游戏和场景，不保证所有游戏均可用。

封面优先使用自定义与本地 Steam 图片。可选的官方 Steam CDN 补图默认关闭，使用有界的 SteamWrapper 缓存并提供清理入口；缺图不影响配置或启动。详见[封面设置](https://yangyus8.top/SteamWrapper/zh-cn/guides/configuration/#cover-settings)。

拉取请求与 `main` 运行相关测试及编译检查。版本标签构建并发布 Setup 和便携 ZIP：纯版本标签选择稳定版，预发布后缀选择预览版；手动工作流只生成试用产物，不公开发布 Release。Windows Authenticode 签名是可选项，应用更新通过项目签名元数据认证并校验精确安装包。[v0.2.9 完整标签工作流](https://github.com/YangYuS8/SteamWrapper/actions/runs/37557175992)已通过，两站三个下载附件及签名更新渠道均经独立核验。客户端／原生结果继续保留准确的载荷与环境范围。详见[发布准备](https://yangyus8.top/SteamWrapper/zh-cn/development/distribution/)和[代码签名政策](https://yangyus8.top/SteamWrapper/zh-cn/project/design/code-signing/)。

## 识别汉化入口与本地游玩记录

开发版增加了入口识别、系统托盘和游玩日历。便携 ZIP 自带 WinUI 3 管理器及所需 .NET、Windows App SDK 文件，解压后请保留整个目录。双击根目录的 `SteamWrapper.exe` 或传入 `--gui` 即可进入管理器。Steam 日常启动使用独立的单文件 Rust Runner。

1. 选择「添加游戏」，搜索已安装游戏或手动输入 AppID。汉化版放在其他位置时，选择它的实际运行目录。
2. 点击「识别汉化入口」，核对候选程序的路径、得分和命中规则，再确认使用。零分代表普通可执行程序。勾选 Locale Emulator 后，管理器会把所选程序作为参数交给自动发现或手动指定的 `LEProc.exe`。
3. 保存档案。「测试已保存的档案」通过 Runner 测试启动。需要 Steam 统计时，请复制生成的启动选项并从 Steam 开始游戏。也可显式选择「保存并应用到 Steam」，退出 Steam 并确认目标账号后再写入。
4. 打开「游玩记录」查看正在运行的进程、年度或月度热力图、游戏筛选和会话明细。点击日期筛选，再次点击即可查看整段时间。「最小化到托盘」会保留管理器，双击图标恢复窗口，右键可打开记录、日志目录或退出。

「识别规则与目录」将权重、排除模式、忽略目录、额外游戏目录及模拟器路径保存在 `entry-rules.json`。模式对不含扩展名的文件名进行大小写无关匹配，支持 `*` 和 `?`。同时命中多条规则时取最高分，例如 `90 *chs*` 优先于 `50 *loader*`。扫描跳过重解析点，最终入口由玩家确认。

Runner 将会话分别写入 `%LOCALAPPDATA%\SteamWrapper\sessions\` 中的 JSON 文件。进程状态变化时及游玩期间每四秒会刷新临时文件并替换可见记录。异常退出后的统计止于最后一次成功写入。管理器按本地午夜切分时长，并处理夏令时变化。需要把历史记录带走时，在启动 Steam 和管理器的环境中将 `STEAMWRAPPER_HISTORY_DIR` 指向同一绝对目录。v2 档案和稳定 Runner 仍使用既有位置。

**从 v1 升级。** 如果 Steam 原本调用游戏目录中的旧包装器，先备份旧程序，再将便携包根目录的 `SteamWrapper.exe` 放到旧路径，保留原文件名和旁边的 `wrapper.config.json`。原有位置参数、环境变量、相对于包装器的工作目录和 Windows 完整退出码继续生效。`WaitForChildProcessTree` 控制是否等待后代。独立包装器首次运行会生成 v1 配置和中文指南。v2 的 Steam 启动选项仍为 `"<稳定 Runner 路径>" --appid "<appid>" -- %command%`。

| 候选入口与命中原因 | 全年热力图与运行状态 |
| --- | --- |
| ![汉化入口识别](docs/screenshots/entry-detection.png) | ![年度游玩记录](docs/screenshots/play-history.png) |
| ![识别规则与目录](docs/screenshots/scan-rules.png) | ![月度游玩记录](docs/screenshots/play-month.png) |

## 文档

[Astro Starlight 文档站](https://yangyus8.top/SteamWrapper/)是主要的使用与开发文档入口，提供完整[简体中文](https://yangyus8.top/SteamWrapper/zh-cn/)。

| 读者 | 从这里开始 |
| --- | --- |
| 玩家 | [开始使用](https://yangyus8.top/SteamWrapper/zh-cn/guides/getting-started/)、[游戏配置](https://yangyus8.top/SteamWrapper/zh-cn/guides/configuration/)、[故障排查](https://yangyus8.top/SteamWrapper/zh-cn/guides/troubleshooting/) |
| 开发者 | [Windows 环境](https://yangyus8.top/SteamWrapper/zh-cn/development/windows/)、[架构](https://yangyus8.top/SteamWrapper/zh-cn/development/architecture/)、[测试](https://yangyus8.top/SteamWrapper/zh-cn/development/testing/) |
| 贡献者 | [文档维护](https://yangyus8.top/SteamWrapper/zh-cn/development/documentation/)、[路线图](https://yangyus8.top/SteamWrapper/zh-cn/project/roadmap/)、[贡献指南](CONTRIBUTING.zh-CN.md) |

可编辑源文件位于 [docs/](docs/README.zh-CN.md)。历史设计和验证记录与当前使用说明分开组织。

## 本地开发

请从 `main` 创建聚焦的功能分支，并将拉取请求提交到 `main`。按自己的方式安装改动所需工具；[mise](mise.toml) 是可选的便利工具，不是贡献者要求。SDK 版本与 MSVC/SDK 安装见 Windows 环境指南。在 PATH 中准备好 PowerShell 7、.NET 和 Rust 后，WinUI 开发命令如下：

```powershell
pwsh -NoProfile -File scripts/windows/Invoke-WinUI.ps1 -Action Test
pwsh -NoProfile -File scripts/windows/Test-WinUIContracts.ps1
pwsh -NoProfile -File scripts/windows/Invoke-WinUI.ps1 -Action Publish
pwsh -NoProfile -File scripts/windows/New-WinUIRelease.ps1 -Tag v0.2.10-preview.1 -Commit (git rev-parse HEAD)
pwsh -NoProfile -File scripts/windows/Invoke-WinUI.ps1 -Action Sandbox
```

发布目录为 `target/winui/publish`，请保持整个目录完整。沙盒使用一次性的 Steam／用户数据夹具。日常预览应使用沙盒。WinUI 和各平台 Runner 门禁见测试指南。

仅维护文档时，按自己的方式安装 Node 24.18.0（已验证的参考版本）和 `package.json` 声明的 pnpm 版本，再执行：

```sh
pnpm install --frozen-lockfile
pnpm docs:dev
pnpm docs:check
pnpm docs:build
```

Node/pnpm 用于开发和静态文档构建，不是桌面应用的运行要求。

## 社区与许可证

请阅读[贡献指南](CONTRIBUTING.zh-CN.md)、[行为准则](CODE_OF_CONDUCT.zh-CN.md)、[安全策略](SECURITY.zh-CN.md)和[使用帮助](SUPPORT.zh-CN.md)。欢迎英语和简体中文反馈。报告中不得包含凭据、未脱敏用户数据、存档或游戏二进制。SteamWrapper 不注入 DLL、不修补游戏／Steam 二进制、不绕过 DRM，也不上传用户数据。

默认分支 `main` 包含 v2，使用 [Apache-2.0](LICENSE)。历史 v1 标签和提交保留其原有许可证。拉取请求以 `main` 为目标，社区模板和 GitHub Pages 文档也由该分支提供。后续工作见[交付路线图](https://yangyus8.top/SteamWrapper/zh-cn/project/roadmap/)。

[原创项目图标](assets/brand/README.zh-CN.md)结合了 Rust 风格的铜色齿轮和 Steam 风格的连杆。SteamWrapper 与 Valve 或 Rust 项目没有隶属或背书关系。

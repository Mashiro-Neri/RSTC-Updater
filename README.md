# RSTC Updater · 红石镇客户端更新器

![RSTC Updater — 红石镇客户端更新器主界面](docs/images/readme-hero.png)

**把《红石镇客户端》装好、更新好、迁好；出了问题，也能安稳退回去。**

Windows 桌面工具 · 原生控制台界面 · 解压即用

[下载最新版](https://github.com/Mashiro-Neri/RSTC-Updater/releases/latest) · [快速开始](#快速开始) · [菜单一览](#菜单一览) · [命令行](#命令行) · [故障排查](#故障排查)

## 快速开始

1. 到 **[Releases](https://github.com/Mashiro-Neri/RSTC-Updater/releases)** 下载最新的 `RSTC-Updater-<版本>.zip`。
2. 解压到任意目录，双击 `启动.bat`（或 `RstcUpdater.exe`）。**不需要**把它放进 `.minecraft`。
3. 首次使用选 **安装到新目录**，按向导走完：游戏目录 → 实例名 → 整合包来源 → 下载方式 → 确认。没提前装过 Minecraft 也没关系，原版 26.3、Fabric 0.20.1 和整合包会由向导准备好。

> **从 v4 升级？** v4 的自更新只认旧脚本资产，不会自动升到 v5。请下载 v5 的 zip，手动替换旧更新器目录。
>
> **Windows 提示「已保护你的电脑」？** 程序尚未签名。请先在 Release 页核对文件与 SHA-256，再选择「更多信息 → 仍要运行」。

## 菜单一览

主菜单用 `↑` `↓` 选择、`Enter` 确认，`Esc` / `Ctrl+C` 退出；向导里可用 `b` / `Esc` 返回或取消当前向导。

| 菜单 | 它能帮你做什么 |
|:--|:--|
| **安装到新目录** | 装好原版 26.3、Fabric 0.20.1 和整合包；支持稳定版、Beta 版与本地 zip |
| **更新现有实例** | 先预览更新计划，再应用最新整合包；保留存档与设置 |
| **从旧实例迁移** | 把旧客户端或旧实例的存档、截图、地图、设置和快捷栏搬过来 |
| **检查关键文件** | 查看状态面板，检查版本、Fabric 与资源完整性 |
| **回滚未完成更新** | 按备份与 journal 回到更新前，并说明回滚结果 |
| **检查更新器更新** | 更新更新器自身；替换失败会自动退回旧版本 |
| **设置** | 默认游戏目录、实例、下载源与代理 |
| **退出** | 关闭更新器 |

## 功能

### 安装

- **五步向导**：游戏目录 → 实例名 → 整合包来源 → 下载方式 → 确认；每一步都能返回或取消。
- **选目录**：Windows 原生文件夹选择器、手动输入；当所选目录还不是 `.minecraft` 时，可以一键在其中新建。
- **整合包来源**：稳定版（Latest）、Beta 版（包含 Pre-release）或本地 zip。本地 zip 不经过在线下载步骤。
- **下载方式**（在线时）：自动测速选最快镜像、手动选择镜像、自定义镜像地址，还可设置 HTTP 代理。
- **进度清楚**：显示百分比、大小、速度、剩余时间与当前来源；连接等待时显示已等待秒数，卡住会自动换源。
- **安装校验**：整合包下载完成后校验 SHA-256；全部就绪后输出「安装校验」结果与 `INSTALL_VERIFY=PASS`。
- **装完就整洁**：版本列表只保留红石镇客户端实例与原版 26.3；没有被其他实例引用的多余 `fabric-loader-*` 实例会清理掉。

### 更新与回滚

- **先看计划再动手**：更新前会展示更新计划；新包中不再包含的本地文件会列为「不在新包内」，只有你勾选才会删除，默认全部保留。
- **出错就回滚**：整包更新的写入、删除或校验任一步失败，都会退回到完整实例，不留半新半旧的目录。
- **备份有保护**：清理旧备份时不会误删回滚点或迁移备份。
- **回滚点看得懂**：回滚流程会列出可用的回滚点，不能回滚时也会说明原因，结果如实显示。
- **清理半成品**：没装完的实例会被单独识别，可以自行清理，不混在正常实例里。

### 旧实例迁移

- **来源**：同目录的旧实例，或外部 `.minecraft`、客户端根目录、单个实例目录。一个来源里有多个版本目录时会全部列出，由你明确选择；没有玩家数据的目录会先提示，不会硬迁。
- **先预览**：显示实际来源、目标，以及每个类别的文件数、体积与同名文件数；可选全部迁移，或自定义选择类别。
- **全程只读来源**：同名文件冲突可选「备份后覆盖」「跳过」「停止」。
- **不装死**：扫描时显示转轮、已等待秒数和已发现文件数；选定类别后复用统计，不重复扫描。
- **可回滚**：失败或取消会自动回滚，并留下 `rstc-backup\migrate_<时间戳>\report.json`；完成卡会显示实际来源、目标路径与结果。

可迁移的玩家数据（CLI 的 `--categories` 取值）：

| 键 | 内容 |
|:--|:--|
| `saves` | `saves/` 存档 |
| `screenshots` | `screenshots/` 截图 |
| `maps` | Xaero 与 JourneyMap 地图及路径点（`xaero`、`journeymap`、`XaeroWaypoints`） |
| `dh` | Distant Horizons 缓存与配置（`Distant_Horizons_server_data`、`config\DistantHorizons.toml`） |
| `settings` | 游戏设置与键位（`options.txt`、`servers.dat`） |
| `hotbar` | 已保存的快捷栏（`hotbar.nbt`） |

`mods` 与其他 `config` 文件不迁移，由整合包提供。

### 下载、镜像与代理

- **原版测速选源**：BMCLAPI2、BMCLAPI 与官方源，分别按直连与当前代理测速，并探测 `/maven` 是否可用；选最快的可用源。
- **并行下载**：原版与整合包同时下载，进度条分别显示速度、剩余时间与当前来源。
- **缓存复用**：已完整下载且 SHA-256 一致的整合包直接复用；原版由 CmlLib 复用已下载文件，不必从头再下。
- **取消不断现场**：下载中按 `Ctrl+C` 会中止下载并保留已有文件。
- **代理自检**：默认跟随系统代理；首次联网时若系统代理不通，会自动改为直连。`RSTC_HTTP_PROXY` 显式指定的代理不参与自检。
- **设置会记住**：菜单「设置」中保存的下载源与代理会写入 `config.json`，命令行模式也生效；代理输入 `auto` 可恢复为跟随系统。

## 命令行

完整参数以 `RstcUpdater.exe --help` 为准。

```powershell
# 安装 / 更新 / 迁移
RstcUpdater.exe --install-v1 <游戏目录> [--instance <实例名>] [--zip <本地包>] [--beta]
RstcUpdater.exe --update-v1 <游戏目录> --instance <实例名> [--zip <本地包>] [--dry-run] [--force]
RstcUpdater.exe --migrate-v1 <游戏目录> --from <源实例> --to <目标实例> [--categories saves,screenshots,maps,dh,settings,hotbar] [--mode abort|skip|backup]
RstcUpdater.exe --migrate-v1 <游戏目录> --from-path <外部 .minecraft 或实例目录> --to <目标实例> [--categories ...] [--mode ...]

# 状态 / 回滚 / 自更新
RstcUpdater.exe --status [游戏目录]
RstcUpdater.exe --rollback <游戏目录> --instance <实例名>
RstcUpdater.exe --check-self

# 测试与自动化辅助
RstcUpdater.exe --menu-script <脚本文件>
RstcUpdater.exe --self-update-apply

# 不带参数：进入交互主菜单
RstcUpdater.exe
```

`--update-v1` 还支持 `--keep a,b` 保留指定路径、`--options keep|pack`、`--servers keep|pack` 选择设置来源；`--migrate-v1` 支持 `--overwrite`。选项细节见 `--help`。

退出码：`0` 成功、`2` 参数错误、`3` 版本缺失、`4` 字段不符（含路径歧义）、`5` 网络错误、`6` 依赖缺失、`7` 安装失败、`8` 校验失败、`130` 取消。

## 故障排查

- **检查更新报 GitHub 403，或总提示已是最新**：匿名 GitHub API 有频率限制，被限流时可能读到旧缓存（会显示缓存时间）。设置只读 token `RSTC_GITHUB_TOKEN`，或直接到 Releases 页面下载最新版。
- **下载很慢／连不上**：在菜单「设置」里配置 HTTP 代理，或试试手动选择镜像；原版下载源异常时可用 `RSTC_VANILLA_SOURCE=official` 强制走官方源。
- **迁移失败**：先看错误提示；失败时自动回滚，并在目标游戏目录的 `rstc-backup\migrate_<时间戳>\report.json` 留下报告与备份，可据此排查。
- **问题还在**：带上错误信息、更新器版本（`--status` 可见）和对应 `report.json` 再反馈。

### 环境变量

| 变量 | 作用 |
|:--|:--|
| `RSTC_GITHUB_TOKEN` | 只读 GitHub token；匿名 API 被 403 限流时使用 |
| `RSTC_HTTP_PROXY` | 指定 HTTP 代理；菜单里已保存的代理会覆盖它 |
| `RSTC_NO_PROXY` | 设为 `1` 或 `true` 时强制直连 |
| `RSTC_VANILLA_SOURCE` | 原版下载源：`auto`（默认）、`bmclapi2`、`bmclapi`、`official` |
| `RSTC_NO_MIRROR` | 设为 `1` 或 `true` 时关闭原版镜像 |
| `RSTC_MIRROR_LOG` | 指定文件路径，写出镜像请求日志 |

## 已知限制

- 仅支持 Windows（.NET Framework 4.8 控制台程序），暂无跨平台计划。
- 程序尚未签名；首次运行可能被 SmartScreen 提示。请先在 Release 页核对 SHA-256 再运行。
- 匿名 GitHub API 可能被限流；`检查更新器更新` 在限流时可能读到旧缓存。可设置 `RSTC_GITHUB_TOKEN`，或直接查看 Releases。
- 迁移校验逐个文件比对大小：不超过 8 MiB 的文件同时校验 SHA-256，更大的文件只比大小；大文件不支持断点续传。

## 开发

- **构建**：.NET SDK 8.0；`dotnet build src\RstcUpdater\RstcUpdater.csproj -c Release`
- **运行环境**：Windows + .NET Framework 4.8；依赖 CmlLib.Core 4.1.0、Spectre.Console 0.57.2、System.Text.Json 8.0.5。
- **测试**：脚本位于 `scripts\v1\`（`smoke.ps1`、`menu-smoke.ps1`、`language-smoke.ps1`、`migration-*-smoke.ps1`、`migration-harness\`、`state-harness\`、`pack-harness.ps1`）；发布校验在 `scripts\release\`。当前验证范围见 `docs\交付说明.md`。
- **文档**：`requirements\` 有开发文档与 v4→v5 迁移指南；`docs\` 有交付说明、验收指引、发布检查清单与各版本更新说明。运行证据归档在本地 `evidence\`，不随仓库分发。
- **测试约定**：玩家真实游戏目录只读；请只在独立的临时目录里安装、更新或迁移。

## v4 旧版

`updater\` 目录保留了 v4.11 的 PowerShell 更新器，仅作历史版本与行为参考，不再修改。v4 的自动更新不会迁移到 v5，请按上面「从 v4 升级」手动替换。

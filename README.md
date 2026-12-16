# RSTC Updater · 红石镇客户端更新器 v5

红石镇客户端（Redstone Town Client）的安装 / 更新 / 迁移 / 回滚工具，替代 v4 的 PowerShell 脚本。

## 下载

从 [Releases](https://github.com/Mashiro-Neri/RSTC-Updater/releases) 下载最新 `RSTC-Updater-<版本>.zip`，解压后双击 `启动.bat`（或 `RstcUpdater.exe`）。

- 解压目录自选；**不要**放进 `.minecraft` 里也能运行。
- v4 用户：v4 自更新只认旧脚本资产，不会自动升级到 v5；请手动下载 zip 替换旧更新器目录。
- 程序暂未签名，Windows SmartScreen 提示时请核对 Release 页 SHA256 后选择“仍要运行”。

## 使用

主菜单方向键操作：`↑↓` 移动、`Enter` 确认、`Esc` / `Ctrl+C` 退出；也可按数字键直选。

| 菜单 | 功能 |
|---|---|
| 安装到新目录 | 5 步向导：游戏目录 → 实例名 → 整合包来源 → 下载方式 → 确认；支持 Windows 原生文件夹/zip 选择器 |
| 更新现有实例 | 拉取最新整合包并应用，保留存档/设置，可预览与 dry-run |
| 从旧实例迁移 | 4 步向导：目标实例 → 来源（同目录旧实例 / 外部 `.minecraft` 或实例目录 / 浏览文件夹 / 手动输入）→ 类别预览（文件数、体积、同名数；可全选或自定义，含「已保存的快捷栏」`hotbar.nbt`）→ 冲突策略（覆盖前备份 / 跳过同名 / 停止）→ 字节进度 → 结果卡。进入预览前的扫描显示转轮、秒数和已发现文件数。源实例只读，失败或取消自动回滚，报告写入 `<游戏目录>\rstc-backup\migrate_<时间戳>\report.json` |
| 检查更新器更新 | 检查并自更新（退出后自动替换、失败回滚） |
| 检查关键文件 | 状态面板 + 26.3/Fabric/资源完整性检查 |
| 回滚未完成更新 | 按 journal + 备份回滚，fail-closed |

向导中列表步骤可 `b`/`Esc` 取消本次向导并返回主菜单；手动输入步骤输入 `b` 同样取消。

### 下载与镜像
- 整合包下载：自动测速选最快镜像 / 手动选镜像 / 自定义地址，支持 HTTP 代理。
- 原版 MC：启动前自动测速（BMCLAPI2 / BMCLAPI / 官方 × 直连/代理），实测下载速度最快的源；带 `/maven` 探测，库不可用的镜像会被判为不可用。`RSTC_VANILLA_SOURCE=official` 可强制指定，`RSTC_NO_MIRROR=1` 关闭镜像。
- 原版与整合包并行下载，同一行显示两条进度条。
- 已完整下载的整合包（sha256 一致）重跑会直接复用；原版由 CmlLib 断点复用。
- 下载中 `Ctrl+C` 取消会中止并保留现场，重跑继续复用。
- 跟随系统代理时先自检：代理连不通或把 GitHub 拦成 4xx 而直连可用，自动改直连并提示（`RSTC_HTTP_PROXY` 显式指定时不参与自检）。

### 整合包来源
- 稳定版：`releases/latest`；
- Beta 版（内测）：包含 Pre-release；
- 本地 zip：手动选择，不下载、不显示镜像步骤。
- 当前稳定版为 6.0.1（26.3 / Fabric 0.20.1）；6.0 Beta 保留为历史 Pre-release，仅在手动切 Beta 通道时可见。

### 安装后
- 启动器版本列表只保留「红石镇客户端」实例与原版 26.3；多出来的 `fabric-loader-*` 目录会自动清理（被其它实例引用时保留）。
- 安装校验输出 `INSTALL_VERIFY=PASS`；整合包 sha256 强校验，校验失败拒绝应用。

## 命令行

```powershell
RstcUpdater.exe --install-v1 <游戏目录> [--instance <实例名>] [--zip <本地包>] [--beta]
RstcUpdater.exe --update-v1 <游戏目录> --instance <实例名> [--zip <本地包>] [--dry-run] [--force] [--beta]
RstcUpdater.exe --migrate-v1 <游戏目录> --from <源实例> --to <目标实例> [--categories saves,screenshots,maps,dh,settings,hotbar] [--mode abort|skip|backup]
RstcUpdater.exe --migrate-v1 <游戏目录> --from-path <外部 .minecraft 或实例目录> --to <目标实例> [--categories ...] [--mode abort|skip|backup]
RstcUpdater.exe --check-self          # 检查更新器自身更新
RstcUpdater.exe --status [游戏目录]   # 状态面板 + 关键文件检查（非交互）
RstcUpdater.exe --rollback <游戏目录> --instance <实例名>
RstcUpdater.exe                       # 无参数：交互菜单
```

测试/自动化辅助：`--menu-script <脚本>`、`--self-update-apply`。

## 故障排查

- **GitHub 限流（403）**：设置环境变量 `RSTC_GITHUB_TOKEN`（任意只读个人访问令牌）后重试，限额从 60 次/小时提升到 5000 次/小时。更新器会明确提示“正在使用本地缓存，可能不是最新”，不会静默装错版本。
- **下载很慢**：更新器默认跟随系统代理；若代理反而拖慢 GitHub，可 `RSTC_NO_PROXY=1` 强制直连，或用 `RSTC_HTTP_PROXY=http://127.0.0.1:7890` 指定代理。菜单里的代理设置优先于环境变量。
- **原版下载卡住**：先看启动时的测速结果，可直接 `RSTC_VANILLA_SOURCE=official` 强制官方源；`RSTC_MIRROR_LOG=<文件>` 可输出镜像请求日志。

## 开发

- .NET Framework 4.8 控制台程序，用 .NET SDK 8 构建；依赖 CmlLib.Core、Spectre.Console、System.Text.Json（见 `packages.lock.json`）。
- 构建：`dotnet build src\RstcUpdater\RstcUpdater.csproj -c Release`
- 测试：`scripts/v1/smoke.ps1`（32 断言）、`menu-smoke.ps1`（12）、`language-smoke.ps1`（12）、`scripts/spike/run-provision-0-2.ps1`
- 开发文档：`requirements/RSTC-Updater-5.0-开发文档.md`；验收指引：`docs/验收指引.md`；发布清单：`docs/发布检查清单.md`；发布说明：`docs/更新说明-v5.0.0.md`
- 证据原件：`evidence/`（本地保留，不入库）
- 玩家真实目录只读，测试只用独立临时目录。

## v4 旧版

`updater/` 保留 v4.11 的 `update_modpack.ps1` / `update_modpack.bat`，只读参考，不再更新。

# 项目 Review 指南（REVIEW.md）

> last-reviewed: 2026-11-11 · owner: 项目负责人

## 1. 这个项目“出错”长什么样

- 典型故障：路径拼接错导致写进玩家真实实例；删除清单误删 `saves/`；下载未校验就解压；启动器配置写坏导致 PCL2 不认版本；镜像 URL 写死进实例 json。
- 最坏后果：玩家存档丢失；实例无法启动；旧实例被覆盖。
- 用户会看到什么：`.minecraft` 目录被改乱、启动器版本列表少了/多了版本、游戏启动报错、更新器报错退出。

## 2. 必看路径

- 高风险的目录/文件模式：`versions/**`、`libraries/**`、`assets/**`、`**/PCL/**`、`**/hmclversion.cfg`、`**/options.txt`、`**/servers.dat`、`.minecraft/rstc-backup/**`。
- 本任务触及这些路径时必须升级风险、找独立 Reviewer：删除/覆盖玩家文件、迁移、启动器配置写入 → 最低 L2；批量删除/不可逆 → L3。

## 3. 必跑命令

```text
verify：   见 delivery.config.json
smoke：    RstcUpdater.exe --probe（或 delivery.config.json 定义）
identity： git rev-parse HEAD
rollback dry-run： 阶段 0 为 N/A（只写临时目录）
```

## 4. 验收必须覆盖

- 真实入口：`RstcUpdater.exe` 实际启动（不是单测）。
- 数据/文件/队列副作用：安装/更新后目标目录的文件增删清单。
- 失败/取消/超时/重启：断网、Ctrl+C、下载中断后重跑。
- 冷/热性能（如适用）：首次安装（cold）与复用已有文件（warm）的耗时/流量。

## 5. 已知噪音 / 跳过

- 可忽略的预期错误：NuGet 源 302 到 `nuget.azure.cn`；GitHub 资产下载偶发超时（重试即可）；`NETSDK1138` 之类的框架支持警告；GitHub REST 未认证 60 次/小时，实测已触发 403（用 gh 认证或 ETag 缓存）。
- 已知设计约束（v5）：CmlLib 默认安装器会下载 Java，v5 已显式移除 `JavaFileExtractor`；26.3 按 Windows 客户端规则过滤后库是 74 个（114 个 artifact 中的 40 个属于其他 OS/native）。
- 证据脚本需要 PowerShell 7+（`#Requires -Version 7.0`），Windows PowerShell 5.1 跑不了。
- 禁止当作 finding 的风格项：控制台配色、表格边框样式、日志里的中文标点。
- 历史事故→检查项：v4.11 曾因 UTF-8 编码导致启动闪退（`62788cd`），v5 所有中文输出必须显式 UTF-8；v4 自更新依赖两个资产名，v5 变更资产名时必须验证 v4 用户路径。

## 6. V1 审查记录（2026-11-12）

| 轮次 | 审查对象 | 结论 | 报告 |
|---|---|---|---|
| 1 | 9c67a6b | review-open：H1（迁移覆盖）+ M1/M2/M3/M5/M6/M8 | `evidence/v1/review/20261112_0023/REVIEW_REPORT.md` |
| 2 | 9fea547 | 6 项 closed；新 R2-M1（迁移遇只读目标崩溃/部分写入） | `evidence/v1/review/20261112_0038/REVIEW_REPORT.md` |
| 3 | f0c3fae（代码 `f5e8467`） | **PASS**：无未关闭 BLOCKER/HIGH/MEDIUM；M6 PARTIAL 不阻断（替换路径在无 v5 资产时不可达） | `evidence/v1/review/20261112_0052/REVIEW_REPORT.md` |

- 冒烟：`scripts/v1/smoke.ps1` 30 条断言，最近一次 PASS 绑代码 commit `29f02b2`（证据 `evidence/v1/smoke/29f02b2…/`）。
- 开放 LOW/NIT（不阻断）：自更新 `/PURGE` 与 E1/E2 实际替换（**发布 v5 自更新资产前必须补验**）、TUI 完整动作按键、真实网络卡死/403。
- 未验证（不得 verified）：A1b（PCL2/HMCL 实际启动/mod 生效）、真实 6.0/v5 Release 成功路径、0-7、用户验收。

## 7. 已接受 NIT（V1 代码基线 `62bde99`，第 6 轮复审 PASS）

- R4-N4（partial）：MultiPrompt 未匹配 token 静默忽略（journal 提示的 FlowFailureException 已在 `62bde99` 修复上抛）。
- R4-N2/R4-N5（open）：删除清单 PageSize、SelfUpdater 其他早期 abort 的 %TEMP% 清理。
- 未来出现 v5 自更新资产后，需把 menu-smoke 脚本输入扩为 12+ 行并补 E1/E2 实测。

## 8. A1b 用户验收记录（2026-11-12）

- 用户实测：`PCL2: A2=ok A1=ok B=ok；HMCL: A2=ok A1=ok B=ok`。
- 日志（evidence/acceptance/20261112_193644/a1b/）：三实例均 Loading Minecraft 26.3 with Fabric Loader 0.20.1、Loading 7 mods、进 Render thread、Stopping!，无 Exception。
- 结论：0-2/0-3 用户验收 PASS；V1 默认实例方案维持 A2。

## 9. V1 后补修复（PCL2 语言，2026-11-12）

- 根因：PCL2 首次启动把新实例语言写成大写 `zh_CN`，26.3 只认 `zh_cn` → 英文。
- 修复：安装时预写 PCL `Setup.ini`（`State:9` 等），并在安装/更新后把语言码规范小写。
- 用户实测：重装 RSTC-6.0-TEST 后启动为中文（120 mods 正常）。
- 该改动已由第 6 轮复审 PASS（`evidence/v1/review/20261112_2100/`）。

## 10. 内测通道 + Beta 在线验收（2026-11-12，待复审）

- 新增 `RSTC_RELEASE_CHANNEL=beta`（`ReleaseClient.GetLatestBetaAsync` 取 releases 列表里 tag 最新含 Pre-release；默认仍 `/releases/latest`）。
- 菜单状态新增「通道」行与「（Pre-release）」标记。
- 真实在线：空目录安装 6.0 Beta 成功（120 mods / sha256 一致 / PACK_APPLY=PASS），update 报已最新。
- 证据 `evidence/v1/online-beta-20261112_210729/`；需一轮快速复审（对 62bde99 之后 diff）。

## 11. R9 复审发现与真正修复（2026-11-12）

- R9 复审在 `27fd895` 上复现：越界 zip 经预览失败后 `.rstc-tmp` 仍残留（ZipArchive 句柄在 `BuildPlan` 抛错时未释放，删除被占用而静默失败）→ R8-1 实际未关闭。
- 修复：`BuildPlan` 打开句柄即负责释放（抛错时 Dispose）、`Preview` finally 释放、`DeleteFileQuiet` 增加重试；复现脚本（伪造 release 缓存 + 本地 HTTP + 越界 zip + 无效 token）实测 exit 7、实例未动、`zip_left=False`。
- 证据：`evidence/v1/review/20261112_2153/REVIEW_REPORT.md`（R9 报告）+ 本节复现输出。

- R9 复审结论：`27fd895` **FAIL**（R8-1 未真关闭）；`086e554` 修复后 R9 在固定 commit 独立重放确认 **R8-1 closed**，建议 V1 代码冻结于 `086e554`。

## 12. PCL2 语言 quirk 真正修复（2026-11-12，第 11 轮待复审）

- 之前 `State:9` 预写 Setup.ini 的方案**未被证实有效**（用户实测仍英文），根因在 PCL `GetVanillaName` 的 `jar` 优先级。
- 修复：实例 json `clientVersion=26.3` + 空 `saves` 目录 + 更新时自动补（备份 `.rstc-bak`）；用户实测中文。
- 代码 commit 见 git log；需第 11 轮复审确认无回归后冻结。

## 13. 第 11 轮复审收尾（2026-11-12，冻结 11a4a19）

- R11-1（LOW，docs）：根因文案按 PCL 源码更正为“0.0.0/无可识别版本”（A2 先命中 fabric intermediary 0.0.0），非“jar 优先”。已改开发文档更正段。
- R11-2（LOW，test gap）：新增 `scripts/v1/language-smoke.ps1`（新装 clientVersion/saves、删字段强制更新补回+备份、二次幂等）与 `smoke.ps1` 两条断言（实例 json clientVersion=26.3、saves 目录）。
- NIT（保留）：`--fetch-pack`/`--pack` 两个阶段 0 CLI 未接 Ensure（内部遗留，不影响玩家路径）；`.rstc-bak` 在只读 json 场景可能继承只读属性，需人工清属性后重试；README/交付说明轮次与基线已更正。
- 冻结：V1 代码基线 `11a4a19`；此后 test/docs-only 变更不改变代码基线。

## 14. UI 改版（ASCII 终端风格，2026-11-12，待复审）

- 新增 `Ui.cs`：ASCII 横幅（宽/窄自适应）、`-- 状态 --` 分段线、对齐的中文状态行、页脚（版本/通道）。
- 主菜单改为编号菜单（`[1] 安装到新目录 ...` + 输入编号），脚本模式仍走原 SelectPrompt（测试兼容）。
- `--status` 与「检查关键文件」改用同一套 ASCII 面板；长路径按显示宽度截断（`...`），避免中文宽度错位。
- 纯 UI 改动，不改任何业务逻辑/退出码；smoke 32/32、menu 12/12、language 12/12 复跑通过。

## 15. UI 二次改版（致敬 v4.11 红黑风格，2026-11-12，待复审）

- 用户反馈首版 ASCII 风格不如 v4.11；据用户截图重做：红色像素块 `RST` 标志 + 红色边框标题区 + 版本/通道 + 紧凑状态区 + 经典 `▲ ▼ 移动 Enter 确认` 方向键菜单（Spectre SelectionPrompt 自定义高亮：白字暗红底）。
- `--status`/关键文件检查复用同一主题；状态行压缩为 6 行减少噪音；长路径按显示宽度截断。
- 预览构建输出在 `bin\Preview\`（正式 exe 被用户运行占用，待关闭后重建）。
- 待：用户关闭运行中的更新器 → 重建正式 exe → smoke/menu/language 回归 → 复审。

## 16. UI 精致版（2026-11-12，待复审）

- 双线边框标题区（`RSTC // UPDATER` + 版本/通道），像素块 RST 标志（每字母 8×5，居中）。
- 状态区加状态圆点（实例/远端/Java/隔离），行数压到 6 行；长路径截断。
- 菜单改为全宽反白方向键菜单（`▶` 标记、白字暗红高亮、`↑↓ 移动 Enter 确认`），脚本模式仍走 SelectPrompt 不受影响。
- 预览构建在 `bin\Preview\`（正式 exe 被用户运行中的旧进程占用，待关闭后重建并回归）。

## 17. UI HUD 终稿（2026-11-12，待复审）

- 满宽红底白字标题条（版本/通道右对齐）+ 5 行 RST 像素字（上亮红/下暗红渐变）+ 标题行 + 双线规则线；boot 时逐行出现 + 扫描线动画。
- 状态区改为反白红底标签徽章（游戏目录/当前实例/…），值固定列对齐；交互模式压缩为 PATH/ENV/NET 三行 HUD。
- 菜单为全宽反白选中条（▶ + 说明），底部 `↑ ↓ 移动 Enter 确认`；交互模式每轮清屏重绘，避免滚动把标题挤出屏幕。
- GitHub Release 查询加 60s 进程内缓存 + 首次查询显示 spinner，减少菜单重绘卡顿。
- 窄终端/矮终端降级：高度 <24 行时只显示标题条+规则线。

## 18. UI 重做（纯 Spectre 渲染，2026-11-12，待复审）

- R13 复审结论：c7293b2 的“手写光标 HUD”在 80×30 真实控制台花屏（R13-1 HIGH，UI-only）；业务无回归。
- 决策：放弃手写光标/背景色混合方案，改为**纯 Spectre 渲染**——重型红框标题面板（居中 RST 像素字）、圆角红框状态表、SelectionPrompt 方向键菜单；不再手工 SetCursorPosition/ConsoleColor，避免渲染污染。
- 已删除 `Ui.ArrowMenu` 的手写实现（改为内部 SelectionPrompt），删除扫描线/满宽红条/徽章等易污染元素。
- 待：冻结干净 commit → 重建 exe → 用 ConPTY 80×30/120×30 重新验收后再冻结 UI。

## 19. UI 架构定稿：固定宽度滚动式布局（2026-11-12，待复审）

- R13/R14 暴露的根因：Windows conhost 在窗口拖动/缩放时会重排整个屏幕缓冲区；全屏 HUD（Panel Expand、满宽边框、绝对光标、Clear+重绘）必然变形/花屏。
- 定稿方案：**固定 76 列画布的滚动式输出**——所有行 ≤76 显示列；不用 Clear、不用绝对光标、不用满宽 Panel/Table；`RST` 像素标志+红条静态打印一次；状态块与编号菜单顺序追加；菜单改编号输入（无 LiveDisplay 重绘）。
- 远端版本改为只读磁盘缓存（`ReleaseClient.TryGetCached`），菜单不再阻塞网络请求；`--status` 同样不联网。
- 实测（ConCapture 读取真实控制台缓冲区，120×30）：启动 2.5s 内完整显示；模拟窗口 resize 到 100×35 后文字布局保持完整（无重排/串行）。证据：`evidence/v1/ui-layout/`。
- 已知边界：窗口宽度 < 80 列时 76 列内容软换行（建议 ≥80 列）；方向键菜单改为编号输入（为彻底消除重绘）。

## 20. TUI 正式实现（方向键 + 全屏 + 缩放安全，2026-11-12，待复审）

- 按用户要求恢复 TUI：ANSI/VT 全屏布局、方向键菜单、选中条反白；每帧整屏重绘，监听窗口尺寸变化后 `2J` 清屏重绘，拖动/缩放自动恢复正确排版（ConCapture 真实控制台缓冲区验证：120×30 初始、DOWN×3、RESIZE 到 100×35 后布局完整、Enter 进入动作后清屏输出）。
- 输入：↑↓ 移动、Enter 确认、Esc/Ctrl+C 退出、数字键 1-8 直选；动作执行时退出 TUI 进入普通滚动输出（Spectre 表格等照常），完成后按任意键重新进入 TUI。
- 回退：VT 不可用或输出被重定向时，自动退回固定 76 列滚动式布局（`--menu-script`/测试路径不变）。
- 状态数据改为本地快照（缓存版本/Java/隔离检测），不阻塞菜单绘制。
- 构建：正式 exe 待用户关闭占用后重建；预览构建 `bin\Preview\RstcUpdater.exe` 已验证 TUI。

## 21. 发布前 UI/交互/下载定稿（2026-11-13）

- 视觉：v4.11 同源红框 + 像素 RST + 红字标题；主菜单 TUI（↑↓/Enter/Esc/Ctrl+C/数字键），拖动/缩放整屏重绘；选中行仅文字宽度高亮（与旧版一致），无红色残影（背景属性检测仅顶栏/选中行）。
- 交互：安装 5 步向导（目录→实例名→整合包来源→下载方式→确认），每步 b/Esc 返回；Windows 原生 IFileOpenDialog 选择器（文件夹/zip）；稳定版/Beta/本地 zip；设置/更新/迁移分步且可返回；确认/结果页统一 `▌` 卡片。
- 下载：方块进度条（█/░ + %/MB/速度/ETA）；原版自动 BMCLAPI 镜像优先、403/404/异常回退官方；整合包自动测速/手动镜像/自定义/代理；在线安装原版+整合包**并行下载**，同一行双 mini 进度（原版/整合包/合计速度），完成后输出两条摘要。
- 安装后：清理未使用的 `versions\fabric-loader-0.20.1-26.3`（有实例 inheritsFrom 则保留），启动器版本列表只留客户端实例 + 原版 26.3。
- 回归（HEAD 前序）：smoke 32/32、menu 12/12、language 12/12、provision PASS；待终审（第 16 轮 A/B）结论后冻结发布。
- 发布前仍需：`RSTC-Updater-5.0.0.zip` 打包 + 自更新 E1/E2、0-7 真实迁移、6.0 正式版发布、仓库推送。
## 22. 终审 R16A/R16B 修复与自更新 E1/E2（2026-11-13）

- R16A：修 Ctrl+C handler 生命周期（反注册 + ObjectDisposed 容错）；原版失败/取消时真正 abort 后台整合包并清状态；校验卡片前 Clear；镜像去掉 403 的 maven/assets 映射、补 manifest 映射、支持 RSTC_NO_MIRROR；CLI 增加 --beta。
- R16B：取消不再重试（exit 130 直接中止并 abort 整合包）；获取 Release 前立即提示、该阶段 Ctrl+C 可在返回后取消；已完整整合包 sha256 一致时复用；本地 zip 不再显示第 4 步/下载源；README/发布说明改为实测口径。
- **自更新 E1/E2 真机发现并修复真实 Bug**：SelfUpdater.ApplyAsync 误用 `tempBase/zip` 路径（下载实际在 `.rstc-tmp/`），E1 曾 FileNotFound；改为使用 DownloadAssetAsync 返回值后，本地 mock Release 测通：E1 5.0.0→5.0.1 替换成功；E2 强制替换失败→回滚、版本保持 5.0.0、错误记录生成。
- 测试用 API 覆盖：`RSTC_GITHUB_API_BASE`、`RSTC_PREFERRED_MIRROR`、`--self-update-apply`、`RSTC_SELFUPDATE_FORCE_FAIL`（仅测试）。

## 23. 6.0.1 正式版发布（2026-12-13/14）

- 重打：源 `E:\其他文件\红石镇客户端\红石镇客户端26.3\.minecraft\versions\红石镇客户端`（只读）→ `RSTC-6.0.1.zip` 363,446,562 B / 346.6 MiB / 568 条目，sha256 `40E772B238204C9B812D58C971E15E519A0B9F72D66CE68819551FBA3139E04C`；overrides 543 文件（mods 120、shaderpacks 8、resourcepacks 8、config 229、emotes 172、fancymenu_data 6、data 1 + options.txt/servers.dat）。
- 个人痕迹已剔：`config/authme.jsonc`、`fancymenu_data/last_world.fmdata`、`fancymenu_data/buddy/*`；另剔除 `emotecraft-music-0.6.8-sender-test.jar`。`build-pack.ps1` 新增 `-ExtraIncludeDirs` / `-ExcludeRelativePaths`（在 staging 副本上剔除，不碰源目录）。
- 门禁：`validate-pack.ps1` 6/6 → `PACK_VALIDATE=PASS`；本地包 `--install-v1`（RSTC-6.0.1-TEST）与在线稳定通道 `--install-v1`（RSTC-6.0.1-ONLINE）都 `PACK_APPLY=PASS` / exit 0，装出实例 `versionId=6.0.1`、`RSTC_version.txt=v20261213-234000`、mods=120、shaderpacks=8、authme/buddy/last_world/sender-test 均为 0，`PCL/` 只有更新器写的 `Setup.ini`。
- 发布：整合包仓库 Release `v20261213-234000`「红石镇客户端 6.0.1」，非 Pre-release，资产 digest 与本地 sha256 一致，`releases/latest` 已指向它；README 与 `docs/更新说明-6.0.1.md` 同步。
- 待用户：用 PCL2/HMCL 起一次 `RSTC-6.0.1` 实例确认中文与 120 mods；`发布检查清单.md` §C 的 0-7 真实 v4→v5 迁移仍待做。
- **R17（真实风险，已修 439c96b，见 §24）**：未认证 GitHub API 403 限流时 `ReleaseClient.GetLatestByChannelAsync` 静默回退本地缓存（本机缓存仍是 11/13 的 5.5）→ `Installer.IsLegacyPackVersion` 判为旧 MC → 自动改走 Beta，实际装出的是 `6.0` 而不是 `6.0.1`，全程无提示。修法：缓存回退时打印缓存时间并警告"可能不是最新"；稳定通道与目标 MC 不符且 API 不可用时改为报错 exit 5，而不是静默切 Beta；README 补 `RSTC_GITHUB_TOKEN`。
- **R18（体验，已修 439c96b，见 §24）**：`NetworkConfig.CreateHttpClient` 用默认 `HttpClientHandler`，会继承 WinINET 系统代理（本机 `192.168.5.21:7890`），GitHub 下载被限到 ~50 KB/s，而 `curl --noproxy '*'` 直连 12.4 MB/s；除菜单"自定义代理"外没有 CLI/env 覆盖入口。修法：`RSTC_HTTP_PROXY`/`RSTC_NO_PROXY`，菜单代理留空=强制直连，写进 README 故障排查。
- 小瑕疵（已修 439c96b）：`--status <目录>` 在多实例目录里选中的"当前实例"是历史实例（R10-NORMAL），不是刚装的实例；现改为仅当 `LastGameDir` 与该目录一致才用记录，否则按 `RSTC_version.txt`（无则目录时间）取最新实例。

## 24. v5.0.1 发布与真实自更新 / 0-7 迁移验收（2026-12-14）

- 修复 R17/R18/实例选中（439c96b），版本号升 5.0.1；Release 构建 0 警告 0 错误。
- 回归：smoke 32/32、menu 12/12、language 12/12（证据 `evidence/v1/*/f03fb5b53db601e8735f7dd8bac5d71c3aa27f78/`）；R17 用 `RSTC_GITHUB_API_BASE=http://127.0.0.1:1/` 验证缓存警告，把缓存改成 5.5 后 `--install-v1` 正确中止 exit 5，随后恢复缓存。
- 打包：`RSTC-Updater-5.0.1.zip` 1,947,387 B，sha256 `6613A086EFE2C4973D5F558C46AFAE4504B4B7F11E8F2582C47616933CA84932`；`validate-pack.ps1 -Kind updater` PASS。已发 GitHub Release v5.0.1（latest，资产 digest 一致）。
- **E1 真实自更新**：gh 下载 5.0.0 官方 zip（1,946,556 B）→ `--check-self` 匿名 API 被 403 限流时**显示“已是最新”**（旧缓存），设 `RSTC_GITHUB_TOKEN` 后看到 v5.0.1；`--self-update-apply` 经镜像下载、校验一致、备份 20 文件后自动替换为 5.0.1+439c96b。→ 遗留运营风险：v5.0.0 用户若遇匿名限流将看不到 5.0.1，需在公告/群内置顶下载链接。
- **E2 真实回滚**：5.0.0 副本 + `RSTC_SELFUPDATE_FORCE_FAIL=1` → 版本保持 5.0.0、20 文件恢复、`%TEMP%\rstc-selfupdate-error.txt` 有记录、无 `.rstc-tmp` 残留。
- **0-7 真实 v4→v5 迁移**：源为玩家旧实例 `红石镇客户端1.21.10\versions\红石镇客户端`（144 存档/43 截图/config 302 文件）；目标 6.0.1 实例。未加 `--overwrite` 时检测到 options.txt/servers.dat 同名即拒（exit 2）；确认覆盖后迁移 189 文件/388.0MiB，`MIGRATE=PASS`，备份 `rstc-backup\migrate_20261214_004002_236`，目标截图 43、存档 144 齐全。

## 25. v5.0.2 / v5.0.3（2026-12-14）

### 25.1 v5.0.2 —— 原版测速选源 + 安装界面打磨（673ed07）

- **原版下载自动测速**（`src/RstcUpdater/MirrorSpeedTest.cs`，新增）：安装前把 BMCLAPI2 / BMCLAPI / Mojang 官方 ×（直连、系统代理/指定代理）5 个候选**并行**探测；资源探测 4 路并发 × 512 KiB，2 秒封顶；同时探测 `/maven` 库路径（`authlib-10.0.77.jar`），库不可用直接判「不可用」，避免选中「资源快、库 403」的镜像。实测测速总耗时 ~1.5s，`BMCLAPI2 直连 不可用 / BMCLAPI 直连 0.4 / 官方 直连 1.5` → 选官方直连。
- **安装界面**：`PackApplier` 的「整合包应用」表格改为 `Ui.Card` 卡片；「写入校验」同；无覆盖/删除时不再输出空的「备份目录」行；`PCL/ 跳过` 行仅在计数 > 0 时显示（6.0.1 包内无 PCL，行自动消失）。
- 回归：smoke 32/32、menu 12/12、language 12/12；真实全量安装 `--install C:\Temp\rstc-full2` exit 0 / 76s / 589.5 MiB / 8.6 MiB/s / `INSTALL_VERIFY=PASS`；真控制台抓帧（ConCapture）确认测速行、整合包应用卡片、写入校验卡片渲染（证据 `evidence/v1/ui-502/673ed07/`）。
- 发布：tag `v5.0.2`，`RSTC-Updater-5.0.2.zip` 1,951,994 B，sha256 `22A3A9B5BE60CDE53D157D57FC8F0A798D5DA8485CAC7809641ADF39C7BEC9AD`，`validate-pack -Kind updater` PASS，Release latest 资产 digest 一致。
- 调试代码 `RSTC_DEBUG_INSTALL` 已删除；README 补 `RSTC_VANILLA_SOURCE` / `RSTC_MIRROR_LOG` 说明。

### 25.2 v5.0.3 —— 系统代理失效自动回退（本机实测）

- **现象（R19）**：本机 WinINET 系统代理 `192.168.5.21:7890` 已失效但 `ProxyEnable=1`；更新器默认跟随系统代理，于是 `--check-self` 直接 `HttpRequestException`、GitHub API 全挂，只能显示旧缓存；而 `curl --noproxy '*'` 直连 200。用户双击 `启动.bat` 会踩到，表现是「明明发了新版却提示已是最新」。
- **修法**（`NetworkConfig.EnsureUsableProxy`，进程启动调用一次）：仅在未显式设置 `RSTC_HTTP_PROXY` / `RSTC_NO_PROXY` 且系统确实配了代理时探测；代理可用（2xx/3xx）直接放行，代理 4xx/5xx 或连不通而直连可用 → 自动改直连并打印 `! 系统代理不可用，已自动改为直连…`；直连也不通则保持原样（就是没网，不误导）。
- **验证**：失效代理下 `--check-self` 2 秒内回退直连并看到 `v5.0.2`；`--install C:\Temp\rstc-full3` exit 0 / 75s / `INSTALL_VERIFY=PASS`，测速行正常。
- **打包脚本**：新增 `scripts/release/build-updater-zip.ps1`（读 csproj 版本 → 收集 exe/dll/config → 生成 `启动.bat`/`使用说明.txt` → zip + sha256），取代此前手工 staging。
- 回归：smoke 32/32、menu 12/12、language 12/12（证据 `evidence/v1/*/673ed079ea28407bb200016c63e87c35046b2769/`）。
- 发布：tag `v5.0.3`，`RSTC-Updater-5.0.3.zip` 1,952,752 B，sha256 `A8420141478632DAC3E785716F61A9C9AABAB729CA5E955867EEB699F048A3A9`，`validate-pack -Kind updater` PASS。
- **部署**：`E:\其他文件\RSTC-Updater-5.0.1\` 内程序已替换为 5.0.3（保留用户的 `启动.bat`、`启动-直连加速.bat`，旧版备份在 `_bak-5.0.2`），`--check-self` 显示 5.0.3。

### 25.3 关于「PCL/ 跳过」行

- 来源：早期直接从玩家客户端目录整包打包时 `PCL/` 会被带进整合包，为避免把启动器配置发出去，更新器在应用阶段跳过并计数；该行一直无条件打印，即使为 0 也显示，才显得莫名其妙。现在只在 `PCL/` 真有文件时出现，6.0.1 及之后的包内没有 `PCL/`，这一行自然消失。

### 25.4 待用户

- PCL2 / HMCL 各启动一次 `红石镇客户端` 6.0.1 实例，确认 120 mods 与中文正常。
- 匿名 GitHub API 403 限流时旧版可能读旧缓存；发布公告里建议直接给 `RSTC-Updater-5.0.3.zip` 下载链接（或让用户设 `RSTC_GITHUB_TOKEN`）。

## 26. v5.0.4 —— 第 16 轮审查 W 项修复与发布（2026-12-14）

### 26.1 审查结论与修复范围

第 16 轮独立审查（reviewer-503，只读，`8d0223a..f723aaa`，39 提交）结论 **PASS-with-WARN**，无 FAIL。本轮修掉其中会影响实际使用的 W 项（`e386848`）：

| 项 | 问题 | 修法 |
|---|---|---|
| W1 | 原版安装计时线程只在取消/异常时置 `anyProgress`，成功路径继续打印「正在连接下载服务器…」 | 成功 `await` 后立即置位；`finally` 里 `Join(2000)` + 停 `RSTC_TEST_CANCEL_AFTER_MS` 定时器 |
| W2 | 等待整合包下载时取消被 `catch(Exception)` 误报「后台下载失败」并 `return 5` | 新增 `catch (OperationCanceledException)` → 打印「安装已取消。」`return 130` |
| W3 | 只判 stdout 重定向；stdin 重定向时 `Console.KeyAvailable`/Spectre `TextPrompt` 抛异常，且菜单调用在 try 外 | `interactive` 增 `!Console.IsInputRedirected`；菜单编号输入改 `ReadLineSafe()`（EOF/异常按取消）；`SelectPrompt` 增加编号降级；`Main` 包菜单调用 |
| W4 | TUI 取消处理器不清屏、不设 `e.Cancel`、从不退订 | 处理器只恢复光标/颜色 + `e.Cancel=true` + 置 `CancelRequested`；`Menu` 轮询标志后返回 -1；`Leave` 退订并复位 |
| W5 | 启动即探测代理（最坏 10 s），`--help/--status` 也被拖慢 | 改为 `CreateHttpClient(Configured)` 懒探测一次；代理/直连并行探测，最坏 ~5 s |
| W7 | tag 不能解析成版本时退回字典序（`beta.10 < beta.2`） | 新增 `CompareNatural` 数字段自然排序 |
| W8 | `VerifyInstall` 目录总量统计无 try/catch，异常绕过 `INSTALL_VERIFY=FAIL` | 统计异常 → 卡片标「无法统计」并 `INSTALL_VERIFY=FAIL` / exit 8 |
| W9（部分） | 菜单设置的代理不持久；状态卡把「跟随系统」显示成「不使用」 | `AppConfig` 增 `proxyUrl`；菜单载入时应用、设置时保存；状态卡改三态（跟随系统 / 直连 / 指定代理） |

保留并记录的已知限制：自动测速仍串行探测 5 个候选（~5 s，测速行会先打印提示）；镜像选择不持久化（每次默认自动测速，符合预期）；`DefaultForbiddenTargets` 仍是开发机路径常量（发布物中只是无效路径，不影响用户）；自更新成功仍走 `Environment.Exit(0)`（会跳过 `Tui.Leave`，但进程随即退出，无残留影响）。

### 26.2 验证

- 构建：`dotnet build -c Release` 0 警告 0 错误；exe 238,080 B。
- 回归（提交 `e386848`）：smoke 32/32、menu 12/12、language 12/12（证据 `evidence/v1/smoke|menu-smoke|language-smoke/e386848…/`）。
- 真实全量安装（5.0.4 同源二进制）：`--install-v1 C:\Temp\rstc-install504 --instance RSTC-504 --beta` exit 0；原版 90 s / 936.1 MiB / 10.3 MiB/s；整合包 60 s / 5.7 MiB/s；`PACK_APPLY=PASS`、`INSTALL_VERIFY=PASS`；日志中「原版下载完成」之后不再出现计时线程输出（W1 实测）。
- 附加：stdin 重定向（空输入文件）无参数启动 exit 0、无 stderr；`--status` 696 ms（懒代理探测生效）。注：该数字为未加关键文件扫描时的单次测量；5.0.5 复测含关键文件扫描为 2.2–2.3 s（见 §27.2），以 §27 为准。

### 26.3 发布与部署

- tag `v5.0.4`（`e386848`）；`RSTC-Updater-5.0.4.zip` 1,953,605 B，sha256 `6F7B5DB653E7611A5F5AC495E3F7D5A011F10C8283847D3C37F385BD2FB4E9B9`；`validate-pack -Kind updater` PASS；GitHub Release `v5.0.4`（正式版）资产 digest 与本地一致。
- 稳定目录 `E:\其他文件\RSTC-Updater-5.0.1\` 已换 5.0.4（保留用户 `启动.bat` / `启动-直连加速.bat`，旧 5.0.3 备份 `_bak-5.0.4`）；`--check-self` 显示当前 5.0.4 / 远端 v5.0.4 / 已是最新。

### 26.4 待用户

- 用 `启动.bat` 双击跑一次菜单安装/更新，确认新的 Ctrl+C、重定向与提示落地；PCL2/HMCL 启动 6.0.1 已由用户确认（`evidence/acceptance/20261214_launch-6.0.1/`）。

## 27. v5.0.5 —— R17 独立审查与收尾（2026-12-14）

### 27.1 R17 审查结论

独立审查（reviewer-504，只读，范围 `e386848` + `427beb2`，基线 `f723aaa`）结论 **PASS-with-WARN**，无 FAIL。R16 的 W1–W5/W7–W9 全部确认闭合，脚本模式提示顺序、`--help/--status` 不联网、退出码 130/8/5 无回归；同时提出 7 项 W：

| 项 | 问题 | 处置 |
|---|---|---|
| W-A | TUI 中取消安装回菜单后仍要按一次键 | 5.0.5：操作结束检测 `Tui.CancelRequested` 为真直接退出菜单 |
| W-B | `Main` 不载入保存的代理，菜单设置的 `proxyUrl` 对命令行模式不生效 | 5.0.5：入口 `ApplySavedConfig()` 载入并应用（与菜单一致，配置优先于环境变量） |
| W-C | 菜单无“恢复跟随系统代理”入口 | 5.0.5：代理输入支持 `auto` / `跟随系统`，清空指定代理 |
| W-D | 交付说明写“17 个 .cs”，实际 20 个 | 已改为 20 |
| W-E | “代理自检 | 进程启动”与懒探测矛盾 | 改为“首次联网时（懒探测）” |
| W-F | “第 12 轮独立审查”与 R16 不符 | 改为 R16/R17 |
| W-G | `--status` 696 ms、stdin 重定向、真实安装无仓库内原始证据 | 5.0.5 补 `evidence/release/5.0.5/`（facts、status 计时、stdin 重定向输出）；安装日志已在 `evidence/acceptance/20261214_install-5.0.4/` |

### 27.2 验证（提交 `bfa45ea`）

- 构建：`dotnet build -c Release` 0 警告 0 错误；exe 238,080 B，`ProductVersion 5.0.5+bfa45ea429a2d3c147a525e571988adacded130d`。
- 回归：smoke 32/32、menu 12/12、language 12/12（证据 `evidence/v1/smoke|menu-smoke|language-smoke/bfa45ea…/`）。
- stdin 重定向：空输入无参数启动 exit 0，stderr 0 字节（`evidence/release/5.0.5/stdin-redirect.*`）。
- `--status`：2,326 / 2,260 / 2,168 ms，含关键文件扫描；此前 696 ms 为未加扫描的测量，已作废（`evidence/release/5.0.5/status-*.txt`）。
- 部署后 `--check-self`：当前 5.0.5 / 远端 v5.0.5 / 已是最新。
- **E1 真实自更新复测**：GitHub Release 的 5.0.4 副本 `--check-self` 显示“发现新版本 v5.0.5”，`--self-update-apply` 下载/校验后自动替换为 `5.0.5+bfa45ea…`（`evidence/acceptance/20261214_selfupdate-5.0.5/`）。
- **E2 真实回滚复测**：同副本加 `RSTC_SELFUPDATE_FORCE_FAIL=1`，版本保持 5.0.4、20 个文件、无 `.rstc-tmp` 残留，`%TEMP%\rstc-selfupdate-error.txt` 有记录（同上目录）。

### 27.3 发布与部署

- tag `v5.0.5`（`bfa45ea`）；`RSTC-Updater-5.0.5.zip` 1,953,686 B，sha256 `2327381F76840326BD04A568564DD336C61A5253DBD978DFADFAEBEDB36D64B6`；`validate-pack -Kind updater` PASS（checks=3）；zip 内 20 个文件、无 `PCL/`、exe ProductVersion 与 tag 一致。
- GitHub Release `v5.0.5`（正式版）资产 digest 与本地一致：https://github.com/Mashiro-Neri/RSTC-Updater/releases/tag/v5.0.5
- 稳定目录 `E:\其他文件\RSTC-Updater-5.0.1\` 已换 5.0.5（保留用户两个启动 bat，旧版备份 `_bak-5.0.5`）。

### 27.4 剩余已知限制

- 自动测速仍串行探测 5 个候选（约 5 s，先打印提示）；镜像选择不持久化（每次默认自动测速）。
- 自更新成功后仍走 `Environment.Exit(0)`（跳过 TUI 收尾，进程随即退出）。
- 5.0.5 只改交互/配置载入，未重跑完整安装；真实安装数据沿用 5.0.4（936.1 MiB / 90 s / 10.3 MiB/s，两项 PASS）。

### 27.5 待用户

- 双击 `启动.bat` 复测：取消安装后应直接回退出/菜单，不再多按一次键；菜单里设代理后命令行模式也生效。

## 28. 5.0.6：测速静默与回滚提示（2026-12-14）

### 28.1 用户反馈

- 自动测速选完源后界面「卡住一会」，期间没有任何状态输出（附图显示选源后停在灰色空行）。
- 找不到「回滚未完成更新」：菜单提示“没有未完成的更新”，用户以为回滚坏了。

### 28.2 原因与修复

- 测速静默：`PackFetcher.BuildCandidates` 在后台下载线程内**串行同步**探测 5 个镜像（每个 3 s、超时 10 s），且 `SuppressProgress=true` 时所有输出被静音 → 选源后 5–15 s 无任何提示。修复：`Installer` 在关闭输出前调用新增的 `PackFetcher.PrepareMirror(url)`，先打印「整合包镜像测速（5 个源并行，约 3 秒）…」；`BuildCandidates` 改为并行探测（`Task.Run` + `Task.WaitAll`）并按 URL 缓存结果，后台线程直接复用，不再二次测速。
- 回滚提示：`RollbackAction` 只在当前游戏目录扫描 `versions/**/.rstc-journal.json`（且仅 `writing/failed`），用户取消的是临时安装目录。修复：无候选时打印已检查目录，并明确「回滚只针对中断/失败的整包更新；取消下载或已完成的更新不会留下回滚点」。

### 28.3 验证与发布

- 构建 `0468a1f`：0 警告 0 错误，exe `5.0.6+0468a1f…`（239,104 B）。
- 回归：smoke 32/32、menu-smoke 12/12、language-smoke 12/12（`evidence/v1/*/0468a1fd309ef350483f7dcd8561a2709dfd4159/`）。
- 真实安装 1（`C:\Temp\rstc-test506`）：日志新增「整合包镜像测速（5 个源并行，约 3 秒）…」与逐源结果（GitHub 直连 0.2 MiB/s、gh-proxy/hk 0.0、llkk/edgeone 失败），随后并行下载、Fabric、整包应用全部完成，`PACK_APPLY=PASS`、`EXIT=0`；全程无长时间静默。
- 真实安装 2（`C:\Temp\rstc-test506b`，日志 `evidence/acceptance/20261214_install-5.0.6/install.log`）：本次网络下 5 个探针全部超时，界面明确显示「测速：… 失败」并「测速失败，按顺序尝试」，下载仍按 GitHub 直连完成（`PACK_APPLY=PASS`、`EXIT=0`）——说明探针失败不再表现为 0.0，也不阻塞下载。
- 产物：`RSTC-Updater-5.0.6.zip` 1,954,116 B，sha256 `B2E941043AF6D18A322F61BE82B97DA903144E6D7F4D9813236D9F2293B77C5B`；`PACK_VALIDATE=PASS`（checks=3）；tag `v5.0.6`；Release digest 一致。
- 部署：稳定目录换 5.0.6（旧文件备份 `_bak-5.0.6`），`--check-self` 显示 当前 5.0.6 / 远端 v5.0.6 / 已是最新。

### 28.4 发布纪律（用户要求，2026-12-14）

- 用户指出不应为每个小修复自动创建 Release；已按用户选择删除 `v5.0.2`–`v5.0.5` 的 Release 与 tag（`gh release delete --cleanup-tag`），Releases 仅保留 `v5.0.6`。
- 以后更新器 Release 必须先征得用户确认再创建 tag/Release；本地打包先给用户 zip 路径，由用户决定发布。

### 28.5 安装「准备中」卡顿（2026-12-14 追加）

- 用户反馈：取消后重装，`原版 [ 准备中 ]` 会停留较久且速度为 0.0。
- 定位：CmlLib 在下载原版前会先核对并排队本地文件；实测该实例为 **5219 个任务**（4000+ 个 assets 小文件），此阶段没有下载字节，旧界面只有固定文案「准备中」，因此看起来像卡死。`RSTC_PROGRESS_DEBUG=1` 事件日志显示 20 秒内文件计数从 0 涨到 1262。
- 修复（`68b5258`）：
  - `ProgressLine` 新增 `SetVanillaFiles(done,total)` 与等待秒数，宽窗口显示 `核对 1123/5219`，窄窗口/重定向输出 `原版 核对 N/M`；文件总数 <50 时仍显示「准备中」，避免闪 `0/1`。
  - `Program.InstallVanillaAsync` 在 `FileProgressChanged` 中按 500 ms 节流刷新计数。
  - `Installer` 对不完整实例提示「（会先核对本地已有文件，核对阶段不产生下载字节，可能停留几十秒）」。
- 验证：复制用户中断目录到 `C:\Temp\rstc-prep508` 完整安装，exit 0，`INSTALL_VERIFY=PASS`、`PACK_APPLY=PASS`；日志中核对计数从 498/4594 递增到 1123/5219 后进入下载，原版增量 221.8 MiB、耗时 1 分 01 秒；smoke 32/32。证据 `evidence/acceptance/20261214_prepare-check/`。
- 部署：稳定目录换 `5.0.6+68b5258…`（旧文件 `_bak-5.0.6b`），未新建 Release。

### 28.6 整合包「准备中」连接卡死（2026-12-14 追加）

- 用户反馈：原版已在下载（35%、6.5 MB/s），整合包一直「准备中」，问两者是否并行。
- 实测复现（`5a8eb34` 之前）：整合包后台线程显示「连接中 241–243 秒」仍无第一个字节，原版同期已到 87% —— 不是线程串行，而是 `GetAsync` 对 GitHub 直连的 TCP/TLS 连接挂死，旧代码 `HttpClient.Timeout` 为 10 分钟，期间界面只有「准备中」。
- 修复：
  - `Installer.StartPackWatch` 每秒把「连接中 Ns · 源名」刷到进度条（`PackFetcher.ActiveSource`）。
  - `PackFetcher.GetWithConnectTimeoutAsync` 只给「拿到响应头」限时 25 秒，超时即判该源失败、切换下一镜像；正文下载保留 60 秒无数据切换。
- 验证：修复前卡死日志 `evidence/acceptance/20261214_pack-connect/install-pack-connect-hang.log`；修复后完整安装 exit 0，日志显示「整合包 2%→29%」时原版仍在核对，随后整合包先「完成」、原版继续下载（`install-parallel-ok.log`）；smoke 32/32。
- 部署：稳定目录换 `5.0.6+5a8eb34…`（旧文件 `_bak-5.0.6c`），未新建 Release。

## 29. 5.3.0 旧实例迁移重做（2026-12-15）

### 29.1 背景

- 用户实际问题：旧 `.minecraft` 与新版不在同一游戏目录（甚至另一台机器搬来的目录）时，原实现只扫描「同一 `.minecraft` 下其他实例」，且向导没有来源路径入口；用户还需要预览体积、明确同名文件策略、看到可核对的进度。

### 29.2 实现（`Migration.cs` 重写 + `Menu.MigrateAction` 四步向导 + CLI）

- 来源解析：`Migration.ResolveSources(path)` 接受 `.minecraft` 根、`versions` 目录或实例目录；实例判定 = 含 `options.txt` / `mods/` / `saves/` / `RSTC_version.txt`。`DiscoverSources` 仍列同目录实例；外部来源与上次选择（`AppConfig.LastMigrateSource`）合并进候选，去重按绝对路径。
- 类别与目标：白名单不变（存档、截图、地图/小地图含 `XaeroWaypoints*`、DH 缓存、设置与键位）；所有操作改为「源实例绝对路径 → 目标实例绝对路径」；源与目标重叠（相同/互相包含）直接拒绝。
- 冲突策略 `ConflictMode`：
  - `Backup`（默认）：目标同名且内容不同 → 先复制到 `<游戏目录>/rstc-backup/migrate_<时间戳>/files/<相对路径>` 再覆盖；
  - `Skip`：只补缺失，同名（无论内容）跳过；
  - `Abort`：只要存在内容不同的同名文件即停止，不写盘；
  - 内容相同（长度 + SHA-256，>8 MiB 只比长度）一律计入「跳过（内容相同）」，不产生备份。
- 进度：`ProgressLine.DrawTransfer` 显示字节进度、文件计数、当前文件名、速度与剩余；回调按 80 ms 节流。`Migration.Run` 接受 `Func<bool> cancelled`（菜单接 `Tui.CancelRequested`），取消/异常都会删除本次新建文件并按备份恢复被覆盖文件，备份目录保留。
- 校验与报告：每个文件复制后校验长度，≤8 MiB 再比 SHA-256；每次运行写 `rstc-backup/migrate_*/report.json`（来源、目标、策略、类别统计、跳过/备份/校验计数、起止时间、耗时、结果）。
- CLI：`--migrate-v1 <游戏目录> --from-path <路径> --to <实例> [--mode abort|skip|backup] [--categories ...]`；`--from` 与 `--from-path` 二选一；旧的 `--overwrite` 等价 `--mode backup`，不带则等价 `abort`。多实例路径返回 exit 4 并列出实例目录。
- 菜单：1/4 目标实例 → 2/4 来源（同目录实例 / 外部候选 / 浏览文件夹 / 手动路径）→ 3/4 类别预览（名称、文件数、体积、目标同名数）+「全部迁移 / 自定义」→ 4/4 冲突策略（仅同名 >0）→ 确认卡（来源路径、目标、类别、文件数、体积、同名数与策略）→ 字节进度 → 结果卡（耗时、跳过、备份、报告路径）；脚本模式保持「来源 → 类别 → y」顺序，兼容 `menu-smoke`。

### 29.3 验证（2026-12-15，构建 `13d681d` + 工作树）

- 构建 0 警告 0 错误（`C:\Temp\rstc-build-530`）。
- `smoke.ps1 -GameDir C:\Temp\rstc-full3`：32/32（含默认拒绝 exit 2、`--overwrite` 备份、只读目标失败回滚）。
- `menu-smoke`：12/12（安装 → 关键文件 → 迁移 1 个存档 → 自更新）；`language-smoke`：12/12。
- 外部来源实测（`C:\Temp\rstc-mig530`）：`.minecraft` 之外的旧实例，`--from-path ... --mode backup` → exit 0，6 个文件 / 2.0 MiB，备份 2 个同名文件，`report.json` 写入；再次运行为 6 个「内容相同」跳过；`skip` 模式保留目标 `options.txt` 不被覆盖；`abort` 模式 exit 2 且备份目录数量不变。
- 失败回滚实测（`C:\Temp\rstc-mig530b`）：目标截图只读 → 复制失败，已创建文件删除、被覆盖文件恢复、`迁移失败…已回滚`、exit 2，备份目录保留。
- 证据：`evidence/v1/{smoke,menu-smoke,language-smoke}/13d681da832dc10901143a03357858a3c20e324a/`。

### 29.4 已知限制与后续

- 预览表的「同名」按存在计数；`Abort` 运行时才按内容区分（全相同则不拦截）。
- 校验对大文件只比长度；不做断点续传/跨盘 rename 优化；失败回滚依赖备份完整可读。
- 迁移报告只在本地；不做「从备份一键还原」入口（回滚自动发生，手动还原仍需按目录复制）。
- 未创建 GitHub Release（按 §28.4 发布纪律，需用户确认）。GitHub 最新仍是 5.0.6。

### 29.5 收尾：验证、部署与产物（2026-12-15 晚）

- 恢复工作后重新 dotnet build -c Release -o src\RstcUpdater\bin\Release\net48：0 警告 0 错误，exe ProductVersion 5.3.0+0868c98bd17680c6c162522879ce565156832df9。
- scripts/release/build-updater-zip.ps1 -OutDir evidence/release/5.3.0 → RSTC-Updater-5.3.0.zip 1,964,663 B，sha256 08B09672B523332E670DEB4D9CF94B655BC40A6A17E607A93A381A7FE15A004F；validate-pack.ps1 -Kind updater → PACK_VALIDATE=PASS（checks=3 failures=0，16 DLL，无 PCL/）。
- 部署到稳定目录 E:\其他文件\RSTC-Updater-5.0.1\：先把旧的非 bat 文件（19 个）备份到 _bak-5.3.0，再覆盖（20 个非 bat 文件），保留用户的两个 启动*.bat。RstcUpdater.exe 版本 5.3.0+0868c98。
- 文档同步到 5.3.0：本文件、docs/验收指引.md、docs/交付说明.md、docs/发布检查清单.md §G、PROJECT_PROFILE.md、README.md（迁移向导与 CLI）。
- 未建 tag、未推 GitHub Release（发布纪律）；未重跑全量安装（5.3.0 仅改迁移与菜单流程，smoke/menu/language 已在 13d681d 工作树上 PASS）。

## 30. 5.4.0 安全收尾：更新删除、半成品清理与迁移失败回滚（2026-12-15）

### 30.1 背景

- 独立审查 reviewer-518 对 5.3.0 提出 P0/W 项（更新成功后旧标记未清、半成品目录无法识别与清理、更新计划删除文案含糊、迁移部分失败/取消/回滚不完整时仍可能报成功、只读目标与联接来源处理不足、窄窗口进度行折行等）。
- 用户要求：把审查项完整收尾并交付，不中途反复询问；HUD 风格保持冻结，玩家真实目录继续只读。

### 30.2 实现（提交 `77cbf6f`）

- 安装中标记与更新删除：`Installer.InstallFlowAsync` 在写入实例前放 `.rstc-installing`（`IncompleteMarker`）并在成功后删除；`UpdaterFlow` 在整包更新成功后也删除旧标记，避免已更新实例永被误判为半成品。CLI `--update` 默认删除包外本地文件、`--keep` 可保留，计划卡文案为「不在新包内（N 个本地文件；命令行 --update 默认删除，--keep 可保留）」；菜单更新预览用新增的 `MultiSelectPrompt` 让用户勾选要删除的本地文件（不勾选 = 全部保留，参看 `Menu.cs` 1696 行附近）。
- 半成品实例：`Installer.IsIncompleteInstallation(gameDir, name)` 在目录没有 `RSTC_version.txt` 与 `modrinth.index.json` 时，有 `.rstc-installing` 标记、或存在实例 json 却无同名 jar（A2 平铺实例特征）即视为未完成；旧版 `json+jar` 视为完整，原版版本目录不误判。`Installer.DeleteIncompleteInstallation` 只删除 `versions` 下确认为未完成的实例，返回 null 表示成功，否则返回可读原因。菜单自定义安装遇到同名半成品会给出「删除这个未完成的目录，继续用这个实例名安装 / 保留它，换个实例名 / 返回菜单」三选，删除前二次确认并明确不进备份；快速安装遇到遗留半成品会提示并另用新名字，不动旧目录。
- 迁移健壮性（`Migration.cs`）：
  - `ResolveSources(path, gameDir)` 优先解析 `versions/*` 实例，不把 `.minecraft` 根自身当作实例；直接指向实例目录仍可用；多实例歧义返回 exit 4 并列出候选。
  - `WalkFiles` 不跟随联接/符号链接，扫描到链接或读取失败时拒绝迁移且不写入任何文件（`无法完整读取来源目录，未写入任何文件`）。
  - 覆盖前先登记备份；写入后校验失败、只读目标、异常、用户取消（菜单 Esc、CLI Ctrl+C，exit 130）都会回滚：删除本次新建文件、按备份恢复被覆盖文件；备份目录保留供人工核对。
  - 回滚结果如实上报：`MigrationReport` 的 `RolledBack` / `RollbackRestored` / `RollbackRemoved` / `RollbackFailed`（失败项列表），只有备份全部恢复且无失败项才 `RolledBack=true`；备份缺失等导致回滚不完整时输出「回滚未完全成功」，不得声称已回滚；成功校验才输出 PASS。
  - CLI 校验 `--categories` 白名单，未知类别直接报错；帮助文本更新 `--from-path`、`--mode` 与退出码 130。
- 下载/进度：`PackFetcher.AbortRequested` 取消时立即中止等待；`ProgressLine.DrawTransfer` 按窗口宽度逐级缩短尾部信息与进度条，避免窄窗口折行。
- 版本：`RstcUpdater.csproj` Version/AssemblyVersion/FileVersion 升至 5.4.0；`InternalsVisibleTo("RstcMigrationHarness")` 仅供测试程序集访问内部方法。

### 30.3 验证（Release 构建，提交 `77cbf6f` / `0c33041` 同码）

- `dotnet build src\RstcUpdater\RstcUpdater.csproj -c Release`：0 警告 0 错误；exe `ProductVersion=5.4.0+0c33041e784fa9daf489d836fd7c5e503cbb92de`。
- 回归（证据目录 `evidence/v1/*/77cbf6fb4faff29584212e061ac80a915d024ecd/`）：
  - `smoke.ps1 -GameDir C:\Temp\rstc-smoke54\game`：32/32 PASS（`V1_SMOKE=PASS`），覆盖新装、计划预览、整包更新、坏包拒绝、迁移默认拒绝/显式覆盖/只读目标失败回滚、自更新检查、状态检查。
  - `menu-smoke.ps1 -GameDir C:\Temp\rstc-smoke54\menu-game`：12/12 PASS（`V1_MENU_SMOKE=PASS`），脚本驱动真实 HUD：安装、关键文件检查、迁移、自更新检查、退出与异常脚本。
  - `language-smoke.ps1 -GameDir C:\Temp\rstc-full3`：12/12 PASS（`V1_LANGUAGE_SMOKE=PASS`），覆盖 `clientVersion`/`saves` 补丁、备份与幂等。
- 新增对抗性测试：
  - `scripts/v1/migration-harness`（`evidence/v1/migration-harness/77cbf6f…/harness.txt`）：25 个 `[OK]`，`MIGRATION_HARNESS=PASS`。覆盖 F1 写入后校验失败→回滚且报告失败；F2 只读目标→回滚；F3 取消→删除新文件、恢复被覆盖文件、报告 `rolledBack=True restored=1 removed=1`；W1 `versions` 优先；W3 备份缺失时不得声称已回滚；W4 联接来源拒绝且秘密文件不进入目标。
  - `scripts/v1/state-harness`（`evidence/v1/state-harness/77cbf6f…/harness.txt`）：11 项 `PASS`，`STATE_HARNESS=PASS`。覆盖完成标记判定、`RSTC_version.txt` 完整、拒绝删除完整实例、旧版 json 无 jar 判定、`modrinth.index.json` 不误判、非法实例名拒绝、删除半成品成功与不存在目录。
- 部署后实测：稳定目录 `RstcUpdater.exe --check-self` exit 0：当前 5.4.0、远端 v5.0.6、结论「已是最新版本（当前 5.4.0）」（远端较旧，不触发降级）。

### 30.4 产物、部署与收尾

- `scripts/release/build-updater-zip.ps1 -OutDir evidence/release/5.4.0` → `evidence/release/5.4.0/RSTC-Updater-5.4.0.zip`：1,970,428 B，sha256 `08D8933F6045BEE39B12ADB17EDB13A135BA31981638B80A0CECDDE8EFB08726`（同名 `.sha256.txt`）。
- `validate-pack.ps1 -Kind updater` → `PACK_VALIDATE=PASS`（checks=3 failures=0；含 exe、16 DLL、无 `PCL/`，`evidence/release/5.4.0/validate.txt`）；包内 exe 版本 `5.4.0+0c33041…`，与构建一致。
- 部署到稳定目录 `E:\其他文件\RSTC-Updater-5.0.1\`：先备份现有 20 个非 bat 文件到 `_bak-5.4.0`；从包覆盖 19 个文件（不含 `启动.bat`），sha256 逐一比对 0 不一致；用户两个 `启动*.bat` 哈希未变；旧 `RstcUpdater.pdb` 已备份后移除（不在发布包内）。稳定目录部署后 21 个文件，exe 版本 `5.4.0+0c33041e784fa9daf489d836fd7c5e503cbb92de`。
- 仓库卫生：`.gitignore` 增加 `scripts/**/bin/`、`scripts/**/obj/`，测试程序集构建产物不再入库（提交 `0c33041`）；并修复 §29.5 两条记录中两处误入的控制字符（NUL/垂直制表），内容不变。
- 文档同步：本文件、`docs/发布检查清单.md`（§H）、`docs/验收指引.md`、`docs/交付说明.md`、`PROJECT_PROFILE.md`。

### 30.5 已知限制

- 未建 tag / 未推 GitHub Release（5.0.7 起的发布纪律：需用户先同意）；GitHub 最新 Release 仍是 v5.0.6，因此在线自更新不会把用户升到 5.4.0，本地稳定目录即交付物。
- 本版未重跑在线全量安装（约 90 s / 936 MiB）；5.4.0 对安装路径只新增完成标记、清理半成品与成功后的删除，已由 `smoke` 本地安装与两个 harness 覆盖，真实安装链路自 5.1.0 起未变更。
- 迁移写入后校验对 >8 MiB 文件只比长度；失败回滚依赖备份可读；回滚不完整时程序只如实报告，人工核对备份目录仍是最终手段。
- 自更新成功后仍以 `Environment.Exit(0)` 结束进程（既有行为，未在本版改动）；5.4.0 的差异随后由 reviewer-541 复审并提出 9 项（3 P1 / 4 P2 / 2 P3），均已在本版 5.5.0 修复（§31）。5.5.0 修复稿的二次复审因审查上下文耗尽未完成，见 §31.5。

## 31. 5.5.0：整包事务、迁移幂等与半成品判定修复（2026-12-15）

### 31.1 背景

- 独立审查 reviewer-541 复审 5.4.0，确认 9 个问题（3 个 P1、4 个 P2、2 个 P3）：
  - P1-1 整包安装/更新的写入或删除阶段抛异常时不自动回滚，journal 留在 `writing`，实例半新半旧。
  - P1-2 journal 漏记 `modrinth.index.json` 与 `RSTC_version.txt`；`done` 早于校验；校验失败不可回滚且备份不再受保护。
  - P1-3 `TrimBackups` 会删掉迁移备份 `rstc-backup\migrate_*`，也可能删掉本次成功更新自己的备份。
  - P2-1 迁移「完整重跑」返回 exit 2 / 报错，但 report 写 `success:true, files:0, skippedIdentical:N`。
  - P2-2 迁移的顶格类别目录/顶层文件是联接或符号链接时被跟随。
  - P2-3 `IsIncompleteInstallation` 的「json 无 jar」启发式既误伤 Fabric/26.3 版本目录，又漏判空目录与 json+jar 半成品；标记写入晚于 `CreateInstance`。
  - P2-4 早期拒绝（冲突 abort、无文件）没有 `report.json`。
  - P3-5 `--categories` 空白与空串处理不一致。
  - P3-6 `DrawTransfer` 在极窄窗口（≤17 列）仍可能超出。
- 用户要求继续完整收尾、不中途反复询问；HUD 风格冻结，玩家真实目录只读。

### 31.2 实现（提交 `ccd4301`）

- **整包更新/安装事务化（`PackApplier.cs`）**：
  - `Apply` 开始时先写 journal（`writing`，备份路径取 journal 中已记录的真实目录），记录 `modrinth.index.json` 与 `RSTC_version.txt` 等生成文件；任何写入/删除异常都会进入同一回滚路径（删除本次新建文件、按备份恢复被删/被覆盖文件），成功后 journal 才写 `done`。
  - 应用后校验（`PACK_VERIFY`）失败不再输出 `PACK_APPLY=PASS`：先打印 `PACK_VERIFY=FAIL`，自动回滚，返回 exit 8；写入异常回滚后返回 exit 7，输出「正在自动回滚」「已自动回滚成功」，journal 写 `rolledback` 而不是 `done`。
  - 回滚只使用 journal 记录的备份；备份缺失时拒绝回滚（「备份缺失，拒绝回滚」），journal 记 `failed`，不伪称 `rolledback`，该失败 journal 与 `migrate_*` 备份均受 `TrimBackups` 保护（只清理非保护、超出保留数的整包备份）。
- **迁移幂等、联接与早期 report（`Migration.cs`）**：
  - 完整重跑且全部文件相同：exit 0、`MIGRATE=PASS`，report `success:true, files:0, skippedIdentical>0`，提示「无需复制文件」。
  - 顶层类别目录/文件为联接或符号链接同样拒绝（exit 2），不复制、不覆盖目标、不读出链接指向的秘密文件。
  - 冲突 abort / 无文件的早期拒绝也写 `report.json`（`success:false`、消息、`backupRoot` 与报告目录一致），且不复制、不备份任何文件。
  - `--categories` 每项先 trim 两侧空白再校验；空项被拒绝并给出可读错误「不支持空项」。
- **半成品判定（`Installer.cs`、`Menu.cs`）**：
  - `IsIncompleteInstallation` 只认 `.rstc-installing` 标记；原版 26.3 与 Fabric profile（`fabric-loader-0.20.1-26.3`）永不判半成品；json 无 jar 的完整/普通版本、空目录、无 marker 的 `modrinth.index.json` 目录都不再误判。
  - 安装流程在 `CreateInstance` 之前创建实例目录并写入 marker；成功后删除 marker；`DeleteIncompleteInstallation` 仍只允许删除 `versions` 下名字合法且带 marker 的目录。
- **窄窗口进度与选中态（`ProgressLine.cs`、`Menu.cs`）**：
  - `DrawTransfer` 去掉宽度下限：尾串逐级缩短（full→short→mini），条宽不足 10 再缩，不足 4 时隐藏进度条只留百分比；仍超宽时截断，宽度≤0（重定向日志）不截断。
  - `SelectPrompt` 选中行背景由 DarkCyan 改为与其它菜单一致的 Red + White（HUD 风格不变）。
- 版本升至 5.5.0；新增入库 `scripts/v1/pack-harness.ps1`（pack 事务/Trim/迁移幂等对抗性测试）；`state-harness` 扩展半成品判定断言，旧 stage-0 pack spike 的 journal 断言同步为 `failed`。

### 31.3 验证（Release 构建，提交 `ccd4301`）

- `dotnet build src\RstcUpdater\RstcUpdater.csproj -c Release`：0 警告 0 错误；exe `ProductVersion=5.5.0+ccd4301a992e9710c42d718542b19a008e59e3a6`，`FileVersion=5.5.0.0`。
- 回归（证据目录 `evidence/v1/*/ccd4301a992e9710c42d718542b19a008e59e3a6/`）：
  - `smoke.ps1 -GameDir C:\Temp\rstc-release55\game`：32/32 PASS（`V1_SMOKE=PASS`）。
  - `menu-smoke.ps1 -GameDir C:\Temp\rstc-release55\game`：12/12 PASS（`V1_MENU_SMOKE=PASS`）。
  - `language-smoke.ps1 -GameDir C:\Temp\rstc-release55\game`：12/12 PASS（`V1_LANGUAGE_SMOKE=PASS`）。
- 对抗性测试：
  - `scripts/v1/pack-harness.ps1` → **55 项 PASS**，`PACK_HARNESS=PASS checks=55`（`evidence/v1/pack-harness/ccd4301…/harness.txt`）。覆盖 A 写入异常 exit 7 自动回滚（版本号/index/options/文件恢复，journal=`rolledback`，不输出 `PACK_APPLY=PASS`）；B 校验失败 exit 8 自动回滚；C 正常更新 `done`；D 备份缺失拒绝回滚 + journal=`failed` + 失败备份与 `migrate_*` 不被 Trim + 非保护整包备份只留最近 3 份；E 冲突 abort 早期拒绝也写 report.json 且 `backupRoot` 正确、无文件复制；F categories 空白 trim、空项拒绝、完整重跑 exit 0 且 files=0；G 顶层 saves 联接被拒、秘密文件未复制、目标存档未改。
  - `scripts/v1/migration-harness`：25 个 `[OK]`，`MIGRATION_HARNESS=PASS`（含 F1 校验失败回滚、F2 只读、F3 取消、W1 versions 优先、W3 备份缺失如实报告、W4 联接）。
  - `scripts/v1/state-harness`：16 项 `PASS`，`STATE_HARNESS=PASS`（半成品标记、原版/Fabric 排除、拒绝删除完整实例、非法名拒绝、删除带标记目录）。
  - 旧 `scripts\spike\run-pack-0-5.ps1 -GameDir C:\Temp\rstc-spike55b`：47/47 PASS，`PACK_0_5=PASS`（`evidence/stage0/pack-0-5/ccd4301…/`）。
- 部署后 `RstcUpdater.exe --check-self` exit 0：当前 5.5.0 / 远端 v5.0.6 → 已是最新版本（远端较旧，不触发降级）。

### 31.4 产物、部署与收尾

- `scripts/release/build-updater-zip.ps1 -OutDir evidence\release\5.5.0` → `evidence/release/5.5.0/RSTC-Updater-5.5.0.zip`：**1,972,028 B**，sha256 `0DB38577032BC04E6FF1FFBB5CE6E2FD411CCF15D12709B1C816B30FBF458C21`（同名 `.sha256.txt`）。
- `validate-pack.ps1 -Kind updater` → `PACK_VALIDATE=PASS`（checks=3 failures=0；包含 exe、16 DLL、无 `PCL/`；`evidence/release/5.5.0/validate.txt`）。
- 部署到稳定目录 `E:\其他文件\RSTC-Updater-5.0.1\`：原 19 个非 bat 文件备份至 `_bak-5.5.0`；从包覆盖 19 个文件（跳过包内 `启动.bat`，保留用户的 `启动.bat` 与 `启动-直连加速.bat`），逐文件 sha256 比对 0 不一致、bat 哈希未变；部署后 21 个文件，exe `ProductVersion=5.5.0+ccd4301a992e9710c42d718542b19a008e59e3a6`，exe sha256 `DCC718DB2FB727E9F957E9BD74BEACEF8C0798371A72C7137212FEBE0513380D`。
- 文档同步：本文件、`docs/发布检查清单.md`（§I）、`docs/验收指引.md`、`docs/交付说明.md`、`PROJECT_PROFILE.md`；`master` 已推送。

### 31.5 已知限制

- **未建 tag / 未推 GitHub Release**（5.0.7 起惯例：公开前需用户同意）。GitHub 最新 Release 仍是 v5.0.6，因此在线自更新不会把用户升到 5.5.0；稳定目录即本地交付物。
- 自动回滚只覆盖进程内的写入/删除异常与校验失败；进程被强杀或断电时 journal 留在 `writing`，需按既有 `--rollback` / 菜单回滚处理，不能凭空自动恢复。
- 本版未重跑在线全量安装（依赖网络下载 26.3 与 6.0.1）；验证使用离线夹具、真实 CLI 流程与对抗性 harness。既有真实全量安装证据见 `docs/交付说明.md` §3（5.0.4/5.0.6）。
- reviewer-541 列出的可选体验项未在本轮改造：Beta 通道选择不持久化；部分向导子步骤的 `b`/Esc 返回主菜单而非上一级；`--status` 约 2 秒。
- reviewer-541 对 5.5.0 修复稿（`ccd4301`）的二次复审在输出结论前上下文耗尽、未留下审查意见；因此本轮没有新的独立复审结论。修复由作者复核，并由 §31.3 的 pack / migration / state 对抗 harness、smoke、menu-smoke、language-smoke 与旧 stage-0 spike 覆盖；建议下一次独立审查优先覆盖 `ccd4301` 的 `PackApplier` 事务与 `Migration` 幂等改动。

## 32. 5.5.1：旧客户端根目录识别与迁移向导保留现场（2026-12-15）

### 32.1 问题与根因

- 用户实测反馈（截图）：在「从旧实例迁移」里选「手动输入路径」，输入旧客户端根目录（如 `E:\其他文件\红石镇客户端\红石镇客户端26.3`）后提示「该路径下没有找到可迁移实例（需包含 options.txt、mods 或 saves）。」并退回主菜单。
- 根因 1（路径解析）：`Migration.ResolveSources` 只识别直接给出的 `.minecraft`、`versions`、实例目录；旧客户端常见的「客户端根目录 → `.minecraft` → `versions` → 实例」布局中，客户端根目录本身既没有 `versions` 也没有 `options.txt`/`mods`/`saves`，于是返回 0 个来源。该缺陷自 5.3.0 重做后一直存在。
- 根因 2（向导现场丢失）：`Menu.MigrateAction` 在 `ChooseSourceFromPath` 返回 `null`（路径无效、只有目标自身、浏览取消、多实例取消）时直接 `return` 回主菜单；用户输错或取消一次就得从目标实例开始重走。
- 测试缺口（如实记录）：5.3.0–5.5.0 的 `migration-harness` 只覆盖 `.minecraft` 根、`versions` 根、实例目录和「含 versions 的根」，没有覆盖「客户端根目录下嵌套 `.minecraft`」；`menu-smoke.ps1` 的迁移成功路径只喂合法来源，没有覆盖解析失败后的重试。因此 5.5.0 的 25 项 harness、32/32 smoke、12/12 menu-smoke、12/12 language-smoke 全绿仍没有拦住这个真实路径缺陷。这不是环境问题，而是测试设计缺口。

### 32.2 实现（提交 `015b294`）

- **路径解析（`Migration.cs`）**：
  - 新增有界递归 `CollectSources(dir, gameDir, result, depth)`（最大深度 3）：目录内有 `versions` 时只枚举其中通过 `LooksLikeInstance` 的实例（不把整 `.minecraft` 根另算一个实例）；否则若有嵌套 `.minecraft` 就先递归进去；再无则扫描子目录，子目录含 `.minecraft`/`versions` 视为客户端根并递归，否则像是实例的直接收集。`ResolveSources` 对结果按规范化路径去重、按名称排序。仍然跳过联接/符号链接，不读取其指向内容。
  - 支持的输入形态：客户端根目录（内含 `.minecraft`）、`.minecraft`、`versions`、实例目录，以及装着多个客户端的上一级目录。
- **向导重试（`Menu.cs`）**：
  - `MigrateAction` 的来源选择包进 `while (source == null)`：无效路径、取消原生选择器、只有目标自身时显示说明并留在本步骤重新选择，不再退回主菜单；`b`/Esc/「返回菜单」仍按原设计取消。
  - `ChooseSourceFromPath` 解析后先排除目标实例自身；多个客户端根时先按客户端选择（`ClientRootName`，重名才附完整路径），同一客户端有多个实例时再列实例 `名称 — 完整路径` 让用户选。
  - 手动输入提示改为「输入旧实例或客户端文件夹（含 .minecraft；b 返回）:」；错误提示补充可接受的路径类型。未改 HUD 风格。
- **版本与测试**：`RstcUpdater.csproj` 升至 5.5.1；`Program.cs` 帮助/版本描述同步；`migration-harness` 新增 N1（客户端根/`.minecraft`/`versions`/实例四形态、外部性标记）与 N2（上一级目录解析全部客户端根、去重、有 `versions` 时不把 `.minecraft` 根另计）共 8 条断言；新增 `scripts/v1/migration-menu-smoke.ps1`（合成临时夹具，用 `RSTC_MENU_SCRIPT` 驱动真实 TUI 菜单：进入迁移 → 选「手动输入路径」→ 输入不存在的目录 → 确认仍停在来源步骤 → 输入旧客户端根 → 选择客户端 → 迁移设置类别 → 校验结果与源未改动）。

### 32.3 验证（Release 构建，提交 `015b294`）

- `dotnet build src\RstcUpdater\RstcUpdater.csproj -c Release`：0 警告 0 错误；exe `ProductVersion=5.5.1+015b294061a41d9ae8ce6c088da67fe0be6d413a`，`FileVersion=5.5.1.0`，sha256 `C776E3333C9D91C2AEB883843C111A12926C81971318E23392155FE067D13047`。
- 回归（证据目录 `evidence/v1/<suite>/015b294061a41d9ae8ce6c088da67fe0be6d413a/`）：
  - 新增 `migration-menu-smoke.ps1`：8/8 PASS，`V1_MIGRATION_MENU_SMOKE=PASS`（`evidence/v1/migration-menu-smoke/015b294…/facts.txt`）。
  - `migration-harness`：**33 个 `[OK]`**（原 25 + 新增 8），`MIGRATION_HARNESS=PASS`。
  - `state-harness` 16 项 PASS；`pack-harness.ps1` 55 项 PASS（`PACK_HARNESS=PASS checks=55`）；旧 stage-0 pack spike 47/47 PASS（`evidence/stage0/pack-0-5/015b294…/`）。
  - `smoke.ps1 -GameDir C:\Temp\rstc-release55\game`：32/32 PASS；`menu-smoke.ps1`：12/12 PASS；`language-smoke.ps1`：12/12 PASS。
- 真实只读目录复验（只读玩家目录，未写入）：`RstcUpdater.exe --migrate-v1 C:\Temp\rstc-probe551b\game --from-path "E:\其他文件\红石镇客户端\红石镇客户端26.3" --to T --categories settings --mode skip` → exit 0，输出「游戏设置与键位: 2 个文件 / 总计: 2 个文件 / 来源未改动 / MIGRATE=PASS」；证据 `evidence/v1/migration-sources/015b294…/real-client-root.txt`。这正是 5.5.0 报「该路径下没有找到可迁移实例」的那个客户端根目录。
- 同目录 CLI 对「上一级目录含多个实例」仍按原安全约定 exit 4 并列出候选（`parent-folder.txt`）；交互菜单则会按客户端分组提供选择，不再直接失败。`--from-path` 的歧义拒绝是刻意保留，避免选错来源。

### 32.4 产物、部署与收尾

- `scripts/release/build-updater-zip.ps1 -OutDir evidence\release\5.5.1` → `evidence/release/5.5.1/RSTC-Updater-5.5.1.zip`：**1,972,672 B**，sha256 `C0CA69438C128E6F6C3BD3FE074074AD34839A3DE1651AC576802D19EB58783C`（同名 `.sha256.txt`）。
- `validate-pack.ps1 -Kind updater`：`PACK_VALIDATE=PASS`（checks=3 failures=0；含 exe、16 DLL、无 `PCL/`；`evidence/release/5.5.1/validate.txt`）。
- 部署到稳定目录 `E:\其他文件\RSTC-Updater-5.0.1\`：19 个旧非 bat 文件备份至 `_bak-5.5.1`；从包覆盖 19 个非 bat 文件（包内 `启动.bat` 未采用，保留用户 `启动.bat` 与 `启动-直连加速.bat`），逐文件 sha256 比对 0 不一致、两个 bat 哈希未变；部署后 21 个顶层文件，exe `ProductVersion=5.5.1+015b294…`、sha256 `C776E333…13047`。
- 部署后 `RstcUpdater.exe --check-self` exit 0：当前 5.5.1 / 远端 v5.0.6 → 已是最新版本（远端较旧，不触发降级）。
- 文档同步：本文件、`docs/发布检查清单.md`（§J）、`docs/验收指引.md`、`docs/交付说明.md`、`PROJECT_PROFILE.md`。

### 32.5 已知限制

- 本次为缺陷修复，未重跑在线全量安装；`--check-self` 只走 GitHub Releases API。未建 tag / 未推 GitHub Release（沿用 5.0.7 起约定），`master` 含 5.5.1 代码与文档提交。
- 路径解析只识别上述常见布局（含深度≤3 的父子与嵌套 `.minecraft`），不会去猜任意深度或注册表/启动器配置里的游戏目录；仍要求实例内有 `options.txt`、`mods`、`saves` 之一。找不到时现在会解释支持的路径并停留在来源选择步骤。
- 5.5.1 没有新的独立审查结论；由作者复现、修复并用新增的 TUI 回归、扩展后的 migration harness 与真实只读目录 CLI 复验。

## 33. 5.5.2：迁移来源列出全部版本目录，必须明确选择（2026-12-15）

### 33.1 问题与根因

- 用户实测反馈（截图）：在「从旧实例迁移」里手动输入旧客户端根目录后，没有逐项列出该客户端下的版本目录让用户选择，就直接进入「可迁移内容」并继续，质疑会迁错实例、测试是否真的做过。
- 根因：5.5.1 的 `ChooseSourceFromPath` 在 `ResolveSources` 的结果经排除目标、按客户端根分组后只剩 1 个「有玩家数据」候选时直接返回该实例。真实目录 `E:\其他文件\红石镇客户端\红石镇客户端26.3\.minecraft\versions` 有 3 个版本目录：`26.3`、`fabric-loader-0.20.1-26.3`、`红石镇客户端`；前两个只有版本 json，只有「红石镇客户端」有 `options.txt`/`mods`/`saves`。5.5.1 认为候选唯一便跳过选择。最终虽选中了正确实例，但用户看不到全部版本、不能确认或改选，违背了「明确选择」的要求。
- 测试缺口：5.5.1 的 `migration-menu-smoke.ps1` 夹具在客户端根下只有一个有玩家数据的实例，而且脚本期望它被自动选中后直接预览/迁移；没有断言 versions 下的全部目录都被列出，也没有覆盖选中「无玩家数据」项后必须留在选择步骤。因此 5.5.1 的 33 个 harness `[OK]`、8/8 向导回归、32/32 smoke 均未拦住该问题。本次不是需求变更，而是 5.5.1 修复只解决了「找得到实例」，没有解决「让用户选对实例」。

### 33.2 实现（提交 `f80112e`）

- **来源解析（`Migration.cs`）**：
  - `ResolveSources(string path, string gameDir = null, bool includeEmptyVersions = false)` 与内部 `CollectSources` 增加可选参数，默认 `false` 保持既有发现语义（只返回有玩家数据的实例）。
  - 向导与 CLI 的 `--from-path` 传 `includeEmptyVersions: true`：当 `versions` 目录存在时枚举其下全部普通版本目录（包括只有版本文件的目录），仍跳过联接/符号链接，也不列普通文件。
  - `MigrationSource` 新增 `HasPlayerData`（`LooksLikeInstance(Dir)`），用于标注有无玩家数据，不在解析层静默丢弃无数据目录。
- **向导选择（`Menu.cs`）**：
  - `MigrateAction` 调用来源选择时改用完整列表（含空版本目录）；`ChooseSourceFromPath` 不再因为「唯一有玩家数据」而自动采用：只有用户输入的路径**直接就是某个实例目录**（解析结果唯一且路径一致、有玩家数据）时才直接进入该实例；输入客户端根、`.minecraft`、`versions` 或含多个实例的上级目录时，都先按客户端根分组 → 列出该客户端下的全部版本目录 `名称 — 完整路径`，追加「返回上一步」。即使只有一个有数据的版本，也会显示选择项，不静默跳过。
  - 无数据的目录带「（无玩家数据，仅版本文件）」说明；若用户仍然选中，提示「「<name>」没有可迁移的玩家数据（只有版本文件）。请选择有玩家数据的实例。」并停留在来源步骤继续选择，不进入预览、不写任何文件，不退回主菜单。
  - 「可迁移内容」预览卡现在交互与脚本模式都会打印：来源实例（含「外部目录」标记）、来源路径、目标实例、目标路径，再列各分类文件数/体积/同名数；确认卡再复述目标路径。来源与目标路径可能按 76 列折行，但内容完整。
- **CLI（`Program.cs`）**：`--from-path` 同样枚举全部版本目录。给出客户端根且下面有多个目录时退出码 4，逐行列出全部版本目录（仅版本文件的标注「无玩家数据，仅版本文件」），要求用 `--from-path` 直接指定实例目录；若唯一目录无玩家数据则 exit 2 并说明；来源实例与目标实例是同一目录时 exit 2 拒绝。
- **回归测试**：
  - `scripts/v1/migration-harness/Program.cs` 新增 N3 四项断言：默认发现仍只包含有玩家数据的实例；`includeEmptyVersions` 列出 versions 下全部版本目录且不列普通文件；只有有数据的目录 `HasPlayerData=true`；列出的目录全部是外部来源。原有 N1/N2/W1/W4/F1–F3 等不变，共 **37 个 `[OK]`**。
  - `scripts/v1/migration-menu-smoke.ps1`：夹具改为旧客户端根下 3 个版本目录（两个只有版本 json，一个有 options+saves）；脚本先选「26.3（无玩家数据，仅版本文件）」确认被提示并留在步骤，再选「红石镇客户端（完整路径）」并验证预览区（「可迁移内容」至「迁移确认」之间去换行）同时包含实际来源路径与目标路径；另加 CLI 对多版本客户端根 exit 4、列出 3 个目录且不改动目标的断言。**17 项全 PASS**（5.5.1 为 8 项）。
  - `RstcUpdater.csproj` 的 Version/AssemblyVersion/FileVersion 升至 **5.5.2**。

### 33.3 验证（Release 构建，提交 `f80112efd48b3ea7d843b44c6072ace273f3bd1e`）

- `dotnet build src\RstcUpdater\RstcUpdater.csproj -c Release`：**0 警告 0 错误**；exe `ProductVersion=5.5.2+f80112efd48b3ea7d843b44c6072ace273f3bd1e`，`FileVersion=5.5.2.0`，sha256 `02E3CCD01C7FFDDB1AB6324158BCE22DBFF0022D6128F785C36A391AA31D3327`。
- 回归（证据目录 `evidence/v1/<suite>/f80112efd48b3ea7d843b44c6072ace273f3bd1e/`）：
  - `smoke.ps1 -GameDir C:\Temp\rstc-release55\game`：**32/32 PASS**（`V1_SMOKE=PASS`）。
  - `menu-smoke.ps1 -GameDir C:\Temp\rstc-release55\game`：**12/12 PASS**（`V1_MENU_SMOKE=PASS`）。
  - `language-smoke.ps1 -GameDir C:\Temp\rstc-release55\game`：**12/12 PASS**（`V1_LANGUAGE_SMOKE=PASS`）。
  - `migration-menu-smoke.ps1`：**17/17 PASS**，`V1_MIGRATION_MENU_SMOKE=PASS`。
  - `migration-harness`：**37 个 `[OK]`**（新增 N3 四项），`MIGRATION_HARNESS=PASS`。
  - `state-harness`：**16 项 PASS**，`STATE_HARNESS=PASS`。
  - `pack-harness.ps1`：**55 项 PASS**，`PACK_HARNESS=PASS checks=55`。
  - 旧 stage-0 pack spike 本轮未重跑：其 47/47 为 5.5.1 基线；本轮 `pack-harness` 55 项覆盖同一事务路径且全 PASS；本次只改迁移来源枚举与向导/CLI 选择，未改 pack 写入路径。
- **真实用户目录复验（只读来源，未写入玩家目录）**：
  - `RstcUpdater.exe --migrate-v1 C:\Temp\rstc-probe552\game --from-path "E:\其他文件\红石镇客户端\红石镇客户端26.3" --to T` → **exit 4**，输出「该路径下有 3 个版本目录，请直接指定实例目录（--from-path）：」并逐行列出 `26.3`、`fabric-loader-0.20.1-26.3`（均标「无玩家数据，仅版本文件」）与 `红石镇客户端`；不再静默替用户选择，也没有写入目标。
  - 同一真实来源改为明确的实例路径 `...\.minecraft\versions\红石镇客户端`：`--categories settings --mode skip` → **exit 0**，`游戏设置与键位: 2 个文件`、`总计: 2 个文件 / 0.1 MiB（源未改动）`、`MIGRATE=PASS`。证明列出多个目录后，明确指定有数据的实例仍可正常迁移。
  - 证据：`evidence/v1/migration-sources/f80112efd48b3ea7d843b44c6072ace273f3bd1e/`（`facts.txt`、`real-client-root.txt`、`real-client-instance.txt`）。

### 33.4 产物、部署与收尾

- `scripts/release/build-updater-zip.ps1 -OutDir evidence\release\5.5.2` → `evidence/release/5.5.2/RSTC-Updater-5.5.2.zip`：**1,973,356 B**，sha256 `87736AA6F6D5D839549DA405647B39A05747FA2D33B6D244A3FBDD848F0F5E20`。
- `validate-pack.ps1 -ZipPath ... -Kind updater`：`PACK_VALIDATE=PASS`（checks=3 failures=0；含 exe、16 DLL、无 `PCL/`；`evidence/release/5.5.2/validate.txt`）。
- 部署到稳定目录 `E:\其他文件\RSTC-Updater-5.0.1\`：原 19 个非 bat 文件备份至 `_bak-5.5.2`；从包覆盖 19 个非 bat 文件（跳过包内 `启动.bat`，保留用户的 `启动.bat` 与 `启动-直连加速.bat`），逐文件 sha256 比较 **0 不一致**，两个 bat 哈希未变；部署后顶层 21 个文件，exe `ProductVersion=5.5.2+f80112efd48b3ea7d843b44c6072ace273f3bd1e`，exe sha256 与构建一致。证据 `evidence/acceptance/20261215_deploy-5.5.2/deploy.txt`。
- 部署后 `RstcUpdater.exe --check-self` exit 0：当前 5.5.2 / 远端 v5.0.6 → 已是最新版本（远端较旧，不触发降级）；证据同目录 `check-self.txt`。
- 文档同步：本文件、`docs/发布检查清单.md`（§K）、`docs/验收指引.md`、`docs/交付说明.md`、`PROJECT_PROFILE.md`；`master` 含代码与文档提交并已推送。

### 33.5 已知限制

- CLI `--from-path <客户端根或 versions>` 不再代选：多版本目录时 **exit 4** 列出候选并要求传具体实例目录（保持既有安全约定）。交互向导则列出全部版本目录让用户选择；用户直接输入的路径本身已是具体实例目录时不重复提问，但预览/确认仍复述实际路径。
- 无玩家数据的版本目录只作为可见选项与只读提示，不会被自动迁移；是否含玩家数据以 `options.txt`/`mods`/`saves` 任一存在判定（与 5.3.0 起一致），不会读取存档内容或启动器配置来猜测。
- 本次为缺陷修复，无新的独立审查结论，亦未建 tag / 未推 GitHub Release（5.0.7 起惯例）；由作者复现、补测试并完成上述回归与真实只读目录复验。既有 v1 独立审查结论见 §13–§28，对 5.5.0 修复稿的复审未留下结论的情况见 §31.5。

## 34. 5.5.3：迁移自定义类别选择与完成回显（2026-12-16）

### 34.1 问题与根因

- 用户实测反馈（转述）：迁移向导的「自定义选择类别」按 Enter 没有反应，Esc 又直接退出到菜单，回不到「迁移内容」重选；而且迁移完成后不知道是哪个实例迁到了哪里，质疑自定义与全部迁移是否真有区别。
- 根因：`MigrateAction` 的「自定义」分支仍在用 Spectre 的 `MultiSelectionPrompt`：没有勾选时 `Required()` 让 Enter 不产生结果，Esc 返回 null 后该分支直接 `return`，于是回到菜单而不是重选步骤；且该分支没有 `MultiSelectPrompt` 的空选提示与中文控件。完成卡片只显示目标实例与统计，没有列出实际来源实例/路径、目标路径。
- 测试缺口：此前的 `migration-menu-smoke.ps1` 用 `--menu-script` 驱动脚本模式，脚本模式不经过新的交互式多选控件；`migration-harness` 只测解析/事务层。因此 5.5.2 的全绿没有覆盖「真实 TUI 里自定义勾选→空选提示→Esc 返回→勾选再确认→完成回显」。本次补了 `migration-interactive-smoke.ps1`。

### 34.2 实现（提交 `ed12dfb`）

- **`Menu.cs` 交互式多选**：`MultiSelectPrompt(title, choices, requireSelection = false)` 增加空选保护。`requireSelection=true` 时空选按 Enter 不再返回空结果：显示「还没有勾选任何类别：↑↓ 移动，空格勾选，再按 Enter 确认；Esc 返回」，继续留在选择步骤；按空格清提示。Esc 仍返回 null。脚本模式空选仍以 `FlowFailureException(2, …)` 失败，行为不变。
- **返回路径**：迁移向导的「自定义」分支改为循环：`SelectPrompt` 返回「自定义」→ `MultiSelectPrompt(..., requireSelection: true)` 返回 null（Esc）时 `continue`，回到「迁移内容（全部/自定义/返回菜单）」；再次选「自定义」可重新勾选。不会因为 Esc 掉出向导。
- **完成回显**：`Ui.Card("迁移完成", …)` 增加 `来源`（实例名）、`来源路径`（`MigrationSource.Dir` 完整路径）、`目标实例`、`目标路径`（完整路径）四行，与文件数/大小/耗时/跳过/校验/备份统计一起显示；用户可直接核对迁移了哪个实例、到了哪里。
- **版本**：`RstcUpdater.csproj` Version / AssemblyVersion / FileVersion 升至 **5.5.3**。

### 34.3 验证（Release 构建，提交 `ed12dfb22feaa926e8135e053efe321234bab37e`）

- `dotnet build src\RstcUpdater\RstcUpdater.csproj -c Release`：**0 警告 0 错误**；exe `ProductVersion=5.5.3+ed12dfb22feaa926e8135e053efe321234bab37e`，`FileVersion=5.5.3.0`，sha256 `2BF9455419AFA5536D2983A637E8EBC68D24548372CFE4A520A6D83AE697B01C`。
- 回归（证据目录 `evidence/v1/<suite>/ed12dfb22feaa926e8135e053efe321234bab37e/`）：
  - **新增 `migration-interactive-smoke.ps1`：14/14 PASS**（`MIGRATION_INTERACTIVE_SMOKE=PASS`）。用真实控制台窗口与 ConCapture 驱动 TUI：进入迁移→选原版 26.3 夹具目录→目标实例→自定义→**不勾选直接 Enter** 断言出现「还没有勾选任何类别」且仍在选择→Esc 回「迁移内容」→重选自定义→勾选 2 个类别（存档、截图）→Enter→确认卡只列这 2 类→完成卡断言含完整 `来源路径 …旧实例`、`目标路径 …目标实例`、`文件数 2 个`→空格返回主菜单；并断言未选类别（设置/模组/地图/DH）没有被写入、来源实例只读未改动。
  - `migration-menu-smoke.ps1`：**17/17 PASS**，`V1_MIGRATION_MENU_SMOKE=PASS`（脚本模式多版本目录/无数据项/路径回显回归保持）。
  - `smoke.ps1 -GameDir C:\Temp\rstc-release55\game`：**32/32 PASS**（`V1_SMOKE=PASS`）。
  - `menu-smoke.ps1 -GameDir C:\Temp\rstc-release55\game`：**12/12 PASS**（`V1_MENU_SMOKE=PASS`）。
  - `language-smoke.ps1 -GameDir C:\Temp\rstc-release55\game`：**12/12 PASS**（`V1_LANGUAGE_SMOKE=PASS`）。
  - `migration-harness`：**37 个 `[OK]`**，`MIGRATION_HARNESS=PASS`（附加编译输出见该目录 `build.txt`）。
  - `state-harness`：**16 项 PASS**，`STATE_HARNESS=PASS`。
  - `pack-harness.ps1`：**55 项 PASS**，`PACK_HARNESS=PASS checks=55`。
  - 旧 stage-0 pack spike 本轮未重跑（5.5.1 基线 47/47；`pack-harness` 55 项覆盖包事务路径，本轮未改 pack 写入）。
- 本轮改动限定在迁移向导的多选/完成卡与新增测试，未改解析层、事务层和 `--menu-script` 既有脚本模式。

### 34.4 产物、部署与收尾

- `scripts/release/build-updater-zip.ps1 -OutDir evidence\release\5.5.3` → `evidence/release/5.5.3/RSTC-Updater-5.5.3.zip`：**1,973,531 B**，sha256 `3A6CC19189C479D578A5857F29685D5713130B6050FEE4F2FE3A6B64DF357B16`。
- `validate-pack.ps1 -ZipPath ... -Kind updater`：`PACK_VALIDATE=PASS`（checks=3 failures=0；含 exe、16 DLL、无 `PCL/`；`evidence/release/5.5.3/validate.txt`）。
- 部署到稳定目录 `E:\其他文件\RSTC-Updater-5.0.1\`：原 19 个非 bat 文件备份至 `_bak-5.5.3`；从包覆盖 19 个非 bat 文件（跳过包内 `启动.bat`，保留用户 `启动.bat` 与 `启动-直连加速.bat`），逐文件 sha256 比较 **0 不一致**，两个 bat 哈希未变；部署后顶层 21 个文件，exe `ProductVersion=5.5.3+ed12dfb22feaa926e8135e053efe321234bab37e`，exe sha256 与构建一致。证据 `evidence/acceptance/20261216_deploy-5.5.3/deploy.txt`。
- 部署后 `RstcUpdater.exe --check-self` exit 0：当前 5.5.3 / 远端 v5.0.6 → 已是最新版本（远端较旧，不触发降级）；证据同目录 `check-self.txt`。
- 文档同步：本文件、`docs/发布检查清单.md`（§L）、`docs/验收指引.md`、`docs/交付说明.md`、`PROJECT_PROFILE.md`；`master` 含代码与文档提交并已推送。

### 34.5 已知限制

- 自定义类别按整类勾选（存档、设置与键位、模组、资源包、光影、截图、地图、DH），不支持在一类里只选部分文件；全部迁移仍整类迁移且不带筛选。
- 交互式多选仅在真实 TTY 的 TUI 路径生效；`--menu-script` 仍走脚本模式的既有输入顺序（测试兼容）。窗口窄于提示文案时由控制台自动折行。
- 本次为缺陷修复，无新的独立审查结论，亦未建 tag / 未推 GitHub Release（5.0.7 起惯例；GitHub 最新 Release 仍为 v5.0.6）。

## 35. 5.5.4：已保存的快捷栏迁移与迁移扫描等待反馈（2026-12-16）

### 35.1 问题与根因

- 用户实测反馈（转述）：从旧实例迁移时已选「全部迁移」，但原来保存的快捷栏没有带过去；「自定义选择类别」里也找不到快捷栏。另外在选完迁移内容后进入「迁移中」长时间没有变化，看起来像程序卡住。
- 根因 1：`Migration.Categories` 的类别白名单没有 `hotbar`；Minecraft 1.21+ 把已保存的快捷栏放在实例根目录的 `hotbar.nbt`，所以「全部迁移」和「自定义」都不会复制它。
- 根因 2：类别选择前，`MigrateAction` 同步调用 `Migration.Analyze` 遍历整个来源实例；文件多时数秒到数十秒界面没有任何输出，容易被当成卡死。选中类别后还有一次重复的 `Analyze`。
- 测试缺口：此前所有 migration 夹具都没有 `hotbar.nbt`；真实控制台交互回归用的夹具也只有少量文件，未覆盖扫描等待反馈。

### 35.2 实现（提交 `299e2a2`）

- **`Migration.cs`**：`Categories` 在 `settings` 后增加 `hotbar`（显示名「已保存的快捷栏」，路径 `hotbar.nbt`）；`Analyze` / `BuildOperations` / `WalkFiles` 增加可选的文件计数回调，每发现一个文件递增一次。
- **`ProgressLine.cs`**：新增 `DrawLoading(label, frame, elapsed, filesFound)`：单行原地刷新的转轮（`| / - \`，120 ms 一帧），显示「正在读取来源文件夹 · Ns」或「已发现 N 个文件 · Ns」；不换行、不清屏，调用方结束后 `Clear`；脚本模式及输出重定向时不绘制。
- **`Menu.cs`**：首次 `Analyze` 由 `WithLoading(...)` 包裹（后台 `Task.Run` 扫描并计数、主线程每 120 ms 刷新，异常照常抛出、扫描失败仍走原来的错误提示）；选中「全部迁移」或自定义类别后复用首次的 `stats`，仅按类别 Key 过滤，不再重复扫描。
- **`Program.cs`**：`--categories` 白名单与 `--help` 加入 `hotbar`。
- **版本**：`RstcUpdater.csproj` 的 Version / AssemblyVersion / FileVersion 升至 **5.5.4**。

### 35.3 验证（Release 构建，提交 `299e2a218c3a454018442359dcf582ff0f82553b`）

- `dotnet build src\RstcUpdater\RstcUpdater.csproj -c Release`：**0 警告 0 错误**；exe `ProductVersion=5.5.4+299e2a218c3a454018442359dcf582ff0f82553b`，`FileVersion=5.5.4.0`，sha256 `43365D4F74DE51BCC6502D3CA8DCE922BCB6EE3D8240F313710E358043CAA326`，287,232 B。
- 回归（证据目录 `evidence/v1/<suite>/299e2a218c3a454018442359dcf582ff0f82553b/`）：
  - **新增 `migration-hotbar-smoke.ps1`：13/13 PASS**（`MIGRATION_HOTBAR_SMOKE=PASS`）。真实控制台 TUI：进迁移 → 选旧实例 → 自定义 → 空格勾选「已保存的快捷栏」→ Enter → 确认 → 完成卡显示 `文件数 1 个`，目标 `hotbar.nbt` 内容与来源一致；未勾选的类别和存档没有写入，来源实例未改动。
  - `migration-menu-smoke.ps1`：**19/19 PASS**（夹具加入 `hotbar.nbt` 与「已保存的快捷栏」选择断言）；`migration-interactive-smoke.ps1`：**15/15 PASS**。
  - `smoke.ps1 -GameDir C:\Temp\rstc-release554\game`：**32/32 PASS**；`menu-smoke.ps1`：**12/12 PASS**；`language-smoke.ps1`：**12/12 PASS**。
  - `migration-harness`：**45 个 `[OK]`**，`MIGRATION_HARNESS=PASS`（新增 H1 六项：白名单、统计/同名、单独迁移、目标内容、原快捷栏备份、迁移后重扫；H2 两项：进度回调累计且单调、无回调仍可扫描）。
  - `state-harness`：**16 项 PASS**；`pack-harness.ps1`：**55 项 PASS**。旧 stage-0 pack spike 本轮未重跑（5.5.1 基线 47/47）。
- 本轮只改迁移类别、扫描等待提示及对应测试/帮助，未改事务层与 `--menu-script` 既有脚本输入顺序。

### 35.4 产物、部署与收尾

- `scripts/release/build-updater-zip.ps1 -OutDir evidence\release\5.5.4 -NoBuild` → `evidence/release/5.5.4/RSTC-Updater-5.5.4.zip`：**1,974,859 B**，sha256 `ED263FD1F951D91B2D535B06379E8E24646357F5E614F23715FF5F5CB7287C60`。
- `validate-pack.ps1 -ZipPath ... -Kind updater`：`PACK_VALIDATE=PASS`（checks=3 failures=0；含 exe、16 DLL、无 `PCL/`；`evidence/release/5.5.4/validate.txt`）。
- 部署到稳定目录 `E:\其他文件\RSTC-Updater-5.0.1\`：原 19 个非 bat 文件备份至 `_bak-5.5.4`；从包覆盖 19 个非 bat 文件（跳过包内 `启动.bat`，保留用户 `启动.bat` 与 `启动-直连加速.bat`），逐文件 sha256 比较 **0 不一致**，两个用户 bat 哈希未变；部署后顶层 21 个文件，exe `ProductVersion=5.5.4+299e2a218c3a454018442359dcf582ff0f82553b`，sha256 与构建一致。证据 `evidence/acceptance/20261216_deploy-5.5.4/deploy.txt`。
- 部署后 `RstcUpdater.exe --check-self` exit 0：当前 5.5.4 / 远端 v5.0.6 → 已是最新版本（远端较旧，不触发降级）；证据同目录 `check-self.txt`。
- 文档同步：本文件、`docs/发布检查清单.md`（§M）、`docs/验收指引.md`、`docs/交付说明.md`、`PROJECT_PROFILE.md`、`README.md`；master 含代码与文档提交并推送。**发布前未建 tag / 未发 GitHub Release**（发布后已补，见 §36）。

### 35.5 已知限制

- 「已保存的快捷栏」按整份 `hotbar.nbt` 迁移；只覆盖实例根目录的 1.21+ 格式，旧版客户端或模组自定义位置的快捷栏不在白名单。目标已有同名文件时仍按用户选择的备份/跳过/停止策略处理（默认先备份）。
- 扫描转轮只在真实 TTY 的交互路径显示；`--menu-script` 与重定向不绘制。ConCapture 的短帧抓不到 120 ms 的转轮动画，本轮用 `migration-hotbar-smoke.ps1` 经真实控制台验证选择与最终迁移结果，没有把转轮动画作为自动断言。
- 本次为缺陷修复，无新的独立审查结论；发布前未建 tag / 未推 GitHub Release（5.0.7 起惯例；当时 GitHub 最新 Release 仍为 v5.0.6）。发布状态已由 §36 更新。

---

## 36. 5.5.4 正式发布（2026-12-16）

### 36.1 授权与发布

- 用户先确认「可以发」，随后要求先看发布说明草稿；审阅后回复「没啥大问题 发吧」。发布正文与确认稿一致。
- tag：`v5.5.4`（lightweight，指向 `d607f01a1facf014298d718ae33d632d86c8679f`，已推送 origin）。
- GitHub Release：<https://github.com/Mashiro-Neri/RSTC-Updater/releases/tag/v5.5.4>，标题 `RSTC Updater 5.5.4`，非草稿、非 Pre-release；`releases/latest` 返回 `v5.5.4`。
- 附件：`RSTC-Updater-5.5.4.zip`（1,974,859 B，digest `sha256:ed263fd…287c60`）与 `RSTC-Updater-5.5.4.zip.sha256.txt`（64 B）。发布正文与批准稿逐字一致，正文原件在 `evidence/release/5.5.4/release-notes.md`（evidence 目录不入库）。
- 发布说明覆盖 5.0.6 之后的全部更新，分「安装 / 迁移旧实例 / 更新与回滚 / 界面 / 验证」，附件清单与 SHA-256 写在正文底部。5.0.7–5.5.3 未单独建 tag/Release，内容全部并入 5.5.4。

### 36.2 发布后核验

- `gh release view v5.5.4`：`isDraft=false`、`isPrerelease=false`、`publishedAt=2026-12-16T14:44:05Z`（22:44:05 +08:00）、`tagName=v5.5.4`；tag 对象为 commit `d607f01a…`；发布正文与本地批准稿比较一致。
- 从 Release 下载 `RSTC-Updater-5.5.4.zip` 至 `%TEMP%\rstc-release-check-554`，重算 SHA-256 = `ED263FD1F951D91B2D535B06379E8E24646357F5E614F23715FF5F5CB7287C60`，大小 1,974,859 B，与本地产物及 GitHub digest 一致。
- 发布后稳定目录 `E:\其他文件\RSTC-Updater-5.0.1\RstcUpdater.exe --check-self`：exit 0；当前版本 5.5.4、远端版本 v5.5.4、更新资产 `RSTC-Updater-5.5.4.zip`、结论「已是最新版本（当前 5.5.4）」；证据 `evidence/acceptance/20261216_release-5.5.4/check-self.txt` 与 `release.txt`。`--check-self` 现已使用 GitHub 最新 Release，不再是发布前的 v5.0.6。
- 文档同步：本文件、`docs/发布检查清单.md`（§M 发布项关闭）、`docs/验收指引.md`、`docs/交付说明.md`、`PROJECT_PROFILE.md`；§35 的「未建 tag / 未发 Release」为发布前时点状态，已由本节取代。

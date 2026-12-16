#Requires -Version 7.0
<#
5.5.3 回归：用真实控制台按键驱动“自定义选择类别”的中文多选控件。
旧行为用 Spectre MultiSelectionPrompt，一项都没勾时按 Enter 被静默吞掉，界面还是英文。
本测试需要能打开真实控制台窗口的桌面会话：ConCapture 会新开一个 RstcUpdater 控制台、
向其写入方向键/空格/Enter/Esc，再把屏幕缓冲区保存成 frame-*.txt。不会读取玩家目录。

用法（项目根，先构建 Release）:
  pwsh -NoProfile -ExecutionPolicy Bypass -File scripts\v1\migration-interactive-smoke.ps1
#>
param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
Set-Location $RepoRoot

$commit = (git rev-parse HEAD).Trim()
$dir = Join-Path $RepoRoot "evidence\v1\migration-interactive-smoke\$commit"
New-Item -ItemType Directory -Force $dir | Out-Null
$exe = Join-Path $RepoRoot 'src\RstcUpdater\bin\Release\net48\RstcUpdater.exe'
$capture = Join-Path $dir 'frames'

$checks = 0
$failures = New-Object System.Collections.Generic.List[string]
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    $script:checks++
    if ($ok) { Write-Host "[OK]   $name $detail" -ForegroundColor Green }
    else { Write-Host "[FAIL] $name $detail" -ForegroundColor Red; $failures.Add("$name $detail") }
}

if (Test-Path -LiteralPath $capture) { Remove-Item -LiteralPath $capture -Recurse -Force }

# 把已入库的 ConCapture.cs 编到证据目录，不向仓库产物目录写额外文件。
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$capExe = Join-Path $dir 'ConCapture.exe'
& $csc /nologo /target:exe /out:$capExe (Join-Path $PSScriptRoot 'ConCapture.cs') | Out-Host
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $capExe)) { throw 'ConCapture.cs 编译失败' }

# 纯合成夹具：来源有 6 类内容（含 5.5.4 新增的已保存的快捷栏），目标是尚未迁移的实例。
$root = Join-Path $env:TEMP 'rstc-migration-interactive-smoke'
if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
$game = Join-Path $root 'game'
$target = Join-Path $game 'versions\目标实例'
$source = Join-Path $game 'versions\旧实例'
New-Item -ItemType Directory -Force $target, $source | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
function Write-TextFile([string]$path, [string]$text) {
    $parent = Split-Path -Parent $path
    if (-not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Force $parent | Out-Null }
    [System.IO.File]::WriteAllText($path, $text, $utf8)
}

Write-TextFile (Join-Path $target 'modrinth.index.json') '{"files":[]}'
Write-TextFile (Join-Path $target 'options.txt') "version:1`n"
Write-TextFile (Join-Path $source 'options.txt') "version:1`nlang:zh_cn`nkey.jump:32`n"
Write-TextFile (Join-Path $source 'servers.dat') 'servers'
Write-TextFile (Join-Path $source 'mods\dummy.jar') 'jar'
Write-TextFile (Join-Path $source 'saves\WorldA\level.dat') 'demo-world-data'
Write-TextFile (Join-Path $source 'screenshots\shot1.png') 'fake-png-data'
Write-TextFile (Join-Path $source 'xaero\waypoints\w.txt') 'waypoint'
Write-TextFile (Join-Path $source 'Distant_Horizons_server_data\nu_v1\data.bin') 'dh'
Write-TextFile (Join-Path $source 'hotbar.nbt') 'saved-hotbar'

$targetOptionsHash = (Get-FileHash -LiteralPath (Join-Path $target 'options.txt') -Algorithm SHA256).Hash
$sourceOptionsHash = (Get-FileHash -LiteralPath (Join-Path $source 'options.txt') -Algorithm SHA256).Hash

$cfgDir = Join-Path $dir 'config'
New-Item -ItemType Directory -Force $cfgDir | Out-Null
$config = @{ lastGameDir = $game; lastInstance = '目标实例'; backupRetention = 3; proxyUrl = '' } | ConvertTo-Json -Compress
[System.IO.File]::WriteAllText((Join-Path $cfgDir 'config.json'), $config, $utf8)
$previousConfigDir = $env:RSTC_CONFIG_DIR
$env:RSTC_CONFIG_DIR = $cfgDir
try {
    # 主菜单第 3 项是「从旧实例迁移」。配置已记住目标实例；来源列表第一项是「旧实例」。
    # ENTER(空选) 应显示中文提示但不离开；ESC 回到“迁移内容”；再次进入后勾选两项并迁移。
    # 迁移完成后回到主菜单会刷新状态（可能查网络）；多等几个 WAIT 再抓最终画面。
    $keys = 'DOWN,DOWN,ENTER,ENTER,DOWN,ENTER,ENTER,ESC,DOWN,ENTER,SPACE,DOWN,SPACE,ENTER,ENTER,SPACE,WAIT,WAIT,WAIT,WAIT,WAIT'
    & $capExe $exe $capture $keys | Out-Host
    $capCode = $LASTEXITCODE
} finally {
    if ($null -eq $previousConfigDir) { Remove-Item Env:RSTC_CONFIG_DIR -ErrorAction SilentlyContinue }
    else { $env:RSTC_CONFIG_DIR = $previousConfigDir }
}

$framePaths = @(Get-ChildItem -LiteralPath $capture -Filter 'frame-*.txt' -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -notlike '*.bg.txt' } |
    Sort-Object { [int]($_.BaseName -replace '^frame-', '') })
$frames = @($framePaths | ForEach-Object { Get-Content -Raw -LiteralPath $_.FullName })
function Frame([int]$n) { if ($n -lt $frames.Count) { $frames[$n] } else { '' } }

Check 'ConCapture 成功（退出码 0）' ($capCode -eq 0) "exit=$capCode frames=$($frames.Count)"
Check '捕获到至少 22 帧' ($frames.Count -ge 22) "frames=$($frames.Count)"
Check '不再出现旧 Spectre 多选英文提示' (@($frames | Where-Object { $_ -match 'Press <space> to select' }).Count -eq 0)
Check '中文多选标题与操作提示已渲染' ((Frame 6) -match '选择要迁移的类别（类别内全选）' -and (Frame 6) -match '空格 勾选' -and (Frame 6) -match '已选 0 项')
Check '多选列表含“已保存的快捷栏”' ((Frame 6) -match '\[ \] 已保存的快捷栏')
Check '空选按 Enter 不退出：仍在列表并显示中文提示' ((Frame 7) -match '还没有勾选任何类别：↑↓ 移动，空格勾选' -and (Frame 7) -match '\[ \] 存档' -and (Frame 7) -match '选择要迁移的类别')
Check '提示后按 Esc 回到“迁移内容”而不崩溃' ((Frame 8) -match '▶ 全部迁移（推荐' -or (Frame 8) -match '▶ 自定义选择类别' -or (Frame 8) -match '迁移内容：')
Check '重新进入后按空格只勾选当前项' ((Frame 11) -match '\[x\] 存档' -and (Frame 11) -match '已选 1 项' -and (Frame 11) -match '\[ \] 截图')
Check '方向键移动后再按空格勾选第二项' ((Frame 13) -match '\[x\] 存档' -and (Frame 13) -match '\[x\] 截图' -and (Frame 13) -match '已选 2 项')
Check 'Enter 后进入确认卡，只列所选类别' ((Frame 14) -match '迁移确认' -and (Frame 14) -match '类别\s+存档、截图')
$doneFrame = [string](Frame 15)
$doneAt = $doneFrame.LastIndexOf('迁移完成')
$doneTail = if ($doneAt -ge 0) { $doneFrame.Substring($doneAt) } else { '' }
Check '确认后迁移完成并复述实际来源/目标路径' ($doneTail -match '来源路径\s+\S*旧实例' -and $doneTail -match '目标路径\s+\S*目标实例' -and $doneTail -match '文件数\s+2 个')
$afterPause = @($frames | Select-Object -Skip 16 | Where-Object { $_ -match '▌ 操作' -and $_ -match '退出' })
Check '空格可返回主菜单（未卡在按任意键）' ($afterPause.Count -gt 0)

$targetSaves = Join-Path $target 'saves\WorldA\level.dat'
$targetShot = Join-Path $target 'screenshots\shot1.png'
Check '所选类别已复制到目标且内容一致' ((Test-Path -LiteralPath $targetSaves) -and (Test-Path -LiteralPath $targetShot) -and
    ((Get-FileHash -LiteralPath $targetSaves -Algorithm SHA256).Hash -eq (Get-FileHash -LiteralPath (Join-Path $source 'saves\WorldA\level.dat') -Algorithm SHA256).Hash) -and
    ((Get-FileHash -LiteralPath $targetShot -Algorithm SHA256).Hash -eq (Get-FileHash -LiteralPath (Join-Path $source 'screenshots\shot1.png') -Algorithm SHA256).Hash))
Check '未选类别没有写入（设置/模组/地图/DH/快捷栏）' (-not (Test-Path -LiteralPath (Join-Path $target 'mods')) -and
    -not (Test-Path -LiteralPath (Join-Path $target 'xaero')) -and
    -not (Test-Path -LiteralPath (Join-Path $target 'Distant_Horizons_server_data')) -and
    -not (Test-Path -LiteralPath (Join-Path $target 'hotbar.nbt')) -and
    ((Get-FileHash -LiteralPath (Join-Path $target 'options.txt') -Algorithm SHA256).Hash -eq $targetOptionsHash))
Check '来源实例只读未改动' ((Get-FileHash -LiteralPath (Join-Path $source 'options.txt') -Algorithm SHA256).Hash -eq $sourceOptionsHash)

$allText = ($frames -join "`n")
$allText | Out-File -FilePath (Join-Path $dir 'frames.txt') -Encoding utf8
$facts = @(
    "commit=$commit"
    "checks=$checks"
    "failures=$($failures.Count)"
    "keys=$keys"
    "product_version=" + (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion
    "time=" + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')
)
$facts | Out-File -FilePath (Join-Path $dir 'facts.txt') -Encoding utf8
Get-ChildItem -LiteralPath $dir -File | Where-Object { $_.Name -notlike 'SHA256SUMS*' } |
    ForEach-Object { "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash)  $($_.Name)" } |
    Out-File -FilePath (Join-Path $dir 'SHA256SUMS.evidence.txt') -Encoding ascii

Write-Host "checks=$checks failures=$($failures.Count)"
Write-Host "evidence: $dir"
if ($failures.Count -gt 0) {
    Write-Host ("FAILED: " + ($failures -join '; ')) -ForegroundColor Red
    exit 1
}
Write-Host 'MIGRATION_INTERACTIVE_SMOKE=PASS' -ForegroundColor Green
exit 0

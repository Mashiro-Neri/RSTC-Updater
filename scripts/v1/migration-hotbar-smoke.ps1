#Requires -Version 7.0
<#
5.5.4 回归：真实控制台里只勾选“已保存的快捷栏”，必须显示 1 个文件并真正复制 hotbar.nbt。
旧行为：已保存的快捷栏不在类别白名单，类别列表里没有它，勾选其他类别也一直提示 0 个文件。
本测试会新开一个 RstcUpdater 控制台，用 ConCapture 写方向键/空格/Enter；不读取玩家目录。

用法（项目根，先构建 Release）:
  pwsh -NoProfile -ExecutionPolicy Bypass -File scripts\v1\migration-hotbar-smoke.ps1
#>
param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
Set-Location $RepoRoot

$commit = (git rev-parse HEAD).Trim()
$dir = Join-Path $RepoRoot "evidence\v1\migration-hotbar-smoke\$commit"
New-Item -ItemType Directory -Force $dir | Out-Null
$exe = Join-Path $RepoRoot 'src\RstcUpdater\bin\Release\net48\RstcUpdater.exe'
$capture = Join-Path $dir 'frames'
if (Test-Path -LiteralPath $capture) { Remove-Item -LiteralPath $capture -Recurse -Force }

$checks = 0
$failures = New-Object System.Collections.Generic.List[string]
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    $script:checks++
    if ($ok) { Write-Host "[OK]   $name $detail" -ForegroundColor Green }
    else { Write-Host "[FAIL] $name $detail" -ForegroundColor Red; $failures.Add("$name $detail") }
}

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$capExe = Join-Path $dir 'ConCapture.exe'
& $csc /nologo /target:exe /out:$capExe (Join-Path $PSScriptRoot 'ConCapture.cs') | Out-Host
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $capExe)) { throw 'ConCapture.cs 编译失败' }

# 纯合成夹具：只有 hotbar.nbt 在类别里需要勾选；另有选项和存档验证“未勾选不写”。
$root = Join-Path $env:TEMP 'rstc-migration-hotbar-smoke'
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
Write-TextFile (Join-Path $source 'hotbar.nbt') 'saved-hotbar-content-for-rstc-migration'
Write-TextFile (Join-Path $source 'saves\WorldA\level.dat') 'demo-world-data'

$sourceHotbar = Join-Path $source 'hotbar.nbt'
$targetHotbar = Join-Path $target 'hotbar.nbt'
$sourceHotbarHash = (Get-FileHash -LiteralPath $sourceHotbar -Algorithm SHA256).Hash
$targetOptionsHash = (Get-FileHash -LiteralPath (Join-Path $target 'options.txt') -Algorithm SHA256).Hash

$cfgDir = Join-Path $dir 'config'
New-Item -ItemType Directory -Force $cfgDir | Out-Null
$config = @{ lastGameDir = $game; lastInstance = '目标实例'; backupRetention = 3; proxyUrl = '' } | ConvertTo-Json -Compress
[System.IO.File]::WriteAllText((Join-Path $cfgDir 'config.json'), $config, $utf8)
$previousConfigDir = $env:RSTC_CONFIG_DIR
$env:RSTC_CONFIG_DIR = $cfgDir
try {
    # 主菜单第 3 项：迁移。来源只有旧实例，默认 Enter 选它。
    # “迁移内容”默认是全部迁移：下移到“自定义选择类别”后 Enter。
    # 类别顺序：存档、截图、地图、DH、设置、已保存的快捷栏（新增，追加在最后）。
    # 连续 5 次 DOWN 移到已保存的快捷栏，SPACE 勾选，Enter 确认。
    $keys = 'DOWN,DOWN,ENTER,ENTER,DOWN,ENTER,DOWN,DOWN,DOWN,DOWN,DOWN,SPACE,ENTER,ENTER,SPACE,WAIT,WAIT,WAIT,WAIT,WAIT'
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
$allText = ($frames -join "`n")

Check 'ConCapture 成功（退出码 0）' ($capCode -eq 0) "exit=$capCode frames=$($frames.Count)"
Check '捕获到真实控制台帧' ($frames.Count -ge 12) "frames=$($frames.Count)"
Check '不再出现旧 Spectre 多选英文提示' (@($frames | Where-Object { $_ -match 'Press <space> to select' }).Count -eq 0)
Check '多选列表显示“已保存的快捷栏”' ($allText -match '已保存的快捷栏')
Check '只勾选了“已保存的快捷栏”（已选 1 项）' ($allText -match '\[x\] 已保存的快捷栏' -and
    $allText -match '已选 1 项' -and $allText -notmatch '\[x\] 存档')
Check '确认卡类别只有“已保存的快捷栏”' ($allText -match '迁移确认[\s\S]*?类别\s+已保存的快捷栏')
Check '确认卡显示 1 个文件（不再误报 0 个）' ($allText -match '迁移确认[\s\S]*?文件数\s+1 个')
Check '未误报“所选类别没有文件”' ($allText -notmatch '所选类别在来源实例中没有文件')
$doneAt = $allText.LastIndexOf('迁移完成')
$doneTail = if ($doneAt -ge 0) { $allText.Substring($doneAt) } else { '' }
Check '迁移完成卡复述来源与目标路径' ($doneTail -match '来源路径\s+\S*旧实例' -and $doneTail -match '目标路径\s+\S*目标实例')
Check '迁移完成卡显示文件数 1 个' ($doneTail -match '文件数\s+1 个')
Check '目标 hotbar.nbt 已写入且内容一致' ((Test-Path -LiteralPath $targetHotbar) -and
    ((Get-FileHash -LiteralPath $targetHotbar -Algorithm SHA256).Hash -eq $sourceHotbarHash))
Check '未勾选的选项和存档没有写入' (-not (Test-Path -LiteralPath (Join-Path $target 'saves')) -and
    ((Get-FileHash -LiteralPath (Join-Path $target 'options.txt') -Algorithm SHA256).Hash -eq $targetOptionsHash))
Check '来源实例只读未改动' ((Get-FileHash -LiteralPath $sourceHotbar -Algorithm SHA256).Hash -eq $sourceHotbarHash)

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
Write-Host 'MIGRATION_HOTBAR_SMOKE=PASS' -ForegroundColor Green
exit 0

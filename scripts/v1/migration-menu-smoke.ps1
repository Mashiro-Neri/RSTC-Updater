#Requires -Version 7.0
<#
5.5.1 回归：迁移向导里手动输入一个无效路径后必须留在“选择旧实例来源”步骤，
再输入一个合法的旧版客户端根目录（含 .minecraft）时应解析成功并完成迁移。
5.1.0 之前的错误行为：路径解析失败会直接返回主菜单，后续脚本输入被当成菜单选项。

用法（项目根）:
  pwsh -NoProfile -ExecutionPolicy Bypass -File scripts\v1\migration-menu-smoke.ps1
#>
param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
Set-Location $RepoRoot

$commit = (git rev-parse HEAD).Trim()
$dir = Join-Path $RepoRoot "evidence\v1\migration-menu-smoke\$commit"
New-Item -ItemType Directory -Force $dir | Out-Null
$exe = Join-Path $RepoRoot 'src\RstcUpdater\bin\Release\net48\RstcUpdater.exe'

$script:checks = 0
$failures = New-Object System.Collections.Generic.List[string]
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    $script:checks++
    if ($ok) { Write-Host "[OK]   $name $detail" -ForegroundColor Green }
    else { Write-Host "[FAIL] $name $detail" -ForegroundColor Red; $failures.Add("$name $detail") }
}

# 纯合成夹具：不读取、不写入玩家目录。
$root = Join-Path $env:TEMP 'rstc-migration-menu-smoke'
if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
$game = Join-Path $root 'game'
$target = Join-Path $game 'versions\RSTC-MENU'
New-Item -ItemType Directory -Force $target | Out-Null
[System.IO.File]::WriteAllText((Join-Path $target 'modrinth.index.json'), '{"files":[]}', [System.Text.UTF8Encoding]::new($false))
[System.IO.File]::WriteAllText((Join-Path $target 'RSTC_version.txt'), 'RSTC 5.5.1', [System.Text.UTF8Encoding]::new($false))

$oldClient = Join-Path $root '旧客户端26.3'
$oldInstance = Join-Path $oldClient '.minecraft\versions\26.3'
New-Item -ItemType Directory -Force (Join-Path $oldInstance 'saves\world') | Out-Null
[System.IO.File]::WriteAllText((Join-Path $oldInstance 'options.txt'), "lang:zh_cn`nkey.jump:32`n", [System.Text.UTF8Encoding]::new($false))
[System.IO.File]::WriteAllBytes((Join-Path $oldInstance 'saves\world\level.dat'), [byte[]](1..16))
$sourceHash = (Get-FileHash -LiteralPath (Join-Path $oldInstance 'options.txt') -Algorithm SHA256).Hash

$missing = Join-Path $root '不存在的目录'

$cfgDir = Join-Path $dir 'config'
New-Item -ItemType Directory -Force $cfgDir | Out-Null
@{ lastGameDir = $game; lastInstance = 'RSTC-MENU'; backupRetention = 3 } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $cfgDir 'config.json') -Encoding utf8
$env:RSTC_CONFIG_DIR = $cfgDir

$menuScript = Join-Path $dir 'menu-input.txt'
@(
    '从旧实例迁移',
    '手动输入路径…',
    $missing,
    '手动输入路径…',
    $oldClient,
    '游戏设置与键位',
    'y',
    '退出'
) | Set-Content -LiteralPath $menuScript -Encoding utf8

$out = & $exe --menu-script $menuScript 2>&1 | Out-String
$code = $LASTEXITCODE
$out | Out-File -FilePath (Join-Path $dir 'menu-session.txt') -Encoding utf8

$targetOptions = Join-Path $target 'options.txt'
Check '菜单进程 exit 0' ($code -eq 0) "exit=$code"
Check '无效路径提示可读' ($out -match '没有找到可迁移实例')
Check '无效路径后仍在来源步骤（未退回主菜单）' ($out -match '迁移完成')
Check '客户端根目录（含 .minecraft）解析成功并迁移' (Test-Path -LiteralPath $targetOptions)
Check '目标设置与来源一致' ((Test-Path -LiteralPath $targetOptions) -and
    ((Get-FileHash -LiteralPath $targetOptions -Algorithm SHA256).Hash -eq $sourceHash))
Check '只迁移所选类别（存档未复制）' (-not (Test-Path -LiteralPath (Join-Path $target 'saves')))
Check '来源文件未改动' ((Get-FileHash -LiteralPath (Join-Path $oldInstance 'options.txt') -Algorithm SHA256).Hash -eq $sourceHash)
Check '脚本输入未被耗尽' ($out -notmatch '菜单脚本输入用尽')

$facts = @()
$facts += "commit=$commit"
$facts += "checks=$($script:checks)"
$facts += "failures=$($failures.Count)"
$facts += "time=" + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')
$facts += 'product_version=' + (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion
$facts | Out-File -FilePath (Join-Path $dir 'facts.txt') -Encoding utf8
Get-ChildItem -LiteralPath $dir -File | Where-Object { $_.Name -notlike 'SHA256SUMS*' } |
    ForEach-Object { "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash)  $($_.Name)" } |
    Out-File -FilePath (Join-Path $dir 'SHA256SUMS.evidence.txt') -Encoding ascii

Write-Host "checks=$($script:checks) failures=$($failures.Count)"
Write-Host "evidence: $dir"
if ($failures.Count -gt 0) {
    Write-Host ("FAILED: " + ($failures -join '; ')) -ForegroundColor Red
    exit 1
}
Write-Host 'V1_MIGRATION_MENU_SMOKE=PASS' -ForegroundColor Green
exit 0

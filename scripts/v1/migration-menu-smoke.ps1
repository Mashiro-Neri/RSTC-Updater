#Requires -Version 7.0
<#
5.5.4 回归：Minecraft 已保存的快捷栏（实例根 hotbar.nbt）出现在“自定义选择类别”里，
勾选后实际复制到目标，且它跟其他类别分开选择。
5.5.1 回归：迁移向导里手动输入一个无效路径后必须留在“选择旧实例来源”步骤。
5.5.2 回归：选到客户端根目录（含 .minecraft）时，versions 下所有版本目录（含只有版本文件的）
都要列出来让用户明确选择；选中无玩家数据的版本必须提示并留在选择步骤，不能直接跳到内容预览。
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
$oldVersions = Join-Path $oldClient '.minecraft\versions'
$oldInstance = Join-Path $oldVersions '红石镇客户端'
New-Item -ItemType Directory -Force (Join-Path $oldInstance 'saves\world') | Out-Null
[System.IO.File]::WriteAllText((Join-Path $oldInstance 'options.txt'), "lang:zh_cn`nkey.jump:32`n", [System.Text.UTF8Encoding]::new($false))
[System.IO.File]::WriteAllBytes((Join-Path $oldInstance 'saves\world\level.dat'), [byte[]](1..16))
$sourceHotbar = Join-Path $oldInstance 'hotbar.nbt'
[System.IO.File]::WriteAllBytes($sourceHotbar, [byte[]](32..127))
$sourceHash = (Get-FileHash -LiteralPath (Join-Path $oldInstance 'options.txt') -Algorithm SHA256).Hash
$sourceHotbarHash = (Get-FileHash -LiteralPath $sourceHotbar -Algorithm SHA256).Hash
# 同一 versions 下还有两个只有版本文件的目录，模拟玩家客户端里的原版 26.3 与 Fabric loader。
$emptyVersion = Join-Path $oldVersions '26.3'
New-Item -ItemType Directory -Force $emptyVersion | Out-Null
[System.IO.File]::WriteAllText((Join-Path $emptyVersion '26.3.json'), '{}', [System.Text.UTF8Encoding]::new($false))
$loaderVersion = Join-Path $oldVersions 'fabric-loader-0.20.1-26.3'
New-Item -ItemType Directory -Force $loaderVersion | Out-Null
[System.IO.File]::WriteAllText((Join-Path $loaderVersion '26.3.json'), '{}', [System.Text.UTF8Encoding]::new($false))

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
    "26.3（无玩家数据，仅版本文件） — $emptyVersion",
    "红石镇客户端 — $oldInstance",
    '游戏设置与键位,已保存的快捷栏',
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
Check '选中无玩家数据的版本时给出提示' ($out -match '「26\.3」没有可迁移的玩家数据')
Check '无玩家数据的版本不会被静默选中（列表没有跳过）' ($out -match '「26\.3」没有可迁移的玩家数据（只有版本文件）。请选择有玩家数据的实例。')
# 控制台按 76 列折行，核对时去掉预览区内的换行，只检查“可迁移内容”卡片到确认卡之间的内容。
$previewStart = $out.IndexOf('可迁移内容')
$confirmStart = $out.IndexOf('迁移确认')
$preview = if ($previewStart -ge 0 -and $confirmStart -gt $previewStart) {
    $out.Substring($previewStart, $confirmStart - $previewStart) -replace "\r?\n", ''
} else { '' }
Check '预览页列出实际来源路径' ($preview.Contains($oldInstance))
Check '预览页列出实际目标路径' ($preview.Contains($target))
Check '预览页有来源实例和目标实例标签' ($preview -match '来源实例' -and $preview -match '目标实例')
Check '客户端根目录（含 .minecraft）解析成功并迁移' (Test-Path -LiteralPath $targetOptions)
Check '目标设置与来源一致' ((Test-Path -LiteralPath $targetOptions) -and
    ((Get-FileHash -LiteralPath $targetOptions -Algorithm SHA256).Hash -eq $sourceHash))
Check '只迁移所选类别（存档未复制）' (-not (Test-Path -LiteralPath (Join-Path $target 'saves')))
$targetHotbar = Join-Path $target 'hotbar.nbt'
Check '预览页列出已保存的快捷栏类别' ($preview -match '已保存的快捷栏')
Check '勾选已保存的快捷栏后 hotbar.nbt 被迁移' ((Test-Path -LiteralPath $targetHotbar) -and
    ((Get-FileHash -LiteralPath $targetHotbar -Algorithm SHA256).Hash -eq $sourceHotbarHash))
Check '来源文件未改动' ((Get-FileHash -LiteralPath (Join-Path $oldInstance 'options.txt') -Algorithm SHA256).Hash -eq $sourceHash)
Check '脚本输入未被耗尽' ($out -notmatch '菜单脚本输入用尽')

# CLI 也必须拒绝“路径下有多个版本目录”的歧义，不允许凭默认发现自动挑唯一有玩家数据的那个。
$cliOut = & $exe --migrate-v1 $game --from-path $oldClient --to 'RSTC-MENU' 2>&1 | Out-String
$cliCode = $LASTEXITCODE
$cliOut | Out-File -FilePath (Join-Path $dir 'cli-ambiguous.txt') -Encoding utf8
Check 'CLI 多版本目录拒绝执行（exit 4）' ($cliCode -eq 4) "exit=$cliCode"
Check 'CLI 列出全部版本目录（3 个）' ($cliOut.Contains($oldInstance) -and $cliOut.Contains($emptyVersion) -and $cliOut.Contains($loaderVersion))
Check 'CLI 标出无玩家数据的版本' ($cliOut -match '无玩家数据，仅版本文件')
Check 'CLI 拒绝后未改动目标' ((Get-FileHash -LiteralPath $targetOptions -Algorithm SHA256).Hash -eq $sourceHash -and
    -not (Test-Path -LiteralPath (Join-Path $target 'saves')))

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

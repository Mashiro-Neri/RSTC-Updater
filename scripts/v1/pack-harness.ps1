#Requires -Version 7.0
<#
5.5.0 审查回归（reviewer-541）：整包更新失败自动回滚、校验失败回滚、journal 状态、
备份修剪不误删、迁移早期拒绝也写 report、迁移幂等重跑、--categories 校验、顶层联接拦截。

用法（项目根）:
  pwsh -NoProfile -ExecutionPolicy Bypass -File scripts\v1\pack-harness.ps1
断言失败 exit 1；成功打印 PACK_HARNESS=PASS checks=N。
#>
param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
Set-Location $RepoRoot

$game = Join-Path ([System.IO.Path]::GetTempPath()) ('rstc-packharness-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $game | Out-Null
$cfg = Join-Path $game 'cfg'
New-Item -ItemType Directory -Force -Path $cfg | Out-Null
$env:RSTC_CONFIG_DIR = $cfg
foreach ($v in @('RSTC_TEST_HOOKS', 'RSTC_TEST_FAIL_WRITE_AFTER', 'RSTC_TEST_VERIFY_FAIL',
        'RSTC_TEST_FAIL_AFTER_DELETES', 'RSTC_STAGE0_TEST', 'RSTC_STAGE0_FAIL_AFTER_DELETES',
        'RSTC_STAGE0_FAIL_AFTER')) {
    Remove-Item -LiteralPath "Env:$v" -ErrorAction SilentlyContinue
}

$exe = Join-Path $RepoRoot 'src\RstcUpdater\bin\Release\net48\RstcUpdater.exe'
$fixtures = Join-Path $RepoRoot 'evidence\stage0\fixtures'
$minZip = Join-Path $fixtures 'pack-min.zip'
$v2Zip = Join-Path $fixtures 'pack-min-v2.zip'
if (-not (Test-Path -LiteralPath $exe)) { throw "Release exe 不存在: $exe" }

$script:checks = 0
$failures = New-Object System.Collections.Generic.List[string]
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    $script:checks++
    if ($ok) { Write-Host "[OK]   $name $detail" -ForegroundColor Green }
    else { Write-Host "[FAIL] $name $detail" -ForegroundColor Red; $failures.Add("$name $detail") }
}
function Run-Case([string[]]$argv) {
    $out = & $exe @argv 2>&1 | Out-String
    return [pscustomobject]@{ Output = $out; Code = $LASTEXITCODE }
}
function Hash([string]$path) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return '<missing>' }
    (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
}
function Read-Journal([string]$name) {
    $p = Join-Path $game "versions\$name\.rstc-journal.json"
    if (-not (Test-Path -LiteralPath $p)) { return $null }
    Get-Content -LiteralPath $p -Raw -Encoding utf8 | ConvertFrom-Json
}
function Read-Text([string]$path) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return '<missing>' }
    (Get-Content -LiteralPath $path -Raw -Encoding utf8).Trim()
}
function Get-Reports([string]$root) {
    $bak = Join-Path $root 'rstc-backup'
    if (-not (Test-Path -LiteralPath $bak)) { return @() }
    @(Get-ChildItem -LiteralPath $bak -Recurse -Filter report.json -ErrorAction SilentlyContinue | Sort-Object LastWriteTimeUtc)
}

try {
    # ==================== A. 整包更新失败：写入异常 → 自动回滚 ====================
    $a = 'RSTC-PACK-A'
    $ia = Join-Path $game "versions\$a"
    $r = Run-Case @('--pack', $game, '--zip', $minZip, '--instance', $a, '--tag', 'v1')
    Check 'A 初始安装 pack-min' ($r.Code -eq 0 -and $r.Output -match 'PACK_APPLY=PASS') "exit=$($r.Code)"
    $j = Read-Journal $a
    Check 'A 初始 journal=done' ($j.status -eq 'done') "status=$($j.status)"
    $optionsV1 = Hash (Join-Path $ia 'options.txt')
    $indexV1 = Hash (Join-Path $ia 'modrinth.index.json')

    # 把接下来要写入的目标路径做成目录，触发写入异常（不是预检失败）。
    New-Item -ItemType Directory -Force -Path (Join-Path $ia 'mods\min2.jar') | Out-Null
    $r = Run-Case @('--pack', $game, '--zip', $v2Zip, '--instance', $a, '--update', '--tag', 'v2')
    Check 'A 写入异常 exit=7' ($r.Code -eq 7) "exit=$($r.Code)"
    Check 'A 输出声明正在自动回滚' ($r.Output -match '更新失败，正在自动回滚到更新前状态')
    Check 'A 输出已自动回滚成功' ($r.Output -match '已自动回滚到更新前状态')
    Check 'A 没有输出 PACK_APPLY=PASS' ($r.Output -notmatch 'PACK_APPLY=PASS')
    $j = Read-Journal $a
    Check 'A 自动回滚后 journal=rolledback（不是 done）' ($j.status -eq 'rolledback') "status=$($j.status)"
    Check 'A 版本号回滚为 v1' ((Read-Text (Join-Path $ia 'RSTC_version.txt')) -eq 'v1')
    Check 'A modrinth.index.json 回滚为 v1' ((Hash (Join-Path $ia 'modrinth.index.json')) -eq $indexV1)
    Check 'A options.txt 回滚为 v1' ((Hash (Join-Path $ia 'options.txt')) -eq $optionsV1)
    Check 'A config/a.txt 恢复、config/b.txt 未留下' ((Test-Path -LiteralPath (Join-Path $ia 'config\a.txt')) -and -not (Test-Path -LiteralPath (Join-Path $ia 'config\b.txt')))
    Check 'A mods/min.jar 恢复' (Test-Path -LiteralPath (Join-Path $ia 'mods\min.jar'))

    # 清掉制造异常的空目录（回滚不负责清理用户自己放进去的东西）。
    $blocker = Join-Path $ia 'mods\min2.jar'
    if (Test-Path -LiteralPath $blocker -PathType Container) { Remove-Item -LiteralPath $blocker -Recurse -Force }

    # ==================== B. 校验失败 → 自动回滚（exit 8） ====================
    $env:RSTC_TEST_HOOKS = '1'
    $env:RSTC_TEST_VERIFY_FAIL = '1'
    $r = Run-Case @('--pack', $game, '--zip', $v2Zip, '--instance', $a, '--update', '--tag', 'v2')
    Remove-Item -LiteralPath 'Env:RSTC_TEST_HOOKS', 'Env:RSTC_TEST_VERIFY_FAIL' -ErrorAction SilentlyContinue
    Check 'B 校验失败 exit=8' ($r.Code -eq 8) "exit=$($r.Code)"
    Check 'B 打印 PACK_VERIFY=FAIL' ($r.Output -match 'PACK_VERIFY=FAIL')
    Check 'B 没有输出 PACK_APPLY=PASS' ($r.Output -notmatch 'PACK_APPLY=PASS')
    Check 'B 输出自动回滚成功' ($r.Output -match '已自动回滚到更新前状态')
    $j = Read-Journal $a
    Check 'B 校验失败回滚后 journal=rolledback' ($j.status -eq 'rolledback') "status=$($j.status)"
    Check 'B 版本号回滚为 v1' ((Read-Text (Join-Path $ia 'RSTC_version.txt')) -eq 'v1')
    Check 'B modrinth.index.json 回滚为 v1' ((Hash (Join-Path $ia 'modrinth.index.json')) -eq $indexV1)
    Check 'B config/b.txt 未留下，config/a.txt 恢复' ((-not (Test-Path -LiteralPath (Join-Path $ia 'config\b.txt'))) -and (Test-Path -LiteralPath (Join-Path $ia 'config\a.txt')))
    Check 'B mods/min.jar 恢复，mods/min2.jar 未留下' ((Test-Path -LiteralPath (Join-Path $ia 'mods\min.jar')) -and -not (Test-Path -LiteralPath (Join-Path $ia 'mods\min2.jar')))

    # 正常更新成功：journal 才变 done。
    $r = Run-Case @('--pack', $game, '--zip', $v2Zip, '--instance', $a, '--update', '--tag', 'v2')
    Check 'C 正常更新 pack-min-v2' ($r.Code -eq 0 -and $r.Output -match 'PACK_APPLY=PASS') "exit=$($r.Code)"
    $j = Read-Journal $a
    Check 'C 成功后 journal=done' ($j.status -eq 'done') "status=$($j.status)"
    Check 'C 版本号 v2、config/b.txt、mods/min2.jar 生效' (((Read-Text (Join-Path $ia 'RSTC_version.txt')) -eq 'v2') -and (Test-Path -LiteralPath (Join-Path $ia 'config\b.txt')) -and (Test-Path -LiteralPath (Join-Path $ia 'mods\min2.jar')))

    # ==================== D. 失败 journal 被保护；Trim 不碰 migrate_* ====================
    $b = 'RSTC-PACK-B'
    $ib = Join-Path $game "versions\$b"
    $r = Run-Case @('--pack', $game, '--zip', $minZip, '--instance', $b, '--tag', 'b1')
    Check 'D 初始安装 RSTC-PACK-B' ($r.Code -eq 0) "exit=$($r.Code)"
    # 旧 STAGE0 注入模拟进程突然中断：保留 writing journal，不自动回滚。
    $env:RSTC_STAGE0_TEST = '1'
    $env:RSTC_STAGE0_FAIL_AFTER_DELETES = '1'
    $r = Run-Case @('--pack', $game, '--zip', $v2Zip, '--instance', $b, '--update')
    Remove-Item -LiteralPath 'Env:RSTC_STAGE0_TEST', 'Env:RSTC_STAGE0_FAIL_AFTER_DELETES' -ErrorAction SilentlyContinue
    $j = Read-Journal $b
    Check 'D 中断注入后 journal=writing（模拟突然中断）' ($j.status -eq 'writing') "status=$($j.status) exit=$($r.Code)"
    $backupB = $j.backupPath
    Check 'D journal 记录 backupPath' ([bool]$backupB -and (Test-Path -LiteralPath $backupB))
    $victim = Join-Path $backupB 'files\config\a.txt'
    Check 'D 待删备份文件存在（测试前提）' (Test-Path -LiteralPath $victim -PathType Leaf)
    if (Test-Path -LiteralPath $victim -PathType Leaf) { Remove-Item -LiteralPath $victim -Force }

    $r = Run-Case @('--rollback', $game, '--instance', $b)
    Check 'D 备份缺失时 rollback exit=7' ($r.Code -eq 7) "exit=$($r.Code)"
    Check 'D 输出“备份缺失，拒绝回滚”' ($r.Output -match '备份缺失，拒绝回滚')
    $j = Read-Journal $b
    Check 'D 备份缺失后 journal=failed（不是 writing，也不是 rolledback）' ($j.status -eq 'failed') "status=$($j.status)"

    # 人为放一份迁移备份风格的目录，再制造足够多的成功更新触发 Trim。
    $rootBackup = Join-Path $game 'rstc-backup'
    $fakeMigrate = Join-Path $rootBackup 'migrate_20260101_000000_000'
    New-Item -ItemType Directory -Force -Path (Join-Path $fakeMigrate 'files\saves') | Out-Null
    'migrate-backup-must-survive' | Set-Content -LiteralPath (Join-Path $fakeMigrate 'files\saves\keep.txt') -Encoding utf8
    'migrate-report-must-survive' | Set-Content -LiteralPath (Join-Path $fakeMigrate 'report.json') -Encoding utf8

    $trimName = 'RSTC-PACK-TRIM'
    $r = Run-Case @('--pack', $game, '--zip', $minZip, '--instance', $trimName, '--tag', 't0')
    Check 'D 创建 Trim 测试实例' ($r.Code -eq 0) "exit=$($r.Code)"
    for ($i = 0; $i -lt 4; $i++) {
        $zip = if ($i % 2 -eq 0) { $minZip } else { $v2Zip }
        $null = Run-Case @('--pack', $game, '--zip', $zip, '--instance', $trimName, '--update', '--tag', "t$($i+1)")
    }

    $stampDirs = @(Get-ChildItem -LiteralPath $rootBackup -Directory | Where-Object { $_.Name -match '^\d{8}_\d{6}_\d{3}$' })
    $bName = Split-Path -Leaf $backupB
    Check 'D 失败 journal 的备份未被 Trim 删除' (Test-Path -LiteralPath $backupB)
    Check 'D migrate_* 备份目录未被 Trim 删除' ((Test-Path -LiteralPath (Join-Path $fakeMigrate 'files\saves\keep.txt')) -and (Test-Path -LiteralPath (Join-Path $fakeMigrate 'report.json')))
    $stampOthers = @($stampDirs | Where-Object { $_.Name -ne $bName })
    Check 'D 非保护的整包备份只保留最近 3 份' ($stampOthers.Count -eq 3) "stamps=$($stampDirs.Count) others=$($stampOthers.Count) failed=$bName"
    Check 'D 迁移备份没有被算进保留计数' ($stampOthers.Count -eq 3)

    # ==================== E. 迁移：早期拒绝也写 report.json ====================
    $mig = Join-Path $game 'mig'
    $t = Join-Path $mig 'versions\T'
    $s = Join-Path $mig 'versions\S'
    New-Item -ItemType Directory -Force -Path (Join-Path $t 'saves\world'), (Join-Path $s 'saves\world') | Out-Null
    'target old options' | Set-Content -LiteralPath (Join-Path $t 'options.txt') -Encoding utf8
    'source new options' | Set-Content -LiteralPath (Join-Path $s 'options.txt') -Encoding utf8
    'target old save' | Set-Content -LiteralPath (Join-Path $t 'saves\world\level.dat') -Encoding utf8
    'source new save' | Set-Content -LiteralPath (Join-Path $s 'saves\world\level.dat') -Encoding utf8
    $targetHashBefore = Hash (Join-Path $t 'options.txt')

    $reportsBefore = @(Get-Reports $mig).Count
    $r = Run-Case @('--migrate-v1', $mig, '--from', 'S', '--to', 'T', '--mode', 'abort')
    Check 'E 冲突 abort 被拒绝 exit=2' ($r.Code -eq 2) "exit=$($r.Code)"
    Check 'E abort 后目标文件未变' ((Hash (Join-Path $t 'options.txt')) -eq $targetHashBefore)
    $reports = @(Get-Reports $mig)
    Check 'E 早期拒绝也写出 report.json' ($reports.Count -eq $reportsBefore + 1) "before=$reportsBefore after=$($reports.Count)"
    if ($reports.Count -gt 0) {
        $rp = $reports[-1]
        $rep = Get-Content -LiteralPath $rp.FullName -Raw -Encoding utf8 | ConvertFrom-Json
        Check 'E report.success=false 且记录了 message' ((-not $rep.success) -and [bool]$rep.message)
        Check 'E report.backupRoot 等于报告所在目录' ($rep.backupRoot -eq $rp.Directory.FullName) "backupRoot=$($rep.backupRoot)"
        Check 'E 早期拒绝没有复制/备份文件' ($rep.files -eq 0 -and $rep.backedUp -eq 0)
    }
    else {
        Check 'E report.success=false 且记录了 message' $false
        Check 'E report.backupRoot 等于报告所在目录' $false
        Check 'E 早期拒绝没有复制/备份文件' $false
    }

    # ==================== F. --categories 修剪空白、空项拒绝、幂等重跑 ====================
    $r = Run-Case @('--migrate-v1', $mig, '--from', 'S', '--to', 'T', '--mode', 'backup', '--categories', ' settings ')
    Check 'F categories 两侧空白被修剪且 settings 生效' ($r.Code -eq 0 -and $r.Output -match 'MIGRATE=PASS') "exit=$($r.Code) out=$($r.Output.Substring(0, [Math]::Min(160, $r.Output.Length)))"
    Check 'F options.txt 被 settings 类别迁移' ((Read-Text (Join-Path $t 'options.txt')) -eq 'source new options')
    Check 'F saves 未被选择类别复制（仍为 target old save）' ((Read-Text (Join-Path $t 'saves\world\level.dat')) -eq 'target old save')

    $r = Run-Case @('--migrate-v1', $mig, '--from', 'S', '--to', 'T', '--mode', 'backup', '--categories', 'settings')
    Check 'F 相同来源幂等重跑 exit=0 且 MIGRATE=PASS' ($r.Code -eq 0 -and $r.Output -match 'MIGRATE=PASS') "exit=$($r.Code)"
    Check 'F 幂等重跑提示无需复制文件' ($r.Output -match '无需复制文件')
    $reports = @(Get-Reports $mig)
    $lastRep = Get-Content -LiteralPath $reports[-1].FullName -Raw -Encoding utf8 | ConvertFrom-Json
    Check 'F 幂等重跑 files=0 但 skippedIdentical>0' ($lastRep.files -eq 0 -and $lastRep.skippedIdentical -ge 1) "files=$($lastRep.files) skipped=$($lastRep.skippedIdentical)"

    $r = Run-Case @('--migrate-v1', $mig, '--from', 'S', '--to', 'T', '--mode', 'backup', '--categories', 'settings,')
    Check 'F categories 空项被拒绝 exit=2' ($r.Code -eq 2) "exit=$($r.Code)"
    Check 'F 空项错误信息可读（不支持空项）' ($r.Output -match '不支持空项')

    # ==================== G. 迁移来源顶层类别目录是联接时不跟随 ====================
    $outside = Join-Path $game 'outside-secret'
    New-Item -ItemType Directory -Force -Path $outside | Out-Null
    'secret-outside' | Set-Content -LiteralPath (Join-Path $outside 'secret.txt') -Encoding utf8
    $jSource = Join-Path $mig 'versions\J'
    New-Item -ItemType Directory -Force -Path $jSource | Out-Null
    $junction = Join-Path $jSource 'saves'
    $null = cmd /c mklink /J "$junction" "$outside"
    Check 'G 顶层 saves 联接已创建（测试前提）' (Test-Path -LiteralPath $junction)
    $r = Run-Case @('--migrate-v1', $mig, '--from', 'J', '--to', 'T', '--mode', 'backup', '--categories', 'saves')
    Check 'G 来源顶层联接被拒绝 exit=2' ($r.Code -eq 2) "exit=$($r.Code)"
    Check 'G 输出指出联接/符号链接未跟随' ($r.Output -match '联接|符号链接')
    Check 'G 外部秘密文件没有被复制进目标' (-not (Test-Path -LiteralPath (Join-Path $t 'saves\secret.txt')))
    Check 'G 目标原有存档未被改写' ((Read-Text (Join-Path $t 'saves\world\level.dat')) -eq 'target old save')

    # 清理联接，避免临时目录删除时跟随（rmdir 只删联接本身）。
    if (Test-Path -LiteralPath $junction) { $null = cmd /c rmdir "$junction" }
}
finally {
    foreach ($v in @('RSTC_TEST_HOOKS', 'RSTC_TEST_FAIL_WRITE_AFTER', 'RSTC_TEST_VERIFY_FAIL',
            'RSTC_TEST_FAIL_AFTER_DELETES', 'RSTC_STAGE0_TEST', 'RSTC_STAGE0_FAIL_AFTER_DELETES',
            'RSTC_STAGE0_FAIL_AFTER')) {
        Remove-Item -LiteralPath "Env:$v" -ErrorAction SilentlyContinue
    }
    Write-Host "workdir=$game"
}

if ($failures.Count -eq 0) {
    Write-Host "PACK_HARNESS=PASS checks=$($script:checks)" -ForegroundColor Green
    exit 0
}

Write-Host "PACK_HARNESS=FAIL checks=$($script:checks) failures=$($failures.Count)" -ForegroundColor Red
foreach ($f in $failures) { Write-Host "  - $f" -ForegroundColor Red }
exit 1

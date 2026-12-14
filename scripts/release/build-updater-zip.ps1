#Requires -Version 7.0
<#
打包更新器发布 zip：从 Release 输出目录收集 exe/dll/config，补上 启动.bat 与 使用说明.txt，
输出 RSTC-Updater-<版本>.zip 及同名 .sha256.txt。

用法（项目根）:
  pwsh -File scripts\release\build-updater-zip.ps1 -OutDir evidence\release
#>
param(
    [string]$Configuration = 'Release',
    [string]$OutDir = 'evidence\release',
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$csproj = Join-Path $RepoRoot 'src\RstcUpdater\RstcUpdater.csproj'
$version = ([xml](Get-Content -LiteralPath $csproj -Raw)).Project.PropertyGroup.Version |
    Where-Object { $_ } | Select-Object -First 1
if (-not $version) {
    throw "无法从 csproj 读取 Version"
}

if (-not $NoBuild) {
    & dotnet build $csproj -c $Configuration -v q
    if ($LASTEXITCODE -ne 0) {
        throw "构建失败 exit=$LASTEXITCODE"
    }
}

$bin = Join-Path $RepoRoot "src\RstcUpdater\bin\$Configuration\net48"
if (-not (Test-Path -LiteralPath (Join-Path $bin 'RstcUpdater.exe'))) {
    throw "找不到构建产物: $bin\RstcUpdater.exe"
}

$stage = Join-Path ([IO.Path]::GetTempPath()) ("rstc-updater-pack-" + $version)
Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $stage | Out-Null

Copy-Item (Join-Path $bin 'RstcUpdater.exe') $stage
Copy-Item (Join-Path $bin 'RstcUpdater.exe.config') $stage
Get-ChildItem $bin -Filter *.dll | Copy-Item -Destination $stage

$launcher = @'
@echo off
chcp 65001 >nul
cd /d "%~dp0"
RstcUpdater.exe
if errorlevel 1 pause
'@
[IO.File]::WriteAllText((Join-Path $stage '启动.bat'), ($launcher -replace "`r?`n", "`r`n"), (New-Object Text.UTF8Encoding($false)))

$readme = @"
红石镇客户端更新器 v$version
====================

启动：双击 启动.bat（或直接运行 RstcUpdater.exe）
操作：↑↓ 移动，Enter 确认，Esc / Ctrl+C 退出；菜单项也可按数字键。

安装客户端：
1. 菜单选择「安装到新目录」；
2. 按向导选择游戏目录、实例名、整合包来源（稳定版 / Beta / 本地 zip）；
3. 整合包来源默认「稳定版」，当前最新为 6.0.1（Minecraft 26.3 + Fabric 0.20.1）。

更新 / 迁移 / 回滚 / 关键文件检查均在主菜单；有未完成更新时启动会提示回滚。
下载前自动测速：原版会实测 BMCLAPI2 / BMCLAPI / Mojang 官方（直连与代理）的下载速度并选最快；
整合包同样自动测速选镜像。系统代理连不通时自动改用直连。

常见问题：
- GitHub 提示 403 限流：设置环境变量 RSTC_GITHUB_TOKEN（任意只读令牌）后重试；
- 下载很慢：RSTC_NO_PROXY=1 强制直连，或 RSTC_HTTP_PROXY=http://127.0.0.1:7890 指定代理；
- 原版下载卡住：RSTC_VANILLA_SOURCE=official 强制官方源，RSTC_NO_MIRROR=1 关闭镜像。

注意：
- 建议控制台窗口宽度 ≥80 列；
- 下载中按 Ctrl+C 可中断，重跑会复用已完整下载的文件；
- 安装完成后在 PCL2/HMCL 里选择「红石镇客户端」实例启动；
- 本程序未签名，Windows 提示“未知发布者”时请核对发布页 SHA256。
"@
[IO.File]::WriteAllText((Join-Path $stage '使用说明.txt'), ($readme -replace "`r?`n", "`r`n"), (New-Object Text.UTF8Encoding($true)))

$outFull = Join-Path $RepoRoot $OutDir
New-Item -ItemType Directory -Path $outFull -Force | Out-Null
$zip = Join-Path $outFull "RSTC-Updater-$version.zip"
Remove-Item -LiteralPath $zip -Force -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal

$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
[IO.File]::WriteAllText("$zip.sha256.txt", $hash)
$item = Get-Item -LiteralPath $zip
Write-Host "zip: $($item.Name)  size=$($item.Length)  sha256=$hash"
Write-Host "stage: $stage"

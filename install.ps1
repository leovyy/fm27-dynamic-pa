#requires -Version 5.1
<#
  FM27 Dynamic PA 0.5.1 安装脚本
  两种用法：
    1) 下载了完整 Release 包并解压：直接运行本脚本（可加 -GameDir 指定游戏目录）
    2) 只在 GitHub 上看到本脚本：脚本会自动从发布地址下载 0.5.1 安装包
  用法：
    powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -GameDir "D:\SteamLibrary\steamapps\common\Football Manager 27"
#>
[CmdletBinding()]
param(
    [string]$GameDir = "",
    [string]$PackageUrl = "https://github.com/leovyy/fm27-dynamic-pa/raw/main/FM27DynamicPA-0.5.1.zip",
    [string]$ExpectedSha256 = "716D19548C73AB371A29B3147F18B85F4A4AF426105A8F5EAF388809BD65B668"
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

function Find-GameDir {
    $candidates = New-Object System.Collections.Generic.List[string]
    if ($GameDir) { $candidates.Add($GameDir) }
    $candidates.Add("C:\Program Files (x86)\Steam\steamapps\common\Football Manager 27")
    $candidates.Add("C:\Program Files\Steam\steamapps\common\Football Manager 27")
    $candidates.Add("D:\SteamLibrary\steamapps\common\Football Manager 27")
    $candidates.Add("E:\SteamLibrary\steamapps\common\Football Manager 27")
    foreach ($p in $candidates) {
        if ($p -and (Test-Path -LiteralPath (Join-Path $p "BepInEx\core\BepInEx.Core.dll"))) { return $p }
    }
    return $null
}

$root = Find-GameDir
if (-not $root) {
    throw "没有找到 Football Manager 27 + BepInEx。请先安装 BepInEx 6 IL2CPP x64，或用 -GameDir 指定游戏根目录。"
}

$pkg = Join-Path $here "package\BepInEx\plugins\FM27DynamicPA"
$tempRoot = $null

if (-not (Test-Path -LiteralPath $pkg)) {
    Write-Host "本地没有 package 目录，正在下载 0.5.1 安装包..."
    Write-Host ("  " + $PackageUrl)
    $tempRoot = Join-Path $env:TEMP ("FM27DynamicPA-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null
    $zip = Join-Path $tempRoot "FM27DynamicPA-0.5.1.zip"
    Invoke-WebRequest -Uri $PackageUrl -OutFile $zip -UseBasicParsing
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
    Write-Host ("  SHA256: " + $hash)
    if ($ExpectedSha256 -and $hash -ne $ExpectedSha256.ToUpperInvariant()) {
        throw "安装包校验失败：期望 $ExpectedSha256，实际 $hash。请重新下载或检查网络。"
    }
    Expand-Archive -LiteralPath $zip -DestinationPath $tempRoot -Force
    $pkg = Join-Path $tempRoot "BepInEx\plugins\FM27DynamicPA"
}

if (-not (Test-Path -LiteralPath $pkg)) {
    throw "安装包不完整：找不到插件目录 $pkg"
}

$dest = Join-Path $root "BepInEx\plugins\FM27DynamicPA"
New-Item -ItemType Directory -Force -Path $dest | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $dest "scouts") | Out-Null

# 1) 复制/解码插件文件，保留相对路径
$files = Get-ChildItem -LiteralPath $pkg -Recurse -File
$count = 0
foreach ($f in $files) {
    $rel = $f.FullName.Substring($pkg.Length).TrimStart('\', '/')
    if ($f.Extension -ieq ".b64") {
        $outRel = $rel -replace '\.b64$', ''
        $outPath = Join-Path $dest $outRel
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $outPath) | Out-Null
        $text = [System.IO.File]::ReadAllText($f.FullName)
        $bytes = [System.Convert]::FromBase64String($text)
        [System.IO.File]::WriteAllBytes($outPath, $bytes)
        Write-Host ("  decoded: " + $outRel + " (" + $bytes.Length + " bytes)")
        $count++
    } else {
        $outPath = Join-Path $dest $rel
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $outPath) | Out-Null
        Copy-Item -LiteralPath $f.FullName -Destination $outPath -Force
        $count++
    }
}

# 2) 处理旧的顶层 DLL，避免 BepInEx 重复加载
$legacy = Join-Path $root "BepInEx\plugins\FM27DynamicPA.dll"
if (Test-Path -LiteralPath $legacy) {
    $bak = $legacy + ".bak-" + (Get-Date -Format "yyyyMMdd-HHmmss")
    Move-Item -LiteralPath $legacy -Destination $bak -Force
    Write-Host ("  已备份旧的顶层 DLL: " + $bak)
}

$dll = Join-Path $dest "FM27DynamicPA.dll"
if (-not (Test-Path -LiteralPath $dll)) {
    throw "安装失败：没有生成 $dll"
}
$scoutsTxt = Join-Path $dest "scouts\scouts.txt"
if (-not (Test-Path -LiteralPath $scoutsTxt)) {
    throw "安装失败：没有生成 $scoutsTxt"
}

Write-Host ""
Write-Host "安装完成："
Write-Host ("  游戏目录: " + $root)
Write-Host ("  插件:     " + $dll)
Write-Host ("  球探:     " + (Join-Path $dest "scouts"))
Write-Host ("  文件数:   " + $count)
Write-Host ""
Write-Host "下一步：启动游戏，进入存档后按 F7。"
Write-Host "如果球员头像不显示，请检查 BepInEx\config\local.fm27.dynamic-pa.cfg 里的 GraphicsRoot。"

if ($tempRoot -and (Test-Path -LiteralPath $tempRoot)) {
    Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
}

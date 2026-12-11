#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$GameDir,
    [string]$PackagePath,
    [string]$PackageUrl = 'https://raw.githubusercontent.com/leovyy/fm27-dynamic-pa/main/FM27DynamicPA-0.5.33.zip',
    [ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedSha256 = '32BF3229F860324A583CE4343D990812D8A4A00987EBF4A50E3CF0373715027B'
)

$ErrorActionPreference = 'Stop'
$packageName = 'FM27DynamicPA-0.5.33.zip'
$candidates = @('C:/Program Files (x86)/Steam', 'C:/Program Files/Steam', 'D:/SteamLibrary', 'E:/SteamLibrary')
if ($GameDir) {
    $candidates = @($GameDir)
} else {
    $candidates = @($candidates | ForEach-Object { Join-Path $_ 'steamapps/common/Football Manager 27' })
}
$GameDir = $candidates | Where-Object {
    Test-Path -LiteralPath (Join-Path $_ 'BepInEx/core/BepInEx.Core.dll') -PathType Leaf
} | Select-Object -First 1
if (!$GameDir) { throw 'FM27 with BepInEx 6 was not found. Specify -GameDir.' }
$GameDir = (Resolve-Path -LiteralPath $GameDir).Path
$gameExe = Join-Path $GameDir 'fm.exe'
if (Get-Process -Name fm -ErrorAction SilentlyContinue | Where-Object Path -EQ $gameExe) {
    throw 'Exit FM27 before installing the update.'
}

$temporary = Join-Path ([IO.Path]::GetTempPath()) ('FM27DynamicPA-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($temporary) | Out-Null
try {
    if (!$PackagePath) {
        $nearby = Join-Path $PSScriptRoot $packageName
        if (Test-Path -LiteralPath $nearby -PathType Leaf) {
            $PackagePath = $nearby
        } else {
            $PackagePath = Join-Path $temporary $packageName
            Invoke-WebRequest -Uri $PackageUrl -OutFile $PackagePath -UseBasicParsing
        }
    }
    $hash = (Get-FileHash -LiteralPath $PackagePath -Algorithm SHA256).Hash
    if ($hash -ne $ExpectedSha256) { throw "Package SHA-256 verification failed: $hash" }

    $expanded = Join-Path $temporary 'expanded'
    Expand-Archive -LiteralPath $PackagePath -DestinationPath $expanded
    $package = Join-Path $expanded 'BepInEx/plugins/FM27DynamicPA'
    $required = @('FM27DynamicPA.dll', 'ball.png', 'scouts/scouts.txt', 'scouts/gu_qinghe.jpg',
        'scouts/lin_zhixia.jpg', 'scouts/shen_lan.jpg', 'scouts/su_nian.jpg',
        'scouts/tang_ruoning.jpg', 'scouts/xu_man.jpg')
    foreach ($file in $required) {
        if (!(Test-Path -LiteralPath (Join-Path $package $file) -PathType Leaf)) {
            throw "Package file missing: $file"
        }
    }
    $plugins = Join-Path $GameDir 'BepInEx/plugins'
    $destination = Join-Path $plugins 'FM27DynamicPA'
    New-Item -ItemType Directory -Path (Join-Path $destination 'scouts') -Force | Out-Null

    $legacy = Join-Path $plugins 'FM27DynamicPA.dll'
    $main = Join-Path $destination 'FM27DynamicPA.dll'
    $stamp = (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
    if (Test-Path -LiteralPath $main -PathType Leaf) {
        Copy-Item -LiteralPath $main -Destination "$main.bak-$stamp"
    }

    foreach ($file in $required) {
        $target = Join-Path $destination $file
        if ($file.StartsWith('scouts/') -and (Test-Path -LiteralPath $target -PathType Leaf)) { continue }
        Copy-Item -LiteralPath (Join-Path $package $file) -Destination $target -Force
    }
    if (Test-Path -LiteralPath $legacy -PathType Leaf) {
        Move-Item -LiteralPath $legacy -Destination "$legacy.bak-$stamp"
    }

    Write-Output "FM27 Dynamic PA 0.5.33 installed in $destination"
    Write-Output 'Load a career and press F3 to open the scout inbox.'
} finally {
    $full = [IO.Path]::GetFullPath($temporary)
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\', '/')
    if ([IO.Path]::GetDirectoryName($full) -eq $tempRoot -and [IO.Path]::GetFileName($full) -match '^FM27DynamicPA-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction SilentlyContinue
    }
}
